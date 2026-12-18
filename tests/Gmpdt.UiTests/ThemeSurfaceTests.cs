// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ThemeSurfaceTests
{
    [AvaloniaFact]
    public void TimelineChromeSwitchesAndRestoresWithoutTintingItsPreview()
    {
        const string scope = "gmpdtTestPackage";
        var owner = new MainWindow();
        using var timeline = new AnimationTimeline();
        var window = new AnimationTimelineWindow(owner, timeline);
        window.Show();
        try
        {
            Render(window);
            var play = Surface<Button>(window, ThemeSurfaces.TimelinePlay);
            var bar = Surface<Border>(window, ThemeSurfaces.TimelineTransport);
            var frames = Surface<ListBox>(window, ThemeSurfaces.TimelineFrames);
            var image = window.GetVisualDescendants().OfType<Image>().Single();
            Assert.Equal(Color.Parse("#225F54"), ColorOf(play.Background));
            Assert.Equal(Color.Parse("#2A2A2A"), ColorOf(bar.Background));
            Assert.Equal(Color.Parse("#101010"), ColorOf(frames.Background));

            var originalPreviewOpacity = image.Opacity;
            var originalPreviewEffect = image.Effect;
            var orbit = EditorThemeSkin.Presets.Single(s => s.Name == "Heisei Retro").Palette;
            var flora = new SolidColorBrush(Color.Parse("#334422"));
            var styles = new Styles();
            ThemeSurfaces.AddPackageStyles(styles, scope, orbit, ornament: flora);
            window.Styles.Add(styles);
            window.Classes.Add(scope);
            Render(window);
            Assert.Equal(orbit[EditorThemeRole.Raised], ColorOf(play.Background));
            Assert.Same(flora, bar.Background);
            Assert.Equal(orbit[EditorThemeRole.Window], ColorOf(frames.Background));
            Assert.Equal(originalPreviewOpacity, image.Opacity);
            Assert.Same(originalPreviewEffect, image.Effect);

            window.Classes.Remove(scope);
            window.Styles.Remove(styles);
            Render(window);
            Assert.Equal(Color.Parse("#225F54"), ColorOf(play.Background));
            Assert.Equal(Color.Parse("#2A2A2A"), ColorOf(bar.Background));
            Assert.Equal(Color.Parse("#101010"), ColorOf(frames.Background));
        }
        finally
        {
            window.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void ResetDropsPackageSurfaceAndOrnamentReferences()
    {
        var window = new Window();
        var surface = new SolidColorBrush(Colors.Pink);
        var ornament = new SolidColorBrush(Colors.Teal);
        ThemeSurfaces.SetResources(window, EditorThemePalette.Black, true, surface, ornament);
        Assert.True(ThemeSurfaces.HasPackageChrome(window));
        Assert.Same(surface, ThemeSurfaces.PackageSettingsShell(window));
        Assert.Same(ornament, ThemeSurfaces.PackageSettingsRail(window));

        ThemeSurfaces.SetResources(window, EditorThemePalette.Black, false);
        Assert.False(ThemeSurfaces.HasPackageChrome(window));
        Assert.Null(ThemeSurfaces.PackageSettingsShell(window));
        Assert.Null(ThemeSurfaces.PackageSettingsRail(window));
        window.Close();
    }

    private static T Surface<T>(Window window, string role) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Classes.Contains(role));

    private static Color ColorOf(IBrush brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Dispatcher.UIThread.RunJobs();
    }
}
