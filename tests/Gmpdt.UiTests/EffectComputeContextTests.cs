// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectComputeContextTests
{
    [Fact]
    public void AuthorizationIsLocalToSynchronousWorkerAndRestoresAfterNestedUse()
    {
        Assert.False(EffectComputeContext.IsBackgroundEffect);
        bool childObserved = true;
        using (EffectComputeContext.BeginBackgroundEffect())
        {
            Assert.True(EffectComputeContext.IsBackgroundEffect);
            using (EffectComputeContext.BeginBackgroundEffect())
                Assert.True(EffectComputeContext.IsBackgroundEffect);
            var thread = new Thread(() => childObserved = EffectComputeContext.IsBackgroundEffect);
            thread.Start();
            thread.Join();
            Assert.False(childObserved);
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using var scope = EffectComputeContext.BeginBackgroundEffect();
                throw new InvalidOperationException("Interrupted effect");
            }));
            Assert.True(EffectComputeContext.IsBackgroundEffect);
        }
        Assert.False(EffectComputeContext.IsBackgroundEffect);
    }

    [Fact]
    public void BackgroundPreviewNeverGivesReusablePixelsToACustomRunner()
    {
        int[] source = [123, 456];
        var lookalike = new Effect
        {
            Name = "Brightness / Contrast",
            Run = (pixels, _, _, _) =>
            {
                pixels[0] = 789;
                return pixels;
            },
        };

        var result = Fx.RenderEffect(lookalike, source, 2, 1, [], null, CancellationToken.None,
            preserveSource: true);

        Assert.Equal(new[] { 123, 456 }, source);
        Assert.Equal(new[] { 789, 456 }, result);
        Assert.NotSame(source, result);
    }

    [Fact]
    public void SupersededPixelMappingStopsBeforeFinishingAndRestoresWorkerToken()
    {
        int[] source = new int[20_000];
        int visited = 0;
        using var cancellation = new CancellationTokenSource();
        var effect = new Effect
        {
            Run = (pixels, _, _, _) => Fx.Map(pixels, pixel =>
            {
                if (++visited == 17) cancellation.Cancel();
                return pixel;
            }),
        };

        Assert.Throws<OperationCanceledException>(() =>
            Fx.RenderEffect(effect, source, source.Length, 1, [], null, cancellation.Token));
        Assert.InRange(visited, 17, source.Length - 1);
        Assert.Single(Fx.Map([42], pixel => pixel));
    }

    [Fact]
    public void DiagnosticsSayGpuOnlyAfterAReportedGpuCompletionAndRespectOptOut()
    {
        var telemetry = new EffectComputeTelemetry();
        Assert.Contains("No eligible effect", telemetry.Describe(null));
        telemetry.RecordCpu("Surface Blur", "Driver not available.");
        Assert.Contains("CPU path", telemetry.Describe("auto"));
        Assert.DoesNotContain("Vulkan GPU", telemetry.Describe("auto"));
        telemetry.RecordGpu("Surface Blur", "Test hardware");
        Assert.Contains("Vulkan GPU (Test hardware)", telemetry.Describe("AUTO"));
        Assert.Contains("disabled", telemetry.Describe("off"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("AUTO", true)]
    [InlineData("off", false)]
    [InlineData("unexpected", false)]
    public void BackendPreferenceFailsClosed(string? preference, bool expected) =>
        Assert.Equal(expected, EffectComputeContext.BackendAllowed(preference));
}
