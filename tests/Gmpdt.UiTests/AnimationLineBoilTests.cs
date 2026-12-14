// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationLineBoilTests
{
    private static readonly LineBoilSettings Defaults = new(3, 8, 2.3, 36, 2026, true);

    private static SD.Bitmap Artwork()
    {
        var bitmap = Px.Make(72, 54);
        int[] pixels = new int[72 * 54];
        for (int y = 10; y < 44; y++)
        for (int x = 11; x < 61; x++)
            pixels[y * 72 + x] = unchecked((int)0xffe73377);
        Px.Set(bitmap, pixels);
        return bitmap;
    }

    [AvaloniaFact]
    public void DeterministicPeriodicMotionPreservesSourceAndDoesNotDarkenAlphaEdges()
    {
        using var input = Artwork();
        var source = EffectTweenSource.Capture(input);
        var first = LineBoil.Render(source.Pixels, source.Width, source.Height, Defaults, 0, default);
        var second = LineBoil.Render(source.Pixels, source.Width, source.Height, Defaults, 1, default);
        var wrapped = LineBoil.Render(source.Pixels, source.Width, source.Height, Defaults, Defaults.Count, default);
        Assert.False(first.SequenceEqual(second));
        Assert.False(first.SequenceEqual(LineBoil.Render(source.Pixels, source.Width, source.Height,
            Defaults with { Seed = 7 }, 0, default)));
        Assert.Equal(first, wrapped);
        Assert.Equal(source.Pixels, Px.Get(input));
        Assert.Equal(source.Pixels, LineBoil.Render(source.Pixels, source.Width, source.Height, Defaults with { Amount = 0 }, 1, default));
        Assert.Equal(source.Pixels[24 * 72 + 30], first[24 * 72 + 30]);
        var edges = first.Where(p => (uint)p >> 24 is > 0 and < 255).ToArray();
        Assert.NotEmpty(edges);
        Assert.All(edges, pixel => Assert.Equal(0xe73377, pixel & 0xffffff));
        Assert.Equal(0, first[0]);
    }

    [AvaloniaFact]
    public void StagesFramesAndRoundTripsProjectAndApngWithoutChangingTheOriginal()
    {
        using var input = Artwork();
        using var timeline = new AnimationTimeline();
        timeline.Add(input, 240);
        var source = EffectTweenSource.Capture(input);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimationTimeline.RenderLineBoil(source, Defaults, new CancellationToken(canceled: true)));
        using var staged = AnimationTimeline.RenderLineBoil(source, Defaults, default);
        Assert.Equal(1, timeline.AppendLineBoil(staged));
        Assert.Equal(0, staged.Count);
        Assert.Equal(4, timeline.Count);
        Assert.Equal(240, timeline[0].Delay);
        Assert.Equal(source.Pixels, Px.Get(timeline[0].Image));
        var directory = Directory.CreateTempSubdirectory("gmpdt-boil-test-");
        try
        {
            string project = Path.Combine(directory.FullName, "boil.gmpanim");
            string path = Path.Combine(directory.FullName, "boil.png");
            AnimationTimeline.SaveProject(project, timeline);
            using var loaded = AnimationTimeline.LoadProject(project);
            AnimationTimeline.ExportApng(path, loaded);
            using var decoded = new AnimationTimeline();
            Assert.Equal(4, AnimationTimeline.ImportApng(path, decoded));
            for (int i = 1; i < 4; i++)
            {
                Assert.Equal(125, loaded[i].Delay);
                Assert.Equal(125, decoded[i].Delay);
                // RGB channels at low alpha can round during decoder premultiplication.
                int[] expected = Px.Get(timeline[i].Image), actual = Px.Get(decoded[i].Image);
                for (int p = 0; p < expected.Length; p++)
                {
                    int alpha = (int)((uint)expected[p] >> 24);
                    Assert.Equal(alpha, (int)((uint)actual[p] >> 24));
                    for (int shift = 0; shift <= 16; shift += 8)
                    {
                        int channelDelta = Math.Abs(((expected[p] >> shift) & 255) - ((actual[p] >> shift) & 255));
                        Assert.InRange(channelDelta * alpha / 255d, 0, 2);
                    }
                }
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task TimelineCommandPreviewsLoopsAndCancelDoesNotAppendFrames()
    {
        var editor = new MainWindow();
        editor.Show();
        try
        {
            using var input = Artwork();
            editor.AnimationFrames.Add(input);
            editor.ShowAnimationTimeline();
            var timeline = Assert.Single(editor.OwnedWindows);
            Click(timeline, "Line boil…");
            var dialog = Assert.Single(timeline.OwnedWindows);
            var image = dialog.GetLogicalDescendants().OfType<Image>().Single();
            await WaitFor(() => image.Source != null);
            var first = image.Source;
            await WaitFor(() => image.Source != null && image.Source != first);
            Click(dialog, "Cancel");
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(1, editor.AnimationFrames.Count);
            Click(timeline, "Line boil…");
            dialog = Assert.Single(timeline.OwnedWindows);
            Click(dialog, "Add frames");
            await WaitFor(() => editor.AnimationFrames.Count == 4);
            Assert.Equal(Px.Get(input), Px.Get(editor.AnimationFrames[0].Image));
            Assert.Equal(125, editor.AnimationFrames[3].Delay);
            editor.AnimationFrames.MarkSaved();
        }
        finally
        {
            editor.CloseAnimationTimeline();
            editor.Close();
        }
    }

    private static void Click(Window window, string caption) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, caption))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitFor(Func<bool> condition)
    {
        var stop = DateTime.UtcNow.AddSeconds(8);
        while (!condition() && DateTime.UtcNow < stop) await Task.Delay(20);
        Assert.True(condition());
    }
}
