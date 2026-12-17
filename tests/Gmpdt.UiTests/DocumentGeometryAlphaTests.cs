// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DocumentGeometryAlphaTests
{
    [Theory]
    [InlineData("horizontal", 4, 3, 4, 3, 3, 0)]
    [InlineData("vertical",   4, 3, 4, 3, 0, 2)]
    [InlineData("180",        4, 3, 4, 3, 3, 2)]
    [InlineData("90",         3, 3, 3, 3, 2, 0)]
    [InlineData("270",        3, 3, 3, 3, 0, 2)]
    [InlineData("90",         4, 3, 3, 4, 2, 0)]
    public void ImageGeometryMovesActiveAndInactiveLockedCoverageAndMask(
        string transform, int w, int h, int newW, int newH, int x, int y)
    {
        foreach (int depth in new[] { 0, 1, 8 })
        {
            using var doc = new Document(w, h, false);
            doc.AddLayer();
            int alpha = depth == 1 ? 255 : 132;
            foreach (var layer in doc.Layers)
            {
                layer.Settings = new LayerSettings(AlphaLock: true);
                layer.Bmp.SetPixel(0, 0, System.Drawing.Color.FromArgb(alpha, 255, 0, 0));
                layer.RasterMask = new byte[w * h];
                layer.RasterMask[0] = 173;
                if (depth != 0) layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, depth, 0xFF0000);
            }
            doc.TouchAll();
            doc.Commit("Fixture", preserveLayerAlpha: false);

            void Check(int width, int height, int at)
            {
                Assert.Equal((width, height), (doc.W, doc.H));
                Assert.Equal(1, doc.Cur);
                Assert.Equal(2, doc.Layers.Count);
                foreach (var layer in doc.Layers)
                {
                    Assert.True(layer.Settings.AlphaLock);
                    Assert.Equal(depth, layer.Ink?.Depth ?? 0);
                    var coverage = new int[width * height];
                    coverage[at] = alpha;
                    Assert.Equal(coverage, Px.Get(layer.Bmp).Select(p => p >>> 24));
                    var mask = new byte[width * height];
                    mask[at] = 173;
                    Assert.Equal(mask, layer.RasterMask);
                }
            }

            if (transform is "horizontal" or "vertical") doc.FlipImage(transform == "horizontal");
            else doc.Rotate(int.Parse(transform));
            Check(newW, newH, x + y * newW);
            doc.Undo();
            Check(w, h, 0);
            doc.Redo();
            Check(newW, newH, x + y * newW);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CropRemovesHolesFromLockedLayerButPreservesAllSelectedBytes(int offset)
    {
        int width = 3 + offset;
        using var doc = new Document(width, 2, false);
        int[] pixels = [0x00112233, -1, 0x01020304, -2, -3, -4];
        doc.Mask = new byte[width * 2];
        var source = new int[width * 2];
        for (int i = 0; i < pixels.Length; i++)
        {
            int at = offset + i % 3 + (i / 3) * width;
            doc.Mask[at] = (byte)(i == 1 ? 0 : i == 2 ? 1 : 255);
            source[at] = pixels[i];
        }
        doc.Active.Settings = new LayerSettings(AlphaLock: true);
        Px.Set(doc.Active.Bmp, source);
        doc.Commit("Fixture", preserveLayerAlpha: false);

        Assert.True(doc.CropToSelection());
        Assert.Equal((3, 2), (doc.W, doc.H));
        Assert.Null(doc.Mask);
        pixels[1] = 0;
        Assert.Equal(pixels, Px.Get(doc.Active.Bmp));
        doc.Undo();
        Assert.NotNull(doc.Mask);
        Assert.Equal(source, Px.Get(doc.Active.Bmp));
        doc.Redo();
        Assert.True(doc.Active.Settings.AlphaLock);
        Assert.Equal(pixels, Px.Get(doc.Active.Bmp));
    }
}
