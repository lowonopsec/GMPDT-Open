// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace PaintClone
{
    internal readonly record struct PenPressureSettings(bool Size, bool Opacity, double Curve,
        bool TiltWidth = false, bool RotateTip = false, int PostCorrection = 0)
    {
        internal static PenPressureSettings Default => new(true, false, 1);
        internal const decimal MinimumCurve = .25m;
        internal const decimal MaximumCurve = 4m;
        internal bool Enabled => Size || Opacity;

        internal float Map(float pressure)
        {
            float normalized = float.IsFinite(pressure) ? Math.Clamp(pressure, 0f, 1f) : 1f;
            double exponent = double.IsFinite(Curve)
                ? Math.Clamp(Curve, (double)MinimumCurve, (double)MaximumCurve) : 1;
            return MathF.Pow(normalized, (float)exponent);
        }

        internal static PenPressureSettings Load(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return Default;
                using var stream = File.OpenRead(path);
                var bytes = new byte[1025];
                int count = stream.ReadAtLeast(bytes, bytes.Length, false);
                if (count == bytes.Length) return Default;
                using var doc = JsonDocument.Parse(bytes.AsMemory(0, count));
                var node = doc.RootElement;
                if (!node.TryGetProperty("Version", out var version) || version.GetInt32() != 1 ||
                    !node.TryGetProperty(nameof(Size), out var size) ||
                    !node.TryGetProperty(nameof(Opacity), out var opacity) ||
                    !node.TryGetProperty(nameof(Curve), out var curve) ||
                    !curve.TryGetDouble(out double exponent) || exponent < (double)MinimumCurve || exponent > (double)MaximumCurve)
                    return Default;
                return new PenPressureSettings(size.GetBoolean(), opacity.GetBoolean(), exponent,
                    node.TryGetProperty(nameof(TiltWidth), out var tilt) && tilt.ValueKind == JsonValueKind.True,
                    node.TryGetProperty(nameof(RotateTip), out var twist) && twist.ValueKind == JsonValueKind.True,
                    node.TryGetProperty(nameof(PostCorrection), out var smoothing) && smoothing.ValueKind == JsonValueKind.Number &&
                        smoothing.TryGetInt32(out int value) && value is >= 0 and <= 100 ? value : 0);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or FormatException or ArgumentException or NotSupportedException)
            {
                return Default;
            }
        }

        internal void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, "pen-pressure-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                    JsonSerializer.Serialize(stream, new { Version = 1, Size, Opacity, Curve, TiltWidth, RotateTip, PostCorrection });
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public sealed partial class MainWindow
    {
        private PenPressureSettings penPressureSettings;
        internal PenPressureSettings CurrentPenPressureSettings => penPressureSettings;
        private float penRawPressure = 1;
        private PenOrientation penOrientation;
        private string penPressurePath;

        private void ReadPenSample(PointerPointProperties properties)
        {
            penRawPressure = properties.Pressure;
            penOrientation = PenOrientation.From(penPressureSettings, properties.XTilt, properties.YTilt, properties.Twist);
        }

        // Avalonia timestamps an entire batch together. Divide its interval among
        // samples, independently of frame time or the cost of painting a dab.
        private double BrushInterval(ulong timestamp)
        {
            double elapsed = timestamp > brushRateTime ? timestamp - brushRateTime : 0;
            brushRateTime = Math.Max(brushRateTime, timestamp);
            return elapsed;
        }

        private void UpdateBrushRate(System.Drawing.PointF point, double elapsed)
        {
            if (brushRaster.UsesSpeed && elapsed > 0 && point != brushRatePoint)
            {
                float dx = point.X - brushRatePoint.X, dy = point.Y - brushRatePoint.Y;
                float relative = Math.Clamp(MathF.Sqrt(dx * dx + dy * dy) / (float)Math.Max(8, elapsed), 0, 1);
                brushRate = brushRate * .4f + relative * .6f;
            }
            brushRatePoint = point;
        }

        private void PaintPenSamples(PointerEventArgs e)
        {
            if (brushRaster == null || !HasCurrentStrokeTarget()) return;
            // Avalonia appends the current point to the intermediate points; render
            // every pressure sample in sequence, then invalidate the preview once.
            var samples = e.GetIntermediatePoints(view);
            double interval = BrushInterval(e.Timestamp) / Math.Max(1, samples.Count);
            foreach (var sample in samples)
            {
                ReadPenSample(sample.Properties);
                var at = view.ToImageUnclamped(sample.Position);
                UpdateBrushRate(at, interval);
                UpdateBrushPath(at);
            }
            view.RefreshFromDocument();
        }

        private void InitializePenPressure()
        {
            string directory = StudioProfileStore.ResolveDirectory();
            penPressurePath = directory != null ? Path.Combine(directory, "pen-pressure.json") : null;
            penPressureSettings = PenPressureSettings.Load(penPressurePath);
        }

        private Control BuildPenSettingsPage(Window owner)
        {
            var size = new CheckBox { Content = "Pressure changes brush size", IsChecked = penPressureSettings.Size };
            var opacity = new CheckBox { Content = "Pressure changes brush opacity", IsChecked = penPressureSettings.Opacity };
            var curve = new NumericUpDown
            {
                Value = (decimal)penPressureSettings.Curve, Minimum = PenPressureSettings.MinimumCurve,
                Maximum = PenPressureSettings.MaximumCurve, Increment = .25m, FormatString = "0.00",
                ClipValueToMinMax = true, Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(curve, "Pressure curve");
            var tilt = new CheckBox { Content = "Tilt widens the brush", IsChecked = penPressureSettings.TiltWidth };
            var twist = new CheckBox { Content = "Barrel rotation turns image tips", IsChecked = penPressureSettings.RotateTip };
            var correction = new NumericUpDown
            {
                Value = penPressureSettings.PostCorrection, Minimum = 0, Maximum = 100, Increment = 5, FormatString = "0",
                ClipValueToMinMax = true, Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(correction, "Post-correction in percent");
            var guidance = new TextBlock
            {
                Text = "Tilt can double the brush width. Tilt and rotation need a compatible pen. Flip the pen to erase with the current brush. " +
                    "Post-correction smooths freehand Paintbrush strokes on release, including mouse input. Set it to 0 to keep the live stroke.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            var prompt = new TextBlock
            {
                Text = "Applies to the Paintbrush, not mouse or touch input. A curve of 1 is linear. Lower values produce thicker or more opaque marks with light pressure.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            var apply = new Button
            {
                Content = "Apply pen settings", MinWidth = 110, HorizontalAlignment = HorizontalAlignment.Left,
            };
            var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            AutomationProperties.SetName(status, "Pen settings status");
            apply.Click += (_, _) =>
            {
                if (windowClosed || curve.Value is not decimal exponent || correction.Value is not decimal amount) return;
                var updated = new PenPressureSettings(size.IsChecked == true, opacity.IsChecked == true,
                    (double)Math.Clamp(exponent, PenPressureSettings.MinimumCurve, PenPressureSettings.MaximumCurve),
                    tilt.IsChecked == true, twist.IsChecked == true, (int)Math.Clamp(Math.Round(amount), 0, 100));
                penPressureSettings = updated;
                try
                {
                    if (penPressurePath != null) updated.Save(penPressurePath);
                    status.Text = penPressurePath == null
                        ? "Applied for this session. A settings folder was not available."
                        : "Pen settings saved.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    status.Text = "Applied for this session, but the settings could not be saved.";
                }
            };
            return new StackPanel
            {
                Spacing = 8,
                Children = { prompt, size, opacity, new TextBlock { Text = "Pressure curve" }, curve, tilt, twist,
                    new TextBlock { Text = "Post-correction (%)" }, correction, guidance, apply, status },
            };
        }
    }
}
