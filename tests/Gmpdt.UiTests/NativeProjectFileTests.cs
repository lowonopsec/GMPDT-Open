// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class NativeProjectFileTests
{
    [AvaloniaFact]
    public async Task ReopenedProjectKeepsUndoRedoAndExportsTheOriginalTimelapse()
    {
        using var scratch = new Scratch();
        string path = scratch.File("Drawing.GMPDT");
        string gif = scratch.File("Timelapse.gif");
        byte[][] footage;
        int originalIndex;
        using (var source = new Document(32, 24, false))
        {
            Paint(source, Color.Red, "Red");
            Paint(source, Color.Blue, "Blue");
            source.Timelapse.Recording = false;
            source.Undo();
            originalIndex = source.HI;
            footage = source.Timelapse.Snapshot();
            Assert.True(footage.Length >= 3);
            DocumentIo.Save(source, path);
        }

        Assert.True(DocumentIo.CanOpen(path));
        Assert.True(DocumentIo.CanSave(".gmpdt"));
        Assert.Contains("*.gmpdt", DocumentIo.OpenPatterns.Split(';'));
        Assert.DoesNotContain(MainWindow.ExportTypes(CodecPluginRegistry.Default),
            filter => filter.Patterns?.Contains("*.gmpdt") == true);

        var window = new MainWindow();
        window.Show();
        try
        {
            await window.IntakeStartupFilesAsync(new[] { path });
            var reopened = window.FindControl<DocumentView>("View")!.Document;
            Assert.Equal(path, reopened.FilePath);
            Assert.False(reopened.Dirty);
            Assert.Equal(originalIndex, reopened.HI);
            Assert.False(window.TimelapseRecording);
            Assert.Equal(footage.Length, window.TimelapseFrameCount);
            for (int i = 0; i < footage.Length; i++)
                Assert.Equal(footage[i], reopened.Timelapse.Snapshot()[i]);
            Assert.Equal(Color.Red.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());
            reopened.Undo();
            Assert.Equal(0, reopened.Active.Bmp.GetPixel(1, 1).A);
            reopened.Redo();
            reopened.Redo();
            Assert.Equal(Color.Blue.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());

            Assert.True(await window.ExportTimelapseAsync(12, false, gif));
            using var imported = new AnimationTimeline();
            Assert.Equal(footage.Length, AnimationTimeline.ImportGif(gif, imported));
        }
        finally
        {
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
        }
    }

    [Fact]
    public void ResumeRecordingAfterReopenAndSaveItAgain()
    {
        using var scratch = new Scratch();
        string path = scratch.File("Two sessions.gmpdt");
        using (var doc = new Document(8, 8, true))
        {
            Paint(doc, Color.Red, "First session");
            doc.Timelapse.Recording = false;
            DocumentIo.Save(doc, path);
        }

        using (var doc = DocumentIo.Open(path))
        {
            Assert.Equal(2, doc.Timelapse.Count);
            Assert.False(doc.Dirty);
            doc.Timelapse.Recording = true;
            Assert.True(doc.Dirty);
            Paint(doc, Color.Blue, "Second session");
            DocumentIo.Save(doc, path);
            Assert.False(doc.Dirty);
        }

        using var reopened = DocumentIo.Open(path);
        Assert.Equal(3, reopened.Timelapse.Count);
        Assert.True(reopened.Timelapse.Recording);
        Assert.Equal(Color.Blue.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());
        reopened.Undo();
        Assert.Equal(Color.Red.ToArgb(), reopened.Active.Bmp.GetPixel(1, 1).ToArgb());
    }

    [Fact]
    public void CurrentLayerAndSharedUndoPixelsPreserveExactStraightAlpha()
    {
        using var scratch = new Scratch();
        string path = scratch.File("Low alpha.gmpdt");
        using var doc = new Document(3, 1, false);
        int[] pixels = [0x0112ABF0, 0x00896321, 0x10345321];
        Px.Set(doc.Active.Bmp, pixels);
        doc.Commit("Faint ink");
        doc.Active.Name = "Renamed";
        doc.Commit("Rename", pixels: false);
        DocumentIo.Save(doc, path);

        using var reopened = DocumentIo.Open(path);
        Assert.Equal(pixels, Px.Get(reopened.Active.Bmp));
        reopened.Undo();
        Assert.Equal(pixels, Px.Get(reopened.Active.Bmp));
    }

    [Fact]
    public void WrongVersionAndDuplicateMetadataAreRejected()
    {
        using var scratch = new Scratch();
        string wrong = scratch.File("Wrong.gmpdt");
        string duplicate = scratch.File("Duplicate.gmpdt");
        using var doc = new Document(6, 6, true);
        DocumentIo.Save(doc, wrong);
        File.Copy(wrong, duplicate);
        using (var archive = ZipFile.Open(wrong, ZipArchiveMode.Update))
        {
            archive.GetEntry("gmpdt/project-version")!.Delete();
            using var output = archive.CreateEntry("gmpdt/project-version").Open();
            output.Write("2\n"u8);
        }
        using (var archive = ZipFile.Open(duplicate, ZipArchiveMode.Update))
        {
            using var output = archive.CreateEntry("gmpdt/project-version").Open();
            output.Write("1\n"u8);
        }
        Assert.Contains("version", Assert.Throws<InvalidDataException>(() => DocumentIo.Open(wrong)).Message);
        Assert.Contains("duplicate", Assert.Throws<InvalidDataException>(() => DocumentIo.Open(duplicate)).Message);
    }

    [Fact]
    public void OpenRasterKeepsFootageButDoesNotWriteNativeHistory()
    {
        using var scratch = new Scratch();
        string ora = scratch.File("Exchange.ora"), native = scratch.File("Converted.gmpdt");
        using (var doc = new Document(8, 8, true))
        {
            Paint(doc, Color.Red, "Red");
            doc.Timelapse.Recording = false;
            DocumentIo.Save(doc, ora);
        }
        using (var archive = ZipFile.OpenRead(ora))
            Assert.Null(archive.GetEntry("gmpdt/history.bin"));

        using var reopened = DocumentIo.Open(ora);
        Assert.Single(reopened.Hist);
        Assert.Equal(2, reopened.Timelapse.Count);
        Paint(reopened, Color.Blue, "Blue");
        DocumentIo.Save(reopened, native);
        using var converted = DocumentIo.Open(native);
        Assert.Equal(2, converted.Hist.Count);
        Assert.Equal(2, converted.Timelapse.Count);
        converted.Undo();
        Assert.Equal(Color.Red.ToArgb(), converted.Active.Bmp.GetPixel(1, 1).ToArgb());
    }

    [Theory]
    [InlineData(".gmpdt")]
    [InlineData(".ora")]
    public void LayerNamesRoundTripWhitespaceAndLiteralXmlCharacters(string extension)
    {
        using var scratch = new Scratch();
        using var doc = new Document(8, 8, true);
        const string name = "Ink & highlights\t<1>\r\n翼 🌙";
        doc.Active.Name = name;
        doc.Commit("Rename", pixels: false);
        string path = scratch.File("named" + extension);
        DocumentIo.Save(doc, path);
        using var saved = DocumentIo.Open(path);
        Assert.Equal(name, saved.Active.Name);
    }

    [Theory]
    [InlineData(".gmpdt")]
    [InlineData(".ora")]
    public void UnwritableLayerNameCannotReplaceLastReadableProject(string extension)
    {
        using var scratch = new Scratch();
        using var doc = new Document(8, 8, true);
        string path = scratch.File("work" + extension);
        Paint(doc, Color.Red, "Red");
        DocumentIo.Save(doc, path);
        var previous = File.ReadAllBytes(path);
        doc.Active.Name = "Pasted\u000btext";
        doc.Commit("Rename", pixels: false);
        Assert.Throws<InvalidDataException>(() => DocumentIo.Save(doc, path));
        Assert.True(doc.Dirty);
        Assert.Equal(previous, File.ReadAllBytes(path));
        using var saved = DocumentIo.Open(path);
        Assert.Equal(Color.Red.ToArgb(), saved.Active.Bmp.GetPixel(1, 1).ToArgb());
    }

    static void Paint(Document doc, Color color, string label)
    {
        doc.Active.Bmp.SetPixel(1, 1, color);
        doc.Touch();
        doc.Commit(label, keepText: true);
    }

    sealed class Scratch : IDisposable
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-project-test-");
        public string File(string name) => Path.Combine(directory.FullName, name);
        public void Dispose() => directory.Delete(recursive: true);
    }
}
