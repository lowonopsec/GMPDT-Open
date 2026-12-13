// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationPlaybackTests
{
    [AvaloniaFact]
    public void PlayAndPauseRespectFrameTimingAndKeepOnePreviewSurface()
    {
        var editor = new MainWindow();
        editor.Show();
        var model = editor.AnimationFrames;
        try
        {
            using var frame = Px.Make(24, 24);
            var red = SD.Color.FromArgb(128, 200, 72, 34);
            foreach (var (color, duration) in new[] { (red, 20), (SD.Color.Lime, 60), (SD.Color.Blue, 40) })
            {
                frame.SetPixel(0, 0, color);
                model.Add(frame, duration);
            }
            editor.ShowAnimationTimeline();
            var timeline = Assert.IsType<AnimationTimelineWindow>(Assert.Single(editor.OwnedWindows));
            var children = timeline.GetLogicalDescendants().ToArray();
            var play = Assert.Single(children.OfType<Button>(), b => AutomationProperties.GetName(b) == "Play");
            var pause = Assert.Single(children.OfType<Button>(), b => AutomationProperties.GetName(b) == "Pause");
            var preview = Assert.Single(children.OfType<Image>(), i => AutomationProperties.GetName(i) == "Timeline preview");
            var list = Assert.Single(children.OfType<ListBox>(), l => AutomationProperties.GetName(l) == "Timeline frames");
            Assert.True(play.IsEnabled);
            Assert.False(pause.IsEnabled);

            var surface = Assert.IsType<WriteableBitmap>(preview.Source);
            Assert.Equal(red.ToArgb(), Pixel(surface));
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(play.IsEnabled);
            Assert.True(pause.IsEnabled);
            timeline.AdvancePlayback(19);
            Assert.Equal(red.ToArgb(), Pixel(surface));
            timeline.AdvancePlayback(20);
            Assert.Equal(SD.Color.Lime.ToArgb(), Pixel(surface));
            timeline.AdvancePlayback(356); // Missed ticks and two loops: arrive on blue instead of drifting.
            Assert.Equal(SD.Color.Blue.ToArgb(), Pixel(surface));
            Assert.Same(surface, preview.Source);
            timeline.AdvancePlayback(360);
            Assert.Equal(red.ToArgb(), Pixel(surface));
            timeline.AdvancePlayback(380);
            pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            timeline.AdvancePlayback(100);
            Assert.Equal(SD.Color.Lime.ToArgb(), Pixel(surface));
            Assert.Equal(1, list.SelectedIndex);
            Assert.True(play.IsEnabled);
            Assert.False(pause.IsEnabled);

            Assert.Equal(SD.Color.Lime.ToArgb(), Pixel(surface));
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            timeline.AdvancePlayback(59);
            Assert.Equal(SD.Color.Lime.ToArgb(), Pixel(surface));
            timeline.AdvancePlayback(60);
            Assert.Equal(SD.Color.Blue.ToArgb(), Pixel(surface));
            list.SelectedIndex = 2;
            Assert.True(play.IsEnabled);
            Assert.False(pause.IsEnabled);
            var manage = Assert.Single(children.OfType<Button>(), b => Equals(b.Content, "Manage ▾"));
            var remove = Assert.Single(Assert.IsType<MenuFlyout>(manage.Flyout).Items.OfType<MenuItem>(),
                menu => Equals(menu.Header, "Remove frame"));
            for (int i = 0; i < 3; i++) remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(play.IsEnabled);
            Assert.Null(preview.Source);
            Assert.False(pause.IsEnabled);
        }
        finally
        {
            model.MarkSaved();
            editor.Close();
        }
    }

    private static int Pixel(WriteableBitmap surface)
    {
        using var pixels = surface.Lock();
        return Marshal.ReadInt32(pixels.Address);
    }
}
