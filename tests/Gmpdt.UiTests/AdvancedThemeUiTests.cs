// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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

public sealed class AdvancedThemeUiTests
{
    [AvaloniaFact]
    public void GhostArchiveHasDedicatedChromeAndResetsWithAPalette()
    {
        var window = new MainWindow { Width = 1200, Height = 800 };
        window.Show();
        try
        {
            var skin = EditorThemePalette.Read(Path.Combine(AppContext.BaseDirectory,
                "ThemeFixtures", "Ghost-Archive.gmpdt-theme.json"));
            Assert.DoesNotContain(typeof(MainWindow).Assembly.GetManifestResourceNames(),
                name => name.Contains("ghost-archive", StringComparison.OrdinalIgnoreCase));
            window.ApplyEditorTheme(skin);
            Render(window);
            var card = window.FindControl<Border>("ArchiveRailCard")!;
            Assert.True(card.IsVisible);
            Assert.Contains(card.GetVisualDescendants().OfType<Border>(), b => b.Background is ImageBrush);
            Assert.Equal("Consolas", window.FontFamily.Name);
            var header = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "History");
            Assert.Same(Brushes.Transparent, header.Background);
            Assert.Equal(Color.Parse("#151E16"), Assert.IsAssignableFrom<ISolidColorBrush>(header.Foreground).Color);
            var bays = window.GetVisualDescendants().OfType<DockPanel>().Where(b => b.Classes.Contains("archiveBay")).ToArray();
            Assert.Equal(3, bays.Length);
            Assert.All(bays, b => Assert.IsAssignableFrom<IGradientBrush>(b.Background));
            Assert.All(new[] { "HistoryList", "LayerList", "BrushPaneList" },
                name => Assert.IsType<ImageBrush>(window.FindControl<ListBox>(name)!.Background));
            Assert.Equal(34, Assert.IsType<ListBoxItem>(window.FindControl<ListBox>("ToolBox")!.SelectedItem).Width);
            Assert.True(window.FindControl<ToggleButton>("BrushDrawerToggle")!.IsVisible);
            var folder = Environment.GetEnvironmentVariable("GMPDT_THEME_CAPTURE_DIR");
            if (Directory.Exists(folder))
            {
                using var capture = window.CaptureRenderedFrame();
                capture?.Save(Path.Combine(folder, "ghost-archive-editor.png"));
            }
            window.ApplyEditorTheme(EditorThemePalette.Black);
            Render(window);
            Assert.False(card.IsVisible);
            Assert.NotSame(Brushes.Transparent, header.Background);
            Assert.All(bays, b => Assert.Equal(default, b.Margin));
            Assert.NotEqual("Consolas", window.FontFamily.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Switching_Skins_Changes_Actual_Toolbar_And_Button_Faces_Without_Replacing_Controls()
    {
        var window = new MainWindow { Width = 1260, Height = 900 };
        window.Show();
        try
        {
            var strip = window.FindControl<StackPanel>("ActionStrip");
            var button = strip.Children.OfType<Button>().First();
            var chrome = window.FindControl<Border>("EditorActionBar");
            var swatch = window.FindControl<Button>("PrimarySwatch");
            Assert.NotNull(chrome);
            var swatchBefore = ((SolidColorBrush)swatch.Background).Color;
            var aqua = EditorThemeSkin.Presets.Single(p => p.Name == "Aqua").Palette;
            var luna = EditorThemeSkin.Presets.Single(p => p.Name == "Luna").Palette;
            window.ApplyEditorTheme(aqua);
            Render(window);
            var face = button.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
            Assert.IsType<LinearGradientBrush>(chrome.Background);
            Assert.Equal(new CornerRadius(14), face.CornerRadius);
            var aquaColor = Assert.IsType<LinearGradientBrush>(face.Background).GradientStops.Last().Color;
            window.ApplyEditorTheme(luna);
            Render(window);
            Assert.Same(face, button.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter"));
            Assert.Equal(new CornerRadius(5), face.CornerRadius);
            Assert.NotEqual(aquaColor, Assert.IsType<LinearGradientBrush>(face.Background).GradientStops.Last().Color);
            Assert.Equal(swatchBefore, ((SolidColorBrush)swatch.Background).Color);
            var swatches = window.FindControl<UniformGrid>("PaletteGrid").Children.OfType<Button>().Take(8).ToArray();
            Assert.Equal(8, swatches.Length);
            foreach (var chip in swatches)
            {
                var actual = chip.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
                Assert.Equal(Assert.IsType<SolidColorBrush>(chip.Background).Color,
                    Assert.IsType<SolidColorBrush>(actual.Background).Color);
            }
            window.ApplyEditorTheme(EditorThemePalette.Black);
            Render(window);
            Assert.IsType<SolidColorBrush>(chrome.Background);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Reference_Skins_Have_Distinct_Chrome_And_Summer_Settings_Uses_Sky_And_Blue_Options()
    {
        var window = new MainWindow { Width = 1200, Height = 800 };
        window.Show();
        try
        {
            var ink = EditorThemeSkin.Presets.Single(p => p.Name == "Ink Rhythm").Palette;
            var summer = EditorThemeSkin.Presets.Single(p => p.Name == "Summer Save").Palette;
            var chrome = window.FindControl<Border>("EditorActionBar")!;
            window.ApplyEditorTheme(ink);
            Render(window);
            var inkFace = Assert.IsAssignableFrom<IGradientBrush>(chrome.Background);
            var handset = window.FindControl<Border>("InkHandsetDisplay")!;
            Assert.True(handset.IsVisible);
            Assert.Empty(handset.GetVisualDescendants().OfType<TextBlock>());
            Assert.Contains(handset.GetVisualDescendants().OfType<Border>(), b => b.Background is ImageBrush);
            Assert.False(string.IsNullOrEmpty(window.FindControl<TextBlock>("CurrentTool")!.Text));
            var toolRail = window.FindControl<ListBox>("ToolBox")!;
            var key = Assert.IsType<ListBoxItem>(toolRail.SelectedItem);
            Assert.Equal(26, key.Width);
            var collection = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Brush collection");
            Assert.IsAssignableFrom<IGradientBrush>(collection.Background);
            Assert.Same(window.FindResource("ComboBoxForeground"), collection.Foreground);
            window.ApplyEditorTheme(summer);
            Render(window);
            var summerFace = Assert.IsAssignableFrom<IGradientBrush>(chrome.Background);
            Assert.False(handset.IsVisible);
            Assert.Same(key, toolRail.SelectedItem);
            Assert.Equal(36, key.Width);
            Assert.NotEqual(inkFace.GradientStops.Last().Color, summerFace.GradientStops.Last().Color);

            _ = window.ShowEditorSettingsAsync();
            var settings = Assert.Single(window.OwnedWindows);
            Render(settings);
            var shell = settings.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsAppearanceShell");
            Assert.IsType<ImageBrush>(shell.Background);
            var banner = settings.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SummerSettingsBanner");
            Assert.True(banner.IsVisible);
            var family = window.FontFamily;
            Assert.Equal("Georgia", family.Name);
            Assert.Equal(family, settings.FontFamily);
            var captions = settings.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("Full Skins", captions);
            Assert.Contains("Color Palette Themes", captions);
            Assert.DoesNotContain("Change the controls, chrome, and workspace decoration.", captions);
            Assert.DoesNotContain("Change just the editor colors and return to the standard controls.", captions);
            Assert.DoesNotContain("Change or reset shortcuts for editor commands and tools.", captions);
            Assert.Contains(settings.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Keyboard Shortcuts…"));

            Assert.All(banner.GetVisualDescendants().OfType<TextBlock>(), text => Assert.Equal(family, text.FontFamily));
            Assert.All(settings.GetVisualDescendants().OfType<TextBlock>(), text => Assert.Equal(family, text.FontFamily));
            var effects = window.FindControl<MenuItem>("EffectsMenu")!;
            effects.IsSubMenuOpen = true;
            Render(window);
            var blur = effects.Items.OfType<MenuItem>().First(m => Equals(m.Header, "Blurs"));
            var menuHeadline = blur.GetVisualDescendants().OfType<ContentPresenter>().Single(c => c.Name == "PART_HeaderPresenter");
            Assert.Equal(family, menuHeadline.FontFamily);
            effects.IsSubMenuOpen = false;
            var sidebar = settings.GetVisualDescendants().OfType<ListBox>().Single(c => c.Name == "SettingsCategories");
            var rows = sidebar.GetVisualDescendants().OfType<ListBoxItem>()
                .Select(row => row.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter"))
                .ToArray();
            Assert.Equal(7, rows.Length);
            var blueRows = rows.Select(row => Assert.IsAssignableFrom<IGradientBrush>(row.Background).GradientStops.Last().Color).ToArray();
            var folder = Environment.GetEnvironmentVariable("GMPDT_THEME_CAPTURE_DIR");
            if (Directory.Exists(folder))
            {
                using var editorCapture = window.CaptureRenderedFrame();
                using var settingsCapture = settings.CaptureRenderedFrame();
                editorCapture?.Save(Path.Combine(folder, "summer-save-editor.png"));
                settingsCapture?.Save(Path.Combine(folder, "summer-save-settings.png"));
            }
            window.ApplyEditorTheme(ink);
            Render(settings);
            Assert.IsType<SolidColorBrush>(shell.Background);
            Assert.False(banner.IsVisible);
            Assert.NotEqual(family, window.FontFamily);
            var inkRows = rows.Select(row => Assert.IsAssignableFrom<IBrush>(row.Background)).ToArray();
            Assert.All(inkRows.OfType<IGradientBrush>(), row => Assert.DoesNotContain(row.GradientStops.Last().Color, blueRows));
            if (Directory.Exists(folder))
            {
                using var editorCapture = window.CaptureRenderedFrame();
                editorCapture?.Save(Path.Combine(folder, "ink-rhythm-editor.png"));
            }
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Opt_In_Toolbar_Arrows_Wrap_Or_Stop_Without_Trapping_Tab()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var strip = window.FindControl<StackPanel>("ActionStrip");
            var buttons = strip.Children.OfType<Button>().Where(b => b.IsEffectivelyEnabled && b.Focusable).ToArray();
            Assert.True(buttons.Length > 1);
            var original = EditorThemeSkin.Presets[0].Palette;
            void Mode(string mode) => window.ApplyEditorTheme(new EditorThemePalette(
                EditorThemePalette.Roles.Select(role => original[role]), original.Skin with { TabNavigation = mode }));
            Mode("cycle");
            Assert.True(buttons[0].Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.True(buttons[^1].IsFocused);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            Assert.True(buttons[0].IsFocused);
            Mode("contained");
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.True(buttons[0].IsFocused);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.False(buttons[0].IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Advanced_Editor_Applies_Form_Values_And_Outer_Cancel_Restores_Original()
    {
        var window = new MainWindow();
        window.Show();
        var previous = EditorThemeSkin.Presets[0].Palette;
        window.ApplyEditorTheme(previous);
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "theme.json");
        try
        {
            var editing = window.EditEditorThemeAsync(settings);
            var theme = Assert.Single(window.OwnedWindows);
            Click(theme, "Advanced Skin…");
            var skin = Assert.Single(theme.OwnedWindows);
            var radius = skin.GetVisualDescendants().OfType<NumericUpDown>().Single(
                n => Avalonia.Automation.AutomationProperties.GetName(n) == "Corner radius");
            radius.Value = 13;
            Click(skin, "Use Skin");
            Assert.Equal(13, window.CurrentEditorTheme.Skin.Radius);
            Click(theme, "Cancel");
            await editing;
            Assert.True(window.CurrentEditorTheme.SameAppearance(previous));
            Assert.False(File.Exists(settings));
        }
        finally { window.Close(); }
    }

    private static void Click(Window window, string label)
    {
        Dispatcher.UIThread.RunJobs();
        var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, label));
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }
}
