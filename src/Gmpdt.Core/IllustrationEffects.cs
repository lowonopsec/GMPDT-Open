// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace PaintClone;

public static partial class Fx
{
    private static IEnumerable<Effect> IllustrationTools()
    {
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Line Weight",
            Description = "Thicken or thin ink on a transparent layer. Negative values thin the lines.",
            Ps = new[] { P("Change (px)", -8, 8, 1), P("Strength %", 0, 100, 100) },
            Run = (s, w, h, p) => InkWeight(s, w, h, (int)p[0], p[1], null)
        };
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Sticker Outline",
            Description = "Draw a colored border behind opaque artwork on a transparent layer.",
            Ps = new[] { P("Width (px)", 1, 16, 4), Ink("Border", 0xffffff), P("Opacity %", 0, 100, 100) },
            Run = (s, w, h, p) => InkWeight(s, w, h, (int)p[0], p[2], (int)p[1])
        };
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Cel Shadow",
            Description = "Shade the inside of a silhouette. Set the direction toward the shaded side.",
            Ps = new[] { P("Angle", 0, 360, 60), P("Width (px)", 1, 200, 12), Ink("Shadow", 0x674780), P("Strength %", 0, 100, 55) },
            Run = (s, w, h, p) => SilhouetteLight(s, w, h, p, false)
        };
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Chromatic Edge Light",
            Description = "Light opposite edges of a transparent silhouette with two colors.",
            Ps = new[] { P("Angle",0,360,210), P("Width (px)",1,200,5), Ink("Key",0xff7dab),
                P("Strength %",0,100,75), Ink("Rim",0x58ceff) },
            Run = (s, w, h, p) => SilhouetteLight(s, w, h, p, true)
        };
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Hair Highlight",
            Description = "Add a broken arc of light across painted hair. Position is relative to the painted bounds.",
            Ps = new[] { P("Height %",0,100,34), P("Band width %",1,50,12), P("Curve %",-100,100,21),
                P("Strands",2,180,32), Ink("Light",0xffecd8), P("Strength %",0,100,70) },
            Run = HairLightBand
        };
        yield return new Effect
        {
            Cat = "Comic",
            Name = "Iris",
            Description = "Place a shaded iris with a pupil and catchlights. Start on an empty layer for easy positioning.",
            Ps = new[] { P("Center X %",0,100,50), P("Center Y %",0,100,50), P("Radius %",1,100,36),
                P("Width %",30,150,82), P("Pupil %",0,85,36), Ink("Iris",0x4286c4,1), P("Catchlight %",0,100,90) },
            Run = DrawIris
        };
    }

    // Separable alpha extrema. Never pull RGB from transparent neighbours.
    private static int[] InkWeight(int[] source, int w, int h, int delta, double strength, int? border)
    {
        int radius = Math.Abs(delta);
        bool expand = delta > 0;
        int amount = (int)Math.Round(strength * 255 / 100);
        if (radius == 0 || amount == 0) return (int[])source.Clone();
        var horizontal = new int[source.Length];
        var result = new int[source.Length];
        int Extreme(int[] pixels, int i, int step, int pos, int length)
        {
            int best = pixels[i], alpha = A(best);
            if (!expand && (pos < radius || pos + radius >= length)) return 0;
            int stop = Math.Min(radius, length - pos - 1);
            for (int t = -Math.Min(radius, pos); t <= stop; t++)
            {
                if (alpha == (expand ? 255 : 0)) break;
                int next = pixels[i + t * step], a = A(next);
                if (expand ? a > alpha : a < alpha) { best = next; alpha = a; }
            }
            return best;
        }
        RenderRows(w, h, (from, to) =>
        {
            for (int y = from; y < to; y++)
                for (int x = 0, i = y * w; x < w; x++, i++)
                    horizontal[i] = Extreme(source, i, 1, x, w);
        });
        RenderRows(w, h, (from, to) =>
        {
            for (int y = from; y < to; y++)
                for (int x = 0, i = y * w; x < w; x++, i++)
                {
                    int original = source[i], other = Extreme(horizontal, i, w, y, h);
                    int a = A(original), b = A(other);
                    if (border is int color)
                    {
                        int back = (b * amount / 255 << 24) | (color & 0xffffff);
                        result[i] = a == 255 || b == 0 ? original : Px.Over(back, original);
                    }
                    else
                    {
                        int alpha = (a * (255 - amount) + b * amount + 127) / 255;
                        result[i] = (alpha << 24) | ((a == 0 ? other : original) & 0xffffff);
                    }
                }
        });
        return result;
    }

    private static int[] SilhouetteLight(int[] s, int w, int h, double[] p, bool light)
    {
        var output = (int[])s.Clone();
        double angle = p[0] * Math.PI / 180;
        int dx = (int)Math.Round(Math.Cos(angle) * p[1]), dy = (int)Math.Round(Math.Sin(angle) * p[1]);
        int AlphaAt(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? 0 : A(s[y * w + x]);
        int Shade(int c, int tint, int coverage)
        {
            int Mix(int channel, int color) => light
                ? 255 - (255 - channel) * (255 - color) / 255 : channel * color / 255;
            int target = Pk(A(c), Mix(R(c), R(tint)), Mix(G(c), G(tint)), Mix(B(c), B(tint)));
            return Px.Lerp(c, target, (int)(coverage * p[3] / 100));
        }
        RenderRows(w, h, (from, to) =>
        {
            for (int y = from; y < to; y++)
                for (int x = 0, i = y * w; x < w; x++, i++)
                {
                    if (A(s[i]) == 0) continue;
                    int c = Shade(s[i], (int)p[2], 255 - AlphaAt(x + dx, y + dy));
                    output[i] = light ? Shade(c, (int)p[4], 255 - AlphaAt(x - dx, y - dy)) : c;
                }
        });
        return output;
    }

    private static int[] HairLightBand(int[] s, int w, int h, double[] p)
    {
        var output = (int[])s.Clone();
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
        {
            CheckRenderCancellation();
            for (int x = 0; x < w; x++)
            {
                if (A(s[y * w + x]) == 0) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = y;
            }
        }
        if (right < left) return output;
        int width = right - left + 1, height = bottom - top + 1;
        for (int x = left; x <= right; x++)
        {
            CheckRenderCancellation();
            double u = (x - left + .5) / width, arc = Math.Pow(2 * u - 1, 2);
            double phase = u * p[3] * 2 * Math.PI;
            double strand = .56 + .3 * Math.Cos(phase) + .14 * Math.Sin(phase * 2.45);
            double center = top + height * (p[0] + arc * p[2]) / 100;
            double half = Math.Max(.5, height * p[1] * strand / 200);
            for (int y = Math.Max(top, (int)(center - half)); y <= Math.Min(bottom, center + half); y++)
            {
                int i = y * w + x;
                if (A(s[i]) == 0) continue;
                double band = Math.Clamp(half - Math.Abs(y + .5 - center) + .5, 0, 1);
                int light = (s[i] & AM) | ((int)p[4] & 0xffffff);
                output[i] = Px.Lerp(s[i], light, (int)(band * strand * p[5] * 255 / 100));
            }
        }
        return output;
    }

    private static int[] DrawIris(int[] s, int w, int h, double[] p)
    {
        var output = (int[])s.Clone();
        double cx = w * p[0] / 100, cy = h * p[1] / 100;
        double ry = Math.Max(1, Math.Min(w, h) * p[2] / 100), rx = ry * p[3] / 100;
        int color = (int)p[5];
        RenderRows(w, h, (from, to) =>
        {
            for (int y = Math.Max(from, (int)(cy - ry - 1)); y < Math.Min(to, cy + ry + 1); y++)
                for (int x = Math.Max(0, (int)(cx - rx - 1)); x < Math.Min(w, cx + rx + 1); x++)
                {
                    double u = (x + .5 - cx) / rx, v = (y + .5 - cy) / ry;
                    double r = Math.Sqrt(u * u + v * v);
                    double edge = Math.Clamp(.5 + (1 - r) * Math.Min(rx, ry), 0, 1);
                    if (edge == 0) continue;
                    double value = r > .91 ? .22 : r < p[4] / 100 ? .11 :
                        .85 + .55 * v + .09 * Math.Cos(41 * Math.Atan2(v, u) + r * 3);
                    int c = Pk(255, R(color) * value, G(color) * value, B(color) * value);
                    if ((u + .34) * (u + .34) + (v + .42) * (v + .42) < .025 || (u - .42) * (u - .42) + (v - .4) * (v - .4) < .006)
                        c = Px.Lerp(c, -1, (int)(255 * p[6] / 100));
                    int i = y * w + x;
                    output[i] = Px.Over(s[i], ((int)(edge * 255) << 24) | (c & 0xffffff));
                }
        });
        return output;
    }
}
