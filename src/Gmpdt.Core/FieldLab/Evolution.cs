// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace PaintClone.FieldLab;

internal sealed record Elite(Genome Genome, int[] Pixels, int Change, int Detail, double Error, double Score)
{
    internal int Cell => (Change < 48 ? 0 : Change < 86 ? 1 : 2) + 3 * (Detail < 8 ? 0 : Detail < 24 ? 1 : 2);
}

internal sealed record Atlas(Elite?[] Cells, Schedule Schedule, int Evaluated, int Crossovers)
{
    internal IEnumerable<Elite> Occupied => Cells.OfType<Elite>();
    internal Elite Best => Occupied.MaxBy(e => e.Score)!;
}

internal enum Strategy { Evolve, Random, NoFit }

/// <summary>Seeded tree GP with one incumbent per measured behavior. All search
/// state belongs to one request. The caller publishes only a complete atlas.</summary>
internal sealed class Evolution
{
    private readonly Samples samples;
    private readonly Guidance guide;
    private readonly int limit;
    private readonly int[] tones;
    private readonly Elite?[] cells = new Elite?[9];
    private readonly List<int> occupied = new(9);
    private uint state;

    private static readonly Ink[] Pigments =
    [
        new(0x151932, 0xffba76), new(0x20384e, 0x98ffda), new(0x52164d, 0xffe7ce),
        new(0x132542, 0xec6082), new(0x47243a, 0xbfe3ff), new(0x68313e, 0xf5ef92),
        new(0x14362c, 0xfff7e3), new(0x11131f, 0xe2dcff), new(0x492c71, 0x39e7ca)
    ];

    private Evolution(Samples samples, int[] targets, int limit, uint seed)
    {
        if (limit is < 1 or > Field.MaxCost) throw new ArgumentOutOfRangeException(nameof(limit));
        this.samples = samples;
        guide = new Guidance(samples, targets);
        this.limit = limit;
        state = seed == 0 ? 0x9e3779b9 : seed;
        tones = new int[samples.Pixels.Length];
    }

    internal static Atlas Search(Samples samples, int[] targets, int limit, uint seed,
        Genome? parent = null, int budget = 384, Schedule schedule = Schedule.Auto,
        Strategy strategy = Strategy.Evolve, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        if (Math.Max(samples.Width, samples.Height) > Samples.MaxEdge)
            throw new ArgumentException("Use a bounded search grid.");
        if (budget is < 1 or > 2048) throw new ArgumentOutOfRangeException(nameof(budget));
        if (parent != null && (parent.Root.Cost > limit || parent.Root.Depth > Field.MaxDepth))
            throw new ArgumentException("Parent exceeds the field budget.");
        return new Evolution(samples, targets, limit, seed).Run(parent, budget, schedule, strategy, cancel);
    }

    private Atlas Run(Genome? parent, int budget, Schedule schedule, Strategy strategy, CancellationToken cancel)
    {
        var engine = new FieldEvaluator(samples, schedule, cancel);
        int crossovers = 0;
        for (int trial = 0; trial < budget; trial++)
        {
            cancel.ThrowIfCancellationRequested();
            Genome candidate;
            if (trial == 0 && parent != null) candidate = parent;
            else if (strategy == Strategy.Random || trial < 20 || Pick(6) == 0)
                candidate = new(BoundedTree(), Pigments[Pick(Pigments.Length)]);
            else
            {
                var source = parent != null && Pick(3) == 0 ? parent : PickElite();
                int cut = Pick(source.Root.Count);
                bool cross = Pick(3) == 0;
                var donor = cross ? PickElite().Root : Tree(1 + Pick(4));
                var graft = cross ? donor.At(Pick(donor.Count)) : donor;
                Field child = source.Root.Replace(cut, graft);
                if (child.Depth > Field.MaxDepth || child.Cost > limit) child = BoundedTree();
                else if (cross) crossovers++;
                candidate = new(child, Pick(4) == 0 ? Pigments[Pick(Pigments.Length)] : source.Ink);
            }
            var z = engine.Run(candidate.Root);
            if (guide.Count > 0 && strategy != Strategy.NoFit)
                candidate = candidate with { Ink = guide.Fit(z, candidate.Ink) };
            var item = Assess(candidate, z);
            int cell = item.Cell;
            if (cells[cell] is { } previous && previous.Score >= item.Score) continue;
            if (cells[cell] == null) occupied.Add(cell);
            cells[cell] = item;
        }
        // Scoring needs the field everywhere, RGB only at marked samples.
        // Defer complete shading until we know which nine (at most) survived.
        foreach (int cell in occupied)
        {
            cancel.ThrowIfCancellationRequested();
            var item = cells[cell]!;
            int[] pixels = new int[samples.Pixels.Length];
            engine.Render(item.Genome, pixels);
            cells[cell] = item with { Pixels = pixels };
        }
        cancel.ThrowIfCancellationRequested();
        return new Atlas(cells, engine.Selected, budget, crossovers);
    }

    private Genome PickElite() => cells[occupied[Pick(occupied.Count)]]!.Genome;

    private Elite Assess(Genome candidate, ReadOnlySpan<float> z)
    {
        Span<int> histogram = stackalloc int[8];
        histogram.Clear();
        long change = 0, detail = 0, mass = 0, edges = 0;
        for (int i = 0; i < tones.Length; i++)
        {
            int original = samples.Pixels[i], alpha = original >>> 24;
            if (alpha == 0) continue;
            mass += alpha;
            histogram[Math.Min((int)(z[i] * 8), 7)] += alpha;
            // Measure before projection. A near-constant palette otherwise
            // collapses unrelated patterns into one bin on a hard example.
            int tone = tones[i] = (int)(255 * z[i] + .5f);
            change += alpha * Math.Abs(tone - (int)(255 * samples.Inputs[(int)Op.Luma][i] + .5f));
            if (i % samples.Width != 0) Edge(i, i - 1);
            if (i >= samples.Width) Edge(i, i - samples.Width);
        }
        int meanChange = (int)(change / Math.Max(1, mass));
        int meanDetail = (int)(detail / Math.Max(1, edges));
        long filled = 0;
        foreach (int bin in histogram) filled += Math.Min(bin * 8L, mass);
        double coverage = filled / (8d * Math.Max(1, mass));
        double error = guide.Error(default, z, candidate.Ink);
        // Favor fields using their tonal range. Once guided, fidelity dominates.
        double score = (guide.Count == 0 ? 100 : 2) * coverage - error - candidate.Root.Cost * .02;
        return new Elite(candidate, Array.Empty<int>(), meanChange, meanDetail, error, score);

        void Edge(int a, int b)
        {
            int w = Math.Min(samples.Pixels[a] >>> 24, samples.Pixels[b] >>> 24);
            detail += w * Math.Abs(tones[a] - tones[b]);
            edges += w;
        }
    }

    // xorshift32, fixed independent of framework Random and scheduling.
    private int Pick(int count)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (int)(state % (uint)count);
    }

    private Field BoundedTree()
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            Field root = Tree(2 + Pick(4));
            if (root.Cost <= limit) return root;
        }
        return new Field((Op)Pick(6));
    }

    private Field Tree(int depth)
    {
        if (depth <= 1 || Pick(6) == 0)
            return new Field(Pick(4) == 0 ? Op.Luma : (Op)Pick((int)Op.Number));
        int choice = Pick(11);
        if (choice is 2 or 3 && depth >= 3)
            return new(Op.Fract, new(Op.Multiply, Tree(depth - 2), Field.Literal(2 + Pick(11))));
        var a = Tree(depth - 1);
        return choice switch
        {
            0 => new(Op.Abs, a),
            1 => new(Op.Fract, a),
            4 => new(Op.Multiply, a, Field.Literal(.25f * (1 + Pick(12)))),
            5 => new(Op.Subtract, Field.Literal(1), a),
            _ => new((Op)((int)Op.Add + Pick(5)), a, Tree(depth - 1))
        };
    }
}
