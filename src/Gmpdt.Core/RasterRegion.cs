// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PaintClone;

/// <summary>Selection-aware operations on straight ARGB raster layers.</summary>
internal static class RasterRegion
{
    internal static int[] Copy(Document document, Bitmap source, Rectangle bounds)
    {
        if (!new Rectangle(Point.Empty, source.Size).Contains(bounds))
            throw new ArgumentOutOfRangeException(nameof(bounds));
        var result = new int[checked(bounds.Width * bounds.Height)];
        var mask = document.Mask;
        var data = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bounds.Height; y++)
            {
                int start = y * bounds.Width;
                Marshal.Copy(data.Scan0 + y * data.Stride, result, start, bounds.Width);
                if (mask == null) continue;
                int index = (bounds.Y + y) * document.W + bounds.X;
                for (int x = 0; x < bounds.Width; x++)
                {
                    int coverage = mask[index + x];
                    if (coverage == 255) continue;
                    int c = result[start + x];
                    result[start + x] = coverage == 0 ? 0 : WithCoverage(c, coverage);
                }
            }
        }
        finally { source.UnlockBits(data); }
        return result;
    }

    private static int WithCoverage(int color, int amount) =>
        (color & 0xFFFFFF) | (((color >>> 24) * amount / 255) << 24);

    // Buckets composite over the destination. Edit > Fill replaces the selected pixels.
    internal static bool Bucket(Document document, int? color, byte[] region) =>
        Apply(document, color, region, color.HasValue ? "Paint Bucket" : "Eraser Bucket");

    internal static bool Replace(Document document, int color, string name) =>
        Apply(document, color, null, name);

    private static bool Apply(Document document, int? color, byte[] region, string name)
    {
        var layer = document.Active;
        bool locked = layer.Settings.AlphaLock;
        int ink = color.GetValueOrDefault();
        if (layer.Settings.Adjustment != null || (locked && (ink >>> 24) == 0)) return false;
        var bounds = document.SelBounds();
        if (bounds.IsEmpty) return false;
        if (!new Rectangle(Point.Empty, layer.Bmp.Size).Contains(bounds) ||
            (region != null && region.Length != (long)document.W * document.H))
            throw new ArgumentException("The region must fit the active layer.");
        var mask = document.Mask;
        var row = new int[bounds.Width];
        bool changed = false;
        var data = layer.Bmp.LockBits(bounds, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bounds.Height; y++)
            {
                int index = (bounds.Y + y) * document.W + bounds.X;
                if (region != null && !region.AsSpan(index, bounds.Width).ContainsAnyExcept((byte)0)) continue;
                IntPtr address = data.Scan0 + y * data.Stride;
                Marshal.Copy(address, row, 0, row.Length);
                bool write = false;
                for (int x = 0; x < row.Length; x++)
                {
                    int i = index + x;
                    if (region != null && region[i] == 0) continue;
                    int amount = mask == null ? 255 : mask[i];
                    if (amount == 0) continue;
                    int before = row[x];
                    int after;
                    if (region == null) after = ReplacePixel(before, ink, amount);
                    else if (color == null) after = WithCoverage(before, 255 - amount);
                    else after = Px.Over(before, amount == 255 ? ink : WithCoverage(ink, amount));
                    if (locked) after = Px.WithOriginalAlpha(before, after);
                    if (before == after) continue;
                    row[x] = after;
                    write = true;
                }
                if (!write) continue;
                Marshal.Copy(row, 0, address, row.Length);
                changed = true;
            }
        }
        finally { layer.Bmp.UnlockBits(data); }
        if (changed) document.Commit(name, preserveLayerAlpha: false);
        return changed;
    }

    // Interpolate premultiplied contributions, then store straight RGB. Mixing straight
    // channels with transparent black would darken the surviving edge a second time.
    private static int ReplacePixel(int before, int color, int amount)
    {
        if (amount == 255) return color;
        if (color == 0) return WithCoverage(before, 255 - amount);
        int a = (before >>> 24) * (255 - amount);
        int b = (color >>> 24) * amount;
        int total = a + b;
        if (total == 0) return before;
        int Channel(int shift) => (((before >> shift) & 255) * a + ((color >> shift) & 255) * b) / total;
        return ((total / 255) << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
