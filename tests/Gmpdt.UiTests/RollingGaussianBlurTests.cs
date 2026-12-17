// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class RollingGaussianBlurTests
{
    [Theory]
    [InlineData(1, 1, 6)]
    [InlineData(1, 257, 3)]
    [InlineData(257, 1, 6)]
    [InlineData(3, 4, 60)]
    [InlineData(15, 128, 1)]
    [InlineData(32, 47, 6)]
    [InlineData(129, 255, 60)]
    [InlineData(327, 251, 13)]
    public void RollingPassesMatchLegacyWithMixedAlphaAndClampedEdges(int width, int height, int radius)
    {
        var random = new Random(959);
        var pixels = new int[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = unchecked((int)random.NextInt64(1L << 32));
            if (i % 5 == 0) pixels[i] &= 0x00ffffff;
            if (i % 7 == 0) pixels[i] |= unchecked((int)0xff000000);
        }
        var copy = (int[])pixels.Clone();
        var actual = Fx.RollingGaussianBlur(pixels, width, height, radius, TestContext.Current.CancellationToken);
        Assert.Equal(Fx.LegacyBlurCpu(copy, width, height, radius), actual);
        Assert.Equal(copy, pixels);
        Assert.NotSame(pixels, actual);
    }

    [Fact]
    public void TransparentPixelsLoseHiddenRgbAndCancellationLeavesSourceUntouched()
    {
        int[] pixels = { 0x00112233, 0x00445566 };
        Assert.Equal(new int[2], Fx.RollingGaussianBlur(pixels, 2, 1, 1, TestContext.Current.CancellationToken));
        var cancelled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => Fx.RollingGaussianBlur(pixels, 2, 1, 1, cancelled));
        Assert.Equal(new[] { 0x00112233, 0x00445566 }, pixels);
    }
}
