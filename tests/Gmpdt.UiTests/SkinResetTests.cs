// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SkinResetTests
{
    [AvaloniaFact]
    public void Returning_To_Default_Restores_Already_Realized_Controls_And_Menu_Presenters()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var action = window.FindControl<StackPanel>("ActionStrip")!.Children.OfType<Button>().First();
            var rail = window.FindControl<ListBox>("ToolBox")!;
            var tool = Assert.IsType<ListBoxItem>(rail.SelectedItem);
            var menu = window.FindControl<MenuItem>("EffectsMenu")!;
            var blur = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, "Blurs"));
            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
            }
            string[] Read()
            {
                var presenter = Face(action);
                var tile = Face(tool);
                var menuFace = blur.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_LayoutRoot");
                var header = blur.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_HeaderPresenter");
                return new[]
                {
                    Brush(presenter.Background), presenter.BorderThickness.ToString(), presenter.CornerRadius.ToString(),
                    Brush(tile.Background), tile.BorderThickness.ToString(), Brush(((SkinGlyph)action.Content!).Ink),
                    Brush(menuFace.Background), header.FontStyle.ToString(), Brush(((SkinGlyph)blur.Icon!).Ink),
                };
            }
            window.ApplyEditorTheme(EditorThemePalette.Black);
            menu.IsSubMenuOpen = true;
            Render();
            var baseline = Read();
            foreach (var name in new[] { "SGI Indigo Magic", "Aero", "Heisei Retro", "SGI Indigo Magic" })
            {
                window.ApplyEditorTheme(EditorThemeSkin.Presets.Single(p => p.Name == name).Palette);
                Render();
                Assert.NotEqual(baseline[0], Read()[0]);
                window.ApplyEditorTheme(EditorThemePalette.Black);
                Render();
                Assert.Equal(baseline, Read());
            }
            Assert.Same(action, window.FindControl<StackPanel>("ActionStrip")!.Children.OfType<Button>().First());
            Assert.Same(tool, rail.SelectedItem);
            menu.IsSubMenuOpen = false;
            Render();
            menu.IsSubMenuOpen = true;
            Render();
            Assert.Equal(baseline, Read());
        }
        finally { window.Close(); }
    }

    private static ContentPresenter Face(TemplatedControl control) =>
        control.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");

    private static string Brush(IBrush? brush) => brush switch
    {
        null => "unset",
        ISolidColorBrush solid => solid.Color.ToString(),
        IGradientBrush gradient => string.Join(",", gradient.GradientStops.Select(x => $"{x.Color}@{x.Offset}")),
        _ => brush.GetType().Name,
    };
}
