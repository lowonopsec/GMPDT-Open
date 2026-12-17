// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushLabSurfaceCopyTests
{
    [AvaloniaFact]
    public void LiveSampleReplacesPreviousInkAndCopiesStraightAlpha()
    {
        const int width = 231, height = 119;
        using var sample = new BrushLabSurface(width, height, interactive: false);
        var preset = new BrushPreset("Soft preview");
        sample.Configure(preset, default, 42, 65);
        int[] large = sample.ReadPixels();
        sample.Configure(preset, default, 8, 65);
        int[] current = sample.ReadPixels();
        Assert.Contains(current, p => (p >>> 24) is > 0 and < 255);
        Assert.True(large.Count(p => (p >>> 24) != 0) > current.Count(p => (p >>> 24) != 0));

        var field = typeof(BrushLabSurface).GetField("surface", BindingFlags.Instance | BindingFlags.NonPublic);
        var display = Assert.IsType<WriteableBitmap>(field!.GetValue(sample));
        using var frame = display.Lock();
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
            Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes), pixels, y * width, width);
        Assert.Equal(current, pixels);
    }
}
