// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BucketPerformanceTests
{
    [Fact]
    public void BucketAndNextStrokeKeepTheClippedCompositeAndUndoSeparately()
    {
        using var doc = IllustrationLayers.Create(321, 194, Color.White);
        doc.Cur = 2;
        var cache = doc.Composite();
        long revision = doc.DisplayRevision;
        doc.AcknowledgeDisplayRevision(revision);
        var region = new byte[doc.W * doc.H];
        for (int y = 87; y < 95; y++) region.AsSpan(y * doc.W + 147, 12).Fill(255);
        Assert.True(RasterRegion.Bucket(doc, Color.Coral.ToArgb(), region));
        Assert.Same(cache, doc.Composite());
        Assert.Equal(new Rectangle(147, 87, 12, 8), doc.DisplayRegionSince(revision));
        Assert.Equal(Color.Coral.ToArgb(), cache.GetPixel(150, 90).ToArgb());

        var brush = new BrushPresetRaster(doc.Active.Bmp, doc.W, doc.H, new BrushPreset("Smooth"),
            Color.Blue, Color.Orange, 12, 100, 1, false, touch: doc.Touch);
        brush.Add(new PointF(152, 90));
        doc.Commit("Brush", brushRegionsTracked: true);
        Assert.Same(cache, doc.Composite());
        int painted = cache.GetPixel(152, 90).ToArgb();
        Assert.NotEqual(Color.Coral.ToArgb(), painted);
        doc.Undo();
        Assert.Equal(Color.Coral.ToArgb(), doc.Composite().GetPixel(152, 90).ToArgb());
        doc.Undo();
        Assert.Equal(Color.White.ToArgb(), doc.Composite().GetPixel(152, 90).ToArgb());
        doc.Redo();
        doc.Redo();
        Assert.Equal(painted, doc.Composite().GetPixel(152, 90).ToArgb());
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(.37f)]
    public void NormalBlocksMatchSingleDrawAcrossTransparentOpaqueAndSoftEdges(float opacity)
    {
        const int w = 351, h = 159;
        using var doc = new Document(w, h, false);
        var layer = new Layer(w, h, "Flats") { Opacity = opacity };
        doc.Layers.Add(layer);
        var pixels = new int[w * h];
        var random = new Random(42);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = random.Next() | 0x01000000;
        Px.Set(doc.Layers[0].Bmp, pixels);
        var bounds = new Rectangle(9, 7, 329, 143);
        _ = doc.Composite();
        for (int i = 0; i < pixels.Length; i++)
        {
            if (!bounds.Contains(i % w, i / w)) { pixels[i] = 0; continue; }
            int x = i % w - bounds.X;
            int alpha = x < 64 || x >= 256 ? 255 : x < 128 ? 0 : random.Next(256);
            pixels[i] = (alpha << 24) | random.Next(0x1000000);
        }
        Px.Set(layer.Bmp, pixels);
        doc.Cur = 1;
        doc.Touch(bounds);
        using var expected = Px.Make(w, h);
        using (var g = Graphics.FromImage(expected))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(doc.Layers[0].Bmp, 0, 0);
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            g.DrawImage(layer.Bmp, bounds, bounds.X, bounds.Y, bounds.Width, bounds.Height, GraphicsUnit.Pixel, attrs);
        }
        Assert.Equal(Px.Get(expected), Px.Get(doc.Composite()));
    }
}
