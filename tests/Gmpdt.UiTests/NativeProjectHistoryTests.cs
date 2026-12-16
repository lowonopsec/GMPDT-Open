// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class NativeProjectHistoryTests
{
    [Fact]
    public void HistoryBudgetCountsDistinctSelectionsOnceAlongsideLayerMasks()
    {
        using var doc = new Document(3, 2, false);
        byte[] first = [0, 0, 0, 0, 255, 0];
        byte[] shared = [0, 0, 0, 255, 0, 0];
        byte[] last = [0, 0, 255, 0, 0, 0];
        doc.Active.RasterMask = shared;
        doc.Commit("Layer mask", pixels: false);
        foreach (var mask in new[] { first, shared, shared, last })
        {
            doc.Mask = mask;
            doc.Commit("Select", pixels: false, selectionOnly: true);
        }

        // Scale down the 1 GiB budget to one frozen image and two distinct masks.
        const int pixels = 3 * 2;
        Assert.Equal(3, doc.OldestRetainedHistoryIndex((4 + 2) * pixels));
        Assert.Equal(0, doc.OldestRetainedHistoryIndex((4 + 3) * pixels));
        Assert.Equal(doc.Hist.Count - 2, doc.OldestRetainedHistoryIndex(1));
    }

    [Fact]
    public void SelectionOnlyUndoStaysCleanAndNewEditReplacesRedo()
    {
        using var doc = new Document(3, 2, false);
        doc.Active.Bmp.SetPixel(0, 0, Color.Red);
        doc.Commit("左目");
        doc.Mask = [0, 128, 255, 0, 0, 0];
        doc.Commit("Select", pixels: false, selectionOnly: true);
        doc.AddLayer();
        doc.Undo();
        using var opened = Reopen(doc);
        Assert.False(opened.Dirty);
        Assert.Equal(doc.Mask, opened.Mask);
        Assert.Equal(doc.Hist.Select(s => s.Name), opened.Hist.Select(s => s.Name));
        opened.Undo();
        Assert.False(opened.Dirty);
        Assert.Null(opened.Mask);
        Assert.Equal(Color.Red.ToArgb(), opened.Active.Bmp.GetPixel(0, 0).ToArgb());
        opened.Undo();
        Assert.True(opened.Dirty);
        Assert.Equal(0, opened.Active.Bmp.GetPixel(0, 0).A);
        opened.Redo();
        opened.Redo();
        Assert.False(opened.Dirty);
        opened.Redo();
        Assert.Equal(2, opened.Layers.Count);
        Assert.True(opened.Dirty);
        opened.Undo();
        opened.Active.Bmp.SetPixel(2, 1, Color.Blue);
        opened.Commit("Branch");
        opened.Redo();
        Assert.Single(opened.Layers);
        Assert.True(opened.Dirty);
        Assert.Equal("Branch", opened.Hist[^1].Name);
        opened.Undo();
        Assert.False(opened.Dirty);
    }

    [Fact]
    public void InactiveLayerResourcesAndInkSurviveReopenResizeAndSecondSave()
    {
        using var doc = new Document(4, 2, false);
        doc.Active.Bmp.SetPixel(1, 0, Color.FromArgb(120, 90, 40, 100));
        doc.Active.Ink = CompactInkRaster.FromProjection(doc.Active.Bmp, 8, 0x5a2864);
        doc.Active.RasterMask = [0, 111, 255, 0, 128, 11, 3, 1];
        doc.Active.RasterMaskEnabled = false;
        doc.Active.Settings = new LayerSettings(AlphaLock: true, FolderId: "f", FolderName: "Ink");
        doc.Commit("Ink", preserveLayerAlpha: false);
        doc.AddLayer();
        doc.Active.Name = "Lines";
        doc.Active.Blend = BlendMode.Screen;
        doc.Active.Opacity = 0.6f;
        doc.Active.Bmp.SetPixel(3, 1, Color.Yellow);
        doc.Commit("Lines");
        doc.Cur = 0;
        doc.CanvasSize(6, 4, 0, 0);
        using var first = Reopen(doc);
        first.Undo();
        Assert.Equal(4, first.W);
        Assert.Equal(2, first.Layers.Count);
        Assert.Equal("Lines", first.Active.Name);
        Assert.Equal(BlendMode.Screen, first.Active.Blend);
        Assert.Equal(0.6f, first.Active.Opacity);
        Assert.Equal(Color.Yellow.ToArgb(), first.Active.Bmp.GetPixel(3, 1).ToArgb());
        Assert.Equal(120, first.Layers[0].Ink.CoverageAt(1));
        Assert.Equal(111, first.Layers[0].RasterMask[1]);
        Assert.False(first.Layers[0].RasterMaskEnabled);
        Assert.True(first.Layers[0].Settings.AlphaLock);
        first.Cur = 0;
        using var second = Reopen(first);
        Assert.Equal(0, second.Cur);
        long identity = second.Active.EditIdentity;
        var mask = second.Active.RasterMask;
        var ink = second.Active.Ink;
        second.Undo();
        Assert.Equal(identity, second.Layers[0].EditIdentity);
        Assert.Same(mask, second.Layers[0].RasterMask);
        Assert.Same(ink, second.Layers[0].Ink);
        second.Redo();
        second.Redo();
        Assert.Equal(6, second.W);
        Assert.Equal(4, second.H);
    }

    [Fact]
    public void OnlyRetainedStepsAreWrittenAndSharedPixelsAreNotDuplicated()
    {
        using var doc = new Document(256, 256, true);
        for (int i = 0; i < 70; ++i)
        {
            doc.Active.Opacity = (i + 1) / 100f;
            doc.Commit("Opacity " + i, pixels: false);
        }
        using var history = new MemoryStream();
        NativeProjectHistory.Write(doc, history);
        Assert.True(history.Length < 32 * 1024);
        using var opened = Reopen(doc);
        Assert.Equal(60, opened.Hist.Count);
        opened.Goto(0);
        Assert.Equal("Opacity 10", opened.Hist[0].Name);
        Assert.Equal(0.11f, opened.Active.Opacity);
        Assert.Same(opened.Hist[^1].Ls[0].Img, opened.Active.Frozen);
    }

    [Fact]
    public void BadHistoryDoesNotReplaceOrDisposePrimaryStack()
    {
        using var doc = new Document(2, 3, true);
        doc.Active.Bmp.SetPixel(0, 0, Color.Blue);
        doc.Commit("Blue");
        using var output = new MemoryStream();
        NativeProjectHistory.Write(doc, output);
        var bytes = output.ToArray();
        var badCount = bytes.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(badCount.AsSpan(4), int.MaxValue);
        var badHash = bytes.ToArray();
        badHash[^1] ^= 1;
        using var primary = new Document(2, 3, true);
        var baseline = primary.Hist[0];
        foreach (var bad in new[] { bytes[..^1], bytes[..12], badCount, badHash, bytes.Append((byte)1).ToArray() })
        {
            using var input = new MemoryStream(bad);
            Assert.Throws<InvalidDataException>(() => NativeProjectHistory.ReadInto(primary, input));
            Assert.Same(baseline, Assert.Single(primary.Hist));
            Assert.Equal(Color.White.ToArgb(), primary.Active.Frozen.GetPixel(0, 0).ToArgb());
            Assert.False(primary.Dirty);
        }
    }

    private static Document Reopen(Document document)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ora");
        try
        {
            using var history = new MemoryStream();
            NativeProjectHistory.Write(document, history);
            Ora.Save(document, path);
            var primary = Ora.Load(path);
            history.Position = 0;
            try { NativeProjectHistory.ReadInto(primary, history); return primary; }
            catch { primary.Dispose(); throw; }
        }
        finally { File.Delete(path); }
    }
}
