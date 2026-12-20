// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;

namespace PaintClone.FieldLab;

internal static class Disagreement
{
    internal static int Radius(Samples samples) => Math.Max(1, Math.Max(samples.Width, samples.Height) / 20);

    // Query by committee. Sum squared RGB distances across pairs of leading
    // hypotheses using n * sum(x^2) - sum(x)^2 per channel. Ignore marked and
    // transparent pixels. A full brush footprint is less sensitive to single outliers.
    internal static int Suggest(Samples samples, Atlas atlas, int[] targets)
    {
        var panel = atlas.Occupied.OrderByDescending(e => e.Score).Take(5).ToArray();
        if (panel.Length < 2) return -1;
        int radius = Radius(samples), width = samples.Width;
        long[] variance = new long[samples.Pixels.Length];
        for (int i = 0; i < variance.Length; i++)
        {
            int alpha = samples.Pixels[i] >>> 24;
            if (targets[i] != 0 || alpha == 0) continue;
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int sum = 0, squares = 0;
                foreach (var e in panel)
                {
                    int value = e.Pixels[i] >> shift & 255;
                    sum += value;
                    squares += value * value;
                }
                variance[i] += alpha * (panel.Length * squares - sum * sum);
            }
        }
        int best = -1;
        long maximum = 0;
        for (int i = 0; i < variance.Length; i++)
        {
            if (variance[i] == 0) continue;
            long score = 0;
            int x = i % width, y = i / width;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if ((uint)(x + dx) >= width || (uint)(y + dy) >= samples.Height ||
                    dx * dx + dy * dy > radius * radius) continue;
                score += variance[i + dy * width + dx];
            }
            if (score > maximum) (best, maximum) = (i, score);
        }
        return best;
    }
}
