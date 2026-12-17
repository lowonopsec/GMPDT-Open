// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using DrawerPath = Avalonia.Controls.Shapes.Path;

namespace Gmpdt.UiTests;

[Collection("Independent Avalonia dispatchers")]
public sealed class BrushDrawerGeometryThreadTests
{
    [Fact]
    public async Task BothBrushDrawerChevronsCanBeMeasuredOnIndependentDispatchers()
    {
        await using var first = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        await using var second = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        static (int Thread, Geometry Open, Geometry Closed, Rect OpenBounds, Rect ClosedBounds) Inspect(bool measure)
        {
            var window = new MainWindow { Width = 1200, Height = 850 };
            try
            {
                var toggle = window.FindControl<ToggleButton>("BrushDrawerToggle")!;
                var path = Assert.IsType<DrawerPath>(toggle.Content);
                Assert.True(toggle.IsChecked);
                var open = Assert.IsAssignableFrom<Geometry>(path.Data);
                // The first window need not be shown. In that case the next
                // dispatcher would make the first Bounds read during layout.
                if (measure) { window.Show(); Dispatcher.UIThread.RunJobs(); }
                var openBounds = measure ? open.Bounds : default;
                toggle.IsChecked = false;
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var closed = Assert.IsAssignableFrom<Geometry>(path.Data);
                Assert.NotSame(open, closed);
                if (measure) Dispatcher.UIThread.RunJobs();
                var closedBounds = measure ? closed.Bounds : default;
                Assert.False(window.FindControl<DockPanel>("BrushPane")!.IsVisible);
                return (Environment.CurrentManagedThreadId, open, closed, openBounds, closedBounds);
            }
            finally { window.Close(); }
        }

        var a = await first.Dispatch(() => Inspect(measure: false), timeout.Token);
        var b = await second.Dispatch(() => Inspect(measure: true), timeout.Token);
        Assert.NotEqual(a.Thread, b.Thread);
        Assert.NotSame(a.Open, b.Open);
        Assert.NotSame(a.Closed, b.Closed);
        var aBounds = await first.Dispatch(() => (Open: a.Open.Bounds, Closed: a.Closed.Bounds), timeout.Token);
        Assert.True(aBounds.Open.Width > 0);
        Assert.Equal(aBounds.Open, b.OpenBounds);
        Assert.Equal(aBounds.Closed, b.ClosedBounds);
    }
}
