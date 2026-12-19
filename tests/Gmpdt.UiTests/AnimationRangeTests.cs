// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationRangeTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("gmpdt-range-");
    public void Dispose() => temp.Delete(recursive: true);

    [Fact]
    public void TimingTargetsAreOrderedStridedAndUndoableWithoutReplacingImages()
    {
        using var timeline = new AnimationTimeline();
        using var image = Px.Make(2, 2);
        for (int i = 0; i < 5; i++) timeline.Add(image, 100 + 10 * i);
        var original = Enumerable.Range(0, 5).Select(i => timeline[i]).ToArray();
        timeline.MarkSaved();
        int[] Delays() => Enumerable.Range(0, 5).Select(i => timeline[i].Delay).ToArray();
        int[] selection = [4, 2, 0, 1, 3];
        Assert.False(timeline.EditTiming([0], TimingAction.Set, 100));
        Assert.False(timeline.IsModified);
        Assert.True(timeline.EditTiming(selection, TimingAction.Interpolate, 100, 401, step: 2));
        Assert.Equal(new[] { 100, 110, 251, 130, 401 }, Delays());
        Assert.True(timeline.RestoreTiming(false));
        Assert.Equal(original.Select(frame => frame.Delay), Delays());
        Assert.True(timeline.RestoreTiming(true));
        timeline.EditTiming([4, 1, 0], TimingAction.Reverse);
        timeline.EditTiming([4], TimingAction.Offset, -100);
        timeline.EditTiming([0], TimingAction.Scale, 200);
        Assert.Equal(new[] { 802, 110, 251, 130, 20 }, Delays());
        for (int i = 0; i < 5; i++) Assert.Same(original[i].Image, timeline[i].Image);
        Assert.True(timeline.RestoreTiming(false));
        timeline.SetDelay(4, 1000);
        Assert.False(timeline.RestoreTiming(true));
        timeline.Move(4, -1);
        Assert.False(timeline.RestoreTiming(false));
        Assert.Equal(1000, timeline[3].Delay);
    }

    [AvaloniaFact]
    public void LinkedArtworkReusesOneTabAndHoldsSurviveSaveMoveAndDetach()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var timeline = window.AnimationFrames;
            using var source = new Document(4, 4, white: true);
            timeline.CaptureCel(source, 150);
            window.EditAnimationCel(0);
            var canvas = window.FindControl<DocumentView>("View")!;
            var doc = canvas.Document;
            timeline.RepeatRange([0], 2, true);
            timeline.SetDelay(1, 240);
            timeline.Move(1, -1);
            window.EditAnimationCel(0);
            Assert.Same(doc, canvas.Document);
            doc.Active.Bmp.SetPixel(2, 2, SD.Color.Red);
            doc.Commit("Ink");
            window.SyncEditedAnimationCel();
            Assert.NotEqual(timeline[0].Id, timeline[1].Id);
            Assert.Equal(240, timeline[0].Delay);
            Assert.Equal(150, timeline[1].Delay);
            Assert.Equal(SD.Color.Red.ToArgb(), timeline[0].Image.GetPixel(2, 2).ToArgb());
            Assert.True(timeline.MakeIndependent(0));
            doc.Active.Bmp.SetPixel(2, 2, SD.Color.Blue);
            doc.Commit("Recolor");
            window.SyncEditedAnimationCel();
            string path = Path.Combine(temp.FullName, "linked.gmpanim");
            AnimationTimeline.SaveProject(path, timeline);
            using var loaded = AnimationTimeline.LoadProject(path);
            Assert.False(loaded.IsLinked(0));
            Assert.True(loaded.IsLinked(1));
            Assert.Equal(loaded[1].ArtworkId, loaded[2].ArtworkId);
            Assert.Equal(SD.Color.Red.ToArgb(), loaded[0].Image.GetPixel(2, 2).ToArgb());
            Assert.Equal(SD.Color.Blue.ToArgb(), loaded[2].Image.GetPixel(2, 2).ToArgb());
            using var archive = ZipFile.OpenRead(path);
            Assert.Equal(3, archive.Entries.Count(entry => entry.Name.EndsWith(".ora")));
            using var manifest = JsonDocument.Parse(archive.GetEntry("manifest.json")!.Open());
            Assert.Equal(1, manifest.RootElement.GetProperty("Version").GetInt32());
            Assert.Equal(1, manifest.RootElement.GetProperty("Frames")[2].GetProperty("LinkedTo").GetInt32());
        }
        finally { window.AnimationFrames.MarkSaved(); window.Close(); }
    }

    [Fact]
    public void RepeatingSparseFramesKeepsOrderAndRejectsOversizeOrInvalidLinks()
    {
        using var timeline = new AnimationTimeline();
        using var image = Px.Make(2, 2);
        foreach (int delay in new[] { 50, 70, 90 }) timeline.Add(image, delay);
        Assert.Throws<InvalidOperationException>(() => timeline.RepeatRange([0, 1], 120, true));
        Assert.Equal(3, timeline.Count);
        Assert.Equal(3, timeline.RepeatRange([2, 0], 2, true));
        Assert.Equal(new[] { 50, 70, 90, 50, 90, 50, 90 }, Enumerable.Range(0, 7).Select(i => timeline[i].Delay));
        timeline.Duplicate(6);
        Assert.False(timeline.IsLinked(7));
        timeline.Replace(0, image);
        Assert.False(timeline.IsLinked(0));
        string path = Path.Combine(temp.FullName, "invalid.gmpanim");
        AnimationTimeline.SaveProject(path, timeline);
        using (var loaded = AnimationTimeline.LoadProject(path)) Assert.True(loaded.IsLinked(2));
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("manifest.json")!;
            string contents;
            using (var reader = new StreamReader(entry.Open())) contents = reader.ReadToEnd();
            entry.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open());
            writer.Write(contents.Replace("\"LinkedTo\":2", "\"LinkedTo\":7"));
        }
        Assert.Throws<InvalidDataException>(() => AnimationTimeline.LoadProject(path));
    }

    [AvaloniaFact]
    public async Task SelectionLoopsSparseFramesAndDialogCanRetargetHoldsWithoutReplacingRows()
    {
        var editor = new MainWindow();
        editor.Show();
        try
        {
            var timeline = editor.AnimationFrames;
            using var image = Px.Make(2, 2);
            foreach (int delay in new[] { 50, 70, 90, 150 }) timeline.Add(image, delay);
            editor.ShowAnimationTimeline();
            var window = Assert.IsType<AnimationTimelineWindow>(Assert.Single(editor.OwnedWindows));
            var list = window.FrameList;
            var rows = list.ItemsSource;
            list.SelectedItems.Add(list.Items[2]);
            window.PlayPreview();
            window.AdvancePlayback(50);
            Assert.Equal(2, window.PreviewIndex);
            window.AdvancePlayback(140);
            Assert.Equal(0, window.PreviewIndex);
            window.PausePreview();
            Assert.Equal(2, list.SelectedItems.Count);
            window.InvokeCommand("timeline.advanced");
            var dialog = Assert.Single(window.OwnedWindows);
            var fields = dialog.GetLogicalDescendants().ToArray();
            var operation = Assert.Single(fields.OfType<ComboBox>());
            operation.SelectedIndex = (int)TimingAction.Scale;
            var value = Assert.Single(fields.OfType<NumericUpDown>(), x => AutomationProperties.GetName(x) == "Scale (%)");
            value.Value = 200;
            Assert.Single(fields.OfType<Button>(), x => Equals(x.Content, "Apply"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Yield();
            Assert.Equal(new[] { 100, 70, 180, 150 }, Enumerable.Range(0, 4).Select(i => timeline[i].Delay));
            Assert.Same(rows, list.ItemsSource);
            Assert.Equal(2, list.SelectedItems.Count);
            window.InvokeCommand("timeline.undo");
            Assert.Equal(50, timeline[0].Delay);
            window.InvokeCommand("timeline.redo");
            Assert.Equal(180, timeline[2].Delay);
            window.InvokeCommand("timeline.link");
            Assert.Equal(6, timeline.Count);
            Assert.Equal(timeline[0].ArtworkId, timeline[3].ArtworkId);
            Assert.Equal(timeline[2].ArtworkId, timeline[4].ArtworkId);
        }
        finally { editor.AnimationFrames.MarkSaved(); editor.Close(); }
    }
}
