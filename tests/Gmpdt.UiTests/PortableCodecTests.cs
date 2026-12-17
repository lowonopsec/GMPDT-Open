// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Collections.Generic;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class PortableCodecTests
{
    [AvaloniaFact]
    public void ReleaseCodecRoundTripsPngLayeredOraAndGifThenChecksTiffAvailability()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var image = new SD.Bitmap(512, 2);
            image.SetPixel(0, 0, SD.Color.Red);
            image.SetPixel(511, 1, SD.Color.Blue);

            foreach (string extension in new[] { ".png", ".gif" })
            {
                string path = Path.Combine(root, "still" + extension);
                DocumentIo.Export(image, path);
                using var read = DocumentIo.Open(path);
                Assert.Equal(512, read.W);
                Assert.Equal(2, read.H);
                Assert.Equal(SD.Color.Red.ToArgb(), read.Active.Bmp.GetPixel(0, 0).ToArgb());
                Assert.Equal(0, read.Active.Bmp.GetPixel(300, 0).A);
                Assert.Equal(SD.Color.Blue.ToArgb(), read.Active.Bmp.GetPixel(511, 1).ToArgb());
            }

            using var layered = new Document(5, 3);
            layered.Layers.Add(new Layer(new SD.Bitmap(5, 3), "Background"));
            layered.Layers.Add(new Layer(new SD.Bitmap(5, 3), "Artwork"));
            layered.Cur = 1;
            layered.Active.Bmp.SetPixel(4, 1, SD.Color.Blue);
            layered.Commit("Paint");
            string ora = Path.Combine(root, "layers.ora");
            DocumentIo.Save(layered, ora);
            using var reopened = DocumentIo.Open(ora);
            Assert.Equal(2, reopened.Layers.Count);
            Assert.Equal("Artwork", reopened.Layers[1].Name);
            Assert.Equal(SD.Color.Blue.ToArgb(), reopened.Layers[1].Bmp.GetPixel(4, 1).ToArgb());

            bool regularTiff = DocumentIo.CanSave(".tif");
            Assert.Equal(regularTiff, DocumentIo.CanOpen("image.tiff"));
            if (Environment.GetEnvironmentVariable("GMPDT_EXPECT_PORTABLE_CODECS") == "1")
                Assert.False(regularTiff);
            if (!regularTiff)
            {
                Assert.DoesNotContain("*.tif", DocumentIo.SavePatterns.Split(';'));
                Assert.DoesNotContain("*.tiff", DocumentIo.OpenPatterns.Split(';'));
                Assert.Throws<ArgumentException>(() => DocumentIo.Export(image, Path.Combine(root, "rgb.tif")));
            }
            // This separate Studio exporter uses no optional codec.
            string cmyk = Path.Combine(root, "cmyk.tif");
            MainWindow.CmykTiffWriter.Save(cmyk, image);
            Assert.Equal(new byte[] { (byte)'I', (byte)'I', 42, 0 }, File.ReadAllBytes(cmyk)[..4]);
        }
        finally { Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public void AnimatedGifWithTransparencyRetainsPixelsAndTimingAcrossMultipleCodeResets()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-animation-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            using var first = new SD.Bitmap(341, 2);
            using var second = new SD.Bitmap(341, 2);
            first.SetPixel(0, 1, SD.Color.Red);
            second.SetPixel(340, 0, SD.Color.Lime);
            using var source = new AnimationTimeline();
            source.Add(first, 120);
            source.Add(second, 240);
            AnimationTimeline.ExportGif(path, source);

            using var imported = new AnimationTimeline();
            Assert.Equal(2, AnimationTimeline.ImportGif(path, imported));
            Assert.Equal(120, imported[0].Delay);
            Assert.Equal(240, imported[1].Delay);
            Assert.Equal(SD.Color.Red.ToArgb(), imported[0].Image.GetPixel(0, 1).ToArgb());
            Assert.Equal(SD.Color.Lime.ToArgb(), imported[1].Image.GetPixel(340, 0).ToArgb());
            Assert.Equal(0, imported[1].Image.GetPixel(0, 1).A);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void AnimatedGifPreservesSoftColorRampsBeyondTheExactPaletteLimit()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-pastels-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            using var first = new SD.Bitmap(120, 40);
            using var second = new SD.Bitmap(120, 40);
            for (int y = 0; y < first.Height - 1; y++)
                for (int x = 0; x < first.Width; x++)
                {
                    int ramp = x / 2;
                    var color = SD.Color.FromArgb(191 + ramp, 170 + ramp, 148 + ramp - y / 3);
                    first.SetPixel(x, y, color);
                    second.SetPixel(x, y, color);
                }

            // A moving accent with deliberately unchanged pixels in the measured ramp.
            for (int y = 4; y < 10; y++)
                for (int x = 5; x < 13; x++)
                {
                    first.SetPixel(x, y, SD.Color.Indigo);
                    second.SetPixel(x + 18, y, SD.Color.Indigo);
                }

            using var source = new AnimationTimeline();
            source.Add(first, 130);
            source.Add(second, 240);
            AnimationTimeline.ExportGif(path, source);
            using var decoded = new AnimationTimeline();
            Assert.Equal(2, AnimationTimeline.ImportGif(path, decoded));
            Assert.Equal(130, decoded[0].Delay);
            Assert.Equal(240, decoded[1].Delay);

            for (int frame = 0; frame < decoded.Count; frame++)
            {
                var result = decoded[frame].Image;
                Assert.Equal(0, result.GetPixel(119, 39).A);
                var shades = new HashSet<int>();
                int error = 0;
                for (int x = 0; x < 120; x++)
                {
                    var expected = first.GetPixel(x, 25);
                    var actual = result.GetPixel(x, 25);
                    shades.Add(actual.ToArgb());
                    error += ChannelError(expected, actual);
                    Assert.InRange(ChannelError(decoded[0].Image.GetPixel(x, 25), actual), 0, 18);
                }
                Assert.True(shades.Count >= 18, $"Only {shades.Count} distinct shades remained in the ramp.");
                Assert.InRange(error / 360d, 0, 5);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AnimatedGifReusesOutputAcrossNoisyAndFlatFramesWithoutChangingTheirPixels()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            using var source = new AnimationTimeline();
            using var bitmap = new SD.Bitmap(257, 259);
            var pixels = new int[bitmap.Width * bitmap.Height];
            var random = new Random(128);
            for (int i = 0; i < pixels.Length; i++)
            {
                int shade = random.Next(255);
                pixels[i] = unchecked((int)0xff000000) | (shade * 0x010101);
            }

            // Repeated dictionary resets, then a much shorter frame, then a larger one.
            Px.Set(bitmap, pixels);
            source.Add(bitmap, 70);
            Array.Fill(pixels, SD.Color.Gold.ToArgb());
            Px.Set(bitmap, pixels);
            source.Add(bitmap, 150);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = i % 7 < 3 ? SD.Color.OrangeRed.ToArgb() : SD.Color.MidnightBlue.ToArgb();
            Px.Set(bitmap, pixels);
            source.Add(bitmap, 90);

            AnimationTimeline.ExportGif(path, source);
            using var decoded = new AnimationTimeline();
            Assert.Equal(3, AnimationTimeline.ImportGif(path, decoded));
            for (int frame = 0; frame < source.Count; frame++)
            {
                Assert.Equal(source[frame].Delay, decoded[frame].Delay);
                Assert.Equal(Px.Get(source[frame].Image), Px.Get(decoded[frame].Image));
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ApngWritesStraightRgbaIncludingHiddenRgbAcrossRows()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".apng");
        try
        {
            using var source = new AnimationTimeline();
            using var image = new SD.Bitmap(2, 2);
            Px.Set(image, new[] { 0x00112233, 0x70445566, 0x01778899, unchecked((int)0xffaabbcc) });
            source.Add(image);
            AnimationTimeline.ExportApng(path, source);
            // Inspect the PNG rows directly: a general image decoder may discard hidden RGB.
            using var compressed = new MemoryStream();
            ReadOnlySpan<byte> chunks = File.ReadAllBytes(path).AsSpan(8);
            while (!chunks.IsEmpty)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(chunks);
                if (chunks.Slice(4, 4).SequenceEqual("IDAT"u8))
                    compressed.Write(chunks.Slice(8, length));
                chunks = chunks[(length + 12)..];
            }
            compressed.Position = 0;
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            using var rows = new MemoryStream();
            zlib.CopyTo(rows);
            Assert.Equal(new byte[] {
                0, 0x11, 0x22, 0x33, 0, 0x44, 0x55, 0x66, 0x70,
                0, 0x77, 0x88, 0x99, 1, 0xaa, 0xbb, 0xcc, 0xff
            }, rows.ToArray());
        }
        finally { File.Delete(path); }
    }

    private static int ChannelError(SD.Color a, SD.Color b)
        => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

}
