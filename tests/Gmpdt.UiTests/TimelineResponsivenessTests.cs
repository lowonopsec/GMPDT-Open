// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Avalonia.Headless;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class TimelineResponsivenessTests
{
    [AvaloniaFact]
    public void DurationSpinnerUpdatesOneCaptionAndKeepsSelectionUntilPlaybackChanges()
    {
        var editor = new MainWindow();
        editor.Show();
        var model = editor.AnimationFrames;
        try
        {
            using var frame = Px.Make(4, 4);
            for (int i = 0; i < AnimationTimeline.MaxFrames; i++)
                model.Add(frame, 100);
            model.MarkSaved();
            editor.ShowAnimationTimeline();
            var timeline = Assert.IsType<AnimationTimelineWindow>(Assert.Single(editor.OwnedWindows));
            var children = timeline.GetLogicalDescendants().ToArray();
            var delay = Assert.Single(children.OfType<NumericUpDown>(), c => AutomationProperties.GetName(c) == "Duration (ms)");
            var list = Assert.Single(children.OfType<ListBox>(), c => AutomationProperties.GetName(c) == "Timeline frames");
            list.SelectedIndex = 120;
            var source = list.ItemsSource;
            var selected = Assert.IsAssignableFrom<INotifyPropertyChanged>(list.SelectedItem);
            int changes = 0;
            selected.PropertyChanged += (_, _) => changes++;
            delay.Value = 110;
            delay.Value = 120;
            Assert.Same(source, list.ItemsSource);
            Assert.Same(selected, list.SelectedItem);
            Assert.Equal(2, changes);
            Assert.Equal(120, list.SelectedIndex);
            list.ScrollIntoView(120);
            using (timeline.CaptureRenderedFrame()) { }
            Assert.Contains(list.GetVisualDescendants().OfType<TextBlock>(), c => c.Text == "Frame 121 · 120 ms");
            Assert.True(model.IsModified);
            Assert.Equal(120, model[120].Delay);
            Assert.Equal(100, model[121].Delay);

            timeline.PlayPreview();
            timeline.AdvancePlayback(120);
            Assert.Equal(121, timeline.PreviewIndex);
            delay.Value = 190;
            Assert.False(timeline.IsPreviewPlaying);
            Assert.Equal(120, timeline.PreviewIndex);
            Assert.Equal("Frame 121 · 190 ms", list.SelectedItem.ToString());
            Assert.Equal(100, model[121].Delay);
        }
        finally
        {
            model.MarkSaved();
            editor.Close();
        }
    }

    [AvaloniaFact]
    public void PlaybackSchedulesTheRemainingHoldAfterEarlyLateAndWrappingTicks()
    {
        var editor = new MainWindow();
        editor.Show();
        var model = editor.AnimationFrames;
        try
        {
            using var frame = Px.Make(4, 4);
            model.Add(frame, 20);
            model.Add(frame, 60000);
            editor.ShowAnimationTimeline();
            var timeline = Assert.IsType<AnimationTimelineWindow>(Assert.Single(editor.OwnedWindows));
            timeline.PlayPreview();
            Assert.Equal(1, timeline.AdvancePlayback(19));
            Assert.Equal(60000, timeline.AdvancePlayback(20));
            Assert.Equal(1, timeline.AdvancePlayback(60019));
            Assert.Equal(20, timeline.AdvancePlayback(60020));
            Assert.Equal(59993, timeline.AdvancePlayback(120067));
            Assert.Equal(1, timeline.PreviewIndex);
            timeline.PausePreview();
            Assert.Equal(0, timeline.AdvancePlayback(120068));
            timeline.PlayPreview();
            Assert.Equal(60000, timeline.AdvancePlayback(0));
            Assert.Equal(20, timeline.AdvancePlayback(60000));
        }
        finally
        {
            model.MarkSaved();
            editor.Close();
        }
    }

    [AvaloniaFact]
    public void OnionSkinMatchesDecodedPngWithoutChangingSourcePixels()
    {
        // Exercise every alpha byte and uneven row widths, including hidden RGB.
        var editor = new MainWindow();
        try
        {
            using var image = Px.Make(257, 5);
            var pixels = Enumerable.Range(0, image.Width * image.Height)
                .Select(i => (i << 24) | ((i / 256) switch
                {
                    0 => 0, 1 => 0xffffff, 2 => 0x123456, 3 => 0xbcedfa, _ => 0xfe2005,
                })).ToArray();
            Px.Set(image, pixels);
            var options = OnionViewOptions.Default;
            foreach (int tint in new[] { options.PreviousRgb, options.NextRgb, options.FirstRgb })
            {
                using var reference = Px.Make(image.Width, image.Height);
                Px.Set(reference, pixels.Select(p => MainWindow.OnionPixel(p, tint, options.Opacity, options.RemoveWhite)).ToArray());
                using var png = new MemoryStream();
                reference.Save(png, SD.Imaging.ImageFormat.Png);
                png.Position = 0;
                using var expected = new Bitmap(png);
                using var actual = editor.MakeOnionGhost(image, tint);
                Assert.Equal(DisplayPixels(expected), DisplayPixels(actual));
                Assert.Equal(pixels, Px.Get(image));
            }
        }
        finally { editor.Close(); }
    }

    private static int[] DisplayPixels(Bitmap bitmap)
    {
        using var target = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var frame = target.Lock();
        bitmap.CopyPixels(frame);
        var pixels = new int[frame.Size.Width * frame.Size.Height];
        for (int y = 0; y < frame.Size.Height; y++)
            Marshal.Copy(frame.Address + y * frame.RowBytes, pixels, y * frame.Size.Width, frame.Size.Width);
        return pixels;
    }
}
