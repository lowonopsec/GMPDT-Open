// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia.Controls;

namespace PaintClone;

internal sealed partial class AnimationTimelineWindow
{
    private CheckBox onionToggle;
    internal bool IsPreviewPlaying => timer.IsEnabled;
    internal int PreviewIndex => timeline.Count == 0 ? -1 : current;
    internal void SetOnionToggle(bool enabled) => onionToggle.IsChecked = enabled;
    internal void PlayPreview() => StartPlayback();
    internal void PausePreview() => PausePlayback();
    internal void RefreshFrames(int selected) => RefreshList(selected);
}

public sealed partial class AnimationTimeline
{
    // Decode imports in isolation. Even a codec which adds frames one at a time
    // cannot leave a partial import or replace existing layered cel identities.
    internal void AppendAnimationFile(string path)
    {
        using var staged = new AnimationTimeline();
        if (Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            ImportGif(path, staged);
        else ImportApng(path, staged);
        if (staged.Count == 0) throw new InvalidDataException("No animation frames found.");
        foreach (var frame in staged.frames) Validate(frame.Image);
        ValidateCanvas(staged[0].Image.Width, staged[0].Image.Height, Count + staged.Count);
        frames.AddRange(staged.frames);
        staged.frames.Clear();
        IsModified = true;
    }
}

public sealed partial class MainWindow
{
    private object AutomationAnimation(JsonElement args)
    {
        string action = String(args, "action").ToLowerInvariant();
        var timeline = AnimationFrames;
        int selected = animationTimelineWindow?.PreviewIndex ?? -1;
        string path = null;
        string extension = null;

        switch (action)
        {
            case "status": return AnimationReport(-1, null);
            case "export_video": return BeginAutomationVideoExport(args);
            case "pause":
                animationTimelineWindow?.PausePreview();
                return AnimationReport(selected, null);
            case "onion":
                ApplyAutomationOnion(args);
                return AnimationReport(selected, null);
            case "save": case "open": case "import": case "export":
                path = LocalPath(args);
                extension = Path.GetExtension(path).ToLowerInvariant();
                if (action is "save" or "open" ? extension != ".gmpanim" :
                    extension is not (".gif" or ".png" or ".apng"))
                    throw new ArgumentException("Use .gmpanim for projects or .gif, .png or .apng for animations.");
                if (action is "save" or "export" && File.Exists(path))
                    throw new IOException("Choose a new destination. Animation files are never overwritten.");
                break;
            case "edit": case "replace": case "duplicate": case "move": case "duration": case "delete":
                selected = Integer(args, "index", 0, timeline.Count - 1);
                break;
            case "animate_effect": return AppendAutomationTween(args);
            case "line_boil": return AppendAutomationLineBoil(args);
            case "capture": case "blank": case "play": break;
            default: throw new ArgumentException("Unknown animation action.");
        }
        int to = action == "move" ? Integer(args, "to", 0, timeline.Count - 1) : -1;
        int delay = action is "duration" or "capture" or "blank"
            ? Integer(args, "delayMs", AnimationTimeline.MinimumDelay, AnimationTimeline.MaximumDelay,
                action == "duration" ? null : AnimationTimeline.DefaultDelay) : 0;
        if (action is "capture" or "replace" && doc == null)
            throw new InvalidOperationException("Open a canvas to capture first.");
        if (action is "save" or "export" or "play" && timeline.Count == 0)
            throw new InvalidOperationException("Create at least one frame first.");

        EndInteractions();
        CommitLayerOpacity();
        // Check before syncing: syncing advances the linked cel revision and
        // would otherwise hide an unsaved edit from a replace/delete check.
        if (action == "open")
        {
            if (timeline.IsModified || HasUnsavedAnimationProject)
                throw new InvalidOperationException("Save the animation project before opening another one.");
            using var staged = AnimationTimeline.LoadProject(path);
            ResetAnimationCelLink();
            timeline.AdoptProject(staged);
            animationProjectActivated = true;
            animationTimelineWindow?.RefreshFrames(0);
            return AnimationReport(0, path);
        }
        if (action is "delete" or "replace" &&
            animationCels.TryGetValue(timeline[selected].ArtworkId, out var target) && IsOpenAnimationCel(target) &&
            (CelChanged(target) || target.Document.Dirty))
            throw new InvalidOperationException("Save the animation project before deleting or replacing an edited cel.");

        SyncEditedAnimationCel();
        switch (action)
        {
            case "capture": selected = CaptureEditableAnimationFrame(delay); break;
            case "blank": selected = CreateBlankAnimationCel(delay); break;
            case "edit": EditAnimationCel(selected); break;
            case "replace": CaptureEditableAnimationFrame(timeline[selected].Delay, selected); break;
            case "duplicate": selected = timeline.Duplicate(selected); break;
            case "move":
                // Move() swaps neighbours. Preserve intervening frames' order.
                while (selected != to) selected = timeline.Move(selected, Math.Sign(to - selected));
                break;
            case "duration": timeline.SetDelay(selected, delay); break;
            case "delete":
                Guid id = timeline[selected].ArtworkId;
                timeline.Remove(selected);
                DetachDeletedAnimationCel(id);
                selected = Math.Min(selected, timeline.Count - 1);
                break;
            case "import":
                selected = timeline.Count;
                timeline.AppendAnimationFile(path);
                break;
            case "save":
                AnimationTimeline.SaveProject(path, timeline, overwrite: false);
                MarkAnimationCelsSaved();
                return AnimationReport(selected, path);
            case "export":
                if (extension == ".gif") AnimationTimeline.ExportGif(path, timeline, overwrite: false);
                else AnimationTimeline.ExportApng(path, timeline, overwrite: false);
                return AnimationReport(selected, path);
            case "play":
                if (animationTimelineWindow == null) ShowAnimationTimeline();
                animationTimelineWindow.PlayPreview();
                return AnimationReport(animationTimelineWindow.PreviewIndex, null);
        }
        animationProjectActivated = true;
        if (animationTimelineWindow != null) animationTimelineWindow.RefreshFrames(selected);
        else RefreshOnionNeighbours();
        return AnimationReport(selected, path);
    }

    private object AppendAutomationTween(JsonElement args)
    {
        int sourceIndex = args.TryGetProperty("index", out _) ? Integer(args, "index", 0, AnimationFrames.Count - 1) : -1;
        if (sourceIndex < 0 && doc == null) throw new InvalidOperationException("Open a canvas or supply a frame index.");
        var easing = String(args, "easing", "linear").ToLowerInvariant() switch
        {
            "linear" => EffectTweenEasing.Linear,
            "smoothstep" => EffectTweenEasing.SmoothStep,
            _ => throw new ArgumentException("Use linear or smoothstep easing.")
        };
        // The caller's explicit plugin flag is the only MCP path to a plugin effect.
        string effectKey = String(args, "effect");
        bool allowPlugin = Boolean(args, "plugin", false);
        // PluginHost exposes only packages already enabled against the reviewed digest.
        // This command never refreshes, discovers, installs, or approves plugins. Require
        // a per-call opt-in so MCP cannot execute plugin code accidentally by name alone.
        var effect = Fx.FindEffect(effectKey);
        if (effect?.PluginEffectId != null && !allowPlugin)
            throw new InvalidOperationException("This is a plug-in effect. Pass plugin=true to run this already-enabled, approved effect.");
        if (allowPlugin && effect?.PluginEffectId == null)
            throw new ArgumentException("plugin=true requires an effect key from the enabled plug-in catalog.");
        var settings = new EffectTweenSettings(effectKey, args.GetProperty("start").GetDouble(),
            args.GetProperty("end").GetDouble(), easing, Integer(args, "frameCount", 2, AnimationTimeline.MaxFrames),
            Integer(args, "delayMs", AnimationTimeline.MinimumDelay, AnimationTimeline.MaximumDelay, AnimationTimeline.DefaultDelay),
            Integer(args, "parameterIndex", -1, 512, EffectTweenSettings.Strength), Plugin: allowPlugin);
        settings.ValidateSaved();
        int width = sourceIndex < 0 ? doc.W : AnimationFrames[sourceIndex].Image.Width;
        int height = sourceIndex < 0 ? doc.H : AnimationFrames[sourceIndex].Image.Height;
        if (settings.Count > AnimationFrames.MaximumTweenFrames(width, height))
            throw new InvalidOperationException("Not enough timeline space for these frames.");

        SyncEditedAnimationCel();
        using var canvas = sourceIndex < 0 ? CaptureEffectAnimationSource() : null;
        var source = EffectTweenSource.Capture(canvas ?? AnimationFrames[sourceIndex].Image);
        // The editor automation dispatcher is synchronous. Bound work cooperatively;
        // a timeout must dispose the staged frames, not leave half a segment.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using var staged = AnimationTimeline.RenderTween(source, settings, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            int first = AnimationFrames.CommitTween(staged, null);
            animationProjectActivated = true;
            if (animationTimelineWindow != null) animationTimelineWindow.RefreshFrames(first);
            else RefreshOnionNeighbours();
            return AnimationReport(first, null);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            throw new TimeoutException("Animation rendering took too long. Use fewer frames or a smaller canvas.");
        }
    }

    private void ApplyAutomationOnion(JsonElement args)
    {
        if (!args.TryGetProperty("enabled", out var enabled)) throw new ArgumentException("Missing enabled.");
        bool visible = enabled.GetBoolean();
        var prior = onionViewOptions;
        int Tint(string key, int fallback)
        {
            if (!args.TryGetProperty(key, out _)) return fallback;
            string text = String(args, key);
            if (text.Length != 7 || text[0] != '#' || !text.Skip(1).All(char.IsAsciiHexDigit))
                throw new ArgumentException(key + " must be #RRGGBB.");
            return ColorValue(args, key, fallback) & 0xFFFFFF;
        }
        onionViewOptions = new OnionViewOptions(Boolean(args, "previous", prior.Previous),
            Boolean(args, "next", prior.Next), Boolean(args, "firstFrame", prior.FirstFrame),
            Tint("previousTint", prior.PreviousRgb), Tint("nextTint", prior.NextRgb), Tint("firstTint", prior.FirstRgb),
            args.TryGetProperty("opacityPercent", out _) ? (int)Math.Round(Integer(args, "opacityPercent", 0, 100) * 255m / 100m) : prior.Opacity,
            Boolean(args, "removeWhite", prior.RemoveWhite));
        if (visible && animationTimelineWindow == null) ShowAnimationTimeline();
        if (animationOnionVisible != visible && animationTimelineWindow != null)
            animationTimelineWindow.SetOnionToggle(visible);
        else SetAnimationOnionVisible(visible);
    }

    private object AnimationReport(int index, string path)
    {
        var timeline = AnimationFrames;
        var options = onionViewOptions;
        return new
        {
            count = timeline.Count, index, path, modified = timeline.IsModified || HasUnsavedAnimationProject,
            playing = animationTimelineWindow?.IsPreviewPlaying ?? false,
            previewIndex = animationTimelineWindow?.PreviewIndex ?? -1,
            onion = new
            {
                enabled = animationOnionVisible, previous = options.Previous, next = options.Next,
                firstFrame = options.FirstFrame, removeWhite = options.RemoveWhite,
                opacityPercent = (int)Math.Round(options.Opacity * 100m / 255m),
                previousTint = $"#{options.PreviousRgb:X6}", nextTint = $"#{options.NextRgb:X6}", firstTint = $"#{options.FirstRgb:X6}"
            },
            frames = Enumerable.Range(0, timeline.Count).Select(i =>
            {
                var frame = timeline[i];
                bool open = animationCels.TryGetValue(frame.ArtworkId, out var cel) && IsOpenAnimationCel(cel);
                return new
                {
                    index = i, delayMs = frame.Delay, width = frame.Image.Width, height = frame.Image.Height,
                    layered = frame.Cel != null, tween = frame.Tween != null, open,
                    editing = open && ReferenceEquals(cel.Document, doc),
                    unsavedCel = open && (CelChanged(cel) || cel.Document.Dirty)
                };
            }).ToArray()
        };
    }
}
