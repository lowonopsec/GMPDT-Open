// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AutomationAnimationTests
{
    private sealed class Session : IDisposable
    {
        internal readonly MainWindow Window = new();
        internal readonly DirectoryInfo Temp = Directory.CreateTempSubdirectory("gmpdt-mcp-animation-");
        internal Document Canvas => Window.FindControl<DocumentView>("View")!.Document;
        internal AnimationTimeline Frames => Window.AnimationFrames;
        internal string FilePath(string file) => Path.Combine(Temp.FullName, file);
        internal JsonElement Run(object args) => JsonSerializer.SerializeToElement(
            Window.ExecuteAutomation("animation", JsonSerializer.SerializeToElement(args)));

        internal Session()
        {
            Window.Show();
            Window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 8, height = 8 }));
        }

        internal void Ink()
        {
            Canvas.Active.Bmp.SetPixel(2, 2, SD.Color.Red);
            Canvas.Touch();
            Canvas.Commit("Cel ink");
        }

        public void Dispose()
        {
            Window.SyncEditedAnimationCel();
            Frames.MarkSaved();
            Window.CloseAnimationTimeline();
            Window.Close();
            Temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void FramesRetainLayersTimingAndOrderAcrossProjectRoundTrip()
    {
        using var s = new Session();
        Assert.Equal(0, s.Run(new { action = "status" }).GetProperty("count").GetInt32());
        s.Run(new { action = "capture", delayMs = 110 });
        s.Run(new { action = "blank", delayMs = 220 });
        s.Canvas.Layers.Add(new Layer(8, 8, "Ink"));
        s.Canvas.Cur = 1;
        s.Ink();
        s.Run(new { action = "duplicate", index = 1 });
        s.Run(new { action = "duration", index = 2, delayMs = 330 });
        s.Run(new { action = "move", index = 2, to = 0 });
        Assert.Equal(new[] { 330, 110, 220 }, Enumerable.Range(0, 3).Select(i => s.Frames[i].Delay));
        Assert.Equal(SD.Color.Red.ToArgb(), s.Frames[0].Image.GetPixel(2, 2).ToArgb());
        s.Run(new { action = "replace", index = 1 });
        Assert.Equal(110, s.Frames[1].Delay);
        Assert.Equal(SD.Color.Red.ToArgb(), s.Frames[1].Image.GetPixel(2, 2).ToArgb());
        s.Run(new { action = "delete", index = 1 });
        string path = s.FilePath("timeline.gmpanim");
        Assert.False(s.Run(new { action = "save", path }).GetProperty("modified").GetBoolean());
        var report = s.Run(new { action = "open", path });
        Assert.Equal(2, report.GetProperty("count").GetInt32());
        Assert.Equal(220, report.GetProperty("frames")[1].GetProperty("delayMs").GetInt32());
        s.Run(new { action = "edit", index = 0 });
        Assert.Equal("Ink", s.Canvas.Active.Name);
        Assert.Equal(SD.Color.Red.ToArgb(), s.Canvas.Active.Bmp.GetPixel(2, 2).ToArgb());
    }

    [AvaloniaFact]
    public void DirtyCelsAndExistingFilesSurviveRejectedOperations()
    {
        using var s = new Session();
        string path = s.FilePath("timeline.gmpanim");
        s.Run(new { action = "blank" });
        s.Run(new { action = "save", path });
        var prior = File.ReadAllBytes(path);
        s.Ink();
        Assert.True(s.Run(new { action = "status" }).GetProperty("modified").GetBoolean());
        Assert.Throws<InvalidOperationException>(() => s.Run(new { action = "open", path }));
        Assert.Throws<InvalidOperationException>(() => s.Run(new { action = "delete", index = 0 }));
        Assert.Throws<InvalidOperationException>(() => s.Run(new { action = "replace", index = 0 }));
        Assert.Throws<IOException>(() => s.Run(new { action = "save", path }));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Run(new { action = "duration", index = 0, delayMs = 19 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Run(new { action = "move", index = 0, to = 1 }));
        Assert.Throws<ArgumentException>(() => s.Run(new { action = "export", path = "relative.gif" }));
        Assert.Equal(prior, File.ReadAllBytes(path));
        Assert.Equal(0, s.Frames[0].Image.GetPixel(2, 2).A);
        Assert.Equal(SD.Color.Red.ToArgb(), s.Canvas.Active.Bmp.GetPixel(2, 2).ToArgb());
        s.Run(new { action = "duplicate", index = 0 });
        Assert.Throws<InvalidOperationException>(() => s.Run(new { action = "delete", index = 0 }));
        s.Run(new { action = "save", path = s.FilePath("next.gmpanim") });
        string bad = s.FilePath("broken.gmpanim");
        File.WriteAllText(bad, "not an animation");
        Assert.ThrowsAny<InvalidDataException>(() => s.Run(new { action = "open", path = bad }));
        Assert.Equal(2, s.Frames.Count);
        Assert.True(s.Run(new { action = "status" }).GetProperty("frames")[0].GetProperty("editing").GetBoolean());
    }

    [AvaloniaTheory]
    [InlineData(".gif")]
    [InlineData(".apng")]
    public void ExportsNeverOverwriteAndMediaAppendsWithTiming(string extension)
    {
        using var s = new Session();
        s.Run(new { action = "capture", delayMs = 140 });
        s.Run(new { action = "blank", delayMs = 210 });
        s.Ink();
        string path = s.FilePath("output" + extension);
        var report = s.Run(new { action = "export", path });
        Assert.True(report.GetProperty("modified").GetBoolean());
        var saved = File.ReadAllBytes(path);
        Assert.Throws<IOException>(() => s.Run(new { action = "export", path }));
        Assert.Equal(saved, File.ReadAllBytes(path));
        s.Run(new { action = "import", path });
        Assert.Equal(4, s.Frames.Count);
        Assert.Equal(140, s.Frames[2].Delay);
        Assert.Equal(210, s.Frames[3].Delay);
        Assert.True(s.Frames[3].Image.GetPixel(2, 2).R > 200);
    }

    [AvaloniaFact]
    public void PlaybackAndOnionUseTheLiveTimelineWithoutBakingGhosts()
    {
        using var s = new Session();
        s.Run(new { action = "capture" });
        s.Run(new { action = "blank" });
        var state = s.Run(new { action = "onion", enabled = true, firstFrame = true,
            previousTint = "#123456", removeWhite = false, opacityPercent = 60 }).GetProperty("onion");
        Assert.Equal("#123456", state.GetProperty("previousTint").GetString());
        Assert.Equal(60, state.GetProperty("opacityPercent").GetInt32());
        Assert.NotNull(s.Window.FindControl<DocumentView>("View")!.RenderOnionSkin);
        Assert.True(s.Run(new { action = "play" }).GetProperty("playing").GetBoolean());
        Assert.False(s.Run(new { action = "pause" }).GetProperty("playing").GetBoolean());
        Assert.Equal(0, s.Canvas.Composite().GetPixel(1, 1).A);
        s.Run(new { action = "onion", enabled = false });
        Assert.Null(s.Window.FindControl<DocumentView>("View")!.RenderOnionSkin);
    }

    [AvaloniaFact]
    public void AnimateEffectAppendsEditableKeyframesAndRejectsInvalidRanges()
    {
        using var s = new Session();
        s.Run(new { action = "capture" });
        s.Run(new { action = "blank" });
        var report = s.Run(new { action = "animate_effect", index = 0, effect = "Invert Colors",
            start = 0, end = 100, frameCount = 3, delayMs = 150, easing = "smoothstep" });
        Assert.Equal(2, report.GetProperty("index").GetInt32());
        Assert.Equal(SD.Color.White.ToArgb(), s.Frames[2].Image.GetPixel(0, 0).ToArgb());
        Assert.Equal(SD.Color.Black.ToArgb(), s.Frames[4].Image.GetPixel(0, 0).ToArgb());
        Assert.Equal(0, s.Canvas.Active.Bmp.GetPixel(0, 0).A);
        Assert.Throws<InvalidDataException>(() => s.Run(new { action = "animate_effect", effect = "Invert Colors",
            start = 0, end = 101, frameCount = 3 }));
        Assert.Throws<InvalidOperationException>(() => s.Run(new { action = "animate_effect", effect = "Invert Colors",
            start = 0, end = 100, frameCount = 240 }));
        Assert.Equal(5, s.Frames.Count);
        string path = s.FilePath("animated.gmpanim");
        s.Run(new { action = "save", path });
        s.Run(new { action = "open", path });
        var clip = s.Frames.EditableTweenAt(3).Value;
        Assert.Equal(2, clip.Start);
        Assert.Equal(150, clip.Segment.Settings.Delay);
        Assert.Equal(EffectTweenEasing.SmoothStep, clip.Segment.Settings.Easing);
        s.Run(new { action = "animate_effect", effect = "Chromatic Aberration", parameterIndex = 0,
            start = 0, end = 2, frameCount = 2 });
        Assert.Equal(7, s.Frames.Count);
    }
}
