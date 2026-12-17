// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BrushSweepTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparseStrokeUsesTaperLengthRatherThanTheWholePointerSegment(bool pressure)
    {
        using var bitmap = Px.Make(512, 64);
        var preset = new BrushPreset("Both tapers", Taper: .9f, Advanced: new(EndTaper: .95f, EndTaperLength: 2));
        var brush = new BrushPresetRaster(bitmap, 512, 64, preset, SD.Color.Black, SD.Color.White,
            20, 100, 1, true, pressure: pressure ? PenPressureSettings.Default : default);
        brush.Add(new(20.5f, 32.5f));
        brush.Add(new(490.5f, 32.5f));
        Assert.Equal(0, bitmap.GetPixel(22, 38).A);
        Assert.Equal(255, bitmap.GetPixel(255, 40).A);
        brush.Finish();
        Assert.Equal(0, bitmap.GetPixel(22, 38).A);
        Assert.Equal(255, bitmap.GetPixel(255, 40).A);
        Assert.Equal(0, bitmap.GetPixel(488, 38).A);
    }

    [Theory]
    [InlineData(.25f, .75f, 316.75f, 228.1f)]
    [InlineData(333.75f, -13f, -32.25f, 231.5f)]
    [InlineData(302.25f, 92.5f, 10f, 65.25f)]
    [InlineData(54.5f, 241.25f, 77.25f, -10f)]
    public void SweptDiagonalMatchesFullCapsuleWithFeatheredSelection(float ax, float ay, float bx, float by)
    {
        const int width = 317, height = 229;
        using var bitmap = Px.Make(width, height);
        var mask = new byte[width * height];
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(i % 256);
        var selection = new SelectedStroke(bitmap, mask);
        var brush = new BrushPresetRaster(bitmap, width, height, new BrushPreset("Round"),
            SD.Color.Black, SD.Color.White, 8, 100, 1, true, deferredSelection: selection);
        brush.Add(new(ax, ay));
        brush.Add(new(bx, by));
        brush.Finish();
        Assert.True(selection.Finish(_ => { }));

        // Full reference raster, independent of the row bounds or the captured tiles.
        var pixels = Px.Get(bitmap);
        float dx = bx - ax, dy = by - ay;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float px = x + .5f - ax, py = y + .5f - ay;
            float t = Math.Clamp((px * dx + py * dy) / (dx * dx + dy * dy), 0, 1);
            float u = px - t * dx, v = py - t * dy;
            float distance = MathF.Sqrt(Math.Min(px * px + py * py, u * u + v * v));
            int alpha = (int)(Math.Clamp(4.5f - distance, 0, 1) * 255 + .5f);
            int i = y * width + x;
            int expected = Px.Lerp(0, alpha << 24, mask[i]);
            if (expected != pixels[i]) Assert.Fail($"Pixel ({x}, {y}): expected {expected:X8}, got {pixels[i]:X8}.");
        }
    }

    [Fact]
    public void TaperReplayInvalidatesRemovedEdgeOfSpacedDab()
    {
        using var bitmap = Px.Make(152, 64);
        var preset = new BrushPreset("Spaced taper", DefaultSpacing: 100, Advanced: new(EndTaper: 1, EndTaperLength: 2));
        SD.Rectangle? dirty = null;
        var brush = new BrushPresetRaster(bitmap, 152, 64, preset, SD.Color.Black, SD.Color.White,
            20, 100, 1, true, touch: area => dirty = dirty is { } old ? SD.Rectangle.Union(old, area) : area);
        brush.Add(new(12.5f, 32.5f));
        brush.Add(new(112.5f, 32.5f));
        Assert.Equal(255, bitmap.GetPixel(120, 32).A);

        // The live frame has already been presented. Its edge isn't covered by
        // any final dab, but the display still needs to erase that provisional ink.
        dirty = null;
        brush.Finish();
        Assert.Equal(0, bitmap.GetPixel(120, 32).A);
        Assert.True(dirty?.Contains(120, 32));
    }

    [Fact]
    public void InvalidPointerSampleDoesNotBreakSpacingOrContinuity()
    {
        static int[] Draw(bool includeInvalid)
        {
            using var bitmap = Px.Make(128, 48);
            var brush = new BrushPresetRaster(bitmap, 128, 48, new BrushPreset("Dots", DefaultSpacing: 125),
                SD.Color.Black, SD.Color.White, 8, 100, 1, true);
            brush.Add(new(10.5f, 24.5f));
            if (includeInvalid) brush.Add(new(float.NaN, 24.5f));
            brush.Add(new(110.5f, 24.5f));
            brush.Finish();
            return Px.Get(bitmap);
        }

        Assert.Equal(Draw(false), Draw(true));
    }
}
