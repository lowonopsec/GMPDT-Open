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
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class SettingsHubTests
{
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
            Assert.Contains(dialog.GetLogicalDescendants().OfType<ComboBox>(),
                control => AutomationProperties.GetName(control) == "Theme preset");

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
    public void TenDistinctMitAdaptationsAreAddedWithoutChangingEarlierPresets()
    {
        string[] added =
        {
            "Nord",
            "Dracula",
            "Solarized Dark",
            "Ayu Mirage",
            "Tokyo Night Storm",
            "Rosé Pine Moon",
            "One Dark Pro",
            "Catppuccin Frappé",
            "Catppuccin Macchiato",
            "Catppuccin Mocha",
        };
        var presets = EditorThemePalette.Presets;
        Assert.Equal(17, presets.Count);
        Assert.Equal(new[] { "Cherry Blossom", "Willow", "Wisteria", "Yellow Rose", "Autumn Maple", "Snow", "Red Plum" },
            presets.Take(7).Select(item => item.Name));
        Assert.Equal(added, presets.Skip(7).Select(item => item.Name));
        Assert.Equal(17, presets.Select(item => item.Palette[EditorThemeRole.Window]).Distinct().Count());
        Assert.Equal("#000000", EditorThemePalette.Hex(EditorThemePalette.Black[EditorThemeRole.Window]));
    }
}