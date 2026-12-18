// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AuthoredWorkspaceTests
{
    [AvaloniaTheory]
    [InlineData(800, 600)]
    [InlineData(1920, 1080)]
    public void AuthoredWorkspacePlacesLiveRailsAndControlsAroundEditableCanvas(int width, int height)
    {
        using var scratch = new ThemeFixture();
        var window = Start(scratch);
        try
        {
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new
            {
                width = 160, height = 100, transparent = true, name = "Layout fixture",
            }));
            var view = Named<DocumentView>(window, "View");
            var document = view.Document;
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            window.Width = width;
            window.Height = height;
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            using var frame = Render(window);
            Assert.Equal(width, frame.Width);
            Assert.Equal(height, frame.Height);
            Assert.Contains("authoredWorkspace", window.Classes);

            var stage = Bounds(window, view);
            var title = Named<TextBlock>(window, "AuthoredWorkspaceTitle");
            Assert.Contains("Layout fixture", title.Text, StringComparison.OrdinalIgnoreCase);
            Assert.True(Bounds(window, title).Bottom <= stage.Top + 1);

            var tools = Bounds(window, Named<ListBox>(window, "ToolBox"));
            var brushes = Bounds(window, Named<ListBox>(window, "BrushPaneList"));
            var layers = Bounds(window, Named<ListBox>(window, "LayerList"));
            var history = Bounds(window, Named<ListBox>(window, "HistoryList"));
            var colors = Bounds(window, Named<Control>(window, "ColorWheel"));
            var options = Bounds(window, Named<Control>(window, "RasterToolOptions"));
            var navigation = Bounds(window, Named<Control>(window, "EditorStatusBar"));

            Assert.True(tools.Right <= stage.Left + 1, $"Tools are not left of the canvas: {tools}; canvas {stage}.");
            Assert.True(brushes.Right <= stage.Left + 1, $"Brushes are not left of the canvas: {brushes}; canvas {stage}.");
            Assert.True(tools.Bottom <= brushes.Top + 1, $"Brushes are not beneath tools: {tools}; {brushes}.");
            Assert.True(stage.Right <= Math.Min(layers.Left, Math.Min(history.Left, colors.Left)) + 1,
                $"Inspector sections overlap viewport: {stage}; {layers}; {history}; {colors}.");
            Assert.True(layers.Bottom <= history.Top + 1 && history.Bottom <= colors.Top + 1,
                $"Expected layer, history, and color sections in configured order: {layers}; {history}; {colors}.");
            Assert.True(options.Top >= stage.Bottom - 1 && options.Left >= stage.Left - 2 && options.Right <= stage.Right + 2);
            Assert.True(navigation.Top >= options.Bottom - 1 && navigation.Left >= stage.Left - 2 && navigation.Right <= stage.Right + 2);
            Assert.True(stage.Width >= Math.Min(400, width / 2) && stage.Height >= height / 2,
                $"The live document needs usable space, not just a tiny viewport: {stage}.");
            AssertVisibleIn(window, Named<Control>(window, "BrushSize"), options);
            AssertVisibleIn(window, Named<Control>(window, "BrushSizeSlider"), options);
            AssertVisibleIn(window, Named<Control>(window, "OpacitySlider"), options);
            AssertVisibleIn(window, Named<Control>(window, "VectorInkBrush"), options);
            var plate = Named<DockPanel>(window, "WorkspaceChrome");
            var background = Bounds(window, plate);
            Assert.IsType<ImageBrush>(plate.Background);
            Assert.True(background.Width >= width * .9 && background.Height >= height * .75);
            Assert.True(HasBackdropColor(frame), "Package art is configured but not visible in the rendered workspace.");

            var fit = VisibleButton(window, "Fit", "Best Fit");
            AssertVisibleIn(window, fit, navigation);
            view.RestoreViewport((.125, 5, 5));
            Click(window, fit);
            Assert.True(view.Zoom > .125, "Fit must call the live viewport action.");

            // Paint through the actual pointer input path, not a direct document mutation.
            view.RestoreViewport((1, 20, 25));
            var start = view.TranslatePoint(new Point(50, 60), window)!.Value;
            var finish = view.TranslatePoint(new Point(100, 60), window)!.Value;
            var pixelsBefore = Px.Get(document.Active.Bmp);
            int before = document.HI;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(finish, RawInputModifiers.LeftMouseButton);
            window.MouseUp(finish, MouseButton.Left);
            using (Render(window)) { }
            var painted = Px.Get(document.Active.Bmp);
            Assert.False(pixelsBefore.SequenceEqual(painted));
            Assert.Equal(before + 1, document.HI);
            var undo = VisibleButton(window, "Undo");
            AssertVisibleIn(window, undo, navigation);
            Click(window, undo);
            Assert.Equal(before, document.HI);
            Assert.Equal(pixelsBefore, Px.Get(document.Active.Bmp));
            var redo = VisibleButton(window, "Redo");
            AssertVisibleIn(window, redo, navigation);
            Click(window, redo);
            Assert.Equal(before + 1, document.HI);
            Assert.Equal(painted, Px.Get(document.Active.Bmp));
        }
        finally { Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1009)] // Observed native client size on the 1080p display.
    [InlineData(1913, 1030)] // Maximized client area after Windows chrome/taskbar.
    public void AuthoredDesktopRailsKeepListsAndTheirActionsInSeparateVisibleRegions(int width, int height)
    {
        using var scratch = new ThemeFixture(useDesktopRails: true);
        var window = Start(scratch);
        try
        {
            window.Width = width;
            window.Height = height;
            var standard = EditorThemePreferences.LoadStartup();
            window.ApplyEditorTheme(standard);
            using (Render(window)) { }
            var baseline = Snapshot(window);
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using var frame = Render(window);
            Assert.Equal(width, frame.Width);
            Assert.Equal(height, frame.Height);
            var client = new Rect(0, 0, width, height);
            var left = Named<DockPanel>(window, "ToolsPanel");
            var right = Named<Grid>(window, "InspectorPanel");
            var leftBounds = Bounds(window, left);
            var rightBounds = Bounds(window, right);
            AssertVisibleIn(window, left, client);
            AssertVisibleIn(window, right, client);

            var tools = Named<ListBox>(window, "ToolBox");
            var brushPane = Named<DockPanel>(window, "BrushPane");
            var brushes = Named<ListBox>(window, "BrushPaneList");
            var brushDetails = Named<TextBlock>(window, "BrushPaneDetails");
            var brushActions = Assert.Single(brushPane.GetVisualDescendants().OfType<WrapPanel>(),
                pane => pane.Classes.Contains("periodBrushCommands"));
            AssertVisibleIn(window, tools, leftBounds);
            AssertVisibleIn(window, brushPane, leftBounds);
            var brushBounds = Bounds(window, brushPane);
            AssertEndsBefore(Bounds(window, tools), brushBounds, "Tools / Brushes");
            AssertVisibleIn(window, brushes, brushBounds);
            AssertVisibleIn(window, brushActions, brushBounds);
            Assert.False(brushDetails.IsVisible);
            AssertEndsBefore(Bounds(window, brushes), Bounds(window, brushActions), "Brush list / actions");
            foreach (var button in brushActions.Children.OfType<Button>().Where(button => button.IsEffectivelyVisible))
                AssertVisibleIn(window, button, Bounds(window, brushActions));

            var layers = Named<ListBox>(window, "LayerList");
            var history = Named<ListBox>(window, "HistoryList");
            var layerActions = Named<StackPanel>(window, "LayerControls");
            var layerPane = Assert.IsType<DockPanel>(layers.Parent);
            var historyPane = Assert.IsType<DockPanel>(history.Parent);
            var palette = Named<UniformGrid>(window, "PaletteGrid");
            var colorsPane = palette.GetVisualAncestors().OfType<DockPanel>()
                .First(pane => pane.Classes.Contains("colorsBay"));
            AssertVisibleIn(window, layerPane, rightBounds);
            AssertVisibleIn(window, historyPane, rightBounds);
            AssertVisibleIn(window, colorsPane, rightBounds);
            AssertVisibleIn(window, layerActions, Bounds(window, layerPane));
            AssertVisibleIn(window, palette, Bounds(window, colorsPane));
            AssertEndsBefore(Bounds(window, layers), Bounds(window, layerActions), "Layer list / actions");
            AssertEndsBefore(Bounds(window, layerPane), Bounds(window, historyPane), "Layers / History");
            AssertEndsBefore(Bounds(window, historyPane), Bounds(window, colorsPane), "History / Colors");
            foreach (var name in new[] { "LayerVisible", "LayerOpacity", "BlendBox", "LayerPropertiesAction" })
                AssertVisibleIn(window, Named<Control>(window, name), Bounds(window, layerActions));

            foreach (var list in new[] { tools, brushes, layers, history })
            {
                Assert.True(list.ClipToBounds, $"{list.Name} must clip rows to their list.");
                Assert.True(list.ItemCount > 0);
                var container = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(0));
                AssertVisibleIn(window, container, Bounds(window, list));
            }

            window.SetStudioToolsVisible(false);
            window.SetStudioInspectorVisible(false);
            using (Render(window)) { }
            window.SetStudioToolsVisible(true);
            window.SetStudioInspectorVisible(true);
            using (Render(window)) { }
            window.DeactivateStandaloneTheme();
            using (Render(window)) { }
            Assert.DoesNotContain("authoredWorkspace", window.Classes);
            Assert.Equal(baseline, Snapshot(window));
        }
        finally { Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1009)] // Observed native client size on the 1080p display.
    [InlineData(1913, 1030)]
    public void AuthoredDesktopPaletteRendersRealSwatchRgbAndPreservesItWhenClicked(int width, int height)
    {
        using var scratch = new ThemeFixture(useDesktopRails: true);
        var window = Start(scratch);
        try
        {
            window.Width = width;
            window.Height = height;
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using var before = Render(window);
            var palette = Named<UniformGrid>(window, "PaletteGrid");
            var buttons = palette.Children.OfType<Button>().Where(button => button.Tag is int).ToArray();
            var colors = window.PaletteSwatches;
            var opaque = buttons.Where(button => (colors[(int)button.Tag].Argb >> 24) == 255).ToArray();
            Assert.True(opaque.Select(button => colors[(int)button.Tag].Argb).Distinct().Count() >= 8);
            foreach (var swatch in opaque)
                AssertRenderedSwatch(window, before, swatch, colors[(int)swatch.Tag]);

            var saturated = opaque.First(button =>
            {
                var color = new SKColor(colors[(int)button.Tag].Argb);
                return color.Red > 175 && color.Green < 100 && color.Blue < 100;
            });
            var selected = colors[(int)saturated.Tag];
            int history = Named<DocumentView>(window, "View").Document.HI;
            var center = Bounds(window, saturated).Center;
            window.MouseMove(center);
            using (var hovered = Render(window)) AssertRenderedSwatch(window, hovered, saturated, selected);
            window.MouseDown(center, MouseButton.Left);
            using (var pressed = Render(window)) AssertRenderedSwatch(window, pressed, saturated, selected);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal(selected.Argb, window.PrimaryArgb);
            using (var after = Render(window)) AssertRenderedSwatch(window, after, saturated, selected);
            Assert.Equal(history, Named<DocumentView>(window, "View").Document.HI);

            window.DeactivateStandaloneTheme();
            using (Render(window)) { }
            Assert.Equal(selected.Argb, window.PrimaryArgb);
            Assert.Equal(colors.ToArray(), window.PaletteSwatches.ToArray());
        }
        finally { Close(window); }
    }

    private static void AssertEndsBefore(Rect above, Rect below, string controls) =>
        Assert.True(above.Bottom <= below.Top + 1, $"{controls} overlap: {above}; {below}.");

    private static void AssertRenderedSwatch(Window window, SKBitmap frame, Button swatch, PaletteSwatchInfo info)
    {
        var bounds = Bounds(window, swatch);
        var point = bounds.Center;
        Assert.InRange(point.X, 0, frame.Width - 1);
        Assert.InRange(point.Y, 0, frame.Height - 1);
        var actual = frame.GetPixel((int)point.X, (int)point.Y);
        var expected = new SKColor(info.Argb);
        Assert.True(expected == actual,
            $"Swatch {info.Hex} at {bounds} rendered {actual}; expected {expected}.");
    }

    [AvaloniaFact]
    public void AuthoredWorkspaceDoesNotLeakLayoutIntoDefaultBuiltInOrOldPeriodPackage()
    {
        using var scratch = new ThemeFixture();
        var window = Start(scratch);
        try
        {
            var view = Named<DocumentView>(window, "View");
            var document = view.Document;
            var untouched = Px.Get(document.Active.Bmp);
            var revision = document.DisplayRevision;
            int history = document.HI;
            var standard = EditorThemePreferences.LoadStartup();
            var builtIn = EditorThemeSkin.Presets.Single(theme => theme.Name == "Heisei Retro").Palette;

            foreach (var palette in new[] { standard, builtIn })
            {
                window.ApplyEditorTheme(palette);
                using (Render(window)) { }
                var baseline = Snapshot(window);
                Assert.DoesNotContain("authoredWorkspace", window.Classes);
                Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
                using (Render(window)) { }
                Assert.Equal("authored", window.CurrentStandaloneThemeOptions.Variant);
                Assert.Contains("authoredWorkspace", window.Classes);

                Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "older" }));
                using (Render(window)) { }
                Assert.True(ThemeSurfaces.HasPeriodChrome(window));
                Assert.DoesNotContain("authoredWorkspace", window.Classes);
                Assert.Same(Named<Grid>(window, "InspectorPanel"), Named<DockPanel>(window, "BrushPane").Parent);
                Assert.False(Named<DockPanel>(window, "ToolsPanel").IsVisible);

                Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "authored" }));
                using (Render(window)) { }
                Assert.Contains("authoredWorkspace", window.Classes);
                if (ReferenceEquals(palette, standard)) window.DeactivateStandaloneTheme();
                else window.ApplyEditorTheme(palette);
                using (Render(window)) { }
                Assert.DoesNotContain("authoredWorkspace", window.Classes);
                Assert.False(ThemeSurfaces.HasPeriodChrome(window));
                Assert.Equal(baseline, Snapshot(window));
                Assert.True(palette.SameAppearance(window.CurrentEditorTheme));
                Assert.Same(document, view.Document);
                Assert.Equal(history, document.HI);
                Assert.Equal(revision, document.DisplayRevision);
                Assert.Equal(untouched, Px.Get(document.Active.Bmp));
            }
        }
        finally { Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PackageVariantsMayChooseDifferentPanelOrdersAndControlPlacements(bool useBundledTestFont)
    {
        using var scratch = new ThemeFixture(useBundledTestFont);
        var window = Start(scratch);
        try
        {
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using (Render(window)) { }
            var grid = Named<Grid>(window, "WorkspaceLayoutGrid");
            var view = Named<DocumentView>(window, "View");
            var document = view.Document;
            var controls = Named<Control>(window, "RasterToolOptions");
            var nav = Named<Control>(window, "EditorStatusBar");
            var dock = Named<DockPanel>(window, "WorkspaceCanvasDock");
            Assert.Same(dock, controls.Parent);
            Assert.Same(dock, nav.Parent);
            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "reordered" }));
            using (Render(window)) { }
            Assert.Contains("authoredWorkspace", window.Classes);
            Assert.Same(document, view.Document);
            Assert.Equal(181, grid.ColumnDefinitions[0].Width.Value);
            Assert.Equal(220, grid.ColumnDefinitions[4].Width.Value);
            Assert.Equal(6, grid.ColumnDefinitions[1].Width.Value);
            Assert.Equal(new Thickness(24, 0, 24, 24), grid.Margin);
            var tools = Bounds(window, Named<ListBox>(window, "ToolBox"));
            var brushes = Bounds(window, Named<ListBox>(window, "BrushPaneList"));
            var layers = Bounds(window, Named<ListBox>(window, "LayerList"));
            var history = Bounds(window, Named<ListBox>(window, "HistoryList"));
            var colors = Bounds(window, Named<Control>(window, "ColorWheel"));
            Assert.True(brushes.Bottom <= tools.Top + 1);
            Assert.True(colors.Bottom <= layers.Top + 1 && layers.Bottom <= history.Top + 1);
            Assert.NotSame(dock, controls.Parent);
            Assert.NotSame(dock, nav.Parent);
            Assert.True(Bounds(window, controls).Bottom <= Bounds(window, view).Top + 1);

            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "authored" }));
            using (Render(window)) { }
            Assert.Same(dock, controls.Parent);
            Assert.Same(dock, nav.Parent);
            Assert.True(Bounds(window, Named<ListBox>(window, "ToolBox")).Bottom <=
                Bounds(window, Named<ListBox>(window, "BrushPaneList")).Top + 1);
        }
        finally { Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void VariantInkChangeRetintsExistingBrushRowsWithoutRemounting(bool useBundledTestFont)
    {
        using var scratch = new ThemeFixture(useBundledTestFont);
        var window = Start(scratch);
        try
        {
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using (Render(window)) { }
            var list = Named<ListBox>(window, "BrushPaneList");
            var row = Assert.IsType<ListBoxItem>(list.SelectedItem);
            var content = row.Content;
            var swatch = Assert.Single(row.GetVisualDescendants().OfType<Image>());
            var originalInk = window.CurrentEditorTheme[EditorThemeRole.Text];
            var originalFont = ThemeSurfaces.PeriodBodyFont(window);
            if (useBundledTestFont) Assert.NotNull(originalFont);
            var originalPreview = swatch.Source;
            Assert.NotNull(originalPreview);
            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "new-ink" }));
            using (Render(window)) { }
            Assert.NotEqual(originalInk, window.CurrentEditorTheme[EditorThemeRole.Text]);
            Assert.Equal(originalFont, ThemeSurfaces.PeriodBodyFont(window));
            Assert.Same(row, list.SelectedItem);
            Assert.Same(content, row.Content);
            Assert.Same(swatch, Assert.Single(row.GetVisualDescendants().OfType<Image>()));
            Assert.NotNull(swatch.Source);
            Assert.NotSame(originalPreview, swatch.Source);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void HueStripIsLiveAndRestoresTheNormalPickerWithoutLosingColor()
    {
        using var scratch = new ThemeFixture();
        var window = Start(scratch);
        try
        {
            var picker = Named<HsvColorPicker>(window, "ColorWheel");
            Assert.False(picker.UseHueStrip);
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using (Render(window)) { }
            Assert.True(picker.UseHueStrip);
            picker.Color = Color.FromArgb(97, 255, 0, 0);
            var square = Bounds(window, picker);
            var start = new Point(square.Right - 7, square.Top + 4);
            var green = new Point(start.X, square.Top + 3 + (square.Height - 7) / 3);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(green, RawInputModifiers.LeftMouseButton);
            window.MouseUp(green, MouseButton.Left);
            using (Render(window)) { }

            var chosen = picker.Color;
            Assert.Equal(97, chosen.A);
            Assert.True(chosen.G >= 245 && chosen.R <= 16 && chosen.B <= 16, $"Hue-strip drag selected {chosen}, not green.");
            Assert.Equal($"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}", Named<TextBox>(window, "PrimaryHex").Text);

            window.DeactivateStandaloneTheme();
            using (Render(window)) { }
            Assert.Same(picker, Named<HsvColorPicker>(window, "ColorWheel"));
            Assert.False(picker.UseHueStrip);
            Assert.Equal(chosen, picker.Color);
            var ring = Bounds(window, picker);
            var ringRed = ring.Center + new Vector(.445 * Math.Min(ring.Width, ring.Height), 0);
            window.MouseDown(ringRed, MouseButton.Left);
            window.MouseUp(ringRed, MouseButton.Left);
            Assert.Equal(Color.FromArgb(97, 255, 0, 0), picker.Color);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public async Task AuthoredWorkspaceKeepsRealEffectsConfigAndSaveActions()
    {
        using var scratch = new ThemeFixture();
        var window = Start(scratch);
        try
        {
            Assert.True(window.InstallStandaloneTheme(scratch.Path, scratch.Installed));
            using (Render(window)) { }
            var doc = Named<DocumentView>(window, "View").Document;
            int history = doc.HI;
            Named<MenuItem>(window, "EffectsMenu").IsSubMenuOpen = true;
            using (Render(window)) { }
            Assert.Contains(window.GetVisualDescendants().OfType<Control>(),
                control => AutomationProperties.GetAutomationId(control) == "PeriodQuickEffects");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            using (Render(window)) { }
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(),
                control => AutomationProperties.GetAutomationId(control) == "PeriodQuickEffects");

            var settingsTask = window.ShowEditorSettingsAsync();
            var settings = await Owned(window, "Settings", settingsTask);
            using (Render(settings)) { }
            Assert.Contains(settings.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "PeriodConfigApply" && button.IsVisible);
            settings.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(settings.IsVisible);
            await settingsTask;

            var saveTask = Dialogs.ConfirmSave(window, "Layout fixture.gmpdt");
            var save = await Owned(window, "Unsaved changes", saveTask);
            using (Render(save)) { }
            Assert.True(Assert.Single(save.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetName(b) == "Save").IsDefault);
            save.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(save.IsVisible);
            Assert.Equal(SaveDecision.Cancel, await saveTask);
            Assert.Equal(history, doc.HI);
            Assert.Contains("authoredWorkspace", window.Classes);
        }
        finally { Close(window); }
    }

    private static async Task<Window> Owned(Window owner, string title, Task task)
    {
        for (int i = 0; i < 50; ++i)
        {
            Dispatcher.UIThread.RunJobs();
            if (task.IsFaulted) await task;
            if (owner.OwnedWindows.SingleOrDefault(window => window.Title == title) is { } match) return match;
            if (task.IsCompleted) break;
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        throw new InvalidOperationException($"The {title} dialog did not open.");
    }

    private static MainWindow Start(ThemeFixture scratch)
    {
        var window = new MainWindow(scratch.Surround) { Width = 1100, Height = 780 };
        window.ApplyEditorTheme(EditorThemePalette.Black);
        window.InitializeStudioLayout();
        window.ApplyEditorShortcuts(new());
        window.Show();
        window.SetStudioToolsVisible(true);
        window.SetStudioInspectorVisible(true);
        Named<DocumentView>(window, "View").Focus();
        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        using (Render(window)) { }
        return window;
    }

    private static void Close(MainWindow window)
    {
        foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
        Named<DocumentView>(window, "View").Document?.MarkSaved();
        window.Close();
    }

    private static T Named<T>(MainWindow window, string name) where T : Control =>
        Assert.IsAssignableFrom<T>(window.FindControl<T>(name) ??
            window.GetVisualDescendants().OfType<T>().SingleOrDefault(control => control.Name == name));

    private static WindowSnapshot Snapshot(MainWindow window)
    {
        var layout = Named<Grid>(window, "WorkspaceLayoutGrid");
        var brush = Named<DockPanel>(window, "BrushPane");
        var view = Named<DocumentView>(window, "View");
        var tools = Named<DockPanel>(window, "ToolsPanel");
        var inspector = Named<Grid>(window, "InspectorPanel");
        return new WindowSnapshot(window.MinWidth, window.MinHeight, layout.Margin,
            string.Join(";", layout.ColumnDefinitions.Select(column => (column.Width, column.MinWidth, column.MaxWidth))),
            string.Join(";", inspector.RowDefinitions.Select(row => (row.Height, row.MinHeight, row.MaxHeight))),
            brush.Parent, brush.Width, DockPanel.GetDock(brush), brush.IsVisible,
            Named<Control>(window, "RasterToolOptions").Parent, Named<Control>(window, "EditorStatusBar").Parent,
            Bounds(window, tools), Bounds(window, view), Bounds(window, inspector),
            Bounds(window, Named<HsvColorPicker>(window, "ColorWheel")),
            Bounds(window, Named<Button>(window, "PrimarySwatch")),
            Bounds(window, Named<Button>(window, "SecondarySwatch")),
            Bounds(window, Named<TextBox>(window, "PrimaryHex")),
            Grid.GetRow((Control)Named<Control>(window, "LayerList").Parent),
            Grid.GetRow((Control)Named<Control>(window, "HistoryList").Parent));
    }

    private sealed record WindowSnapshot(double MinWidth, double MinHeight, Thickness Margin,
        string Columns, string Rows, AvaloniaObject BrushParent, double BrushWidth, Dock BrushDock, bool BrushVisible,
        AvaloniaObject OptionsParent, AvaloniaObject NavigationParent,
        Rect Tools, Rect View, Rect Inspector, Rect ColorWheel, Rect PrimarySwatch, Rect SecondarySwatch,
        Rect PrimaryHex, int LayerRow, int HistoryRow);

    private static Rect Bounds(Window window, Control control)
    {
        Assert.True(control.IsEffectivelyVisible, $"{control.Name} must be visible.");
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, $"{control.Name} is collapsed: {control.Bounds}");
        var origin = control.TranslatePoint(default, window);
        Assert.True(origin.HasValue, $"{control.Name} is detached from the editor.");
        return new Rect(origin.Value, control.Bounds.Size);
    }

    private static void AssertVisibleIn(Window window, Control control, Rect host)
    {
        var bounds = Bounds(window, control);
        Assert.True(host.Inflate(1).Contains(bounds), $"{control.Name ?? control.Tag} is clipped: {bounds}; host {host}.");
    }

    private static Button VisibleButton(Window window, params string[] labels) =>
        Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible
            && labels.Any(label => new[] { button.Content as string, button.Tag as string, AutomationProperties.GetName(button) }
                .Any(value => string.Equals(value, label, StringComparison.OrdinalIgnoreCase))));

    private static void Click(Window window, Button button)
    {
        Assert.True(button.IsEnabled, $"{button.Content ?? button.Tag} is disabled.");
        var point = Bounds(window, button).Center;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        using (Render(window)) { }
    }

    private static SKBitmap Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        return SKBitmap.Decode(stream)!;
    }

    private static bool HasBackdropColor(SKBitmap frame)
    {
        // Use a deliberate fixture color (not a branded palette) and sample
        // multiple rows, so a token strip cannot pass as a real backdrop.
        int rows = 0;
        for (int y = 65; y < frame.Height - 16; y += 17)
        {
            for (int x = 3; x < frame.Width - 3; x += 11)
            {
                var color = frame.GetPixel(x, y);
                if (color.Red > 155 && color.Green < 52 && color.Blue > 110)
                {
                    ++rows;
                    break;
                }
            }
        }
        return rows >= 5;
    }

    private sealed class ThemeFixture : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("gmpdt-authored-workspace-tests-");
        internal string Path => System.IO.Path.Combine(root.FullName, "fixture.gmpdt-theme");
        internal string Installed => System.IO.Path.Combine(root.FullName, "installed");
        internal string Surround => System.IO.Path.Combine(root.FullName, "surround.json");

        internal ThemeFixture(bool useBundledTestFont = false, bool useDesktopRails = false)
        {
            const string manifest = """
                {
                  "version":3,"id":"qa-authored-workspace","name":"Workspace fixture","defaultVariant":"authored",
                  "assets":{"plate":"assets/plate.png"},
                  "variants":{
                    "authored":{
                      "theme":{"version":2,"colors":{"window":"#191819","canvas":"#444444"},"skin":{}},
                      "chrome":{"layout":"period-scene","scenes":{"workspace":"plate"},
                                "workspaceLayout":{"leftWidth":128,"rightWidth":156,"gap":12,"padding":16,
                                                   "left":["tools","brushes"],"right":["layers","history","colors"],
                                                   "brushControls":"under-canvas","navigation":"under-canvas","colorPicker":"hue-strip"}}
                    },
                    "reordered":{
                      "theme":{"version":2,"colors":{"window":"#191819"},"skin":{}},
                      "chrome":{"layout":"period-scene","scenes":{"workspace":"plate"},
                                "workspaceLayout":{"leftWidth":181,"rightWidth":220,"gap":6,"padding":24,
                                                   "left":["brushes","tools"],"right":["colors","layers","history"],
                                                   "brushControls":"top","navigation":"status-bar"}}
                    },
                    "older":{
                      "theme":{"version":2,"colors":{"window":"#212121"},"skin":{}},
                      "chrome":{"layout":"period-scene","scenes":{"workspace":"plate"}}
                    }
                  }
                }
                """;
            var data = JsonNode.Parse(manifest)!.AsObject();
            if (useDesktopRails)
            {
                var layout = data["variants"]!["authored"]!["chrome"]!["workspaceLayout"]!;
                layout["leftWidth"] = 216;
                layout["rightWidth"] = 264;
                data["variants"]!["authored"]!["theme"]!["skin"] = JsonNode.Parse("""
                    {
                      "radius":0,"border":1,"transitionMs":0,
                      "controls":{"button":{
                        "normal":{"top":"#100C0A","bottom":"#100C0A","edge":"#59403A","text":"#F2E8DC","finish":"flat"},
                        "hover":{"top":"#211815","bottom":"#211815","edge":"#FF715D","text":"#F2E8DC","finish":"flat"},
                        "pressed":{"top":"#432423","bottom":"#432423","edge":"#FF715D","text":"#F2E8DC","finish":"flat"}
                      }}
                    }
                    """);
            }
            var sameLayout = data["variants"]!["authored"]!.DeepClone();
            sameLayout["theme"]!["colors"]!["text"] = "#E7B98D";
            data["variants"]!["new-ink"] = sameLayout;
            if (useBundledTestFont)
            {
                data["assets"]!["interface"] = "assets/interface.ttf";
                foreach (var (_, variant) in data["variants"]!.AsObject())
                {
                    var chrome = variant!["chrome"]!;
                    chrome["bodyFont"] = "interface";
                    chrome["headingFont"] = "interface";
                }
            }
            using var zip = ZipFile.Open(Path, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open())) writer.Write(data.ToJsonString());
            using var bitmap = new SKBitmap(64, 64);
            bitmap.Erase(new SKColor(197, 12, 149));
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            using (var asset = zip.CreateEntry("assets/plate.png").Open()) png.SaveTo(asset);
            if (useBundledTestFont)
            {
                // Exercise the archive font path without adding a themed or local-system
                // font fixture to the repository. This is the app's existing dependency.
                using var input = AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Regular.ttf"));
                using var asset = zip.CreateEntry("assets/interface.ttf").Open();
                input.CopyTo(asset);
            }
        }

        public void Dispose() => root.Delete(recursive: true);
    }
}
