// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

// Opt in by setting GMPDT_BRUSH_CSV to an output path, then run this class
// alone in Release. These times stop at bitmap updates, not presentation.
public sealed class BrushRasterBenchmark
{
    [Fact]
    public void StrokeThroughput()
    {
        if (Environment.GetEnvironmentVariable("GMPDT_BRUSH_CSV") is not { Length: > 0 } path) return;
#if DEBUG
        throw new InvalidOperationException("Build the benchmark in Release mode.");
#endif
        using var output = new StreamWriter(path);
        using var blank = Px.Make(1024, 1024);
        using var region = Px.Make(1024, 1024);
        var bounds = new SD.Rectangle(0, 0, 1024, 1024);
        output.WriteLine("canvas_px,pattern,diameter_px,run,samples,stroke_ms,p50_add_us,p95_add_us,p99_add_us,allocated_bytes,dirty_area_sum,sha256");
        byte[] tip = new byte[127 * 93];
        new Random(25).NextBytes(tip);
        var round = new BrushPreset("Round");
        var image = new BrushPreset("Texture", TipWidth: 127, TipHeight: 93, Tip: tip);
        foreach (int size in new[] { 1024, 4096, 12000 })
        {
            using var bitmap = Px.Make(size, size);
            Measure(round, 12, 512);
            Measure(round, 128, 128);
            Measure(round, 384, 48);
            Measure(image, 192, 96);
            if (size == 1024)
            {
                Measure(image with { Name = "Turning", FollowStroke = true }, 192, 96);
                Measure(round with { Name = "Pressure" }, 192, 96, true);
                Measure(BrushPreset.Builtins.First(p => p.Name == "Soft Airbrush"), 192, 96);
            }

            void Measure(BrushPreset preset, int diameter, int count, bool pressure = false)
            {
                var samples = new (SD.PointF Point, float Pressure)[count];
                var ticks = new long[count];
                for (int i = 0; i < count; i++)
                {
                    float t = i / (float)(count - 1);
                    samples[i] = (new(224.25f + t * 576, 480.125f + 123 * MathF.Sin(8 * t)), .6f + .4f * MathF.Sin(11 * t));
                }
                for (int run = -2; run < 7; run++)
                {
                    Px.CopyRegion(blank, bounds, bitmap, SD.Point.Empty);
                    long area = 0;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    var raster = new BrushPresetRaster(bitmap, size, size, preset, SD.Color.Navy, SD.Color.White,
                        diameter, preset.DefaultHardness >= 0 ? preset.DefaultHardness : 100, .75, true,
                        pressure: pressure ? PenPressureSettings.Default : default, touch: rect => area += (long)rect.Width * rect.Height);
                    for (int i = 0; i < samples.Length; i++)
                    {
                        long t0 = Stopwatch.GetTimestamp();
                        raster.Add(samples[i].Point, samples[i].Pressure);
                        ticks[i] = Stopwatch.GetTimestamp() - t0;
                    }
                    raster.Finish();
                    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    Assert.True(raster.Modified);
                    if (run < 0) continue;
                    Array.Sort(ticks);
                    double At(double q) => ticks[(int)Math.Ceiling(count * q) - 1] * 1e6 / Stopwatch.Frequency;
                    Px.CopyRegion(bitmap, bounds, region, SD.Point.Empty);
                    string hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(Px.Get(region).AsSpan())));
                    output.WriteLine(FormattableString.Invariant($"{size},{preset.Name},{diameter},{run},{count},{ms:F4},{At(.50):F2},{At(.95):F2},{At(.99):F2},{bytes},{area},{hash}"));
                }
            }
        }
    }

    [Fact]
    public void ReplayAllocations()
    {
        if (Environment.GetEnvironmentVariable("GMPDT_BRUSH_REPLAY_CSV") is not { Length: > 0 } path) return;
#if DEBUG
        throw new InvalidOperationException("Build the benchmark in Release mode.");
#endif
        using var output = new StreamWriter(path);
        output.WriteLine("mode,run,finish_managed_bytes,sha256");
        (string Name, BrushAdvancedSettings Settings)[] cases =
        [
            ("round", new()), ("flow", new(Flow: .4f)), ("airbrush", new(Flow: .4f) { Airbrush = true }),
            ("outline", new(Outline: .3f)), ("layered", new(Passes: [new BrushPass(OffsetX: .2f)])),
            ("wet", new() { WetPigment = new() })
        ];
        foreach (var (name, settings) in cases)
        {
            var preset = new BrushPreset("Ink", Advanced: settings);
            for (int run = -2; run < 5; run++)
            {
                using var bitmap = Px.Make(1024, 1024);
                var brush = new BrushPresetRaster(bitmap, 1024, 1024, preset, SD.Color.Navy,
                    SD.Color.Pink, 128, 95, .8, true, postCorrectionPercent: 90);
                for (int j = 0; j <= 24; j++) brush.Add(new(80 + 35 * j, 120 + 29 * j));
                long start = GC.GetAllocatedBytesForCurrentThread();
                brush.Finish();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                Assert.True(brush.Modified);
                if (run < 0) continue;
                string hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(Px.Get(bitmap).AsSpan())));
                output.WriteLine($"{name},{run},{bytes},{hash}");
            }
        }
    }
}
