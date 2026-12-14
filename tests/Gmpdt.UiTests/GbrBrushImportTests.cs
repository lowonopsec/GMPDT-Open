// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class GbrBrushImportTests
{
    private static byte[] Fixture(int w, int h, int channels, byte[] pixels, string name = "Ink\0", uint spacing = 25)
    {
        byte[] label = Encoding.UTF8.GetBytes(name);
        int header = 28 + label.Length;
        var data = new byte[header + pixels.Length];
        uint[] fields = { (uint)header, 2, (uint)w, (uint)h, (uint)channels, 0x47494D50, spacing };
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(i * 4), fields[i]);
        label.CopyTo(data, 28);
        pixels.CopyTo(data, header);
        return data;
    }

    [Fact]
    public void ReadsMaskFromDiskWithoutStretchingOrInverting()
    {
        var data = Fixture(2, 4, 1, new byte[] { 0, 127, 255, 255, 255, 255, 88, 0 }, "墨\0", 50);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            var result = GbrBrushImport.Read(path);
            Assert.Equal(data, File.ReadAllBytes(path));
            Assert.Equal((2, 4), (result.SourceWidth, result.SourceHeight));
            Assert.False(result.Resized);
            Assert.True(result.SpacingAdjusted);
            Assert.Equal(25, result.Preset.DefaultSpacing);
            Assert.Equal("墨", result.Preset.Name);
            Assert.Equal((4, 4), (result.Preset.TipWidth, result.Preset.TipHeight));
            Assert.Equal(new byte[] { 0,0,127,0, 0,255,255,0, 0,255,255,0, 0,88,0,0 }, result.Preset.Tip);
            using var preview = BrushPresetRaster.RenderPreview(result.Preset);
            Assert.Contains(Px.Get(preview), pixel => (pixel & 0xFFFFFF) < 0x808080);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ColoredStampUsesOriginalColorEvenWhenPreviewInkIsBlack()
    {
        var pixels = Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 64).SelectMany(p => p).ToArray();
        pixels[3] = 100;
        var result = GbrBrushImport.Decode(Fixture(8, 8, 4, pixels, "Red"));
        Assert.False(result.SpacingAdjusted);
        var material = Assert.Single(result.Preset.Materials);
        Assert.False(material.Tint);
        Assert.Equal(pixels, material.Rgba);
        using var preview = BrushPresetRaster.RenderPreview(result.Preset);
        Assert.Contains(Px.Get(preview), pixel => (pixel & 0xFFFFFF) == 0xFF0000);
    }

    [Fact]
    public void ShrinkingStampAveragesAlphaWithoutBlueFringes()
    {
        byte[] source = Enumerable.Repeat(new byte[] { 255,0,0,255, 0,0,255,0 }, 256).SelectMany(p => p).ToArray();
        var result = GbrBrushImport.Decode(Fixture(256, 2, 4, source));
        Assert.True(result.Resized);
        var stamp = Assert.Single(result.Preset.Materials);
        Assert.Equal((128, 128), (stamp.Width, stamp.Height));
        int row = 63 * 128 * 4;
        Assert.Equal(new byte[] { 255,0,0,128 }, stamp.Rgba[row..(row + 4)]);
        Assert.Equal(0, stamp.Rgba[row - 1]);
        Assert.Equal(0, stamp.Rgba[row + 128 * 4 + 3]);
    }

    [Fact]
    public void ShrinkingMaskAndSpacingStayWithinEditorBounds()
    {
        var source = Enumerable.Repeat(new byte[] { 0, 255 }, 256).SelectMany(p => p).ToArray();
        var result = GbrBrushImport.Decode(Fixture(512, 1, 1, source, "", uint.MaxValue));
        Assert.True(result.Resized);
        Assert.True(result.SpacingAdjusted);
        Assert.Equal(400, result.Preset.DefaultSpacing);
        Assert.Equal(500f, result.Preset.DefaultSize);
        Assert.Equal("GIMP brush", result.Preset.Name);
        Assert.Equal(128, result.Preset.Tip[127 * 256]);
    }

    [Fact]
    public void NameTruncationDoesNotSplitSurrogates()
    {
        string prefix = new string('p', CustomBrushLibrary.MaxNameLength - 1);
        var result = GbrBrushImport.Decode(Fixture(1, 1, 1, new byte[] { 255 }, prefix + "🌙"));
        Assert.Equal(prefix, result.Preset.Name);
    }

    [Theory]
    [InlineData(0, 27)]
    [InlineData(0, 4097 + 28)]
    [InlineData(4, 1)]
    [InlineData(4, 3)]
    [InlineData(8, 0)]
    [InlineData(12, 2049)]
    [InlineData(16, 3)]
    [InlineData(20, 0)]
    public void InvalidHeaderIsRejected(int offset, int field)
    {
        var bytes = Fixture(1, 1, 1, new byte[] { 255 });
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), (uint)field);
        Assert.Throws<InvalidDataException>(() => GbrBrushImport.Decode(bytes));
    }

    [Fact]
    public void RejectsTruncatedOrExtraDataAndInvalidNames()
    {
        var bytes = Fixture(1, 1, 1, new byte[] { 255 });
        Assert.Throws<InvalidDataException>(() => GbrBrushImport.Decode(bytes[..27]));
        Assert.Throws<InvalidDataException>(() => GbrBrushImport.Decode(bytes[..^1]));
        Assert.Throws<InvalidDataException>(() => GbrBrushImport.Decode(bytes.Append((byte)0).ToArray()));
        foreach (byte invalid in new byte[] { 0, 10, 255 })
        {
            bytes[29] = invalid;
            Assert.Throws<InvalidDataException>(() => GbrBrushImport.Decode(bytes));
        }
    }
}
