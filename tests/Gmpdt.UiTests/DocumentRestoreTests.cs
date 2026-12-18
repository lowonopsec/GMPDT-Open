// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class DocumentRestoreTests
{
    [Fact]
    public void StrokeRecyclesOnlyRetiredStorageAndPreservesFrozenPixelsAndRedo()
    {
        using var doc = new Document(64, 32, false) { HistoryBitmapBudget = 64 * 32 * 4 };
        var retired = doc.Active.Frozen;
        var storage = retired.GetHbitmap();
        void Paint(int x, Color color)
        {
            doc.Active.Bmp.SetPixel(x, 5, color);
            doc.Touch(new Rectangle(x, 5, 1, 1));
            doc.Commit("Brush", brushRegionsTracked: true);
        }
        Paint(3, Color.Red);
        var previous = doc.Active.Frozen;
        Paint(60, Color.Blue);
        Assert.Equal(2, doc.Hist.Count);
        Assert.Equal(0, retired.Width);
        Assert.NotSame(retired, doc.Active.Frozen);
        Assert.Equal(storage, doc.Active.Frozen.GetHbitmap());
        Assert.Equal(Px.Get(doc.Active.Bmp), Px.Get(doc.Active.Frozen));
        Assert.Equal(0, previous.GetPixel(60, 5).A);
        doc.Undo();
        Assert.Equal(Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(3, 5).ToArgb());
        Assert.Equal(0, doc.Active.Bmp.GetPixel(60, 5).A);
        doc.Redo();
        Assert.Equal(Color.Blue.ToArgb(), doc.Active.Bmp.GetPixel(60, 5).ToArgb());
        doc.Undo();
        Paint(12, Color.Green);
        Assert.Equal(0, doc.Active.Frozen.GetPixel(60, 5).A);
        Assert.Equal(Color.Green.ToArgb(), doc.Active.Frozen.GetPixel(12, 5).ToArgb());
    }

    [Fact]
    public void SharedSnapshotStorageRemainsImmutableAtTheBudgetLimit()
    {
        using var doc = new Document(64, 32, true) { HistoryBitmapBudget = 64 * 32 * 4 };
        var shared = doc.Active.Frozen;
        doc.Commit("Rename", pixels: false);
        doc.Active.Bmp.SetPixel(2, 3, Color.Red);
        doc.Touch(new Rectangle(2, 3, 1, 1));
        doc.Commit("Brush", brushRegionsTracked: true);
        Assert.Same(shared, doc.Hist[0].Ls[0].Img);
        Assert.Equal(Color.White.ToArgb(), shared.GetPixel(2, 3).ToArgb());
        doc.Undo();
        Assert.Equal(Color.White.ToArgb(), doc.Active.Bmp.GetPixel(2, 3).ToArgb());
    }

    [Fact]
    public void HistoryRepairsChangedPixelsAcrossLayersIncludingUncommittedPreviews()
    {
        using var doc = new Document(256, 192, true);
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(108, 85, Color.Red);
        doc.Commit("Stroke");
        doc.Layers[0].Bmp.SetPixel(87, 100, Color.Green);
        doc.InvalidateComposite();
        var cache = doc.Composite();
        long revision = doc.DisplayRevision;
        doc.AcknowledgeDisplayRevision(revision);
        doc.Undo();
        Assert.Equal(Rectangle.FromLTRB(87, 85, 109, 101), doc.DisplayRegionSince(revision));
        Assert.Same(cache, doc.Composite());
        Assert.Equal(Color.White.ToArgb(), cache.GetPixel(87, 100).ToArgb());
        Assert.Equal(Color.White.ToArgb(), cache.GetPixel(108, 85).ToArgb());
        revision = doc.DisplayRevision;
        doc.AcknowledgeDisplayRevision(revision);
        doc.Redo();
        Assert.Equal(new Rectangle(108, 85, 1, 1), doc.DisplayRegionSince(revision));
        Assert.Same(cache, doc.Composite());
        Assert.Equal(Color.Red.ToArgb(), cache.GetPixel(108, 85).ToArgb());
    }

    [Fact]
    public void HistoryWithOpacityAndPixelChangeStillRebuildsOutsideTheStroke()
    {
        using var doc = new Document(256, 192, true);
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(0, 0, Color.Black);
        doc.Commit("Base");
        doc.Active.Opacity = .2f;
        doc.Active.Bmp.SetPixel(100, 80, Color.Red);
        doc.Commit("Fade");
        long revision = doc.DisplayRevision;
        doc.Undo();
        Assert.Null(doc.DisplayRegionSince(revision));
        Assert.Equal(Color.Black.ToArgb(), doc.Composite().GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void FailedRestoreKeepsTheLiveStackCursorAndUncommittedPixels()
    {
        using var doc = new Document(17, 11, false);
        doc.AddLayer();
        doc.Cur = 0;
        doc.Active.Bmp.SetPixel(4, 6, Color.Red);
        doc.Commit("Paint");
        var layers = doc.Layers;
        int cursor = doc.HI, frameCount = doc.Timelapse.Count, changes = 0;
        doc.Changed += () => changes++;
        // Simulate failure preparing a later layer, after preparing the first.
        var target = doc.Hist[cursor - 1].Ls[1];
        var original = target.Img;
        var unavailable = Px.Make(17, 11);
        unavailable.Dispose();
        target.Img = unavailable;
        try { Assert.Throws<ArgumentException>(doc.Undo); }
        finally { target.Img = original; }

        Assert.Equal(cursor, doc.HI);
        Assert.Same(layers, doc.Layers);
        Assert.Equal(Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(4, 6).ToArgb());
        Assert.Equal(17, doc.Layers[1].Bmp.Width);
        Assert.Equal(frameCount, doc.Timelapse.Count);
        Assert.Equal(0, changes);
        doc.Undo();
        Assert.Equal(cursor - 1, doc.HI);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ReusesOnlyLiveStorageAndRestoresEveryBitIncludingUncommittedPreviews()
    {
        using var doc = new Document(19, 7, false);
        int[] before = Enumerable.Range(0, 19 * 7).Select(i => ((i % 3) << 24) | (i + 1)).ToArray();
        int[] after = (int[])before.Clone();
        after[^1] = unchecked((int)0x80eecdae);
        Px.Set(doc.Active.Bmp, before);
        doc.Commit("Low alpha");
        Px.Set(doc.Active.Bmp, after);
        doc.Commit("Bottom row");
        var old = doc.Active.Bmp;
        // GMPDT's Skia-backed Bitmap.GetHbitmap exposes the native pixel pointer.
        var allocation = old.GetHbitmap();
        doc.Undo();
        Assert.Equal(0, old.Width);
        Assert.Equal(allocation, doc.Active.Bmp.GetHbitmap());
        Assert.NotSame(doc.Active.Frozen, doc.Active.Bmp);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        doc.Redo();
        Assert.Equal(after, Px.Get(doc.Active.Bmp));
        doc.Active.Name = "Rename";
        doc.Commit("Rename", pixels: false);
        doc.Active.Bmp.SetPixel(1, 2, Color.Green); // not marked dirty
        doc.Undo();
        Assert.Equal(after, Px.Get(doc.Active.Bmp));
        doc.Undo();
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        doc.Redo();
        Assert.Equal(after, Px.Get(doc.Active.Bmp));
    }

    [Fact]
    public void DeepMetadataHistoryAndRedoPruningKeepOnlyLiveSnapshots()
    {
        using var doc = new Document(7, 3, false);
        doc.Timelapse.Recording = false;
        for (int i = 1; i < 200; i++) doc.Layers.Add(new Layer(7, 3, $"Ink {i}"));
        doc.Commit("Stack", pixels: false);
        var shared = doc.Layers[199].Frozen;
        var evicted = doc.Active.Frozen;
        doc.Active.Bmp.SetPixel(1, 0, Color.Red);
        doc.Commit("Red");
        for (int i = 0; i < 2000; i++)
        {
            doc.Active.Name = $"Name {i}";
            doc.Commit("Rename", pixels: false);
        }
        Assert.Equal(60, doc.Hist.Count);
        Assert.Equal(0, evicted.Width);
        Assert.Equal(7, shared.Width);
        doc.Active.Bmp.SetPixel(1, 0, Color.Blue);
        doc.Commit("Blue");
        var discarded = doc.Active.Frozen;
        doc.Undo();
        Assert.Equal("Name 1999", doc.Active.Name);
        Assert.Equal(Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(1, 0).ToArgb());
        doc.Active.Opacity = .5f;
        doc.Commit("Branch", pixels: false);
        Assert.Equal(0, discarded.Width);
        Assert.Same(shared, doc.Layers[199].Frozen);
        Assert.Equal(7, shared.Width);
        doc.Goto(0);
        Assert.Equal("Name 1941", doc.Active.Name);
        Assert.Equal(Color.Red.ToArgb(), doc.Active.Bmp.GetPixel(1, 0).ToArgb());
    }
}
