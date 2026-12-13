// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class HsvColorPickerTests
{
    [AvaloniaFact]
    public void GrayKeepsHueAndAlphaAndExternalChangesAreSilent()
    {
        var picker = new HsvColorPicker();
        var window = new Window { Content = picker, Width = 160, Height = 160 };
        window.Show();
        try
        {
            int count = 0;
            picker.ColorChanged += (_, _) => { count++; picker.Color = picker.Color; };
            picker.Color = Colors.Blue;
            picker.Color = Color.FromArgb(96, 64, 64, 64);
            Assert.Equal(0, count);
            window.MouseDown(new Point(80, 80), MouseButton.Left);
            window.MouseMove(new Point(140, 20), RawInputModifiers.LeftMouseButton);
            window.MouseUp(new Point(140, 20), MouseButton.Left);
            Assert.Equal(Color.FromArgb(96, 0, 0, 255), picker.Color);
            Assert.Equal(2, count);
            window.MouseMove(new Point(80, 80));
            Assert.Equal(2, count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HueDragKeepsSaturationAndValueInsideSquareAndGapsIgnorePresses()
    {
        var picker = new HsvColorPicker { Color = Color.FromRgb(160, 80, 80) };
        var window = new Window { Content = picker, Width = 160, Height = 160 };
        window.Show();
        try
        {
            window.MouseDown(new Point(80, 30), MouseButton.Left);
            window.MouseUp(new Point(80, 30), MouseButton.Left);
            Assert.Equal(Color.FromRgb(160, 80, 80), picker.Color);
            window.MouseDown(new Point(151, 80), MouseButton.Left);
            window.MouseMove(new Point(60, 80), RawInputModifiers.LeftMouseButton);
            window.MouseUp(new Point(60, 80), MouseButton.Left);
            Assert.Equal(Color.FromRgb(80, 160, 160), picker.Color);
        }
        finally { window.Close(); }
    }
}
