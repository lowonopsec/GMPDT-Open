// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

[Collection("Architecture benchmark serial")]
public sealed class ArchitectureViewportBenchmarks
{
    [AvaloniaFact]
    public void ProfileHeadlessViewport()
    {
        var path = Environment.GetEnvironmentVariable("GMPDT_BENCH_VIEWPORT_OUTPUT");
        if (string.IsNullOrWhiteSpace(path)) return;
#if DEBUG
        throw new InvalidOperationException("Build the benchmark in Release mode.");
#endif
        int edge = ReadInt("GMPDT_BENCH_EDGE", 2048), count = ReadInt("GMPDT_BENCH_SAMPLES", 25);
        if (edge is < 128 or > 16000 || count is < 5 or > 1000)
            throw new ArgumentOutOfRangeException("Benchmark parameters");
        using var doc = new Document(edge, edge);
        doc.Layers.Add(new Layer(edge, edge, "Ground"));
        doc.Layers.Add(new Layer(edge, edge, "Ink"));
        using (var g = SD.Graphics.FromImage(doc.Layers[0].Bmp)) g.Clear(SD.Color.PeachPuff);
        using (var g = SD.Graphics.FromImage(doc.Layers[1].Bmp))
            g.FillRectangle(SD.Brushes.Red, edge / 3, edge / 3, edge / 3, edge / 3);

        var view = new DocumentView { Document = doc };
        var window = new Window { Width = 960, Height = 640, Content = view };
        var results = new List<object>();
        var anchor = new Point(480, 320);
        double fit = Math.Min(.9, 610.0 / edge);
        try
        {
            window.Show();
            Center(fit);
            Measure("headless-zoom-at-fit", i => view.ZoomAt(anchor, i % 2 == 0 ? 1.2 : 1 / 1.2));
            Center(.5);
            Measure("headless-pan-at-50pct", i =>
                view.RestoreViewport((.5, anchor.X - edge * .25 + i % 9, anchor.Y - edge * .25 - i % 7)));
            Center(fit);
            Measure("headless-edit-and-redraw-at-fit", i =>
            {
                int x = edge / 2 + i % 9;
                doc.Active.Bmp.SetPixel(x, edge / 2, i % 2 == 0 ? SD.Color.Blue : SD.Color.Red);
                doc.Touch(new SD.Rectangle(x, edge / 2, 1, 1));
                view.RefreshFromDocument();
            });
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            version = 1, backend = "Avalonia headless Skia capture, not physical presentation", source =
                Environment.GetEnvironmentVariable("GMPDT_BENCH_TREE"), size = edge, layers = 2, viewport = "960x640",
            rows = results
        }, new JsonSerializerOptions { WriteIndented = true }));

        void Center(double zoom) => view.RestoreViewport((zoom, anchor.X - edge * zoom / 2, anchor.Y - edge * zoom / 2));
        void Step(Action<int> action, int i)
        {
            action(i);
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            if (frame is null || frame.PixelSize.Width == 0) throw new InvalidOperationException("No frame rendered.");
        }
        void Measure(string name, Action<int> action)
        {
            for (int i = 0; i < 4; i++) Step(action, i);
            var raw = new double[count];
            for (int i = 0; i < count; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Step(action, i);
                raw[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            var sorted = raw.OrderBy(x => x).ToArray();
            double P(double p) => sorted[(int)Math.Ceiling(count * p) - 1];
            results.Add(new { operation = name, samples = count, medianMs = P(.5), p95Ms = P(.95), p99Ms = P(.99),
                rawMilliseconds = raw });
        }
    }

    private static int ReadInt(string name, int fallback) =>
        int.Parse(Environment.GetEnvironmentVariable(name) ?? fallback.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
}
