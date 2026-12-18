// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PeriodSettingsTests
{
    [AvaloniaFact]
    public async Task ApplyPersistsThemeRowsAndExitDiscardsOnlyUnappliedThemeChanges()
    {
        using var temp = new Fixture();
        var editor = temp.Editor;
        var opened = editor.ShowEditorSettingsAsync();
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(editor.OwnedWindows);
        var shell = Find<Border>(dialog, "PeriodConfigScene");
        var choice = Find<ComboBox>(dialog, "PeriodConfigVariant");
        var apply = Find<Button>(dialog, "PeriodConfigApply");
        var exit = Find<Button>(dialog, "PeriodConfigExit");
        Assert.Equal("APPLY", AutomationProperties.GetName(apply));
        Assert.Equal("EXIT", AutomationProperties.GetName(exit));
        Assert.True(exit.IsCancel);
        Assert.Same(ThemeSurfaces.PeriodArt(dialog, "settings"), shell.Background);

        var zoom = Find<CheckBox>(dialog, "SmoothCanvasZoom");
        zoom.IsChecked = true;
        Click(zoom);
        Assert.Equal("1", File.ReadAllText(Path.Combine(temp.DirectoryPath, "smooth-zoom.txt")));
        choice.SelectedItem = "Ember";
        Assert.Equal("dusk", editor.CurrentStandaloneThemeOptions.Variant);
        Click(apply);
        Assert.Equal("ember", editor.CurrentStandaloneThemeOptions.Variant);
        Assert.Equal("Ember", choice.SelectedItem);

        choice.SelectedItem = "Dusk";
        Click(exit);
        await opened;
        Assert.Equal("ember", editor.CurrentStandaloneThemeOptions.Variant);
        Assert.Equal("1", File.ReadAllText(Path.Combine(temp.DirectoryPath, "smooth-zoom.txt")));
    }

    [AvaloniaFact]
    public async Task ConfigDeepLinkUsesExistingSettingsAndUnloadingRestoresStandardLayoutLive()
    {
        using var temp = new Fixture();
        var editor = temp.Editor;
        var opened = editor.ShowEditorSettingsAsync("updates");
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(editor.OwnedWindows);
        Assert.NotNull(Find<CheckBox>(dialog, "CheckUpdatesAtStartup"));
        Assert.NotNull(Find<Button>(dialog, "PeriodConfigBack"));
        await editor.ShowEditorSettingsAsync("automation");
        Assert.Same(dialog, Assert.Single(editor.OwnedWindows));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<CheckBox>(),
            control => Equals(control.Content, "Enable local MCP control"));

        editor.DeactivateStandaloneTheme();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(editor.CurrentStandaloneThemeId);
        Assert.Equal(668d, dialog.Width);
        Assert.Equal(515d, dialog.Height);
        Assert.DoesNotContain(dialog.GetLogicalDescendants().OfType<Border>(), b => b.Name == "PeriodConfigScene");
        var categories = Find<ListBox>(dialog, "SettingsCategories");
        Assert.Equal(6, categories.SelectedIndex);
        Assert.Contains(dialog.GetLogicalDescendants().OfType<CheckBox>(),
            control => Equals(control.Content, "Enable local MCP control"));
        dialog.Close();
        await opened;
    }

    [AvaloniaFact]
    public async Task LegacySettingsKeepsItsPlainHeadingAndExistingOptionOrder()
    {
        using var temp = new Fixture(install: false);
        var editor = temp.Editor;
        var opened = editor.ShowEditorSettingsAsync("interface");
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(editor.OwnedWindows);
        Assert.False(ThemeSurfaces.HasPackageChrome(dialog));
        Assert.Equal(668d, dialog.Width);
        Assert.Equal(515d, dialog.Height);
        var page = Assert.IsType<StackPanel>(Find<ContentControl>(dialog, "SettingsPageContent").Content);
        Assert.Equal("User Interface", Assert.IsType<TextBlock>(page.Children[0]).Text);
        var interfaceOptions = Assert.IsType<StackPanel>(page.Children[1]);
        var shortcut = interfaceOptions.Children.OfType<Button>().Single(button => Equals(button.Content, "Keyboard Shortcuts…"));
        var sounds = Find<CheckBox>(dialog, "InterfaceSounds");
        var install = interfaceOptions.Children.OfType<Button>().Single(button => Equals(button.Content, "Install Standalone Theme…"));
        Assert.True(interfaceOptions.Children.IndexOf(shortcut) < interfaceOptions.Children.IndexOf(sounds));
        Assert.True(interfaceOptions.Children.IndexOf(sounds) < interfaceOptions.Children.IndexOf(install));
        Assert.DoesNotContain(interfaceOptions.Children.OfType<Button>(), button =>
            Equals(button.Content, "Theme Options…") && button.IsVisible);
        dialog.Close();
        await opened;
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        Assert.Single(window.GetLogicalDescendants().OfType<T>(), control => control.Name == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class Fixture : IDisposable
    {
        private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4/37PfwAJRQOqJ7vU0QAAAABJRU5ErkJggg==";

        internal string DirectoryPath { get; } = Directory.CreateTempSubdirectory("gmpdt-period-config-").FullName;
        internal MainWindow Editor { get; }

        internal Fixture(bool install = true)
        {
            string package = Path.Combine(DirectoryPath, "period.gmpdt-theme");
            WritePackage(package);
            Editor = new MainWindow(Path.Combine(DirectoryPath, "canvas.json")) { ResolveInstalledUpdateBuild = () => null };
            Editor.ApplyEditorTheme(EditorThemePalette.Black);
            Editor.Show();
            if (install) Assert.True(Editor.InstallStandaloneTheme(package, Path.Combine(DirectoryPath, "installed")));
        }

        private static void WritePackage(string path)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var manifest = zip.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(manifest, new
                {
                    version = 3, id = "test-period-config", name = "Period CONFIG Test",
                    defaultVariant = "dusk",
                    assets = new { leaf = "assets/leaf.png" },
                    variants = new
                    {
                        dusk = Variant("Dusk", "#081213"),
                        ember = Variant("Ember", "#120808"),
                    },
                });
            using var png = zip.CreateEntry("assets/leaf.png").Open();
            png.Write(Convert.FromBase64String(Pixel));
        }

        private static object Variant(string name, string color) => new
        {
            name,
            theme = new
            {
                version = 2, colors = new { window = color, surface = color, border = "#35504B" },
                skin = new { radius = 0, border = 1, transitionMs = 0, tabNavigation = "default" },
            },
            chrome = new { layout = "period-scene", scenes = new { settings = "leaf" } },
        };

        public void Dispose()
        {
            foreach (var dialog in Editor.OwnedWindows.ToArray()) dialog.Close();
            Editor.Close();
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
