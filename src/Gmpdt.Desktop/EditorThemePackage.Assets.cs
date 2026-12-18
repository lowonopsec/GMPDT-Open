// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SkiaSharp;

namespace PaintClone;

internal enum EditorThemeAssetKind { Png, Wav, Font, Text }

internal sealed class EditorThemeAsset
{
    private readonly byte[] bytes;
    internal EditorThemeAssetKind Kind { get; }
    internal string Path { get; }
    internal ReadOnlyMemory<byte> Bytes => bytes;

    internal EditorThemeAsset(EditorThemeAssetKind kind, string path, byte[] bytes) =>
        (Kind, Path, this.bytes) = (kind, path, bytes);

    internal Stream OpenRead() => new MemoryStream(bytes, writable: false);
}

internal sealed partial class EditorThemePackage
{
    private const int MaxPngBytes = 512 * 1024;
    private const uint MaxPngSide = 1024;
    private const int MaxWavBytes = EditorThemeAudioClip.MaxWaveBytes;
    private const int MaxFontBytes = 2 * 1024 * 1024;
    private const int MaxTextBytes = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private static EditorThemeAssetKind AssetKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => EditorThemeAssetKind.Png,
        ".wav" => EditorThemeAssetKind.Wav,
        ".ttf" or ".otf" => EditorThemeAssetKind.Font,
        ".txt" => EditorThemeAssetKind.Text,
        _ => throw new InvalidDataException("Unsupported theme asset extension."),
    };

    private static int AssetLimit(EditorThemeAssetKind kind) => kind switch
    {
        EditorThemeAssetKind.Png => MaxPngBytes,
        EditorThemeAssetKind.Wav => MaxWavBytes,
        EditorThemeAssetKind.Font => MaxFontBytes,
        EditorThemeAssetKind.Text => MaxTextBytes,
        _ => throw new InvalidDataException("Unsupported theme asset type."),
    };

    private static uint ValidatePng(byte[] bytes)
    {
        ReadOnlySpan<byte> header = bytes;
        if (header.Length < 45 || !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != 13 || !header.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("Theme images must be static PNG files.");
        uint w = BinaryPrimitives.ReadUInt32BigEndian(header[16..]);
        uint h = BinaryPrimitives.ReadUInt32BigEndian(header[20..]);
        if (w is < 1 or > MaxPngSide || h is < 1 or > MaxPngSide)
            throw new InvalidDataException("Theme images must be no larger than 1024 × 1024 pixels.");

        bool ended = false;
        bool hasData = false;
        int chunks = 0;
        for (int offset = 8; offset <= bytes.Length - 12;)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(header[offset..]);
            if (++chunks > 512 || size > bytes.Length - offset - 12)
                throw new InvalidDataException("Invalid PNG chunk length or count.");
            var tag = header.Slice(offset + 4, 4);
            if (tag.SequenceEqual("acTL"u8) || tag.SequenceEqual("fcTL"u8) || tag.SequenceEqual("fdAT"u8))
                throw new InvalidDataException("Animated theme PNGs are not supported.");
            if (tag.SequenceEqual("IDAT"u8) && size > 0) hasData = true;
            offset += 12 + (int)size;
            if (tag.SequenceEqual("IEND"u8))
            {
                ended = size == 0 && offset == bytes.Length;
                break;
            }
        }
        if (!ended || !hasData)
            throw new InvalidDataException("Incomplete theme PNG.");
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png ||
            codec.Info.Width != w || codec.Info.Height != h)
            throw new InvalidDataException("Could not decode theme PNG.");
        var info = new SKImageInfo((int)w, (int)h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var image = new SKBitmap(info);
        if (image.GetPixels() == IntPtr.Zero || codec.GetPixels(info, image.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Incomplete theme PNG pixels.");
        return w * h;
    }

    private static void ValidateWav(ReadOnlySpan<byte> bytes) => EditorThemeAudioClip.ValidateWave(bytes);

    private static void ValidateFont(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 28)
            throw new InvalidDataException("Theme font is missing its OpenType directory.");
        uint kind = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        if (kind is not (0x00010000 or 0x4F54544F or 0x74727565)) // TrueType, OTTO, true
            throw new InvalidDataException("Theme fonts must be individual TTF or OTF files.");
        int tables = BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);
        uint maxOffset = (uint)bytes.Length;
        uint minOffset = (uint)(12 + tables * 16);
        if (tables is < 1 or > 256 || minOffset > maxOffset)
            throw new InvalidDataException("Theme font directory exceeds its bounds.");
        var tags = new HashSet<uint>();
        for (int table = 0; table < tables; table++)
        {
            var entry = bytes.Slice(12 + table * 16, 16);
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(entry);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
            if (!tags.Add(tag) || offset < minOffset || offset > maxOffset || size > maxOffset - offset)
                throw new InvalidDataException("Theme font contains a duplicate or out-of-bounds OpenType table.");
        }
        if (!tags.Contains(0x6E616D65) || !tags.Contains(0x636D6170) || !tags.Contains(0x68656164)) // name, cmap, head
            throw new InvalidDataException("Theme font lacks essential font tables.");
    }

    private static void ValidateText(byte[] bytes)
    {
        try
        {
            if (Array.IndexOf(bytes, (byte)0) != -1)
                throw new InvalidDataException("Theme notices must be UTF-8 plain text.");
            StrictUtf8.GetCharCount(bytes);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("Theme notices must be UTF-8 plain text.", error);
        }
    }
}
