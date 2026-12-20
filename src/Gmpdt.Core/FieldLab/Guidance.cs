// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;

namespace PaintClone.FieldLab;

/// <summary>Zero is unmarked. All other entries are desired ARGB samples, never document writes.</summary>
internal sealed class Guidance
{
    private readonly Samples samples;
    private readonly int[] targets, marked;
    internal int Count => marked.Length;

    internal Guidance(Samples samples, int[] targets)
    {
        if (targets.Length != samples.Pixels.Length) throw new ArgumentException("Mismatched guide.");
        this.samples = samples;
        this.targets = (int[])targets.Clone();
        int count = 0;
        for (int i = 0; i < targets.Length; i++)
            if (Visible(i)) count++;
        marked = new int[count];
        for (int i = 0, j = 0; i < targets.Length; i++)
            if (Visible(i)) marked[j++] = i;

        bool Visible(int i) => targets[i] >>> 24 != 0 && samples.Pixels[i] >>> 24 != 0;
    }

    // Variable projection: solve the two color endpoints for each proposed field.
    // A small ridge toward the inherited palette keeps a single swatch well posed.
    internal Ink Fit(ReadOnlySpan<float> field, Ink prior)
    {
        if (Count == 0) return prior;
        const double strength = Ink.Strength;
        double ridge = Math.Max(.05, Count * .002);
        double aa = ridge, ab = 0, bb = ridge;
        Span<double> rhs = stackalloc double[6];
        for (int k = 0; k < 3; k++)
        {
            rhs[k] = ridge * (prior.Dark >> (8 * k) & 255);
            rhs[k + 3] = ridge * (prior.Light >> (8 * k) & 255);
        }
        foreach (int index in marked)
        {
            double z = field[index], a = strength * (1 - z), b = strength * z;
            int source = samples.Pixels[index];
            double w = (source >>> 24) / 255d;
            aa += w * a * a;
            ab += w * a * b;
            bb += w * b * b;
            for (int k = 0; k < 3; k++)
            {
                double y = (targets[index] >> (8 * k) & 255) - (1 - strength) * (source >> (8 * k) & 255);
                rhs[k] += w * a * y;
                rhs[k + 3] += w * b * y;
            }
        }

        int dark = 0, light = 0;
        double det = aa * bb - ab * ab;
        for (int k = 0; k < 3; k++)
        {
            double d = (bb * rhs[k] - ab * rhs[k + 3]) / det;
            double l = (aa * rhs[k + 3] - ab * rhs[k]) / det;
            // Nonnegative cross term. When the unconstrained optimum lies
            // outside the box, compare all four edge minima (including corners).
            if (d < 0 || d > 255 || l < 0 || l > 255)
            {
                double best = double.PositiveInfinity;
                for (int side = 0; side < 4; side++)
                {
                    double bound = (side % 2) * 255;
                    double x = side < 2 ? bound : Math.Clamp((rhs[k] - ab * bound) / aa, 0, 255);
                    double y = side >= 2 ? bound : Math.Clamp((rhs[k + 3] - ab * bound) / bb, 0, 255);
                    double loss = aa * x * x + bb * y * y + 2 * (ab * x * y - rhs[k] * x - rhs[k + 3] * y);
                    if (loss < best) (d, l, best) = (x, y, loss);
                }
            }
            dark |= (int)Math.Round(d) << (8 * k);
            light |= (int)Math.Round(l) << (8 * k);
        }
        return new Ink(dark, light);
    }

    internal double Error(ReadOnlySpan<int> output, ReadOnlySpan<float> field = default, Ink ink = default)
    {
        long squared = 0, weights = 0;
        foreach (int i in marked)
        {
            int w = samples.Pixels[i] >>> 24;
            weights += w;
            int pixel = output.IsEmpty ? ink.Shade(samples.Pixels[i], field[i]) : output[i];
            for (int shift = 0; shift <= 16; shift += 8)
            {
                int delta = (pixel >> shift & 255) - (targets[i] >> shift & 255);
                squared += w * delta * delta;
            }
        }
        return weights == 0 ? 0 : squared / (3d * weights);
    }
}
