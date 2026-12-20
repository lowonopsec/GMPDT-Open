// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationEffectTweenTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("gmpdt-tween-tests-");
    public void Dispose() => temp.Delete(recursive: true);
    private string FilePath(string filename) => Path.Combine(temp.FullName, filename);

    private static SD.Bitmap Artwork()
    {
        var bitmap = Px.Make(36, 24);
        Px.Set(bitmap, Enumerable.Range(0, 36 * 24).Select(i => (i % 36) switch
        {
            < 8 => unchecked((int)0xffff8272),
            < 16 => unchecked((int)0xff09cfeb),
            < 24 => unchecked((int)0xff9788ff),
            _ => unchecked((int)0xff263440),
        }).ToArray());
        return bitmap;
    }

    [Fact]
    public void InteriorKeysRespectHoldsAndSurviveProjectRoundTrip()
    {
        int[] holds = [50, 150, 100, 100, 200];
        var settings = new EffectTweenSettings("Chromatic Aberration", 0, 4, EffectTweenEasing.Linear, 5, 100,
            Keys: [new(2, 12)], Elapsed: true);
        Assert.Equal(3, settings.ValueAt(.25, true, holds));
        Assert.Equal(12, settings.ValueAt(.5, true, holds));
        Assert.Equal(8, settings.ValueAt(.75, true, holds));
        var stepped = settings with { Stepped = true };
        Assert.Equal(0, stepped.ValueAt(.25, true));
        Assert.Equal(12, stepped.ValueAt(.5, true));
        Assert.Equal(12, stepped.ValueAt(.75, true));
        Assert.Equal(4, stepped.ValueAt(1, true));
        Assert.Throws<InvalidDataException>(() => (settings with { Keys = [new(1, 5), new(1, 7)] }).Validate());
        using var artwork = Artwork();
        var source = EffectTweenSource.Capture(artwork);
        using var timeline = AnimationTimeline.RenderTween(source, settings, default, holds);
        var path = FilePath("interior.gmpanim");
        AnimationTimeline.SaveProject(path, timeline);
        using var loaded = AnimationTimeline.LoadProject(path);
        var restored = loaded.EditableTweenAt(2).Value.Segment.Settings;
        Assert.Equal(settings.Keys, restored.Keys);
        Assert.True(restored.Elapsed);
        Assert.Equal(holds, Enumerable.Range(0, 5).Select(i => loaded[i].Delay));
        using var expected = source.Render(settings, settings.Validate(), .25, default, holds);
        Assert.Equal(Px.Get(expected), Px.Get(loaded[1].Image));
    }

    [AvaloniaFact]
    public void ProjectRetainsTwoKeyframesAndTheOriginalSourceForFurtherEdits()
    {
        var settings = new EffectTweenSettings("Chromatic Aberration", 0, 12, EffectTweenEasing.Linear, 5, 120);
        using var source = Artwork();
        var original = Px.Get(source);
        using var timeline = new AnimationTimeline();
        timeline.Add(source, 300); // unrelated frame must not be replaced
        using var staged = AnimationTimeline.RenderTween(EffectTweenSource.Capture(source), settings, default);
        Assert.Equal(1, timeline.CommitTween(staged, null));
        Assert.Equal(0, staged.Count);
        Assert.Equal(original, Px.Get(timeline[1].Image));
        Assert.NotEqual(original, Px.Get(timeline[5].Image));
        Assert.Equal(original, Px.Get(source));
        var effect = settings.Validate();
        using (var midpoint = EffectTweenSource.Capture(source).Render(settings, effect, .5, default))
            Assert.Equal(Px.Get(midpoint), Px.Get(timeline[3].Image));
        Assert.Equal(3, (settings with { End = 20, Easing = EffectTweenEasing.SmoothStep }).ValueAt(.25, true));

        string projectPath = FilePath("editable-keyframes.gmpanim");
        AnimationTimeline.SaveProject(projectPath, timeline);
        using var loaded = AnimationTimeline.LoadProject(projectPath);
        var clip = loaded.EditableTweenAt(3).Value;
        Assert.Equal(1, clip.Start);
        Assert.Equal(settings, clip.Segment.Settings);
        var savedSource = EffectTweenSource.Restore(clip.Segment.SourcePng);
        Assert.Equal(original, savedSource.Pixels);
        Assert.Equal(Px.Get(timeline[5].Image), Px.Get(loaded[5].Image));

        using var replacement = AnimationTimeline.RenderTween(savedSource,
            settings with { End = 7, Count = 3, Delay = 200 }, default);
        Assert.Equal(1, loaded.CommitTween(replacement, clip.Segment));
        Assert.Equal(4, loaded.Count);
        Assert.Equal(300, loaded[0].Delay);
        Assert.Equal(200, loaded[3].Delay);
        Assert.NotEqual(Px.Get(timeline[5].Image), Px.Get(loaded[3].Image));

        string outApng = FilePath("effect.png"), outGif = FilePath("effect.gif");
        AnimationTimeline.ExportApng(outApng, loaded);
        AnimationTimeline.ExportGif(outGif, loaded);
        using var decoded = new AnimationTimeline();
        using var gif = new AnimationTimeline();
        Assert.Equal(4, AnimationTimeline.ImportApng(outApng, decoded));
        Assert.Equal(4, AnimationTimeline.ImportGif(outGif, gif));
        Assert.Equal(Px.Get(loaded[3].Image), Px.Get(decoded[3].Image));
        Assert.Equal(200, decoded[3].Delay);
    }

    [AvaloniaFact]
    public void CancelledOrInvalidTweenDoesNotAlterTimelineAndFixedSeedRepeats()
    {
        using var artwork = Artwork();
        var input = EffectTweenSource.Capture(artwork);
        var range = new EffectTweenSettings("CRT Signal Damage", 1, 16, EffectTweenEasing.SmoothStep, 4, 100);
        using var timeline = new AnimationTimeline();
        timeline.Add(artwork);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimationTimeline.RenderTween(input, range, new CancellationToken(canceled: true)));
        Assert.Throws<InvalidDataException>(() =>
            AnimationTimeline.RenderTween(input, range with { End = double.NaN }, default));
        Assert.Throws<InvalidDataException>(() =>
            AnimationTimeline.RenderTween(input, range with { Effect = "Nonexistent effect" }, default));
        Assert.Equal(1, timeline.Count);
        using var first = AnimationTimeline.RenderTween(input, range, default);
        using var second = AnimationTimeline.RenderTween(input, range, default);
        Assert.Equal(Px.Get(first[2].Image), Px.Get(second[2].Image));

        timeline.CommitTween(first, null);
        Assert.NotNull(timeline.EditableTweenAt(2));
        timeline.Replace(2, artwork);
        Assert.Null(timeline.EditableTweenAt(1));
        Assert.Null(timeline.EditableTweenAt(3));
    }

    [AvaloniaFact]
    public void EffectsWithoutNumericParametersCanFadeAndMissingPluginsCannotRender()
    {
        using var artwork = Artwork();
        var input = EffectTweenSource.Capture(artwork);
        var range = new EffectTweenSettings("Invert Colors", 0, 100, EffectTweenEasing.Linear, 3, 100,
            EffectTweenSettings.Strength);
        using var timeline = AnimationTimeline.RenderTween(input, range, default);
        int original = input.Pixels[0];
        int reversed = (original & unchecked((int)0xff000000)) | (~original & 0xffffff);
        Assert.Equal(original, timeline[0].Image.GetPixel(0, 0).ToArgb());
        Assert.Equal(Px.Lerp(original, reversed, 128), timeline[1].Image.GetPixel(0, 0).ToArgb());
        Assert.Equal(reversed, timeline[2].Image.GetPixel(0, 0).ToArgb());
        string file = FilePath("strength.gmpanim");
        AnimationTimeline.SaveProject(file, timeline);
        using var loaded = AnimationTimeline.LoadProject(file);
        Assert.Equal(range, loaded.EditableTweenAt(1).Value.Segment.Settings);

        var missing = range with { Effect = "test.missing/preview", Plugin = true };
        missing.ValidateSaved(allowUnavailablePlugin: true);
        Assert.Throws<InvalidDataException>(() => AnimationTimeline.RenderTween(input, missing, default));
        Assert.Throws<InvalidDataException>(() =>
            (missing with { Count = 1 }).ValidateSaved(allowUnavailablePlugin: true));
    }

    [AvaloniaFact]
    public async Task TimelineDialogCreatesPreviewsAndReopensExistingKeyframes()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            using var input = Artwork();
            window.AnimationFrames.Add(input);
            window.ShowAnimationTimeline();
            var timelineWindow = Assert.Single(window.OwnedWindows);
            Click(timelineWindow, "Animate effect…");
            var dialog = Assert.Single(timelineWindow.OwnedWindows);
            var catalog = dialog.GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => AutomationProperties.GetName(control) == "Animated effect");
            Assert.True(catalog.ItemCount > 3);
            Assert.Contains(catalog.Items, item => item.ToString() == "Film Grain");
            var endKey = dialog.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Last keyframe");
            var image = dialog.GetLogicalDescendants().OfType<Image>().Single();
            endKey.Value = 11;
            await WaitFor(() => image.Source != null);
            Click(dialog, "Add frames");
            await WaitFor(() => window.AnimationFrames.Count == 13);
            Assert.Equal(0, window.AnimationFrames.EditableTweenAt(1).Value.Segment.Settings.Start);
            Assert.Equal(11, window.AnimationFrames.EditableTweenAt(1).Value.Segment.Settings.End);
            Click(timelineWindow, "Animate effect…");
            await WaitFor(() => timelineWindow.OwnedWindows.Count() == 1);
            var reopened = Assert.Single(timelineWindow.OwnedWindows);
            Assert.Equal("Edit effect keyframes", reopened.Title);
            var endAgain = reopened.GetLogicalDescendants().OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Last keyframe");
            Assert.Equal(11m, endAgain.Value);
            Click(reopened, "Cancel");
            Assert.Equal(13, window.AnimationFrames.Count);
            window.AnimationFrames.MarkSaved();
        }
        finally
        {
            window.CloseAnimationTimeline();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task UpdatingKeyframesPreservesIndividualHoldsAndCanResetThemExplicitly()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            using var artwork = Artwork();
            var timeline = window.AnimationFrames;
            timeline.Add(artwork, 300);
            var settings = new EffectTweenSettings("Invert Colors", 0, 100, EffectTweenEasing.Linear, 3, 90,
                EffectTweenSettings.Strength);
            using var staged = AnimationTimeline.RenderTween(EffectTweenSource.Capture(artwork), settings, default);
            int first = timeline.CommitTween(staged, null);
            timeline.SetDelay(first, 50);
            timeline.SetDelay(first + 1, 140);
            timeline.SetDelay(first + 2, 210);
            int[] timing = [300, 50, 140, 210];
            window.ShowAnimationTimeline();
            var timelineWindow = Assert.Single(window.OwnedWindows);
            var rows = Assert.Single(timelineWindow.GetLogicalDescendants().OfType<ListBox>());
            rows.SelectedIndex = first + 1;

            Click(timelineWindow, "Animate effect…");
            await WaitFor(() => timelineWindow.OwnedWindows.Count() == 1);
            var dialog = Assert.Single(timelineWindow.OwnedWindows);
            var keep = FindHoldOption(dialog);
            var duration = FindDuration(dialog);
            var count = Assert.Single(dialog.GetLogicalDescendants().OfType<NumericUpDown>(),
                control => AutomationProperties.GetName(control) == "Frames");
            Assert.True(keep.IsChecked);
            Assert.False(duration.IsEnabled);
            count.Value = 4;
            Assert.False(keep.IsEnabled);
            Assert.True(duration.IsEnabled);
            count.Value = 3;
            Assert.True(keep.IsEnabled);
            Assert.False(duration.IsEnabled);
            var last = Assert.Single(dialog.GetLogicalDescendants().OfType<NumericUpDown>(),
                control => AutomationProperties.GetName(control) == "Last keyframe");
            last.Value = 60;
            Click(dialog, "Update frames");
            await WaitFor(() => timeline.EditableTweenAt(first)?.Segment.Settings.End == 60);
            Assert.Equal(timing, Enumerable.Range(0, timeline.Count).Select(i => timeline[i].Delay));

            int original = artwork.GetPixel(0, 0).ToArgb();
            int inverted = (original & unchecked((int)0xff000000)) | (~original & 0xffffff);
            Assert.Equal(original, timeline[first].Image.GetPixel(0, 0).ToArgb());
            Assert.Equal(Px.Lerp(original, inverted, 153), timeline[first + 2].Image.GetPixel(0, 0).ToArgb());
            Assert.Equal(300, timeline[0].Delay);

            string project = FilePath("custom-holds.gmpanim"), apng = FilePath("custom-holds.png");
            AnimationTimeline.SaveProject(project, timeline);
            using var loaded = AnimationTimeline.LoadProject(project);
            Assert.Equal(timing, Enumerable.Range(0, loaded.Count).Select(i => loaded[i].Delay));
            Assert.Equal(60, loaded.EditableTweenAt(first)!.Value.Segment.Settings.End);
            AnimationTimeline.ExportApng(apng, loaded);
            using var output = new AnimationTimeline();
            Assert.Equal(4, AnimationTimeline.ImportApng(apng, output));
            Assert.Equal(timing, Enumerable.Range(0, output.Count).Select(i => output[i].Delay));
            Assert.Equal(Px.Get(timeline[first + 2].Image), Px.Get(output[first + 2].Image));

            Click(timelineWindow, "Animate effect…");
            await WaitFor(() => timelineWindow.OwnedWindows.Count() == 1);
            dialog = Assert.Single(timelineWindow.OwnedWindows);
            FindHoldOption(dialog).IsChecked = false;
            duration = FindDuration(dialog);
            Assert.True(duration.IsEnabled);
            duration.Value = 120;
            Click(dialog, "Update frames");
            await WaitFor(() => timeline[first].Delay == 120);
            Assert.Equal(new[] { 300, 120, 120, 120 }, Enumerable.Range(0, timeline.Count).Select(i => timeline[i].Delay));
            Assert.Equal(Px.Get(output[first + 2].Image), Px.Get(timeline[first + 2].Image));

            for (int i = first; i < timeline.Count; i++) timeline.SetDelay(i, 175);
            Click(timelineWindow, "Animate effect…");
            await WaitFor(() => timelineWindow.OwnedWindows.Count() == 1);
            dialog = Assert.Single(timelineWindow.OwnedWindows);
            Assert.False(FindHoldOption(dialog).IsVisible);
            Assert.Equal(175m, FindDuration(dialog).Value);
            Click(dialog, "Cancel");
            Assert.Equal(new[] { 300, 175, 175, 175 }, Enumerable.Range(0, timeline.Count).Select(i => timeline[i].Delay));

            timeline.MarkSaved();
        }
        finally
        {
            window.AnimationFrames.MarkSaved();
            window.CloseAnimationTimeline();
            window.Close();
        }
    }

    private static CheckBox FindHoldOption(Window dialog) =>
        Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(),
            control => Equals(control.Content, "Keep individual frame durations"));

    private static NumericUpDown FindDuration(Window dialog) =>
        Assert.Single(dialog.GetLogicalDescendants().OfType<NumericUpDown>(),
            control => AutomationProperties.GetName(control) == "Frame duration (ms)");

    private static void Click(Window window, string caption) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, caption))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitFor(Func<bool> condition)
    {
        var stop = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < stop) await Task.Delay(20);
        Assert.True(condition(), "The effect animation dialog did not reach the expected state.");
    }
}
