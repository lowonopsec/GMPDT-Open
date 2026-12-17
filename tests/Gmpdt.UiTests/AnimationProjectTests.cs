// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationProjectTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("gmpdt-animation-tests-");
    private string FilePath(string name) => Path.Combine(temp.FullName, name);
    public void Dispose() => temp.Delete(recursive: true);

    [AvaloniaFact]
    public void ProjectRoundTripPreservesEditableLayersMasksOrderAndTiming()
    {
        using var document = new Document(8, 8, white: true);
        var ink = new Layer(8, 8, "Ink");
        ink.Bmp.SetPixel(1, 1, SD.Color.Red);
        ink.Bmp.SetPixel(2, 2, SD.Color.Lime);
        ink.RasterMask = Enumerable.Repeat((byte)255, 64).ToArray();
        ink.RasterMask[9] = 0;
        document.Layers.Add(ink);
        document.Cur = 1;
        document.Commit("Ink");
        using var timeline = new AnimationTimeline();
        using var blank = Px.Make(8, 8);
        timeline.CaptureCel(document, 135);
        timeline.Add(blank, 260);
        timeline.Duplicate(0);
        timeline.Move(2, -1);
        ink.RasterMaskEnabled = false;
        document.Touch();
        timeline.CaptureCel(document, index: 2);

        string path = FilePath("ink.gmpanim");
        AnimationTimeline.SaveProject(path, timeline);
        Assert.False(timeline.IsModified);

        using var loaded = AnimationTimeline.LoadProject(path);
        Assert.Equal(new[] { 135, 260, 135 }, Enumerable.Range(0, 3).Select(i => loaded[i].Delay));
        Assert.Equal(SD.Color.White.ToArgb(), loaded[0].Image.GetPixel(1, 1).ToArgb());
        Assert.Equal(0, loaded[1].Image.GetPixel(1, 1).A);
        Assert.Equal(SD.Color.Red.ToArgb(), loaded[2].Image.GetPixel(1, 1).ToArgb());
        using var first = loaded.OpenCel(0);
        Assert.Equal(new[] { "Background", "Ink" }, first.Layers.Select(layer => layer.Name));
        Assert.Equal(SD.Color.Red.ToArgb(), first.Active.Bmp.GetPixel(1, 1).ToArgb());
        Assert.Equal(0, first.Active.RasterMask[9]);
        Assert.True(first.Active.RasterMaskEnabled);
        using var last = loaded.OpenCel(2);
        Assert.Equal(0, last.Active.RasterMask[9]);
        Assert.False(last.Active.RasterMaskEnabled);
    }

    [AvaloniaFact]
    public void ProjectRejectsOversizeBeforeDecodeAndCancellationKeepsExistingDestination()
    {
        string path = FilePath("malformed.gmpanim");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                writer.Write("""{"Version":1,"Width":999999,"Height":999999,"Frames":[{"Delay":100,"Layered":false}]}""");
            zip.CreateEntry("frames/001.png");
        }
        Assert.Throws<InvalidDataException>(() => AnimationTimeline.LoadProject(path));
        string destination = FilePath("keep.gmpanim");
        File.WriteAllText(destination, "previous project");
        using var timeline = new AnimationTimeline();
        using var bitmap = Px.Make(4, 4);
        timeline.Add(bitmap);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimationTimeline.SaveProject(destination, timeline, new CancellationToken(canceled: true)));
        Assert.Equal("previous project", File.ReadAllText(destination));
    }

    [Fact]
    public void ReplacingProjectPreservesExistingUnixFileMode()
    {
        if (OperatingSystem.IsWindows()) return;
        string path = FilePath("private.gmpanim");
        using var timeline = new AnimationTimeline();
        using var bitmap = Px.Make(4, 4);
        timeline.Add(bitmap, 110);
        AnimationTimeline.SaveProject(path, timeline);
        const UnixFileMode privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(path, privateMode);

        timeline.Add(bitmap, 180);
        AnimationTimeline.SaveProject(path, timeline);

        Assert.Equal(privateMode, File.GetUnixFileMode(path));
        Assert.False(timeline.IsModified);
        using var reopened = AnimationTimeline.LoadProject(path);
        Assert.Equal(2, reopened.Count);
        Assert.Equal(180, reopened[1].Delay);
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(temp.FullName)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacingAnimatedImagePreservesUnixFileModeAndFrameCount(bool apng)
    {
        if (OperatingSystem.IsWindows()) return;
        string path = FilePath(apng ? "private.png" : "private.gif");
        using var timeline = new AnimationTimeline();
        using var bitmap = Px.Make(4, 4);
        timeline.Add(bitmap, 110);
        void Export()
        {
            if (apng) AnimationTimeline.ExportApng(path, timeline);
            else AnimationTimeline.ExportGif(path, timeline);
        }
        Export();
        const UnixFileMode privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(path, privateMode);
        timeline.Add(bitmap, 180);

        Export();

        Assert.Equal(privateMode, File.GetUnixFileMode(path));
        Assert.True(timeline.IsModified);
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(temp.FullName)));
        using var decoded = new AnimationTimeline();
        Assert.Equal(2, apng ? AnimationTimeline.ImportApng(path, decoded) : AnimationTimeline.ImportGif(path, decoded));
        Assert.Equal(180, decoded[1].Delay);
    }

    [AvaloniaTheory]
    [InlineData("Project", ".gmpanim", "animation project")]
    [InlineData("Gif", ".gif", "GIF")]
    [InlineData("Apng", ".png", "animated PNG")]
    public async System.Threading.Tasks.Task TimelineWritesCheckFinalNameAndRejectStaleConsent(
        string type, string extension, string label)
    {
        var destination = Enum.Parse<MainWindow.AnimationDestination>(type);
        var window = new MainWindow();
        window.Show();
        try
        {
            using var bitmap = Px.Make(8, 8);
            var timeline = window.AnimationFrames;
            timeline.Add(bitmap, 130);
            timeline.Add(bitmap, 250);
            string path = FilePath("existing") + extension;
            string stem = FilePath("existing");
            byte[] previous = "keep existing bytes"u8.ToArray();
            File.WriteAllBytes(path, previous);

            Assert.ThrowsAny<IOException>(() =>
            {
                switch (destination)
                {
                    case MainWindow.AnimationDestination.Project:
                        AnimationTimeline.SaveProject(path, timeline, overwrite: false);
                        break;
                    case MainWindow.AnimationDestination.Gif:
                        AnimationTimeline.ExportGif(path, timeline, overwrite: false);
                        break;
                    case MainWindow.AnimationDestination.Apng:
                        AnimationTimeline.ExportApng(path, timeline, overwrite: false);
                        break;
                }
            });
            Assert.Equal(previous, File.ReadAllBytes(path));
            Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(temp.FullName)));

            var cancelled = window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, stem, destination);
            var prompt = Assert.Single(window.OwnedWindows);
            Assert.Equal($"Replace existing {label}?", prompt.Title);
            Assert.Contains(prompt.GetLogicalDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains(Path.GetFileName(path)) == true);
            Click(prompt, "Cancel");
            Assert.False(await cancelled);
            Assert.True(timeline.IsModified);
            Assert.Equal(previous, File.ReadAllBytes(path));

            var confirmed = window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, stem, destination);
            Click(Assert.Single(window.OwnedWindows), "OK");
            Assert.True(await confirmed);
            Assert.Equal(destination != MainWindow.AnimationDestination.Project, timeline.IsModified);
            byte[] saved = File.ReadAllBytes(path);
            Assert.False(previous.SequenceEqual(saved));
            using var reopened = destination == MainWindow.AnimationDestination.Project
                ? AnimationTimeline.LoadProject(path) : new AnimationTimeline();
            if (destination == MainWindow.AnimationDestination.Gif) AnimationTimeline.ImportGif(path, reopened);
            if (destination == MainWindow.AnimationDestination.Apng) AnimationTimeline.ImportApng(path, reopened);
            Assert.Equal(2, reopened.Count);
            Assert.Equal(130, reopened[0].Delay);

            string newStem = FilePath("new");
            Assert.True(await window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, newStem, destination));
            Assert.True(File.Exists(newStem + extension));
            Assert.False(File.Exists(newStem));

            var stale = window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, stem, destination);
            var stalePrompt = Assert.Single(window.OwnedWindows);
            using var replacement = new AnimationTimeline();
            replacement.Add(bitmap, 300);
            timeline.AdoptProject(replacement);
            Click(stalePrompt, "OK");
            Assert.False(await stale);
            Assert.Equal(saved, File.ReadAllBytes(path));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.AnimationFrames.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("Project", ".gif", "Save animation project", ".GMPANIM")]
    [InlineData("Gif", ".gmpanim", "Export GIF", ".GIF")]
    [InlineData("Apng", ".gmpdt", "Export APNG", ".APNG")]
    public async System.Threading.Tasks.Task TimelineRejectsMismatchedExtensionBeforeOfferingReplacement(
        string type, string wrongExtension, string errorTitle, string validExtension)
    {
        var destination = Enum.Parse<MainWindow.AnimationDestination>(type);
        var window = new MainWindow();
        window.Show();
        try
        {
            using var bitmap = Px.Make(8, 8);
            var timeline = window.AnimationFrames;
            timeline.Add(bitmap, 130);
            timeline.Add(bitmap, 250);
            string path = FilePath("art" + wrongExtension);
            byte[] previous = "original contents"u8.ToArray();
            File.WriteAllBytes(path, previous);
            var writing = window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, path, destination);
            var prompt = Assert.Single(window.OwnedWindows);
            Assert.Equal(errorTitle, prompt.Title);
            Click(prompt, "OK");
            Assert.False(await writing);
            Assert.True(timeline.IsModified);
            Assert.Equal(previous, File.ReadAllBytes(path));

            string valid = FilePath("art" + validExtension);
            Assert.True(await window.WritePickedAnimationAsync(window, timeline, timeline.ProjectGeneration, valid, destination));
            Assert.True(File.Exists(valid));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.AnimationFrames.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task SavingAfterDeletingLastFrameDoesNotConfirmClose()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 8, height = 8 }));
            window.CaptureEditableAnimationFrame(100);
            string path = FilePath("original.gmpanim");
            AnimationTimeline.SaveProject(path, window.AnimationFrames);
            byte[] original = File.ReadAllBytes(path);
            window.AnimationFrames.Remove(0);

            var confirmation = window.ConfirmAnimationTimelineCloseAsync();
            Click(Assert.Single(window.OwnedWindows), "Save");
            Dispatcher.UIThread.RunJobs();
            var error = Assert.Single(window.OwnedWindows);
            Assert.Equal("Save animation project", error.Title);
            Assert.Contains(error.GetLogicalDescendants().OfType<TextBlock>(),
                text => text.Text.Contains("at least one frame"));
            Click(error, "OK");

            Assert.False(await confirmation);
            Assert.True(window.AnimationFrames.IsModified);
            Assert.Equal(original, File.ReadAllBytes(path));

            var discard = window.ConfirmAnimationTimelineCloseAsync();
            Click(Assert.Single(window.OwnedWindows), "Discard");
            Assert.True(await discard);
        }
        finally
        {
            window.AnimationFrames.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TimelineEditsRealCanvasLayersAndOnionSkinDoesNotEnterProjectPixels()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 24, height = 24, name = "Animation" }));
            window.ShowAnimationTimeline();
            var timeline = Assert.Single(window.OwnedWindows);
            var canvas = window.FindControl<DocumentView>("View")!;
            Click(timeline, "New blank frame");
            canvas.Document.Active.Bmp.SetPixel(5, 5, SD.Color.Red);
            canvas.Document.Touch();
            canvas.Document.Commit("First cel ink");
            Click(timeline, "New blank frame");
            var toggle = timeline.GetLogicalDescendants().OfType<CheckBox>().Single();
            toggle.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Assert.NotNull(canvas.RenderOnionSkin);
            Assert.Equal(0, canvas.Document.Composite().GetPixel(5, 5).A);
            Assert.Equal(SD.Color.Red.ToArgb(), window.AnimationFrames[0].Image.GetPixel(5, 5).ToArgb());

            string path = FilePath("from-canvas.gmpanim");
            canvas.Document.Layers.Add(new Layer(24, 24, "New editable layer"));
            canvas.Document.Cur = 1;
            canvas.Document.Active.Bmp.SetPixel(7, 7, SD.Color.Blue);
            canvas.Document.Commit("Second cel ink");
            window.CloseAnimationTimeline(); // syncs the edit without flattening or losing layers
            Assert.Null(canvas.RenderOnionSkin);
            Assert.Equal(SD.Color.Blue.ToArgb(), window.AnimationFrames[1].Image.GetPixel(7, 7).ToArgb());
            AnimationTimeline.SaveProject(path, window.AnimationFrames);
            using var loaded = AnimationTimeline.LoadProject(path);
            using var edited = loaded.OpenCel(1);
            Assert.Equal("New editable layer", edited.Active.Name);
            Assert.Equal(0, edited.Composite().GetPixel(5, 5).A);
            Assert.Equal(SD.Color.Blue.ToArgb(), edited.Composite().GetPixel(7, 7).ToArgb());
        }
        finally
        {
            window.SyncEditedAnimationCel();
            window.AnimationFrames.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AnimatedPngPreservesExactDelaysAndRgbaPixels()
    {
        using var timeline = new AnimationTimeline();
        using var first = Px.Make(2, 1);
        using var second = Px.Make(2, 1);
        first.SetPixel(0, 0, SD.Color.Red);
        second.SetPixel(0, 0, SD.Color.FromArgb(64, 21, 121, 221));
        timeline.Add(first, 135);
        timeline.Add(second, 240);
        string path = FilePath("output.png");
        AnimationTimeline.ExportApng(path, timeline);

        using var file = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[8];
        file.ReadExactly(signature);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, signature.ToArray());
        using var firstPayload = new MemoryStream();
        using var secondPayload = new MemoryStream();
        var delays = new System.Collections.Generic.List<ushort>();
        int sequence = 0;
        bool sawEnd = false;
        Span<byte> header = stackalloc byte[8];
        while (file.Position < file.Length)
        {
            file.ReadExactly(header);
            var bytes = new byte[BinaryPrimitives.ReadInt32BigEndian(header)];
            file.ReadExactly(bytes);
            if (header[4..].SequenceEqual("acTL"u8))
                Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(bytes));
            if (header[4..].SequenceEqual("fcTL"u8))
            {
                Assert.Equal(sequence++, BinaryPrimitives.ReadInt32BigEndian(bytes));
                Assert.Equal(1000, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(22)));
                delays.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(20)));
            }
            if (header[4..].SequenceEqual("IDAT"u8)) firstPayload.Write(bytes);
            if (header[4..].SequenceEqual("fdAT"u8))
            {
                Assert.Equal(sequence++, BinaryPrimitives.ReadInt32BigEndian(bytes));
                secondPayload.Write(bytes.AsSpan(4));
            }
            if (header[4..].SequenceEqual("IEND"u8)) sawEnd = true;
            file.Position += 4; // chunk CRC
        }

        Assert.True(sawEnd);
        Assert.Equal(new ushort[] { 135, 240 }, delays);
        Assert.Equal(new byte[] { 0, 255, 0, 0, 255, 0, 0, 0, 0 }, Inflate(firstPayload));
        Assert.Equal(new byte[] { 0, 21, 121, 221, 64, 0, 0, 0, 0 }, Inflate(secondPayload));
        using var imported = new AnimationTimeline();
        Assert.Equal(2, AnimationTimeline.ImportApng(path, imported));
        Assert.Equal(135, imported[0].Delay);
        Assert.Equal(240, imported[1].Delay);
        Assert.Equal(SD.Color.Red.ToArgb(), imported[0].Image.GetPixel(0, 0).ToArgb());
        Assert.Equal(64, imported[1].Image.GetPixel(0, 0).A);
    }

    [AvaloniaFact]
    public void ApngImportComposesCroppedFramesAndDisposalsTransactionally()
    {
        string path = FilePath("cropped.apng");
        using (var file = File.Create(path))
        {
            file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var header = new byte[13];
            Set(header, 0, 2);
            Set(header, 4, 1);
            header[8] = 8;
            header[9] = 6;
            Chunk(file, "IHDR"u8, header);
            var count = new byte[8];
            Set(count, 0, 4);
            Chunk(file, "acTL"u8, count);
            FrameControl(0, 2, 0, 0, 0);
            Chunk(file, "IDAT"u8, Deflate(new byte[] { 0, 255, 0, 0, 255, 0, 0, 0, 0 }));
            FrameControl(1, 1, 1, 2, 0); // green on the right, then restore the previous canvas
            FramePixels(2, new byte[] { 0, 0, 255, 0, 255 });
            FrameControl(3, 1, 0, 1, 1); // blend translucent blue over red, then clear that region
            FramePixels(4, new byte[] { 0, 0, 0, 255, 128 });
            FrameControl(5, 1, 1, 0, 0);
            FramePixels(6, new byte[] { 0, 255, 255, 255, 255 });
            Chunk(file, "IEND"u8, ReadOnlySpan<byte>.Empty);

            void FrameControl(int sequence, int width, int x, byte disposal, byte blend)
            {
                var ctl = new byte[26];
                Set(ctl, 0, sequence);
                Set(ctl, 4, width);
                Set(ctl, 8, 1);
                Set(ctl, 12, x);
                BinaryPrimitives.WriteUInt16BigEndian(ctl.AsSpan(20), 1);
                BinaryPrimitives.WriteUInt16BigEndian(ctl.AsSpan(22), 10);
                ctl[24] = disposal;
                ctl[25] = blend;
                Chunk(file, "fcTL"u8, ctl);
            }
            void FramePixels(int sequence, byte[] data)
            {
                var z = Deflate(data);
                var payload = new byte[4 + z.Length];
                Set(payload, 0, sequence);
                z.CopyTo(payload, 4);
                Chunk(file, "fdAT"u8, payload);
            }
        }

        using var timeline = new AnimationTimeline();
        Assert.Equal(4, AnimationTimeline.ImportApng(path, timeline));
        Assert.Equal(SD.Color.Lime.ToArgb(), timeline[1].Image.GetPixel(1, 0).ToArgb());
        Assert.Equal(0, timeline[2].Image.GetPixel(1, 0).A);
        var mixed = timeline[2].Image.GetPixel(0, 0);
        Assert.Equal(255, mixed.A);
        Assert.InRange(mixed.R, 126, 128);
        Assert.InRange(mixed.B, 127, 129);
        Assert.Equal(0, timeline[3].Image.GetPixel(0, 0).A);
        Assert.Equal(SD.Color.White.ToArgb(), timeline[3].Image.GetPixel(1, 0).ToArgb());

        byte[] broken = File.ReadAllBytes(path);
        broken[^1] ^= 0x80; // corrupt end chunk checksum after all frames have parsed
        File.WriteAllBytes(path, broken);
        Assert.Throws<InvalidDataException>(() => AnimationTimeline.ImportApng(path, timeline));
        Assert.Equal(4, timeline.Count);
    }

    private static void Set(Span<byte> bytes, int index, int value) =>
        BinaryPrimitives.WriteInt32BigEndian(bytes[index..], value);

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionMode.Compress, leaveOpen: true)) z.Write(data);
        return output.ToArray();
    }

    private static void Chunk(Stream destination, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> bytes = stackalloc byte[4];
        Set(bytes, 0, data.Length);
        destination.Write(bytes);
        destination.Write(type);
        destination.Write(data);
        uint crc = uint.MaxValue;
        void Update(ReadOnlySpan<byte> source)
        {
            foreach (byte b in source)
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++)
                    crc = crc >> 1 ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
            }
        }
        Update(type);
        Update(data);
        BinaryPrimitives.WriteUInt32BigEndian(bytes, ~crc);
        destination.Write(bytes);
    }

    private static byte[] Inflate(MemoryStream compressed)
    {
        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        zlib.CopyTo(decoded);
        return decoded.ToArray();
    }

    private static void Click(Window window, string label) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
