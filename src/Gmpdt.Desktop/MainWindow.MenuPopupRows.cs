// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Path = Avalonia.Controls.Shapes.Path;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Use the stock MenuItem template and its native logical/popup boundaries.
    // These styles change presentation only: no replacement content or gesture,
    // no synthetic navigation/focus state, and no change to command invocation.
    private static void AddMenuPopupRowStyles(Styles styles, string scope, EditorThemePalette palette,
        string treatment)
    {
        if (treatment is not ("engraved" or "specimen" or "vascular")) return;

        bool vascular = treatment == "vascular";
        bool specimen = treatment == "specimen";
        var accent = palette[EditorThemeRole.Accent];
        var ink = palette[EditorThemeRole.Text];
        var muted = palette[EditorThemeRole.Muted];
        var edge = palette[EditorThemeRole.Border];
        var shell = palette[EditorThemeRole.Window];
        var selected = palette[EditorThemeRole.Selection];
        var normalInk = new SolidColorBrush(ink);
        var actionInk = new SolidColorBrush(Fade(ink, accent, vascular ? .20 : specimen ? .18 : .38));
        var quietInk = new SolidColorBrush(muted);
        var inactiveInk = new SolidColorBrush(Fade(muted, shell, .25));
        var accentInk = new SolidColorBrush(accent);
        var lowRule = new SolidColorBrush(MenuAlpha(edge, (byte)(vascular ? 92 : 123)));
        var transparent = Brushes.Transparent;
        var normalFill = MenuRowWash(Color.FromArgb(0, shell.R, shell.G, shell.B),
            MenuAlpha(edge, (byte)(vascular ? 9 : 13)));
        var hoverFill = BuildMenuActiveRow(treatment, selected, accent, edge, pressed: false);
        var pressedFill = BuildMenuActiveRow(treatment, Fade(selected, accent, vascular ? .35 : .23),
            accent, edge, pressed: true);
        var chevron = StreamGeometry.Parse(treatment switch
        {
            "vascular" => "M0,0 L8,4 L5,5 L7,8 L0,6 L3,4 Z",
            "specimen" => "M0,0 L3,0 L8,4 L3,8 L0,8 L5,4 Z",
            _ => "M0,3 L4,0 L9,4 L4,8 L0,5 L4,4 Z",
        });

        // Top-level Menu children are deliberately excluded. Command rows are
        // under another MenuItem, a ContextMenu, or a MenuFlyoutPresenter.
        foreach (Func<Selector, Selector> host in new Func<Selector, Selector>[]
        {
            s => s.OfType<MenuItem>().Descendant(),
            s => s.OfType<ContextMenu>().Descendant(),
            s => s.OfType<MenuFlyoutPresenter>().Descendant(),
        })
        {
            Selector Row(Selector s, string state = null)
            {
                var row = host(s).OfType<MenuItem>().Not(x => x.Class(":separator"));
                return state == null ? row : row.Class(state);
            }

            void Add(Func<Selector, Selector> selector, params Setter[] setters)
            {
                var style = new ScopedSkinStyle(scope, selector);
                foreach (var setter in setters) style.Setters.Add(setter);
                styles.Add(style);
            }

            Selector Face(Selector s, string state = null) =>
                Row(s, state).Template().OfType<Border>().Name("PART_LayoutRoot");
            Selector Header(Selector s, string state = null) =>
                Row(s, state).Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter");
            Selector Shortcut(Selector s, string state = null) =>
                Row(s, state).Template().OfType<TextBlock>().Name("PART_InputGestureText");
            Selector Arrow(Selector s, string state = null) =>
                Row(s, state).Template().OfType<Path>().Name("PART_ChevronPath");

            Add(s => Row(s),
                new Setter(TemplatedControl.MinHeightProperty, specimen ? 24d : 27d),
                new Setter(TemplatedControl.ForegroundProperty, normalInk));
            Add(s => Face(s),
                new Setter(Border.BackgroundProperty, normalFill),
                new Setter(Border.BorderBrushProperty, lowRule),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(Border.PaddingProperty, new Thickness(11, 4, 8, 4)));
            Add(s => Header(s),
                new Setter(ContentPresenter.ForegroundProperty, normalInk),
                new Setter(ContentPresenter.FontWeightProperty, FontWeight.Normal));
            Add(s => Shortcut(s),
                new Setter(TextBlock.ForegroundProperty, quietInk),
                new Setter(TextBlock.FontSizeProperty, 10d),
                new Setter(TextBlock.FontWeightProperty, FontWeight.Medium),
                new Setter(TextBlock.LetterSpacingProperty, vascular ? .65d : .40d),
                new Setter(TextBlock.MarginProperty, new Thickness(17, 0, 3, 0)));
            Add(s => Arrow(s),
                new Setter(Path.DataProperty, chevron),
                new Setter(Path.WidthProperty, 8d),
                new Setter(Path.HeightProperty, 8d),
                new Setter(Path.MarginProperty, new Thickness(10, 0, 1, 0)),
                new Setter(Path.FillProperty, accentInk));
            foreach (var part in new[] { "PART_IconPresenter", "PART_ToggleIconPresenter" })
                Add(s => Row(s).Template().OfType<ContentControl>().Name(part),
                    new Setter(ContentControl.MarginProperty, new Thickness(0, 0, specimen ? 6 : 8, 0)));

            void State(string state, IBrush background, IBrush text, IBrush shortcut, IBrush rule)
            {
                Add(s => Row(s, state), new Setter(TemplatedControl.ForegroundProperty, text));
                Add(s => Face(s, state), new Setter(Border.BackgroundProperty, background),
                    new Setter(Border.BorderBrushProperty, rule));
                Add(s => Header(s, state), new Setter(ContentPresenter.ForegroundProperty, text));
                Add(s => Shortcut(s, state), new Setter(TextBlock.ForegroundProperty, shortcut));
                Add(s => Arrow(s, state), new Setter(Path.FillProperty, shortcut));
                Add(s => Row(s, state).Descendant().OfType<SkinGlyph>().Class("commandGlyph"),
                    new Setter(SkinGlyph.InkProperty, text));
            }

            // :selected is also used by the Fluent keyboard navigator. :focus-visible
            // adds a full outline for an explicitly focused row; hover only gets a rule.
            State(":pointerover", hoverFill, actionInk, accentInk, accentInk);
            State(":selected", hoverFill, actionInk, accentInk, accentInk);
            State(":open", hoverFill, actionInk, accentInk, accentInk);
            State(":pressed", pressedFill, normalInk, normalInk, accentInk);
            State(":focus-visible", hoverFill, actionInk, accentInk, normalInk);
            Add(s => Face(s, ":focus-visible"),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)));
            State(":disabled", transparent, inactiveInk, inactiveInk, lowRule);

            var separator = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(MenuAlpha(edge, 0), 0), new(MenuAlpha(accent, 170), .14),
                    new(MenuAlpha(edge, 198), .48), new(MenuAlpha(edge, 0), 1),
                },
            };
            foreach (var locate in new Func<Selector, Selector>[]
            {
                s => host(s).OfType<Separator>(),
                s => host(s).OfType<MenuItem>().Class(":separator").Template().OfType<Separator>(),
            })
                Add(locate,
                    new Setter(Separator.BackgroundProperty, separator),
                    new Setter(Separator.HeightProperty, 1d),
                    new Setter(Separator.MarginProperty, new Thickness(4, 5, 7, 5)));
        }
    }

    private static Color MenuAlpha(Color value, byte opacity) =>
        Color.FromArgb(opacity, value.R, value.G, value.B);

    private static IBrush MenuRowWash(Color from, Color to) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
        GradientStops = new GradientStops { new(from, 0), new(to, 1) },
    };

    private static IBrush BuildMenuActiveRow(string treatment, Color field, Color accent, Color edge, bool pressed)
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing
        {
            Brush = MenuRowWash(MenuAlpha(field, 249), MenuAlpha(field, 174)),
            Geometry = new RectangleGeometry(new Rect(0, 0, 320, 32)),
        });
        void Mark(string path, Color color) => drawing.Children.Add(new GeometryDrawing
        {
            Brush = new SolidColorBrush(color),
            Geometry = StreamGeometry.Parse(path),
        });
        switch (treatment)
        {
            case "vascular":
                // A chipped tooth and branching incision, not a stock active bar.
                Mark("M0,1 L4,4 L3,8 L8,12 L5,16 L7,21 L2,26 L4,30 L0,32 Z", accent);
                Mark("M1,18 L16,28 L38,28 L49,31 L61,31 L78,29 L97,31 L315,31 L315,32 L47,32 L35,29 L14,29 Z",
                    MenuAlpha(accent, 133));
                Mark("M286,0 L319,0 L319,6 L309,3 L302,4 L295,1 Z", MenuAlpha(accent, 81));
                if (pressed)
                    Mark("M303,23 L315,17 L320,19 L320,30 L315,26 L309,28 Z", MenuAlpha(accent, 137));
                break;
            case "specimen":
                Mark("M0,4 L7,4 L7,6 L3,6 L3,26 L7,26 L7,28 L0,28 Z", accent);
                Mark("M5,29 L39,29 L39,30 L5,30 Z M295,30 L310,30 L310,31 L295,31 Z",
                    MenuAlpha(accent, 171));
                break;
            default:
                Mark("M0,15 L3,9 L7,15 L3,22 Z M12,28 L309,28 L309,29 L12,29 Z", MenuAlpha(accent, 170));
                Mark("M7,30 L313,30 L313,31 L7,31 Z", MenuAlpha(edge, 131));
                break;
        }
        return new DrawingBrush(drawing) { Stretch = Stretch.Fill };
    }
}
