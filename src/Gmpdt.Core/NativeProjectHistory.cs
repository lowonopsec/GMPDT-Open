// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaintClone;

// Version 1: start from the validated primary stack, then walk outwards through
// undo and redo. Shared frozen buffers are referenced, never re-encoded for every
// layer or selection. Nothing from the journal is applied to the current artwork.
internal static class NativeProjectHistory
{
    internal static void Write(Document document, Stream destination) =>
        new Journal(destination, writing: true).Transfer(document);

    internal static void ReadInto(Document document, Stream source)
    {
        if (document.Hist.Count != 1 || document.HI != 0)
            throw new InvalidOperationException("Restore history only on a freshly loaded project.");
        try { new Journal(source, writing: false).Transfer(document); }
        catch (Exception error) when (error is EndOfStreamException or JsonException or DecoderFallbackException)
        {
            throw new InvalidDataException("Unreadable GMPDT project history.", error);
        }
    }

    private sealed class Journal(Stream stream, bool writing)
    {
        private static readonly UTF8Encoding Utf8 = new(false, true);
        private static readonly JsonSerializerOptions Json = new()
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 32,
            AllowDuplicateProperties = false
        };
        private readonly List<object> blobs = new();
        private readonly Dictionary<object, int> ids = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<long, int> writtenLayers = new();
        private readonly List<long> readLayers = new();
        private readonly List<Bitmap> allocated = new();
        private long pixelBudget = 1024L * 1024 * 1024;
        private int metadataBudget = 16 * 1024 * 1024;
        private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidDataException("Invalid or unsupported GMPDT project history.");
        }

        internal void Transfer(Document document)
        {
            using var digest = hash;
            try
            {
                Require(Int(0x31484D47) == 0x31484D47); // GMH1
                int count = Int(document.Hist.Count), cursor = Int(document.HI);
                Require(count is >= 1 and <= 60 && (uint)cursor < (uint)count);
                var saved = document.Hist[document.HI];
                Require(Int(document.W) == document.W && Int(document.H) == document.H &&
                        Int(document.Layers.Count) == document.Layers.Count && saved.Ls.Count == document.Layers.Count &&
                        saved.W == document.W && saved.H == document.H);
                var current = new Snapshot
                {
                    Name = Text(saved.Name), W = document.W, H = document.H, Cur = Int(document.Cur),
                    Ls = saved.Ls, PrintProfile = document.PrintProfile, Revision = cursor
                };
                Require((uint)current.Cur < (uint)current.Ls.Count);
                // Keep fixed slots even when multiple current layers share a mask
                // or a resource is absent. The primary decoder may unshare buffers.
                Seed(current.PrintProfile);
                foreach (var layer in current.Ls)
                {
                    Seed(layer.Img);
                    Seed(layer.Ink);
                    Seed(layer.RasterMask);
                    if (writing) writtenLayers.Add(layer.EditIdentity, writtenLayers.Count);
                    else readLayers.Add(layer.EditIdentity);
                }
                current.Mask = Mask(document.Mask, current.W * current.H);
                var history = new Snapshot[count];
                history[cursor] = current;
                for (int i = cursor - 1; i >= 0; --i) ReadOrWrite(i, i + 1);
                for (int i = cursor + 1; i < count; ++i) ReadOrWrite(i, i - 1);
                var checksum = hash.GetHashAndReset();
                if (writing) stream.Write(checksum);
                else
                {
                    Span<byte> expected = stackalloc byte[32];
                    stream.ReadExactly(expected);
                    Require(expected.SequenceEqual(checksum) && stream.ReadByte() == -1);
                    document.InstallProjectHistory(new List<Snapshot>(history), cursor);
                    allocated.Clear();
                }

                void ReadOrWrite(int index, int neighbor)
                {
                    Snapshot original = writing ? document.Hist[index] : null;
                    var adjacent = history[neighbor];
                    var step = new Snapshot { Name = Text(original?.Name), Cur = Int(original?.Cur ?? 0) };
                    // Equal revisions may change selection and active layer only, so
                    // a file cannot label a pixel change as clean by forging a revision.
                    if (Flag(writing && original.Revision == document.Hist[neighbor].Revision))
                    {
                        step.W = adjacent.W; step.H = adjacent.H; step.Ls = adjacent.Ls;
                        step.PrintProfile = adjacent.PrintProfile; step.Revision = adjacent.Revision;
                    }
                    else
                    {
                        step.Revision = index;
                        step.W = Int(original?.W ?? 0); step.H = Int(original?.H ?? 0);
                        int layers = Int(original?.Ls.Count ?? 0);
                        var limits = Ora.ImportLimits.Default;
                        Require(step.W > 0 && step.H > 0 && step.W <= limits.MaxSide && step.H <= limits.MaxSide &&
                                layers > 0 && layers <= limits.MaxLayers &&
                                (long)step.W * step.H <= limits.MaxExpandedPixels / layers);
                        step.PrintProfile = Shared(original?.PrintProfile, Profile);
                        step.Ls = new List<LState>(layers);
                        var seen = new HashSet<long>();
                        for (int l = 0; l < layers; ++l)
                        {
                            var layer = LayerState(original?.Ls[l], step.W, step.H);
                            Require(seen.Add(layer.EditIdentity));
                            step.Ls.Add(layer);
                        }
                    }
                    Require((uint)step.Cur < (uint)step.Ls.Count);
                    step.Mask = Mask(original?.Mask, step.W * step.H);
                    history[index] = step;
                }
            }
            finally
            {
                // Never dispose a bitmap owned by the primary stack on parse failure.
                foreach (var bitmap in allocated) bitmap.Dispose();
            }
        }

        private LState LayerState(LState source, int width, int height)
        {
            int identity = 0;
            if (writing && !writtenLayers.TryGetValue(source.EditIdentity, out identity))
            {
                identity = writtenLayers.Count;
                writtenLayers.Add(source.EditIdentity, identity);
            }
            identity = Int(identity);
            if (!writing)
            {
                Require((uint)identity <= (uint)readLayers.Count);
                if (identity == readLayers.Count) readLayers.Add(Layer.NewEditIdentity());
            }
            var state = new LState
            {
                EditIdentity = writing ? source.EditIdentity : readLayers[identity],
                Name = Text(source?.Name), Vis = Flag(source?.Vis ?? false),
                Op = BitConverter.Int32BitsToSingle(Int(BitConverter.SingleToInt32Bits(source?.Op ?? 0))),
                Bl = (BlendMode)Int((int)(source?.Bl ?? 0)), RasterMaskEnabled = Flag(source?.RasterMaskEnabled ?? false),
                RasterMask = Mask(source?.RasterMask, width * height),
                Settings = Shared(source?.Settings, Settings)
            };
            Require(state.Op is >= 0 and <= 1 && Enum.IsDefined(state.Bl) && state.Settings != null);
            if (Flag(source?.Ink != null))
            {
                state.Ink = Shared(source?.Ink, ink =>
                {
                    int length = Int(ink == null ? 0 : ink.ByteCount + 20);
                    Require(length == width * height + 20 || length == (width * height + 7) / 8 + 20);
                    Charge(length);
                    var bytes = new byte[length];
                    using var buffer = new MemoryStream(bytes, writable: true);
                    if (writing) ink.Write(buffer);
                    Bytes(bytes);
                    return writing ? ink : CompactInkRaster.Read(buffer, length, width, height);
                });
                Require(state.Ink != null && state.Ink.Width == width && state.Ink.Height == height);
            }
            else
            {
                state.Img = Shared(source?.Img, image => Pixels(image, width, height));
                Require(state.Img != null && state.Img.Width == width && state.Img.Height == height);
            }
            ValidateSettings(state.Settings, width, height, state.Ink);
            return state;
        }

        private static void ValidateSettings(LayerSettings settings, int w, int h, CompactInkRaster ink)
        {
            bool clipped = settings.ClippedCoverage != ClippedCoverage.None;
            Require(settings.ValidFolderAncestry() && LayerVisibilityPresets.Valid(settings) && Enum.IsDefined(settings.ColorLabel) &&
                Enum.IsDefined(settings.ClippedCoverage) && (!clipped || (ink?.Depth == 8 && settings.Clipped)) &&
                (settings.ComicPanels == null || settings.ComicPanels.IsValid(w, h)) &&
                (settings.Adjustment == null || Valid(settings.Adjustment)) &&
                (settings.LayerEffect == null || Valid(settings.LayerEffect)) &&
                (settings.EffectStack == null || (settings.Adjustment == null && !clipped && settings.EffectStack.IsValid())));
            int sources = (settings.Adjustment != null ? 1 : 0) + (settings.Text != null ? 1 : 0) +
                (settings.Shape != null ? 1 : 0) + (settings.ComicPanels != null ? 1 : 0) +
                (settings.VectorInk != null ? 1 : 0) + (settings.Artwork != null ? 1 : 0) + (ink != null ? 1 : 0);
            Require(sources <= 1 && (settings.VectorInk?.IsValid() ?? true) && (settings.Artwork?.IsValid() ?? true));
            static bool Valid(LiveAdjustment value) =>
                !string.IsNullOrEmpty(value.Effect) && Ora.ValidAdjustment(value);
        }

        private LayerSettings Settings(LayerSettings value)
        {
            byte[] bytes = Metadata(writing ? JsonSerializer.SerializeToUtf8Bytes(value, Json) : null, 750000);
            return writing ? value : JsonSerializer.Deserialize<LayerSettings>(bytes, Json)
                ?? throw new InvalidDataException("Missing historical layer settings.");
        }

        private CmykPrintProfile Profile(CmykPrintProfile profile)
        {
            string name = Text(profile?.Name);
            int size = Int(profile == null ? 0 : profile.Data.Length);
            Require(size is >= 132 and <= CmykPrintProfile.MaxBytes);
            Charge(size);
            byte[] buffer = writing ? profile.Data.ToArray() : new byte[size];
            Bytes(buffer);
            return writing ? profile : new CmykPrintProfile(name, buffer);
        }

        private unsafe Bitmap Pixels(Bitmap image, int width, int height)
        {
            Charge((long)width * height * 4);
            if (!writing)
            {
                image = Px.Make(width, height);
                allocated.Add(image);
            }
            Require(image.Width == width && image.Height == height);
            var bits = image.LockBits(new Rectangle(0, 0, width, height),
                writing ? ImageLockMode.ReadOnly : ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < height; ++y)
                    Bytes(new Span<byte>((byte*)bits.Scan0 + (long)y * bits.Stride, width * 4));
            }
            finally { image.UnlockBits(bits); }
            return image;
        }

        private byte[] Mask(byte[] value, int size)
        {
            var result = Shared(value, data =>
            {
                Charge(size);
                if (!writing) data = new byte[size];
                Require(data.Length == size);
                Bytes(data);
                return data;
            });
            Require(result == null || result.Length == size);
            return result;
        }

        private void Seed(object value)
        {
            if (writing && value != null) ids.TryAdd(value, blobs.Count);
            blobs.Add(value);
        }

        // -1 = null, Count = next inline blob, otherwise a typed, backward reference.
        private T Shared<T>(T value, Func<T, T> transfer) where T : class
        {
            int id = -1;
            if (writing && value != null && !ids.TryGetValue(value, out id)) id = blobs.Count;
            id = Int(id);
            if (id == -1) return null;
            Require((uint)id <= (uint)blobs.Count);
            if (id == blobs.Count) Seed(transfer(value));
            return blobs[id] as T ?? throw new InvalidDataException("Invalid project history reference.");
        }

        private void Charge(long bytes)
        {
            if ((pixelBudget -= bytes) < 0)
                throw new InvalidDataException("GMPDT project history exceeds the 1 GiB resource budget.");
        }

        private string Text(string value)
        {
            var data = Metadata(writing ? Utf8.GetBytes(value ?? "") : null, 65536);
            return writing ? value : Utf8.GetString(data);
        }

        private byte[] Metadata(byte[] value, int max)
        {
            int size = Int(value?.Length ?? 0);
            Require((uint)size <= (uint)max && (metadataBudget -= size) >= 0);
            if (!writing) value = new byte[size];
            Bytes(value);
            return value;
        }

        private bool Flag(bool value)
        {
            int flag = Int(value ? 1 : 0);
            Require(flag is 0 or 1);
            return flag != 0;
        }

        private int Int(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            if (writing) BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            Bytes(bytes);
            return BinaryPrimitives.ReadInt32LittleEndian(bytes);
        }

        private void Bytes(Span<byte> bytes)
        {
            if (writing) stream.Write(bytes);
            else stream.ReadExactly(bytes);
            hash.AppendData(bytes);
        }
    }
}
