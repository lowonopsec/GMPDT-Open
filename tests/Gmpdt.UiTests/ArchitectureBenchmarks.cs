// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

// Opt-in application-level CPU baseline. No assertions on wall-clock time.
[Collection("Architecture benchmark serial")]
public sealed class ArchitectureBenchmarks
{
    [Fact]
    public void ProfileEditorCore()
    {
        var path = Environment.GetEnvironmentVariable("GMPDT_BENCH_OUTPUT");
        if (string.IsNullOrWhiteSpace(path)) return;
#if DEBUG
        throw new InvalidOperationException("Build the benchmark in Release mode.");
#endif
        var edge = int.Parse(Environment.GetEnvironmentVariable("GMPDT_BENCH_EDGE") ?? "2048", CultureInfo.InvariantCulture);
        var samples = int.Parse(Environment.GetEnvironmentVariable("GMPDT_BENCH_SAMPLES") ?? "25", CultureInfo.InvariantCulture);
        if (edge is < 128 or > 16000 || samples is < 5 or > 1000) throw new ArgumentOutOfRangeException("Benchmark parameters");
        int[] initialCollections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
        var rows = new List<object>();
        using var process = Process.GetCurrentProcess();

        using (var doc = MakeDocument(edge, 2))
        {
            foreach (var diameter in new[] { 24, 180 })
            {
                var brush = AnimeBrushPresets.All.Single(p => p.Name == "Sprite Silhouette Ink");
                Measure("brush-raster-64-events", edge, 2, diameter, iteration =>
                {
                    int y = edge / 3 + iteration % 11;
                    var stroke = new BrushPresetRaster(doc.Active.Bmp, edge, edge, brush, SD.Color.Black,
                        SD.Color.Gray, diameter, 100, 1, antialias: true);
                    for (int i = 0; i < 64; i++) stroke.Add(new SD.PointF(edge / 4 + i, y + 0.25f * i));
                    stroke.Finish();
                    return doc.Active.Bmp.GetPixel(edge / 4 + 31, y + 8).ToArgb();
                });
            }
            Measure("composite-dirty-64x64", edge, 2, 0, iteration =>
            {
                int offset = edge / 3 + iteration % 11;
                doc.Active.Bmp.SetPixel(offset, offset, SD.Color.FromArgb(120 + iteration % 120, 210, 49, 123));
                doc.Touch(new SD.Rectangle(offset, offset, 64, 64));
                return doc.Composite().GetPixel(offset, offset).ToArgb();
            });
            Measure("composite-full", edge, 2, 0, iteration =>
            {
                doc.InvalidateComposite();
                return doc.Composite().GetPixel(edge / 3 + iteration % 11, edge / 3 + iteration % 11).ToArgb();
            });
        }

        var historyEdge = Math.Min(edge, 1024);
        using (var doc = MakeDocument(historyEdge, 24))
        {
            doc.Commit("Start", pixels: false);
            doc.Active.Opacity = .6f;
            doc.Commit("Lower opacity", pixels: false);
            Measure("metadata-undo-redo", historyEdge, 24, 0, _ =>
            {
                doc.Undo();
                if (doc.Active.Opacity != 1f) throw new InvalidOperationException("Undo state differs.");
                doc.Redo();
                return BitConverter.SingleToInt32Bits(doc.Active.Opacity);
            });
        }

        var fileEdge = Math.Min(edge, 1024);
        var file = Path.Combine(Path.GetTempPath(), $"gmpdt-bench-{Guid.NewGuid():N}.gmpdt");
        try
        {
            using var doc = MakeDocument(fileEdge, 4);
            doc.Commit("Save fixture", pixels: false);
            doc.MarkSaved();
            Measure("save-project", fileEdge, 4, 0, _ =>
            {
                NativeProjectFile.Save(doc, file);
                return new FileInfo(file).Length;
            });
            Measure("load-project", fileEdge, 4, 0, _ =>
            {
                using var loaded = NativeProjectFile.Load(file);
                if (loaded.Layers.Count != doc.Layers.Count || loaded.Hist.Count != doc.Hist.Count)
                    throw new InvalidOperationException("Project round trip differs.");
                return loaded.Active.Bmp.GetPixel(4, 4).ToArgb();
            });
        }
        finally { File.Delete(file); }

        var effectSize = Math.Min(edge, 2048);
        var effect = new int[checked(effectSize * effectSize)];
        var random = new Random(6281);
        for (int i = 0; i < effect.Length; i++) effect[i] = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
        Measure("box-blur-radius-20", effectSize, 1, 0, i =>
            PackedArgbBoxBlur.Apply(effect, effectSize, effectSize, 20, CancellationToken.None)[(i * 37) % effect.Length]);

        int morphologyEdge = Math.Min(edge, 1024);
        var morphologyInput = effect.AsSpan(0, morphologyEdge * morphologyEdge).ToArray();
        var morphology = Fx.Effects.Single(e => e.Name == "Morphology");
        double[] morphologySettings = [3, 60];
        Measure("morphology-radius-3", morphologyEdge, 1, 0, i =>
            morphology.Run(morphologyInput, morphologyEdge, morphologyEdge, morphologySettings)[(i * 97) % morphologyInput.Length]);

        var animationSize = Math.Min(edge, 512);
        var animationFile = Path.Combine(Path.GetTempPath(), $"gmpdt-bench-{Guid.NewGuid():N}.apng");
        try
        {
            using var timeline = new AnimationTimeline();
            using var frame = Px.Make(animationSize, animationSize);
            using (var g = SD.Graphics.FromImage(frame)) g.Clear(SD.Color.CornflowerBlue);
            for (int i = 0; i < 8; i++)
            {
                using (var paint = new SD.SolidBrush(i % 2 == 0 ? SD.Color.Gold : SD.Color.Navy))
                using (var g = SD.Graphics.FromImage(frame))
                    g.FillRectangle(paint, i * 19, i * 13, 60, 48);
                timeline.Add(frame, 80 + i * 10);
            }
            Measure("apng-export-8-frames", animationSize, 1, 0, _ =>
            {
                AnimationTimeline.ExportApng(animationFile, timeline);
                return new FileInfo(animationFile).Length;
            });
        }
        finally { File.Delete(animationFile); }

        const int importEdge = 512;
        const int importFrames = 6;
        var importFile = Path.Combine(Path.GetTempPath(), $"gmpdt-bench-import-{Guid.NewGuid():N}.apng");
        try
        {
            var pixels = new int[importEdge * importEdge];
            using (var source = new AnimationTimeline())
            using (var frame = Px.Make(importEdge, importEdge))
            {
                for (int i = 0; i < importFrames; i++)
                {
                    for (int p = 0; p < pixels.Length; p++)
                        pixels[p] = ((p + i) << 24) | ((p * 43 + i) & 0xffffff);
                    Px.Set(frame, pixels);
                    source.Add(frame, 100);
                }
                AnimationTimeline.ExportApng(importFile, source);
            }
            Measure("apng-import-6-alpha-frames", importEdge, 1, 0, _ =>
            {
                using var destination = new AnimationTimeline();
                if (AnimationTimeline.ImportApng(importFile, destination) != importFrames)
                    throw new InvalidOperationException("Animation frame count changed.");
                return ((long)destination[0].Image.GetPixel(4, 4).A << 32) | (uint)destination[5].Delay;
            });
        }
        finally { File.Delete(importFile); }

        process.Refresh();
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            version = 1, os = RuntimeInformation.OSDescription, runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(), logicalProcessors = Environment.ProcessorCount,
            backend = "CPU/core; no physical presentation or GPU polling", source = Environment.GetEnvironmentVariable("GMPDT_BENCH_TREE"),
            peakProcessWorkingSetBytes = process.PeakWorkingSet64,
            collections = Enumerable.Range(0, 3).Select(i => GC.CollectionCount(i) - initialCollections[i]),
            rows
        }, new JsonSerializerOptions { WriteIndented = true }));

        void Measure(string operation, int size, int layers, int diameter, Func<int, long> action)
        {
            for (int i = 0; i < 3; i++) action(i);
            var elapsed = new double[samples];
            var allocated = new long[samples];
            var pauseMs = new double[samples];
            ulong checksum = 14695981039346656037UL;
            for (int i = 0; i < samples; i++)
            {
                long before = GC.GetTotalAllocatedBytes(precise: true);
                var pauseBefore = GC.GetTotalPauseDuration();
                long start = Stopwatch.GetTimestamp();
                long witness = action(i);
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                pauseMs[i] = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds;
                allocated[i] = GC.GetTotalAllocatedBytes(precise: true) - before;
                checksum = unchecked((checksum ^ (ulong)witness) * 1099511628211UL);
            }
            process.Refresh();
            rows.Add(new { operation, size, layers, diameter, samples, medianMs = Percentile(elapsed, .5),
                p95Ms = Percentile(elapsed, .95), p99Ms = Percentile(elapsed, .99),
                bytesPerOperation = allocated.Average(), gcPauseMs = pauseMs.Sum(), residentBytesAfter = process.WorkingSet64,
                witnessChecksum = checksum.ToString("x16"), rawMilliseconds = elapsed, rawAllocatedBytes = allocated });
        }
    }

    private static double Percentile(double[] values, double p)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return sorted[Math.Max(0, (int)Math.Ceiling(sorted.Length * p) - 1)];
    }

    private static Document MakeDocument(int edge, int count)
    {
        var doc = new Document(edge, edge);
        for (int i = 0; i < count; i++)
        {
            var layer = new Layer(edge, edge, $"Fixture {i}");
            doc.Layers.Add(layer);
            using var g = SD.Graphics.FromImage(layer.Bmp);
            if (i == 0) g.Clear(SD.Color.White);
            using var paint = new SD.SolidBrush(SD.Color.SteelBlue);
            g.FillRectangle(paint, 4 + i, 4 + i, edge / 4, edge / 4);
        }
        doc.Cur = count - 1;
        return doc;
    }
}

[CollectionDefinition("Architecture benchmark serial", DisableParallelization = true)]
public sealed class ArchitectureBenchmarkCollection { }
