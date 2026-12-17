// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Drawing;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class JpegOrientationTests
{
    [Theory]
    [InlineData(1, "0123")]
    [InlineData(2, "1032")]
    [InlineData(3, "3210")]
    [InlineData(4, "2301")]
    [InlineData(5, "0213")]
    [InlineData(6, "2031")]
    [InlineData(7, "3120")]
    [InlineData(8, "1302")]
    public void LocalJpegUsesTheCameraOrientation(int orientation, string expectedOrder)
    {
        using var files = new Fixture(orientation);
        using var plain = DocumentIo.Open(files.Plain);
        using var oriented = DocumentIo.Open(files.Tagged);
        Assert.Equal(orientation >= 5 ? plain.H : plain.W, oriented.W);
        Assert.Equal(orientation >= 5 ? plain.W : plain.H, oriented.H);
        var corners = Corners(plain.Layers[0].Bmp);
        Assert.Equal(4, corners.Distinct().Count()); // The fixture can distinguish every corner.
        Assert.Equal(expectedOrder.Select(corner => corners[corner - '0']), Corners(oriented.Layers[0].Bmp));

        // File → Place/Replace Image uses the same local raster entry.
        using var placement = DocumentIo.OpenLocalRaster(files.Tagged);
        Assert.Equal(oriented.W, placement.Width);
        Assert.Equal(oriented.H, placement.Height);
        Assert.Equal(Corners(oriented.Layers[0].Bmp), Corners(placement));
    }

    [Fact]
    public void CopyKeepsTheUprightPixelsWithoutReapplyingOrCopyingTheOrientationTag()
    {
        // Use a big-endian EXIF IFD as well as the little-endian fixtures above.
        using var files = new Fixture(6, bigEndian: true);
        var originalBytes = File.ReadAllBytes(files.Tagged);
        using var document = DocumentIo.Open(files.Tagged);
        Assert.Equal(64, document.W);
        Assert.Equal(96, document.H);
        Assert.True(JpegSourceProtection.Applies(document));
        Assert.Null(document.FilePath);
        using var flat = document.CopyExportComposite();
        Assert.Throws<InvalidOperationException>(() => DocumentIo.Export(document, flat, files.Tagged));
        DocumentIo.Export(document, flat, files.Copy);
        Assert.Equal(originalBytes, File.ReadAllBytes(files.Tagged));
        Assert.True(File.ReadAllBytes(files.Copy).AsSpan().IndexOf("Exif\0\0"u8) < 0);
        using var reopened = DocumentIo.Open(files.Copy);
        Assert.Equal(document.W, reopened.W);
        Assert.Equal(document.H, reopened.H);
        var corners = Corners(reopened.Layers[0].Bmp);
        Assert.Equal(4, corners.Distinct().Count());
        var original = Corners(document.Layers[0].Bmp);
        for (int i = 0; i < corners.Length; i++)
        {
            var actual = Color.FromArgb(corners[i]);
            var expected = Color.FromArgb(original[i]);
            Assert.InRange(Math.Abs(actual.R - expected.R), 0, 10);
            Assert.InRange(Math.Abs(actual.G - expected.G), 0, 10);
            Assert.InRange(Math.Abs(actual.B - expected.B), 0, 10);
        }
    }

    private static int[] Corners(Bitmap bitmap) =>
    [
        bitmap.GetPixel(10, 10).ToArgb(),
        bitmap.GetPixel(bitmap.Width - 11, 10).ToArgb(),
        bitmap.GetPixel(10, bitmap.Height - 11).ToArgb(),
        bitmap.GetPixel(bitmap.Width - 11, bitmap.Height - 11).ToArgb(),
    ];

    private sealed class Fixture : IDisposable
    {
        private readonly string folder = Directory.CreateTempSubdirectory("gmpdt-jpeg-orientation-").FullName;
        public string Plain => Path.Combine(folder, "plain.jpg");
        public string Tagged => Path.Combine(folder, "tagged.JFIF");
        public string Copy => Path.Combine(folder, "upright.jpg");

        public Fixture(int orientation, bool bigEndian = false)
        {
            using var image = Px.Make(96, 64);
            int[] colors = [Color.Red.ToArgb(), Color.Green.ToArgb(), Color.Blue.ToArgb(), Color.Yellow.ToArgb()];
            Px.Set(image, Enumerable.Range(0, 96 * 64).Select(i => colors[2 * (i / 96 / 32) + i % 96 / 48]).ToArray());
            DocumentIo.Export(image, Plain);
            byte[] jpeg = File.ReadAllBytes(Plain);
            byte[] tiff = new byte[26];
            tiff[0] = tiff[1] = bigEndian ? (byte)'M' : (byte)'I';
            void U16(int offset, int value)
            {
                if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(offset), (ushort)value);
                else BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(offset), (ushort)value);
            }
            void U32(int offset, uint value)
            {
                if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(offset), value);
                else BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(offset), value);
            }
            U16(2, 42); U32(4, 8); // TIFF header and IFD0 offset.
            U16(8, 1); U16(10, 0x0112); U16(12, 3); U32(14, 1); U16(18, orientation);
            File.WriteAllBytes(Tagged, [0xff, 0xd8, 0xff, 0xe1, 0, 34,
                .. "Exif\0\0"u8, .. tiff, .. jpeg.AsSpan(2)]);
        }

        public void Dispose() => Directory.Delete(folder, recursive: true);
    }
}
