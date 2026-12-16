// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace PaintClone;

internal static class FloodGapClosing
{
    private const byte Wall = 1, Bridge = 2, Inside = 255;
    // A separate tag lets the active-layer bucket preserve ink on expanded edges.
    internal const byte InkEdge = 254;

    internal static byte[] FindRegion(int[] pixels, int width, int height, int x, int y,
        int tolerance, bool contiguous, int gapSize, int expansion = 0, bool lineArt = false, bool paint = false)
    {
        gapSize = contiguous ? Math.Clamp(gapSize, 0, 32) : 0;
        expansion = Math.Clamp(expansion, 0, 8);
        if ((uint)x >= width || (uint)y >= height) return new byte[pixels.Length];
        int start = y * width + x;
        int seed = pixels[start], threshold = Px.ToleranceThreshold(tolerance);
        // An eraser can leave invisible RGB in transparent pixels. For painting on
        // empty space those pixels are alike. Keep the wand's exact RGBA matching.
        bool transparent = paint && (seed >>> 24) == 0;
        if (!lineArt && (tolerance >= 100 || (!transparent && gapSize == 0 && expansion == 0)))
            return Px.Flood(pixels, width, height, x, y, tolerance, contiguous);
        // Reuse one byte per pixel for both flood work and the returned mask.
        var mask = new byte[pixels.Length];
        for (int i = 0; i < mask.Length; i++)
        {
            bool open = lineArt ? (pixels[i] >>> 24) <= threshold
                : (transparent && (pixels[i] >>> 24) == 0) || Px.MatchesColor(pixels[i], seed, threshold);
            mask[i] = open ? (contiguous ? (byte)0 : Inside) : Wall;
        }
        if (lineArt && (mask[start] == Wall || !mask.AsSpan().Contains(Wall))) return null;
        if (contiguous)
        {
            if (gapSize > 0) CloseBreaks(mask, width, height, gapSize, start);
            Px.FloodRuns(mask, width, start);
        }

        // Grow only into real line pixels. Never dilate into matching background
        // across a thin stroke, or flood again from the other side of a bridge.
        for (int step = 1; step <= expansion; step++)
        {
            bool changed = false;
            byte previous = (byte)(Inside - step + 1);
            for (int row = 0; row < mask.Length; row += width)
            {
                int left = mask.AsSpan(row, width).IndexOf(Wall);
                if (left < 0) continue;
                int right = mask.AsSpan(row, width).LastIndexOf(Wall);
                for (int column = left; column <= right; column++)
                {
                    int i = row + column;
                    if (mask[i] != Wall || !Touches(i, column, previous, step > 1)) continue;
                    mask[i] = (byte)(previous - 1);
                    changed = true;
                }
            }
            if (!changed) break;
        }
        // Paint up to a virtual seam, but never use it to grow the fill.
        // The wand and eraser continue to exclude the seam itself.
        for (int i = 0; i < mask.Length; i++)
        {
            byte value = mask[i];
            if (value == 0 || value == Inside) continue;
            if (value == Bridge && paint && Touches(i, i % width, Inside, false)) continue;
            mask[i] = value <= Bridge ? (byte)0 : InkEdge;
        }
        if (paint && gapSize != 0) mask.AsSpan().Replace(Bridge, Inside);
        return mask;

        bool Touches(int index, int column, byte tag, bool checkSlope)
        {
            int first = column == 0 ? 0 : -1, last = column == width - 1 ? 0 : 1;
            int strength = checkSlope ? Contrast(pixels[index]) : 0;
            bool softNeighbor = false, outside = false;
            for (int row = index >= width ? index - width : index; row <= Math.Min(index + width, mask.Length - 1); row += width)
                for (int k = row + first; k <= row + last; k++)
                {
                    outside |= mask[k] == 0 || mask[k] == Bridge;
                    if (mask[k] != tag) continue;
                    if (!checkSlope || strength >= Contrast(pixels[k])) return true;
                    softNeighbor |= lineArt && (pixels[k] >>> 24) < 128;
                }
            // A tiny opacity dip at a pinched corner can otherwise leave a
            // bright speck. Keep the descending edge next to open space intact.
            return softNeighbor && !outside;
        }

        int Contrast(int pixel)
        {
            if (lineArt || (seed >>> 24) == 0) return pixel >>> 24;
            int distance = 0;
            for (int shift = 0; shift < 32; shift += 8)
                distance = Math.Max(distance, Math.Abs(((pixel >> shift) & 255) - ((seed >> shift) & 255)));
            return distance;
        }
    }

    private static void CloseBreaks(byte[] mask, int width, int height, int limit, int seed)
    {
        // Reuse a bounded work list when checking whether two ends already join.
        const byte Visiting = 3;
        const int padding = 6;
        int[] nearby = null;

        // Look out from exposed ends and cap corners, not every pair of opposite
        // walls in a narrow channel. Only original ink can support a connection.
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            int left = mask.AsSpan(row, width).IndexOf(Wall);
            if (left < 0) continue;
            int right = mask.AsSpan(row, width).LastIndexOf(Wall);
            for (int x = left; x <= right; x++)
            {
                if (mask[row + x] != Wall) continue;
                Search(x, y, 1, 0);
                Search(x, y, 0, 1);
                Search(x, y, 1, 1);
                Search(x, y, -1, 1);
            }
        }

        bool Ink(int x, int y) => (uint)x < width && (uint)y < height && mask[y * width + x] == Wall;

        bool Faces(int x, int y, int dx, int dy)
        {
            if (Ink(x + dx, y + dy) || !Ink(x - dx, y - dy)) return false;
            // A diagonal across a parallel-sided slot is not a broken stroke.
            if (dx != 0 && dy != 0) return !Ink(x + dx, y) && !Ink(x, y + dy);
            return !Ink(x - dy, y + dx) || !Ink(x + dy, y - dx);
        }

        void Search(int x, int y, int dx, int dy)
        {
            if (!Faces(x, y, dx, dy)) return;
            for (int n = 2; n <= limit + 1; n++)
            {
                int bx = x + dx * n, by = y + dy * n;
                if ((uint)bx >= width || (uint)by >= height) return;
                if (Ink(bx, by))
                {
                    Connect(bx, by);
                    return;
                }
                // Hand-drawn ends are often slightly offset. Check both sides
                // of the axis and connect the closest compatible pair only.
                if (dx != 0 && dy != 0) continue;
                for (int offset = 1; offset <= n / 2; offset++)
                    if (Connect(bx + dy * offset, by + dx * offset) ||
                        Connect(bx - dy * offset, by - dx * offset)) return;

                bool Connect(int endX, int endY)
                {
                    if (!Ink(endX, endY) || !Faces(endX, endY, -dx, -dy)) return false;
                    // Single-stroke tips are unambiguous, even on a small loop.
                    bool thin = !Ink(x - dy, y + dx) && !Ink(x + dy, y - dx)
                        && !Ink(endX - dy, endY + dx) && !Ink(endX + dy, endY - dx);
                    if (!thin && AlreadyJoined(x, y, endX, endY)) return false;
                    int shift = 0;
                    if (dy == 0 && y == endY)
                        shift = CenterSeam(x, y, endX, endY, 0, 1, n) * width;
                    else if (dx == 0 && x == endX)
                        shift = CenterSeam(x, y, endX, endY, 1, 0, n);
                    int PointAt(int k) => shift +
                        ((y * (n - k) + endY * k + n / 2) / n) * width +
                        (x * (n - k) + endX * k + n / 2) / n;
                    for (int k = 1; k < n; k++)
                    {
                        int i = PointAt(k);
                        if (i == seed || mask[i] == Wall) return false;
                    }
                    for (int k = 1; k < n; k++) mask[PointAt(k)] = Bridge;
                    return true;
                }
            }
        }

        // Do not cut the tip off a V or seal a thin pocket at a stroke junction.
        // Connections elsewhere on the canvas (e.g. around a circle) don't count.
        bool AlreadyJoined(int x, int y, int bx, int by)
        {
            int left = Math.Max(0, Math.Min(x, bx) - padding), right = Math.Min(width - 1, Math.Max(x, bx) + padding);
            int top = Math.Max(0, Math.Min(y, by) - padding), bottom = Math.Min(height - 1, Math.Max(y, by) + padding);
            int side = limit + 2 + 2 * padding;
            nearby ??= new int[side * side];
            int start = y * width + x, target = by * width + bx;
            nearby[0] = start;
            mask[start] = Visiting;
            int count = 1;
            for (int next = 0; next < count && mask[target] != Visiting; next++)
            {
                int index = nearby[next], px = index % width, py = index / width;
                for (int row = Math.Max(top, py - 1); row <= Math.Min(bottom, py + 1); row++)
                    for (int col = Math.Max(left, px - 1); col <= Math.Min(right, px + 1); col++)
                    {
                        int i = row * width + col;
                        if (mask[i] != Wall) continue;
                        mask[i] = Visiting;
                        nearby[count++] = i;
                    }
            }
            bool joined = mask[target] == Visiting;
            for (int i = 0; i < count; i++) mask[nearby[i]] = Wall;
            return joined;
        }

        // The two edges of a thick pen can both propose a bridge. Put them on
        // the same centerline so they cannot trap an unpaintable white strip.
        int CenterSeam(int x, int y, int bx, int by, int sx, int sy, int length)
        {
            int low = 0, high = 0;
            while (low > -32 && OpenAcross(low - 1)) low--;
            while (high < 32 && OpenAcross(high + 1)) high++;
            return low + (high - low) / 2;

            bool OpenAcross(int offset)
            {
                int ax = x + offset * sx, ay = y + offset * sy;
                if (!Ink(ax, ay) || !Ink(bx + offset * sx, by + offset * sy)) return false;
                for (int k = 1; k < length; k++)
                    if (Ink(ax + k * sy, ay + k * sx)) return false;
                return true;
            }
        }
    }
}
