// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using System.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private object AppendAutomationLineBoil(JsonElement args)
    {
        var timeline = AnimationFrames;
        int index = args.TryGetProperty("index", out _) ? Integer(args, "index", 0, timeline.Count - 1) : -1;
        if (index < 0 && doc == null) throw new InvalidOperationException("Open a canvas or select a frame.");
        var settings = new LineBoilSettings(Integer(args, "count", 2, 12, 3),
            Integer(args, "fps", 1, 30, 8), Number(args, "amount", 0, 12, 2.3f),
            Number(args, "wavelength", 6, 180, 36), Integer(args, "seed", 0, 999999, 2026),
            Boolean(args, "outline", true));
        settings.Validate();
        int width = index < 0 ? doc.W : timeline[index].Image.Width;
        int height = index < 0 ? doc.H : timeline[index].Image.Height;
        if (settings.Count > timeline.MaximumTweenFrames(width, height))
            throw new InvalidOperationException("Not enough room for these frames.");
        EndInteractions();
        CommitLayerOpacity();
        SyncEditedAnimationCel();
        using var canvas = index < 0 ? CaptureEffectAnimationSource() : null;
        var source = EffectTweenSource.Capture(canvas ?? timeline[index].Image);
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using var staged = AnimationTimeline.RenderLineBoil(source, settings, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            int first = timeline.AppendLineBoil(staged);
            animationProjectActivated = true;
            if (animationTimelineWindow != null) animationTimelineWindow.RefreshFrames(first);
            else RefreshOnionNeighbours();
            return AnimationReport(first, null);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            throw new TimeoutException("Line Boil took too long. Use fewer frames or a smaller canvas.");
        }
    }
}
