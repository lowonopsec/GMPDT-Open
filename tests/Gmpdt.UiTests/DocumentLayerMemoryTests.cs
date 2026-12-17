// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DocumentLayerMemoryTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void DeleteLayerPreservesSurvivingEditableLayerAndSharesItsFrozenPixels(int kind, bool removeBottom)
    {
        using var doc = new Document(24, 16, false);
        doc.AddLayer();
        int survivor = removeBottom ? 1 : 0;
        var layer = doc.Layers[survivor];
        var settings = kind switch
        {
            0 => new LayerSettings(Text: new TextLayerData("Ink", 4, 5, "Arial", 6, 0, 0, -1, true, 0, 0, 0, 0, false)),
            1 => new LayerSettings(Shape: new ShapeLayerData(1, -1, 0, 2, 0, 0, true, false, 2, 2, 10, 10,
                [2, 2, 12, 2, 2, 12, 12, 12, 2, 2, 10, 10])),
            2 => new LayerSettings { ComicPanels = new ComicPanelLayout(1, [new ComicPanelBounds(2, 2, 10, 9)]) },
            _ => new LayerSettings { VectorInk = VectorInkLayerData.Empty }
        };
        layer.Settings = settings;
        doc.Cur = 1 - survivor;
        doc.Commit("Fixture", pixels: false);
        var frozen = layer.Frozen;
        int before = doc.HI;

        doc.DeleteLayer();

        Assert.Equal(before + 1, doc.HI);
        Assert.Equal("Delete Layer", doc.Hist[doc.HI].Name);
        Assert.Same(layer, Assert.Single(doc.Layers));
        Assert.Same(settings, doc.Active.Settings);
        Assert.Same(frozen, doc.Active.Frozen);
        Assert.Same(frozen, doc.Hist[doc.HI].Ls[0].Img);
        doc.Undo();
        Assert.Equal(2, doc.Layers.Count);
        Assert.Same(settings, doc.Layers[survivor].Settings);
        doc.Redo();
        Assert.Same(settings, Assert.Single(doc.Layers).Settings);
        Assert.Same(frozen, doc.Active.Frozen);
    }

    [Fact]
    public void AlphaLockedCommitRetainsHiddenRgbAndUndoPixelsAcrossRows()
    {
        using var doc = new Document(3, 2, false);
        int[] original = [0x00112233, 0x7f224466, -1, 0x02123456, -2, 0x01020304];
        int[] painted = [-1, 0x00abcdef, 0x42667788, 0x03224488, 0, 0x55113377];
        Px.Set(doc.Active.Bmp, original);
        doc.Active.Settings = new LayerSettings(AlphaLock: true);
        doc.Commit("Base", preserveLayerAlpha: false);

        Px.Set(doc.Active.Bmp, painted);
        doc.Commit("Locked");

        var expected = original.Zip(painted, Px.WithOriginalAlpha).ToArray();
        Assert.Equal(expected, Px.Get(doc.Active.Bmp));
        doc.Undo();
        Assert.Equal(original, Px.Get(doc.Active.Bmp));
        doc.Redo();
        Assert.Equal(expected, Px.Get(doc.Active.Bmp));
    }

    [Fact]
    public void MaskedCopyPreservesSourceAndExactAlphaRounding()
    {
        using var doc = new Document(3, 2, false);
        var layer = doc.Active;
        int[] source = [-1, 0x00112233, 0x7f224466, 0x01123456, -2, 0x01020304];
        Px.Set(layer.Bmp, source);
        layer.RasterMask = [0, 127, 255, 128, 126, 127];
        using var masked = layer.CopyMaskedPixels();
        Assert.Equal(source.Zip(layer.RasterMask, Layer.MultiplyMaskAlpha).ToArray(), Px.Get(masked));
        Assert.Equal(source, Px.Get(layer.Bmp));
    }

    [Fact]
    public void CommitAndMaskedCopyDoNotAllocateCanvasSizedManagedScratch()
    {
        const int side = 512;
        using var doc = new Document(side, side, false);
        doc.Timelapse.Recording = false;
        doc.Active.Settings = new LayerSettings(AlphaLock: true);
        doc.Active.RasterMask = new byte[side * side];
        long start = GC.GetAllocatedBytesForCurrentThread();
        doc.Commit("Locked");
        using var copy = doc.Active.CopyMaskedPixels();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        // The snapshot and result bitmap are native; no full managed ARGB buffer is needed.
        Assert.True(allocated < side * side * sizeof(int), $"Allocated {allocated:N0} bytes.");
    }
}
