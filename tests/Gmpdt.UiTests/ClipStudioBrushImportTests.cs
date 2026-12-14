// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class ClipStudioBrushImportTests
{
    // Synthetic, gzip-compressed 5 KiB SQLite database (1024-byte pages):
    // Node(NodeName) = 'Studio Ink'; Variant(BrushSize,Opacity) = (20,.75);
    // MaterialFile(_PW_ID INTEGER PRIMARY KEY,FileData) = (1,'layer' + 4x4 thumbnail +
    // 'tip' + 8x8 alpha mask + 'tail'). Unrelated Preview contains a 6x6 decoy PNG.
    // The embedded fixture keeps tests independent of writable SQLite APIs and artist files.
    internal static void WriteFixture(string path)
    {
        const string encoded =
            "H4sIAAAAAAAAAwsO9MksSVVIyy/KTSxRMGZgYWBkZHBQUGCAAFYGBGCBYhhgZCAS8II0Mt1gYD7FXMsszHSDWH2jYBSQCyxZ2MSl" +
            "pRm9SxKTclIDilLLMlPLoRSrc5CrY4irQoijk4+rAlRQwyWxJFHBycffSTODmV1cVZWxURis1zexJLUoMzHHLROVzYJiCrKMRnxA" +
            "eLyni4KnX4iru2uQQkCQp69jUKSCt2ukDkgeYZM3E9iR+WCLwhKLMhPzSqAUM4rxUEENp6LS4ozgzKpUhSBXRx8d/4LE5MySSjBH" +
            "04SRTVxUlNEXbJhffgoYM6EYAxLRAEsl5qYqhLhGhGiC8iYj8ycG5k8DHWOjYBSMAtoDHkYmxeCS0pTMfAXPvOzR/D8KRsFIAjyM" +
            "zIzsIvYvIDxI/g9gYA4YaHeNglEw9EGjLiMLQ1NcTmJlalFngJ87L5cUFyibeXq4BMH60BxsDAwMKz/Oq2NgYBDxdHEMqZiTnHCA" +
            "UUpCQuLfY9EGZob4dqb/ZryqbiADPV39XNY5JTSVZBZgMY8DhMHmHeHf183AwCAOM09ByMTAwODP8ab2aUxzGBiWZyo8Dih66oli" +
            "ZGJmDiT/r2FgXjPQITcKRsEowAeCGJkbtbAUAqDszwYuBB6cee/BwMAgBi8EGMCFinJilEcCA8O3TN6vJmluzAxIZQAAk5Q2vQAU" +
            "AAA=";
        using var input = new MemoryStream(Convert.FromBase64String(encoded));
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = File.Create(path);
        gzip.CopyTo(output);
    }

    [Fact]
    public void ReadsOnlyFinalMaterialPngAndRendersInkWithoutTouchingSource()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "夜 #1 %.sut");
            WriteFixture(path);
            var before = File.ReadAllBytes(path);
            var result = ClipStudioBrushImport.Read(path);
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(folder.GetFileSystemInfos());
            Assert.Equal((8, 8), (result.SourceWidth, result.SourceHeight));
            Assert.False(result.Resized);
            Assert.Equal("Studio Ink", result.Preset.Name);
            Assert.Equal(20f, result.Preset.DefaultSize);
            Assert.Equal(.75f, result.Preset.Opacity);
            Assert.Equal(0, result.Preset.Tip[0]);
            Assert.Equal(128, result.Preset.Tip[9]);
            Assert.Equal(255, result.Preset.Tip[10]);
            using var sample = BrushPresetRaster.RenderPreview(result.Preset);
            Assert.Contains(Px.Get(sample), pixel => (pixel & 0xFFFFFF) < 0x808080);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void MapsPercentageOpacityToEditorRange()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "percent.sut");
            WriteFixture(path);
            byte[] bytes = File.ReadAllBytes(path);
            Span<byte> original = stackalloc byte[8];
            BinaryPrimitives.WriteDoubleBigEndian(original, .75);
            int offset = bytes.AsSpan().IndexOf(original);
            Assert.True(offset > 0);
            BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(offset), 65);
            File.WriteAllBytes(path, bytes);
            Assert.Equal(.65f, ClipStudioBrushImport.Read(path).Preset.Opacity);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("header")]
    [InlineData("unrelated")]
    [InlineData("dimensions")]
    [InlineData("chunk")]
    [InlineData("end")]
    public void RejectsInvalidMaterialsWithoutSearchingOutsideTheirBlob(string problem)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "test.sut");
            WriteFixture(path);
            byte[] data = File.ReadAllBytes(path);
            int tip = data.AsSpan().IndexOf("tip"u8) + 3;
            Assert.True(tip > 3);
            Assert.Equal(137, data[tip]);
            switch (problem)
            {
                case "header": data[0] = 0; break;
                case "unrelated":
                    data[data.AsSpan().IndexOf("layer"u8) + 5] = 0;
                    data[tip] = 0;
                    break;
                case "dimensions": BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(tip + 16), 2049); break;
                case "chunk": BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(tip + 33), int.MaxValue); break;
                case "end": data[tip + data.AsSpan(tip).IndexOf("IEND"u8)] = 0; break;
            }
            File.WriteAllBytes(path, data);
            Assert.Throws<InvalidDataException>(() => ClipStudioBrushImport.Read(path));
        }
        finally { folder.Delete(true); }
    }
}
