// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    /// <summary>
    /// Builds only the visual shell of the built-in Fluent popup. Its owner, scrolling,
    /// keyboard navigation, placement, focus and native light-dismiss behavior never change.
    /// All resources belong to the active standalone appearance and detach on theme switch.
    /// </summary>
    private static void ApplyMenuPopupShellResources(ResourceDictionary resources, EditorThemePalette palette,
        IBrush frame, string treatment)
    {
        if (treatment is not ("engraved" or "specimen" or "vascular")) return;

        var surround = palette[EditorThemeRole.Window];
        var surface = palette[EditorThemeRole.Surface];
        var raised = palette[EditorThemeRole.Raised];
        var edge = palette[EditorThemeRole.Border];
        var accent = palette[EditorThemeRole.Accent];

        // Different physical profiles keep a rounded OS flyout from showing through:
        // a symmetric print mount, a cut specimen slide, or a deeper off-axis red frame.
        var (radius, edgeWidth, inset, comboInset) = treatment switch
        {
            "engraved" => (new CornerRadius(0), new Thickness(1, 2, 1, 2),
                new Thickness(12, 11, 13, 11), new Thickness(7, 7, 9, 7)),
            "specimen" => (new CornerRadius(0), new Thickness(2, 1, 1, 2),
                new Thickness(11, 9, 17, 10), new Thickness(7, 6, 10, 7)),
            _ => (new CornerRadius(0), new Thickness(1, 2, 3, 1),
                new Thickness(12, 11, 22, 12), new Thickness(7, 7, 13, 7)),
        };

        // These keys are limited to the flyout, its submenu cascades and ComboBox popup.
        // The actual menu bar, controls and rows are styled separately.
        var shell = StandaloneMenuShellBrush(surround, surface, raised, edge, accent, treatment, frame);
        var comboShell = StandaloneMenuShellBrush(surround, surface, raised, edge, accent, treatment, null);
        var keyline = new SolidColorBrush(Fade(edge, accent, treatment == "engraved" ? .08 : .19));
        resources["MenuFlyoutPresenterBackground"] = shell;
        resources["MenuFlyoutPresenterBorderBrush"] = keyline;
        resources["MenuFlyoutPresenterBorderThemeThickness"] = edgeWidth;
        resources["MenuFlyoutPresenterThemePadding"] = inset;
        // MenuFlyoutPresenter's template uses a different outer padding key than ContextMenu
        // and MenuItem cascades. Its ItemsPresenter has this menu-only gutter in all three.
        resources["MenuFlyoutScrollerMargin"] = new Thickness(3, 3, 4, 3);
        resources["ComboBoxDropDownBackground"] = comboShell;
        resources["ComboBoxDropDownBorderBrush"] = keyline;
        resources["ComboBoxDropdownBorderThickness"] = edgeWidth;
        resources["ComboBoxDropdownBorderPadding"] = comboInset;
        // Rich option flyouts contain interactive fields. Use the etched, opaque
        // shell but omit the larger optional image so local labels stay quiet.
        resources["FlyoutPresenterBackground"] = comboShell;
        resources["FlyoutBorderThemeBrush"] = keyline;
        resources["FlyoutBorderThemeThickness"] = edgeWidth;
        resources["OverlayCornerRadius"] = radius;
    }

    private static DrawingBrush StandaloneMenuShellBrush(Color surround, Color surface, Color raised,
        Color edge, Color accent, string treatment, IBrush frame)
    {
        // Reference units are relative to the measured native popup. One small drawing is
        // recorded for each style scope, not per opened menu, item, or subsequent redraw.
        var bounds = new Rect(0, 0, 320, 224);
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        var light = treatment == "engraved";
        var vascular = treatment == "vascular";
        var bed = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, .25, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, .9, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Fade(surface, raised, light ? .16 : .28), 0),
                new(Fade(surface, surround, light ? .06 : .37), .54),
                new(Fade(surround, raised, light ? .54 : .19), 1),
            },
        };

        static IBrush Ink(Color color, byte opacity = 255) =>
            new SolidColorBrush(Color.FromArgb(opacity, color.R, color.G, color.B));

        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(bed, null, bounds);

            // Film material is a subtle underlying sheen, not a translucent menu. The
            // background stays opaque so a bright image cannot leak into its text lane.
            if (light)
            {
                var vellum = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(.08, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(.66, .78, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(105, 255, 253, 244), 0),
                        new(Color.FromArgb(46, 255, 255, 255), .41),
                        new(Color.FromArgb(0, 255, 255, 255), .77),
                    },
                };
                dc.DrawRectangle(vellum, null, bounds);
            }
            else
            {
                var bloom = new RadialGradientBrush
                {
                    Center = vascular
                        ? new RelativePoint(.94, .26, RelativeUnit.Relative)
                        : new RelativePoint(.18, .06, RelativeUnit.Relative),
                    GradientOrigin = vascular
                        ? new RelativePoint(.96, .22, RelativeUnit.Relative)
                        : new RelativePoint(.13, .04, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(vascular ? .59 : .42, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(vascular ? .64 : .30, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(vascular ? (byte)116 : (byte)87, raised.R, raised.G, raised.B), 0),
                        new(Color.FromArgb(0, raised.R, raised.G, raised.B), 1),
                    },
                };
                dc.DrawRectangle(bloom, null, bounds);
            }

            // Indexed, transparent artwork sits on the frame behind real controls.
            // It is decorative only, cannot accept events, and is not a replacement
            // template or a painted picture of commands.
            if (frame != null)
                dc.DrawRectangle(frame, null, bounds);

            var hairline = new Pen(Ink(edge, light ? (byte)132 : (byte)144), .84);
            var secondary = new Pen(Ink(edge, 86), .60);
            var luminous = new Pen(Ink(accent, vascular ? (byte)206 : (byte)147), 1.02);
            if (light)
            {
                // Inset engraving with square oxidized corner ticks and mirrored rails.
                dc.DrawRectangle(null, secondary, new Rect(4.5, 4.5, 311, 215));
                dc.DrawGeometry(null, hairline, StreamGeometry.Parse(
                    "M 4.5,23 L 4.5,9 L 10,4.5 L 30,4.5 M 290,4.5 L 310,4.5 L 315.5,9 L 315.5,23" +
                    " M 4.5,201 L 4.5,215 L 10,219.5 L 30,219.5 M 290,219.5 L 310,219.5 L 315.5,215 L 315.5,201"));
                dc.DrawLine(luminous, new Point(114, 2.5), new Point(206, 2.5));
            }
            else if (!vascular)
            {
                // Specimen-slide registration cuts. More negative space in the
                // upper-right than Eden; restrained mint reference marks at the edge.
                dc.DrawGeometry(null, hairline, StreamGeometry.Parse(
                    "M 8,213 L 8,12 L 15,5 L 252,5 M 306,27 L 313,34 L 313,201 L 306,210 L 81,210"));
                dc.DrawLine(luminous, new Point(17, 8), new Point(60, 8));
                dc.DrawLine(luminous, new Point(267, 216), new Point(301, 216));
                for (int i = 0; i < 6; ++i)
                {
                    var x = 276 + 4 * i;
                    dc.DrawLine(secondary, new Point(x, 4), new Point(x, i % 3 == 0 ? 10 : 7));
                }
            }
            else
            {
                // Asymmetric sutured split: restrained in the text lane, vivid in
                // the right margin. Its unequally cut and double-lined rails are
                // actual popup-shell geometry, not another flat red selection list.
                dc.DrawGeometry(null, hairline, StreamGeometry.Parse(
                    "M 7,179 L 7,22 L 14,9 L 66,5 L 131,6 L 173,3 M 221,5 L 272,5 L 309,15" +
                    " L 314,40 L 311,72 L 316,109 L 311,151 L 314,188 L 305,210 L 273,219 L 215,219" +
                    " M 7,197 L 17,212 L 84,219 L 124,218"));
                dc.DrawGeometry(null, secondary, StreamGeometry.Parse(
                    "M 308,42 C 304,68 311,92 309,117 C 307,158 308,177 302,197 L 286,210 L 263,212" +
                    " M 19,214 L 79,221 L 140,221"));
                dc.DrawGeometry(null, luminous, StreamGeometry.Parse(
                    "M 245,5 L 272,5 L 303,14 M 313,55 L 311,72 L 313,88 M 307,201 L 298,213 L 273,219" +
                    " M 7,52 L 7,23 L 15,9 M 13,207 L 17,212 L 35,214"));
                for (int i = 0; i < 4; ++i)
                {
                    var y = 125 + 5 * i;
                    dc.DrawLine(secondary, new Point(306, y + 1), new Point(314, y - 1));
                }
            }
        }
        return new DrawingBrush(drawing) { Stretch = Stretch.Fill, TileMode = TileMode.None };
    }
}
