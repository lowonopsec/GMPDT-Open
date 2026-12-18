// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class StandaloneThemeLifecycleTests
{
    [AvaloniaFact]
    public void InvalidInstallAndUnknownVariantKeepLastKnownGoodTheme()
    {
        using var scratch = new Scratch();
        using var editor = new Editor();
        var window = editor.Window;

        Assert.True(window.InstallStandaloneTheme(scratch.WritePackage("qa-orchid"), scratch.Storage));
        Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with
        {
            Variant = "daylight", Decoration = .25, ReducedMotion = true, AudioEnabled = false, AudioVolume = .3,
        }));
        var appearance = window.CurrentEditorTheme;
        var options = window.CurrentStandaloneThemeOptions;
        var background = Background(window);

        // A later, inactive variant is invalid. Partial installation is not OK.
        var invalid = scratch.WritePackage("qa-broken", valid: false);
        Assert.Throws<InvalidDataException>(() => window.InstallStandaloneTheme(invalid, scratch.Storage));
        Assert.False(window.ApplyStandaloneThemeOptions(options with { Variant = "unknown" }));
        Assert.Equal("qa-orchid", window.CurrentStandaloneThemeId);
        Assert.Equal(options, window.CurrentStandaloneThemeOptions);
        Assert.True(appearance.SameAppearance(window.CurrentEditorTheme));
        Assert.Equal(background, Background(window));

        using var reopened = new Editor();
        Assert.True(reopened.Window.RestoreStandaloneTheme(scratch.Storage));
        Assert.Equal("qa-orchid", reopened.Window.CurrentStandaloneThemeId);
        Assert.Equal(options, reopened.Window.CurrentStandaloneThemeOptions);

        // Damaged local installed data must not replace the legacy fallback
        // with half of a theme, nor cause the window to refuse to start.
        var stored = Assert.Single(Directory.EnumerateFiles(scratch.Storage, "*.gmpdt-theme"));
        File.WriteAllText(stored, "incomplete download");
        using var fallback = new Editor();
        var legacy = fallback.Window.CurrentEditorTheme;
        Assert.False(fallback.Window.RestoreStandaloneTheme(scratch.Storage));
        Assert.Null(fallback.Window.CurrentStandaloneThemeId);
        Assert.True(legacy.SameAppearance(fallback.Window.CurrentEditorTheme));
    }

    [AvaloniaFact]
    public void PerPackageOptionsSurviveSwitchingAndRestartWithoutTheOriginalDownload()
    {
        using var scratch = new Scratch();
        var orchid = scratch.WritePackage("qa-orchid");
        var thorn = scratch.WritePackage("qa-thorn");
        using (var editor = new Editor())
        {
            var window = editor.Window;
            Assert.True(window.InstallStandaloneTheme(orchid, scratch.Storage));
            var orchidDefaults = window.CurrentStandaloneThemeOptions;
            Assert.Equal("twilight", orchidDefaults.Variant);
            var orchidOptions = orchidDefaults with
            {
                Variant = "daylight", Decoration = .25, ReducedMotion = true, AudioEnabled = false, AudioVolume = .3,
            };
            Assert.True(window.ApplyStandaloneThemeOptions(orchidOptions));

            Assert.True(window.InstallStandaloneTheme(thorn, scratch.Storage));
            Assert.Equal(orchidDefaults, window.CurrentStandaloneThemeOptions);
            Assert.True(window.ApplyStandaloneThemeOptions(orchidDefaults with
            {
                Variant = "nightfall", Decoration = .7, AudioVolume = .65,
            }));
            Assert.True(window.InstallStandaloneTheme(orchid, scratch.Storage));
            Assert.Equal(orchidOptions, window.CurrentStandaloneThemeOptions);
        }

        // Imports are self-contained after install: a fresh process does not
        // need the ZIP to stay in Downloads.
        File.Delete(orchid);
        using (var editor = new Editor())
        {
            var window = editor.Window;
            Assert.True(window.RestoreStandaloneTheme(scratch.Storage));
            Assert.Equal("qa-orchid", window.CurrentStandaloneThemeId);
            Assert.Equal("daylight", window.CurrentStandaloneThemeOptions.Variant);
            Assert.Equal(.25d, window.CurrentStandaloneThemeOptions.Decoration);
            Assert.True(window.CurrentStandaloneThemeOptions.ReducedMotion);
            Assert.False(window.CurrentStandaloneThemeOptions.AudioEnabled);
            Assert.Equal(.3d, window.CurrentStandaloneThemeOptions.AudioVolume);
            window.DeactivateStandaloneTheme();
            Assert.Null(window.CurrentStandaloneThemeId);
            Assert.Null(window.CurrentStandaloneThemeOptions);
            Assert.True(EditorThemePreferences.LoadStartup().SameAppearance(window.CurrentEditorTheme));
        }

        using var defaultEditor = new Editor();
        Assert.False(defaultEditor.Window.RestoreStandaloneTheme(scratch.Storage));
        Assert.Null(defaultEditor.Window.CurrentStandaloneThemeId);
    }

    [AvaloniaFact]
    public void InstalledVariantsRethemeOpenPopupAndOwnedWindowWithoutChangingCanvas()
    {
        using var scratch = new Scratch();
        using var editor = new Editor();
        var window = editor.Window;
        var blend = window.FindControl<ComboBox>("BlendBox")!;
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        var documentHistory = doc.HI;
        var documentRevision = doc.DisplayRevision;
        view.Fit();
        var canvasPixel = CanvasPixel(window, view);
        var baselineBackground = Background(window);
        var selectedBlend = blend.SelectedIndex;
        blend.IsDropDownOpen = true;
        Render(window);
        var popup = PopupBorder(blend);
        var popupBefore = PopupAppearance(popup);

        var package = scratch.WritePackage("qa-orchid");
        Assert.True(window.InstallStandaloneTheme(package, scratch.Storage));
        Render(window);
        Assert.Same(popup, PopupBorder(blend));
        Assert.Equal(new CornerRadius(2), popup.CornerRadius);
        Assert.Equal(selectedBlend, blend.SelectedIndex);
        blend.IsDropDownOpen = false;

        var dialog = new Window { Width = 340, Height = 200, Content = "Theme lifecycle test" };
        dialog.Show(window);
        try
        {
            // Match application-owned dialogs that explicitly inherit the active theme.
            MainWindow.InheritDialogSkin(window, dialog);
            Render(dialog);
            Assert.Equal(Background(window), Background(dialog));

            foreach (var (id, color) in new[]
            {
                ("daylight", "#DACAB7"), ("nightfall", "#2B1010"), ("twilight", "#123329"),
            })
            {
                Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = id }));
                Render(window);
                Render(dialog);
                Assert.Equal(Color.Parse(color), Background(window));
                Assert.Equal(Color.Parse(color), Background(dialog));
                Assert.Same(doc, view.Document);
                Assert.Equal(documentHistory, doc.HI);
                Assert.Equal(documentRevision, doc.DisplayRevision);
                Assert.Equal(canvasPixel, CanvasPixel(window, view));
            }

            window.DeactivateStandaloneTheme();
            Render(window);
            Render(dialog);
            Assert.Null(window.CurrentStandaloneThemeId);
            Assert.Equal(baselineBackground, Background(window));
            Assert.Equal(baselineBackground, Background(dialog));
            blend.IsDropDownOpen = true;
            Render(window);
            Assert.Same(popup, PopupBorder(blend));
            Assert.Equal(popupBefore, PopupAppearance(popup));
            Assert.Equal(selectedBlend, blend.SelectedIndex);
            Assert.Equal(canvasPixel, CanvasPixel(window, view));
        }
        finally
        {
            blend.IsDropDownOpen = false;
            dialog.Close();
        }
    }

    // Dynamic theme resources can recreate brushes with the same visual values.
    private static ((Color Color, double Opacity) Background, (Color Color, double Opacity) Border, CornerRadius Radius)
        PopupAppearance(Border popup)
    {
        static (Color, double) Solid(IBrush brush)
        {
            var solid = Assert.IsAssignableFrom<ISolidColorBrush>(brush);
            return (solid.Color, solid.Opacity);
        }
        return (Solid(popup.Background), Solid(popup.BorderBrush), popup.CornerRadius);
    }
    private static Border PopupBorder(ComboBox combo) =>
        Assert.IsType<Border>(combo.GetVisualDescendants().OfType<Popup>().Single(p => p.Name == "PART_Popup").Child);

    private static Color Background(Window window) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color;

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    private static SKColor CanvasPixel(MainWindow window, DocumentView view)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var png = new MemoryStream();
        frame.Save(png);
        png.Position = 0;
        using var pixels = SKBitmap.Decode(png);
        Assert.NotNull(pixels);
        var rect = view.ImageRect;
        var local = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var point = view.TranslatePoint(local, window);
        Assert.NotNull(point);
        int x = (int)Math.Round(point.Value.X);
        int y = (int)Math.Round(point.Value.Y);
        Assert.InRange(x, 0, pixels.Width - 1);
        Assert.InRange(y, 0, pixels.Height - 1);
        return pixels.GetPixel(x, y);
    }

    private sealed class Editor : IDisposable
    {
        internal MainWindow Window { get; } = new((string)null!);

        internal Editor()
        {
            Window.ApplyEditorTheme(EditorThemePreferences.LoadStartup());
            Window.Show();
            Render(Window);
        }

        public void Dispose()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Window.Close();
        }
    }

    private sealed class Scratch : IDisposable
    {
        private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4/37PfwAJRQOqJ7vU0QAAAABJRU5ErkJggg==";
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-theme-lifecycle-").FullName;
        internal string Storage => Path.Combine(root, "installed");

        internal string WritePackage(string id, bool valid = true)
        {
            var path = Path.Combine(root, id + ".gmpdt-theme");
            using var file = File.Create(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            using (var manifest = zip.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(manifest, new
                {
                    version = 3, id, name = "Lifecycle fixture",
                    defaultVariant = "twilight",
                    assets = new { leaf = "assets/leaf.png" },
                    variants = new
                    {
                        daylight = Variant("Daylight", "#DACAB7", 6),
                        twilight = Variant("Twilight", "#123329", 2),
                        nightfall = Variant("Nightfall", valid ? "#2B1010" : "invalid-color", 4),
                    },
                    settings = new { decoration = .85, reducedMotion = false, audioEnabled = true, audioVolume = .5 },
                });
            using (var png = zip.CreateEntry("assets/leaf.png").Open())
                png.Write(Convert.FromBase64String(Pixel));
            return path;
        }

        private static object Variant(string name, string color, int radius) => new
        {
            name,
            theme = new
            {
                version = 2,
                colors = new { window = color, surface = color, border = "#647668" },
                skin = new
                {
                    radius, border = 1, transitionMs = 0, tabNavigation = "default",
                    controls = new { menu = new { normal = new { top = color, edge = "#647668" } } },
                    overlay = new { surroundTexture = Pixel, surroundOpacity = .5 },
                },
            },
            chrome = new { surface = "leaf" },
        };

        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
