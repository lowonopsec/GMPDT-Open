// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

// Native controls with a text-only visual. The command, click target and
// keyboard/automation semantics do not depend on an image or its placement.
internal static class PeriodSceneVisuals
{
    internal static IBrush Ink(string value) => new SolidColorBrush(Color.Parse(value));

    internal static readonly FontFamily WordFace = new("fonts:Inter#Inter");

    internal static void FollowResources(Window window, Control lifetime, Action refresh)
    {
        EventHandler<ResourcesChangedEventArgs> update = (_, _) => refresh();
        lifetime.AttachedToVisualTree += (_, _) => { window.ResourcesChanged += update; refresh(); };
        lifetime.DetachedFromVisualTree += (_, _) => window.ResourcesChanged -= update;
        refresh();
    }

    internal static void Word(Button button, string visibleText, string ink, string accent, double fontSize, Window chrome)
    {
        AutomationProperties.SetName(button, button.Content?.ToString() ?? visibleText);
        button.MinHeight = 42;
        button.MinWidth = Math.Max(button.MinWidth, 82);
        button.Background = Brushes.Transparent;
        button.BorderThickness = new Thickness(0);
        button.Template = new FuncControlTemplate<Button>((source, _) =>
        {
            var mark = new Path
            {
                Data = StreamGeometry.Parse("M 7,0 C 12,5 9,7 5,10 C -1,15 1,19 6,23 C 3,19 5,16 9,13 C 14,9 14,5 7,0 Z"),
                Fill = Ink(accent), Width = 13, Height = Math.Min(23, fontSize), Stretch = Stretch.Uniform,
                Opacity = .92, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 3, 0),
            };
            var label = new TextBlock
            {
                Text = visibleText, FontSize = fontSize,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(16, 0),
            };
            var idle = Ink(ink);
            var glow = new DropShadowEffect { Color = Color.Parse(accent), BlurRadius = 7, OffsetX = 0, OffsetY = 0, Opacity = .9 };
            void Update()
            {
                bool focused = source.IsFocused;
                label.Foreground = idle;
                label.Effect = source.IsEnabled && (focused || source.IsPointerOver) ? glow : null;
                label.Opacity = source.IsEnabled ? 1 : .52;
                mark.IsVisible = source.IsEnabled && focused;
            }
            var visual = new Grid { Children = { label, mark }, IsHitTestVisible = false };
            EventHandler<AvaloniaPropertyChangedEventArgs> stateChanged = (_, e) =>
            {
                if (e.Property == InputElement.IsFocusedProperty || e.Property == InputElement.IsPointerOverProperty ||
                    e.Property == InputElement.IsEnabledProperty) Update();
            };
            visual.AttachedToVisualTree += (_, _) => { source.PropertyChanged += stateChanged; Update(); };
            visual.DetachedFromVisualTree += (_, _) => source.PropertyChanged -= stateChanged;
            Update();
            FollowResources(chrome, visual, () => label.FontFamily = ThemeSurfaces.PeriodHeadingFont(chrome) ?? WordFace);
            // Transparent visual is necessary so the entire rectangular button is hit-testable.
            return new Border { Background = Brushes.Transparent, Child = visual };
        });
    }

    internal static TextBlock Headline(string title, string ink, string accent, Window chrome)
    {
        var label = new TextBlock
        {
            Text = title, FontSize = 30, LetterSpacing = 2,
            Foreground = Ink(ink), TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        label.Effect = new DropShadowEffect
        {
            Color = Color.Parse(accent), BlurRadius = 8, OffsetX = 0, OffsetY = 0, Opacity = .8,
        };
        AutomationProperties.SetName(label, title);
        FollowResources(chrome, label, () => label.FontFamily = ThemeSurfaces.PeriodHeadingFont(chrome) ?? WordFace);
        return label;
    }
}

internal static partial class Dialogs
{
    private static void ConfigurePeriodSaveScene(Window owner, Window window, string name,
        Button save, Button discard, Button cancel)
    {
        // Follow the user's work area, while keeping a standard resizable modal.
        // Leave the platform resize borders intact and preserve all three real commands.
        window.Width = Math.Clamp(owner.Bounds.Width * .86, 430, 800);
        window.Height = Math.Clamp(Math.Min(window.Width * .75, owner.Bounds.Height * .90), 300, 600);
        window.MinHeight = 280;
        window.MinWidth = 410;
        window.WindowDecorations = WindowDecorations.BorderOnly;
        var dark = PeriodSceneVisuals.Ink("#080606");
        window.Background = dark;

        PeriodSceneVisuals.Word(save, "SAVE", "#fff3e9", "#a32013", 23, window);
        PeriodSceneVisuals.Word(discard, "DISCARD", "#e0aaa6", "#a32013", 23, window);
        PeriodSceneVisuals.Word(cancel, "CANCEL", "#fff3e9", "#a32013", 23, window);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 4, Children = { save, discard, cancel },
        };
        var prose = new TextBlock
        {
            Text = $"Do you want to save changes to {name}?\nDiscarding will lose your edits since the last save.",
            FontSize = 32, LineHeight = 42, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Foreground = PeriodSceneVisuals.Ink("#fff2e7"),
            Effect = new DropShadowEffect { Color = Color.Parse("#ab2216"), BlurRadius = 12, OffsetX = 0, OffsetY = 0, Opacity = .92 },
            Margin = new Thickness(14, 12),
        };
        var message = new ScrollViewer
        {
            Content = prose, Focusable = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("2*,Auto,*"),
            MaxWidth = 720, Margin = new Thickness(14, 22, 14, 18),
            Children = { message, footer },
        };
        Grid.SetRow(footer, 1);
        window.SizeChanged += (_, e) =>
        {
            prose.FontSize = Math.Clamp(e.NewSize.Width / 23, 19, 35);
            prose.LineHeight = prose.FontSize * 1.22;
        };
        var stage = new Grid();
        var proseFallback = PeriodSceneVisuals.WordFace;
        PeriodSceneVisuals.FollowResources(window, stage, () =>
        {
            stage.Background = ThemeSurfaces.PeriodArt(window, "dialog") ?? dark;
            prose.FontFamily = ThemeSurfaces.PeriodProseFont(window) ?? proseFallback;
        });
        stage.Children.Add(new Border { Background = PeriodSceneVisuals.Ink("#33040303"), IsHitTestVisible = false });
        stage.Children.Add(layout);
        window.Content = stage;
        window.Opened += (_, _) => save.Focus();
    }
}
