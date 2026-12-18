// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace PaintClone;

/// <summary>
/// Presentation roles shared by the editor's real surfaces. No role changes a control's
/// behavior, artwork pixels, preview rendering, or the dimensions of an editing canvas.
/// </summary>
internal static class ThemeSurfaces
{
    internal const string Heading = "gmpdtThemeHeading";
    internal const string HeadingRule = "gmpdtThemeHeadingRule";
    internal const string Prose = "gmpdtThemeProse";
    internal const string Layers = "gmpdtThemeLayers";
    internal const string BrushDrawer = "gmpdtThemeBrushDrawer";
    internal const string BrushLab = "gmpdtThemeBrushLab";
    internal const string Effects = "gmpdtThemeEffects";
    internal const string Gallery = "gmpdtThemeGallery";
    internal const string GalleryFiles = "gmpdtThemeGalleryFiles";
    internal const string TimelineFrames = "gmpdtThemeTimelineFrames";
    internal const string TimelineTransport = "gmpdtThemeTimelineTransport";
    internal const string TimelinePlay = "gmpdtThemeTimelinePlay";
    internal const string TimelinePosition = "gmpdtThemeTimelinePosition";

    private const string PackageActive = "GmpdtPackageChromeActive";
    private const string PackageSurface = "GmpdtPackageChromeSurface";
    private const string PackagePeriodVariant = "GmpdtPackagePeriodVariant";
    private const string PackagePeriodGalleryLayout = "GmpdtPackagePeriodGalleryLayout";
    private const string PackagePeriodWorkspaceLayout = "GmpdtPackagePeriodWorkspaceLayout";
    private const string PackagePeriodArt = "GmpdtPackagePeriodArt";
    private const string PackagePeriodHeading = "GmpdtPackagePeriodHeading";
    private const string PackagePeriodBody = "GmpdtPackagePeriodBody";
    private const string PackagePeriodProse = "GmpdtPackagePeriodProse";
    private const string PackageOrnament = "GmpdtPackageChromeOrnament";

    internal static T Mark<T>(T control, string role) where T : Control
    {
        control.Classes.Add(role);
        return control;
    }

    internal static Border Wrap(Control child, string role) => Mark(new Border { Child = child }, role);

    internal static void SetResources(Window window, EditorThemePalette palette, bool packageActive,
        IBrush surface = null, IBrush ornament = null)
    {
        window.Resources[PackageActive] = packageActive;
        if (packageActive)
        {
            window.Resources[PackageSurface] = surface ?? Ink(palette[EditorThemeRole.Window]);
            window.Resources[PackageOrnament] = ornament ?? Ink(palette[EditorThemeRole.Raised]);
        }
        else
        {
            window.Resources.Remove(PackageSurface);
            window.Resources.Remove(PackageOrnament);
        }
    }

    internal static bool HasPackageChrome(Window window) =>
        window.Resources.TryGetResource(PackageActive, window.ActualThemeVariant, out var value) && value is true;

    internal static void SetPeriodResources(Window window, string variant, IReadOnlyDictionary<string, IBrush> art,
        FontFamily heading, FontFamily prose, string galleryLayout = null, FontFamily body = null,
        EditorThemeWorkspaceLayout workspaceLayout = null)
    {
        if (variant == null)
        {
            foreach (string key in new[] { PackagePeriodVariant, PackagePeriodArt, PackagePeriodHeading,
                PackagePeriodProse, PackagePeriodGalleryLayout, PackagePeriodWorkspaceLayout, PackagePeriodBody })
                window.Resources.Remove(key);
            return;
        }
        window.Resources[PackagePeriodVariant] = variant;
        window.Resources[PackagePeriodArt] = art;
        if (galleryLayout != null) window.Resources[PackagePeriodGalleryLayout] = galleryLayout;
        else window.Resources.Remove(PackagePeriodGalleryLayout);
        if (workspaceLayout != null) window.Resources[PackagePeriodWorkspaceLayout] = workspaceLayout;
        else window.Resources.Remove(PackagePeriodWorkspaceLayout);
        if (body != null) window.Resources[PackagePeriodBody] = body;
        else window.Resources.Remove(PackagePeriodBody);
        if (heading != null) window.Resources[PackagePeriodHeading] = heading;
        else window.Resources.Remove(PackagePeriodHeading);
        if (prose != null) window.Resources[PackagePeriodProse] = prose;
        else window.Resources.Remove(PackagePeriodProse);
    }

    internal static string PeriodVariant(Window window) =>
        window != null && window.Resources.TryGetResource(PackagePeriodVariant, window.ActualThemeVariant, out var value)
            ? value as string : null;

    internal static string PeriodGalleryLayout(Window window) =>
        window != null && window.Resources.TryGetResource(PackagePeriodGalleryLayout, window.ActualThemeVariant, out var value)
            ? value as string : null;

    internal static EditorThemeWorkspaceLayout PeriodWorkspaceLayout(Window window) =>
        window != null && window.Resources.TryGetResource(PackagePeriodWorkspaceLayout, window.ActualThemeVariant, out var value)
            ? value as EditorThemeWorkspaceLayout : null;

    internal static bool HasPeriodChrome(Window window) => PeriodVariant(window) != null;

    internal static IBrush PeriodArt(Window window, string role) =>
        window != null && window.Resources.TryGetResource(PackagePeriodArt, window.ActualThemeVariant, out var value)
            && value is IReadOnlyDictionary<string, IBrush> art && art.TryGetValue(role, out var brush) ? brush : null;

    internal static FontFamily PeriodHeadingFont(Window window) => PeriodFont(window, PackagePeriodHeading);
    internal static FontFamily PeriodBodyFont(Window window) => PeriodFont(window, PackagePeriodBody);
    internal static FontFamily PeriodProseFont(Window window) => PeriodFont(window, PackagePeriodProse);

    private static FontFamily PeriodFont(Window window, string key) =>
        window != null && window.Resources.TryGetResource(key, window.ActualThemeVariant, out var value) ? value as FontFamily : null;

    internal static IBrush PackageSettingsShell(Window window) => ReadBrush(window, PackageSurface);
    internal static IBrush PackageSettingsRail(Window window) => ReadBrush(window, PackageOrnament);

    private static IBrush ReadBrush(Window window, string key) =>
        window.Resources.TryGetResource(key, window.ActualThemeVariant, out var value) ? value as IBrush : null;

    private static IBrush Ink(Color color) => new SolidColorBrush(color);

    // Only these three values previously had local hard-coded colours. Move them into
    // the Timeline's baseline styles so a package can override them without changing
    // the Default or v2 palette, and so unloading a package restores them naturally.
    internal static void AddTimelineFallbackStyles(Styles styles)
    {
        styles.Add(new Style(s => s.OfType<Button>().Class(TimelinePlay))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Ink(Color.Parse("#225F54"))),
                new Setter(Button.ForegroundProperty, Brushes.White),
            },
        });
        styles.Add(new Style(s => s.OfType<Border>().Class(TimelineTransport))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Ink(Color.Parse("#2A2A2A"))),
                new Setter(Border.BorderBrushProperty, Ink(Color.Parse("#383838"))),
            },
        });
        styles.Add(new Style(s => s.OfType<ListBox>().Class(TimelineFrames))
        {
            Setters = { new Setter(ListBox.BackgroundProperty, Ink(Color.Parse("#101010"))) },
        });
    }

    internal static void AddPackageStyles(Styles styles, string scope, EditorThemePalette palette,
        IBrush surface = null, IBrush ornament = null, FontFamily headings = null, FontFamily prose = null)
    {
        Selector Within(Selector s) => s.Is<Window>().Class(scope).Descendant();
        var field = Ink(palette[EditorThemeRole.Window]);
        var raised = Ink(palette[EditorThemeRole.Raised]);
        var text = Ink(palette[EditorThemeRole.Text]);
        var line = Ink(palette[EditorThemeRole.Border]);
        var accent = Ink(palette[EditorThemeRole.Accent]);

        void Add(System.Func<Selector, Selector> select, params Setter[] setters)
        {
            var style = new Style(s => select(Within(s)));
            foreach (var setter in setters)
                style.Setters.Add(setter);
            styles.Add(style);
        }

        // Workspace headers (also used by detached studio panels) get the same
        // heading treatment as the package-aware library and auxiliary windows.
        foreach (var role in new[] { Heading, "workspaceHeader" })
        {
            if (headings != null)
                Add(s => s.OfType<TextBlock>().Class(role), new Setter(TextBlock.FontFamilyProperty, headings));
            Add(s => s.OfType<TextBlock>().Class(role),
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TextBlock.LetterSpacingProperty, .65d));
        }
        if (prose != null)
            Add(s => s.OfType<TextBlock>().Class(Prose), new Setter(TextBlock.FontFamilyProperty, prose));
        Add(s => s.OfType<Border>().Class(HeadingRule),
            new Setter(Border.BackgroundProperty, ornament ?? raised),
            new Setter(Border.BorderBrushProperty, accent),
            new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));

        // Keep artwork and painting samples on their own dedicated neutral backing.
        // Only the enclosing dialog chrome receives a wash or a decorative image.
        foreach (var role in new[] { BrushLab, Effects, Gallery })
            Add(s => s.OfType<Border>().Class(role), new Setter(Border.BackgroundProperty, surface ?? field));

        foreach (var role in new[] { Layers, BrushDrawer, GalleryFiles, TimelineFrames })
            Add(s => s.OfType<ListBox>().Class(role).Descendant().OfType<ListBoxItem>()
                    .Not(t => t.OfType<ListBoxItem>().Class("periodTextBrushRow")),
                new Setter(ListBoxItem.BorderBrushProperty, line),
                new Setter(ListBoxItem.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));

        Add(s => s.OfType<ListBox>().Class(TimelineFrames), new Setter(ListBox.BackgroundProperty, field));
        Add(s => s.OfType<Border>().Class(TimelineTransport),
            new Setter(Border.BackgroundProperty, ornament ?? raised), new Setter(Border.BorderBrushProperty, line));
        Add(s => s.OfType<Button>().Class(TimelinePlay),
            new Setter(Button.BackgroundProperty, raised), new Setter(Button.ForegroundProperty, text),
            new Setter(Button.BorderBrushProperty, accent));
        Add(s => s.OfType<TextBlock>().Class(TimelinePosition),
            new Setter(TextBlock.ForegroundProperty, text));
    }
}
