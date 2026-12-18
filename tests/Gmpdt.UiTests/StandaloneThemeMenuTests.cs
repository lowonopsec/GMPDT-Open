// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class StandaloneThemeMenuTests
{
    private const string Treatment = "GmpdtStandaloneMenuTreatment";
    private const string CapturePackage = "GMPDT_STANDALONE_MENU_CAPTURE_PACKAGE";
    private const string CaptureDirectory = "GMPDT_STANDALONE_MENU_CAPTURE_DIR";
    private static readonly (string Id, string Mode, string Window, string Ink)[] Variants =
    [
        ("ink-paper", "engraved", "#E7DDCC", "#20342F"),
        ("etched-glass", "specimen", "#11251E", "#E3F3E9"),
        ("dark-velvet", "vascular", "#281014", "#F9E9E3"),
    ];

    [AvaloniaFact]
    public void OpenMenuAndNestedMenusFollowEachVariantAndDiscardTheTreatmentOnReset()
    {
        using var session = new Session();
        var window = session.Window;
        var effects = window.FindControl<MenuItem>("EffectsMenu")!;
        effects.IsSubMenuOpen = true;
        Render(window);
        var blur = Assert.Single(effects.Items.OfType<MenuItem>(), item => Equals(item.Header, "Blurs"));
        var original = Shell(effects);
        var originalEdge = original.BorderThickness;

        Assert.True(window.InstallStandaloneTheme(session.WriteFixture(), session.Storage));
        foreach (var (id, mode, _, _) in Variants)
        {
            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = id }));
            Render(window);
            Assert.True(effects.IsSubMenuOpen);
            Assert.Equal(mode, window.FindResource(Treatment));
            var thickness = mode switch
            {
                "engraved" => new Thickness(1, 2, 1, 2),
                "specimen" => new Thickness(2, 1, 1, 2),
                _ => new Thickness(1, 2, 3, 1),
            };
            Assert.IsType<DrawingBrush>(Shell(effects).Background);
            Assert.Equal(thickness, Shell(effects).BorderThickness);

            blur.IsSubMenuOpen = true;
            Render(window);
            Assert.True(blur.IsSubMenuOpen);
            Assert.True(Shell(blur).IsVisible);
            Assert.IsType<DrawingBrush>(Shell(blur).Background);
            Assert.Equal(thickness, Shell(blur).BorderThickness);
            Assert.True(blur.Focusable);
            Assert.True(blur.GetVisualDescendants().OfType<ContentPresenter>()
                .Single(p => p.Name == "PART_HeaderPresenter").RecognizesAccessKey);
            var first = blur.Items.OfType<MenuItem>().First(item => item.IsEnabled);
            Assert.True(IsRendered(first));
            blur.IsSubMenuOpen = false;
        }

        window.DeactivateStandaloneTheme();
        Render(window);
        Assert.Null(window.CurrentStandaloneThemeId);
        Assert.False(window.TryFindResource(Treatment, out _));
        Assert.True(effects.IsSubMenuOpen);
        Assert.Equal(originalEdge, Shell(effects).BorderThickness);
        Assert.Equal("Blurs", blur.Header);
        effects.IsSubMenuOpen = false;
    }

    [AvaloniaFact]
    public void StyledLongMenuScrollsAndEscapeDismissesItWithoutRunningACommand()
    {
        using var session = new Session();
        var window = session.Window;
        Assert.True(window.InstallStandaloneTheme(session.WriteFixture(), session.Storage));
        Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = "dark-velvet" }));

        var bar = window.FindControl<Menu>("EditorMenu")!;
        var longMenu = new MenuItem { Header = "_Menu check" };
        bool invoked = false;
        for (int i = 0; i < 65; i++)
        {
            var item = new MenuItem { Header = $"_Command {i + 1}" };
            item.Click += (_, _) => invoked = true;
            longMenu.Items.Add(item);
        }
        bar.Items.Insert(0, longMenu);
        Render(window);
        var clickPoint = longMenu.TranslatePoint(new Point(longMenu.Bounds.Width / 2,
            longMenu.Bounds.Height / 2), window)!.Value;
        window.MouseDown(clickPoint, MouseButton.Left);
        window.MouseUp(clickPoint, MouseButton.Left);
        Render(window);
        Assert.True(longMenu.IsSubMenuOpen);
        var shell = Shell(longMenu);
        var scroll = Assert.Single(shell.GetVisualDescendants().OfType<ScrollViewer>());
        Assert.True(scroll.Viewport.Height > 0 && scroll.Extent.Height > scroll.Viewport.Height,
            $"Expected a vertical viewport for long menus; extent {scroll.Extent}, viewport {scroll.Viewport}.");
        var first = Assert.IsType<MenuItem>(longMenu.Items[0]);
        var target = TopLevel.GetTopLevel(first) ?? window;
        Assert.True(first.Focus(NavigationMethod.Directional));
        target.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(invoked);
        target.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Render(window);
        Assert.False(longMenu.IsSubMenuOpen);
        Assert.False(invoked);

        // Esc closed the menu instead of consuming its future access/entry path.
        window.MouseDown(clickPoint, MouseButton.Left);
        window.MouseUp(clickPoint, MouseButton.Left);
        Render(window);
        Assert.True(longMenu.IsSubMenuOpen);
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        Render(window);
        Assert.True(scroll.Offset.Y > 0);
        Assert.InRange(scroll.Offset.Y, 0, scroll.Extent.Height - scroll.Viewport.Height + 1);
        longMenu.IsSubMenuOpen = false;
    }

    [AvaloniaFact]
    public void CaptureOpenMenusInTheActualEditor()
    {
        var package = Environment.GetEnvironmentVariable(CapturePackage);
        var output = Environment.GetEnvironmentVariable(CaptureDirectory);
        if (string.IsNullOrWhiteSpace(package) && string.IsNullOrWhiteSpace(output)) return;
        Assert.False(string.IsNullOrWhiteSpace(package), $"Set {CapturePackage}.");
        Assert.False(string.IsNullOrWhiteSpace(output), $"Set {CaptureDirectory}.");
        Assert.True(File.Exists(package), "Build or install the standalone package before capturing.");
        Directory.CreateDirectory(output);

        using var session = new Session();
        var window = session.Window;
        Assert.True(window.InstallStandaloneTheme(package, session.Storage));
        var theme = EditorThemePackage.Read(package);
        var effects = window.FindControl<MenuItem>("EffectsMenu")!;
        var view = window.FindControl<DocumentView>("View")!;
        var blur = Assert.Single(effects.Items.OfType<MenuItem>(), item => Equals(item.Header, "Blurs"));
        var palette = window.GetLogicalDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "Palette");

        foreach (var id in theme.Variants.Keys)
        {
            Assert.True(window.ApplyStandaloneThemeOptions(window.CurrentStandaloneThemeOptions with { Variant = id }));
            Assert.IsType<string>(window.FindResource(Treatment));
            Render(window);

            effects.IsSubMenuOpen = true;
            Render(window);
            Assert.True(IsRendered(blur));
            Capture(window, output, id + "-effects-open", blur);
            blur.IsSubMenuOpen = true;
            Render(window);
            var firstBlur = blur.Items.OfType<MenuItem>().First();
            Assert.True(IsRendered(firstBlur));
            Capture(window, output, id + "-submenu-open", blur, firstBlur);
            blur.IsSubMenuOpen = false;
            effects.IsSubMenuOpen = false;
            Render(window);

            var outside = new Point(12, 12);
            for (int i = 0; i < 6 && view.ImageRect.Contains(outside); i++)
                view.ZoomAt(view.ImageRect.Center, .78);
            Assert.False(view.ImageRect.Contains(outside));
            var point = view.TranslatePoint(outside, window)!.Value;
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            Render(window);
            var context = Assert.IsType<ContextMenu>(window.CanvasSurround.OpenMenu);
            Assert.True(context.IsOpen);
            var contextRow = context.Items.OfType<MenuItem>().First();
            Assert.True(IsRendered(contextRow));
            Capture(window, output, id + "-canvas-context-open", contextRow);
            context.Close();
            Render(window);

            var flyout = Assert.IsType<MenuFlyout>(palette.Flyout);
            flyout.ShowAt(palette);
            Render(window);
            Assert.True(flyout.IsOpen);
            var paletteRow = flyout.ItemsSource.OfType<MenuItem>().First(IsRendered);
            Capture(window, output, id + "-palette-flyout-open", paletteRow);
            flyout.Hide();
        }
    }

    private static bool IsRendered(MenuItem item) =>
        item.IsVisible && item.Bounds.Width > 0 && item.Bounds.Height > 0 && TopLevel.GetTopLevel(item) != null;

    private static Border Shell(MenuItem item) =>
        Assert.IsType<Border>(item.GetVisualDescendants().OfType<Popup>()
            .First(p => p.Name == "PART_Popup" && p.IsOpen).Child);

    private static void Render(TopLevel top)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = top.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(MainWindow window, string output, string name, params MenuItem[] visibleRows)
    {
        Render(window);
        using var desktop = Pixels(window);
        using var result = new SKBitmap(desktop.Width, desktop.Height);
        using var canvas = new SKCanvas(result);
        canvas.DrawBitmap(desktop, 0, 0);
        var screenOrigin = window.PointToScreen(new Point(0, 0));
        var seenRoots = new HashSet<TopLevel> { window };
        int index = 0;
        foreach (var row in visibleRows)
        {
            Assert.True(IsRendered(row));
            var root = TopLevel.GetTopLevel(row);
            Assert.NotNull(root);
            if (!seenRoots.Add(root)) continue; // Overlay popups are already in the owner frame.
            using var popup = Pixels(root);
            var location = root.PointToScreen(new Point(0, 0));
            canvas.DrawBitmap(popup, location.X - screenOrigin.X, location.Y - screenOrigin.Y);
            Save(popup, Path.Combine(output, $"{name}-popup-{++index}.png"));
        }
        canvas.Flush();
        Save(result, Path.Combine(output, name + ".png"));
    }

    private static SKBitmap Pixels(TopLevel top)
    {
        using var frame = top.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        var result = SKBitmap.Decode(stream);
        Assert.NotNull(result);
        return result;
    }

    private static void Save(SKBitmap pixels, string path)
    {
        using var image = SKImage.FromBitmap(pixels);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        png.SaveTo(stream);
    }

    private sealed class Session : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-theme-menus-").FullName;
        internal string Storage => Path.Combine(root, "installed");
        internal MainWindow Window { get; }

        internal Session()
        {
            Window = new MainWindow(Path.Combine(root, "surround.txt")) { Width = 1360, Height = 920 };
            Window.ApplyEditorTheme(EditorThemePreferences.LoadStartup());
            Window.Show();
            Render(Window);
        }

        internal string WriteFixture()
        {
            var path = Path.Combine(root, "menu-check.gmpdt-theme");
            using var file = File.Create(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            using var manifest = zip.CreateEntry("manifest.json").Open();
            JsonSerializer.Serialize(manifest, new
            {
                version = 3,
                id = "menu-check",
                name = "Menu check",
                defaultVariant = "etched-glass",
                assets = new Dictionary<string, string>(),
                settings = new { audioEnabled = false, reducedMotion = true },
                variants = Variants.ToDictionary(v => v.Id, v => new
                {
                    name = v.Id,
                    theme = new
                    {
                        version = 2,
                        colors = new { window = v.Window, surface = v.Window, text = v.Ink, border = "#886554" },
                        skin = new
                        {
                            radius = 0, border = 1, transitionMs = 0, tabNavigation = "default",
                            controls = new { menu = new { normal = new { top = v.Window, text = v.Ink, edge = "#886554" } } },
                        },
                    },
                    chrome = new { controls = new { menus = v.Mode } },
                }),
            });
            return path;
        }

        public void Dispose()
        {
            Window.CanvasSurround.OpenMenu?.Close();
            foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
            Window.Close();
            Directory.Delete(root, recursive: true);
        }
    }
}
