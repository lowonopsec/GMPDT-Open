// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushDrawerToggleTests
{
    [AvaloniaFact]
    public void PressAnimationKeepsTheGripAttachedToTheDrawerEdge()
    {
        var window = new MainWindow { Width = 1200, Height = 850 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var toggle = window.FindControl<ToggleButton>("BrushDrawerToggle")!;
            var canvas = window.FindControl<Control>("View")!;
            // Hold the real pressed end state without making the test timing-dependent.
            toggle.Transitions = null;
            var center = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggle.RenderTransform?.Value.M11 < 1);
            Assert.Equal(canvas.TranslatePoint(default, window)!.Value.X, toggle.TranslatePoint(default, window)!.Value.X, 1);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(toggle.IsChecked);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PaintbrushToggleReclaimsCanvasAndRemembersItsStateAcrossTools()
    {
        var window = new MainWindow { Width = 1200, Height = 850 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<DockPanel>("BrushPane")!;
            var toggle = window.FindControl<ToggleButton>("BrushDrawerToggle")!;
            var canvas = window.FindControl<Control>("View")!;
            var tools = window.FindControl<ListBox>("ToolBox")!;
            object? paintbrush = tools.SelectedItem;
            var brush = window.CurrentBrush;
            double openWidth = canvas.Bounds.Width;
            var openEdge = toggle.TranslatePoint(default, window)!.Value.X;
            var paneRight = pane.TranslatePoint(new Point(pane.Bounds.Width, 0), window)!.Value.X;
            var glyph = Assert.IsType<Avalonia.Controls.Shapes.Path>(toggle.Content);
            var hideGlyph = glyph.Data;

            Assert.True(toggle.IsVisible);
            Assert.True(toggle.IsChecked);
            Assert.True(pane.IsVisible);
            Assert.Equal(paneRight, openEdge, 1);
            Assert.Equal(paneRight, canvas.TranslatePoint(default, window)!.Value.X, 1);
            var gripCenter = toggle.TranslatePoint(new Point(0, toggle.Bounds.Height / 2), canvas)!.Value;
            Assert.InRange(gripCenter.Y, canvas.Bounds.Height / 2 - 1, canvas.Bounds.Height / 2 + 1);
            Assert.Equal(220, pane.Bounds.Width, 1);
            Assert.Equal("Brushes drawer", AutomationProperties.GetName(toggle));

            ClickToggle();
            Assert.False(toggle.IsChecked);
            Assert.True(toggle.IsVisible);
            Assert.False(pane.IsVisible);
            Assert.Equal("Show Brushes drawer", ToolTip.GetTip(toggle));
            Assert.True(canvas.Bounds.Width >= openWidth + 219);
            var collapsedEdge = toggle.TranslatePoint(default, window)!.Value.X;
            Assert.Equal(collapsedEdge, canvas.TranslatePoint(default, window)!.Value.X, 1);
            Assert.InRange(openEdge - collapsedEdge, 219, 221);
            Assert.NotSame(hideGlyph, glyph.Data);

            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().First(item => item != paintbrush);
            Dispatcher.UIThread.RunJobs();
            Assert.False(toggle.IsVisible);
            Assert.False(pane.IsVisible);

            tools.SelectedItem = paintbrush;
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggle.IsVisible);
            Assert.False(pane.IsVisible);

            ClickToggle();
            Assert.True(toggle.IsChecked);
            Assert.True(pane.IsVisible);
            Assert.Equal(openWidth, canvas.Bounds.Width, 1);
            Assert.Same(brush, window.CurrentBrush);

            void ClickToggle()
            {
                var center = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally { window.Close(); }
    }
}
