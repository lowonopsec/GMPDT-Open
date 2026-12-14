// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AbrBrushImportTests
{
    // All ABR bytes in this suite are generated here from small, original mask patterns.
    private static byte[] Join(params byte[][] chunks) => chunks.SelectMany(x => x).ToArray();
    private static byte[] Short(int n) { var b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)n); return b; }
    private static byte[] Int(int n) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, n); return b; }
    private static byte[] Chunk(byte[] payload) => Join(Int(payload.Length), payload);
    private static byte[] Aligned(byte[] b) => Join(b, new byte[(-b.Length) & 3]);
    private static byte[] Bitmap(int w, int h, int depth, int mode, params byte[] rowData) =>
        Join(Int(-5), Int(-7), Int(h - 5), Int(w - 7), Short(depth), new[] { (byte)mode }, rowData);
    private static byte[] Legacy(int v, params byte[][] records) => Join(Short(v), Short(records.Length), Join(records));
    private static byte[] SampleRecord(int v, string name, byte[] bitmap)
    {
        var text = Encoding.BigEndianUnicode.GetBytes(name + "\0");
        return Join(Short(2), Chunk(Join(new byte[4], Short(13),
            v == 2 ? Join(Int(text.Length / 2), text) : Array.Empty<byte>(), new byte[9], bitmap)));
    }
    private static byte[] Modern(int v, int sub, params byte[][] images)
    {
        byte[] Section(string tag, byte[] payload) => Join("8BIM"u8.ToArray(),
            Encoding.ASCII.GetBytes(tag), Int(payload.Length), Aligned(payload));
        return Join(Short(v), Short(sub), Section("desc", new byte[3]),
            Section("patt", new byte[] { 255, 0, 1, 0, 127 }), Section("samp", Join(images.Select((mask, i) =>
        {
            var id = Encoding.ASCII.GetBytes("test-id-" + i);
            var entry = Join(new[] { (byte)id.Length }, id, new byte[sub == 1 ? 10 : 264], mask);
            return Join(Int(entry.Length), Aligned(entry));
        }).ToArray())));
    }

    [AvaloniaFact]
    public void MultiTipImport_uses_editor_entrypoint_keeps_original_selects_first_and_resolves_names()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-abr-");
        var store = new CustomBrushLibrary(Path.Combine(folder.FullName, "brushes"));
        var editor = new MainWindow { CustomBrushStore = store };
        try
        {
            store.Save(new BrushPreset("Nib", Grain: .6f));
            var file = Legacy(2, SampleRecord(2, "Nib", Bitmap(2, 2, 8, 0, 0, 127, 255, 7)),
                Join(Short(1), Chunk(new byte[14])),
                SampleRecord(2, "NIB", Bitmap(2, 2, 8, 0, 200, 100, 0, 255)));
            string path = Path.Combine(folder.FullName, "Test.ABR");
            File.WriteAllBytes(path, file);
            Assert.True(editor.TryImportBrushFile(path, out var error), error);
            Assert.Equal("Nib (import)", editor.CurrentBrush.Name);
            Assert.Equal(new byte[] { 0, 127, 255, 7 }, editor.CurrentBrush.Tip);
            Assert.Equal(13, editor.CurrentBrush.DefaultSpacing);
            Assert.Equal(file, File.ReadAllBytes(path));
            var durable = store.Load();
            Assert.Equal(3, durable.Count);
            Assert.Equal(.6f, durable.Single(p => p.Name == "Nib").Grain);
            Assert.Equal(new byte[] { 200, 100, 0, 255 }, durable.Single(p => p.Name == "NIB (import 2)").Tip);
        }
        finally { editor.Close(); folder.Delete(true); }
    }

    [Theory]
    [InlineData(6, 1)]
    [InlineData(6, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 1)]
    [InlineData(10, 2)]
    public void Modern_resources_and_padded_entries_decode_PackBits_and_both_16bit_ranges(int version, int sub)
    {
        var rle = Bitmap(3, 2, 8, 1, 0, 2, 0, 4, 254, 20, 2, 0, 128, 255);
        var half = Bitmap(3, 1, 16, 0, 0, 0, 64, 0, 128, 0);
        var full = Bitmap(3, 1, 16, 1, 0, 7, 5, 0, 0, 128, 0, 255, 255);
        var pack = AbrBrushImport.Decode(Modern(version, sub, rle, half, full), "Mine");
        Assert.Equal(3, pack.Tips.Count);
        Assert.Equal("Mine tip 1", pack.Tips[0].Name);
        Assert.Equal(new byte[] { 20, 20, 20, 0, 128, 255, 0, 0, 0 }, pack.Tips[0].Tip);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 128, 255, 0, 0, 0 }, pack.Tips[1].Tip);
        Assert.Equal(pack.Tips[1].Tip, pack.Tips[2].Tip);
    }

    [AvaloniaFact]
    public void Photoshop92_uses_editor_import_and_renders_sample_without_rewriting_original()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-abr92-");
        var store = new CustomBrushLibrary(Path.Combine(folder.FullName, "brushes"));
        var editor = new MainWindow { CustomBrushStore = store };
        try
        {
            var source = Modern(9, 2, Bitmap(2, 2, 8, 0, 0, 127, 255, 250));
            var path = Path.Combine(folder.FullName, "Ink.abr");
            File.WriteAllBytes(path, source);
            Assert.True(editor.TryImportBrushFile(path, out var error), error);
            Assert.Equal(new byte[] { 0, 127, 255, 250 }, editor.CurrentBrush.Tip);
            Assert.Equal(editor.CurrentBrush.Tip, Assert.Single(store.Load()).Tip);
            using var preview = BrushPresetRaster.RenderPreview(editor.CurrentBrush);
            Assert.Contains(Px.Get(preview), pixel => (pixel & 0xFFFFFF) < 0x808080);
            Assert.Equal(source, File.ReadAllBytes(path));
        }
        finally { editor.Close(); folder.Delete(true); }
    }

    [Fact]
    public void V1_oversize_tip_is_averaged_and_letterboxed_at_native_resolution()
    {
        var pixels = Enumerable.Range(0, 512).Select(i => (byte)(i % 2 == 0 ? 0 : 255)).ToArray();
        var brush = Assert.Single(AbrBrushImport.Decode(Legacy(1, SampleRecord(1, "",
            Bitmap(512, 1, 8, 0, pixels))), "Pack").Tips);
        Assert.Equal("Pack tip 1", brush.Name);
        Assert.Equal(256, brush.TipWidth);
        Assert.Equal(256, brush.TipHeight);
        Assert.Equal(256, brush.Tip.Count(a => a == 128));
        Assert.All(brush.Tip.Skip(127 * 256).Take(256), a => Assert.Equal((byte)128, a));
    }

    [AvaloniaFact]
    public void Truncation_in_second_record_rejects_whole_import_without_touching_library()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-abr-partial-");
        var store = new CustomBrushLibrary(Path.Combine(folder.FullName, "brushes"));
        var editor = new MainWindow { CustomBrushStore = store };
        try
        {
            store.Save(new BrushPreset("Keep"));
            var start = editor.CurrentBrush;
            string path = Path.Combine(folder.FullName, "partial.abr");
            var item = SampleRecord(2, "One", Bitmap(2, 1, 8, 0, 1, 2));
            File.WriteAllBytes(path, Legacy(2, item, item)[..^1]);
            Assert.False(editor.TryImportBrushFile(path, out var error));
            Assert.NotEmpty(error);
            Assert.Same(start, editor.CurrentBrush);
            Assert.Equal("Keep", Assert.Single(store.Load()).Name);
        }
        finally { editor.Close(); folder.Delete(true); }
    }

    [Fact]
    public void Unsupported_or_out_of_bounds_inputs_explain_why_they_are_not_imported()
    {
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(11, 1), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(9, 1, Bitmap(1, 1, 8, 0, 255)), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Legacy(1, Join(Short(1), Chunk(new byte[14]))), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(6, 2, Bitmap(4097, 1, 8, 0)), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(6, 2, Bitmap(2, 1, 8, 1, 0, 2, 253, 1)), "Test"));
    }

    private static byte[] Key(string key) => Join(Int(key.Length == 4 ? 0 : key.Length), Encoding.ASCII.GetBytes(key));
    private static byte[] Field(string key, string tag, byte[] payload) => Join(Key(key), Encoding.ASCII.GetBytes(tag), payload);
    private static byte[] Obj(string kind, params byte[][] fields) => Join(Int(0), Key(kind), Int(fields.Length), Join(fields));
    private static byte[] TextField(string key, string text) =>
        Field(key, "TEXT", Join(Int(text.Length + 1), Encoding.BigEndianUnicode.GetBytes(text + "\0")));
    private static byte[] Spacing(double percent)
    {
        byte[] value = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(value, percent);
        return Field("Spcn", "UntF", Join("#Prc"u8.ToArray(), value));
    }
    private static byte[] Tip(int index, double percent) =>
        Field("Brsh", "Objc", Obj("sampledBrush", Spacing(percent), TextField("sampledData", $"test-id-{index}")));
    private static byte[] Preset(string name, int index, double percent) =>
        Join("Objc"u8.ToArray(), Obj("brushPreset", TextField("Nm  ", name), Tip(index, percent),
            Field("dualBrush", "Objc", Obj("dualBrush", Field("useDualBrush", "bool", [1]),
                Field("BlnM", "enum", Join(Key("BlnM"), Key("Ovrl"))), Spacing(100), Tip(2, 2)))));
    private static byte[] Descriptors(params byte[][] presets) =>
        Join(Int(16), Obj("null", Field("Brsh", "VlLs", Join(Int(presets.Length), Join(presets)))));
    private static AbrBrushImport.Pack WithMetadata(byte[] metadata)
    {
        var mask = Bitmap(5, 5, 8, 0, [.. new byte[12], 255, .. new byte[12]]);
        var sample = Modern(9, 2, mask, mask, mask);
        // Remove Modern's dummy desc section; place the real descriptor after the samples.
        return AbrBrushImport.Decode(Join(sample[..4], sample[20..], "8BIMdesc"u8.ToArray(), Int(metadata.Length),
            Aligned(metadata)), "A");
    }

    [Fact]
    public void Primary_spacing_uses_exact_ids_not_order_or_dual_and_changes_rendered_dabs()
    {
        var pack = WithMetadata(Descriptors(Preset("Wide", 1, 100), Preset("細", 0, 1)));
        Assert.Equal("細", pack.Tips[0].Name);
        Assert.Equal(1, pack.Tips[0].DefaultSpacing);
        Assert.Equal(100, pack.Tips[1].DefaultSpacing);
        Assert.Equal(0, pack.Tips[2].DefaultSpacing);
        Assert.Equal(1, pack.AuxiliaryOnly);
        Assert.Equal(2, pack.MatchedSpacing);
        Assert.Equal(2, pack.Links.Count);
        Assert.Equal("Ovrl", pack.Links[0].DualMode);
        Assert.Equal(100d, pack.Links[0].DualSpacing);
        Assert.Equal(2d, pack.Links[0].Secondary.Spacing);
        Assert.Equal(2, pack.Links[0].Secondary.MaskIndex);
        using var continuous = BrushPresetRaster.RenderPreview(pack.Tips[0]);
        using var spaced = BrushPresetRaster.RenderPreview(pack.Tips[1]);
        Assert.True(Px.Get(continuous).Count(c => c != -1) > Px.Get(spaced).Count(c => c != -1));
    }

    [Fact]
    public void Conflicting_presets_are_preserved_without_guessing_a_spacing_or_name()
    {
        var pack = WithMetadata(Descriptors(Preset("A1", 1, 14), Preset("A2", 1, 16),
            Preset("B1", 0, 6), Preset("B2", 0, 6), Preset("Unrelated", 23, 8)));
        Assert.Equal(5, pack.Links.Count);
        Assert.Equal(3, pack.Tips.Count);
        Assert.Equal(0, pack.Tips[1].DefaultSpacing);
        Assert.Equal("A tip 2", pack.Tips[1].Name);
        Assert.Equal(6, pack.Tips[0].DefaultSpacing);
        Assert.Null(pack.Links[4].Primary.MaskIndex);
    }

    [Fact]
    public void Truncated_or_unknown_descriptor_falls_back_to_complete_unmodified_mask_set()
    {
        byte[] valid = Descriptors(Preset("No partial import", 0, 51), Preset("Other", 1, 14));
        foreach (var invalid in new[] { valid[..^1], Join(valid, [1]), Descriptors(Join("Objc"u8.ToArray(),
                     Obj("brushPreset", Field("data", "????", [])))) })
        {
            var pack = WithMetadata(invalid);
            Assert.Empty(pack.Links);
            Assert.Equal(3, pack.Tips.Count);
            Assert.All(pack.Tips, tip => Assert.Equal(0, tip.DefaultSpacing));
        }
    }
}
