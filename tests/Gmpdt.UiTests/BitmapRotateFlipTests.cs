// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BitmapRotateFlipTests
{
    [Theory]
    [InlineData(0, "012345")]
    [InlineData(1, "304152")]
    [InlineData(2, "543210")]
    [InlineData(3, "251403")]
    [InlineData(4, "210543")]
    [InlineData(5, "031425")]
    [InlineData(6, "345012")]
    [InlineData(7, "524130")]
    public void RotateFlipPermutesStraightArgbWithoutDiscardingHiddenRgb(int transform, string order)
    {
        using var image = Px.Make(3, 2);
        int[] source = [0x00112233, 0x01020304, 0x0a0a0a0a, -1, -2, -3];
        Px.Set(image, source);
        image.RotateFlip((RotateFlipType)transform);

        Assert.Equal(transform % 2 == 0 ? (3, 2) : (2, 3), (image.Width, image.Height));
        Assert.Equal(order.Select(index => source[index - '0']), Px.Get(image));
    }

    [Fact]
    public void OddSizedRotateAndInverseCoverPartialStrips()
    {
        using var image = Px.Make(65, 37);
        int[] source = Enumerable.Range(0, image.Width * image.Height)
            .Select(index => (index << 24) | index).ToArray();
        Px.Set(image, source);
        image.RotateFlip(RotateFlipType.Rotate90FlipNone);
        var rotated = Px.Get(image);
        for (int y = 0; y < 37; y++)
            for (int x = 0; x < 65; x++)
                Assert.Equal(source[y * 65 + x], rotated[x * 37 + 36 - y]);
        image.RotateFlip(RotateFlipType.Rotate270FlipNone);
        Assert.Equal(source, Px.Get(image));
    }
}
