// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class WorkspaceInputRegressionTests
{
    [AvaloniaFact]
    public void Releasing_space_over_a_control_that_handles_keyup_does_not_leave_pan_latched()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Render(window);
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            var button = window.FindControl<Button>("LayerPropertiesAction")!;
            button.AddHandler(InputElement.KeyUpEvent, (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
            Assert.True(button.Focus());
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            view.Focus();
            var history = doc.HI;
            var point = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Render(window);
            Assert.Equal(history + 1, doc.HI);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void Hex_field_preserves_primary_alpha_on_blur_cancel_and_rgb_edit()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Render(window);
            var view = window.FindControl<DocumentView>("View")!;
            var hex = window.FindControl<TextBox>("PrimaryHex")!;
            var picker = window.FindControl<HsvColorPicker>("ColorWheel")!;
            window.SetStudioColor(0x55345678);
            Assert.Equal("#345678", hex.Text);
            Assert.True(hex.Focus());
            Assert.True(view.Focus());
            Assert.Equal(0x55, picker.Color.A);

            Assert.True(hex.Focus());
            hex.Text = "#ff0000";
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal("#345678", hex.Text);
            Assert.Equal(0x55, picker.Color.A);

            Assert.True(hex.Focus());
            hex.Text = "#abcdef";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("#ABCDEF", hex.Text);
            Assert.Equal(Avalonia.Media.Color.FromArgb(0x55, 0xab, 0xcd, 0xef), picker.Color);
        }
        finally { window.Close(); }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }
}
