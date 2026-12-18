// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Use the Fluent templates' dynamic resources so the same skin reaches popup roots,
    // closed ComboBoxes and state changes without replacing control templates or input behavior.
    private static ResourceDictionary BuildSkinControlResources(EditorThemePalette palette)
    {
        var skin = palette.Skin;
        var resources = new ResourceDictionary();
        Color Role(EditorThemeRole role) => palette[role];
        var button = skin.Controls?.GetValueOrDefault("button");
        var menu = skin.Controls?.GetValueOrDefault("menu");
        var normal = IconFace(button?.Normal, Role(EditorThemeRole.Raised), preferLight: null);
        var lightFace = Luminance(Parse(normal.Top, Colors.Black)) >= .32;
        var hover = IconFace(button?.Hover ?? button?.Normal, Role(EditorThemeRole.Raised), lightFace);
        var pressed = IconFace(button?.Pressed ?? button?.Normal, Role(EditorThemeRole.Selection), lightFace);
        var disabled = IconFace(button?.Disabled, Role(EditorThemeRole.Surface), preferLight: null);
        var selected = IconFace(null, Fade(Role(EditorThemeRole.Selection), Role(EditorThemeRole.Accent), .45), preferLight: null);
        var rowHover = IconFace(menu?.Hover ?? button?.Hover, Role(EditorThemeRole.Raised), preferLight: null);
        var selectedHover = IconFace(null, Fade(Role(EditorThemeRole.Selection), Role(EditorThemeRole.Accent), .72), preferLight: null);
        var popup = IconFace(null, Role(EditorThemeRole.Surface), preferLight: null);
        var field = IconFace(null, Fade(Role(EditorThemeRole.Window), Role(EditorThemeRole.Surface), .48), preferLight: null);
        var accent = new SolidColorBrush(Role(EditorThemeRole.Accent));

        static IBrush Fill(EditorSkinPaint paint) =>
            Gradient(Parse(paint.Top, Colors.Black), Parse(paint.Bottom, Colors.Black), paint.Highlight, paint.Finish);
        static IBrush Flat(EditorSkinPaint paint) => new SolidColorBrush(Parse(paint.Top, Colors.Black));
        static IBrush Ink(EditorSkinPaint paint) => new SolidColorBrush(Parse(paint.Text, Colors.White));
        IBrush Edge(EditorSkinPaint paint) => new SolidColorBrush(Parse(paint?.Edge, Role(EditorThemeRole.Border)));
        void Face(string prefix, string suffix, EditorSkinPaint paint)
        {
            resources[prefix + "Background" + suffix] = Fill(paint);
            resources[prefix + "Foreground" + suffix] = Ink(paint);
            resources[prefix + "BorderBrush" + suffix] = Edge(paint);
        }
        var corner = new CornerRadius(skin.Radius);
        var thickness = new Thickness(skin.Border);
        resources["OverlayCornerRadius"] = corner;
        resources["ControlCornerRadius"] = corner;
        resources["ComboBoxBorderThemeThickness"] = thickness;
        resources["ComboBoxDropdownBorderThickness"] = thickness;
        resources["MenuFlyoutPresenterBorderThemeThickness"] = thickness;
        resources["ComboBoxDropDownBackground"] = Flat(popup);
        resources["ComboBoxDropDownBorderBrush"] = Edge(menu?.Normal);
        resources["MenuFlyoutPresenterBackground"] = Flat(popup);
        resources["MenuFlyoutPresenterBorderBrush"] = Edge(menu?.Normal);
        resources["ToolTipBackground"] = Flat(popup);
        resources["ToolTipForeground"] = Ink(popup);
        resources["ToolTipBorderBrush"] = Edge(menu?.Normal);

        Face("ComboBox", "", normal);
        Face("ComboBox", "PointerOver", hover);
        Face("ComboBox", "Pressed", pressed);
        Face("ComboBox", "Disabled", disabled);
        // Keep one legible foreground through all closed-control pointer states.
        // A focus ring uses the same face so the text never ends up on a different material.
        foreach (var (suffix, paint) in new[] { ("", normal), ("Focused", normal), ("FocusedPressed", pressed), ("Disabled", disabled) })
        {
            resources["ComboBoxDropDownGlyphForeground" + suffix] = Ink(paint);
            resources["ComboBoxPlaceHolderForeground" + suffix] = Ink(paint);
            resources["ComboBoxForeground" + suffix] = Ink(paint);
        }
        resources["ComboBoxBackgroundUnfocused"] = Brushes.Transparent;
        resources["ComboBoxBackgroundBorderBrushFocused"] = accent;
        resources["ComboBoxItemBackground"] = Brushes.Transparent;
        resources["ComboBoxItemForeground"] = Ink(popup);
        Face("ComboBoxItem", "PointerOver", rowHover);
        Face("ComboBoxItem", "Pressed", pressed);
        Face("ComboBoxItem", "Disabled", disabled);
        Face("ComboBoxItem", "Selected", selected);
        Face("ComboBoxItem", "SelectedPointerOver", selectedHover);
        Face("ComboBoxItem", "SelectedPressed", selectedHover);
        Face("ComboBoxItem", "SelectedDisabled", disabled);

        foreach (string suffix in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            resources["TextControlBackground" + suffix] = Flat(field);
            resources["TextControlForeground" + suffix] = Ink(field);
            resources["TextControlBorderBrush" + suffix] = suffix == "Focused" ? accent : Edge(button?.Normal);
        }
        resources["TextControlPlaceholderForeground"] = Ink(field);
        foreach (var (suffix, activeFace) in new[] { ("", selected), ("PointerOver", selectedHover),
                     ("Pressed", selectedHover), ("Disabled", disabled) })
        {
            resources["SliderTrackFill" + suffix] = Edge(button?.Normal);
            resources["SliderTrackValueFill" + suffix] = suffix == "Disabled" ? Edge(button?.Normal) : accent;
            resources["CheckBoxCheckBackgroundFillUnchecked" + suffix] = Flat(field);
            resources["CheckBoxCheckBackgroundStrokeUnchecked" + suffix] = Edge(button?.Normal);
            foreach (var state in new[] { "Checked", "Indeterminate" })
            {
                resources["CheckBoxCheckBackgroundFill" + state + suffix] = Fill(activeFace);
                resources["CheckBoxCheckBackgroundStroke" + state + suffix] = Edge(button?.Normal);
                resources["CheckBoxCheckGlyphForeground" + state + suffix] = Ink(activeFace);
            }
        }
        ApplySkinControlChrome(resources, palette);
        return resources;
    }
}
