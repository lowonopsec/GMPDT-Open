// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SkinnedMenuAndSettingsTests
{
    [AvaloniaFact]
    public void Effect_Icons_Change_Contrast_When_Switching_Between_Light_And_Dark_Skins_With_Popup_Open()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var menu = window.FindControl<MenuItem>("EffectsMenu")!;
            var blur = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Blurs"));
            var glyph = Assert.IsType<SkinGlyph>(blur.Icon);
            Assert.Null(glyph.Ink);
            menu.IsSubMenuOpen = true;
            foreach (var (name, lightSurface) in new[]
            {
                ("Aero", true), ("Web Gloss", false), ("Aqua", true), ("SGI Indigo Magic", false),
                ("Technozen", true), ("Heisei Retro", true), ("Web Gloss", false),
            })
            {
                window.ApplyEditorTheme(EditorThemeSkin.Presets.Single(p => p.Name == name).Palette);
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                var ink = Assert.IsAssignableFrom<ISolidColorBrush>(glyph.RenderInk).Color;
                var inkLuminance = MainWindow.Luminance(ink);

                var border = Assert.Single(blur.GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_LayoutRoot");
                var colors = border.Background switch
                {
                    IGradientBrush gradient => gradient.GradientStops.Select(s => s.Color),
                    ISolidColorBrush solid => new[] { solid.Color },
                    _ => throw new InvalidOperationException("Missing skinned menu background."),
                };
                Assert.True(lightSurface ? inkLuminance < .1 : inkLuminance > .8,
                    $"{name} used {ink} on {string.Join(", ", colors)}; configured {glyph.Ink}");
                Assert.All(colors, color =>
                {
                    var bg = MainWindow.Luminance(color);
                    Assert.True((Math.Max(bg, inkLuminance) + .05) / (Math.Min(bg, inkLuminance) + .05) >= 4.5,
                        $"{name}: {ink} on {color}");
                });
                if (Environment.GetEnvironmentVariable("GMPDT_MENU_FIX_CAPTURES") is { Length: > 0 } output && (name == "Aqua" || name == "Web Gloss"))
                {
                    var top = TopLevel.GetTopLevel(glyph) ?? window;
                    using var popupFrame = top.CaptureRenderedFrame();
                    popupFrame?.Save(Path.Combine(output, name.Replace(' ', '-') + "-effects-menu.png"));
                }
            }
            menu.IsSubMenuOpen = false;
            window.ApplyEditorTheme(EditorThemePalette.Black);
            Assert.Null(glyph.Ink);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Settings_Repaints_With_Sgi_And_Other_Dark_Skins_While_Open()
    {
        var editor = new MainWindow();
        editor.Show();
        try
        {
            var opening = editor.ShowEditorSettingsAsync();
            var settings = Assert.Single(editor.OwnedWindows);
            foreach (var name in new[] { "SGI Indigo Magic", "Skeuomorphic", "Web Gloss", "Y2K Chrome" })
            {
                var palette = EditorThemeSkin.Presets.Single(p => p.Name == name).Palette;
                editor.ApplyEditorTheme(palette);
                Dispatcher.UIThread.RunJobs();
                using var frame = settings.CaptureRenderedFrame();
                Assert.NotNull(frame);
                var expected = palette[EditorThemeRole.Window];
                Assert.Equal(expected, Assert.IsType<SolidColorBrush>(Assert.IsType<Border>(settings.Content).Background).Color);
                using var encoded = new MemoryStream();
                frame.Save(encoded);
                encoded.Position = 0;
                using var pixels = SkiaSharp.SKBitmap.Decode(encoded);
                Assert.Equal(new SkiaSharp.SKColor(expected.R, expected.G, expected.B),
                    pixels.GetPixel(pixels.Width - 12, pixels.Height - 65));
                var categories = Assert.Single(settings.GetLogicalDescendants().OfType<ListBox>(), x => x.Name == "SettingsCategories");
                Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(categories.Background).Color);
                var selected = Assert.IsType<ListBoxItem>(categories.SelectedItem);
                var glyph = Assert.Single(selected.GetLogicalDescendants().OfType<SkinGlyph>());
                Assert.NotNull(glyph.Ink);
                var picker = Assert.Single(settings.GetLogicalDescendants().OfType<ComboBox>(),
                    item => Avalonia.Automation.AutomationProperties.GetName(item) == "Full skin theme");
                Assert.Equal(name, picker.SelectedItem);
                if (Environment.GetEnvironmentVariable("GMPDT_MENU_FIX_CAPTURES") is { Length: > 0 } output)
                    frame.Save(Path.Combine(output, name.Replace(' ', '-') + "-settings.png"));
            }
            settings.Close();
            await opening;
        }
        finally { editor.Close(); }
    }
}
