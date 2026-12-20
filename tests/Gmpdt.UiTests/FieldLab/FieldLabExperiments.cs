// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PaintClone;
using PaintClone.FieldLab;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FieldLabExperiments
{
    private readonly CancellationToken cancel = TestContext.Current.CancellationToken;

    [Fact]
    public void CompareAgainstStockInterpreterAndEqualBudgetSearch()
    {
        string folder = Environment.GetEnvironmentVariable("GMPDT_FIELD_LAB_REPORT");
        bool measure = !string.IsNullOrEmpty(folder);
        var runs = new List<object>();
        var timings = new List<object>();
        var queries = new List<object>();
        if (measure)
        {
            if (Directory.Exists(folder)) throw new IOException("Choose a new output folder.");
            Directory.CreateDirectory(folder);
        }
        foreach (int width in measure ? new[] { 13, 48, 96, 128 } : new[] { 48 })
        {
            int height = width * 3 / 4;
            int[] pixels = FieldLabSearchTests.Coast(width, height);
            var grid = new Samples(pixels, width, height, width);
            var genome = new Genome(new(Op.Fract, new(Op.Multiply, Field.Literal(7),
                new(Op.Add, new(Op.Luma), new(Op.Subtract, new(Op.East), new(Op.Green))))),
                new Ink(0x143552, 0xf8d59f));
            var preset = FieldLabRendererTests.Preset(genome);
            var stock = preset.Compile();
            double[] sliders = [preset.P, preset.Q, preset.T];
            var scalar = new FieldEvaluator(grid, Schedule.Scalar, cancel);
            var vector = new FieldEvaluator(grid, Schedule.Vector, cancel);
            var auto = new FieldEvaluator(grid, Schedule.Auto, cancel);
            int[] Render(FieldEvaluator engine)
            {
                int[] buffer = new int[pixels.Length];
                engine.Render(genome, buffer);
                return buffer;
            }
            Func<int[]>[] paths =
            [
                () => stock.Render(pixels, width, height, sliders, cancel),
                () => Render(scalar), () => Render(vector), () => Render(auto)
            ];
            var expected = paths[0]();
            foreach (var path in paths)
                for (int i = 0; i < 3; i++) Assert.Equal(expected, path());

            if (!measure) continue;
            for (int sample = 0; sample < 25; sample++)
            for (int k = 0; k < paths.Length; k++)
            {
                int path = (sample + k) % paths.Length;
                long start = Stopwatch.GetTimestamp();
                var actual = paths[path]();
                double microseconds = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                Assert.Equal(expected, actual);
                timings.Add(new { width, height, sample, path, microseconds, selected = auto.Selected.ToString(),
                    auto.ScalarTicks, auto.VectorTicks });
            }
        }

        const int w = 48, h = 36;
        var scene = new Samples(FieldLabSearchTests.Coast(w, h), w, h);
        var evaluator = new FieldEvaluator(scene, Schedule.Scalar, cancel);
        var screen = new Genome(new(Op.Fract, new(Op.Multiply, new(Op.Add, new(Op.Luma), new(Op.X)),
            Field.Literal(4))), new Ink(0x192a48, 0xf3926c));
        var etch = new Genome(new(Op.Abs, new(Op.Subtract, new(Op.Green), new(Op.Y))),
            new Ink(0x311848, 0xbbf3c7));
        int[] a = new int[w * h], b = new int[w * h];
        evaluator.Render(screen, a);
        evaluator.Render(etch, b);
        int[] splice = a.Select((p, i) => i / w < h / 2 ? p : b[i]).ToArray();
        foreach ((string name, int[] goal) in new[] { ("fold", a), ("distance", b), ("splice", splice) })
        {
            var strokes = new int[w * h];
            var heldOut = (int[])goal.Clone();
            for (int i = 0; i < goal.Length; i++)
            {
                int x = i % w, y = i / w;
                if (x < 6 || x >= 42 || (Math.Abs(y - 9) > 1 && Math.Abs(y - 26) > 1)) continue;
                strokes[i] = goal[i];
                heldOut[i] = 0;
            }
            var validation = new Guidance(scene, heldOut);
            for (uint seed = 1; seed <= (measure ? 12 : 1); seed++)
            foreach (var mode in Enum.GetValues<Strategy>())
            {
                var start = Stopwatch.GetTimestamp();
                Atlas atlas = Evolution.Search(scene, strokes, Field.MaxCost, seed * 1212,
                    budget: measure ? 384 : 64, strategy: mode, cancel: cancel);
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var champion = atlas.Best;
                var preset = FieldLabRendererTests.Preset(champion.Genome);
                Assert.Equal(champion.Pixels, preset.Compile().Render(scene.Pixels, w, h, [preset.P, preset.Q, preset.T], cancel));
                runs.Add(new
                {
                    name, seed, strategy = mode.ToString(), cells = atlas.Occupied.Count(),
                    train = Math.Sqrt(champion.Error), test = Math.Sqrt(validation.Error(champion.Pixels)),
                    atlas.Crossovers, atlas.Evaluated, ms, expression = champion.Genome.Root.Formula()
                });
                if (mode == Strategy.Evolve)
                    CompareNextMark(name, scene, strokes, goal, atlas, seed, queries, measure);
                if (measure && seed == 1 && mode == Strategy.Evolve)
                {
                    using var file = File.Open(Path.Combine(folder, name + ".gmppixel"), FileMode.CreateNew);
                    preset.Save(file);
                }
            }
        }
        if (measure)
        {
            using var output = File.Open(Path.Combine(folder, "results.json"), FileMode.CreateNew);
            JsonSerializer.Serialize(output, new
            {
                os = RuntimeInformation.OSDescription, runtime = RuntimeInformation.FrameworkDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount,
                lanes = Vector<float>.Count, accelerated = Vector.IsHardwareAccelerated, timings, runs, queries
            });
        }
    }

    private void CompareNextMark(string name, Samples scene, int[] strokes, int[] goal,
        Atlas atlas, uint seed, List<object> queries, bool measure)
    {
        int spot = Disagreement.Suggest(scene, atlas, strokes);
        Assert.InRange(spot, 0, goal.Length - 1);
        Assert.Equal(0, strokes[spot]);
        int radius = Disagreement.Radius(scene);
        int[] Disk(int center)
        {
            var indices = new List<int>();
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                int u = center % scene.Width + x, v = center / scene.Width + y;
                if ((uint)u >= scene.Width || (uint)v >= scene.Height || x * x + y * y > radius * radius) continue;
                int index = v * scene.Width + u;
                if (strokes[index] == 0) indices.Add(index);
            }
            return indices.ToArray();
        }

        int[] active = Disk(spot);
        var choices = Enumerable.Range(0, goal.Length)
            .Where(i => strokes[i] == 0 && Disk(i).Length == active.Length).ToArray();
        int[] random = Disk(choices[new Random((int)seed).Next(choices.Length)]);
        var heldOut = (int[])goal.Clone();
        for (int i = 0; i < goal.Length; i++)
            if (strokes[i] != 0) heldOut[i] = 0;
        foreach (int i in active.Concat(random)) heldOut[i] = 0;
        var validation = new Guidance(scene, heldOut);

        double After(int[] extra)
        {
            int[] marks = (int[])strokes.Clone();
            foreach (int i in extra) marks[i] = goal[i];
            var next = Evolution.Search(scene, marks, Field.MaxCost, seed * 7547, atlas.Best.Genome,
                budget: measure ? 384 : 64, cancel: cancel);
            return Math.Sqrt(validation.Error(next.Best.Pixels));
        }
        queries.Add(new { name, seed, spot, count = active.Length,
            before = Math.Sqrt(validation.Error(atlas.Best.Pixels)), active = After(active), random = After(random) });
    }
}
