// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using Avalonia;
using Avalonia.Input;
using PaintClone.FieldLab;

namespace PaintClone;

internal sealed partial class FieldLabWindow
{
    private IPointer? drawing;
    private bool erasing;
    private Point? previous;
    private int[] Donor => original.IsChecked == true || round == null ? samples.Pixels : round.Chosen.Pixels;

    private void SuggestOrMark()
    {
        if (round == null || drawing != null) return;
        if (suggestion < 0)
        {
            suggestion = Disagreement.Suggest(samples, round.Atlas, targets);
            if (suggestion < 0)
            {
                match.Text = "No disagreement on unmarked pixels.";
                return;
            }
            suggest.Content = "Mark spot";
            PositionRing();
            return;
        }
        Point point = new(suggestion % samples.Width + .5, suggestion / samples.Width + .5);
        Snapshot();
        erasing = false;
        previous = null;
        Paint(point, keepExisting: true);
    }

    private void HideSuggestion()
    {
        suggestion = -1;
        ring.IsVisible = false;
        suggest.Content = "Suggest spot";
    }

    private void PositionRing()
    {
        if (suggestion < 0) return;
        double scale = Math.Min(stage.Bounds.Width / samples.Width, stage.Bounds.Height / samples.Height);
        double side = Math.Max(16, (2 * Disagreement.Radius(samples) + 1) * scale + 6);
        double x = suggestion % samples.Width + .5, y = suggestion / samples.Width + .5;
        ring.Width = ring.Height = side;
        ring.Margin = new Thickness(stage.Bounds.X + (stage.Bounds.Width - side) / 2 + (x - samples.Width * .5) * scale,
            stage.Bounds.Y + (stage.Bounds.Height - side) / 2 + (y - samples.Height * .5) * scale, 0, 0);
        ring.IsVisible = true;
    }

    private void Snapshot()
    {
        HideSuggestion();
        if (strokes.Count == 24) strokes.RemoveAt(0);
        strokes.Add((int[])targets.Clone());
    }

    private void UndoMark()
    {
        if (strokes.Count == 0) return;
        HideSuggestion();
        strokes[^1].CopyTo(targets, 0);
        strokes.RemoveAt(strokes.Count - 1);
        RefreshStage();
    }

    private void BeginStroke(object? sender, PointerPressedEventArgs e)
    {
        if (round == null || drawing != null || search != null) return;
        var p = e.GetCurrentPoint(stage);
        if (!p.Properties.IsLeftButtonPressed && !p.Properties.IsRightButtonPressed) return;
        if (Locate(p.Position) is not Point start) return;
        Snapshot();
        erasing = p.Properties.IsRightButtonPressed;
        drawing = e.Pointer;
        drawing.Capture(stage);
        previous = null;
        Paint(start);
        e.Handled = true;
    }

    private void ContinueStroke(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != drawing) return;
        if (Locate(e.GetPosition(stage)) is Point point) Paint(point);
        else previous = null;
        e.Handled = true;
    }

    private void EndStroke(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != drawing) return;
        if (Locate(e.GetPosition(stage)) is Point point) Paint(point);
        drawing = null;
        e.Pointer.Capture(null);
        RefreshStage();
        e.Handled = true;
    }

    // Ignore letterboxing and clip both ends of the longest dimension.
    private Point? Locate(Point point)
    {
        double scale = Math.Min(stage.Bounds.Width / samples.Width, stage.Bounds.Height / samples.Height);
        if (scale <= 0) return null;
        double x = (point.X - stage.Bounds.Width * .5) / scale + samples.Width * .5;
        double y = (point.Y - stage.Bounds.Height * .5) / scale + samples.Height * .5;
        return x >= 0 && y >= 0 && x < samples.Width && y < samples.Height ? new Point(x, y) : null;
    }

    private void Paint(Point end, bool keepExisting = false)
    {
        Point start = previous ?? end;
        var delta = end - start;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y))));
        int radius = Disagreement.Radius(samples);
        var donor = Donor;
        for (int j = 1; j <= steps; j++)
        {
            int x = (int)(start.X + delta.X * j / steps);
            int y = (int)(start.Y + delta.Y * j / steps);
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if ((uint)(x + dx) >= samples.Width || (uint)(y + dy) >= samples.Height ||
                    dx * dx + dy * dy > radius * radius) continue;
                int i = (y + dy) * samples.Width + x + dx;
                if (keepExisting && targets[i] != 0) continue;
                targets[i] = erasing || donor[i] >>> 24 == 0 ? 0 : donor[i];
            }
        }
        previous = end;
        RefreshStage();
    }

    private void RefreshStage()
    {
        if (closed || round == null) return;
        var donor = Donor;
        for (int i = 0; i < targets.Length; i++)
        {
            // Dim untouched pixels only during the stroke and in the target inset.
            display[i] = targets[i] != 0 ? targets[i] :
                (donor[i] & ~0xffffff) | ((donor[i] & 0xfcfcfc) >> 2);
        }
        Draw(guide, guideSurface, display);
        if (drawing != null)
        {
            stage.Source = guideSurface;
            stage.InvalidateVisual();
            return;
        }
        stage.Source = stageSurface;
        if (original.IsChecked == true) Draw(stage, stageSurface, inspection.Pixels);
        else
        {
            if (lastInspected != round.Chosen.Genome)
            {
                inspector.Render(round.Chosen.Genome, detailed);
                lastInspected = round.Chosen.Genome;
            }
            Draw(stage, stageSurface, detailed);
        }
        var guidance = new Guidance(samples, targets);
        marks.Text = $"{guidance.Count} marked";
        match.Text = guidance.Count == 0 ? "No color constraints" :
            $"Sample error   {Math.Sqrt(guidance.Error(round.Chosen.Pixels)):0.0} / 255 RMS";
        clear.IsEnabled = guidance.Count > 0;
        undo.IsEnabled = strokes.Count > 0;
    }
}
