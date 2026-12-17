// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SelectionMorphologyTests
{
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 7, 2)]
    [InlineData(13, 1, 3)]
    [InlineData(3, 4, 400)]
    [InlineData(9, 9, 4)]
    [InlineData(31, 21, 1)]
    [InlineData(39, 35, 5)]
    public void ExpandAndContractMatchZeroPaddedExtrema(int width, int height, int radius)
    {
        var random = new Random(45);
        foreach (bool expand in new[] { true, false })
        for (int pattern = 0; pattern < 6; pattern++)
        {
            byte[] input = new byte[width * height];
            if (pattern == 1) input[0] = 103;
            if (pattern == 2) input[^1] = 87;
            if (pattern == 3) Array.Fill(input, (byte)255);
            if (pattern == 4) random.NextBytes(input);
            if (pattern == 5)
                for (int y = height / 4; y <= 3 * height / 4; y++)
                for (int x = width / 4; x <= 3 * width / 4; x++)
                    input[y * width + x] = (byte)random.Next(1, 256);

            var original = (byte[])input.Clone();
            byte[] actual = SelectionMask.Morph(input, width, height, radius, expand);
            var expected = new byte[input.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!expand && (x < radius || y < radius || x + radius >= width || y + radius >= height))
                    continue;
                byte best = expand ? (byte)0 : (byte)255;
                for (int j = Math.Max(0, y - radius); j <= Math.Min(height - 1, y + radius); j++)
                for (int i = Math.Max(0, x - radius); i <= Math.Min(width - 1, x + radius); i++)
                {
                    byte sample = original[j * width + i];
                    best = expand ? Math.Max(best, sample) : Math.Min(best, sample);
                }
                expected[y * width + x] = best;
            }
            Assert.NotSame(input, actual);
            Assert.Equal(original, input);
            Assert.Equal(expected, actual);
        }
    }
}
