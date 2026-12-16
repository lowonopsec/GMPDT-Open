// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ClippedCompositeRegionTests
{
    [Fact]
    public void SmallClippedDabDoesNotAllocateCanvasSizedMaskOrReplaceCachedBitmap()
    {
        using var doc = new Document(1024, 768, true);
        var shade = new Layer(doc.W, doc.H, "Shade") { RasterMask = new byte[doc.W * doc.H] };
        shade.Settings = new LayerSettings(Clipped: true);
        Array.Fill(shade.RasterMask, (byte)255);
        doc.Layers.Add(shade);
        doc.Cur = 1;
        var cache = doc.Composite();
        var dab = new Rectangle(880, 702, 16, 16);
        doc.Touch(dab);
        _ = doc.Composite(); // Warm the regional path.
        shade.Bmp.SetPixel(885, 710, Color.Red);
        doc.Touch(dab);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var result = doc.Composite();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(cache, result);
        // Native Skia pixel storage is separate. This guards managed staging masks.
        Assert.InRange(allocated, 0L, 256 * 1024L);
        Assert.Equal(Color.Red.ToArgb(), result.GetPixel(885, 710).ToArgb());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClippedShadingReusesCompositeAndPreservesPendingCanvasDamage(bool nested)
    {
        using var doc = new Document(47, 31, true);
        var outer = new LayerFolderAncestor("scene", "Scene") { Appearance = new(.8f, BlendMode.Multiply) };
        var inner = new LayerFolderAncestor("ink", "Ink", outer) { Appearance = new(.75f) };
        var basis = new Layer(doc.W, doc.H, "Flats");
        if (nested) basis.Settings = basis.Settings.WithFolder(inner);
        var shade = new Layer(doc.W, doc.H, "Shade") { Blend = BlendMode.Multiply, Opacity = .8f };
        shade.Settings = basis.Settings with { Clipped = true };
        doc.Layers.Add(basis);
        doc.Layers.Add(shade);
        doc.Cur = 2;
        int count = doc.W * doc.H;
        basis.RasterMask = Enumerable.Range(0, count).Select(i => (byte)(i * 17)).ToArray();
        shade.RasterMask = Enumerable.Range(0, count).Select(i => (byte)(i * 7)).ToArray();
        Px.Set(basis.Bmp, Enumerable.Repeat(Color.FromArgb(210, 220, 190, 85).ToArgb(), count).ToArray());
        doc.Commit("Flats");

        var cache = doc.Composite();
        var original = Px.Get(cache);
        long revision = doc.DisplayRevision;
        doc.AcknowledgeDisplayRevision(revision);
        var bounds = new Rectangle(40, 26, 7, 5);
        for (int y = bounds.Y; y < bounds.Bottom; ++y)
            for (int x = bounds.X; x < bounds.Right; ++x)
                shade.Bmp.SetPixel(x, y, Color.DarkBlue);
        doc.Touch(bounds);
        Assert.Same(cache, doc.Composite()); // A navigator read precedes the canvas upload.
        Assert.Equal(bounds, doc.DisplayRegionSince(revision));
        Assert.NotEqual(original, Px.Get(cache));
        using var expected = Document.Compose(doc.Layers, doc.W, doc.H);
        Assert.Equal(Px.Get(expected), Px.Get(cache));
        doc.Commit("Shade", brushRegionsTracked: true);
        Assert.Equal(bounds, doc.DisplayRegionSince(revision));
        doc.AcknowledgeDisplayRevision(doc.DisplayRevision);
        Assert.Null(doc.DisplayRegionSince(doc.DisplayRevision));
        doc.Undo();
        Assert.Equal(original, Px.Get(doc.Composite()));
        doc.Redo();
        Assert.Equal(Px.Get(expected), Px.Get(doc.Composite()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangesToBasisRespectClippedCoverageAndOffOriginMasks(bool stencil)
    {
        using var doc = new Document(19, 17, false);
        var control = new Layer(doc.W, doc.H, "Coverage") { Opacity = .75f };
        control.Settings = new LayerSettings(Clipped: true)
            { ClippedCoverage = stencil ? ClippedCoverage.Stencil : ClippedCoverage.Mask };
        control.RasterMask = new byte[doc.W * doc.H];
        control.RasterMask[13 * doc.W + 12] = 180;
        control.Bmp.SetPixel(12, 13, Color.FromArgb(100, Color.White));
        doc.Layers.Add(control);
        var cache = doc.Composite();
        long revision = doc.DisplayRevision;
        doc.Active.Bmp.SetPixel(12, 13, Color.Crimson);
        doc.Touch(new Rectangle(12, 13, 1, 1));
        doc.Active.Bmp.SetPixel(10, 11, Color.Blue);
        doc.Touch(new Rectangle(10, 11, 1, 1));
        Assert.Equal(new Rectangle(10, 11, 3, 3), doc.DisplayRegionSince(revision));
        Assert.Same(cache, doc.Composite());
        using var expected = Document.Compose(doc.Layers, doc.W, doc.H);
        Assert.Equal(Px.Get(expected), Px.Get(cache));
        Assert.InRange(cache.GetPixel(12, 13).A, 1, 254);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(12, 13).A);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LiveEffectsAndAdjustmentsKeepFullRefresh(bool adjustment)
    {
        using var doc = new Document(17, 13, true);
        var shade = new Layer(doc.W, doc.H, "Shade");
        var effect = new LiveAdjustment("Invert Colors", Array.Empty<double>());
        shade.Settings = new LayerSettings(Clipped: true, Adjustment: adjustment ? effect : null,
            LayerEffect: adjustment ? null : effect);
        doc.Layers.Add(shade);
        var before = doc.Composite();
        long revision = doc.DisplayRevision;
        doc.Active.Bmp.SetPixel(2, 3, Color.Red);
        doc.Touch(new Rectangle(2, 3, 1, 1));
        Assert.Null(doc.DisplayRegionSince(revision));
        Assert.NotSame(before, doc.Composite());
        using var expected = Document.Compose(doc.Layers, doc.W, doc.H);
        Assert.Equal(Px.Get(expected), Px.Get(doc.Composite()));
    }
}
