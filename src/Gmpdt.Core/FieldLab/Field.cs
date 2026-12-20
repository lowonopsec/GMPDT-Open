// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;

namespace PaintClone.FieldLab;

// Closed grammar. No user strings, variable addressing, loops, calls or external resources.
internal enum Op
{
    X, Y, Red, Green, Blue, Luma, East, South, Number,
    Abs, Fract, Add, Subtract, Multiply, Min, Max
}

internal sealed record Field(Op Code, Field? A = null, Field? B = null, float Number = 0)
{
    internal const int MaxDepth = 5;
    internal const int MaxCost = 21;
    internal int Depth => 1 + Math.Max(A?.Depth ?? 0, B?.Depth ?? 0);
    internal int Count => 1 + (A?.Count ?? 0) + (B?.Count ?? 0);
    // sampleG has two literals and a four-unit sample instruction.
    internal int Cost => (Code is Op.East or Op.South ? 6 : 1) + (A?.Cost ?? 0) + (B?.Cost ?? 0);

    internal static Field Literal(float value) => new(Op.Number, Number: value);

    internal Field At(int index)
    {
        if (index == 0) return this;
        int left = A!.Count;
        return index <= left ? A.At(index - 1) : B!.At(index - left - 1);
    }

    internal Field Replace(int index, Field graft)
    {
        if (index == 0) return graft;
        int left = A!.Count;
        return index <= left ? this with { A = A.Replace(index - 1, graft) }
            : this with { B = B!.Replace(index - left - 1, graft) };
    }

    internal string Formula() => Code switch
    {
        Op.X => "x", Op.Y => "y", Op.Red => "r", Op.Green => "g", Op.Blue => "b", Op.Luma => "luma",
        Op.East => "sampleG(1,0)", Op.South => "sampleG(0,1)",
        Op.Number => Format(Number),
        Op.Abs => $"abs({A!.Formula()})",
        Op.Fract => $"fract({A!.Formula()})",
        Op.Min => $"min({A!.Formula()},{B!.Formula()})",
        Op.Max => $"max({A!.Formula()},{B!.Formula()})",
        Op.Add => $"({A!.Formula()}+{B!.Formula()})",
        Op.Subtract => $"({A!.Formula()}-{B!.Formula()})",
        Op.Multiply => $"({A!.Formula()}*{B!.Formula()})",
        _ => throw new ArgumentOutOfRangeException()
    };

    internal static string Format(float n) => n.ToString("R", CultureInfo.InvariantCulture);
}

// Use byte endpoints so the hand-off is portable, editable, and reproducible.
internal readonly record struct Ink(int Dark, int Light)
{
    internal const float Strength = .84f;

    internal static float Channel(int pixel, int shift) => (pixel >> shift & 255) * (1f / 255);

    internal int Shade(int pixel, float z)
    {
        z = Math.Clamp(z, 0, 1);
        return (pixel & ~0xffffff) | (ShadeChannel(pixel, 16, z) << 16) |
            (ShadeChannel(pixel, 8, z) << 8) | ShadeChannel(pixel, 0, z);
    }

    private int ShadeChannel(int pixel, int shift, float z)
    {
        float a = Channel(Dark, shift), b = Channel(Light, shift), source = Channel(pixel, shift);
        float mapped = a + (b - a) * z;
        return (int)(Math.Clamp(source + (mapped - source) * Strength, 0, 1) * 255f + .5f);
    }
}

internal sealed record Genome(Field Root, Ink Ink)
{
    // Two mix operations, four inputs and eight operations to center, scale and shift.
    internal const int Overhead = 14;
    internal static int Limit(int pixelCount, long workBudget) =>
        (int)Math.Min(Field.MaxCost, workBudget / pixelCount / 3 - Overhead);

    internal string Formula()
    {
        string z = $"({Root.Formula()}-0.5)*2*t+q";
        string Line(string name, int shift) =>
            $"{name} = mix({name},mix({Field.Format(Ink.Channel(Ink.Dark, shift))}," +
            $"{Field.Format(Ink.Channel(Ink.Light, shift))},{z}),p)";
        return "# Field Lab   p strength   q bias   t contrast\n" +
            Line("r", 16) + "\n" + Line("g", 8) + "\n" + Line("b", 0);
    }
}

/// <summary>Freeze a bounded set of actual layer pixels at full-image coordinates.
/// A one-pixel sample always means one source pixel, even in a tiny search grid.</summary>
internal sealed class Samples
{
    internal const int MaxEdge = 128;
    internal readonly int Width, Height;
    internal readonly int[] Pixels;
    internal readonly float[][] Inputs;

    internal Samples(int[] layer, int width, int height, int edge = 96)
        : this(layer, width, height, edge, MaxEdge) { }

    // A second grid is for inspecting a single chosen genome, never for the population.
    internal static Samples Inspection(int[] layer, int width, int height) =>
        new(layer, width, height, 384, 384);

    private Samples(int[] layer, int width, int height, int edge, int maximum)
    {
        if (width <= 0 || height <= 0 || (long)width * height != layer.Length ||
            edge < 1 || edge > maximum || layer.Length > 16_777_216)
            throw new ArgumentException("Invalid Field Lab sample dimensions.");
        double scale = Math.Min(1, edge / (double)Math.Max(width, height));
        Width = Math.Max(1, (int)Math.Round(width * scale));
        Height = Math.Max(1, (int)Math.Round(height * scale));
        Pixels = new int[Width * Height];
        Inputs = new float[(int)Op.Number][];
        for (int k = 0; k < Inputs.Length; k++) Inputs[k] = new float[Pixels.Length];
        for (int y = 0, i = 0; y < Height; y++)
        for (int x = 0; x < Width; x++, i++)
        {
            int sx = (int)((2L * x + 1) * width / (2 * Width));
            int sy = (int)((2L * y + 1) * height / (2 * Height));
            int index = sy * width + sx;
            int pixel = Pixels[i] = layer[index];
            Inputs[(int)Op.X][i] = sx / (float)Math.Max(1, width - 1);
            Inputs[(int)Op.Y][i] = sy / (float)Math.Max(1, height - 1);
            float r = Inputs[(int)Op.Red][i] = Ink.Channel(pixel, 16);
            float g = Inputs[(int)Op.Green][i] = Ink.Channel(pixel, 8);
            float b = Inputs[(int)Op.Blue][i] = Ink.Channel(pixel, 0);
            Inputs[(int)Op.Luma][i] = .2126f * r + .7152f * g + .0722f * b;
            Inputs[(int)Op.East][i] = Ink.Channel(layer[sx + 1 == width ? index : index + 1], 8);
            Inputs[(int)Op.South][i] = Ink.Channel(layer[sy + 1 == height ? index : index + width], 8);
        }
    }
}
