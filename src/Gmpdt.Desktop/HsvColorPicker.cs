// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using SkiaSharp;
using Rgb = Avalonia.Media.Color;

namespace PaintClone;

public sealed class HsvColorPicker : Control
{
    private const double Inner = 0.78;
    private static readonly ConditionalWeakTable<Dispatcher, Bitmap> Rings = new();
    private static readonly ImmutablePen OuterMarker = new(0xFF000000u, 3);
    private static readonly ImmutablePen InnerMarker = new(0xFFFFFFFFu, 1.5);
    internal static readonly StyledProperty<bool> UseHueStripProperty =
        AvaloniaProperty.Register<HsvColorPicker, bool>(nameof(UseHueStrip));

    static HsvColorPicker() => AffectsRender<HsvColorPicker>(UseHueStripProperty);

    internal bool UseHueStrip => GetValue(UseHueStripProperty);
    private LinearGradientBrush? hueStripRamp;

    private readonly LinearGradientBrush saturationRamp = Ramp(Colors.White, Colors.Red, false);
    private readonly LinearGradientBrush valueRamp = Ramp(Rgb.FromArgb(0, 0, 0, 0), Colors.Black, true);

    private Rgb color = Colors.Black;
    private double hue, saturation, brightness;
    private IPointer? pointer;
    private bool draggingHue;

    public HsvColorPicker()
    {
        Focusable = true;
        AutomationProperties.SetName(this, "Primary color picker");
        SetModeHelp();
    }

    private void SetModeHelp()
    {
        string hint = (UseHueStrip ? "Strip: hue." : "Ring: hue.") +
            " Square: saturation and brightness. Arrow keys adjust the square; Page Up and Page Down adjust hue. Shift for larger steps.";
        AutomationProperties.SetHelpText(this, hint);
        ToolTip.SetTip(this, hint);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != UseHueStripProperty) return;
        if (pointer is { } captured)
        {
            pointer = null;
            captured.Capture(null);
        }
        SetModeHelp();
    }

    public event EventHandler? ColorChanged;

    // Synchronization from swatches, palette, eyedropper and hex does not emit a user edit.
    public Rgb Color
    {
        get => color;
        set
        {
            // An immediate echo from the host must not quantize the marker or discard hue.
            if (value == color) return;
            color = value;
            var hsv = value.ToHsv();
            if (hsv.S > 0) SetHue(hsv.H);
            saturation = hsv.S;
            brightness = hsv.V;
            InvalidateVisual();
        }
    }

    private void SetHue(double degrees)
    {
        hue = (degrees % 360 + 360) % 360;
        saturationRamp.GradientStops[1].Color = HsvColor.ToRgb(hue: hue, saturation: 1, value: 1, alpha: 1);
    }

    private void Publish()
    {
        InvalidateVisual();
        var next = HsvColor.ToRgb(hue: hue, saturation: saturation, value: brightness, alpha: color.A / 255.0);
        if (next == color) return;
        color = next;
        ColorChanged?.Invoke(this, EventArgs.Empty);
    }

    private static LinearGradientBrush Ramp(Rgb start, Rgb end, bool vertical) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(vertical ? 0 : 1, vertical ? 1 : 0, RelativeUnit.Relative),
        GradientStops = new GradientStops { new GradientStop(start, 0), new GradientStop(end, 1) }
    };

    // One antialiased bitmap per dispatcher, shared across display scales. SV needs only two GPU-friendly
    // gradients, with a single stop changing on hue edits, not a bitmap rebuild per pointer sample.
    private static Bitmap BuildRing()
    {
        const int size = 384;
        const double radius = size / 2.0;
        using var ring = new SKBitmap(size, size);
        ring.Erase(SKColors.Transparent);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double dx = x + 0.5 - radius, dy = y + 0.5 - radius;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            double coverage = Math.Min(radius - distance, distance - Inner * radius) + 0.5;
            if (coverage <= 0) continue;
            var rgb = HsvColor.ToRgb(hue: Angle(dx, dy), saturation: 1, value: 1, alpha: Math.Min(1, coverage));
            ring.SetPixel(x, y, new SKColor(rgb.R, rgb.G, rgb.B, rgb.A));
        }
        using var data = ring.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(data.ToArray());
        return new Bitmap(stream);
    }

    private static double Angle(double x, double y) => (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    private Point Center => new(Bounds.Width / 2, Bounds.Height / 2);
    private double Radius => Math.Min(Bounds.Width, Bounds.Height) / 2;

    public override void Render(DrawingContext context)
    {
        if (UseHueStrip)
        {
            var (value, strip) = RectangularAreas();
            if (value.Width <= 0 || value.Height <= 0) return;
            hueStripRamp ??= new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new GradientStop(Colors.Red, 0),
                    new GradientStop(Colors.Yellow, 1d / 6),
                    new GradientStop(Colors.Lime, 2d / 6),
                    new GradientStop(Colors.Cyan, 3d / 6),
                    new GradientStop(Colors.Blue, 4d / 6),
                    new GradientStop(Colors.Magenta, 5d / 6),
                    new GradientStop(Colors.Red, 1),
                },
            };
            context.DrawRectangle(saturationRamp, null, value);
            context.DrawRectangle(valueRamp, null, value);
            context.DrawRectangle(hueStripRamp, null, strip);
            Marker(context, new Point(strip.Center.X, strip.Y + hue * strip.Height / 360d));
            Marker(context, new Point(value.X + saturation * value.Width, value.Y + (1 - brightness) * value.Height));
            return;
        }

        double r = Radius;
        if (r <= 0) return;
        Point c = Center;
        context.DrawImage(Rings.GetValue(Dispatcher, static _ => BuildRing()), new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
        var square = new Rect(c.X - r / 2, c.Y - r / 2, r, r);
        context.DrawRectangle(saturationRamp, null, square);
        context.DrawRectangle(valueRamp, null, square);
        double a = hue * Math.PI / 180, mid = r * (1 + Inner) / 2;
        Marker(context, new Point(c.X + mid * Math.Cos(a), c.Y + mid * Math.Sin(a)));
        Marker(context, new Point(square.X + saturation * r, square.Y + (1 - brightness) * r));
    }

    private (Rect Value, Rect Strip) RectangularAreas()
    {
        double stripWidth = Math.Min(8, Bounds.Width / 4);
        double height = Math.Max(0, Bounds.Height - 7);
        double valueWidth = Math.Max(0, Bounds.Width - stripWidth - 11);
        return (new Rect(3, 3, valueWidth, height), new Rect(valueWidth + 8, 3, stripWidth, height));
    }

    private static void Marker(DrawingContext context, Point p)
    {
        context.DrawEllipse(null, OuterMarker, p, 3.5, 3.5);
        context.DrawEllipse(null, InnerMarker, p, 3.5, 3.5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (pointer != null || Radius <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Point p = e.GetPosition(this);
        if (UseHueStrip)
        {
            var (value, strip) = RectangularAreas();
            draggingHue = strip.Contains(p);
            if (!draggingHue && !value.Contains(p)) return;
        }
        else
        {
            double x = (p.X - Center.X) / Radius, y = (p.Y - Center.Y) / Radius;
            double d2 = x * x + y * y;
            draggingHue = d2 >= Inner * Inner && d2 <= 1;
            if (!draggingHue && (Math.Abs(x) > 0.5 || Math.Abs(y) > 0.5)) return;
        }
        Focus();
        e.Pointer.Capture(this);
        if (e.Pointer.Captured != this) return;
        pointer = e.Pointer;
        e.Handled = true;
        Pick(p);
    }

    private void Pick(Point p)
    {
        if (UseHueStrip)
        {
            var (value, strip) = RectangularAreas();
            if (value.Width <= 0 || value.Height <= 0) return;
            if (draggingHue) SetHue(Math.Clamp((p.Y - strip.Y) / strip.Height * 360, 0, 359.999));
            else
            {
                saturation = Math.Clamp((p.X - value.X) / value.Width, 0, 1);
                brightness = Math.Clamp(1 - (p.Y - value.Y) / value.Height, 0, 1);
            }
            Publish();
            return;
        }
        if (Radius <= 0) return;
        double x = p.X - Center.X, y = p.Y - Center.Y;
        if (draggingHue)
        {
            if (x == 0 && y == 0) return;
            SetHue(Angle(x, y));
        }
        else
        {
            saturation = Math.Clamp(0.5 + x / Radius, 0, 1);
            brightness = Math.Clamp(0.5 - y / Radius, 0, 1);
        }
        Publish();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer != pointer) return;
        e.Handled = true;
        Pick(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer != pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        e.Handled = true;
        var p = e.GetPosition(this);
        pointer = null;
        e.Pointer.Capture(null);
        Pick(p);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == pointer) pointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if ((e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
        int step = e.KeyModifiers == KeyModifiers.Shift ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left: saturation = Math.Max(0, saturation - step / 100.0); break;
            case Key.Right: saturation = Math.Min(1, saturation + step / 100.0); break;
            case Key.Up: brightness = Math.Min(1, brightness + step / 100.0); break;
            case Key.Down: brightness = Math.Max(0, brightness - step / 100.0); break;
            case Key.PageUp: SetHue(hue + step); break;
            case Key.PageDown: SetHue(hue - step); break;
            default: return;
        }
        e.Handled = true;
        Publish();
    }
}
