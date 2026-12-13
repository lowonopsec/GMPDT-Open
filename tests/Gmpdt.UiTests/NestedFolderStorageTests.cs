// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class NestedFolderStorageTests
{
    [Fact]
    public void OraRoundTripPreservesAncestryAndPixelsWithoutChangingFlatFolders()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-folder-");
        try
        {
            using var doc = new Document(2, 2);
            var outer = new LayerFolderAncestor("scene", "Scene");
            var inner = new LayerFolderAncestor("person", "Person", outer);
            var paper = new Layer(Px.Make(2, 2), "Paper");
            var ink = new Layer(Px.Make(2, 2), "Ink");
            doc.Layers.Add(paper);
            doc.Layers.Add(ink);
            paper.Settings = new LayerSettings(FolderId: "flat", FolderName: "Flat");
            ink.Settings = new LayerSettings(FolderId: "ink", FolderName: "Ink") { FolderParent = inner };
            ink.Bmp.SetPixel(1, 1, System.Drawing.Color.Red);
            var path = Path.Combine(temp.FullName, "project.ora");
            doc.Commit("Folder fixture", false);
            DocumentIo.Save(doc, path);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "Paper", "Ink" }, reopened.Layers.Select(layer => layer.Name));
            Assert.Equal(paper.Settings, reopened.Layers[0].Settings);
            Assert.Equal(ink.Settings, reopened.Layers[1].Settings);
            Assert.Equal(ink.Bmp.GetPixel(1, 1), reopened.Layers[1].Bmp.GetPixel(1, 1));
            Assert.DoesNotContain("FolderParent", JsonSerializer.Serialize(paper.Settings));
            var psd = Path.Combine(temp.FullName, "project.psd");
            Assert.Contains("nested layer groups", Assert.Throws<System.InvalidOperationException>(() =>
                DocumentIo.Save(doc, psd)).Message);
            Assert.False(File.Exists(psd));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void BadParentsDoNotOverwriteAnExistingProjectAndLoadAsFlatFolder()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-folder-");
        try
        {
            using var doc = new Document(2, 2);
            var l = new Layer(Px.Make(2, 2), "Ink");
            doc.Layers.Add(l);
            l.Settings = new LayerSettings(FolderId: "ink", FolderName: "Ink");
            string path = Path.Combine(temp.FullName, "project.ora");
            doc.Commit("Folder fixture", false);
            DocumentIo.Save(doc, path);
            byte[] existing = File.ReadAllBytes(path);
            l.Settings = l.Settings with { FolderParent = new LayerFolderAncestor("ink", "Repeated id") };
            Assert.Throws<InvalidDataException>(() => DocumentIo.Save(doc, path));
            Assert.Equal(existing, File.ReadAllBytes(path));

            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = archive.GetEntry("stack.xml")!;
                XDocument xml;
                using (var stream = entry.Open()) xml = XDocument.Load(stream);
                entry.Delete();
                XNamespace ns = "urn:paintclone:openraster";
                xml.Descendants("layer").Single().SetAttributeValue(ns + "settings",
                    System.Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(l.Settings)));
                using var output = archive.CreateEntry("stack.xml").Open();
                xml.Save(output);
            }
            using var reopened = DocumentIo.Open(path);
            Assert.Equal("ink", reopened.Layers.Single().Settings.FolderId);
            Assert.Null(reopened.Layers.Single().Settings.FolderParent);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void FolderDepthIsBounded()
    {
        var flat = new LayerSettings(FolderId: "leaf", FolderName: "Leaf");
        LayerFolderAncestor chain = null!;
        for (int i = 1; i <= 7; i++) chain = new LayerFolderAncestor(i.ToString(), "Group", chain);
        Assert.True((flat with { FolderParent = chain }).ValidFolderAncestry());
        Assert.False((flat with { FolderParent = new LayerFolderAncestor("extra", "Extra", chain) }).ValidFolderAncestry());
    }
}
