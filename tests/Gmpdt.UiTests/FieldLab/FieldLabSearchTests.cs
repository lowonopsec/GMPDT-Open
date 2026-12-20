// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using PaintClone.FieldLab;
using Xunit;

namespace Gmpdt.UiTests;

public class FieldLabSearchTests
{
    // A small original synthetic print for headless experiments. No user files or fonts.
    internal static int[] Coast(int width, int height)
    {
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            double u = x / (double)width, v = y / (double)height;
            double dx = (u - .64) * width / height;
            double light = Math.Exp(-9 * (dx * dx + (v - .38) * (v - .38)));
            int color = Blend(0x18335f, 0xff9465, v * 1.17 + light * .33);
            if (dx * dx + (v - .38) * (v - .38) < .028)
                color = Blend(0xfffee2, 0xffbd65, 2 * (v - .2));
            for (int i = 0; i < 3; i++)
            {
                double ridge = .48 + .08 * i + .085 * Math.Sin(9 * u + i) +
                    .023 * Math.Cos(29 * u - i) + .01 * Math.Cos(57 * u + 4 * i);
                if (v >= ridge) color = Blend(0x985177, 0x16284c, i * .45 + (v - ridge));
            }
            if (v > .67)
            {
                double band = Math.Cos(119 * v + 2 * Math.Sin(u * 9 + 8 * v));
                double flare = Math.Exp(-65 * Math.Pow(dx + .035 * band, 2));
                color = Blend(0x12526c, 0x7edace, .8 - (v - .67) * 2.4 + .12 * band);
                color = Blend(color, 0xffde82, flare * (.6 + .42 * band));
            }
            if (v > .9 + .055 * Math.Sin(8 * u - 2) - .13 * Math.Cos(4 * u + .18))
                color = 0x132344;
            pixels[y * width + x] = unchecked((int)0xff000000) | color;
        }
        return pixels;

        static int Blend(int a, int b, double t)
        {
            int rgb = 0;
            for (int k = 0; k <= 16; k += 8)
                rgb |= (int)Math.Round((a >> k & 255) + ((b >> k & 255) - (a >> k & 255)) * Math.Clamp(t, 0, 1)) << k;
            return rgb;
        }
    }

    [Fact]
    public void AllSurvivorsReplayOnTheStockInterpreterAcrossSchedulesAndWorkLimits()
    {
        int[] layer = Coast(61, 43);
        for (int i = 0; i < layer.Length; i += 5) layer[i] &= 0x7fffffff;
        var original = (int[])layer.Clone();
        var samples = new Samples(layer, 61, 43);
        int[] marks = new int[layer.Length];
        for (int i = 0; i < marks.Length; i += 11) marks[i] = layer[i];
        foreach (int limit in new[] { 1, 6, 14, Field.MaxCost })
        {
            Atlas Run(Schedule plan) => Evolution.Search(samples, marks, limit, 256, budget: 256,
                schedule: plan, cancel: TestContext.Current.CancellationToken);
            var scalar = Run(Schedule.Scalar);
            var vector = Run(Schedule.Vector);
            var auto = Run(Schedule.Auto);
            Assert.Equal(256, scalar.Evaluated);
            Assert.True(scalar.Crossovers > 0);
            Assert.Equal(scalar.Cells.Select(e => e?.Genome), vector.Cells.Select(e => e?.Genome));
            Assert.Equal(scalar.Cells.Select(e => e?.Genome), auto.Cells.Select(e => e?.Genome));
            foreach (Elite e in scalar.Occupied)
            {
                Assert.InRange(e.Genome.Root.Cost, 1, limit);
                Assert.Equal(e.Pixels, vector.Cells[e.Cell].Pixels);
                Assert.Equal(e.Pixels, auto.Cells[e.Cell].Pixels);
                var preset = FieldLabRendererTests.Preset(e.Genome);
                Assert.Equal(e.Pixels, preset.Compile().Render(layer, 61, 43,
                    [preset.P, preset.Q, preset.T], TestContext.Current.CancellationToken));
            }
        }
        Assert.Equal(original, layer);
    }

    [Fact]
    public void FittingImprovesAnUnseenPaletteAndIgnoresTransparentSamples()
    {
        var pixels = Coast(25, 25);
        var samples = new Samples(pixels, 25, 25);
        var engine = new FieldEvaluator(samples, Schedule.Scalar, TestContext.Current.CancellationToken);
        var target = new Genome(new(Op.Luma), new Ink(0x1c8b70, 0xb74134));
        int[] desired = new int[pixels.Length];
        engine.Render(target, desired);
        desired[0] = 0x00010203;
        var guide = new Guidance(samples, desired);
        Assert.Equal(pixels.Length - 1, guide.Count);
        var wrong = target with { Ink = new Ink(0xff00ff, 0x0000ff) };
        var fitted = wrong with { Ink = guide.Fit(engine.Run(target.Root), wrong.Ink) };
        int[] output = new int[pixels.Length];
        engine.Render(wrong, output);
        double before = guide.Error(output);
        engine.Render(fitted, output);
        Assert.True(guide.Error(output) < before * .01);
    }

    [Fact]
    public void AFlatTargetDoesNotCollapseTheArchiveAndParentSurvivesOneTrial()
    {
        var samples = new Samples(Coast(83, 64), 83, 64);
        var target = Enumerable.Repeat(unchecked((int)0xff706050), samples.Pixels.Length).ToArray();
        var atlas = Evolution.Search(samples, target, Field.MaxCost, 913, cancel: TestContext.Current.CancellationToken);
        Assert.True(atlas.Occupied.Count() >= 4);
        var parent = atlas.Best.Genome;
        var single = Evolution.Search(samples, new int[target.Length], Field.MaxCost, 77,
            parent, budget: 1, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(parent, single.Best.Genome);
        Assert.Equal(atlas.Best.Pixels, single.Best.Pixels);
    }

    [Fact]
    public void WorkBoundsAndCancellationAreIndependentOfTiming()
    {
        var samples = new Samples([0], 1, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => Evolution.Search(samples, [0], 1, 1, budget: 2049,
            cancel: TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => Evolution.Search(samples, [], 1, 1, cancel: TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => Evolution.Search(samples, [0], 1, 1, cancel: new(true)));
        Assert.Equal(16, Genome.Limit(1920 * 1080, CustomPixelFilter.MaxWeightedWork));
        Assert.True(Genome.Limit(4096 * 4096, CustomPixelFilter.MaxWeightedWork) < 1);
    }
}
