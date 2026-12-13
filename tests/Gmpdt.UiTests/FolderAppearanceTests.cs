// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FolderAppearanceTests
{
    private static Layer Add(Document d, Color color, LayerFolderAncestor? folder = null)
    {
        var layer = new Layer(d.W, d.H, "Member " + d.Layers.Count);
        d.Layers.Add(layer);
        layer.Settings = new LayerSettings().WithFolder(folder);
        layer.Bmp.SetPixel(0, 0, color);
        return layer;
    }

    [Fact]
    public void OverlapFadesOnceAndMergeDownDoesNotBakeTheParentTwice()
    {
        using var d = new Document(2, 2);
        var folder = new LayerFolderAncestor("ink", "Ink") { Appearance = new(.5f) };
        Add(d, Color.Red, folder);
        Add(d, Color.Blue, folder);
        d.Cur = 1;
        d.Commit("Before merge", false);
        var before = d.Composite().GetPixel(0, 0);
        Assert.InRange((int)before.A, 127, 128);
        Assert.Equal(0, before.R);
        Assert.Equal(255, before.B);
        d.MergeDown();
        Assert.Single(d.Layers);
        Assert.Equal(255, d.Active.Bmp.GetPixel(0, 0).A);
        Assert.Equal(before.ToArgb(), d.Composite().GetPixel(0, 0).ToArgb());
        d.Undo();
        Assert.Equal(before.ToArgb(), d.Composite().GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void PassThroughVersusIsolatedNormalChangesChildMultiplyBackdrop()
    {
        using var d = new Document(2, 2);
        Add(d, Color.Red);
        var folder = new LayerFolderAncestor("ink", "Ink");
        var ink = Add(d, Color.Blue, folder);
        ink.Blend = BlendMode.Multiply;
        Assert.Equal(Color.Black.ToArgb(), d.Composite().GetPixel(0, 0).ToArgb());
        ink.Settings = ink.Settings.WithFolderAppearance(folder, new());
        d.Commit("Isolate", false);
        Assert.Equal(Color.Blue.ToArgb(), d.Composite().GetPixel(0, 0).ToArgb());
    }

    [Fact]
    public void ClippingAndMaskInsideFolderRetainCoverageAfterRefresh()
    {
        using var d = new Document(2, 2);
        var folder = new LayerFolderAncestor("ink", "Ink") { Appearance = new(.5f) };
        var basis = Add(d, Color.Red, folder);
        basis.RasterMask = new byte[] { 128, 0, 0, 0 };
        var clip = Add(d, Color.Blue, folder);
        clip.Settings = clip.Settings with { Clipped = true };
        var before = d.Composite().GetPixel(0, 0);
        Assert.InRange((int)before.A, 63, 65);
        Assert.Equal(255, before.B);
        clip.Bmp.SetPixel(0, 0, Color.Lime);
        d.InvalidateComposite(new Rectangle(0, 0, 1, 1));
        Assert.Equal(255, d.Composite().GetPixel(0, 0).G);
    }

    [Fact]
    public void SplitFolderDoesNotReorderIntermediateArtwork()
    {
        using var d = new Document(2, 2);
        var f = new LayerFolderAncestor("ink", "Ink") { Appearance = new(.5f) };
        Add(d, Color.Red, f);
        Add(d, Color.Lime);
        Add(d, Color.Blue, f);
        var color = d.Composite().GetPixel(0, 0);
        Assert.Equal(0, color.R);
        Assert.InRange((int)color.G, 127, 128);
        Assert.InRange((int)color.B, 127, 128);
    }

    [Fact]
    public void NestedMultiplyRoundTripsAppearanceAndStandardStack()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-isolated-");
        try
        {
            using var d = new Document(2, 2);
            Add(d, Color.Red);
            var outer = new LayerFolderAncestor("scene", "Scene") { Appearance = new(.5f, BlendMode.Multiply) };
            var inner = new LayerFolderAncestor("ink", "Ink", outer) { Appearance = new() };
            var layer = Add(d, Color.Blue, inner);
            d.Commit("Before save", false);
            var before = d.Composite().GetPixel(0, 0);
            Assert.InRange((int)before.R, 127, 128);
            Assert.Equal(0, before.B);
            string path = Path.Combine(temp.FullName, "project.ora");
            DocumentIo.Save(d, path);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(layer.Settings, reopened.Layers[1].Settings);
            Assert.Equal(before.ToArgb(), reopened.Composite().GetPixel(0, 0).ToArgb());
            using var archive = ZipFile.OpenRead(path);
            using var stream = archive.GetEntry("stack.xml")!.Open();
            var stack = XDocument.Load(stream).Descendants("stack").Single(n => (string?)n.Attribute("name") == "Scene");
            Assert.Equal("isolate", (string?)stack.Attribute("isolation"));
            Assert.Equal("svg:multiply", (string?)stack.Attribute("composite-op"));
            Assert.Equal("0.5", (string?)stack.Attribute("opacity"));
        }
        finally { temp.Delete(true); }
    }
}
