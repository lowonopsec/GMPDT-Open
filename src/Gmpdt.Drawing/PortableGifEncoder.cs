// SPDX-License-Identifier: GPL-3.0-or-later
#if PORTABLE_AVALONIA_CODECS
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace System.Drawing
{
    /// <summary>Writes one GIF89a frame for the portable release and the animation frame muxer.</summary>
    internal static class PortableGifEncoder
    {
        public static unsafe void Write(Stream output, SKBitmap bitmap)
        {
            if (bitmap.Width is < 1 or > ushort.MaxValue || bitmap.Height is < 1 or > ushort.MaxValue ||
                bitmap.ColorType != SKColorType.Bgra8888)
                throw new ArgumentException("GIF requires a BGRA bitmap with dimensions between 1 and 65535.");

            var pixels = new ReadOnlySpan<byte>((void*)bitmap.GetPixels(), checked(bitmap.Height * bitmap.RowBytes));
            var palette = new byte[256 * 3];
            // Use exact colors while they fit, reserving index 0 for binary transparency.
            var exact = new Dictionary<int, byte>(255);
            bool quantize = false;
            for (int y = 0; y < bitmap.Height && !quantize; y++)
            {
                var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
                for (int x = 0; x < row.Length; x += 4)
                {
                    int rgb = ColorAt(row, x);
                    if (rgb < 0 || exact.ContainsKey(rgb)) continue;
                    if (exact.Count == 255)
                    {
                        quantize = true;
                        break;
                    }
                    byte index = (byte)(exact.Count + 1);
                    exact.Add(rgb, index);
                    SetColor(palette, index, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                }
            }
            PaletteMap adaptive = quantize ? BuildAdaptivePalette(pixels, bitmap.Width, bitmap.Height,
                bitmap.RowBytes, palette) : default;

            output.Write("GIF89a"u8);
            using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write((ushort)bitmap.Width);
            writer.Write((ushort)bitmap.Height);
            writer.Write(new byte[] { 0xF7, 0, 0 }); // 256-entry global color table.
            writer.Write(palette);
            writer.Write(new byte[] { 0x21, 0xF9, 4, 1, 0, 0, 0, 0 }); // Transparent index 0.
            writer.Write((byte)0x2C);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)bitmap.Width);
            writer.Write((ushort)bitmap.Height);
            writer.Write((byte)0); // Noninterlaced; global table.
            writer.Write((byte)8); // LZW minimum code size.

            var block = new byte[255];
            int blockLength = 0, buffered = 0, literals = 0;
            uint pending = 0;
            void Byte(byte value)
            {
                block[blockLength++] = value;
                if (blockLength != block.Length) return;
                writer.Write((byte)block.Length);
                writer.Write(block);
                blockLength = 0;
            }

            // Literal-only encoding with periodic dictionary resets stays at 9-bit codes.
            // This trades compression for a small, deterministic implementation.
            void Code(int code)
            {
                pending |= (uint)code << buffered;
                buffered += 9;
                while (buffered >= 8)
                {
                    Byte((byte)pending);
                    pending >>= 8;
                    buffered -= 8;
                }
            }

            Code(256);
            for (int y = 0; y < bitmap.Height; y++)
            {
                var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
                for (int x = 0; x < row.Length; x += 4)
                {
                    if (literals == 250)
                    {
                        Code(256);
                        literals = 0;
                    }
                    int rgb = ColorAt(row, x);
                    Code(rgb < 0 ? 0 : quantize ? adaptive.Index(rgb) : exact[rgb]);
                    literals++;
                }
            }

            Code(257);
            if (buffered != 0) Byte((byte)pending);
            if (blockLength != 0)
            {
                writer.Write((byte)blockLength);
                writer.Write(block, 0, blockLength);
            }
            writer.Write((byte)0);
            writer.Write((byte)0x3B);
        }

        private static int ColorAt(ReadOnlySpan<byte> row, int x) =>
            row[x + 3] < 128 ? -1 : (row[x + 2] << 16) | (row[x + 1] << 8) | row[x];

        // Preserve fine color differences in typical drawings. If a photo has more
        // distinct colors, rebuild the histogram with bounded 5-bit RGB buckets,
        // still averaging the original samples instead of using a fixed RGB cube.
        private const int HistogramLimit = 32768;
        private const int OpaqueSlots = 255;

        private static PaletteMap BuildAdaptivePalette(ReadOnlySpan<byte> pixels, int width, int height,
            int stride, byte[] palette)
        {
            var histogram = CollectColors(pixels, width, height, stride, bucketed: false);
            bool bucketed = histogram == null;
            histogram ??= CollectColors(pixels, width, height, stride, bucketed: true);
            var samples = new Sample[histogram.Count];
            int sampleIndex = 0;
            foreach (var (key, value) in histogram)
                samples[sampleIndex++] = new Sample(key, value.Weight, value.Red, value.Green, value.Blue);

            var partitions = new List<Partition>(OpaqueSlots) { Measure(samples, 0, samples.Length) };
            while (partitions.Count < OpaqueSlots)
            {
                int best = -1;
                long bestScore = 0;
                for (int i = 0; i < partitions.Count; i++)
                {
                    var part = partitions[i];
                    if (part.Count < 2 || part.Score <= bestScore) continue;
                    best = i;
                    bestScore = part.Score;
                }
                if (best < 0) break;
                var split = partitions[best];
                int cut = Split(samples, split);
                int end = split.Start + split.Count;
                partitions[best] = Measure(samples, split.Start, cut - split.Start);
                partitions.Add(Measure(samples, cut, end - cut));
            }

            var lookup = new Dictionary<int, byte>(samples.Length);
            for (int i = 0; i < partitions.Count; i++)
            {
                var part = partitions[i];
                long red = 0, green = 0, blue = 0;
                byte index = (byte)(i + 1); // Never use the transparent slot for visible pixels.
                for (int j = part.Start; j < part.Start + part.Count; j++)
                {
                    Sample sample = samples[j];
                    red += sample.Red;
                    green += sample.Green;
                    blue += sample.Blue;
                    lookup.Add(sample.Key, index);
                }
                long half = part.Weight / 2;
                SetColor(palette, index, (byte)((red + half) / part.Weight),
                    (byte)((green + half) / part.Weight), (byte)((blue + half) / part.Weight));
            }
            return new PaletteMap(lookup, bucketed);
        }

        private static Dictionary<int, Accumulator> CollectColors(ReadOnlySpan<byte> pixels,
            int width, int height, int stride, bool bucketed)
        {
            var histogram = new Dictionary<int, Accumulator>();
            for (int y = 0; y < height; y++)
            {
                var row = pixels.Slice(y * stride, width * 4);
                for (int x = 0; x < row.Length; x += 4)
                {
                    int rgb = ColorAt(row, x);
                    if (rgb < 0) continue;
                    int key = bucketed ? Bucket(rgb) : rgb;
                    ref Accumulator sample = ref CollectionsMarshal.GetValueRefOrAddDefault(histogram, key, out bool exists);
                    if (!exists && histogram.Count > HistogramLimit) return null;
                    sample.Weight++;
                    sample.Red += rgb >> 16;
                    sample.Green += (rgb >> 8) & 255;
                    sample.Blue += rgb & 255;
                }
            }
            return histogram;
        }

        // Find the weighted median on the widest channel without sorting each
        // box. Split whole channel values so nearby shades stay in adjacent boxes.
        private static int Split(Sample[] samples, Partition part)
        {
            Span<long> weights = stackalloc long[256];
            weights.Clear();
            int end = part.Start + part.Count;
            for (int i = part.Start; i < end; i++)
                weights[samples[i].Channel(part.Channel)] += samples[i].Weight;
            long seen = 0;
            int pivot = 0;
            while (pivot < 255 && (seen += weights[pivot]) * 2 < part.Weight) pivot++;
            if (seen >= part.Weight || pivot == 255) pivot--;
            int lo = part.Start, hi = end - 1;
            while (lo <= hi)
            {
                if (samples[lo].Channel(part.Channel) <= pivot) { lo++; continue; }
                (samples[lo], samples[hi]) = (samples[hi], samples[lo]);
                hi--;
            }
            return lo;
        }

        private static Partition Measure(Sample[] samples, int start, int count)
        {
            int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0;
            long weight = 0;
            for (int i = start; i < start + count; i++)
            {
                Sample s = samples[i];
                int r = s.Channel(0), g = s.Channel(1), b = s.Channel(2);
                r0 = Math.Min(r0, r); r1 = Math.Max(r1, r);
                g0 = Math.Min(g0, g); g1 = Math.Max(g1, g);
                b0 = Math.Min(b0, b); b1 = Math.Max(b1, b);
                weight += s.Weight;
            }
            int red = r1 - r0, green = g1 - g0, blue = b1 - b0;
            int channel = green >= red && green >= blue ? 1 : red >= blue ? 0 : 2;
            return new Partition(start, count, weight, channel, weight * Math.Max(red, Math.Max(green, blue)));
        }

        private static int Bucket(int rgb) => ((rgb >> 9) & 0x7C00) | ((rgb >> 6) & 0x03E0) | ((rgb >> 3) & 31);

        private readonly record struct PaletteMap(Dictionary<int, byte> Lookup, bool Bucketed)
        {
            public byte Index(int rgb) => Lookup[Bucketed ? Bucket(rgb) : rgb];
        }

        private struct Accumulator
        {
            public long Weight, Red, Green, Blue;
        }

        private readonly record struct Sample(int Key, long Weight, long Red, long Green, long Blue)
        {
            private readonly int rgb = ((int)(Red / Weight) << 16) | ((int)(Green / Weight) << 8) | (int)(Blue / Weight);
            public int Channel(int axis) => (rgb >> ((2 - axis) * 8)) & 255;
        }

        private readonly record struct Partition(int Start, int Count, long Weight, int Channel, long Score);

        private static void SetColor(byte[] palette, int index, byte red, byte green, byte blue)
        {
            int offset = index * 3;
            palette[offset] = red;
            palette[offset + 1] = green;
            palette[offset + 2] = blue;
        }
    }
}
#endif
