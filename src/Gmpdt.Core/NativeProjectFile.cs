// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SkiaSharp;

namespace PaintClone
{
    internal static class NativeProjectFile
    {
        const string Mime = "application/x-gmpdt-project";
        const string Version = "gmpdt/project-version";
        const string History = "gmpdt/history.bin";
        const long HistoryLimit = 1056L * 1024 * 1024;

        internal static bool IsProject(string path) =>
            path.EndsWith(".gmpdt", StringComparison.OrdinalIgnoreCase);

        internal static void Save(Document document, string path) =>
            Ora.SaveNative(document, path, Mime, archive =>
            {
                using (var version = archive.CreateEntry(Version, CompressionLevel.NoCompression).Open())
                    version.Write("1\n"u8);
                using var history = archive.CreateEntry(History, CompressionLevel.Fastest).Open();
                NativeProjectHistory.Write(document, history);
            });

        internal static Document Load(string path) => Ora.LoadNative(path, DecodeLayer, Validate, (archive, document) =>
        {
            var entry = archive.GetEntry(History);
            using var stream = entry.Open();
            NativeProjectHistory.ReadInto(document, stream);
        });

        // ORA already checks the PNG geometry and budget before issuing a decode.
        // Decode the editor's own PNGs straight into BGRA so faint ink and hidden RGB
        // are unchanged when a historical layer refers to the current pixel buffer.
        static Image DecodeLayer(Stream source)
        {
            using var codec = SKCodec.Create(source);
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png)
                throw new InvalidDataException("A GMPDT project layer is not a valid PNG.");
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            var bitmap = Px.Make(info.Width, info.Height);
            try
            {
                var data = bitmap.LockBits(new Rectangle(0, 0, info.Width, info.Height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    if (codec.GetPixels(info, data.Scan0) != SKCodecResult.Success)
                        throw new InvalidDataException("A GMPDT project layer could not be decoded.");
                }
                finally { bitmap.UnlockBits(data); }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        static void Validate(ZipArchive archive)
        {
            // The editor does not extract any files. Reject duplicate entries so
            // metadata and resource reads cannot disagree about which entry wins.
            if (archive.Entries.Select(entry => entry.FullName).Distinct(StringComparer.Ordinal).Count() != archive.Entries.Count)
                throw new InvalidDataException("The GMPDT project contains duplicate entries.");
            if (!Matches(archive.GetEntry("mimetype"), "application/x-gmpdt-project"u8))
                throw new InvalidDataException("This is not a GMPDT project.");
            if (!Matches(archive.GetEntry(Version), "1\n"u8))
                throw new InvalidDataException("This GMPDT project version is unsupported.");
            if (archive.GetEntry(History) is not { Length: > 0 and <= HistoryLimit })
                throw new InvalidDataException("The GMPDT project history is missing or exceeds the supported size.");
        }

        static bool Matches(ZipArchiveEntry entry, ReadOnlySpan<byte> expected)
        {
            if (entry?.Length != expected.Length) return false;
            using var stream = entry.Open();
            Span<byte> content = stackalloc byte[expected.Length];
            stream.ReadExactly(content);
            return expected.SequenceEqual(content) && stream.ReadByte() == -1;
        }
    }
}
