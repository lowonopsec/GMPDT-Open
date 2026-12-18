// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace PaintClone;

internal sealed record EditorSkinControlGeometry(string SliderThumb = "default", string Buttons = "default",
    string Tabs = "default", string CheckMarks = "default", string Menus = "default");

public sealed partial class MainWindow
{
    // Replace the Thumb's visual only. The real Slider, Track, Thumb, and repeat
    // buttons stay in place, so range automation, keyboard and drag input still
    // go through the same Avalonia implementation. No layout work during a drag.
    private static FuncControlTemplate CreatePointedSliderThumb()
    {
        // StreamGeometry resolves the platform renderer at parse time. Resolve it
        // only for an applied skin, never during MainWindow type initialization.
        var geometry = StreamGeometry.Parse("M 0.5,0.5 L 8.5,0.5 L 8.5,5.5 L 4.5,10.5 L 0.5,5.5 Z");
        return new FuncControlTemplate((_, _) =>
        {
            var pointer = new Path
            {
                Name = "SkinPointedSliderGlyph",
                Width = 9, Height = 11,
                Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
                Data = geometry, StrokeThickness = 1,
            };
            pointer.Bind(Shape.FillProperty, new TemplateBinding(TemplatedControl.BackgroundProperty));
            pointer.Bind(Shape.StrokeProperty, new TemplateBinding(TemplatedControl.BorderBrushProperty));
            return new Border { Background = Brushes.Transparent, Child = pointer };
        });
    }

    private static void ApplySkinControlGeometry(Styles styles, string scope, EditorThemePalette palette)
    {
        var skin = palette.Skin;
        if (skin.Geometry is not { } geometry) return;
        var accent = new SolidColorBrush(palette[EditorThemeRole.Accent]);
        var text = new SolidColorBrush(palette[EditorThemeRole.Text]);
        var edge = new SolidColorBrush(palette[EditorThemeRole.Border]);
        var hover = new SolidColorBrush(palette[EditorThemeRole.Raised]);
        var borderBottom = new Thickness(0, 0, 0, 1);

        void Style(Func<Selector, Selector> select, params Setter[] setters)
        {
            var style = new ScopedSkinStyle(scope, select);
            foreach (var setter in setters) style.Setters.Add(setter);
            styles.Add(style);
        }

        if (geometry.SliderThumb == "pointed")
        {
            Selector SliderPart(Selector s) => s.OfType<Slider>().Class(":horizontal")
                .Not(x => x.Class("unskinned")).Template().OfType<Thumb>();
            Style(SliderPart, new Setter(TemplatedControl.TemplateProperty, CreatePointedSliderThumb()));
            // The compact editor's track ships with narrower native thumbs. Make
            // room for the glyph, while leaving standard Fluent hit targets alone.
            Style(s => s.OfType<Slider>().Class("workspaceSlider").Class(":horizontal")
                    .Not(x => x.Class("unskinned")).Template().OfType<Thumb>(),
                new Setter(MinWidthProperty, 11d), new Setter(MinHeightProperty, 14d));
            // Only rows explicitly identified as normalized 0–100 use ruler marks.
            // The TickBar's presentation interval is independent of range input.
            Selector Ruler(Selector s) => s.OfType<Slider>().Class("skinRuler").Class(":horizontal")
                .Not(x => x.Class("unskinned"));
            Style(Ruler, new Setter(Slider.TickPlacementProperty, TickPlacement.BottomRight));
            Style(s => Ruler(s).Template().OfType<TickBar>().Name("BottomTickBar"),
                new Setter(TickBar.TickFrequencyProperty, 10d));

            var slider = skin.Controls?.GetValueOrDefault("slider");
            EditorSkinPaint normal = slider?.Normal;
            void SliderFace(Func<Selector, Selector> selector, EditorSkinPaint paint, Color fallback, IBrush border)
            {
                var top = Parse(paint?.Top ?? normal?.Top, fallback);
                var bottom = Parse(paint?.Bottom ?? paint?.Top ?? normal?.Bottom ?? normal?.Top, top);
                Style(selector,
                    new Setter(TemplatedControl.BackgroundProperty,
                        Gradient(top, bottom, paint?.Highlight ?? normal?.Highlight, paint?.Finish ?? normal?.Finish)),
                    new Setter(TemplatedControl.BorderBrushProperty,
                        paint?.Edge is { } color && EditorThemePalette.TryParseColor(color, out var parsed)
                            ? new SolidColorBrush(parsed) : border));
            }
            SliderFace(SliderPart, normal, palette[EditorThemeRole.Accent], edge);
            SliderFace(s => SliderPart(s).Class(":pointerover"), slider?.Hover, palette[EditorThemeRole.Accent], text);
            SliderFace(s => SliderPart(s).Class(":pressed"), slider?.Pressed, palette[EditorThemeRole.Selection], accent);
            SliderFace(s => s.OfType<Slider>().Class(":horizontal").Class(":focus-visible")
                    .Not(x => x.Class("unskinned")).Template().OfType<Thumb>(), slider?.Focus, palette[EditorThemeRole.Accent], text);
            SliderFace(s => s.OfType<Slider>().Class(":horizontal").Class(":disabled")
                    .Not(x => x.Class("unskinned")).Template().OfType<Thumb>(), slider?.Disabled, palette[EditorThemeRole.Muted], edge);
        }

        if (geometry.Buttons == "text")
        {
            // Respect named swatches, unskinned chips, icon-only toolbar actions,
            // and the custom layer visibility toggle. Their colors encode meaning.
            void Buttons<T>(Func<Selector, Selector> kind) where T : Button
            {
                Selector ButtonFace(Selector s) => kind(s.OfType<T>().Not(x => x.Class("unskinned")))
                    .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
                Style(ButtonFace,
                    new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent),
                    new Setter(ContentPresenter.BorderBrushProperty, edge),
                    new Setter(ContentPresenter.ForegroundProperty, text),
                    new Setter(ContentPresenter.CornerRadiusProperty, new CornerRadius(0)),
                    new Setter(ContentPresenter.BorderThicknessProperty, borderBottom));
                var face = skin.Controls?.GetValueOrDefault("button");
                void PaintState(string state, EditorSkinPaint paint, EditorThemeRole fallback)
                {
                    Selector Match(Selector s) => kind(s.OfType<T>().Not(x => x.Class("unskinned")).Class(state))
                        .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
                    var accessible = IconFace(paint, palette[fallback], preferLight: null);
                    var top = Parse(accessible.Top, palette[fallback]);
                    var color = Parse(accessible.Text, palette[EditorThemeRole.Text]);
                    var border = state == ":disabled" ? edge : accent;
                    Style(Match, new Setter(ContentPresenter.BorderBrushProperty, border),
                        new Setter(ContentPresenter.ForegroundProperty, new SolidColorBrush(color)),
                        new Setter(ContentPresenter.BackgroundProperty,
                            Gradient(top, Parse(accessible.Bottom, top), accessible.Highlight, accessible.Finish)));
                }
                PaintState(":pointerover", face?.Hover, EditorThemeRole.Raised);
                PaintState(":checked", face?.Checked, EditorThemeRole.Selection);
                PaintState(":pressed", face?.Pressed, EditorThemeRole.Selection);
                PaintState(":disabled", face?.Disabled, EditorThemeRole.Surface);
                Style(s => kind(s.OfType<T>().Not(x => x.Class("unskinned")).Class(":focus-visible"))
                        .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"),
                    new Setter(ContentPresenter.BorderBrushProperty, text));
            }
            Buttons<Button>(s => s.Not(x => x.Class("workspaceAction")).Not(x => x.Class("paletteHeader"))
                .Not(x => x.Name("PrimarySwatch")).Not(x => x.Name("SecondarySwatch")));
            Buttons<ToggleButton>(s => s.Not(x => x.Class("layerVisibility")));
        }

        if (geometry.Tabs == "underline")
        {
            Selector DocumentTab(Selector s) => s.OfType<Border>().Class("documentTab");
            Style(DocumentTab, new Setter(Border.BackgroundProperty, Brushes.Transparent),
                new Setter(Border.BorderBrushProperty, edge), new Setter(Border.CornerRadiusProperty, new CornerRadius(0)));
            Style(s => DocumentTab(s).Class(":pointerover"), new Setter(Border.BackgroundProperty, hover));
            Style(s => DocumentTab(s).Class("selected"), new Setter(Border.BorderBrushProperty, accent));
            Style(s => s.OfType<TabItem>().Template().OfType<Border>().Name("PART_LayoutRoot"),
                new Setter(Border.BackgroundProperty, Brushes.Transparent));
            Style(s => s.OfType<TabItem>().Class(":pointerover").Template().OfType<Border>().Name("PART_LayoutRoot"),
                new Setter(Border.BackgroundProperty, hover));
            Style(s => s.OfType<TabItem>().Template().OfType<Border>().Name("PART_SelectedPipe"),
                new Setter(Border.BackgroundProperty, accent), new Setter(Border.CornerRadiusProperty, new CornerRadius(0)));
        }

        if (geometry.CheckMarks == "geometric")
        {
            Style(s => s.OfType<CheckBox>().Template().OfType<Border>().Name("NormalRectangle"),
                new Setter(Border.WidthProperty, 13d), new Setter(Border.HeightProperty, 13d),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(0)));
            Style(s => s.OfType<CheckBox>().Class(":checked").Template().OfType<Path>().Name("CheckGlyph"),
                new Setter(Path.DataProperty, StreamGeometry.Parse("M 0,4.5 L 1,3.5 L 3.5,6 L 8,1.5 L 9,2.5 L 3.5,8 Z")), new Setter(Path.WidthProperty, 10d),
                new Setter(Path.HeightProperty, 10d), new Setter(Path.HorizontalAlignmentProperty, HorizontalAlignment.Center));
            foreach (var ring in new[] { "OuterEllipse", "CheckOuterEllipse" })
                Style(s => s.OfType<RadioButton>().Template().OfType<Ellipse>().Name(ring),
                    new Setter(WidthProperty, 13d), new Setter(HeightProperty, 13d));
            Style(s => s.OfType<RadioButton>().Template().OfType<Ellipse>().Name("CheckGlyph"),
                new Setter(WidthProperty, 5d), new Setter(HeightProperty, 5d));
        }

        if (geometry.Menus == "ruled")
        {
            Style(s => s.OfType<MenuItem>().Template().OfType<Border>().Name("PART_LayoutRoot"),
                new Setter(Border.BorderThicknessProperty, borderBottom), new Setter(Border.BorderBrushProperty, edge),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(0)));
            Style(s => s.OfType<MenuItem>().Class(":selected").Template().OfType<Border>().Name("PART_LayoutRoot"),
                new Setter(Border.BorderBrushProperty, accent));
            Style(s => s.OfType<MenuItem>().Class(":focus-visible").Template().OfType<Border>().Name("PART_LayoutRoot"),
                new Setter(Border.BorderBrushProperty, text));
            Style(s => s.OfType<ComboBox>().Template().OfType<PathIcon>().Name("DropDownGlyph"),
                new Setter(PathIcon.DataProperty, StreamGeometry.Parse("M 0,0 L 1,0 L 4,3 L 7,0 L 8,0 L 4,4.5 Z")),
                new Setter(WidthProperty, 9d), new Setter(HeightProperty, 9d));
        }
    }

    private static void ApplySkinControlChrome(ResourceDictionary resources, EditorThemePalette palette)
    {
        if (palette.Skin?.Geometry is not { } geometry) return;
        var edge = new SolidColorBrush(palette[EditorThemeRole.Border]);
        var accent = new SolidColorBrush(palette[EditorThemeRole.Accent]);
        var text = new SolidColorBrush(palette[EditorThemeRole.Text]);
        if (geometry.SliderThumb == "pointed")
        {
            resources["SliderTrackThemeHeight"] = 2d;
            resources["SliderTickBarFill"] = edge;
        }
        if (geometry.CheckMarks == "geometric")
        {
            foreach (var suffix in new[] { "", "PointerOver", "Pressed", "Disabled" })
            {
                resources["RadioButtonOuterEllipseStroke" + suffix] = edge;
                resources["RadioButtonOuterEllipseFill" + suffix] = Brushes.Transparent;
                resources["RadioButtonOuterEllipseCheckedStroke" + suffix] = suffix == "Disabled" ? edge : accent;
                resources["RadioButtonOuterEllipseCheckedFill" + suffix] = Brushes.Transparent;
                resources["RadioButtonCheckGlyphFill" + suffix] = suffix == "Disabled" ? edge : accent;
                resources["RadioButtonCheckGlyphStroke" + suffix] = Brushes.Transparent;
                resources["CheckBoxCheckBackgroundFillChecked" + suffix] = suffix == "Disabled" ? edge : accent;
                var color = suffix == "Disabled" ? palette[EditorThemeRole.Border] : palette[EditorThemeRole.Accent];
                resources["CheckBoxCheckGlyphForegroundChecked" + suffix] =
                    new SolidColorBrush(Luminance(color) >= .179 ? Colors.Black : Colors.White);
            }
        }
        if (geometry.Menus == "ruled")
        {
            // Dynamic Fluent resources also reach native popup presenters. Do
            // not replace PART_Popup or its keyboard/light-dismiss wiring.
            var states = palette.Skin.Controls?.GetValueOrDefault("menu");
            foreach (var (suffix, paint) in new[] { ("", states?.Normal), ("PointerOver", states?.Hover),
                         ("Pressed", states?.Pressed), ("Disabled", states?.Disabled), ("SubMenuOpened", states?.Hover) })
            {
                var face = IconFace(paint ?? states?.Normal, palette[EditorThemeRole.Surface], preferLight: null);
                var ink = new SolidColorBrush(Parse(face.Text, palette[EditorThemeRole.Text]));
                var top = Parse(face.Top, palette[EditorThemeRole.Surface]);
                var bg = Gradient(top, Parse(face.Bottom, top), face.Highlight, face.Finish);
                resources["MenuFlyoutItemBackground" + suffix] = bg;
                resources["MenuFlyoutItemForeground" + suffix] = ink;
                resources["MenuFlyoutItemKeyboardAcceleratorTextForeground" + suffix] = ink;
                resources["MenuFlyoutSubItemChevron" + suffix] = ink;
            }
            resources["OverlayCornerRadius"] = new CornerRadius(0);
            resources["MenuFlyoutPresenterBorderThemeThickness"] = new Thickness(1, 2, 1, 1);
            resources["ComboBoxDropdownBorderThickness"] = new Thickness(1, 2, 1, 1);
            resources["MenuFlyoutPresenterBorderBrush"] = edge;
            resources["ComboBoxDropDownBorderBrush"] = edge;
            resources["ComboBoxBackgroundBorderBrushFocused"] = text;
        }
    }
}
