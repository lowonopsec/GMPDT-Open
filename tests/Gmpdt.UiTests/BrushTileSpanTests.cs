// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BrushTileSpanTests
{
    [Theory]
    [InlineData(0f, 5, 3, true)]
    [InlineData(0f, 1, 1, true)]
    [InlineData(33f, 5, 3, true)]
    [InlineData(-81f, 5, 3, false)]
    public void RotatedMaskRetainsCornersAndInvalidatesExactlyThePaintedRegion(float angle, int w, int h, bool aa)
    {
        const int width = 191, height = 152;
        using var bitmap = Px.Make(width, height);
        byte[] mask = Enumerable.Range(0, w * h).Select(i => (byte)(255 - (i * 53) % 256)).ToArray();
        var tip = new BrushPreset("Mask", Rotation: angle, TipWidth: w, TipHeight: h, Tip: mask);
        SD.Rectangle? dirty = null;
        var brush = new BrushPresetRaster(bitmap, width, height, tip, SD.Color.Black, SD.Color.White,
            128, 100, 1, aa, touch: rect => dirty = rect);
        var at = new SD.PointF(70.25f, 71.875f);
        brush.Add(at);
        brush.Finish();

        var pixels = Px.Get(bitmap);
        float radians = angle * MathF.PI / 180, cs = MathF.Cos(radians), sn = MathF.Sin(radians);
        SD.Rectangle? changed = null;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float u = x + .5f - at.X, v = y + .5f - at.Y;
            float sx = (.5f + (u * cs + v * sn) / 128) * w;
            float sy = (.5f + (-u * sn + v * cs) / 128) * h;
            int expected = sx < 0 || sy < 0 || sx >= w || sy >= h ? 0 :
                aa ? Sample(sx - .5f, sy - .5f) : Fetch((int)sx, (int)sy);
            if ((pixels[y * width + x] >>> 24) != expected) Assert.Fail($"Wrong mask alpha at ({x}, {y})");
            if (expected == 0) continue;
            var pixel = new SD.Rectangle(x, y, 1, 1);
            changed = changed.HasValue ? SD.Rectangle.Union(changed.Value, pixel) : pixel;
        }
        Assert.NotNull(changed);
        Assert.Equal(changed, dirty);

        int Fetch(int x, int y) => x >= 0 && x < w && y >= 0 && y < h ? mask[y * w + x] : 0;
        int Sample(float x, float y)
        {
            int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y);
            float dx = x - left, dy = y - top;
            float Row(int row) => Fetch(left, row) * (1 - dx) + Fetch(left + 1, row) * dx;
            return (int)(Row(top) * (1 - dy) + Row(top + 1) * dy + .5f);
        }
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(.73f, .51f)]
    public void OverlappingDenseSweepsMatchIndividualCapsulesAtEverySample(float presetOpacity, float opacity)
    {
        const int width = 255, height = 197;
        using var bitmap = Px.Make(width, height);
        var preset = new BrushPreset("Ink", Opacity: presetOpacity);
        SD.Rectangle? dirty = null;
        var brush = new BrushPresetRaster(bitmap, width, height, preset, SD.Color.Black, SD.Color.White,
            132, 100, opacity, true, touch: rect => dirty = rect);
        SD.PointF[] points = [new(80.25f, 75), new(89, 71.75f), new(100, 64), new(148, 100), new(215, 94), new(50, 88)];
        var previous = points[0];
        var reference = new int[width * height];
        foreach (var point in points)
        {
            dirty = null;
            brush.Add(point);
            var pixels = Px.Get(bitmap);
            float dx = point.X - previous.X, dy = point.Y - previous.Y, len = dx * dx + dy * dy;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float px = x + .5f - previous.X, py = y + .5f - previous.Y;
                float t = len == 0 ? 1 : Math.Clamp((px * dx + py * dy) / len, 0, 1);
                float u = px - t * dx, v = py - t * dy;
                int alpha = (int)(Math.Clamp(66.5f - MathF.Sqrt(u * u + v * v), 0, 1) * 255 + .5f);
                alpha = (int)((int)(alpha * presetOpacity + .5f) * opacity + .5f);
                int i = y * width + x;
                if (alpha > reference[i])
                {
                    if (dirty?.Contains(x, y) != true) Assert.Fail($"Missing dirty pixel at ({x}, {y})");
                    reference[i] = alpha;
                }
                if (pixels[i] != reference[i] << 24) Assert.Fail($"Wrong pixel at ({x}, {y})");
            }
            previous = point;
        }
    }

    [Theory]
    [InlineData("round")]
    [InlineData("flow")]
    [InlineData("airbrush")]
    [InlineData("outline")]
    [InlineData("layered")]
    [InlineData("wet")]
    public void ReplayedStrokeStartsWithCleanCoverageAndChannels(string mode)
    {
        BrushAdvancedSettings settings = mode switch
        {
            "round" => new(),
            "flow" => new(Flow: .4f),
            "airbrush" => new(Flow: .4f) { Airbrush = true },
            "outline" => new(Outline: .3f),
            "layered" => new(Passes: [new BrushPass(OffsetX: .2f)]),
            "wet" => new() { WetPigment = new() },
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        var preset = new BrushPreset("Replay", Advanced: settings);
        // Correction leaves this straight, equally spaced path intact. The
        // replay must start fresh, not paint over the first deposit.
        var expected = Draw(0);
        Assert.Equal(expected, Draw(90));

        int[] Draw(int correction)
        {
            using var bitmap = Px.Make(257, 191);
            using (var g = SD.Graphics.FromImage(bitmap)) g.Clear(SD.Color.LightGreen);
            var brush = new BrushPresetRaster(bitmap, bitmap.Width, bitmap.Height, preset, SD.Color.Navy,
                SD.Color.Pink, 84, 95, .8, true, pressure: PenPressureSettings.Default, postCorrectionPercent: correction);
            for (int j = 0; j <= 8; j++) brush.Add(new(8 + 30 * j, 14 + 20 * j));
            Assert.True(brush.Modified);
            brush.Finish();
            return Px.Get(bitmap);
        }
    }
}
