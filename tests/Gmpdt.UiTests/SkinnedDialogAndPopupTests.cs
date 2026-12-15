// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SkinnedDialogAndPopupTests
{
    [AvaloniaFact]
    public void LayerProperties_And_EffectOptions_Inherit_The_Active_Skin()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var preset = EditorThemeSkin.Presets.Single(s => s.Name == "Heisei Retro").Palette;
            var skin = new EditorThemePalette(EditorThemePalette.Roles.Select(role => preset[role]),
                preset.Skin! with { UiFont = "monospace" });
            window.ApplyEditorTheme(skin);
            Render(window);
            var openLayer = typeof(MainWindow).GetMethod("ShowLayerProperties", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _ = (Task)openLayer.Invoke(window, null)!;
            var layer = Assert.Single(window.OwnedWindows);
            Render(layer);
            Assert.Equal("Layer Properties", layer.Title);
            CheckWindow(layer, skin);
            Assert.Equal(window.FontFamily, layer.FontFamily);
            var blend = layer.GetVisualDescendants().OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Layer blend mode");
            CheckPopup(layer, blend);
            blend.IsDropDownOpen = false;
            layer.Close();

            static IEnumerable<MenuItem> Leaves(MenuItem item) => item.Items.Count == 0
                ? new[] { item } : item.Items.OfType<MenuItem>().SelectMany(Leaves);
            var name = Fx.Effects.First(f => f.Ps.Any(p => p.Choices?.Length > 1)
                && Leaves(window.FindControl<MenuItem>("EffectsMenu")!).Any(m => Equals(m.Header, f.Name))).Name;
            var effect = Leaves(window.FindControl<MenuItem>("EffectsMenu")!).Single(m => Equals(m.Header, name));
            effect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var options = Assert.Single(window.OwnedWindows);
            Assert.Equal(name, options.Title);
            Render(options);
            CheckWindow(options, skin);
            Assert.Equal(window.FontFamily, options.FontFamily);
            var choice = options.GetVisualDescendants().OfType<ComboBox>().First();
            CheckPopup(options, choice);
            choice.IsDropDownOpen = false;
            options.Close();
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Open_Dropdown_And_Context_Surfaces_Revert_To_Default()
    {
        var combo = new ComboBox { ItemsSource = new[] { "Normal", "Multiply" }, SelectedIndex = 0 };
        var context = new ContextMenu { ItemsSource = new[] { new MenuItem { Header = "Rename" } } };
        var anchor = new Button { Content = "Actions", ContextMenu = context };
        var window = new Window { Width = 500, Height = 350, Content = new StackPanel { Children = { combo, anchor } } };
        window.Show();
        try
        {
            MainWindow.SetThemeResources(window, EditorThemePalette.Black);
            Render(window);
            combo.IsDropDownOpen = true;
            Render(window);
            var border = PopupBorder(combo);
            var baseline = (border.Background, border.BorderBrush, border.CornerRadius);
            var skin = EditorThemeSkin.Presets.Single(s => s.Name == "SGI Indigo Magic").Palette;
            MainWindow.SetThemeResources(window, skin);
            Render(window);
            Assert.Same(border, PopupBorder(combo));
            Assert.NotEqual(baseline.Background, border.Background);
            Assert.Equal(new CornerRadius(skin.Skin!.Radius), border.CornerRadius);
            MainWindow.SetThemeResources(window, EditorThemePalette.Black);
            Render(window);
            Assert.Equal(baseline, (border.Background, border.BorderBrush, border.CornerRadius));
            Assert.Equal(0, combo.SelectedIndex);
            combo.IsDropDownOpen = false;

            context.Open(anchor);
            Render(window);
            var contextBaseline = (context.Background, context.BorderBrush, context.CornerRadius);
            MainWindow.SetThemeResources(window, skin);
            Render(window);
            Assert.NotEqual(contextBaseline.Background, context.Background);
            Assert.Equal(new CornerRadius(skin.Skin.Radius), context.CornerRadius);
            MainWindow.SetThemeResources(window, EditorThemePalette.Black);
            Render(window);
            Assert.Equal(contextBaseline, (context.Background, context.BorderBrush, context.CornerRadius));
            context.Close();
        }
        finally { window.Close(); }
    }

    private static Border PopupBorder(ComboBox combo) =>
        Assert.IsType<Border>(combo.GetVisualDescendants().OfType<Popup>().Single(p => p.Name == "PART_Popup").Child);

    private static void CheckPopup(Window window, ComboBox combo)
    {
        combo.IsDropDownOpen = true;
        Render(window);
        var popup = PopupBorder(combo);
        Assert.Same(window.FindResource("ComboBoxDropDownBackground"), popup.Background);
        var selected = popup.GetVisualDescendants().OfType<ComboBoxItem>().Single(i => i.IsSelected);
        var row = selected.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
        Assert.Same(window.FindResource("ComboBoxItemBackgroundSelected"), row.Background);
        Assert.Same(window.FindResource("ComboBoxItemForegroundSelected"), row.Foreground);
        Assert.Equal(window.FontFamily, row.FontFamily);
    }

    private static void CheckWindow(Window window, EditorThemePalette skin)
    {
        Assert.Equal(skin[EditorThemeRole.Window], Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
        var cancel = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"));
        var face = cancel.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
        Assert.Equal(new CornerRadius(skin.Skin!.Radius), face.CornerRadius);
        Assert.IsAssignableFrom<IGradientBrush>(face.Background);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var capture = window.CaptureRenderedFrame();
        Assert.NotNull(capture);
        Dispatcher.UIThread.RunJobs();
    }
}
