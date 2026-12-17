// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CanvasStatusLayoutTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NarrowCanvasSelectionAndNoticesLeaveRoomForActionHint(bool compact)
    {
        var editor = new MainWindow { Width = 840, Height = 620 };
        editor.FindControl<Menu>("EditorMenu").Classes.Set("compactChrome", compact);
        editor.FindControl<Border>("EditorActionBar").Classes.Set("compactChrome", compact);
        editor.Show();
        try
        {
            Render();
            editor.FindControl<DocumentView>("View").Focus();
            editor.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            var selection = editor.FindControl<TextBlock>("StatusSelection");
            var hint = editor.FindControl<TextBlock>("StatusLeft");
            const string message = "Drag a Bézier handle. Enter applies, Esc cancels.";
            hint.Text = message;
            var psd = editor.FindControl<Button>("PsdImportNotice");
            var announcement = editor.FindControl<Button>("ProjectNoticeBadge");
            psd.IsVisible = announcement.IsVisible = true;
            Render();

            Assert.Contains("px² bounds", selection.Text);
            Assert.True(selection.Bounds.Width >= 40, $"Selection width: {selection.Bounds.Width}");
            Assert.True(hint.Bounds.Width >= 40, $"Action hint width: {hint.Bounds.Width}");
            Assert.Equal(selection.Text, ToolTip.GetTip(selection));
            Assert.Equal(message, ToolTip.GetTip(hint));
            Assert.True(hint.TranslatePoint(new Point(hint.Bounds.Width, 0), editor)!.Value.X <=
                psd.TranslatePoint(new Point(), editor)!.Value.X);
            Assert.True(announcement.TranslatePoint(new Point(announcement.Bounds.Width, 0), editor)!.Value.X <
                editor.FindControl<TextBlock>("StatusSize").TranslatePoint(new Point(), editor)!.Value.X);

            var narrowSelectionWidth = selection.Bounds.Width;
            editor.Width = 1390;
            Render();
            Assert.True(selection.Bounds.Width > narrowSelectionWidth);

            editor.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
            Render();
            Assert.Equal("", selection.Text);
            Assert.Equal(0, selection.Bounds.Width);

            void Render()
            {
                Dispatcher.UIThread.RunJobs();
                editor.CaptureRenderedFrame()?.Dispose();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally { editor.Close(); }
    }
}
