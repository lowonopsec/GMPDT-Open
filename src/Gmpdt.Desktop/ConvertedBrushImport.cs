// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiaSharp;
using SD = System.Drawing;

namespace PaintClone;

/// <summary>Data-only interoperability with brush_converter's intermediate JSON + PNG format.</summary>
internal static class ConvertedBrushImport
{
    internal const int MaxBrushes = 64;
    private const int MaxSide = 2048;
    private const long MaxPixels = 16L * 1024 * 1024;
    private const int MaxTipBytes = 8 * 1024 * 1024;
    private const long MaxBatchBytes = 32L * 1024 * 1024;
    internal sealed record Batch(IReadOnlyList<BrushPreset> Brushes, int Skipped);

    internal static Batch Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose the local JSON exported by brush_converter.");
        string root = Path.GetDirectoryName(Path.GetFullPath(path));
        using var json = new MemoryStream(ReadLocal(path, CustomBrushLibrary.MaxPresetBytes));
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        if (doc.RootElement.ValueKind != JsonValueKind.Array ||
            doc.RootElement.GetArrayLength() is < 1 or > MaxBrushes)
            throw new InvalidDataException($"Choose an exported brush list with 1–{MaxBrushes} records.");
        var result = new List<BrushPreset>();
        int skipped = 0;
        long pixels = 0, bytes = 0;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "type") != "bitmap")
            {
                skipped++;
                continue;
            }
            if (item.EnumerateObject().Select(v => v.Name).Distinct(StringComparer.Ordinal).Count() != item.EnumerateObject().Count())
                throw new InvalidDataException("A converted brush contains duplicate fields.");
            string name = Text(item, "name")?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > CustomBrushLibrary.MaxNameLength || name.Any(char.IsControl))
                throw new InvalidDataException("A converted brush has an invalid name.");
            string tip = Text(item, "bitmapfile");
            if (string.IsNullOrWhiteSpace(tip) || tip.Length > 200 || tip.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '<' or '>' or '|' or '?' or '*' or '"') ||
                !Path.GetExtension(tip).Equals(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Each bitmap must name a PNG in the same folder as the exported JSON.");

            byte[] data = ReadLocal(Path.Combine(root, tip), MaxTipBytes);
            if ((bytes += data.Length) > MaxBatchBytes)
                throw new InvalidDataException("The converted brush tips are too large as a batch.");
            using var tipFile = new MemoryStream(data, writable: false);
            using (var codec = SKCodec.Create(tipFile))
            {
                if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png ||
                    codec.Info.Width is < 1 or > MaxSide || codec.Info.Height is < 1 or > MaxSide ||
                    (pixels += (long)codec.Info.Width * codec.Info.Height) > MaxPixels)
                    throw new InvalidDataException("The PNG tip is invalid or the batch exceeds the pixel limit.");
            }
            using var imageStream = new MemoryStream(data, writable: false);
            using var decoded = new SD.Bitmap(imageStream);
            var material = BrushMaterial.FromImage(decoded);
            var advanced = new BrushAdvancedSettings(PressureSize: Flag(item, "pressureChangesSize"),
                PressureOpacity: Flag(item, "pressureChangesOpacity"),
                MinimumWidth: Number(item, "minimumBrushSize") ?? .05f);
            var brush = new BrushPreset(name, DefaultSize: Number(item, "width") ?? 0,
                Opacity: Number(item, "opacity") ?? 1, Advanced: advanced);
            // The converter's angle and spacing units differ by source app. Keep our
            // defaults rather than translating raw values to the wrong units.
            if (Flag(item, "applyForegroundColor") == false)
                brush = brush with { Materials = new[] { material } };
            else
                brush = brush with { Tip = MakeMask(material), TipWidth = material.Width, TipHeight = material.Height };
            if (!CustomBrushLibrary.TryValidate(brush, out var clean, out var error))
                throw new InvalidDataException(error);
            result.Add(clean);
        }
        if (result.Count == 0) throw new InvalidDataException("No supported bitmap brushes were found in this export.");
        return new Batch(result, skipped);
    }

    private static byte[] ReadLocal(string path, int max)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException("Choose regular local files, not links or folders.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= 0 || file.Length > max) throw new InvalidDataException("A converted brush file is empty or too large.");
        var data = new byte[(int)file.Length];
        file.ReadExactly(data);
        if (file.ReadByte() != -1) throw new InvalidDataException("A brush file changed while being read.");
        return data;
    }

    private static byte[] MakeMask(BrushMaterial material)
    {
        byte[] rgba = material.Rgba;
        var mask = new byte[material.Width * material.Height];
        bool transparent = false;
        long edges = 0, edgeCount = 0;
        for (int i = 0; i < mask.Length; i++)
        {
            int x = i % material.Width, y = i / material.Width, j = i * 4;
            if (rgba[j + 3] != 255) transparent = true;
            mask[i] = (byte)((299 * rgba[j] + 587 * rgba[j + 1] + 114 * rgba[j + 2]) / 1000);
            if (x == 0 || y == 0 || x == material.Width - 1 || y == material.Height - 1)
            {
                edges += mask[i];
                edgeCount++;
            }
        }
        // A transparent tip takes its alpha directly. Opaque grayscale tips from common
        // exports may be black-on-white or white-on-black, so use the edge as background.
        if (transparent)
            for (int i = 0; i < mask.Length; i++) mask[i] = rgba[i * 4 + 3];
        else if (edges >= 128 * edgeCount)
            for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(255 - mask[i]);
        return mask;
    }

    private static string Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static float? Number(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetSingle(out var f) && float.IsFinite(f) ? f : null;

    private static bool? Flag(JsonElement item, string key) =>
        !item.TryGetProperty(key, out var v) ? null : v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when v.TryGetInt32(out var n) && n is 0 or 1 => n == 1,
            _ => null,
        };
}