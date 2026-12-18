// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class SettingsHubTests
{
    [Fact]
    public void SimultaneousClicksHaveHeadroomWithoutLimiting()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Gmpdt.Sound.Tool.wav")!;
        using var reader = new BinaryReader(stream);
        stream.Position = 44;
        int peak = 0;
        while (stream.Position < stream.Length)
            peak = Math.Max(peak, Math.Abs((int)reader.ReadInt16()));
        Assert.True(MainWindow.MaxClicks > 1);
        Assert.InRange(peak * MainWindow.MaxClicks, 1, short.MaxValue);
    }

    [AvaloniaFact]
    public async Task InterfaceClickOptInPersistsAndOnlyOneSoundIsEmbedded()
    {
        var assembly = typeof(MainWindow).Assembly;
        Assert.Equal("Gmpdt.Sound.Tool.wav", Assert.Single(assembly.GetManifestResourceNames(),
            name => name.StartsWith("Gmpdt.Sound.", StringComparison.Ordinal)));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            foreach (bool expected in new[] { false, true, false })
            {
                var editor = new MainWindow(Path.Combine(folder.FullName, "canvas.json")) { ResolveInstalledUpdateBuild = () => null };
                editor.Show();
                var settings = editor.ShowEditorSettingsAsync();
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.Single(editor.OwnedWindows);
                var check = Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(), x => x.Name == "InterfaceSounds");
                Assert.Equal(expected, check.IsChecked);
                check.IsChecked = !expected;
                check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                dialog.Close();
                await settings;
                editor.Close();
            }
        }
        finally { folder.Delete(true); }
    }

    [AvaloniaFact]
    public async Task SettingsMenuOpensOneOwnedDialogWithCategorizedPreferences()
    {
        var editor = new MainWindow { ResolveInstalledUpdateBuild = () => null };
        editor.Show();
        try
        {
            var menu = editor.FindControl<MenuItem>("OpenSettingsMenu")!;
            Assert.True(menu.IsEnabled);
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(editor.OwnedWindows);
            Assert.Equal("Settings", dialog.Title);
            var nav = Assert.Single(dialog.GetLogicalDescendants().OfType<ListBox>(),
                list => list.Name == "SettingsCategories");
            Assert.Equal(new[] { "User Interface", "Pen & Tablet", "Graphics", "Updates", "Recovery", "Plugins", "Automation" },
                nav.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName));
            Assert.Equal(0, nav.SelectedIndex);
            Assert.Contains(dialog.GetLogicalDescendants().OfType<CheckBox>(), item => item.Name == "SmoothCanvasZoom");
            using (var frame = dialog.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("GMPDT_TEST_SETTINGS_CAPTURE") is { Length: > 0 } output)
                    frame.Save(output, PngBitmapEncoderOptions.Default);
            }
            var palette = Assert.Single(dialog.GetLogicalDescendants().OfType<ComboBox>(),
                control => AutomationProperties.GetName(control) == "Color palette theme");
            var skins = Assert.Single(dialog.GetLogicalDescendants().OfType<ComboBox>(),
                control => AutomationProperties.GetName(control) == "Full skin theme");
            Assert.Contains("Aero", skins.Items);
            Assert.DoesNotContain("Aero", palette.Items);
            Assert.Equal(new[]
            {
                "Choose colors…", "Default · Black", "Cherry Blossom", "Willow", "Wisteria",
                "Yellow Rose", "Autumn Maple", "Snow", "Red Plum", "Custom color palette",
            }, palette.Items.Cast<string>());
            Assert.Contains("Default · Black", palette.Items);
            Assert.DoesNotContain("Default · Black", skins.Items);
            Assert.Null(palette.ItemTemplate);
            Assert.Null(palette.SelectionBoxItemTemplate);
            Assert.NotNull(skins.ItemTemplate);
            Assert.Same(skins.ItemTemplate, skins.SelectionBoxItemTemplate);
            foreach (var (name, _) in EditorThemeSkin.Presets)
            {
                var row = Assert.IsType<StackPanel>(skins.ItemTemplate!.Build(name));
                Assert.IsType<MainWindow.SkinPickerThumbnail>(row.Children[0]);
                Assert.Equal(name, Assert.IsType<TextBlock>(row.Children[1]).Text);
            }
            var placeholder = Assert.IsType<StackPanel>(skins.ItemTemplate!.Build("Choose a full skin…"));
            Assert.IsType<TextBlock>(Assert.Single(placeholder.Children));
            skins.SelectedItem = "Aero";
            dialog.UpdateLayout();
            using (var frame = dialog.CaptureRenderedFrame())
            {
                if (Environment.GetEnvironmentVariable("GMPDT_SKIN_PICKER_CAPTURE") is { Length: > 0 } output)
                    frame!.Save(output, PngBitmapEncoderOptions.Default);
            }
            Assert.Contains(dialog.GetVisualDescendants(), control => control is MainWindow.SkinPickerThumbnail);

            await editor.ShowEditorSettingsAsync("plugins");
            Assert.Same(dialog, Assert.Single(editor.OwnedWindows));
            Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Manage Plugins…"));
            nav.SelectedIndex = 2;
            Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "Graphics Diagnostics…"));
            nav.SelectedIndex = 6;
            var mcp = Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(),
                item => Equals(item.Content, "Enable local MCP control"));
            Assert.False(mcp.IsChecked);
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(editor.OwnedWindows);
        }
        finally { editor.Close(); }
    }

    [AvaloniaFact]
    public async Task CompactChromeAffectsOnlyTopRowsAndSurvivesRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gmpdt-compact-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "canvas-surround.json");
        var editor = new MainWindow(path) { ResolveInstalledUpdateBuild = () => null };
        try
        {
            editor.Show();
            editor.UpdateLayout();
            var menu = editor.FindControl<Menu>("EditorMenu")!;
            var actionBar = editor.FindControl<Border>("EditorActionBar")!;
            var tools = editor.FindControl<Border>("RasterToolOptions")!;
            var originalMenu = menu.Bounds.Height;
            var originalTools = tools.Bounds.Height;
            var originalHeaders = menu.Items.OfType<MenuItem>().Select(item => item.Header).ToArray();
            Assert.Equal(33, actionBar.Bounds.Height);
            Capture("standard");

            var settings = editor.ShowEditorSettingsAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(editor.OwnedWindows);
            var toggle = Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(),
                item => item.Name == "CompactEditorChrome");
            Assert.False(toggle.IsChecked);
            Toggle(dialog, toggle);
            Assert.True(toggle.IsChecked);
            editor.UpdateLayout();
            Assert.Equal(23, menu.Bounds.Height);
            Assert.All(menu.Items.OfType<MenuItem>(), item => Assert.Equal(new Thickness(9, 0), item.Padding));
            Assert.True(menu.Bounds.Height <= originalMenu - 6);
            Assert.Equal(31, actionBar.Bounds.Height);
            Assert.Equal(originalTools, tools.Bounds.Height);
            Assert.Equal(originalHeaders, menu.Items.OfType<MenuItem>().Select(item => item.Header));
            Capture("compact");

            var reopened = new MainWindow(path) { ResolveInstalledUpdateBuild = () => null };
            try
            {
                reopened.Show();
                reopened.UpdateLayout();
                Assert.Equal(23, reopened.FindControl<Menu>("EditorMenu")!.Bounds.Height);
            }
            finally { reopened.Close(); }

            Toggle(dialog, toggle);
            Assert.False(toggle.IsChecked);
            editor.UpdateLayout();
            Assert.Equal(originalMenu, menu.Bounds.Height);
            Assert.Equal(33, actionBar.Bounds.Height);
            Assert.Equal("0", File.ReadAllText(Path.Combine(directory, "compact-editor-chrome.txt")));
            dialog.Close();
            await settings;
        }
        finally
        {
            foreach (var owned in editor.OwnedWindows.ToArray()) owned.Close();
            editor.Close();
            Directory.Delete(directory, recursive: true);
        }

        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("GMPDT_TEST_CHROME_CAPTURE") is not { Length: > 0 } output) return;
            using var frame = editor.CaptureRenderedFrame();
            frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }

        static void Toggle(Window dialog, CheckBox toggle)
        {
            dialog.UpdateLayout();
            var point = toggle.TranslatePoint(new Point(8, toggle.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void BuiltIn_Color_Only_Presets_Keep_The_Original_Seven_And_Black()
    {
        var presets = EditorThemePalette.Presets;
        Assert.Equal(new[] { "Cherry Blossom", "Willow", "Wisteria", "Yellow Rose", "Autumn Maple", "Snow", "Red Plum" },
            presets.Select(item => item.Name));
        Assert.Equal(7, presets.Select(item => item.Palette[EditorThemeRole.Window]).Distinct().Count());
        Assert.All(presets, entry => Assert.Null(entry.Palette.Skin));
        Assert.Equal("#000000", EditorThemePalette.Hex(EditorThemePalette.Black[EditorThemeRole.Window]));
    }
}