// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SmoothZoomTests
{
    [AvaloniaFact]
    public void RealWheelInputIsInstantByDefaultAndOptionalZoomKeepsTheAnchor()
    {
        var window = new MainWindow((string)null);
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            using var frame = window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            view.RestoreViewport((1, 0, 0));
            var cursor = new Point(150, 140);
            var input = view.TranslatePoint(cursor, window)!.Value;
            Assert.False(view.SmoothZoom);
            window.MouseWheel(input, new Vector(0, 1), RawInputModifiers.Control);
            Assert.Equal(1.2, view.Zoom, 8);

            view.RestoreViewport((1, 0, 0));
            view.SmoothZoom = true;
            view.ZoomAt(cursor, 1.2, allowAnimation: true);
            Assert.Equal(1, view.Zoom, 8);
            view.AdvanceZoomAnimation(.5);
            Assert.InRange(view.Zoom, 1.01, 1.19999);
            Assert.Equal(150d, (cursor.X - view.PanX) / view.Zoom, 8);
            Assert.Equal(140d, (cursor.Y - view.PanY) / view.Zoom, 8);
            view.ZoomAt(cursor, 1.2, allowAnimation: true);
            view.AdvanceZoomAnimation(1);
            Assert.Equal(1.44, view.Zoom, 8);
            Assert.Equal(150d, (cursor.X - view.PanX) / view.Zoom, 8);

            view.ZoomAt(cursor, 1.2, allowAnimation: true);
            view.SetActualSize(cursor);
            view.AdvanceZoomAnimation(1);
            Assert.Equal(1d, view.Zoom);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void LocalPreferenceIsOffByDefaultAndRoundTrips()
    {
        var dir = Directory.CreateTempSubdirectory("gmpdt-zoom-");
        var path = Path.Combine(dir.FullName, "smooth-zoom.txt");
        try
        {
            Assert.False(EditorOptInPreference.Load(path));
            EditorOptInPreference.Save(path, true);
            Assert.True(EditorOptInPreference.Load(path));
            EditorOptInPreference.Save(path, false);
            Assert.False(EditorOptInPreference.Load(path));
        }
        finally { File.Delete(path); dir.Delete(); }
    }
}
