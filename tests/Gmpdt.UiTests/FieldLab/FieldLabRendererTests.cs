// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using PaintClone.FieldLab;
using Xunit;

namespace Gmpdt.UiTests;

public class FieldLabRendererTests
{
    internal static CustomPixelFilterPreset Preset(Genome genome) => new(1, genome.Formula(), Ink.Strength, .5, .5);

    [Theory]
    [InlineData(113, 67, 96)]
    [InlineData(1, 9, 5)]
    [InlineData(31, 1, 31)]
    [InlineData(1, 1, 1)]
    public void SampledPixelsMatchEditorAtFullResolution(int w, int h, int edge)
    {
        int[] source = Enumerable.Range(0, w * h).Select(i => unchecked(i * 0x527f397b)).ToArray();
        var frozen = (int[])source.Clone();
        var grid = new Samples(source, w, h, edge);
        var fields = new Field[]
        {
            new(Op.Luma),
            new(Op.Abs, new(Op.Subtract, new(Op.East), new(Op.South))),
            new(Op.Fract, new(Op.Multiply, Field.Literal(7), new(Op.Add, new(Op.X), new(Op.Y)))),
            new(Op.Max, new(Op.Min, new(Op.Green), new(Op.Blue)), new(Op.Subtract, new(Op.Red), new(Op.Luma))),
        };
        foreach (var root in fields)
        {
            var genome = new Genome(root, new Ink(0x251546, 0xffc789));
            using var file = new MemoryStream();
            Preset(genome).Save(file);
            file.Position = 0;
            var loaded = CustomPixelFilterPreset.Load(file);
            var full = loaded.Compile().Render(source, w, h, [loaded.P, loaded.Q, loaded.T], TestContext.Current.CancellationToken);
            Assert.Equal(frozen, source);
            var expected = new Samples(full, w, h, edge).Pixels;
            foreach (var plan in Enum.GetValues<Schedule>())
            {
                int[] actual = new int[expected.Length];
                new FieldEvaluator(grid, plan, TestContext.Current.CancellationToken).Render(genome, actual);
                Assert.Equal(expected, actual);
            }
            Assert.Equal(frozen, loaded.Compile().Render(source, w, h, [0, .23, .77], TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void RejectsExcessDepthAndInvalidSourceDimensions()
    {
        Assert.Throws<ArgumentException>(() => new Samples([0], 1, 2));
        Assert.Throws<ArgumentException>(() => new Samples([0], 1, 1, 129));
        var evaluator = new FieldEvaluator(new Samples([0], 1, 1), Schedule.Auto, TestContext.Current.CancellationToken);
        Field root = new(Op.Luma);
        for (int i = 0; i < Field.MaxDepth; i++) root = new(Op.Abs, root);
        Assert.Throws<ArgumentException>(() => { evaluator.Run(root); });
    }

    [Fact]
    public void LargerInspectionIsPixelExactButCannotExpandTheSearchBudget()
    {
        var cancel = TestContext.Current.CancellationToken;
        int[] pixels = FieldLabSearchTests.Coast(415, 257);
        var inspection = Samples.Inspection(pixels, 415, 257);
        Assert.Equal(384, inspection.Width);
        Assert.Throws<ArgumentException>(() =>
            Evolution.Search(inspection, new int[inspection.Pixels.Length], 21, 1, cancel: cancel));
        var engine = new FieldEvaluator(inspection, Schedule.Auto, cancel);
        var genome = new Genome(new(Op.Fract, new(Op.Multiply, Field.Literal(7),
            new(Op.Add, new(Op.X), new(Op.Subtract, new(Op.East), new(Op.Green))))), new Ink(0x68c5ab, 0x382457));
        int[] actual = new int[inspection.Pixels.Length];
        engine.Render(genome, actual);
        var preset = Preset(genome);
        int[] full = preset.Compile().Render(pixels, 415, 257, [preset.P, preset.Q, preset.T], cancel);
        Assert.Equal(Samples.Inspection(full, 415, 257).Pixels, actual);
    }

    [Fact]
    public void WeightedBudgetTracksTheInterpreterAtItsLastWholePixel()
    {
        var genome = new Genome(new(Op.Subtract, new(Op.East), new(Op.Green)), new Ink(0x000000, 0xffffff));
        int max = (int)(CustomPixelFilter.MaxWeightedWork / (3 * (genome.Root.Cost + Genome.Overhead)));
        Assert.Equal(genome.Root.Cost, Genome.Limit(max, CustomPixelFilter.MaxWeightedWork));
        Assert.True(Genome.Limit(max + 1, CustomPixelFilter.MaxWeightedWork) < genome.Root.Cost);
        var preset = Preset(genome);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        // Render checks the work cap before observing cancellation.
        Assert.Throws<OperationCanceledException>(() => preset.Compile().Render(new int[max], max, 1,
            [preset.P, preset.Q, preset.T], cancelled.Token));
        Assert.Throws<InvalidOperationException>(() => preset.Compile().Render(new int[max + 1], max + 1, 1,
            [preset.P, preset.Q, preset.T], cancelled.Token));
    }
}
