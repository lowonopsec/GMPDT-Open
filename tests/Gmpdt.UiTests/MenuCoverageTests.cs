// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class MenuCoverageTests
{
    [AvaloniaFact]
    public void PaletteFlyoutAlreadyOpenReceivesPackageShellWithoutChangingSwatchPreview()
    {
        using var session = new Session();
        var editor = session.Editor;
        var button = Assert.Single(editor.GetLogicalDescendants().OfType<Button>(),
            b => AutomationProperties.GetName(b) == "Palette");
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        menu.ShowAt(button);
        try
        {
            Render(editor);
            var defaultPalette = Assert.Single(menu.ItemsSource.OfType<MenuItem>(),
                item => AutomationProperties.GetName(item) == "Default");
            var presenter = Assert.Single(defaultPalette.GetVisualAncestors().OfType<MenuFlyoutPresenter>());
            var preview = Assert.Single(defaultPalette.GetVisualDescendants().OfType<OptionPreview>());
            var untouched = preview.Colors.ToArray();
            var baseline = presenter.Background;
            Assert.NotEmpty(untouched);

            session.Install();
            Render(editor);

            Assert.True(menu.IsOpen);
            Assert.Same(presenter, Assert.Single(defaultPalette.GetVisualAncestors().OfType<MenuFlyoutPresenter>()));
            Assert.NotSame(baseline, presenter.Background);
            Assert.Same(editor.FindResource("MenuFlyoutPresenterBackground"), presenter.Background);
            Assert.Equal(untouched, Assert.Single(defaultPalette.GetVisualDescendants().OfType<OptionPreview>()).Colors.ToArray());

            editor.ApplyEditorTheme(EditorThemePalette.Black);
            Render(editor);
            Assert.Same(baseline, presenter.Background);
            Assert.Equal(untouched, Assert.Single(defaultPalette.GetVisualDescendants().OfType<OptionPreview>()).Colors.ToArray());
        }
        finally { menu.Hide(); }
    }

    [AvaloniaFact]
    public void PreviewDropdownsKeepTheirOriginalWidthTemplatesAndSelectedItem()
    {
        using var session = new Session();
        var editor = session.Editor;
        var blend = editor.FindControl<ComboBox>("BlendBox")!;
        Check(blend, 155, () =>
        {
            var row = Assert.IsType<Grid>(blend.ItemTemplate.Build("Multiply"));
            Assert.Contains(row.Children, child => child is OptionPreview);
            Assert.Equal("Multiply", Assert.Single(row.Children.OfType<TextBlock>()).Text);
        }, install: true);
        editor.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
        Render(editor);
        var font = Assert.Single(editor.GetLogicalDescendants().OfType<ComboBox>(),
            c => AutomationProperties.GetName(c) == "Font family");
        Check(font, 380, () =>
        {
            var row = Assert.IsType<Grid>(font.ItemTemplate.Build("Arial"));
            Assert.Equal("Arial", Assert.Single(row.Children.OfType<TextBlock>()).Text);
            Assert.True(Assert.Single(row.Children.OfType<FontPickerPreview>()).Outline.Bounds.Width > 0);
        }, install: false);

        void Check(ComboBox combo, double minWidth, Action checkPreview, bool install)
        {
            var selection = combo.SelectedItem;
            var itemTemplate = combo.ItemTemplate;
            var selectionTemplate = combo.SelectionBoxItemTemplate;
            combo.IsDropDownOpen = true;
            try
            {
                Render(editor);
                var border = DropdownBorder(combo);
                Assert.Equal(minWidth, border.MinWidth);
                if (install)
                {
                    session.Install();
                    Render(editor);
                }

                Assert.True(combo.IsDropDownOpen);
                Assert.Same(border, DropdownBorder(combo));
                Assert.Equal(minWidth, border.MinWidth);
                Assert.Same(editor.FindResource("ComboBoxDropDownBackground"), border.Background);
                Assert.Same(itemTemplate, combo.ItemTemplate);
                Assert.Same(selectionTemplate, combo.SelectionBoxItemTemplate);
                Assert.Equal(selection, combo.SelectedItem);
                checkPreview();
            }
            finally
            {
                combo.IsDropDownOpen = false;
                Render(editor);
            }
        }
    }

    [AvaloniaFact]
    public void RecolorRichFlyoutKeepsInteractiveFieldsAndReceivesOwnShellResources()
    {
        using var session = new Session();
        var editor = session.Editor;
        editor.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
        Render(editor);
        var host = editor.FindControl<ContentControl>("RecolorOptionsHost")!;
        var button = Assert.Single(host.GetVisualDescendants().OfType<Button>(),
            b => Equals(b.Content, "Brush options…"));
        var flyout = Assert.IsType<Flyout>(button.Flyout);

        flyout.ShowAt(button);
        try
        {
            Render(editor);
            var content = Assert.IsType<StackPanel>(flyout.Content);
            var presenter = Assert.Single(content.GetVisualAncestors().OfType<FlyoutPresenter>());
            var baseline = presenter.Background;
            var hardness = Assert.Single(content.GetVisualDescendants().OfType<NumericUpDown>(),
                n => AutomationProperties.GetName(n) == "Hardness");

            session.Install();
            Render(editor);

            Assert.True(flyout.IsOpen);
            Assert.Same(presenter, Assert.Single(content.GetVisualAncestors().OfType<FlyoutPresenter>()));
            Assert.NotSame(baseline, presenter.Background);
            Assert.Same(editor.FindResource("FlyoutPresenterBackground"), presenter.Background);
            Assert.True(hardness.IsEnabled);
            hardness.Value = 64;
            Assert.Equal(64m, hardness.Value);

            editor.ApplyEditorTheme(EditorThemePalette.Black);
            Render(editor);
            Assert.Same(baseline, presenter.Background);
            Assert.Equal(64m, hardness.Value);
        }
        finally { flyout.Hide(); }
    }

    private static Border DropdownBorder(ComboBox combo) =>
        Assert.IsType<Border>(Assert.Single(combo.GetVisualDescendants().OfType<Popup>(),
            p => p.Name == "PART_Popup").Child);

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Session : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-menu-coverage-").FullName;
        internal MainWindow Editor { get; } = new((string)null!);

        internal Session()
        {
            Editor.ApplyEditorTheme(EditorThemePalette.Black);
            Editor.Show();
            Render(Editor);
        }

        internal void Install()
        {
            var path = Path.Combine(root, "coverage.gmpdt-theme");
            using (var file = File.Create(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            using (var manifest = zip.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(manifest, new
                {
                    version = 3,
                    id = "qa-menu-coverage",
                    name = "Menu coverage",
                    defaultVariant = "dark",
                    assets = new Dictionary<string, string>(),
                    variants = new
                    {
                        dark = new
                        {
                            name = "Dark",
                            theme = new
                            {
                                version = 2,
                                colors = new { window = "#180d14", surface = "#291823", accent = "#ed8d97" },
                                skin = new
                                {
                                    radius = 0,
                                    border = 1,
                                    transitionMs = 0,
                                    tabNavigation = "default",
                                    controls = new
                                    {
                                        menu = new
                                        {
                                            normal = new { top = "#24131d", edge = "#8f5269", text = "#f5e6eb" },
                                        },
                                    },
                                },
                            },
                            chrome = new { controls = new { menus = "vascular" } },
                        },
                    },
                });
            Assert.True(Editor.InstallStandaloneTheme(path, Path.Combine(root, "installed")));
        }

        public void Dispose()
        {
            foreach (var child in Editor.OwnedWindows.ToArray()) child.Close();
            Editor.Close();
            Directory.Delete(root, recursive: true);
        }
    }
}
