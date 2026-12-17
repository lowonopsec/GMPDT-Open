// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace PaintClone;

// The pencil and ordinary eraser write through Graphics. Wet ink and overlapping
// ruler branches need a shared, unmasked working surface until the stroke ends.
// Save just the regions they can change and apply a feathered selection once.
internal sealed class SelectedStroke(Bitmap bitmap, byte[] selection)
{
    internal const int TileSize = 64;
    private readonly Dictionary<Rectangle, int[]> originals = new();

    internal unsafe void Capture(Rectangle area)
    {
        var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        area.Intersect(bounds);
        if (area.Width <= 0 || area.Height <= 0) return;
        for (int y = area.Top / TileSize * TileSize; y < area.Bottom; y += TileSize)
        for (int x = area.Left / TileSize * TileSize; x < area.Right; x += TileSize)
        {
            var tile = Rectangle.Intersect(bounds, new Rectangle(x, y, TileSize, TileSize));
            if (originals.ContainsKey(tile)) continue;
            var original = new int[tile.Width * tile.Height];
            var data = bitmap.LockBits(tile, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < tile.Height; row++)
                    new ReadOnlySpan<int>((byte*)data.Scan0 + (long)row * data.Stride, tile.Width)
                        .CopyTo(original.AsSpan(row * tile.Width, tile.Width));
            }
            finally { bitmap.UnlockBits(data); }
            originals.Add(tile, original);
        }
    }

    internal unsafe bool Finish(Action<Rectangle> touch)
    {
        bool changed = false;
        foreach (var (tile, original) in originals)
        {
            bool restored = false;
            var data = bitmap.LockBits(tile, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < tile.Height; y++)
                {
                    var output = (int*)((byte*)data.Scan0 + (long)y * data.Stride);
                    int offset = (tile.Y + y) * bitmap.Width + tile.X;
                    for (int x = 0; x < tile.Width; x++)
                    {
                        int before = original[y * tile.Width + x];
                        if (before == output[x]) continue;
                        int m = selection[offset + x];
                        int clipped = m == 255 ? output[x] : m == 0 ? before : Px.Lerp(before, output[x], m);
                        restored |= clipped != output[x];
                        changed |= clipped != before;
                        output[x] = clipped;
                    }
                }
            }
            finally { bitmap.UnlockBits(data); }
            if (restored) touch(tile);
        }
        return changed;
    }
}
