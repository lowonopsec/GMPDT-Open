// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Text;
using System.IO;
using System.IO.Compression;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public class ProcreateBrushImportTests
{
    private static byte[] Shape(int w = 4, int h = 2)
    {
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(SKColors.White);
        bitmap.SetPixel(0, 0, SKColors.Black);
        bitmap.SetPixel(1, 0, new SKColor(255, 255, 255, 128));
        bitmap.SetPixel(2, 0, SKColors.Transparent);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static GbrBrushImport.Result Import(params (string Name, byte[] Data)[] entries) =>
        ReadFixture("夜 Ink.brush", ProcreateBrushImport.Read, entries);

    private static ProcreateBrushImport.SetResult ImportSet(params (string Name, byte[] Data)[] entries) =>
        ReadFixture("Dark Ink.brushset", ProcreateBrushImport.ReadSet, entries);

    private static T ReadFixture<T>(string filename, Func<string, T> read, (string Name, byte[] Data)[] entries)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, filename);
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                foreach (var (name, data) in entries)
                {
                    using var output = zip.CreateEntry(name).Open();
                    output.Write(data);
                }
            }
            var result = read(file);
            Assert.Single(folder.GetFileSystemInfos());
            return result;
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ReadsOnlyTheEmbeddedMaskAndRendersForegroundInk()
    {
        var brush = Import(("Brush.archive", "opaque settings"u8.ToArray()),
            ("Grain.png", new byte[] { 1 }), ("Shape.png", Shape()));
        Assert.Equal((4, 2), (brush.SourceWidth, brush.SourceHeight));
        Assert.False(brush.Resized);
        Assert.Equal("夜 Ink", brush.Preset.Name);
        Assert.Equal(32f, brush.Preset.DefaultSize);
        Assert.Equal(10, brush.Preset.DefaultSpacing);
        Assert.Null(brush.Preset.Materials);
        Assert.Equal(new byte[] { 0,0,0,0, 0,128,0,255, 255,255,255,255, 0,0,0,0 }, brush.Preset.Tip);
        using var sample = BrushPresetRaster.RenderPreview(brush.Preset);
        Assert.Contains(Px.Get(sample), pixel => (pixel & 0xFFFFFF) < 0x808080);
    }

    [Fact]
    public void ReducesLargeShapesWithoutStretching()
    {
        var brush = Import(("Brush.archive", new byte[] { 0 }), ("Shape.png", Shape(2048, 1024)));
        Assert.True(brush.Resized);
        Assert.Equal((1024, 1024), (brush.Preset.TipWidth, brush.Preset.TipHeight));
        Assert.Equal(0, brush.Preset.Tip[255 * 1024]);
        Assert.Equal(255, brush.Preset.Tip[256 * 1024 + 5]);
        Assert.Equal(0, brush.Preset.Tip[768 * 1024]);
    }

    [Fact]
    public void DoesNotUseThumbnailOrAcceptMissingMarker()
    {
        var png = Shape();
        var error = Assert.Throws<InvalidDataException>(() => Import(("Brush.archive", new byte[] { 1 }),
            ("QuickLook/Thumbnail.png", png)));
        Assert.Contains("Shape.png", error.Message);
        Assert.Throws<InvalidDataException>(() => Import(("Shape.png", png)));
    }

    [Theory]
    [InlineData("shape.PNG")]
    [InlineData("brush.ARCHIVE")]
    [InlineData("Other/Shape.png")]
    [InlineData("Other/Brush.archive")]
    [InlineData("../Other.png")]
    [InlineData("sub\\file.png")]
    [InlineData("/Other.png")]
    public void RejectsDuplicateNestedAndUnsafeEntries(string extra)
    {
        Assert.Throws<InvalidDataException>(() => Import(("Brush.archive", new byte[] { 1 }),
            ("Shape.png", Shape()), (extra, new byte[] { 2 })));
    }

    [Fact]
    public void RejectsInvalidOrOversizedPng()
    {
        foreach (var image in new[] { new byte[64], Shape(2049, 1), new byte[8 * 1024 * 1024 + 1] })
            Assert.Throws<InvalidDataException>(() => Import(("Brush.archive", new byte[] { 1 }), ("Shape.png", image)));
    }

    [Fact]
    public void SetUsesFirstFolderAppearanceAndOnlyDirectEmbeddedShapes()
    {
        const string id = "074EF61B-34DF-498C-93CC-7EE74A4BFCB7";
        byte[] marker = "opaque"u8.ToArray();
        var result = ImportSet(("brushset.plist", marker),
            ("Zebra/QuickLook/Thumbnail.png", marker), ("Builtin/Brush.archive", marker),
            ("Builtin/Reset/Shape.png", Shape()), ("Builtin/Reset/Brush.archive", marker),
            (id + "/Shape.png", Shape(16, 8)), (id + "/Brush.archive", marker),
            ("Zebra/Brush.archive", marker), ("Zebra/Shape.png", Shape()),
            ("Others/Shape.png", Shape()));
        Assert.Equal(1, result.Skipped);
        Assert.Equal(2, result.Brushes.Count);
        Assert.Equal("Zebra", result.Brushes[0].Preset.Name);
        Assert.Equal(128, result.Brushes[0].Preset.Tip[5]);
        Assert.Equal("Dark Ink 03", result.Brushes[1].Preset.Name);
        Assert.Equal(16, result.Brushes[1].SourceWidth);
    }

    [Theory]
    [InlineData("Ink/shape.PNG")]
    [InlineData("Ink/Brush.archive")]
    [InlineData("../test.png")]
    [InlineData("Brush.archive")]
    [InlineData("Shape.png")]
    public void SetRejectsDuplicateUnsafeAndMixedLayouts(string extra)
    {
        byte[] marker = new byte[] { 1 };
        Assert.Throws<InvalidDataException>(() => ImportSet(("brushset.plist", marker),
            ("Ink/Brush.archive", marker), ("Ink/Shape.png", Shape()), (extra, marker)));
    }

    [Fact]
    public void SetAcceptsMissingPlistButRequiresBrushMarkersAndUsableShapes()
    {
        byte[] marker = new byte[] { 1 };
        var noManifest = ImportSet(("Ink/Brush.archive", marker), ("Ink/Shape.png", Shape()));
        Assert.Equal("Ink", Assert.Single(noManifest.Brushes).Preset.Name);
        Assert.Throws<InvalidDataException>(() => ImportSet(("Ink/Shape.png", Shape())));
        var error = Assert.Throws<InvalidDataException>(() => ImportSet(("brushset.plist", marker),
            ("Ink/Brush.archive", marker), ("Ink/QuickLook/Thumbnail.png", Shape())));
        Assert.Contains("Shape.png", error.Message);
        Assert.Throws<InvalidDataException>(() => ImportSet(("brushset.plist", marker),
            ("Ink/Brush.archive", marker), ("Ink/Shape.png", Shape()),
            ("Broken/Brush.archive", marker), ("Broken/Shape.png", new byte[33])));
    }

    [Fact]
    public void SetCountsFoldersEvenWhenNoShapeIsEmbedded()
    {
        byte[] marker = new byte[] { 1 };
        var entries = new List<(string, byte[])> { ("brushset.plist", marker), ("Ink0/Shape.png", Shape()) };
        for (int i = 0; i < 65; i++) entries.Add(($"Ink{i}/Brush.archive", marker));
        Assert.Throws<InvalidDataException>(() => ImportSet(entries.ToArray()));
    }

    private static byte[] Metadata(byte version = 0, byte rootUid = 1)
    {
        static byte[] Text(string text)
        {
            byte[] prefix = text.Length < 15 ? [(byte)(0x50 + text.Length)] : [0x5F, 0x10, (byte)text.Length];
            return [.. prefix, .. Encoding.ASCII.GetBytes(text)];
        }

        static byte[] Real(float value)
        {
            byte[] bytes = [0x22, 0, 0, 0, 0];
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(1), value);
            return bytes;
        }

        // Synthetic keyed plist with UID-linked name and built-in shape; no third-party artwork.
        byte[][] objects =
        [
            [0xD2, 1, 2, 3, 4], Text("$top"), Text("$objects"), [0xD1, 5, 6],
            [0xA4, 7, 8, 9, 10], Text("root"), [0x80, rootUid], Text("$null"),
            [0xD6, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22],
            Text("Cloud Ink"), Text("Dot"), Text("name"), Text("bundledShapePath"),
            Text("shapeInverted"), Text("plotSpacing"), Text("plotSpacingVersion"), Text("paintOpacity"),
            [0x80, 2], [0x80, 3], [0x09], Real(0.006367f), [0x10, version], Real(.75f)
        ];
        using var stream = new MemoryStream();
        stream.Write("bplist00"u8);
        byte[] offsets = new byte[objects.Length * 2];
        for (int i = 0; i < objects.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(offsets.AsSpan(i * 2), (ushort)stream.Position);
            stream.Write(objects[i]);
        }
        byte[] trailer = new byte[32];
        trailer[6] = 2;
        trailer[7] = 1;
        BinaryPrimitives.WriteInt64BigEndian(trailer.AsSpan(8), objects.Length);
        BinaryPrimitives.WriteInt64BigEndian(trailer.AsSpan(24), stream.Position);
        stream.Write(offsets);
        stream.Write(trailer);
        return stream.ToArray();
    }

    [Fact]
    public void KeyedArchiveInvertsBeforeAlphaAndPreservesNameAndTightSpacing()
    {
        var result = ImportSet(("Sample/Brush.archive", Metadata()), ("Sample/Shape.png", Shape()),
            ("Skipped/Brush.archive", Metadata()));
        var brush = Assert.Single(result.Brushes);
        Assert.Equal("Cloud Ink", brush.Preset.Name);
        Assert.Equal(1, brush.Preset.DefaultSpacing);
        Assert.True(brush.SpacingAdjusted);
        Assert.Equal(.75f, brush.Preset.Opacity);
        Assert.Equal(new byte[] { 0,0,0,0, 255,0,0,0, 0,0,0,0, 0,0,0,0 }, brush.Preset.Tip);
        Assert.Equal("Cloud Ink (built-in shape: Dot)", Assert.Single(result.SkippedLabels));
    }

    [Fact]
    public void KeepsFullThousandPixelSourceAndDefaultsUnknownSpacingVersions()
    {
        var result = Import(("Brush.archive", Metadata(version: 1)), ("Shape.png", Shape(1000, 1000)));
        Assert.Equal("Cloud Ink", result.Preset.Name);
        Assert.Equal(10, result.Preset.DefaultSpacing);
        Assert.False(result.Resized);
        Assert.Equal(1000000, result.Preset.Tip.Length);
    }

    [Fact]
    public void RejectsInvalidArchiveReferencesAndTruncation()
    {
        foreach (byte[] bytes in new[] { Metadata(rootUid: 12), Metadata()[..17] })
            Assert.Throws<InvalidDataException>(() => Import(("Brush.archive", bytes), ("Shape.png", Shape())));
    }
}
