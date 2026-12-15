// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Popup brushSizePreviewPopup;
    private BrushSizePreviewRing brushSizePreviewRing;
    private TextBlock brushSizePreviewLabel;
    private DispatcherTimer brushSizePreviewTimer;
    private bool brushSizePreviewDragging;

    private void InitializeBrushSizePreview()
    {
        brushSizePreviewPopup = this.FindControl<Popup>("BrushSizePreviewPopup");
        // Popup children are in the logical tree before their overlay is realized.
        brushSizePreviewRing = this.FindControl<BrushSizePreviewRing>("BrushSizePreviewRing");
        brushSizePreviewLabel = this.FindControl<TextBlock>("BrushSizePreviewLabel");
        var slider = this.FindControl<Slider>("BrushSizeSlider");
        brushSizePreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        brushSizePreviewTimer.Tick += (_, _) =>
        {
            if (!brushSizePreviewDragging) HideBrushSizePreview();
        };
        slider.AddHandler(Thumb.DragStartedEvent, (_, _) =>
        {
            brushSizePreviewDragging = true;
            ShowBrushSizePreview();
        }, handledEventsToo: true);
        slider.AddHandler(Thumb.DragCompletedEvent, (_, _) =>
        {
            brushSizePreviewDragging = false;
            ShowBrushSizePreview();
        }, handledEventsToo: true);
        Deactivated += (_, _) => HideBrushSizePreview();
        Closed += (_, _) => HideBrushSizePreview();
    }

    private void ShowBrushSizePreview()
    {
        if (!IsVisible || windowClosed || view == null || doc == null || painting ||
            !HasWidthOptions || ActivePrecisionPane != null || brushSizePreviewRing == null) return;
        brushSizePreviewPopup.IsOpen = true;
        RefreshBrushSizePreview();
        brushSizePreviewTimer.Stop();
        brushSizePreviewTimer.Start();
    }

    private void RefreshBrushSizePreview()
    {
        if (brushSizePreviewPopup?.IsOpen != true || view == null) return;
        double diameter = brushSize * view.Zoom;
        bool cropped = diameter > BrushSizePreviewRing.MaxUncroppedDiameter;
        brushSizePreviewRing.SetDiameter(diameter);
        brushSizePreviewLabel.Text = cropped ? $"{brushSize:0.##} px · cropped" : $"{brushSize:0.##} px";
    }

    private void HideBrushSizePreview()
    {
        brushSizePreviewDragging = false;
        brushSizePreviewTimer?.Stop();
        if (brushSizePreviewPopup != null) brushSizePreviewPopup.IsOpen = false;
    }
}

/// <summary>One unclamped brush footprint in canvas screen units, never rescaled to fit the chip.</summary>
internal sealed class BrushSizePreviewRing : Control
{
    internal const double MaxUncroppedDiameter = 120;
    private static readonly Pen Outline = new(Brushes.White, 1);
    private static readonly Pen Contrast = new(Brushes.Black, 3);
    private static readonly IBrush Guide = new SolidColorBrush(Color.FromArgb(105, 125, 125, 125));
    internal double Diameter { get; private set; }

    internal void SetDiameter(double diameter)
    {
        Diameter = diameter;
        Height = Math.Clamp(diameter + 12, 44, 132);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Diameter <= 0 || !double.IsFinite(Diameter) || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var clip = new Rect(Bounds.Size);
        var radius = Diameter / 2;
        // For very large tips show the actual upper arc instead of an empty crop,
        // keeping the same radius the brush uses on the canvas.
        bool cropped = Diameter > MaxUncroppedDiameter;
        var center = new Point(clip.Width / 2, cropped ? radius + 7 : clip.Height / 2);
        using var _ = context.PushClip(clip);
        if (cropped) context.DrawRectangle(null, new Pen(Guide, 1, DashStyle.Dash), clip.Deflate(2));
        context.DrawEllipse(null, Contrast, center, radius, radius);
        context.DrawEllipse(null, Outline, center, radius, radius);
    }
}
