// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace PaintClone;

// Single, uncompressed GIMP v2 tip: https://developer.gimp.org/core/standards/gbr/
internal static class GbrBrushImport
{
    internal sealed record Result(BrushPreset Preset, int SourceWidth, int SourceHeight, bool Resized, bool SpacingAdjusted);
    private const int FixedHeader = 28;
    private const int MaxHeader = FixedHeader + 4096;
    private const int MaxSide = 2048;
    private const int MaxBytes = MaxHeader + MaxSide * MaxSide * 4;

    internal static Result Read(string path)
    {
        using var stream = File.OpenRead(path);
        long length = stream.Length;
        if (length is < FixedHeader or > MaxBytes)
            throw new InvalidDataException("Invalid GIMP brush size. Maximum dimensions are 2048 × 2048.");
        var data = new byte[(int)length];
        stream.ReadExactly(data);
        return Decode(data);
    }

    private static uint Field(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    internal static Result Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < FixedHeader || Field(data, 4) != 2 || !data.Slice(20, 4).SequenceEqual("GIMP"u8))
            throw new InvalidDataException("Expected a GIMP version 2 brush (.gbr).");
        uint header = Field(data, 0), w = Field(data, 8), h = Field(data, 12), depth = Field(data, 16);
        if (w is < 1 or > MaxSide || h is < 1 or > MaxSide)
            throw new InvalidDataException("GIMP brushes must be between 1 and 2048 pixels per side.");
        if (depth is not (1 or 4))
            throw new InvalidDataException("Only grayscale and RGBA GIMP brushes are supported.");
        if (header is < FixedHeader or > MaxHeader || header + w * h * depth != data.Length)
            throw new InvalidDataException("The brush header or pixel data has an invalid length.");

        string name = ReadName(data[FixedHeader..(int)header]);
        int width = (int)w, height = (int)h, diameter = Math.Max(width, height);
        int side = Math.Min(diameter, depth == 1 ? CustomBrushLibrary.MaxTipSide : BrushMaterial.MaxSize);
        byte[] pixels = SquareTip(data[(int)header..], width, height, (int)depth, side);
        // GBR uses percentage of width. GMPDT uses percentage of the padded diameter.
        uint original = Field(data, 24);
        double relative = original * (double)width / diameter;
        int spacing = (int)Math.Clamp(Math.Round(relative, MidpointRounding.AwayFromZero), 1, 400);
        var preset = new BrushPreset(name, DefaultSize: Math.Min(500, diameter), DefaultSpacing: spacing, DefaultHardness: 100);
        preset = depth == 1
            ? preset with { Tip = pixels, TipWidth = side, TipHeight = side }
            : preset with { Materials = new[] { new BrushMaterial(side, side, pixels) } };
        if (!CustomBrushLibrary.TryValidate(preset, out var normalized, out var error))
            throw new InvalidDataException(error);
        return new Result(normalized, width, height, diameter > side, width != diameter || spacing != original);
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.IsEmpty && bytes[^1] == 0) bytes = bytes[..^1];
        string name;
        try { name = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid UTF-8 brush name.", ex); }
        foreach (char c in name)
            if (char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')
                throw new InvalidDataException("Invalid control character in brush name.");
        name = name.Trim().Replace('/', '_').Replace('\\', '_');
        if (name.Length == 0) return "GIMP brush";
        int limit = CustomBrushLibrary.MaxNameLength;
        if (name.Length <= limit) return name;
        if (char.IsHighSurrogate(name[limit - 1])) limit--;
        return name[..limit].TrimEnd();
    }

    // The rasterizer stretches its input to a square. Pad instead, shrinking only if necessary.
    internal static byte[] SquareTip(ReadOnlySpan<byte> src, int w, int h, int channels, int side)
    {
        int diameter = Math.Max(w, h);
        int dw = Math.Max(1, (w * side + diameter / 2) / diameter);
        int dh = Math.Max(1, (h * side + diameter / 2) / diameter);
        var dst = new byte[side * side * channels];
        for (int y = 0; y < dh; y++)
        {
            int row = ((y + (side - dh) / 2) * side + (side - dw) / 2) * channels;
            if (side == diameter)
            {
                src.Slice(y * w * channels, w * channels).CopyTo(dst.AsSpan(row));
                continue;
            }

            // Area filter in integer subpixels. Weight RGB by alpha to avoid transparent color fringes.
            int top = y * h, bottom = top + h;
            for (int x = 0; x < dw; x++)
            {
                int left = x * w, right = left + w;
                long alpha = 0, red = 0, green = 0, blue = 0;
                for (int sy = top / dh; sy * dh < bottom; sy++)
                {
                    int dy = Math.Min((sy + 1) * dh, bottom) - Math.Max(sy * dh, top);
                    for (int sx = left / dw; sx * dw < right; sx++)
                    {
                        int dx = Math.Min((sx + 1) * dw, right) - Math.Max(sx * dw, left);
                        int p = (sy * w + sx) * channels;
                        long weight = dx * dy * src[p + channels - 1];
                        alpha += weight;
                        if (channels == 1) continue;
                        red += weight * src[p];
                        green += weight * src[p + 1];
                        blue += weight * src[p + 2];
                    }
                }
                int i = row + x * channels;
                dst[i + channels - 1] = (byte)((alpha + w * h / 2) / (w * h));
                if (channels == 1 || alpha == 0) continue;
                dst[i] = (byte)((red + alpha / 2) / alpha);
                dst[i + 1] = (byte)((green + alpha / 2) / alpha);
                dst[i + 2] = (byte)((blue + alpha / 2) / alpha);
            }
        }
        return dst;
    }
}
