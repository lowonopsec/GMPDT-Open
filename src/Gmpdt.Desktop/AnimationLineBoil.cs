// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace PaintClone;

internal readonly record struct LineBoilSettings(int Count, int Fps, double Amount, double Scale, int Seed, bool Outline)
{
    internal int Delay => (int)Math.Round(1000d / Fps);

    internal void Validate()
    {
        if (Count is < 2 or > 12 || Fps is < 1 or > 30 ||
            !double.IsFinite(Amount) || Amount is < 0 or > 12 ||
            !double.IsFinite(Scale) || Scale is < 6 or > 180)
            throw new ArgumentOutOfRangeException(nameof(LineBoilSettings), "Invalid line boil settings.");
    }
}

/// <summary>Spatially coherent jitter sampled from a periodic seeded displacement field.</summary>
internal static class LineBoil
{
    internal static int[] Render(int[] source, int width, int height, LineBoilSettings settings, int frame,
        CancellationToken token)
    {
        settings.Validate();
        if (frame < 0) throw new ArgumentOutOfRangeException(nameof(frame));
        token.ThrowIfCancellationRequested();
        if (settings.Amount == 0) return (int[])source.Clone();

        double phase = Math.Tau * (frame % settings.Count) / settings.Count;
        double cosine = Math.Cos(phase), sine = Math.Sin(phase);
        int cell = (int)Math.Round(settings.Scale);
        int columns = width / cell + 2, rows = height / cell + 2;
        var offsetX = new float[columns * rows];
        var offsetY = new float[columns * rows];
        for (int gy = 0; gy < rows; gy++)
        {
            token.ThrowIfCancellationRequested();
            for (int gx = 0; gx < columns; gx++)
            {
                int i = gy * columns + gx;
                offsetX[i] = (float)(Hash(gx, gy, settings.Seed, 0) * cosine + Hash(gx, gy, settings.Seed, 1) * sine);
                offsetY[i] = (float)(Hash(gx, gy, settings.Seed, 2) * cosine + Hash(gx, gy, settings.Seed, 3) * sine);
            }
        }
        var weights = new double[cell];
        for (int i = 0; i < cell; i++)
        {
            double t = i / (double)cell;
            weights[i] = t * t * (3 - 2 * t);
        }

        int reach = Math.Max(1, (int)Math.Ceiling(settings.Amount * 1.5));
        int[] result = new int[source.Length];
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            double ty = weights[y % cell];
            int row = (y / cell) * columns, start = y * width;
            int above = Math.Max(0, y - reach) * width, below = Math.Min(height - 1, y + reach) * width;
            for (int x = 0; x < width; x++)
            {
                int p = start + x;
                double strength = settings.Amount;
                if (settings.Outline)
                {
                    int contrast = Math.Max(Difference(source[p], source[start + Math.Max(0, x - reach)]),
                        Difference(source[p], source[start + Math.Min(width - 1, x + reach)]));
                    contrast = Math.Max(contrast, Math.Max(Difference(source[p], source[above + x]),
                        Difference(source[p], source[below + x])));
                    strength *= Math.Min(1, contrast / 64d);
                    if (strength == 0) { result[p] = source[p]; continue; }
                }
                int node = row + x / cell;
                double tx = weights[x % cell];
                double dx = Interpolate(offsetX, node, columns, tx, ty) * strength;
                double dy = Interpolate(offsetY, node, columns, tx, ty) * strength;
                result[p] = Sample(source, width, height, x + dx, y + dy);
            }
        }
        return result;
    }

    private static int Difference(int a, int b)
    {
        int aa = Alpha(a), ab = Alpha(b), alpha = Math.Min(aa, ab);
        if (alpha == 0) return Math.Abs(aa - ab);
        int r = Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255));
        int g = Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255));
        int blue = Math.Abs((a & 255) - (b & 255));
        return Math.Max(Math.Abs(aa - ab), Math.Max(r, Math.Max(g, blue)) * alpha / 255);
    }

    private static double Hash(int x, int y, int seed, int channel)
    {
        unchecked
        {
            uint n = (uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca6bu ^
                (uint)seed * 0xc2b2ae35u ^ (uint)(channel + 1) * 0x27d4eb2fu;
            n = (n ^ (n >> 16)) * 0x7feb352du;
            n = (n ^ (n >> 15)) * 0x846ca68bu;
            return ((n ^ (n >> 16)) >> 8) / 8388607.5 - 1;
        }
    }

    private static double Interpolate(float[] values, int i, int stride, double x, double y)
    {
        double top = values[i] + (values[i + 1] - values[i]) * x;
        double bottom = values[i + stride] + (values[i + stride + 1] - values[i + stride]) * x;
        return top + (bottom - top) * y;
    }

    private static int Alpha(int pixel) => (int)((uint)pixel >> 24);

    private static int Sample(int[] pixels, int width, int height, double x, double y)
    {
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        int ix = (int)x, iy = (int)y;
        int right = Math.Min(width - 1, ix + 1), bottom = Math.Min(height - 1, iy + 1);
        int a = pixels[iy * width + ix], b = pixels[iy * width + right];
        int c = pixels[bottom * width + ix], d = pixels[bottom * width + right];
        if (a == b && a == c && a == d) return a;
        double tx = x - ix, ty = y - iy;
        double wa = Alpha(a) * (1 - tx) * (1 - ty), wb = Alpha(b) * tx * (1 - ty);
        double wc = Alpha(c) * (1 - tx) * ty, wd = Alpha(d) * tx * ty;
        double sum = wa + wb + wc + wd;
        int alpha = (int)Math.Round(sum);
        if (alpha == 0) return 0;
        int Channel(int shift) => (int)Math.Round(
            (((a >> shift) & 255) * wa + ((b >> shift) & 255) * wb +
             ((c >> shift) & 255) * wc + ((d >> shift) & 255) * wd) / sum);
        return (alpha << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}

public sealed partial class AnimationTimeline
{
    internal static AnimationTimeline RenderLineBoil(EffectTweenSource source, LineBoilSettings settings, CancellationToken token)
    {
        settings.Validate();
        ValidateCanvas(source.Width, source.Height, settings.Count);
        var staged = new AnimationTimeline();
        try
        {
            for (int i = 0; i < settings.Count; i++)
            {
                int[] pixels = LineBoil.Render(source.Pixels, source.Width, source.Height, settings, i, token);
                var frame = Px.Make(source.Width, source.Height);
                try { Px.Set(frame, pixels); staged.frames.Add(NewFrame(frame, settings.Delay)); }
                catch { frame.Dispose(); throw; }
            }
            return staged;
        }
        catch
        {
            staged.Dispose();
            throw;
        }
    }

    internal int AppendLineBoil(AnimationTimeline staged)
    {
        ArgumentNullException.ThrowIfNull(staged);
        if (ReferenceEquals(this, staged) || staged.Count < 2)
            throw new ArgumentException("Line boil frames are incomplete.", nameof(staged));
        var size = staged[0].Image.Size;
        if (staged.Count > MaximumTweenFrames(size.Width, size.Height))
            throw new InvalidOperationException("Not enough timeline space for this loop.");
        int first = Count;
        frames.AddRange(staged.frames);
        staged.frames.Clear();
        IsModified = true;
        return first;
    }
}
