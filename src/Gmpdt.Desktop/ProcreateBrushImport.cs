// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SkiaSharp;

namespace PaintClone;

// Embedded tips with limited scalar metadata. No native object deserialization,
// grain, thumbnail fallback, external references, or extraction.
internal static class ProcreateBrushImport
{
    private const int MaxArchive = 32 * 1024 * 1024;
    private const int MaxShape = 8 * 1024 * 1024;
    private const int MaxSide = 2048;
    private const int MaxEntries = 128;

    private const int MaxSetEntries = 1024;
    private const int MaxSetBrushes = 64;
    internal sealed record SetResult(IReadOnlyList<GbrBrushImport.Result> Brushes, int Skipped,
        IReadOnlyList<string> SkippedLabels = null);

    internal static GbrBrushImport.Result Read(string path) => ReadArchive(path, false).Brushes[0];

    internal static SetResult ReadSet(string path) => ReadArchive(path, true);

    private static SetResult ReadArchive(string path, bool set)
    {
        string extension = set ? ".brushset" : ".brush";
        if (!string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException($"Choose a local Procreate {extension} file.");
        using var file = File.OpenRead(path);
        int maxBytes = set ? 2 * MaxArchive : MaxArchive;
        int maxEntries = set ? MaxSetEntries : MaxEntries;
        if (file.Length < 22 || file.Length > maxBytes)
            throw new InvalidDataException($"Choose a Procreate file no larger than {maxBytes / (1024 * 1024)} MiB.");
        CheckDirectory(file, maxEntries);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.Entries.Count < 1 || archive.Entries.Count > maxEntries)
            throw new InvalidDataException("Invalid Procreate archive entry count.");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ZipArchiveEntry shape = null;
        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName;
            string key = name.EndsWith('/') ? name[..^1] : name;
            if (key.Length is < 1 or > 512 || key.Any(c => char.IsControl(c) || c is '\\' or ':' or '\u2028' or '\u2029'
                    or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069') ||
                key.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ')) ||
                !names.Add(key) || entry.IsEncrypted || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("The brush contains unsafe, encrypted, or duplicate entries.");
            if (entry.Length is < 0 or > MaxArchive || (expanded += entry.Length) > 2L * maxBytes)
                throw new InvalidDataException("The unpacked Procreate brush is too large.");
            if (name.Equals("Shape.png", StringComparison.OrdinalIgnoreCase)) shape = entry;
            if (!set && (name.EndsWith("/Shape.png", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("/Brush.archive", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Choose a single brush, not a nested brush set.");
        }
        string baseName = Path.GetFileNameWithoutExtension(path);
        long remainingMetadata = 8L * 1024 * 1024;
        long remainingBytes = 32L * 1024 * 1024, remainingPixels = 16L * 1024 * 1024;
        if (!set)
        {
            if (shape == null)
                throw new InvalidDataException("No embedded Shape.png. This brush may use a built-in Procreate shape.");
            var marker = archive.GetEntry("Brush.archive");
            if (marker == null)
                throw new InvalidDataException("Missing Brush.archive. Choose a single Procreate brush.");
            return new SetResult(new[] { ReadShape(shape, baseName, ReadMetadata(marker, ref remainingMetadata), ref remainingBytes, ref remainingPixels) }, 0);
        }

        // Some sets omit brushset.plist. A direct child Brush.archive identifies each member.
        if (shape != null || names.Contains("Brush.archive"))
            throw new InvalidDataException("Expected a Procreate brush set with separate brush folders.");
        // GroupBy preserves first appearance even when a thumbnail or directory precedes its marker.
        // Only direct children count: Reset and QuickLook are not extra source brushes.
        var members = archive.Entries.Where(e => e.FullName.Contains('/'))
            .GroupBy(e => e.FullName[..e.FullName.IndexOf('/')], StringComparer.Ordinal)
            .Where(g => archive.GetEntry(g.Key + "/Brush.archive") != null)
            .Select(g => g.Key).ToArray();
        if (members.Length is < 1 or > MaxSetBrushes)
            throw new InvalidDataException($"Choose a set with 1–{MaxSetBrushes} brush folders.");
        var brushes = new List<GbrBrushImport.Result>();
        var skipped = new List<string>();
        for (int i = 0; i < members.Length; i++)
        {
            string folder = members[i];
            var source = archive.GetEntry(folder + "/Shape.png");
            var metadata = ReadMetadata(archive.GetEntry(folder + "/Brush.archive"), ref remainingMetadata);
            string label = metadata.Name ?? (Guid.TryParse(folder, out _) ? SetLabel(baseName, i + 1) : folder);
            if (source == null)
            {
                skipped.Add(metadata.Builtin == null ? label : $"{label} (built-in shape: {metadata.Builtin})");
                continue;
            }
            brushes.Add(ReadShape(source, label, metadata, ref remainingBytes, ref remainingPixels));
        }
        if (brushes.Count == 0)
            throw new InvalidDataException("No brushes in this set have an embedded Shape.png. Built-in shapes are not available.");
        return new SetResult(brushes, skipped.Count, skipped);
    }

    private static string SetLabel(string name, int ordinal)
    {
        string suffix = $" {ordinal:D2}";
        int limit = CustomBrushLibrary.MaxNameLength - suffix.Length;
        if (name.Length > limit)
            name = name[..(char.IsHighSurrogate(name[limit - 1]) ? limit - 1 : limit)];
        return name.TrimEnd() + suffix;
    }

    private static GbrBrushImport.Result ReadShape(ZipArchiveEntry shape, string name, Metadata metadata, ref long remainingBytes, ref long remainingPixels)
    {
        if (shape.Length is < 33 or > MaxShape)
            throw new InvalidDataException("The brush shape must be a PNG no larger than 8 MiB.");
        if ((remainingBytes -= shape.Length) < 0)
            throw new InvalidDataException("Embedded brush shapes exceed 32 MiB in total.");
        byte[] data = new byte[(int)shape.Length];
        using var stream = shape.Open();
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected extra shape data.");
        return DecodeShape(data, metadata.Name ?? name, metadata, ref remainingPixels);
    }

    // Bound the central directory before ZipArchive materializes its entries. A
    // single brush needs neither a multi-volume nor a ZIP64 directory.
    private static void CheckDirectory(FileStream file, int maxEntries)
    {
        byte[] tail = new byte[(int)Math.Min(file.Length, 22 + ushort.MaxValue)];
        file.Position = file.Length - tail.Length;
        file.ReadExactly(tail);
        file.Position = 0;
        for (int i = tail.Length - 22; i >= 0; i--)
        {
            var end = tail.AsSpan(i);
            if (!end.StartsWith("PK\x05\x06"u8)) continue;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) == end.Length - 22 &&
                BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) == 0 &&
                BinaryPrimitives.ReadUInt16LittleEndian(end[10..]) > 0 &&
                BinaryPrimitives.ReadUInt16LittleEndian(end[10..]) <= maxEntries &&
                size <= 128 * 1024 && (long)offset + size == file.Length - end.Length)
                return;
            // A ZIP comment can also contain the signature. Keep looking for the actual directory.
        }
        throw new InvalidDataException("Invalid or oversized Procreate brush ZIP directory.");
    }

    private static GbrBrushImport.Result DecodeShape(byte[] data, string name, Metadata metadata, ref long remainingPixels)
    {
        var header = data.AsSpan();
        int w = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        int h = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        if (!header.StartsWith(new byte[] { 137,80,78,71,13,10,26,10 }) ||
            !header[12..16].SequenceEqual("IHDR"u8) || w is < 1 or > MaxSide || h is < 1 or > MaxSide)
            throw new InvalidDataException("Shape.png must be a PNG up to 2048 × 2048 pixels.");
        if ((remainingPixels -= (long)w * h) < 0)
            throw new InvalidDataException("Brush set shapes exceed the combined pixel limit.");
        using var input = new MemoryStream(data, writable: false);
        using var codec = SKCodec.Create(input);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.Info.Width != w || codec.Info.Height != h)
            throw new InvalidDataException("Invalid Shape.png.");
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var image = new SKBitmap(info);
        if (codec.GetPixels(info, image.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Could not decode Shape.png.");

        // White paints; black is transparent. Premultiplication also accounts for PNG alpha.
        var rgba = image.GetPixelSpan();
        var mask = new byte[w * h];
        for (int i = 0, p = 0; i < mask.Length; i++, p += 4)
        {
            int luminance = (299 * rgba[p] + 587 * rgba[p + 1] + 114 * rgba[p + 2] + 500) / 1000;
            // Invert the source before applying alpha: transparent pixels must remain transparent.
            mask[i] = (byte)(metadata.Invert ? Math.Max(0, rgba[p + 3] - luminance) : luminance);
        }
        int side = Math.Min(BrushPreset.MaxMaskSide, Math.Max(w, h));
        var square = GbrBrushImport.SquareTip(mask, w, h, 1, side);
        if (!square.Any(v => v != 0)) throw new InvalidDataException("This brush shape contains no visible marks.");

        name = name.Trim();
        int limit = CustomBrushLibrary.MaxNameLength;
        if (name.Length > limit)
            name = name[..(char.IsHighSurrogate(name[limit - 1]) ? limit - 1 : limit)];
        // Starting values for a sampled tip, not inferred Procreate dynamics.
        var preset = new BrushPreset(name, TipWidth: side, TipHeight: side, Tip: square,
            DefaultSize: 32, DefaultHardness: 100, DefaultSpacing: metadata.Spacing, Opacity: metadata.Opacity);
        if (!CustomBrushLibrary.TryValidate(preset, out var normalized, out string error))
            throw new InvalidDataException(error);
        return new GbrBrushImport.Result(normalized, w, h, side < Math.Max(w, h), metadata.Clamped);
    }

    private sealed record Metadata(string Name = null, string Builtin = null, bool Invert = false,
        int Spacing = 10, float Opacity = 1, bool Clamped = false);

    private static Metadata ReadMetadata(ZipArchiveEntry entry, ref long remaining)
    {
        // Unknown formats stay shape-only. Never deserialize a native object or resolve a path.
        if (entry.Length < 8) return new Metadata();
        if (entry.Length > 2 * 1024 * 1024 || (remaining -= entry.Length) < 0)
            throw new InvalidDataException("Procreate brush metadata exceeds the import limit.");
        byte[] bytes = new byte[(int)entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected extra brush metadata.");
        return bytes.AsSpan().StartsWith("bplist00"u8) ? new ScalarReader(bytes).Read() : new Metadata();
    }

    // Fixed-depth bplist00 lookup: $top.root -> one UID in $objects -> scalar fields.
    // No recursive traversal, $class lookup, NS object construction, or other archive handling.
    private sealed class ScalarReader
    {
        private readonly byte[] bytes;
        private readonly int table, offsetSize, refSize, count, root;
        private int pool, poolCount;

        private static InvalidDataException Invalid() => new("Invalid binary Procreate brush metadata.");

        internal ScalarReader(byte[] bytes)
        {
            this.bytes = bytes;
            int end = bytes.Length - 32;
            if (end < 9) throw Invalid();
            offsetSize = bytes[end + 6];
            refSize = bytes[end + 7];
            count = Number(end + 8, 8);
            root = Number(end + 16, 8);
            table = Number(end + 24, 8);
            if (offsetSize is < 1 or > 8 || refSize is < 1 or > 8 || count is < 1 or > 65536 ||
                table < 9 || table != end - count * offsetSize || root >= count) throw Invalid();
        }

        private int Number(int pos, int size)
        {
            if (size is < 1 or > 8 || pos < 0 || pos > bytes.Length - size) throw Invalid();
            ulong value = 0;
            for (int i = 0; i < size; i++) value = (value << 8) | bytes[pos + i];
            return value <= int.MaxValue ? (int)value : throw Invalid();
        }

        private int Offset(int index)
        {
            if (index >= count) throw Invalid();
            int pos = Number(table + index * offsetSize, offsetSize);
            return pos >= 8 && pos < table ? pos : throw Invalid();
        }

        private int Sequence(ref int pos, int unit, int max)
        {
            int length = bytes[pos++] & 15;
            if (length == 15)
            {
                if (pos >= table || bytes[pos] is < 0x10 or > 0x13) throw Invalid();
                int size = 1 << (bytes[pos++] & 15);
                length = Number(pos, size);
                pos += size;
            }
            if (length > max || pos > table - unit * length) throw Invalid();
            return length;
        }

        private string Text(int pos)
        {
            if (pos == 0) return null;
            int kind = bytes[pos] >> 4;
            if (kind is not (5 or 6)) return null;
            int unit = kind == 6 ? 2 : 1;
            int length = Sequence(ref pos, unit, 1024);
            var encoding = kind == 6 ? Encoding.BigEndianUnicode : Encoding.ASCII;
            string value = encoding.GetString(bytes, pos, length * unit).Trim();
            if (value is "" or "$null" || value.Any(c => char.IsControl(c) || c is '/' or '\\' or '\u2028' or '\u2029'
                    or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')) return null;
            int max = CustomBrushLibrary.MaxNameLength;
            return value.Length <= max ? value : value[..(char.IsHighSurrogate(value[max - 1]) ? max - 1 : max)];
        }

        private Dictionary<string, int> Fields(int pos, params string[] allowed)
        {
            if ((bytes[pos] >> 4) != 13) throw Invalid();
            int n = Sequence(ref pos, 2 * refSize, 2048);
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                string key = Text(Offset(Number(pos + i * refSize, refSize)));
                if (key == null || !allowed.Contains(key)) continue;
                int value = Offset(Number(pos + (n + i) * refSize, refSize));
                if (!result.TryAdd(key, value)) throw Invalid();
            }
            return result;
        }

        private int Resolve(int pos)
        {
            if (pos == 0 || (bytes[pos] >> 4) != 8) return pos;
            int size = 1 + (bytes[pos] & 15);
            if (pos + size >= table) throw Invalid();
            int index = Number(pos + 1, size);
            if (index >= poolCount) throw Invalid();
            return index == 0 ? 0 : Offset(Number(pool + index * refSize, refSize));
        }

        private double? Scalar(int pos)
        {
            if (pos == 0) return null;
            int tag = bytes[pos++];
            if (tag is not (0x22 or 0x23 or >= 0x10 and <= 0x13)) return null;
            int size = 1 << (tag & 15);
            if (pos > table - size) throw Invalid();
            return tag switch
            {
                0x22 => BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(pos)),
                0x23 => BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(pos)),
                _ => Number(pos, size)
            };
        }

        internal Metadata Read()
        {
            var archive = Fields(Offset(root), "$top", "$objects");
            if (!archive.TryGetValue("$top", out int top) || !archive.TryGetValue("$objects", out pool))
                return new Metadata();
            if ((bytes[pool] >> 4) != 10) throw Invalid();
            poolCount = Sequence(ref pool, refSize, 65536);
            int brush = Resolve(Fields(top, "root").GetValueOrDefault("root"));
            if (brush == 0) return new Metadata();
            var fields = Fields(brush, "name", "bundledShapePath", "shapeInverted", "plotSpacing", "plotSpacingVersion", "paintOpacity");
            int Field(string key) => Resolve(fields.GetValueOrDefault(key));
            double? version = Scalar(Field("plotSpacingVersion"));
            double? fraction = Scalar(Field("plotSpacing"));
            double? opacity = Scalar(Field("paintOpacity"));
            double percent = version == 0 && fraction is >= 0 and <= 4 ? fraction.Value * 100 : 10;
            return new Metadata(Text(Field("name")), Text(Field("bundledShapePath")),
                bytes[Field("shapeInverted")] == 0x09,
                Math.Clamp((int)Math.Round(percent, MidpointRounding.AwayFromZero), 1, 400),
                opacity is >= 0 and <= 1 ? (float)opacity.Value : 1f, percent < 1);
        }
    }
}
