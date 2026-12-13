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
            using (var archive = ZipFile.OpenRead(path))
            using (var header = archive.GetEntry("stack.xml")!.Open())
            {
                var xml = XDocument.Load(header);
                Assert.Equal("0.0.4", (string)xml.Root!.Attribute("version"));
                var hierarchy = xml.Root.Element("stack")!.Elements("stack").ToArray();
                Assert.Equal(new[] { "Scene", "Flat" }, hierarchy.Select(g => (string)g.Attribute("name")));
                var people = Assert.Single(hierarchy[0].Elements("stack"));
                Assert.Equal("Person", (string)people.Attribute("name"));
                var inkGroup = Assert.Single(people.Elements("stack"));
                Assert.Equal("Ink", (string)inkGroup.Attribute("name"));
                Assert.All(hierarchy.SelectMany(g => g.DescendantsAndSelf("stack")),
                    group => Assert.Equal("auto", (string)group.Attribute("isolation")));
                Assert.Equal("Ink", (string)Assert.Single(inkGroup.Elements("layer")).Attribute("name"));
            }
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "Paper", "Ink" }, reopened.Layers.Select(layer => layer.Name));
            Assert.Equal(paper.Settings, reopened.Layers[0].Settings);
            Assert.Equal(ink.Settings, reopened.Layers[1].Settings);
            Assert.Equal(ink.Bmp.GetPixel(1, 1), reopened.Layers[1].Bmp.GetPixel(1, 1));
            Assert.DoesNotContain("FolderParent", JsonSerializer.Serialize(paper.Settings));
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
    public void SplitFoldersKeepZOrderAndReopenWithOneNativeFolderId()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-split-folder-");
        try
        {
            using var doc = new Document(1, 1);
            foreach (string label in new[] { "bottom", "middle", "top" })
            {
                var l = new Layer(Px.Make(1, 1), label);
                if (label != "middle")
                    l.Settings = new LayerSettings(FolderId: "s", FolderName: "Split");
                doc.Layers.Add(l);
            }
            doc.Commit("Split folder fixture", false);
            string path = Path.Combine(folder.FullName, "split.ora");
            DocumentIo.Save(doc, path);
            using (var archive = ZipFile.OpenRead(path))
            using (var stream = archive.GetEntry("stack.xml")!.Open())
            {
                var root = XDocument.Load(stream).Root!.Element("stack")!;
                Assert.Equal(new[] { "stack", "layer", "stack" }, root.Elements().Select(e => e.Name.LocalName));
                Assert.Equal(new[] { "top", "middle", "bottom" }, root.Descendants("layer").Select(e => (string)e.Attribute("name")));
            }
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "bottom", "middle", "top" }, reopened.Layers.Select(l => l.Name));
            Assert.Equal(new[] { "s", null, "s" }, reopened.Layers.Select(l => l.Settings.FolderId));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void StandardExternalPassThroughStacksBecomeEditableFolders()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-external-stack-");
        try
        {
            using var doc = new Document(2, 2);
            foreach (string label in new[] { "Backdrop", "Flat", "Ink", "Foreign isolate" })
            {
                var layer = new Layer(Px.Make(2, 2), label);
                doc.Layers.Add(layer);
            }
            doc.Layers[2].Bmp.SetPixel(1, 1, System.Drawing.Color.Cyan);
            doc.Commit("Foreign stack fixture", false);
            string path = Path.Combine(folder.FullName, "foreign.ora");
            DocumentIo.Save(doc, path);
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = archive.GetEntry("stack.xml")!;
                XDocument xml;
                using (var stream = entry.Open()) xml = XDocument.Load(stream);
                entry.Delete();
                var root = xml.Root!.Element("stack")!;
                var layers = root.Elements("layer").ToArray();
                foreach (var layer in layers) layer.Remove();
                root.Add(new XElement("stack", new XAttribute("name", "Isolated"),
                    new XAttribute("isolation", "isolate"), new XAttribute("opacity", "0.25"),
                    new XAttribute("composite-op", "svg:multiply"), layers[0]));
                root.Add(new XElement("stack", new XAttribute("name", "Character"),
                    new XAttribute("isolation", "auto"),
                    new XElement("stack", new XAttribute("name", "Lines"), new XAttribute("isolation", "auto"), layers[1]),
                    layers[2]));
                root.Add(layers[3]);
                using var output = archive.CreateEntry("stack.xml").Open();
                xml.Save(output);
            }
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "Backdrop", "Flat", "Ink", "Foreign isolate" }, reopened.Layers.Select(l => l.Name));
            Assert.Null(reopened.Layers[0].Settings.Folder);
            Assert.Equal(new LayerFolderAppearance(.25f, BlendMode.Multiply), reopened.Layers[3].Settings.FolderAppearance);
            Assert.Equal("Character", reopened.Layers[1].Settings.FolderName);
            Assert.Equal("Lines", reopened.Layers[2].Settings.FolderName);
            Assert.Equal(reopened.Layers[1].Settings.Folder, reopened.Layers[2].Settings.FolderParent);
            Assert.Equal(System.Drawing.Color.Cyan.ToArgb(), reopened.Composite().GetPixel(1, 1).ToArgb());
        }
        finally { folder.Delete(true); }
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
