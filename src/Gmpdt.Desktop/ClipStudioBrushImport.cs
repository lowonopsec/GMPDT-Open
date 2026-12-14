// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace PaintClone;

// One sampled tip, not a reconstruction of Clip Studio's tool engine.
// Only MaterialFile.FileData is searched for raster content.
internal static class ClipStudioBrushImport
{
    private const int MaxFile = 32 * 1024 * 1024;
    private const int MaxBlob = 16 * 1024 * 1024;
    private const int MaxPng = 8 * 1024 * 1024;
    private const int MaxSide = 2048;

    internal static GbrBrushImport.Result Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !Path.GetExtension(path).Equals(".sut", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException("Choose a regular local Clip Studio .sut file.");
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[16];
        if (file.Length is < 512 or > MaxFile || file.ReadAtLeast(header, 16, false) != 16 ||
            !header.SequenceEqual("SQLite format 3\0"u8))
            throw new InvalidDataException("Expected a SQLite Clip Studio brush up to 32 MiB.");

        var library = LoadLibrary();
        try
        {
            var uri = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            if (!uri.IsFile || uri.IsUnc) throw new InvalidDataException("Choose a local Clip Studio brush.");
            return ReadDatabase(library, uri.AbsoluteUri + "?mode=ro&immutable=1", Path.GetFileNameWithoutExtension(path));
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new InvalidOperationException("Your system SQLite library does not support Clip Studio brush import.", ex);
        }
        finally { NativeLibrary.Free(library); }
    }

    private static IntPtr LoadLibrary()
    {
        // Do not probe the current folder or the folder containing the user's .sut.
        if (OperatingSystem.IsWindows() &&
            NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "winsqlite3.dll"), out var win))
            return win;
        if (OperatingSystem.IsLinux())
        {
            string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "aarch64" : "x86_64";
            foreach (var folder in new[] { $"/usr/lib/{arch}-linux-gnu", "/usr/lib64", "/usr/lib", "/lib64", "/lib" })
                if (NativeLibrary.TryLoad(Path.Combine(folder, "libsqlite3.so.0"), out var linux)) return linux;
        }
        throw new InvalidOperationException("Clip Studio brush import needs the system SQLite library (winsqlite3.dll or libsqlite3.so.0).");
    }

    private static GbrBrushImport.Result ReadDatabase(IntPtr library, string uri, string fallback)
    {
        T Bind<T>(string symbol) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, "sqlite3_" + symbol));
        var open = Bind<Open>("open_v2");
        var close = Bind<Statement>("close");
        var prepare = Bind<Prepare>("prepare_v2");
        var prepare3 = NativeLibrary.TryGetExport(library, "sqlite3_prepare_v3", out var address)
            ? Marshal.GetDelegateForFunctionPointer<PrepareV3>(address) : null;
        var finalize = Bind<Statement>("finalize");
        var step = Bind<Statement>("step");
        var type = Bind<ColumnInt>("column_type");
        var length = Bind<ColumnInt>("column_bytes");
        var text = Bind<ColumnPtr>("column_text");
        var blob = Bind<ColumnPtr>("column_blob");
        var number = Bind<ColumnReal>("column_double");
        var limit = Bind<Limit>("limit");
        var progress = Bind<Progress>("progress_handler");
        int budget = 1000;
        Interrupt interrupt = _ => --budget <= 0 ? 1 : 0;
        IntPtr db = IntPtr.Zero;
        try
        {
            // SQLITE_OPEN_READONLY | URI | PRIVATECACHE. Extension loading is never enabled.
            if (open(uri, out db, 0x00000001 | 0x00000040 | 0x00040000, IntPtr.Zero) != 0)
                throw new InvalidDataException("Could not open the Clip Studio brush read-only.");
            limit(db, 0, MaxBlob + 65536); // SQLite row length.
            limit(db, 1, 256 * 1024);     // SQL length, including schema definitions.
            limit(db, 7, 0);              // No attached databases.
            progress(db, 1000, interrupt, IntPtr.Zero);
            Query("PRAGMA trusted_schema=OFF", _ => false);
            Query("PRAGMA query_only=ON", _ => false);

            // Only real, ordinary tables qualify. Reject views and virtual tables even on
            // Windows versions without sqlite3_prepare_v3 / SQLITE_PREPARE_NO_VTAB.
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Query("SELECT name FROM main.sqlite_master WHERE type='table' AND rootpage>0 " +
                  "AND sql LIKE 'CREATE TABLE %' AND name IN ('MaterialFile','Node','Variant') LIMIT 3",
                row => { tables.Add(Text(row)); return true; });
            if (!tables.Contains("MaterialFile"))
                throw new InvalidDataException("This sub tool has no embedded Clip Studio material table.");

            string name = null;
            double size = 32, opacity = 1;
            if (tables.Contains("Node"))
                Query("SELECT NodeName FROM main.Node NOT INDEXED LIMIT 1", row => { name = Text(row); return false; });
            if (tables.Contains("Variant"))
                Query("SELECT BrushSize, Opacity FROM main.Variant NOT INDEXED LIMIT 1", row =>
                {
                    if (type(row, 0) is 1 or 2 && number(row, 0) is >= .25 and <= 500) size = number(row, 0);
                    // Clip exports can use percentages. Preserve normalized values as-is;
                    // a bare 1 is ambiguous and treated as full opacity.
                    if (type(row, 1) is 1 or 2)
                    {
                        double value = number(row, 1);
                        if (value is > 0 and <= 100) opacity = value > 1 ? value / 100 : value;
                    }
                    return false;
                });

            byte[] png = null;
            int remaining = MaxFile;
            Query("SELECT _PW_ID, FileData FROM main.MaterialFile NOT INDEXED LIMIT 64", row =>
            {
                if (type(row, 1) != 4) return true;
                int bytes = length(row, 1);
                if (bytes is < 0 or > MaxBlob || (remaining -= bytes) < 0)
                    throw new InvalidDataException("Clip Studio material data exceeds the import limit.");
                if (bytes < 45) return true;
                IntPtr ptr = blob(row, 1);
                if (ptr == IntPtr.Zero) throw new InvalidDataException("Unreadable Clip Studio material.");
                byte[] data = new byte[bytes];
                Marshal.Copy(ptr, data, 0, bytes);
                png = FindPng(data);
                return png == null;
            });
            if (png == null)
                throw new InvalidDataException("No supported embedded PNG tip was found in the first 64 Clip Studio materials. External and procedural tips cannot be imported.");
            return Decode(png, SafeName(string.IsNullOrWhiteSpace(name) ? fallback : name), (float)size, (float)opacity);
        }
        finally
        {
            if (db != IntPtr.Zero) close(db);
            GC.KeepAlive(interrupt);
        }

        string Text(IntPtr row)
        {
            if (type(row, 0) != 3) return null;
            var ptr = text(row, 0);
            int bytes = length(row, 0);
            return ptr != IntPtr.Zero && bytes is > 0 and <= 1024 ? Marshal.PtrToStringUTF8(ptr, bytes) : null;
        }

        void Query(string sql, Func<IntPtr, bool> next)
        {
            IntPtr stmt;
            int result = prepare3 == null ? prepare(db, sql, -1, out stmt, IntPtr.Zero)
                : prepare3(db, sql, -1, 4, out stmt, IntPtr.Zero);
            if (result != 0 || stmt == IntPtr.Zero) throw new InvalidDataException("Unsupported Clip Studio brush schema.");
            try
            {
                while ((result = step(stmt)) == 100)
                    if (!next(stmt)) return;
                if (result != 101) throw new InvalidDataException("Invalid or oversized Clip Studio brush database.");
            }
            finally { finalize(stmt); }
        }
    }

    private static string SafeName(string name)
    {
        name = name.Trim().Replace('/', '_').Replace('\\', '_');
        if (name.Length == 0 || name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'
                or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')) return "Clip Studio brush";
        int n = CustomBrushLibrary.MaxNameLength;
        return name.Length <= n ? name : name[..(char.IsHighSurrogate(name[n - 1]) ? n - 1 : n)];
    }

    private static byte[] FindPng(ReadOnlySpan<byte> data)
    {
        // A material may contain a thumbnail first. Walk the final PNG's chunks,
        // not arbitrary 'IEND' text in a chunk or in the layer wrapper.
        int start = data.LastIndexOf(new byte[] { 137,80,78,71,13,10,26,10 });
        if (start < 0) return null;
        var png = data.Slice(start, Math.Min(MaxPng, data.Length - start));
        bool pixels = false;
        for (int pos = 8, chunks = 0; pos <= png.Length - 12 && chunks < 4096; chunks++)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(png[pos..]);
            if (size < 0 || size > png.Length - pos - 12) break;
            var kind = png.Slice(pos + 4, 4);
            if (pos == 8 && (size != 13 || !kind.SequenceEqual("IHDR"u8))) break;
            if (kind.SequenceEqual("IDAT"u8)) pixels = true;
            pos += size + 12;
            if (kind.SequenceEqual("IEND"u8) && size == 0 && pixels) return png[..pos].ToArray();
        }
        throw new InvalidDataException("Invalid Clip Studio tip PNG or it exceeds 8 MiB.");
    }

    private static GbrBrushImport.Result Decode(byte[] png, string name, float size, float opacity)
    {
        int w = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int h = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        if (w is < 1 or > MaxSide || h is < 1 or > MaxSide)
            throw new InvalidDataException("Clip Studio tips must fit within 2048 × 2048 pixels.");
        using var input = new MemoryStream(png, writable: false);
        using var codec = SKCodec.Create(input);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.Info.Width != w || codec.Info.Height != h)
            throw new InvalidDataException("Invalid Clip Studio tip.");
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var image = new SKBitmap(info);
        if (codec.GetPixels(info, image.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Could not decode the Clip Studio tip.");

        // Match the converted-brush pathway: transparency defines the mask when
        // present; for fully opaque tips use luminance against the edge background.
        var rgba = image.GetPixelSpan();
        var mask = new byte[w * h];
        bool transparent = false;
        long edges = 0, edgeCount = 0;
        for (int i = 0, p = 0; i < mask.Length; i++, p += 4)
        {
            transparent |= rgba[p + 3] != 255;
            mask[i] = (byte)((299 * rgba[p] + 587 * rgba[p + 1] + 114 * rgba[p + 2]) / 1000);
            if (i % w == 0 || i % w == w - 1 || i < w || i >= mask.Length - w)
            {
                edges += mask[i];
                edgeCount++;
            }
        }
        if (transparent)
            for (int i = 0; i < mask.Length; i++) mask[i] = rgba[i * 4 + 3];
        else if (edges >= 128 * edgeCount)
            for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(255 - mask[i]);
        int side = Math.Min(BrushPreset.MaxMaskSide, Math.Max(w, h));
        var tip = GbrBrushImport.SquareTip(mask, w, h, 1, side);
        if (!tip.Any(v => v != 0)) throw new InvalidDataException("This Clip Studio tip contains no visible marks.");
        var preset = new BrushPreset(name, TipWidth: side, TipHeight: side, Tip: tip, DefaultSize: size,
            DefaultHardness: 100, DefaultSpacing: 10, Opacity: opacity);
        if (!CustomBrushLibrary.TryValidate(preset, out var normalized, out string error))
            throw new InvalidDataException(error);
        return new GbrBrushImport.Result(normalized, w, h, Math.Max(w, h) > side, false);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string uri, out IntPtr db, int flags, IntPtr vfs);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Prepare(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int size, out IntPtr stmt, IntPtr tail);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PrepareV3(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int size, uint flags, out IntPtr stmt, IntPtr tail);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Statement(IntPtr stmt);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ColumnInt(IntPtr stmt, int column);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ColumnPtr(IntPtr stmt, int column);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate double ColumnReal(IntPtr stmt, int column);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Limit(IntPtr db, int category, int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Interrupt(IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Progress(IntPtr db, int interval, Interrupt callback, IntPtr context);
}
