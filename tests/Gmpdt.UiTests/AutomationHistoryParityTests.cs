// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationHistoryParityTests
{
    [AvaloniaFact]
    public void UndoFromFirstSnapshotRewindsLiveLayerOpacityAndLeavesItRedoable()
    {
        using var session = new Session(transparent: false);
        var slider = session.Window.FindControl<Slider>("LayerOpacity")!;
        var initial = session.Sample();
        Assert.Equal(0, session.Document.HI);
        slider.Value = 35;
        Assert.Equal(0, session.Document.HI); // The drag has not been committed.
        var duringDrag = session.Sample();
        Assert.NotEqual(initial, duringDrag);

        var undo = session.Step("undo");
        Assert.Equal(initial, session.Sample());
        Assert.Equal(100, slider.Value);
        AssertState(undo, index: 0, changed: true, canUndo: false, canRedo: true);
        Assert.Equal("Layer Opacity", session.Document.Hist[1].Name);

        var redo = session.Step("redo");
        AssertState(redo, index: 1, changed: true, canUndo: true, canRedo: false);
        Assert.Equal(duringDrag, session.Sample());
        Assert.Equal(35, slider.Value);
    }

    [AvaloniaFact]
    public void UndoAndRedoReportWhetherTheySteppedAtTheBoundaries()
    {
        using var session = new Session();
        AssertState(session.Step("undo"), index: 0, changed: false, canUndo: false, canRedo: false);
        AssertState(session.Step("redo"), index: 0, changed: false, canUndo: false, canRedo: false);

        session.Call("paint_stroke", new
        {
            points = new[] { new { x = 8, y = 8 } }, size = 6, hardness = 100, color = "#FFFF0000",
        });
        Assert.Equal("#FFFF0000", session.Sample());
        AssertState(session.Step("redo"), index: 1, changed: false, canUndo: true, canRedo: false);
        AssertState(session.Step("undo"), index: 0, changed: true, canUndo: false, canRedo: true);
        Assert.Equal("#00000000", session.Sample());
        AssertState(session.Step("undo"), index: 0, changed: false, canUndo: false, canRedo: true);
        AssertState(session.Step("redo"), index: 1, changed: true, canUndo: true, canRedo: false);
        Assert.Equal("#FFFF0000", session.Sample());
    }

    [AvaloniaFact]
    public void UndoFinishesAndRewindsAnActualBrushGestureWithoutALateCommit()
    {
        using var session = new Session();
        var window = session.Window;
        var view = window.FindControl<DocumentView>("View")!;
        session.Call("set_editor", new { tool = "tool.brush", primary = "#FFFF0000", brushSize = 6, hardness = 100 });
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0);
        var where = view.TranslatePoint(new Point(rect.X + 8.5 * view.Zoom, rect.Y + 8.5 * view.Zoom), window)!.Value;
        window.MouseDown(where, MouseButton.Left);
        Assert.Equal(0, session.Document.HI);
        Assert.Equal("#FFFF0000", session.Sample());

        var undo = session.Step("undo");
        Assert.Equal("#00000000", session.Sample());
        AssertState(undo, index: 0, changed: true, canUndo: false, canRedo: true);
        window.MouseUp(where, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, session.Document.HI);
        AssertState(session.Step("redo"), index: 1, changed: true, canUndo: true, canRedo: false);
        Assert.Equal("#FFFF0000", session.Sample());
    }

    [AvaloniaFact]
    public void HistoryDoesNotUndoThroughUnfinishedGradientOrImplicitlyAcceptIt()
    {
        using var session = new Session();
        session.Call("draw_gradient", new
        {
            start = new { x = 1, y = 1 }, end = new { x = 15, y = 1 },
            first = "#FFFF0000", second = "#FF0000FF", finish = false,
        });
        Assert.True(session.Window.HasAutomationPendingDraft);
        Assert.Throws<InvalidOperationException>(() => session.Step("undo"));
        Assert.Throws<InvalidOperationException>(() => session.Step("redo"));
        Assert.True(session.Window.HasAutomationPendingDraft);
        Assert.Equal(0, session.Document.HI);
        Assert.Equal("#00000000", session.Sample());
        session.Call("cancel_edit");
        AssertState(session.Step("undo"), index: 0, changed: false, canUndo: false, canRedo: false);
    }

    private static void AssertState(JsonElement result, int index, bool changed, bool canUndo, bool canRedo)
    {
        Assert.Equal(index, result.GetProperty("index").GetInt32());
        Assert.Equal(changed, result.GetProperty("changed").GetBoolean());
        Assert.Equal(canUndo, result.GetProperty("canUndo").GetBoolean());
        Assert.Equal(canRedo, result.GetProperty("canRedo").GetBoolean());
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal Document Document => Window.FindControl<DocumentView>("View")!.Document;

        internal Session(bool transparent = true)
        {
            Window.Show();
            Call("new_image", new { width = 16, height = 16, transparent });
        }

        internal JsonElement Call(string command, object args = null) =>
            JsonSerializer.SerializeToElement(Window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

        internal JsonElement Step(string action) => Call("history", new { action });
        internal string Sample() => Call("sample_pixel", new { x = 8, y = 8 }).GetProperty("color").GetString();

        public void Dispose()
        {
            if (Window.HasAutomationPendingDraft) Call("cancel_edit");
            Document.MarkSaved();
            Window.Close();
        }
    }
}
