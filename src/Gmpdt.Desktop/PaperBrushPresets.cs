// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone;

/// <summary>Original procedural paper and canvas recipes. No third-party textures are bundled.</summary>
internal static class PaperBrushPresets
{
    internal static readonly AnimeBrushCollection Collection = new("Paper & Canvas",
    [
        Make("Bristol Pencil", "Fine, even tooth for clean pencils and small details.", 8, 0, .48f, .80f, .68f),
        Make("Laid Paper Graphite", "Fine parallel ribs for graphite studies and crosshatching.", 20, 1, .77f, .67f, .56f),
        Make("Cold Press Wash", "Uneven grain for broad watercolor glazing and loose shading.", 52, 2, .83f, 1.4f, .38f),
        Make("Recycled Paper Chalk", "Coarse scattered flecks for dry chalk and distressed edges.", 34, 3, .95f, 1.5f, .51f),
        Make("Linen Dry Brush", "Fine alternating threads for dry fabric grain and impasto underpainting.", 31, 4, .88f, .90f, .75f),
        Make("Canvas Duck Scumble", "Open crosshatch for rough oil scumbling and broad texture passes.", 56, 5, .94f, 1.7f, .71f),
    ]);

    private static (BrushPreset Preset, string UseCase) Make(string name, string use, int size, int kind,
        float strength, float scale, float opacity)
    {
        const int side = 64;
        var rgba = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            double fine = Noise(x, y, side, kind);
            double coarse = SmoothNoise(x, y, 8, kind + 9);
            double lines = (Math.Cos(y * Math.Tau / 8) + 1) * .5;
            double fibers = (Math.Cos(x * Math.Tau / 8) * Math.Cos(y * Math.Tau / 8) + 1) * .5;
            double weave = Math.Min((Math.Cos(x * Math.Tau / 16) + 1) * .5,
                (Math.Cos(y * Math.Tau / 16) + 1) * .5);
            double depth = kind switch
            {
                0 => .62 + fine * .31 + coarse * .07,
                1 => .35 + lines * .36 + fine * .18 + coarse * .11,
                2 => .12 + coarse * .65 + fine * .23,
                3 => fine < .17 ? .04 + coarse * .24 : .37 + coarse * .34 + fine * .20,
                4 => .23 + fibers * .49 + fine * .20 + coarse * .08,
                _ => .21 + weave * .57 + fine * .13 + coarse * .09,
            };
            byte v = (byte)Math.Clamp((int)Math.Round(depth * 255), 0, 255);
            int index = (y * side + x) * 4;
            rgba[index] = rgba[index + 1] = rgba[index + 2] = v;
            rgba[index + 3] = 255;
        }

        var grain = new BrushPaperTexture(new BrushMaterial(side, side, rgba), Scale: scale,
            Strength: strength, MinimumDepth: .05f, Blend: BrushTextureBlend.Mask);
        return (new BrushPreset(name, DefaultSize: size, DefaultSpacing: 12, Opacity: opacity,
            DefaultHardness: kind == 2 ? 24 : 75, Advanced: new BrushAdvancedSettings(
                PressureSize: true, PressureOpacity: true, Flow: kind == 2 ? .30f : .64f, PaperTexture: grain)), use);
    }

    private static double SmoothNoise(int x, int y, int cells, int kind)
    {
        int x0 = x / 8, y0 = y / 8;
        double tx = x % 8 / 8.0, ty = y % 8 / 8.0;
        tx *= tx * (3 - 2 * tx);
        ty *= ty * (3 - 2 * ty);
        double a = Noise(x0, y0, cells, kind), b = Noise(x0 + 1, y0, cells, kind);
        double c = Noise(x0, y0 + 1, cells, kind), d = Noise(x0 + 1, y0 + 1, cells, kind);
        return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty;
    }

    private static double Noise(int x, int y, int period, int salt)
    {
        uint hash = unchecked((uint)((x % period) + 131 * (y % period) + 1487 * salt) * 0x9E3779B9u);
        hash = unchecked((hash ^ (hash >> 15)) * 0x85EBCA6Bu);
        hash ^= hash >> 13;
        return (hash & 0xFFFF) / 65535.0;
    }
}

internal static class BuiltInBrushFamilies
{
    internal static readonly AnimeBrushCollection[] Collections = [.. AnimeBrushPresets.Collections, PaperBrushPresets.Collection];
    internal static readonly BrushPreset[] All = Collections.SelectMany(group => group.Entries).Select(entry => entry.Preset).ToArray();
    private static readonly Dictionary<BrushPreset, (string Group, string Use)> Metadata = Collections
        .SelectMany(group => group.Entries.Select(entry => (entry.Preset, Data: (group.Name, entry.UseCase))))
        .ToDictionary(record => record.Preset, record => record.Data, (IEqualityComparer<BrushPreset>)ReferenceEqualityComparer.Instance);

    internal static string UseCaseFor(BrushPreset preset) =>
        preset != null && Metadata.TryGetValue(preset, out var entry) ? entry.Use : null;

    internal static string CollectionFor(BrushPreset preset) =>
        preset != null && Metadata.TryGetValue(preset, out var entry) ? entry.Group : null;
}