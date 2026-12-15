// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SkinIconContrastTests
{
    [AvaloniaFact]
    public void Every_Skin_Paints_Tool_And_Action_Icons_On_Contrasting_Surfaces()
    {
        var window = new MainWindow { Width = 1260, Height = 860 };
        window.Show();
        try
        {
            var strip = window.FindControl<StackPanel>("ActionStrip")!;
            var button = strip.Children.OfType<Button>().First();
            var rail = window.FindControl<ListBox>("ToolBox")!;
            var selected = Assert.IsType<ListBoxItem>(rail.SelectedItem);
            var other = rail.Items.OfType<ListBoxItem>().First(i => i != selected);
            foreach (var (name, palette) in EditorThemeSkin.Presets)
            {
                window.ApplyEditorTheme(palette);
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("GMPDT_ICON_CAPTURE") is { Length: > 0 } output)
                    frame.Save(Path.Combine(output, string.Join("-", name.Split(new[] { ' ', '/' }, StringSplitOptions.RemoveEmptyEntries)) + ".png"));
                Check(button, Assert.IsType<SkinGlyph>(button.Content), name);
                Check(selected, Assert.IsType<SkinGlyph>(selected.Content), name);
                Check(other, Assert.IsType<SkinGlyph>(other.Content), name);
                Assert.False(Colors(Fill(selected)).SequenceEqual(Colors(Fill(other))), name);
            }
            window.ApplyEditorTheme(EditorThemePalette.Black);
            Assert.Null(Assert.IsType<SkinGlyph>(button.Content).Ink);
            Assert.Null(Assert.IsType<SkinGlyph>(selected.Content).Ink);
        }
        finally { window.Close(); }
    }

    private static IBrush Fill(Control container) =>
        container.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter").Background!;

    private static void Check(Control container, SkinGlyph icon, string name)
    {
        var ink = Assert.IsType<SolidColorBrush>(icon.Ink).Color;
        foreach (var color in Colors(Fill(container)))
        {
            var a = MainWindow.Luminance(ink);
            var b = MainWindow.Luminance(color);
            Assert.True((Math.Max(a, b) + .05) / (Math.Min(a, b) + .05) >= 4.5,
                $"{name} {container.GetType().Name}: {ink} on {color}");
        }
    }

    private static IEnumerable<Color> Colors(IBrush fill) => fill switch
        {
            IGradientBrush gradient => gradient.GradientStops.Select(stop => stop.Color),
            ISolidColorBrush solid => new[] { solid.Color },
            _ => throw new InvalidOperationException($"Icon must have a contrasting surface; found {fill?.GetType().Name ?? "none"}."),
        };
}
