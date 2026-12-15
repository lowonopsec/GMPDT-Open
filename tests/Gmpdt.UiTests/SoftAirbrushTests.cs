// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class SoftAirbrushTests
{
    private static BrushPreset Builtin => BrushPreset.Builtins.Single(p => p.Name == "Soft Airbrush");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Overlap_Deepens_The_Same_Held_Stroke_Above_The_Old_Cap(bool antialias)
    {
        using var bitmap = Px.Make(208, 130);
        using var before = Px.Make(208, 130);
        var legacy = Builtin with { Advanced = null, DefaultSpacing = 0 };
        BrushPresetRaster Create(SD.Bitmap b, BrushPreset brush) =>
            new(b, b.Width, b.Height, brush, SD.Color.Black, SD.Color.Gray,
                78, 6, .5, antialias);
        var air = Create(bitmap, Builtin);
        var old = Create(before, legacy);
        var a = new SD.PointF(43.5f, 65.5f);
        var b = new SD.PointF(164.5f, 65.5f);
        int Center(SD.Bitmap layer) => layer.GetPixel(104, 65).A;
        air.Add(a); air.Add(b); old.Add(a); old.Add(b);
        int first = Center(bitmap), previous = Center(before);
        Assert.InRange(first, 20, 135);
        for (int pass = 0; pass < 6; pass++)
        {
            var end = pass % 2 == 0 ? a : b;
            air.Add(end);
            old.Add(end);
        }
        Assert.Equal(previous, Center(before));
        Assert.InRange(Center(bitmap), first + 35, 255);
        Assert.InRange(bitmap.GetPixel(104, 85).A, 1, Center(bitmap) - 1);
        Assert.Equal(0, bitmap.GetPixel(104, 107).A);
    }

    [Fact]
    public void Airbrush_Uses_Deposit_Rate_And_Respects_A_Feathered_Selection()
    {
        using var light = Px.Make(180, 100);
        using var strong = Px.Make(180, 100);
        using var masked = Px.Make(180, 100);
        var mask = Enumerable.Repeat((byte)72, 180 * 100).ToArray();
        for (int i = 0; i < 180; i++) mask[51 * 180 + i] = 0;
        BrushPresetRaster Create(SD.Bitmap image, double opacity, BrushPresetRaster.AutomationOptions? options = null) =>
            new(image, image.Width, image.Height, Builtin, SD.Color.Black, SD.Color.Gray, 50, 6, opacity, true, automation: options);
        var low = Create(light, .15);
        var normal = Create(strong, 1);
        var selected = Create(masked, 1, new(12, mask, false, false));
        foreach (var raster in new[] { low, normal, selected })
        {
            raster.Add(new SD.PointF(32.5f, 50.5f));
            raster.Add(new SD.PointF(146.5f, 50.5f));
            raster.Add(new SD.PointF(32.5f, 50.5f));
        }
        int lowAlpha = light.GetPixel(90, 50).A;
        int highAlpha = strong.GetPixel(90, 50).A;
        Assert.InRange(lowAlpha, 1, highAlpha - 1);
        Assert.InRange(masked.GetPixel(90, 50).A, 1, 72);
        Assert.Equal(0, masked.GetPixel(90, 51).A);
    }
}
