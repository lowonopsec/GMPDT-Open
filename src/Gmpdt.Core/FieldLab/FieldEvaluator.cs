// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;

namespace PaintClone.FieldLab;

internal enum Schedule { Auto, Scalar, Vector }

/// <summary>One scratch column per live tree level. The field is shared by all three outputs.
/// Timing may select an implementation but never the number or order of candidates.</summary>
internal sealed class FieldEvaluator
{
    private readonly Samples samples;
    private readonly float[][] scratch = new float[Field.MaxDepth][];
    private const float Limit = 1_000_000; // CustomPixelFilter intermediate clamp
    internal Schedule Selected { get; }
    internal long ScalarTicks { get; }
    internal long VectorTicks { get; }

    internal FieldEvaluator(Samples samples, Schedule schedule, CancellationToken cancel = default)
    {
        this.samples = samples;
        for (int k = 0; k < scratch.Length; k++) scratch[k] = new float[samples.Pixels.Length];
        if (schedule != Schedule.Auto) { Selected = schedule; return; }
        Selected = Schedule.Scalar;
        if (!Vector.IsHardwareAccelerated || samples.Pixels.Length < Vector<float>.Count) return;

        // Interleave schedules after warm-up to reduce order bias. Probe input
        // columns, repeats, a nonlinear fold, and an odd tail on the real grid.
        Field probe = new(Op.Max,
            new(Op.Fract, new(Op.Multiply, new(Op.Luma), Field.Literal(7))),
            new(Op.Abs, new(Op.Subtract, new(Op.X), new(Op.Red))));
        float[] reference = (float[])Evaluate(probe, 0, false).Clone();
        if (!reference.AsSpan().SequenceEqual(Evaluate(probe, 0, true))) return;
        long[] scalar = new long[5], vector = new long[5];
        for (int i = 0; i < 10; i++)
        {
            cancel.ThrowIfCancellationRequested();
            bool simd = (i & 1) != 0;
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < 3; j++) Evaluate(probe, 0, simd);
            (simd ? vector : scalar)[i / 2] = Stopwatch.GetTimestamp() - start;
        }
        Array.Sort(scalar);
        Array.Sort(vector);
        ScalarTicks = scalar[2];
        VectorTicks = vector[2];
        if (VectorTicks < ScalarTicks * .95) Selected = Schedule.Vector;
    }

    // Borrowed until the next call. Apply exactly the default q/t arithmetic
    // in the preset, including the rounding from subtracting then adding 0.5.
    internal ReadOnlySpan<float> Run(Field root)
    {
        if (root.Depth > Field.MaxDepth || root.Cost > Field.MaxCost)
            throw new ArgumentException("Field exceeds the search budget.");
        var raw = Evaluate(root, 0, Selected == Schedule.Vector);
        var result = scratch[0];
        for (int i = 0; i < raw.Length; i++)
            result[i] = Math.Clamp((raw[i] - .5f) * 2 * .5f + .5f, 0, 1);
        return result;
    }

    internal void Render(Genome genome, Span<int> output)
    {
        var z = Run(genome.Root);
        for (int i = 0; i < z.Length; i++)
            output[i] = genome.Ink.Shade(samples.Pixels[i], z[i]);
    }

    private float[] Evaluate(Field node, int level, bool simd)
    {
        var op = node.Code;
        if (op < Op.Number) return samples.Inputs[(int)op];
        var dst = scratch[level];
        if (op == Op.Number)
        {
            Array.Fill(dst, node.Number);
            return dst;
        }
        // The left subtree may reuse this level. Keep it live while evaluating the right.
        var a = Evaluate(node.A!, level, simd);
        var b = node.B == null ? a : Evaluate(node.B, level + 1, simd);
        int i = 0;
        if (simd)
        {
            int lanes = Vector<float>.Count;
            var lower = new Vector<float>(-Limit);
            var upper = new Vector<float>(Limit);
            for (; i <= dst.Length - lanes; i += lanes)
            {
                var x = new Vector<float>(a, i);
                var y = new Vector<float>(b, i);
                var value = op switch
                {
                    Op.Abs => Vector.Abs(x),
                    Op.Fract => x - Vector.Floor(x),
                    Op.Min => Vector.Min(x, y),
                    Op.Max => Vector.Max(x, y),
                    Op.Add => x + y,
                    Op.Subtract => x - y,
                    Op.Multiply => x * y,
                    _ => throw new ArgumentOutOfRangeException()
                };
                Vector.Min(Vector.Max(value, lower), upper).CopyTo(dst, i);
            }
        }
        for (; i < dst.Length; i++)
        {
            float x = a[i], y = b[i];
            dst[i] = Math.Clamp(op switch
            {
                Op.Abs => MathF.Abs(x),
                Op.Fract => x - MathF.Floor(x),
                Op.Min => Math.Min(x, y),
                Op.Max => Math.Max(x, y),
                Op.Add => x + y,
                Op.Subtract => x - y,
                Op.Multiply => x * y,
                _ => throw new ArgumentOutOfRangeException()
            }, -Limit, Limit);
        }
        return dst;
    }
}
