// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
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

public sealed class StandalonePeriodThemeTests
{
    private static readonly string[] SceneNames = ["workspace", "settings", "effects", "dialog", "gallery", "title", "settings-title", "settings-apply", "settings-exit"];
    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4/37PfwAJRQOqJ7vU0QAAAABJRU5ErkJggg==";
    private const string Period = """{"layout":"period-scene"}""";
    private const string PeriodWithArt = """{"layout":"period-scene","scenes":{"workspace":"leaf","dialog":"leaf"}}""";

    [Fact]
    public void PeriodChromeAcceptsEveryDocumentedSceneRoleWithAnIndexedPng()
    {
        var roleMap = new JsonObject();
        foreach (var role in SceneNames) roleMap[role] = "leaf";
        using var source = Package(new JsonObject { ["layout"] = "period-scene", ["scenes"] = roleMap }.ToJsonString());
        var package = EditorThemePackage.Read(source);
        var chrome = package.Variants["period"].Chrome;
        Assert.Equal("period-scene", chrome.Layout);
        Assert.NotNull(chrome.Scenes);
        Assert.Equal(SceneNames.Order(), chrome.Scenes.Keys.Order());
        Assert.All(chrome.Scenes.Values, asset => Assert.Equal("leaf", asset));
        Assert.True(package.TryGetAsset("leaf", out var image));
        Assert.Equal(EditorThemeAssetKind.Png, image.Kind);
    }

    [Theory]
    [InlineData(Period)]
    [InlineData("""{"layout":"period-scene","scenes":{}}""")]
    [InlineData("""{"layout":"period-scene","scenes":null}""")]
    public void PeriodChromeDoesNotRequireArt(string chrome)
    {
        using var source = Package(chrome);
        var value = EditorThemePackage.Read(source).Variants["period"].Chrome;
        Assert.Equal("period-scene", value.Layout);
        Assert.True(value.Scenes == null || value.Scenes.Count == 0);
    }

    [Theory]
    [InlineData("""{"layout":"Period-Scene"}""")]
    [InlineData("""{"layout":"https://example.invalid/skin"}""")]
    [InlineData("""{"layout":1}""")]
    [InlineData("""{"scenes":{"workspace":"leaf"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":["leaf"]}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"unknown":"leaf"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"Workspace":"leaf"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":null}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":""}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":"missing"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":"assets/leaf.png"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":"notice"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":"leaf","workspace":"leaf"}}""")]
    [InlineData("""{"layout":"period-scene","scenes":{"workspace":"leaf","Workspace":"leaf"}}""")]
    public void InvalidChromeInAnInactiveVariantRejectsTheWholePackage(string invalidChrome)
    {
        using var source = Package(PeriodWithArt, secondChrome: invalidChrome);
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(source));
    }

    [AvaloniaFact]
    public void SceneResourcesFollowVariantAcrossOwnedWindowDecorationAndDefaultReset()
    {
        using var scratch = new Scratch();
        var window = new MainWindow((string)null!);
        var owned = new Window { Width = 260, Height = 140 };
        window.ApplyEditorTheme(EditorThemePreferences.LoadStartup());
        window.Show();
        try
        {
            MainWindow.InheritDialogSkin(window, owned);
            owned.Show(window);
            Draw(window);

            Assert.False(ThemeSurfaces.HasPeriodChrome(window));
            Assert.False(ThemeSurfaces.HasPeriodChrome(owned));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "workspace"));
            using (var valid = Package(PeriodWithArt))
                Assert.True(window.InstallStandaloneTheme(scratch.Write(valid), scratch.Installed));

            Assert.True(ThemeSurfaces.HasPeriodChrome(window));
            Assert.True(ThemeSurfaces.HasPeriodChrome(owned));
            Assert.IsType<ImageBrush>(ThemeSurfaces.PeriodArt(window, "workspace"));
            Assert.IsType<ImageBrush>(ThemeSurfaces.PeriodArt(owned, "dialog"));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "settings"));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "missing-role"));
            var view = window.FindControl<DocumentView>("View")!;
            var oldImage = Assert.IsType<ImageBrush>(ThemeSurfaces.PeriodArt(window, "workspace")).Source;
            var originalDoc = view.Document;
            var originalRevision = originalDoc.DisplayRevision;
            var originalHistory = originalDoc.HI;

            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Decoration = 0 }));
            Draw(owned);
            Assert.True(ThemeSurfaces.HasPeriodChrome(window));
            Assert.True(ThemeSurfaces.HasPeriodChrome(owned));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "workspace"));
            Assert.Null(ThemeSurfaces.PeriodArt(owned, "dialog"));
            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Decoration = .7 }));
            var restoredBrush = Assert.IsType<ImageBrush>(ThemeSurfaces.PeriodArt(window, "workspace"));
            Assert.NotSame(oldImage, restoredBrush.Source);

            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "plain" }));
            Draw(owned);
            Assert.Equal("qa-period", window.CurrentStandaloneThemeId);
            Assert.False(ThemeSurfaces.HasPeriodChrome(window));
            Assert.False(ThemeSurfaces.HasPeriodChrome(owned));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "workspace"));
            Assert.Null(ThemeSurfaces.PeriodArt(owned, "dialog"));

            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "period" }));
            var accepted = window.CurrentStandaloneThemeOptions;
            using (var failing = Package(PeriodWithArt, secondChrome: """{"layout":"period-scene","scenes":{"gallery":"notice"}}"""))
                Assert.Throws<InvalidDataException>(() => window.InstallStandaloneTheme(scratch.Write(failing, "rejected"), scratch.Installed));
            Assert.Equal(accepted, window.CurrentStandaloneThemeOptions);
            Assert.True(ThemeSurfaces.HasPeriodChrome(window));

            window.DeactivateStandaloneTheme();
            Draw(window);
            Assert.Null(window.CurrentStandaloneThemeId);
            Assert.False(ThemeSurfaces.HasPeriodChrome(window));
            Assert.False(ThemeSurfaces.HasPeriodChrome(owned));
            Assert.Null(ThemeSurfaces.PeriodArt(window, "workspace"));
            Assert.Null(ThemeSurfaces.PeriodArt(owned, "dialog"));
            Assert.Same(originalDoc, view.Document);
            Assert.Equal(originalHistory, originalDoc.HI);
            Assert.Equal(originalRevision, originalDoc.DisplayRevision);
        }
        finally
        {
            owned.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void QuickEffectsKeyboardTransitionAndEscapeDoNotModifyTheDocument()
    {
        using var scratch = new Scratch();
        var window = new MainWindow((string)null!) { Width = 1000, Height = 700 };
        window.ApplyEditorTheme(EditorThemePalette.Black);
        window.Show();
        try
        {
            using var valid = Package(PeriodWithArt);
            Assert.True(window.InstallStandaloneTheme(scratch.Write(valid), scratch.Installed));
            Draw(window);
            var view = window.FindControl<DocumentView>("View")!;
            var doc = view.Document;
            var history = doc.HI;
            var revision = doc.DisplayRevision;
            var effects = window.FindControl<MenuItem>("EffectsMenu")!;
            effects.IsSubMenuOpen = true;
            Draw(window);
            Assert.False(effects.IsSubMenuOpen);
            var category = FindAutomation<ListBox>(window, "PeriodEffectCategories");
            var commands = FindAutomation<ListBox>(window, "PeriodEffectCommands");
            Assert.NotEmpty(category.Items);
            Assert.NotEmpty(commands.Items);
            Assert.NotNull(commands.SelectedItem);

            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Draw(window);
            Assert.True(commands.IsKeyboardFocusWithin);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Draw(window);
            Assert.DoesNotContain(window.GetVisualDescendants(),
                visual => visual is Control control && AutomationProperties.GetAutomationId(control) == "PeriodQuickEffects");
            Assert.Equal(history, doc.HI);
            Assert.Equal(revision, doc.DisplayRevision);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SettingsShowsPeriodActionsAndExitClosesWithoutChangingPreferences()
    {
        using var scratch = new Scratch();
        var window = new MainWindow((string)null!) { Width = 1000, Height = 700 };
        window.ApplyEditorTheme(EditorThemePalette.Black);
        window.Show();
        try
        {
            using var valid = Package(PeriodWithArt);
            Assert.True(window.InstallStandaloneTheme(scratch.Write(valid), scratch.Installed));
            var original = window.CurrentStandaloneThemeOptions;
            var run = window.ShowEditorSettingsAsync();
            var settings = Assert.Single(window.OwnedWindows, child => child.Title == "Settings");
            Draw(settings);
            Assert.Contains(settings.GetVisualDescendants().OfType<Button>(), button => button.Name == "PeriodConfigApply");
            var exit = Assert.Single(settings.GetVisualDescendants().OfType<Button>(), button => button.Name == "PeriodConfigExit");
            Assert.True(exit.IsCancel);
            Assert.Equal("EXIT", AutomationProperties.GetName(exit));
            settings.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(settings.IsVisible);
            await run;
            Assert.Equal(original, window.CurrentStandaloneThemeOptions);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SavePromptEscapeCancelsAndKeepsSaveAsTheDefaultAction()
    {
        using var scratch = new Scratch();
        var owner = new MainWindow((string)null!) { Width = 1000, Height = 700 };
        owner.ApplyEditorTheme(EditorThemePalette.Black);
        owner.Show();
        try
        {
            using var valid = Package(PeriodWithArt);
            Assert.True(owner.InstallStandaloneTheme(scratch.Write(valid), scratch.Installed));
            var result = Dialogs.ConfirmSave(owner, "Editing study.gmpdt");
            // Modal registration can be delayed by the owner dispatcher in the
            // headless host. Preserve rather than hide any early dialog exception.
            for (int i = 0; i < 50 && !owner.OwnedWindows.Any(child => child.Title == "Unsaved changes"); ++i)
            {
                if (result.IsFaulted) await result;
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
            if (result.IsFaulted) await result;
            var dialog = Assert.Single(owner.OwnedWindows, child => child.Title == "Unsaved changes");
            Draw(dialog);
            var actions = dialog.GetVisualDescendants().OfType<Button>().Where(button => button.IsVisible).ToArray();
            Assert.True(Assert.Single(actions, button => AutomationProperties.GetName(button) == "Save").IsDefault);
            Assert.False(Assert.Single(actions, button => AutomationProperties.GetName(button) == "Discard").IsDefault);
            Assert.True(Assert.Single(actions, button => AutomationProperties.GetName(button) == "Cancel").IsCancel);
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(dialog.IsVisible);
            Assert.Equal(SaveDecision.Cancel, await result);
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
        }
    }

    private static T FindAutomation<T>(Window window, string id) where T : Control =>
        Assert.Single(window.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);

    private static void Draw(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static MemoryStream Package(string chrome, string secondChrome = """{"surface":"leaf"}""")
    {
        // Use literal JSON so strict duplicate-key and invalid JSON type cases reach
        // the installed package reader rather than being normalized by a serializer.
        const string theme = """{"version":2,"colors":{"window":"#1B1315","surface":"#181113","border":"#766363"},"skin":{"radius":0,"border":1,"transitionMs":0,"tabNavigation":"default"}}""";
        var manifest = $$"""
            {
              "version":3,"id":"qa-period","name":"Period compatibility fixture","defaultVariant":"period",
              "assets":{"leaf":"assets/leaf.png","notice":"assets/notice.txt"},
              "settings":{"decoration":1,"reducedMotion":true,"audioEnabled":false,"audioVolume":0},
              "variants":{
                "period":{"theme":{{theme}},"chrome":{{chrome}}},
                "plain":{"theme":{{theme}},"chrome":{{secondChrome}}}
              }
            }
            """;
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "manifest.json", Encoding.UTF8.GetBytes(manifest));
            Write(zip, "assets/leaf.png", Convert.FromBase64String(Pixel));
            Write(zip, "assets/notice.txt", "QA test fixture"u8);
        }
        stream.Position = 0;
        return stream;
    }

    private static void Write(ZipArchive zip, string name, ReadOnlySpan<byte> contents)
    {
        using var destination = zip.CreateEntry(name).Open();
        destination.Write(contents);
    }

    private sealed class Scratch : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-qa-period-").FullName;
        public string Installed => Path.Combine(root, "installed");

        public string Write(Stream bytes, string name = "valid")
        {
            var path = Path.Combine(root, name + ".gmpdt-theme");
            using var output = File.Create(path);
            bytes.CopyTo(output);
            return path;
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
