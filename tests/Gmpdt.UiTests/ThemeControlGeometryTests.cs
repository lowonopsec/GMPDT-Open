// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ThemeControlGeometryTests
{
    private static EditorThemePalette DefaultSkin => EditorThemeSkin.Presets.Single(x => x.Name == "Ink Rhythm").Palette;

    private static EditorThemePalette PointedSkin =>
        new(EditorThemePalette.Roles.Select(role => DefaultSkin[role]), DefaultSkin.Skin with
        {
            Geometry = new("pointed", "text", "underline", "geometric", "ruled"),
        });

    [AvaloniaFact]
    public void WorkspaceThumbChangesShapeWithoutReplacingTrackAndRestoresEllipse()
    {
        var window = new MainWindow { Width = 1200, Height = 800 };
        window.Show();
        try
        {
            var slider = window.FindControl<Slider>("ZoomSlider")!;
            window.ApplyEditorTheme(DefaultSkin);
            Render(window);
            var track = Assert.Single(slider.GetVisualDescendants().OfType<Track>());
            var thumb = Assert.IsType<Thumb>(track.Thumb);
            Assert.Contains(thumb.GetVisualDescendants(), child => child is Ellipse);

            window.ApplyEditorTheme(PointedSkin);
            Render(window);
            Assert.Same(track, Assert.Single(slider.GetVisualDescendants().OfType<Track>()));
            Assert.Same(thumb, track.Thumb);
            AssertGlyph(thumb);

            window.ApplyEditorTheme(DefaultSkin);
            Render(window);
            Assert.DoesNotContain(thumb.GetVisualDescendants().OfType<Path>(), shape => shape.Name == "SkinPointedSliderGlyph");
            Assert.Contains(thumb.GetVisualDescendants(), child => child is Ellipse);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NativeControlsKeepKeyboardAndPopupBehaviorWhileGeometryIsApplied()
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = 35, SmallChange = 5 };
        slider.Classes.Add("skinRuler");
        var check = new CheckBox { Content = "Enable" };
        var button = new Button { Content = "Apply" };
        var combo = new ComboBox { ItemsSource = new[] { "Zero", "One" }, SelectedIndex = 0 };
        var tabs = new TabControl { ItemsSource = new[] { new TabItem { Header = "One" }, new TabItem { Header = "Two" } }, SelectedIndex = 0 };
        var window = new Window { Width = 450, Height = 360, Content = new StackPanel { Children = { slider, check, button, combo, tabs } } };
        MainWindow.SetThemeResources(window, PointedSkin);
        window.Show();
        try
        {
            Render(window);
            var thumb = Assert.IsType<Thumb>(Assert.Single(slider.GetVisualDescendants().OfType<Track>()).Thumb);
            AssertGlyph(thumb);
            var ticks = Assert.Single(slider.GetVisualDescendants().OfType<TickBar>(), p => p.Name == "BottomTickBar");
            Assert.True(ticks.IsVisible);
            Assert.Equal(10d, ticks.TickFrequency);
            Assert.Equal(0d, slider.TickFrequency);
            Assert.False(slider.IsSnapToTickEnabled);
            Assert.True(slider.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.Equal(40d, slider.Value);

            Assert.True(check.Focus());
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.True(check.IsChecked);
            var checkFace = Assert.Single(check.GetVisualDescendants().OfType<Border>(), b => b.Name == "NormalRectangle");
            Assert.Equal(new CornerRadius(0), checkFace.CornerRadius);
            Assert.Equal(13d, checkFace.Width);

            var face = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>(), c => c.Name == "PART_ContentPresenter");
            Assert.Equal(new Thickness(0, 0, 0, 1), face.BorderThickness);
            var chevron = Assert.Single(combo.GetVisualDescendants().OfType<PathIcon>(), p => p.Name == "DropDownGlyph");
            Assert.Equal(9d, chevron.Width);
            combo.IsDropDownOpen = true;
            Render(window);
            Assert.True(combo.IsDropDownOpen);
            combo.IsDropDownOpen = false;
            combo.SelectedIndex = 1;
            Assert.Equal("One", combo.SelectedItem);

            var pipe = Assert.Single(((TabItem)tabs.SelectedItem!).GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_SelectedPipe");
            Assert.Equal(PointedSkin[EditorThemeRole.Accent], Assert.IsAssignableFrom<ISolidColorBrush>(pipe.Background).Color);
            MainWindow.SetThemeResources(window, DefaultSkin);
            Render(window);
            Assert.Equal(12d, chevron.Width);
            Assert.DoesNotContain(thumb.GetVisualDescendants().OfType<Path>(), shape => shape.Name == "SkinPointedSliderGlyph");
        }
        finally { window.Close(); }
    }

    private static void AssertGlyph(Thumb thumb)
    {
        var glyph = Assert.Single(thumb.GetVisualDescendants().OfType<Path>(), shape => shape.Name == "SkinPointedSliderGlyph");
        Assert.False(glyph.IsHitTestVisible);
        Assert.NotNull(glyph.Fill);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }
}
