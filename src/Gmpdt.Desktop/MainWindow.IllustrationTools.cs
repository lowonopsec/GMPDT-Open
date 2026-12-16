// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool transparentInk;
    private void OnTurnViewLeft(object sender, RoutedEventArgs e) => ReorientView(-1);
    private void OnTurnViewRight(object sender, RoutedEventArgs e) => ReorientView(1);
    private void OnMirrorCanvasView(object sender, RoutedEventArgs e) => ReorientView(0, mirror: true);
    private void OnResetCanvasView(object sender, RoutedEventArgs e) => ReorientView(0);

    private void ReorientView(int turn, bool mirror = false)
    {
        if (activeTab == null || CanvasGestureActive)
        {
            ApplyCanvasOrientation();
            return;
        }
        int before = activeTab.QuarterTurns;
        if (mirror) activeTab.Mirrored = !activeTab.Mirrored;
        else if (turn != 0) activeTab.QuarterTurns = (before + turn + 4) % 4;
        else { activeTab.QuarterTurns = 0; activeTab.Mirrored = false; }
        if ((before & 1) != (activeTab.QuarterTurns & 1) && view.Viewport is { } viewport)
        {
            // The same image point stays under the center as the layout swaps axes.
            double shift = (view.Bounds.Height - view.Bounds.Width) / 2;
            view.RestoreViewport((viewport.Zoom, viewport.PanX + shift, viewport.PanY - shift));
        }
        ApplyCanvasOrientation();
        view.Focus();
    }

    private void ApplyCanvasOrientation()
    {
        // Keep pointer conversion, guides, selection handles and the brush cursor
        // in the same local coordinates. No document pixels or history change.
        bool mirror = activeTab?.Mirrored == true;
        int turns = activeTab?.QuarterTurns ?? 0;
        this.FindControl<MenuItem>("MirrorCanvasView").IsChecked = mirror;
        this.FindControl<LayoutTransformControl>("RasterOrientation").LayoutTransform =
            turns == 0 && !mirror ? null : new TransformGroup
            {
                Children = { new RotateTransform(turns * 90), new ScaleTransform(mirror ? -1 : 1, 1) }
            };
    }
    private PaintTool quickEraserReturn = PaintTool.Brush;
    private sealed class DrawingStats { public long Strokes; }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, DrawingStats> drawingStats = new();

    private async void OnDrawingStatistics(object sender, RoutedEventArgs e)
    {
        if (doc == null) return;
        var card = EditTimelapse.ProjectCard.From(doc);
        long pixels = (long)doc.W * doc.H * doc.Layers.Count;
        string warning = pixels > Ora.ImportLimits.Default.MaxExpandedPixels
            ? "\nThis layer stack exceeds the .gmpdt and .ora pixel limit."
            : pixels > RecoveryStore.MaxLayerPixels ? "\nThis layer stack exceeds the recovery pixel limit." : "";
        await Dialogs.Info(this, "Drawing Statistics",
            $"{doc.W:N0} × {doc.H:N0} px · {doc.Layers.Count} layers · {pixels * 4 / 1048576d:N1} MiB of RGBA pixels\n" +
            $"Single-layer brush, pencil and eraser strokes this session   {drawingStats.GetOrCreateValue(doc).Strokes:N0}\n" +
            $"Editing time recorded by timelapse   {card.EditingLabel}\nTimelapse frames   {card.Frames:N0}" + warning);
    }

    private void OnQuickEraser(object sender, RoutedEventArgs e) => ToggleQuickEraser();
    private void OnTransparentInk(object sender, RoutedEventArgs e) => ToggleTransparentInk();

    private void ToggleQuickEraser()
    {
        if (tool == PaintTool.Eraser) SelectTool((int)quickEraserReturn);
        else
        {
            quickEraserReturn = tool == PaintTool.Pencil ? PaintTool.Pencil : PaintTool.Brush;
            SelectTool((int)PaintTool.Eraser);
        }
    }

    private void ToggleTransparentInk()
    {
        if (painting) FinishStroke();
        if (tool != PaintTool.Brush) SelectTool((int)PaintTool.Brush);
        transparentInk = !transparentInk;
        this.FindControl<ToggleButton>("TransparentInk").IsChecked = transparentInk;
        this.FindControl<MenuItem>("TransparentInkMenu").IsChecked = transparentInk;
        view.Focus();
    }

    private void OnClippedHighlight(object sender, RoutedEventArgs e) => AddClippedPaint(true);
    private void OnClippedShadow(object sender, RoutedEventArgs e) => AddClippedPaint(false);

    private void AddClippedPaint(bool highlight)
    {
        if (doc == null) return;
        FinishPendingOperation();
        if (doc == null) return;
        if ((long)doc.W * doc.H * (doc.Layers.Count + 1) > Ora.ImportLimits.Default.MaxExpandedPixels)
        {
            this.FindControl<TextBlock>("StatusLeft").Text = "Another layer would exceed the .gmpdt and .ora pixel limit.";
            return;
        }
        if (!IllustrationLayers.AddClipped(doc, highlight))
            this.FindControl<TextBlock>("StatusLeft").Text = "Choose a paint layer or a clipping group in one folder.";
    }
}
