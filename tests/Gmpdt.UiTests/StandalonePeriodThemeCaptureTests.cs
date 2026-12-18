// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Opt-in Skia headless capture of the actual editor and its real controls, not a
/// mockup and not a native compositor test. Only theme-package state is recorded
/// in an isolated temporary installation. The opened art is never saved over.
/// </summary>
public sealed class StandalonePeriodThemeCaptureTests
{
    [AvaloniaFact]
    public async Task CaptureStandalonePackageOnRealEditorSurfaces()
    {
        var output = Environment.GetEnvironmentVariable("GMPDT_PREVIEW_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(output)) return;
        var packagePath = Environment.GetEnvironmentVariable("GMPDT_PREVIEW_CAPTURE_PACKAGE")
            ?? Environment.GetEnvironmentVariable("GMPDT_STANDALONE_THEME_CAPTURE_PACKAGE");
        var artwork = Environment.GetEnvironmentVariable("GMPDT_PREVIEW_CAPTURE_ART");
        Assert.True(File.Exists(packagePath), "Set GMPDT_PREVIEW_CAPTURE_PACKAGE to a built .gmpdt-theme.");
        Assert.True(File.Exists(artwork), "Set GMPDT_PREVIEW_CAPTURE_ART to an original, disposable image fixture.");
        Directory.CreateDirectory(output);

        var storage = Directory.CreateTempSubdirectory("gmpdt-period-capture-").FullName;
        var galleryFolder = Path.Combine(storage, "artwork");
        Directory.CreateDirectory(galleryFolder);
        var fixture = Path.Combine(galleryFolder, Path.GetFileName(artwork));
        File.Copy(artwork, fixture);
        var galleryArt = Environment.GetEnvironmentVariable("GMPDT_PREVIEW_CAPTURE_GALLERY_ART");
        if (!string.IsNullOrWhiteSpace(galleryArt))
        {
            Assert.True(Directory.Exists(galleryArt), "Point the capture gallery variable to disposable artwork fixtures.");
            var extras = Directory.EnumerateFiles(galleryArt, "*", SearchOption.TopDirectoryOnly)
                .Where(path => DocumentIo.CanOpen(path)
                    && !Path.GetFullPath(path).Equals(Path.GetFullPath(artwork),
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(6).ToArray();
            for (int index = 0; index < extras.Length; ++index)
                File.Copy(extras[index], Path.Combine(galleryFolder, $"{Path.GetFileNameWithoutExtension(fixture)} {(index + 1):D2}{Path.GetExtension(extras[index])}"));
        }
        var editor = new MainWindow((string)null!) { Width = 1100, Height = 780 };
        editor.ApplyEditorTheme(EditorThemePalette.Black);
        editor.InitializeStudioLayout();
        editor.Show();
        try
        {
            editor.ExecuteAutomation("open_image", JsonSerializer.SerializeToElement(new { path = fixture }));
            var view = editor.FindControl<DocumentView>("View")!;
            var actual = view.Document;
            using (var witness = DocumentIo.Open(fixture))
            {
                Assert.Equal(witness.W, actual.W);
                Assert.Equal(witness.H, actual.H);
                Assert.Equal(Px.Get(witness.Active.Bmp), Px.Get(actual.Active.Bmp));
            }
            view.Fit();
            Capture(editor, "00-default-workspace");
            var package = EditorThemePackage.Read(packagePath);
            Assert.True(editor.InstallStandaloneTheme(packagePath, storage));
            var periodVariants = package.Variants
                .Where(entry => entry.Value.Chrome.Layout == EditorThemePackage.PeriodLayout)
                .Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray();
            Assert.NotEmpty(periodVariants);

            foreach (var variant in periodVariants)
            {
                Assert.True(editor.ApplyStandaloneThemeOptions(editor.CurrentStandaloneThemeOptions with { Variant = variant }));
                Assert.True(ThemeSurfaces.HasPeriodChrome(editor));
                Assert.Same(actual, view.Document);
                CaptureWorkspace(800, 600, variant + "-workspace-800x600");
                CaptureWorkspace(1920, 1080, variant + "-workspace-1920x1080");
                CaptureWorkspace(1100, 780, variant + "-workspace");

                var settingsTask = editor.ShowEditorSettingsAsync();
                var settings = await Opened("Settings", settingsTask);
                try { Capture(settings, variant + "-config"); }
                finally { settings.Close(); }
                await settingsTask;

                var galleryTask = editor.ShowArtworkGalleryAsync(galleryFolder);
                var gallery = await Opened("Local Artwork Gallery", galleryTask);
                try
                {
                    // Actual file scanning/thumbnail construction can complete
                    // after the first frame. Wait for a realized list or bounded
                    // timeout on the dispatcher, then capture the owned window.
                    for (int attempt = 0; attempt < 24; ++attempt)
                    {
                        Dispatcher.UIThread.RunJobs();
                        if (gallery.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null)) break;
                        await Task.Delay(45, TestContext.Current.CancellationToken);
                    }
                    Capture(gallery, variant + "-gallery");
                }
                finally { gallery.Close(); }
                await galleryTask;
            }

            var primaryVariant = periodVariants.Contains(package.DefaultVariant) ? package.DefaultVariant : periodVariants[0];
            Assert.True(editor.ApplyStandaloneThemeOptions(editor.CurrentStandaloneThemeOptions with { Variant = primaryVariant }));
            editor.FindControl<MenuItem>("EffectsMenu")!.IsSubMenuOpen = true;
            Capture(editor, primaryVariant + "-quick-effects");
            Assert.Contains(editor.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "PeriodQuickEffects");
            editor.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(editor.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "PeriodQuickEffects");

            var libraryTask = editor.ShowEffectDiscoveryAsync();
            var library = await Opened("Effects Library", libraryTask);
            try
            {
                for (int attempt = 0; attempt < 24; ++attempt)
                {
                    Dispatcher.UIThread.RunJobs();
                    if (library.GetVisualDescendants().OfType<Image>().Count(image => image.Source != null) >= 6) break;
                    await Task.Delay(45, TestContext.Current.CancellationToken);
                }
                Capture(library, primaryVariant + "-effects-library");
            }
            finally { library.Close(); }
            await libraryTask;

            var saveTask = Dialogs.ConfirmSave(editor, Path.ChangeExtension(Path.GetFileName(fixture), ".gmpdt"));
            var save = await Opened("Unsaved changes", saveTask);
            try { Capture(save, primaryVariant + "-save-prompt"); }
            finally { save.Close(); }
            Assert.Equal(SaveDecision.Cancel, await saveTask);

            editor.DeactivateStandaloneTheme();
            Capture(editor, "99-restored-workspace");
            Assert.False(ThemeSurfaces.HasPeriodChrome(editor));
        }
        finally
        {
            foreach (var owned in editor.OwnedWindows.ToArray()) owned.Close();
            editor.Close();
            Directory.Delete(storage, recursive: true);
        }

        async Task<Window> Opened(string title, Task pending)
        {
            for (int i = 0; i < 50; ++i)
            {
                Dispatcher.UIThread.RunJobs();
                if (pending.IsFaulted) await pending;
                if (editor.OwnedWindows.Any(child => child.Title == title))
                    return Assert.Single(editor.OwnedWindows, child => child.Title == title);
                if (pending.IsCompleted) break;
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
            if (pending.IsFaulted) await pending;
            throw new InvalidOperationException($"Expected the real {title} dialog. Open windows: {string.Join(", ", editor.OwnedWindows.Select(child => child.Title))}.");
        }

        void Capture(Window window, string name)
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(output, name + ".png"));
        }

        void CaptureWorkspace(int width, int height, string name)
        {
            editor.Width = width;
            editor.Height = height;
            Dispatcher.UIThread.RunJobs();
            var view = editor.FindControl<DocumentView>("View")!;
            Assert.True(view.IsVisible);
            view.Fit();
            Capture(editor, name);
        }
    }
}
