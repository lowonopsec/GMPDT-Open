// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class IdleSelectionTimerTests
{
    [AvaloniaFact]
    public void AntsSleepWhenIdleAndResumeOnMarqueeLassoSelectionAndReattach()
    {
        using var doc = new Document(32, 32, true);
        var view = new DocumentView { Document = doc };
        var timer = (DispatcherTimer)typeof(DocumentView).GetField("antTimer",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
        var window = new Window { Content = view, Width = 220, Height = 200 };
        void Check(bool expected)
        {
            using var frame = window.CaptureRenderedFrame();
            Assert.Equal(expected, timer.IsEnabled);
        }

        window.Show();
        try
        {
            Check(false);
            view.SelectionPreview = (new Rect(1, 1, 0, 5), false);
            Check(false);
            view.SelectionPreview = (new Rect(1, 1, 7, 5), true);
            Check(true);
            view.SelectionPreview = null;
            Check(false);
            view.SelectionPolygon = new[] { new SD.PointF(1, 1), new SD.PointF(7, 5) };
            Check(true);
            view.SelectionPolygon = null;
            Check(false);
            doc.SelectAll();
            view.Refresh();
            Check(true);
            window.Content = null;
            Assert.False(timer.IsEnabled);
            window.Content = view;
            Check(true);
            doc.SetSelection(null, SelMode.Replace);
            view.Refresh();
            Check(false);
            doc.SelectAll();
            view.Refresh();
            Check(true);
            view.Document = null;
            Check(false);
        }
        finally
        {
            window.Close();
            view.DisposeSurface();
        }
        Assert.False(timer.IsEnabled);
    }
}
