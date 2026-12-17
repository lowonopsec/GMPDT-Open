// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PackedPixelEffectTests
{
    [Fact]
    public void MorphologyIncludesTheFirstRowAndColumn()
    {
        int[] source = [-1, 0, 0, 0, 0, 0, 0, 0, 0];
        var effect = Fx.Effects.Single(e => e.Name == "Morphology");
        Assert.Equal(new[] { -1, -1, 0, -1, -1, 0, 0, 0, 0 }, effect.Run(source, 3, 3, [1, 100]));
    }

    [Theory]
    [InlineData(1, 1, 20)]
    [InlineData(1, 71, 4)]
    [InlineData(38, 1, 3)]
    [InlineData(3, 4, 20)]
    [InlineData(11, 17, 1)]
    [InlineData(21, 26, 3)]
    [InlineData(43, 44, 20)]
    public void MorphologyMatchesClippedSquareOracle(int w, int h, int radius)
    {
        var effect = Fx.Effects.Single(e => e.Name == "Morphology");
        var rng = new Random(205);
        var pixels = Enumerable.Range(0, w * h)
            .Select(i => unchecked((int)rng.NextInt64(1L << 32)) & (i % 3 == 0 ? 0x00ffffff : -1))
            .ToArray();
        var before = (int[])pixels.Clone();
        foreach (int amount in new[] { -100, -37, 0, 60, 100 })
        {
            var actual = effect.Run(pixels, w, h, [radius, amount]);
            var expected = new int[pixels.Length];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int extreme = 0;
                for (int sh = 0; sh < 32; sh += 8)
                {
                    int best = amount > 0 ? 0 : 255;
                    for (int j = Math.Max(y - radius, 0); j <= Math.Min(y + radius, h - 1); j++)
                    for (int i = Math.Max(x - radius, 0); i <= Math.Min(x + radius, w - 1); i++)
                    {
                        int channel = (before[j * w + i] >> sh) & 255;
                        best = amount > 0 ? Math.Max(best, channel) : Math.Min(best, channel);
                    }
                    extreme |= best << sh;
                }
                int p = y * w + x;
                expected[p] = ScalarLerp(before[p], extreme, (Math.Abs(amount) * 255 + 50) / 100);
            }
            Assert.NotSame(pixels, actual);
            Assert.Equal(before, pixels);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void PackedLerpIsExactForEveryChannelPairAndByteWeight()
    {
        // Each lane covers all triples in a different order to detect cross-lane carries.
        for (int i = 0; i < 256; i++)
        for (int j = 0; j < 256; j++)
        {
            int a = unchecked(i * 0x01010101) ^ 0x015bf812;
            int b = unchecked(j * 0x01010101) ^ 0x72f76300;
            for (int t = 0; t < 256; t++)
            {
                int expected = ScalarLerp(a, b, t);
                int actual = Px.Lerp(a, b, t);
                if (expected != actual)
                    Assert.Fail($"Lerp({a:X8}, {b:X8}, {t}) returned {actual:X8}, expected {expected:X8}.");
            }
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    [InlineData(1024)]
    public void LerpPreservesExtrapolation(int t)
    {
        const int a = unchecked((int)0xF321A002), b = 0x12F700D8;
        Assert.Equal(ScalarLerp(a, b, t), Px.Lerp(a, b, t));
    }

    private static int ScalarLerp(int a, int b, int t)
    {
        int result = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            int ca = (a >> shift) & 255, cb = (b >> shift) & 255;
            result |= ((ca * (255 - t) + cb * t) / 255) << shift;
        }
        return result;
    }
}
