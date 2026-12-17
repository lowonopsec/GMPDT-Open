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
    internal static bool Bucket(Document document, int? color, byte[] region, int? layerBackground = null,
        bool unpaintedOnly = false) =>
        Apply(document, color, region, color.HasValue ? "Paint Bucket" : "Eraser Bucket", layerBackground, unpaintedOnly);

    internal static bool FillEnclosed(Document document, int color, byte[] region, bool unpaintedOnly) =>
        Apply(document, color, region, "Fill Enclosed Areas", null, unpaintedOnly);

    internal static bool Replace(Document document, int color, string name) =>
        Apply(document, color, null, name);

    private static bool Apply(Document document, int? color, byte[] region, string name, int? layerBackground = null,
        bool unpaintedOnly = false)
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
        int left = bounds.Width, right = -1, top = bounds.Height, bottom = -1;
        var data = layer.Bmp.LockBits(bounds, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bounds.Height; y++)
            {
                int index = (bounds.Y + y) * document.W + bounds.X;
                if (region != null && !region.AsSpan(index, bounds.Width).ContainsAnyExcept((byte)0)) continue;
                IntPtr address = data.Scan0 + y * data.Stride;
                Marshal.Copy(address, row, 0, row.Length);
                int first = -1, last = -1;
                for (int x = 0; x < row.Length; x++)
                {
                    int i = index + x;
                    if (region != null && region[i] == 0) continue;
                    int amount = mask == null ? 255 : mask[i];
                    if (amount == 0) continue;
                    int before = row[x];
                    if (unpaintedOnly && (before >>> 24) != 0) continue;
                    int after;
                    if (region == null) after = ReplacePixel(before, ink, amount);
                    else if (color == null) after = WithCoverage(before, 255 - amount);
                    else
                    {
                        int paint = amount == 255 ? ink : WithCoverage(ink, amount);
                        after = layerBackground is int background && region[i] == FloodGapClosing.InkEdge
                            ? UnderInk(before, background, paint) : Px.Over(before, paint);
                    }
                    if (locked) after = Px.WithOriginalAlpha(before, after);
                    if (before == after) continue;
                    row[x] = after;
                    if (first < 0) first = x;
                    last = x;
                }
                if (first < 0) continue;
                Marshal.Copy(row, first, address + first * sizeof(int), last - first + 1);
                left = Math.Min(left, first);
                right = Math.Max(right, last);
                top = Math.Min(top, y);
                bottom = y;
            }
        }
        finally { layer.Bmp.UnlockBits(data); }
        if (bottom < 0) return false;
        // Alpha lock was applied inline. Compact ink and editable objects can
        // still change outside the painted rectangle during commit.
        var settings = layer.Settings;
        bool tracked = layer.Ink == null && !layer.HasClippedCoverage && settings.Text == null && settings.Shape == null &&
            settings.ComicPanels == null && settings.VectorInk == null;
        if (tracked)
            document.Touch(new Rectangle(bounds.X + left, bounds.Y + top, right - left + 1, bottom - top + 1));
        document.Commit(name, preserveLayerAlpha: false, brushRegionsTracked: tracked);
        return true;
    }

    // For ink on transparency the original pixel can be composited directly.
    // On opaque paper, estimate the largest possible paper contribution in all
    // three channels and replace only that part, preserving solid black lines.
    private static int UnderInk(int before, int paper, int paint)
    {
        if ((paper >>> 24) == 0) return Px.Over(paint, before);
        if ((paper >>> 24) != 255 || (before >>> 24) != 255) return before;
        int share = 255;
        for (int shift = 0; shift < 24; shift += 8)
        {
            int p = (paper >> shift) & 255, c = (before >> shift) & 255;
            if (c < p) share = Math.Min(share, 255 * c / p);
            if (c > p) share = Math.Min(share, 255 * (255 - c) / (255 - p));
        }
        int replacement = Px.Over(paper, paint);
        int result = 255 << 24;
        for (int shift = 0; shift < 24; shift += 8)
        {
            int delta = ((replacement >> shift) & 255) - ((paper >> shift) & 255);
            result |= (((before >> shift) & 255) + delta * share / 255) << shift;
        }
        return result;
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
