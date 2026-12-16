// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;
using Pointer = Avalonia.Input.Pointer;

namespace Gmpdt.UiTests;

public sealed class ArtistWorkspaceTests
{
    private sealed class Session : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-navigation-");
        internal readonly MainWindow Window;
        internal readonly DocumentView View;

        internal Session(bool navigate = false)
        {
            if (navigate) EditorOptInPreference.Save(Path.Combine(directory.FullName, "touch-navigation.txt"), true);
            Window = new MainWindow(Path.Combine(directory.FullName, "canvas-surround.json"));
            Window.ApplyEditorShortcuts(new());
            Window.Show();
            View = Window.FindControl<DocumentView>("View")!;
            Frame();
            View.RestoreViewport((1, 0, 0));
            View.Focus();
        }

        internal void Frame()
        {
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        internal Point At(double x, double y) => View.TranslatePoint(new Point(x, y), Window)!.Value;

        internal void Press(Pointer pointer, int x, int y) => View.RaiseEvent(new PointerPressedEventArgs(
            View, pointer, Window, At(x, y), 10, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
                PointerUpdateKind.LeftButtonPressed, 0, 1, 0, 0), KeyModifiers.None));

        internal void Move(Pointer pointer, int x, int y) => View.RaiseEvent(new PointerEventArgs(
            InputElement.PointerMovedEvent, View, pointer, Window, At(x, y), 20, new PointerPointProperties(
                RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other, 0, 1, 0, 0), KeyModifiers.None));

        internal void Release(Pointer pointer, int x, int y) => View.RaiseEvent(new PointerReleasedEventArgs(
            View, pointer, Window, At(x, y), 30, new PointerPointProperties(RawInputModifiers.None,
                PointerUpdateKind.LeftButtonReleased, 0, 0, 0, 0), KeyModifiers.None, MouseButton.Left));

        public void Dispose()
        {
            foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
            View.Document.MarkSaved();
            Window.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task FloatingPasteSurvivesNavigationAndRemainsUndoable()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int history = doc.HI;
        var image = Px.Make(20, 20);
        image.SetPixel(5, 5, SD.Color.Fuchsia);
        Assert.True(await s.Window.StagePlacedBitmapAsync(image, "Test", true, new SD.PointF(250, 180)));
        var bounds = s.Window.PlacementBounds;
        foreach (var key in new[] { PhysicalKey.B, PhysicalKey.Digit0, PhysicalKey.Minus })
        {
            s.Window.KeyPressQwerty(key, RawInputModifiers.Control);
            s.Frame();
            Assert.True(s.Window.HasPlacement);
            Assert.Equal(bounds, s.Window.PlacementBounds);
            Assert.Equal(history, doc.HI);
        }
        s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.False(s.Window.HasPlacement);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(SD.Color.Fuchsia.ToArgb(), doc.Active.Bmp.GetPixel(255, 185).ToArgb());
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, doc.HI);
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(SD.Color.Fuchsia.ToArgb(), doc.Active.Bmp.GetPixel(255, 185).ToArgb());
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        s.Window.ApplyEditorShortcuts(new() { ["redo"] = null });
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(history, doc.HI);
    }

    [AvaloniaFact]
    public void GradientSurvivesPanAndZoomThenEscapeDiscardsIt()
    {
        using var s = new Session();
        int history = s.View.Document.HI;
        s.Window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
        s.Frame();
        s.Window.MouseDown(s.At(80, 70), MouseButton.Left);
        s.Window.MouseMove(s.At(180, 100), RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(s.At(180, 100), MouseButton.Left);
        var finish = s.Window.FindControl<Button>("FinishEditAction")!;
        Assert.True(finish.IsEnabled);
        s.Window.MouseDown(s.At(160, 100), MouseButton.Middle);
        s.Window.MouseMove(s.At(130, 80), RawInputModifiers.MiddleMouseButton);
        s.Window.MouseUp(s.At(130, 80), MouseButton.Middle);
        s.Window.MouseWheel(s.At(160, 120), new Vector(0, 1), RawInputModifiers.Control);
        s.Frame();
        Assert.True(finish.IsEnabled);
        Assert.Equal(1.2, s.View.Zoom, 6);
        s.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(finish.IsEnabled);
        Assert.Equal(history, s.View.Document.HI);
        Assert.False(s.View.Document.Dirty);
    }

    [AvaloniaFact]
    public async Task FingerDrawingRemainsTheDefaultUntilNavigationIsEnabled()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int history = doc.HI;
        using var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        s.Press(finger, 80, 100);
        s.Move(finger, 140, 100);
        s.Release(finger, 140, 100);
        Assert.Equal(history + 1, doc.HI);
        Assert.NotEqual(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(100, 100).ToArgb());

        var settings = s.Window.ShowEditorSettingsAsync();
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(s.Window.OwnedWindows);
        var toggle = Assert.Single(dialog.GetLogicalDescendants().OfType<CheckBox>(), c => c.Name == "TouchNavigation");
        Assert.False(toggle.IsChecked);
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.Close();
        await settings;
        s.Press(finger, 120, 150);
        s.Release(finger, 120, 150);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(120, 150).ToArgb());
    }

    [AvaloniaFact]
    public void TwoFingersNavigateWithAnAnchoredMidpointAndAPalmCannotInterruptPenInput()
    {
        using var s = new Session(navigate: true);
        var doc = s.View.Document;
        int history = doc.HI;
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        using var pen = new Pointer(Pointer.GetNextFreeId(), PointerType.Pen, true);
        s.Press(first, 70, 100);
        s.Move(first, 80, 100);
        Assert.Equal(1, s.View.Zoom);
        s.Press(second, 180, 100);
        s.Move(second, 230, 100);
        Assert.Equal(1.5, s.View.Zoom, 6);
        var anchor = s.View.ToImageUnclamped(new Point(155, 100));
        Assert.Equal(130f, anchor.X, 4);
        Assert.Equal(100f, anchor.Y, 4);
        first.Capture(null);
        s.Move(second, 240, 120);
        s.Release(second, 240, 120);
        Assert.Equal(1.5, s.View.Zoom, 6);
        Assert.Equal(history, doc.HI);
        Assert.False(doc.Dirty);

        s.View.RestoreViewport((1, 0, 0));
        s.Press(first, 50, 200);
        s.Press(pen, 80, 100);
        s.Press(second, 210, 200);
        s.Move(first, 60, 210);
        s.Release(second, 210, 200);
        s.Release(first, 60, 210);
        Assert.Equal(history, doc.HI);
        s.Move(pen, 160, 100);
        s.Release(pen, 160, 100);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(1, s.View.Zoom);
        Assert.NotEqual(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(110, 100).ToArgb());
        Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(60, 210).ToArgb());
    }

    [AvaloniaFact]
    public void WheelUsesEditorToolsAndHonorsExistingCustomShortcutProfiles()
    {
        using var s = new Session();
        var tools = s.Window.FindControl<ListBox>("ToolBox")!;
        s.Window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var wheel = Assert.Single(s.Window.OwnedWindows);
        var fill = wheel.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Tag, PaintTool.LassoFill));
        fill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Lasso Fill", AutomationProperties.GetName((ListBoxItem)tools.SelectedItem!));
        s.Window.ApplyEditorShortcuts(new()
        {
            ["pencil"] = new(Key.Q, KeyModifiers.None),
            ["eraser"] = new(Key.X, KeyModifiers.None),
            ["brush"] = new(Key.F2, KeyModifiers.None),
        });
        foreach (var pair in new[] { (PhysicalKey.Q, "Pencil"), (PhysicalKey.X, "Eraser"), (PhysicalKey.F2, "Paintbrush") })
        {
            s.View.Focus();
            s.Window.KeyPressQwerty(pair.Item1, RawInputModifiers.None);
            Assert.Equal(pair.Item2, AutomationProperties.GetName((ListBoxItem)tools.SelectedItem!));
            Assert.Empty(s.Window.OwnedWindows);
        }
        Assert.False(s.View.Document.Dirty);
    }
}
