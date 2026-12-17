// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace PaintClone;

public static partial class Fx
{
    // Three separable box passes per channel. Retain alpha for unpremultiplication,
    // but reuse one color plane across RGB rather than keeping all four live.
    internal static int[] RollingGaussianBlur(int[] source, int width, int height, int radius, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int capacity = (int)Math.Min(height, 2L * radius + 2);
        var window = new float[checked(width * capacity)];
        var sums = new float[width];
        var alpha = new float[source.Length];
        var color = new float[source.Length];
        var result = new int[source.Length];
        for (int shift = 24; shift >= 0; shift -= 8)
        {
            var plane = shift == 24 ? alpha : color;
            for (int i = 0; i < source.Length; i++)
            {
                if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                int pixel = source[i];
                plane[i] = shift == 24 ? A(pixel) : ((pixel >> shift) & 255) * (A(pixel) / 255f);
            }

            for (int pass = 0; pass < 3; pass++)
                GaussianBoxPass(plane, width, height, radius, window, capacity, sums, token);

            for (int i = 0; i < result.Length; i++)
            {
                if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                double a = alpha[i];
                if (a < 0.5) continue;
                result[i] |= (shift == 24 ? (int)(a + 0.5) : Cl(color[i] / (a / 255.0))) << shift;
            }
        }
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void GaussianBoxPass(float[] plane, int width, int height, int radius,
        float[] window, int capacity, float[] sums, CancellationToken token)
    {
        float scale = 1f / (2 * radius + 1);
        Array.Clear(sums);
        // Every column sum must see the same float operations in the same order,
        // including repeated edge pixels. Multiplying the edge by radius changes rounding.
        for (int j = -radius; j <= radius; j++)
        {
            token.ThrowIfCancellationRequested();
            int row = Math.Clamp(j, 0, height - 1);
            if (j == -radius || (j > 0 && j < height)) FilterRow(row);
            int offset = row % capacity * width;
            for (int x = 0; x < width; x++) sums[x] += window[offset + x];
        }

        var factor = new Vector<float>(scale);
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            // One spare slot holds the next row before the outgoing one is retired.
            // Each source row is filtered before we overwrite it with its final values.
            if (y + radius + 1 < height) FilterRow(y + radius + 1);
            int entering = Math.Min(y + radius + 1, height - 1) % capacity * width;
            int leaving = Math.Max(y - radius, 0) % capacity * width;
            int output = y * width;
            int x = 0;
            if (Vector.IsHardwareAccelerated)
                for (; x <= width - Vector<float>.Count; x += Vector<float>.Count)
                {
                    var sum = new Vector<float>(sums, x);
                    (sum * factor).CopyTo(plane, output + x);
                    var delta = new Vector<float>(window, entering + x) - new Vector<float>(window, leaving + x);
                    (sum + delta).CopyTo(sums, x);
                }
            for (; x < width; x++)
            {
                plane[output + x] = sums[x] * scale;
                sums[x] += window[entering + x] - window[leaving + x];
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void FilterRow(int row)
        {
            int input = row * width;
            int output = row % capacity * width;
            float sum = 0;
            for (int j = -radius; j <= radius; j++)
                sum += plane[input + Math.Clamp(j, 0, width - 1)];
            for (int x = 0; x < width; x++)
            {
                window[output + x] = sum * scale;
                sum += plane[input + Math.Min(x + radius + 1, width - 1)] - plane[input + Math.Max(x - radius, 0)];
            }
        }
    }
}
