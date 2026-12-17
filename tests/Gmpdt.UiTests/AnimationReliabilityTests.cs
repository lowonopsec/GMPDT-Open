// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AnimationReliabilityTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-animation-reliability-");
    public void Dispose() => directory.Delete(recursive: true);

    // All alpha values, including transparent color and almost-invisible ink.
    private static int[] Ink(int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, 17 * 16).Select(i => (i << 24) | random.Next(1 << 24)).ToArray();
    }

    [Fact]
    public void FlatProjectFramesAndEffectSourcesRetainStraightAlpha()
    {
        var pixels = Ink(386);
        using var bitmap = Px.Make(17, 16);
        Px.Set(bitmap, pixels);
        using var timeline = new AnimationTimeline();
        timeline.Add(bitmap, 81);
        string path = Path.Combine(directory.FullName, "art.gmpanim");
        AnimationTimeline.SaveProject(path, timeline, TestContext.Current.CancellationToken);
        using var loaded = AnimationTimeline.LoadProject(path);
        Assert.Equal(pixels, Px.Get(loaded[0].Image));
        Assert.Equal(pixels, EffectTweenSource.Restore(EffectTweenSource.Capture(bitmap).Encode()).Pixels);
    }

    [Fact]
    public void OpenCelAndLayeredProjectRetainStraightAlphaBehindMasks()
    {
        var pixels = Ink(471);
        using var document = new Document(17, 16, white: false);
        Px.Set(document.Active.Bmp, pixels);
        document.Active.RasterMask = Enumerable.Range(0, pixels.Length).Select(i => (byte)(i % 97)).ToArray();
        document.Commit("Wash");
        using var timeline = new AnimationTimeline();
        timeline.CaptureCel(document, 103);
        using var opened = timeline.OpenCel(0);
        Assert.Equal(pixels, Px.Get(opened.Active.Bmp));
        string path = Path.Combine(directory.FullName, "cel.gmpanim");
        AnimationTimeline.SaveProject(path, timeline, TestContext.Current.CancellationToken);
        using var loaded = AnimationTimeline.LoadProject(path);
        using var cel = loaded.OpenCel(0);
        Assert.Equal(pixels, Px.Get(cel.Active.Bmp));
        Assert.Equal(document.Active.RasterMask, cel.Active.RasterMask);
        Assert.Equal(Px.Get(timeline[0].Image), Px.Get(loaded[0].Image));
    }

    [Fact]
    public void IncrementalRecoveryPreservesUntouchedAndReplacedLayers()
    {
        var store = new RecoveryStore(directory.FullName);
        string name = RecoveryStore.NewFileName("Ink");
        using var document = new Document(17, 16, white: false);
        // Four distinct layers leave room for a one-layer sidecar under the
        // recovery store's smaller-than-half-the-base threshold.
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) document.AddLayer();
            Px.Set(document.Active.Bmp, Ink(3 + i));
            document.Commit("Wash");
        }
        using var first = RecoveryStore.CopyCommitted(document);
        var basis = store.SaveIncremental(first, name, RecoveryStore.GetFrameStamp(document), null);

        Px.Set(document.Active.Bmp, Ink(7));
        document.Commit("Edit wash");
        using var second = RecoveryStore.CopyCommitted(document);
        Assert.Same(basis, store.SaveIncremental(second, name, RecoveryStore.GetFrameStamp(document), basis));
        using var restored = store.Restore(name);
        for (int i = 0; i < 3; i++) Assert.Equal(Ink(3 + i), Px.Get(restored.Layers[i].Bmp));
        Assert.Equal(Ink(7), Px.Get(restored.Layers[3].Bmp));
    }

    [Fact]
    public void ExportedApngCanBeReimportedWithoutChangingStraightAlpha()
    {
        using var timeline = new AnimationTimeline();
        using var bitmap = Px.Make(17, 16);
        for (int i = 0; i < 3; i++)
        {
            Px.Set(bitmap, Ink(i));
            timeline.Add(bitmap, 67 + i);
        }
        string path = Path.Combine(directory.FullName, "ink.png");
        AnimationTimeline.ExportApng(path, timeline, TestContext.Current.CancellationToken);
        using var decoded = new AnimationTimeline();
        Assert.Equal(3, AnimationTimeline.ImportApng(path, decoded, TestContext.Current.CancellationToken));
        for (int i = 0; i < decoded.Count; i++)
        {
            Assert.Equal(67 + i, decoded[i].Delay);
            Assert.Equal(Ink(i), Px.Get(decoded[i].Image));
        }
    }
}
