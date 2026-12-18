// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace PaintClone;

public sealed partial class MainWindow
{
    // The rail is a decorative sibling of a native Menu. Keeping the native
    // presenter in place also keeps open popups alive across appearance changes.
    private static void AddStandaloneMenuHeaderStyles(Styles styles, string scope,
        EditorThemePalette palette, string treatment, IBrush crest, Window target)
    {
        if (treatment is not ("engraved" or "specimen" or "vascular")) return;
        var resources = target.Resources;

        bool engraved = treatment == "engraved";
        bool specimen = treatment == "specimen";
        bool vascular = treatment == "vascular";
        var window = palette[EditorThemeRole.Window];
        var surface = palette[EditorThemeRole.Surface];
        var raised = palette[EditorThemeRole.Raised];
        var accent = palette[EditorThemeRole.Accent];
        var border = palette[EditorThemeRole.Border];
        var ink = new SolidColorBrush(palette[EditorThemeRole.Text]);
        var mutedInk = new SolidColorBrush(palette[EditorThemeRole.Muted]);
        var edge = new SolidColorBrush(border);
        var live = new SolidColorBrush(accent);

        var face = engraved
            ? RailGradient(RelativePoint.TopLeft, RelativePoint.BottomRight,
                (0, surface), (.30, Fade(surface, Colors.White, .40)), (.69, window), (1, raised))
            : specimen
                ? RailGradient(RelativePoint.TopLeft, RelativePoint.BottomRight,
                    (0, window), (.52, surface), (1, Fade(window, raised, .34)))
                : RailGradient(RelativePoint.TopLeft, RelativePoint.BottomRight,
                    (0, Fade(window, Colors.Black, .34)), (.42, window), (.82, raised), (1, Fade(raised, border, .42)));
        var seam = RailGradient(RelativePoint.TopLeft, new RelativePoint(1, 0, RelativeUnit.Relative),
            (0, Colors.Transparent), (.10, border), (.50, accent), (.82, border), (1, Colors.Transparent));
        var sigil = StreamGeometry.Parse(treatment switch
        {
            "engraved" => "M1,9 C6,8 7,4 8,1 C9,4 10,8 15,9 C10,10 9,14 8,17 C7,14 6,10 1,9 Z M4,9 L12,9 M8,5 L8,13",
            "specimen" => "M3,2 L3,16 M3,2 L13,2 M3,9 L11,9 M3,16 L13,16 M12,6 L15,9 L12,12",
            _ => "M1,12 C5,12 4,5 8,3 C11,1 15,4 15,7 C15,11 11,14 8,13 C6,12 7,8 9,7 C10,6 12,7 12,9 M8,13 C6,14 5,16 5,17",
        });

        resources["GmpdtMenuRailVisible"] = true;
        resources["GmpdtMenuRailFace"] = face;
        resources["GmpdtMenuRailCrest"] = crest ?? Brushes.Transparent;
        resources["GmpdtMenuRailSigil"] = sigil;
        resources["GmpdtMenuRailInk"] = engraved ? edge : live;
        resources["GmpdtMenuRailSeam"] = seam;

        Selector Rail(Selector s) => s.OfType<Menu>().Name("EditorMenu");
        Selector Header(Selector s) => Rail(s).Child().OfType<MenuItem>();
        static Selector SurfaceOf(Selector s) => s.Template().OfType<Border>().Name("PART_LayoutRoot");
        static Selector LabelOf(Selector s) => s.Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter");

        void Add(System.Func<Selector, Selector> selector, params Setter[] values)
        {
            var style = new ScopedSkinStyle(scope, selector);
            foreach (var value in values) style.Setters.Add(value);
            styles.Add(style);
        }

        Add(Rail, new Setter(TemplatedControl.PaddingProperty, new Thickness(24, 0, 0, 0)));
        Add(s => Rail(s).Not(x => x.Class("compactChrome")),
            new Setter(HeightProperty, vascular ? 34d : 32d));

        Add(s => SurfaceOf(Header(s)),
            new Setter(Border.BackgroundProperty, Brushes.Transparent),
            new Setter(Border.BorderThicknessProperty, engraved ? new Thickness(0, 0, 1, 0)
                : specimen ? new Thickness(0, 0, 0, 1) : new Thickness(1, 0, 0, 1)),
            new Setter(Border.BorderBrushProperty, new SolidColorBrush(Fade(surface, border, .47))),
            new Setter(Border.CornerRadiusProperty, new CornerRadius(0)));

        StandaloneChromeByPalette.TryGetValue(palette, out var chrome);
        var packageFont = specimen ? chrome?.Heading : chrome?.Prose;
        Add(s => LabelOf(Header(s)),
            new Setter(ContentPresenter.ForegroundProperty, ink),
            new Setter(ContentPresenter.FontWeightProperty, specimen ? FontWeight.Medium : FontWeight.SemiBold),
            new Setter(ContentPresenter.FontSizeProperty, specimen ? 13d : vascular ? 15d : 14d));
        if (packageFont != null)
            Add(s => LabelOf(Header(s)), new Setter(ContentPresenter.FontFamilyProperty, packageFont));
        if (vascular)
            Add(s => LabelOf(Header(s)), new Setter(ContentPresenter.FontStyleProperty, FontStyle.Italic));

        var selected = palette[EditorThemeRole.Selection];
        var open = engraved ? RailGradient(RelativePoint.TopLeft, RelativePoint.BottomRight,
                    (0, surface), (.38, selected), (1, Fade(selected, accent, .12)))
                : specimen ? RailGradient(RelativePoint.TopLeft, new RelativePoint(0, 1, RelativeUnit.Relative),
                    (0, raised), (.62, selected), (1, Fade(selected, accent, .15)))
                : RailGradient(RelativePoint.TopLeft, RelativePoint.BottomRight,
                    (0, window), (.30, selected), (.76, Fade(selected, border, .40)), (1, raised));

        void Active(string state, IBrush fill, IBrush line)
        {
            Add(s => SurfaceOf(Header(s).Class(state)),
                new Setter(Border.BackgroundProperty, fill),
                new Setter(Border.BorderBrushProperty, line),
                new Setter(Border.BorderThicknessProperty, vascular ? new Thickness(1, 0, 0, 2)
                    : specimen ? new Thickness(0, 0, 0, 2) : new Thickness(0, 1, 1, 1)));
            Add(s => LabelOf(Header(s).Class(state)), new Setter(ContentPresenter.ForegroundProperty, ink));
        }

        Active(":pointerover", new SolidColorBrush(raised), edge);
        Active(":selected", open, live);
        Active(":pressed", open, live);
        Active(":focus-visible", open, ink);
        Add(s => SurfaceOf(Header(s).Class(":disabled")),
            new Setter(Border.BackgroundProperty, Brushes.Transparent),
            new Setter(Border.BorderBrushProperty, Brushes.Transparent));
        Add(s => LabelOf(Header(s).Class(":disabled")), new Setter(ContentPresenter.ForegroundProperty, mutedInk));
    }

    private static LinearGradientBrush RailGradient(RelativePoint start, RelativePoint end,
        params (double Offset, Color Color)[] colors)
    {
        var gradient = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (offset, color) in colors) gradient.GradientStops.Add(new GradientStop(color, offset));
        return gradient;
    }
}
