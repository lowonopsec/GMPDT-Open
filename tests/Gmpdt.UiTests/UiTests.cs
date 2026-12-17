using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public class UiTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }
        public DocumentView View { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            Assert.NotNull(View);
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = State(Window).GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

    private static JsonElement State(MainWindow window) => Execute(window, "get_state");

    private static Point ToWindow(DocumentView view, Window window, float ix, float iy)
    {
        var rect = view.ImageRect;
        Assert.True(rect.Width > 0, "image rect should be laid out");
        var local = new Point(rect.X + ix * view.Zoom, rect.Y + iy * view.Zoom);
        var p = view.TranslatePoint(local, window);
        Assert.NotNull(p);
        return p.Value;
    }

    private static (float X, float Y) CenterOf(DocumentView view) =>
        (view.Document.W / 2f, view.Document.H / 2f);

    private static int PixelAt(DocumentView view, int x, int y)
    {
        var bmp = view.Document.Composite();
        var data = Px.Get(bmp);
        return data[y * bmp.Width + x];
    }

    private static SKBitmap CaptureFrame(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var png = new MemoryStream();
        frame.Save(png);
        png.Position = 0;
        return SKBitmap.Decode(png);
    }

    private static bool HasStrokeNear(SKBitmap frame, Point point)
    {
        int x = (int)Math.Round(point.X), y = (int)Math.Round(point.Y);
        for (int dy = -5; dy <= 5; dy++)
            for (int dx = -5; dx <= 5; dx++)
                if (Math.Abs(frame.GetPixel(x + dx, y + dy).Red - 160) > 20) return true;
        return false;
    }

    private static void ClickControl(Window window, Control control)
    {
        var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(p);
        window.MouseDown(p.Value, MouseButton.Left);
        window.MouseUp(p.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickButton(Window window, string name) => ClickControl(window,
        window.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == name));

    private static Window OpenDialog(Window owner, string title)
    {
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(owner.OwnedWindows, window => window.Title == title);
        using var frame = dialog.CaptureRenderedFrame();
        return dialog;
    }

    private static void ClickDialogButton(Window dialog, string label) => ClickControl(dialog,
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label)));

    [AvaloniaFact]
    public void Window_Shows_Document_With_Layout()
    {
        using var s = new Session();
        var view = s.View;
        Assert.Equal(800, view.Document.W);
        Assert.Equal(600, view.Document.H);
        Assert.Single(view.Document.Layers);
        Assert.True(view.Zoom > 0.1 && view.Zoom < 4, $"unexpected fit zoom {view.Zoom}");
        s.Window.CaptureRenderedFrame();
        Assert.True(view.ImageRect.Width > 0);

        var window = s.Window;
        Point Origin(Control control) => control.TranslatePoint(default, window).Value;
        var tools = window.FindControl<ListBox>("ToolBox");
        var history = window.FindControl<ListBox>("HistoryList");
        var layers = window.FindControl<ListBox>("LayerList");
        var colors = window.FindControl<HsvColorPicker>("ColorWheel");
        Assert.True(Origin(tools).X < Origin(view).X && Origin(view).X < Origin(history).X);
        Assert.True(Origin(history).Y < Origin(layers).Y && Origin(layers).Y < Origin(colors).Y);
        Assert.True(Origin(window.FindControl<StackPanel>("ActionStrip")).Y < Origin(tools).Y);
    }

    [AvaloniaFact]
    public void New_Image_Tab_Keeps_Pixels_History_And_Viewport_Per_Document()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var first = view.Document;
        var point = ToWindow(view, window, 400, 300);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        var firstPixel = PixelAt(view, 400, 300);
        Assert.NotEqual(-1, firstPixel);
        Assert.True(first.Dirty);
        ClickButton(window, "Zoom In");
        var viewport = (view.Zoom, view.PanX, view.PanY);

        window.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.Control);
        var dialog = OpenDialog(window, "New Image");
        dialog.GetVisualDescendants().OfType<ComboBox>().Single(control => control.Name == "NewCanvasBackground").SelectedIndex = 1;
        ClickDialogButton(dialog, "OK");
        Assert.NotSame(first, view.Document);
        Assert.Equal(0, PixelAt(view, 400, 300));
        Assert.Equal(2, State(window).GetProperty("tabs").GetArrayLength());

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(first, view.Document);
        Assert.Equal(viewport, (view.Zoom, view.PanX, view.PanY));
        Assert.Equal(firstPixel, PixelAt(view, 400, 300));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 400, 300));

        ClickButton(window, "Untitled");
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.NotSame(first, view.Document);
        Assert.Equal(0, PixelAt(view, 400, 300));
        Assert.Single(view.Document.Hist);
    }

    [AvaloniaFact]
    public void Artist_Panels_Select_Hidden_Refs_Without_Changing_Visibility_And_Link_The_Toolbar()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;
        doc.Active.Settings = new LayerSettings(FloodReference: true);
        doc.Active.Name = "Ink";
        doc.Active.Visible = false;
        doc.AddLayer();
        var history = doc.HI;
        void Open(string name) => window.FindControl<MenuItem>(name).RaiseEvent(
            new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Open("LayerFinder");
        var dialog = OpenDialog(window,"Find Layer");
        var controls = dialog.GetVisualDescendants().ToArray();
        controls.OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "Search layers").Text = "ink";
        controls.OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == "Filter layers").SelectedItem = "Reference";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1,controls.OfType<ListBox>().Single(list => list.GetType() == typeof(ListBox)).ItemCount);
        ClickDialogButton(dialog,"Select layer");
        Assert.Equal("Ink",doc.Active.Name);
        Assert.False(doc.Active.Visible);
        Open("LayerFinder");
        ClickDialogButton(OpenDialog(window,"Find Layer"),"Cancel");
        Assert.Equal("Ink",doc.Active.Name);

        Open("FloatBrushControls");
        var floating = OpenDialog(window,"Brush Controls");
        var tracks = floating.GetVisualDescendants().OfType<Slider>().ToArray();
        Assert.Equal(2,tracks.Length);
        tracks[1].SetCurrentValue(Slider.ValueProperty,42d);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(42,window.FindControl<Slider>("OpacitySlider").Value);
        window.FindControl<NumericUpDown>("BrushSize").Value = 33m;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(window.FindControl<Slider>("BrushSizeSlider").Value,tracks[0].Value);
        floating.Close();
        Assert.Equal(history,doc.HI);
    }

    [AvaloniaFact]
    public void Oriented_Canvas_Maps_Pencil_And_Resets_Without_Editing_The_Image()
    {
        using var s = new Session();
        var view = s.View;
        var window = s.Window;
        void Orient(string command)
        {
            window.FindControl<MenuItem>(command).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
        }
        window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        using (window.CaptureRenderedFrame()) { }
        var size = view.Bounds.Size;
        view.RestoreViewport((1, size.Width/2-400, size.Height/2-300));
        var original = ToWindow(view,window,430.5f,310.5f);
        Orient("MirrorCanvasView");
        var mirrored = ToWindow(view,window,430.5f,310.5f);
        Assert.True(mirrored.X < original.X, $"Original {original}, mirrored {mirrored}, transform {view.RenderTransform}, size {size}");
        Orient("TurnViewRight");
        Assert.Equal(size.Width,view.Bounds.Height,1);
        Assert.Equal(size.Height,view.Bounds.Width,1);
        Assert.Single(view.Document.Hist);
        var point = ToWindow(view,window,430.5f,310.5f);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Orient("ResetCanvasView");
        Assert.Equal(original, ToWindow(view,window,430.5f,310.5f));
        Assert.Equal(2,view.Document.Hist.Count);
        Assert.Equal(System.Drawing.Color.Black.ToArgb(),PixelAt(view,430,310));
    }

    [AvaloniaFact]
    public void New_Canvas_Illustration_Uses_One_Undo_Base_And_Honors_The_Storage_Limit()
    {
        using var s = new Session();
        var window = s.Window;
        window.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.Control);
        var dialog = OpenDialog(window, "New Image");
        var controls = dialog.GetVisualDescendants().ToArray();
        var template = controls.OfType<ComboBox>().Single(c => c.Name == "NewIllustrationLayers");
        var ok = controls.OfType<Button>().Single(b => Equals(b.Content, "OK"));
        Assert.Equal("Single layer", template.SelectedItem);
        template.SelectedItem = "Illustration (8 layers)";
        Assert.Equal(1, template.SelectedIndex);
        controls.OfType<ComboBox>().Single(c => c.Name == "NewCanvasPreset").SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            label => label.Text?.Contains("Too large for recovery copies") == true);
        controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasHeight").Value = 600;
        var width = controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasWidth");
        width.Value = 16000;
        Assert.False(ok.IsEnabled);
        width.Value = 800;
        ClickDialogButton(dialog, "OK");
        var doc = s.View.Document;
        Assert.Single(doc.Hist);
        Assert.Equal(8, doc.Layers.Count);
        Assert.Equal("Sketch", doc.Active.Name);
        Assert.True(doc.Layers[5].Settings.FloodReference);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Brush_Transparent_Ink_Paints_Alpha_And_Quick_Eraser_Restores_The_Brush()
    {
        using var s = new Session();
        var window = s.Window;
        window.ApplyEditorShortcuts(new());
        var toggle = window.FindControl<ToggleButton>("TransparentInk");
        window.KeyPressQwerty(PhysicalKey.X, RawInputModifiers.None);
        Assert.True(toggle.IsChecked);
        window.FindControl<NumericUpDown>("BrushSize").Value = 14;
        var point = ToWindow(s.View, window, 400, 300);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.True((PixelAt(s.View,400,300) >>> 24) < 255);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(s.View,400,300));
        ClickControl(window,toggle);
        Assert.False(toggle.IsChecked);
        window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
        Assert.False(toggle.IsVisible);
        window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
        Assert.True(toggle.IsVisible);
        Assert.Equal(14, window.FindControl<NumericUpDown>("BrushSize").Value);
    }

    [AvaloniaFact]
    public void New_Canvas_Print_Preset_Uses_Dpi_And_Orientation_And_Creates_One_Snapshot()
    {
        using var s = new Session();
        var window = s.Window;
        window.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.Control);
        var dialog = OpenDialog(window, "New Image");
        var controls = dialog.GetVisualDescendants().ToArray();
        controls.OfType<ComboBox>().Single(c => c.Name == "NewCanvasGroup").SelectedIndex = 1;
        controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasDpi").Value = 150;
        controls.OfType<ComboBox>().Single(c => c.Name == "NewCanvasPreset").SelectedIndex = 1;
        Assert.Equal(1240m, controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasWidth").Value);
        Assert.Equal(1754m, controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasHeight").Value);
        using (dialog.CaptureRenderedFrame()) { }
        ClickDialogButton(dialog, "Swap width / height");
        Assert.Equal(1754m, controls.OfType<NumericUpDown>().Single(c => c.Name == "NewCanvasWidth").Value);
        controls.OfType<ComboBox>().Single(c => c.Name == "NewCanvasBackground").SelectedIndex = 2;
        ClickDialogButton(dialog, "OK");
        Assert.Equal(1754, s.View.Document.W);
        Assert.Equal(1240, s.View.Document.H);
        Assert.Equal(150, window.ActiveDrawingGuides!.Dpi);
        Assert.Equal(System.Drawing.Color.Black.ToArgb(), PixelAt(s.View, 20, 20));
        Assert.Single(s.View.Document.Hist);
    }

    [AvaloniaFact]
    public void Open_Tab_Close_Can_Cancel_Then_Save_Without_Losing_The_Other_Tab()
    {
        using var s = new Session();
        var window = s.Window;
        var first = s.View.Document;
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-tabs-{Guid.NewGuid():N}.png");
        try
        {
            using (var bitmap = Px.Make(32, 24)) DocumentIo.Export(bitmap, path);
            Execute(window, "open_image", new { path });
            var opened = s.View.Document;
            Assert.NotSame(first, opened);
            Assert.Equal(32, opened.W);
            window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            Assert.True(opened.Dirty);
            Assert.Throws<InvalidOperationException>(() => Execute(window, "close_tab", new { index = 1 }));

            window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
            ClickDialogButton(OpenDialog(window, "Unsaved changes"), "Cancel");
            Assert.Same(opened, s.View.Document);

            ClickButton(window, "Close " + Path.GetFileName(path));
            ClickDialogButton(OpenDialog(window, "Unsaved changes"), "Save");
            Assert.Same(first, s.View.Document);
            Assert.Equal(1, State(window).GetProperty("tabs").GetArrayLength());
            using var saved = DocumentIo.Open(path);
            Assert.Equal(unchecked((int)0xff000000), saved.Active.Bmp.GetPixel(0, 0).ToArgb());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [AvaloniaFact]
    public void Dirty_Tab_Discard_Clears_The_Empty_Editor_And_Window_Close_Can_Cancel()
    {
        using var s = new Session();
        var window = s.Window;
        window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        window.Close();
        ClickDialogButton(OpenDialog(window, "Unsaved changes"), "Cancel");
        Assert.True(window.IsVisible);
        Assert.True(s.View.Document.Dirty);

        window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
        ClickDialogButton(OpenDialog(window, "Unsaved changes"), "Discard");
        Assert.Null(s.View.Document);
        Assert.Equal(0, State(window).GetProperty("tabs").GetArrayLength());
        Assert.True(window.FindControl<TextBlock>("EmptyDocumentStrip").IsVisible);
        Assert.Empty(window.FindControl<ListBox>("HistoryList").Items);
    }

    [AvaloniaFact]
    public void Document_Overflow_Lists_Hidden_Tabs_And_Keeps_The_Active_Tab_Visible()
    {
        using var s = new Session();
        var window = s.Window;
        var overflow = window.FindControl<Button>("DocumentOverflow");
        var strip = window.FindControl<StackPanel>("DocumentTabs");
        Assert.False(overflow.IsVisible);

        Execute(window, "new_image", new { name = "Wide canvas", width = 64, height = 32 });
        Execute(window, "new_image", new { name = "Transparent study", width = 32, height = 64, transparent = true });
        window.CaptureRenderedFrame();
        Assert.False(overflow.IsVisible);
        Assert.All(strip.Children, tab => Assert.True(tab.IsVisible));

        window.Width = 840;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Assert.True(overflow.IsVisible);
        Assert.False(strip.Children[1].IsVisible);
        Assert.True(strip.Children[2].IsVisible);

        ClickControl(window, overflow);
        var flyout = Assert.IsType<MenuFlyout>(overflow.Flyout);
        var hidden = Assert.Single(flyout.ItemsSource.Cast<MenuItem>());
        Assert.Equal("Wide canvas", AutomationProperties.GetName(hidden));
        Assert.NotNull(Assert.IsType<Image>(hidden.Icon).Source);
        Assert.True(hidden.Bounds.Width > 38, "The popup should lay out its document choice");
        hidden.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Wide canvas", s.View.Document.Name);
        Assert.True(strip.Children[1].IsVisible);
        Assert.False(strip.Children[2].IsVisible);

        ClickControl(window, overflow);
        var reopened = Assert.IsType<MenuFlyout>(overflow.Flyout);
        var newHidden = Assert.Single(reopened.ItemsSource.Cast<MenuItem>());
        Assert.Equal("Transparent study", AutomationProperties.GetName(newHidden));
        Assert.True(newHidden.Bounds.Width > 38);
        reopened.Hide();

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Equal("Transparent study", s.View.Document.Name);
        Assert.True(strip.Children[2].IsVisible);

        window.Width = 1390;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Assert.False(overflow.IsVisible);
        Assert.All(strip.Children, tab => Assert.True(tab.IsVisible));
    }

    [AvaloniaFact]
    public void Brush_Stroke_Paints_Pixels_And_Undo_Restores()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var center = CenterOf(view);
        int cx = (int)center.X, cy = (int)center.Y;
        int before = PixelAt(view, cx, cy);

        var p1 = ToWindow(view, window, center.X - 40, center.Y);
        var p2 = ToWindow(view, window, center.X + 40, center.Y);
        window.MouseDown(p1, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(new Point((p1.X + p2.X) / 2, p1.Y), RawInputModifiers.LeftMouseButton);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        int painted = PixelAt(view, cx, cy);
        Assert.NotEqual(before, painted);
        Assert.Equal(255, (painted >> 24) & 255);

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, PixelAt(view, cx, cy));

        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(painted, PixelAt(view, cx, cy));
    }

    [AvaloniaFact]
    public void Keyboard_Shortcuts_Switch_Tools()
    {
        using var s = new Session();
        var window = s.Window;
        var tools = window.FindControl<ListBox>("ToolBox");
        string SelectedTool() => AutomationProperties.GetName((ListBoxItem)tools.SelectedItem);
        Assert.Equal("Paintbrush", SelectedTool());

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Eraser", SelectedTool());

        window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Pencil", SelectedTool());

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Paint Bucket", SelectedTool());

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Paintbrush", SelectedTool());
    }

    [AvaloniaFact]
    public void Layer_Buttons_Add_Duplicate_And_Delete()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        Assert.Single(view.Document.Layers);

        ClickButton(window, "Add New Layer");
        Assert.Equal(2, view.Document.Layers.Count);

        ClickButton(window, "Duplicate Layer");
        Assert.Equal(3, view.Document.Layers.Count);

        ClickButton(window, "Delete Layer");
        Assert.Equal(2, view.Document.Layers.Count);

        ClickButton(window, "Merge Layer Down");
        Assert.Single(view.Document.Layers);
    }

    [AvaloniaFact]
    public void Workspace_Tools_Palette_History_And_Zoom_Can_Be_Used_From_Their_Panels()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var tools = window.FindControl<ListBox>("ToolBox");
        var pencil = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Pencil");
        ClickControl(window, pencil);
        Assert.Equal("Pencil", window.FindControl<TextBlock>("CurrentTool").Text);

        ClickButton(window, "#F70808");
        Assert.Equal("#F70808", window.FindControl<TextBox>("PrimaryHex").Text);
        var (x, y) = CenterOf(view);
        var center = ToWindow(view, window, x, y);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Assert.Equal(unchecked((int)0xFFF70808), PixelAt(view, (int)x, (int)y));

        var history = window.FindControl<ListBox>("HistoryList");
        var first = history.ContainerFromIndex(0);
        Assert.NotNull(first);
        ClickControl(window, first);
        Assert.Equal(-1, PixelAt(view, (int)x, (int)y));

        double zoom = view.Zoom;
        ClickButton(window, "Zoom In");
        Assert.Equal(zoom * 1.25, view.Zoom, precision: 8);
    }

    [AvaloniaFact]
    public void Brush_Size_Field_Buttons_And_Brackets_Update_The_Brush_And_Eraser()
    {
        using var s = new Session();
        var window = s.Window;
        var size = window.FindControl<NumericUpDown>("BrushSize");
        var options = window.FindControl<StackPanel>("BrushOptions");
        Assert.Equal(4m, size.Value);
        ClickButton(window, "Increase brush size");
        Assert.Equal(5m, size.Value);
        window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.Control);
        Assert.Equal(10m, size.Value);
        window.KeyPressQwerty(PhysicalKey.BracketLeft, RawInputModifiers.None);
        Assert.Equal(9m, size.Value);

        var entry = size.GetVisualDescendants().OfType<TextBox>().Single();
        ClickControl(window, entry);
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        window.KeyTextInput("0.25");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(0.25m, size.Value);
        ClickButton(window, "Decrease brush size");
        Assert.Equal(0.25m, size.Value);

        window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Assert.False(options.IsVisible);
        Assert.True(window.FindControl<StackPanel>("PaintOpacityOptions").IsVisible);
        window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.None);
        Assert.Equal(0.25m, size.Value);

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Assert.True(options.IsVisible);
        window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.None);
        Assert.Equal(1.25m, size.Value);
        Assert.Equal(0.625, s.View.BrushRadius);
    }

    [AvaloniaFact]
    public void Brush_Antialias_Toggle_Changes_Stroke_Edge_Coverage()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;
        var point = ToWindow(s.View, window, 300.25f, 250.25f);
        int black = unchecked((int)0xFF000000);

        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.Contains(Px.Get(doc.Active.Bmp), pixel => pixel != -1 && pixel != black);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);

        ClickControl(window, window.FindControl<ToggleButton>("BrushAntialias"));
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        var pixels = Px.Get(doc.Active.Bmp);
        Assert.Contains(black, pixels);
        Assert.DoesNotContain(pixels, pixel => pixel != -1 && pixel != black);
    }

    [AvaloniaFact]
    public void Brush_Pane_Is_Visible_Only_For_Paintbrush_And_Lists_Presets()
    {
        using var s = new Session();
        var window = s.Window;
        var pane = window.FindControl<DockPanel>("BrushPane");
        var list = window.FindControl<ListBox>("BrushPaneList");
        Assert.NotNull(pane);
        Assert.NotNull(list);
        Assert.True(pane.IsVisible);
        Assert.Equal(BrushPreset.Builtins.TakeWhile(preset => preset.Name != "Watercolor").Select(preset => preset.Name),
            list.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName));
        Assert.Equal(220, pane.Bounds.Width);
        Assert.All(list.Items.OfType<ListBoxItem>(), item =>
            Assert.True(((DockPanel)item.Content).Children.OfType<Image>().Single().Source != null));

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.IsVisible);

        window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.IsVisible);

        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.IsVisible);
    }

    [AvaloniaFact]
    public void Selecting_A_Brush_Preset_Changes_Defaults_And_Painted_Pixels()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var size = window.FindControl<NumericUpDown>("BrushSize");
        var list = window.FindControl<ListBox>("BrushPaneList");
        var (x, y) = CenterOf(view);
        int cx = (int)x, cy = (int)y;
        var point = ToWindow(view, window, x, y);

        size.Value = 40m;
        Assert.Equal(20.0, view.BrushRadius);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(unchecked((int)0xFF000000), PixelAt(view, cx, cy));

        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(-1, PixelAt(view, cx, cy));

        list.SelectedItem = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Soft Airbrush");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(78m, size.Value);
        Assert.Equal(39.0, view.BrushRadius);

        size.Value = 50m;
        Assert.Equal(25.0, view.BrushRadius);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        int soft = PixelAt(view, cx, cy);
        Assert.NotEqual(-1, soft);
        Assert.NotEqual(unchecked((int)0xFF000000), soft);
        Assert.InRange((soft >> 16) & 255, 120, 220);
    }

    [AvaloniaFact]
    public void Brush_Size_Slider_And_Exact_Input_Stay_In_Sync_Without_Editing_Presets()
    {
        using var s = new Session();
        var window = s.Window;
        var size = window.FindControl<NumericUpDown>("BrushSize");
        var slider = window.FindControl<Slider>("BrushSizeSlider");
        var presets = window.FindControl<ListBox>("BrushPaneList");
        Assert.True(slider.IsVisible);
        var originalPreset = presets.SelectedItem;
        size.Value = 4.37m;
        double fine = slider.Value;
        Assert.Equal(4.37m, size.Value);
        Assert.Equal(2.185, s.View.BrushRadius, 6);
        slider.Value = 50;
        Assert.Equal(11m, size.Value);
        Assert.Equal(5.5, s.View.BrushRadius);
        using (CaptureFrame(window)) { }
        var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
        var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
        var later = new Point(center.X + 16, center.Y);
        window.MouseDown(center, MouseButton.Left);
        window.MouseMove(later, RawInputModifiers.LeftMouseButton);
        window.MouseUp(later, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(size.Value > 11m);
        Assert.Equal((double)size.Value!.Value / 2, s.View.BrushRadius);
        slider.Value = slider.Maximum;
        Assert.Equal(500m, size.Value);
        slider.Value = slider.Minimum;
        Assert.Equal(.25m, size.Value);
        Assert.Same(originalPreset, presets.SelectedItem);
        Assert.Single(s.View.Document.Hist);

        size.Value = 4.37m;
        Assert.Equal(fine, slider.Value, 6);
        var list = window.FindControl<ListBox>("ToolBox");
        list.SelectedItem = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Text");
        Assert.False(slider.IsVisible);
        list.SelectedItem = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Paintbrush");
        Assert.True(slider.IsVisible);
        presets.SelectedItem = presets.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Soft Airbrush");
        Assert.Equal(78m, size.Value);
        Assert.True(slider.Value > fine);
    }

    [AvaloniaFact]
    public void Brush_Size_Preview_Tracks_Canvas_Zoom_And_Clips_Instead_Of_Shrinking()
    {
        using var s = new Session();
        var window = s.Window;
        var slider = window.FindControl<Slider>("BrushSizeSlider");
        var zoom = window.FindControl<Slider>("ZoomSlider");
        var popup = window.FindControl<Popup>("BrushSizePreviewPopup");
        var ring = window.FindControl<BrushSizePreviewRing>("BrushSizePreviewRing");
        var size = window.FindControl<NumericUpDown>("BrushSize");
        var label = window.FindControl<TextBlock>("BrushSizePreviewLabel");
        Assert.False(popup.IsOpen);
        slider.Value = 64;
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);
        Assert.Equal((double)size.Value!.Value * s.View.Zoom, ring.Diameter, 5);
        double before = ring.Diameter;
        zoom.Value = Math.Log(2 / .02) / Math.Log(3200);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ring.Diameter > before);
        Assert.Equal((double)size.Value!.Value * s.View.Zoom, ring.Diameter, 5);
        slider.Value = slider.Maximum;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("cropped", label.Text);
        Assert.Equal(500 * s.View.Zoom, ring.Diameter, 5);
        Assert.True(ring.Height < ring.Diameter);
        window.FindControl<ListBox>("ToolBox").SelectedItem = window.FindControl<ListBox>("ToolBox")
            .Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Text");
        Assert.False(popup.IsOpen);
        Assert.Single(s.View.Document.Hist);
    }

    [AvaloniaFact]
    public void Soft_Airbrush_Darkens_A_Second_Pass_Without_Lifting_And_Undoes_As_One_Stroke()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var list = window.FindControl<ListBox>("BrushPaneList");
        list.SelectedItem = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Soft Airbrush");
        var (x, y) = CenterOf(view);
        var from = ToWindow(view, window, x - 100, y);
        var to = ToWindow(view, window, x + 100, y);
        int SampleRed() => (PixelAt(view, (int)x, (int)y) >> 16) & 255;
        void Sweep(Point start, Point end)
        {
            for (int i = 1; i <= 12; i++)
            {
                var point = new Point(start.X + (end.X - start.X) * i / 12, start.Y);
                window.MouseMove(point, RawInputModifiers.LeftMouseButton);
            }
            Dispatcher.UIThread.RunJobs();
        }
        window.MouseDown(from, MouseButton.Left);
        Sweep(from, to);
        int first = SampleRed();
        Sweep(to, from);
        Assert.InRange(first, 25, 235);
        Assert.InRange(SampleRed(), 0, first - 12);
        Assert.Single(view.Document.Hist);
        window.MouseUp(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, view.Document.Hist.Count);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(255, SampleRed());
    }

    [AvaloniaFact]
    public void Tab_Switch_Preserves_Pending_Gradient_On_Original_Document()
    {
        using var s = new Session();
        var first = s.View.Document;
        Execute(s.Window, "new_image", new { width = 800, height = 600 });
        var second = s.View.Document;
        s.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(first, s.View.Document);

        s.Window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
        DragCanvas(s.Window, s.View, 200, 300, 600, 300);
        Assert.True(State(s.Window).GetProperty("gradientPending").GetBoolean());
        s.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(second, s.View.Document);
        Assert.Single(second.Hist);
        s.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(first, s.View.Document);
        Assert.Equal(2, first.Hist.Count);
        Assert.Equal(unchecked((int)0xff000000), PixelAt(s.View, 100, 250));
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(s.View, 100, 250));
    }

    [AvaloniaFact]
    public void Ctrl_S_Includes_Pending_Gradient_In_Project_And_Undo_History()
    {
        using var s = new Session();
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-draft-save-{Guid.NewGuid():N}.gmpdt");
        try
        {
            DocumentIo.Save(s.View.Document, path);
            s.Window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
            DragCanvas(s.Window, s.View, 200, 300, 600, 300);
            Assert.True(State(s.Window).GetProperty("gradientPending").GetBoolean());
            s.Window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            using var saved = DocumentIo.Open(path);
            Assert.Equal(unchecked((int)0xff000000), saved.Composite().GetPixel(100, 250).ToArgb());
            Assert.False(s.View.Document.Dirty);
            Assert.False(State(s.Window).GetProperty("gradientPending").GetBoolean());
            saved.Undo();
            Assert.Equal(-1, saved.Composite().GetPixel(100, 250).ToArgb());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Save_As_Rechecks_Pending_Gradient_Only_On_The_Target_Tab()
    {
        using var s = new Session();
        var original = s.View.Document;
        var folder = Directory.CreateTempSubdirectory("gmpdt-draft-save-as-");
        try
        {
            Execute(s.Window, "new_image", new { width = 32, height = 32 });
            var active = s.View.Document;
            var gradient = new { start = new { x = 8, y = 8 }, end = new { x = 24, y = 8 }, finish = false };
            Execute(s.Window, "draw_gradient", gradient);
            Assert.True(await s.Window.SavePickedDocumentAsync(original, Path.Combine(folder.FullName, "original.gmpdt")));
            Assert.True(State(s.Window).GetProperty("gradientPending").GetBoolean());
            Assert.Single(active.Hist);

            string path = Path.Combine(folder.FullName, "active.gmpdt");
            Assert.True(await s.Window.SavePickedDocumentAsync(active, path));
            Assert.False(State(s.Window).GetProperty("gradientPending").GetBoolean());
            Assert.Equal(2, active.Hist.Count);
            var previous = File.ReadAllBytes(path);
            var replace = s.Window.SavePickedDocumentAsync(active, path);
            Dispatcher.UIThread.RunJobs();
            var prompt = Assert.Single(s.Window.OwnedWindows);
            Assert.Equal("Replace existing image?", prompt.Title);
            Execute(s.Window, "draw_gradient", gradient);
            var ok = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "OK"));
            ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(await replace);
            Assert.True(State(s.Window).GetProperty("gradientPending").GetBoolean());
            Assert.Equal(previous, File.ReadAllBytes(path));
        }
        finally { folder.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Export_Includes_Pending_Gradient_Without_Marking_Original_Saved()
    {
        using var s = new Session();
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-draft-export-{Guid.NewGuid():N}.png");
        try
        {
            s.Window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
            DragCanvas(s.Window, s.View, 200, 300, 600, 300);
            Assert.True(State(s.Window).GetProperty("gradientPending").GetBoolean());
            await s.Window.ExportPickedImageAsync(s.View.Document, path, null);
            using var saved = DocumentIo.Open(path);
            Assert.Equal(unchecked((int)0xff000000), saved.Composite().GetPixel(100, 250).ToArgb());
            Assert.True(s.View.Document.Dirty);
            Assert.Equal(2, s.View.Document.Hist.Count);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [AvaloniaFact]
    public void Gradient_Previews_Before_Enter_And_Creates_One_Undoable_Edit()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var tools = window.FindControl<ListBox>("ToolBox");
        var gradient = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Gradient");
        ClickControl(window, gradient);
        Assert.True(window.FindControl<StackPanel>("GradientOptions").IsVisible);
        DragCanvas(window, view, 200, 300, 600, 300);

        Assert.True(State(window).GetProperty("gradientPending").GetBoolean());
        Assert.False(view.Document.Dirty);
        Assert.Single(view.Document.Hist);
        Assert.Equal(-1, PixelAt(view, 100, 250));
        var previewPoint = ToWindow(view, window, 100, 250);
        using var frame = CaptureFrame(window);
        Assert.Equal(0, frame.GetPixel((int)previewPoint.X, (int)previewPoint.Y).Red);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.False(State(window).GetProperty("gradientPending").GetBoolean());
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 100, 250));
        Assert.InRange(PixelAt(view, 400, 250) & 255, 126, 130);
        Assert.Equal(-1, PixelAt(view, 700, 250));
        Assert.Equal("Gradient", view.Document.Hist[view.Document.HI].Name);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 100, 250));
    }

    [AvaloniaFact]
    public void Gradient_Modes_Mask_And_Editable_Handles_Use_The_Real_Tool()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
        Assert.Equal("Gradient", State(window).GetProperty("activeTool").GetString());
        Execute(window, "select_rectangle", new { x = 200, y = 200, width = 350, height = 200 });
        var mode = window.FindControl<ComboBox>("GradientMode");

        int[] samples = { 0, 126, 255, 180 };
        for (int index = 0; index < samples.Length; index++)
        {
            mode.SelectedIndex = index;
            DragCanvas(window, view, 300, 300, 400, 300);
            ClickButton(window, "Finish");
            Assert.InRange(PixelAt(view, 250, 350) & 255, Math.Max(0, samples[index] - 2), Math.Min(255, samples[index] + 2));
            Assert.Equal(-1, PixelAt(view, 100, 350));
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        }

        mode.SelectedIndex = 0;
        DragCanvas(window, view, 300, 300, 400, 300, MouseButton.Right);
        DragCanvas(window, view, 400, 300, 500, 300);
        ClickButton(window, "Finish");
        Assert.Equal(-1, PixelAt(view, 250, 300));
        Assert.InRange(PixelAt(view, 400, 300) & 255, 126, 130);
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 530, 300));

        DragCanvas(window, view, 300, 300, 400, 300);
        int history = view.Document.HI;
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(State(window).GetProperty("gradientPending").GetBoolean());
        Assert.True(view.Document.HasSel);
        Assert.Equal(history, view.Document.HI);
    }

    private static void DragCanvas(Window window, DocumentView view, int x0, int y0, int x1, int y1,
        MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var start = ToWindow(view, window, x0, y0);
        var end = ToWindow(view, window, x1, y1);
        window.MouseDown(start, button, modifiers);
        var pressed = button == MouseButton.Right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton;
        window.MouseMove(end, pressed | modifiers);
        window.MouseUp(end, button, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Line_Preview_And_Commit_Respect_Selection_And_Shift_Snapping()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        Execute(window, "select_rectangle", new { x = 300, y = 260, width = 200, height = 100 });
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        Assert.Equal("Line", State(window).GetProperty("activeTool").GetString());
        DragCanvas(window, view, 200, 300, 570, 325, modifiers: RawInputModifiers.Shift);

        Assert.Equal("Line", State(window).GetProperty("pendingEdit").GetProperty("name").GetString());
        Assert.False(view.Document.Dirty);
        Assert.Equal(-1, PixelAt(view, 400, 300));
        using var frame = CaptureFrame(window);
        var inside = ToWindow(view, window, 400, 300);
        var outside = ToWindow(view, window, 250, 300);
        Assert.InRange(frame.GetPixel((int)inside.X, (int)inside.Y).Red, (byte)0, (byte)64);
        Assert.Equal(255, frame.GetPixel((int)outside.X, (int)outside.Y).Red);

        int history = view.Document.HI;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(history + 1, view.Document.HI);
        Assert.Equal("Line", view.Document.Hist[view.Document.HI].Name);
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 400, 300));
        Assert.Equal(-1, PixelAt(view, 250, 300));
        Assert.Equal(-1, PixelAt(view, 400, 314));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 400, 300));
        Assert.True(view.Document.HasSel);
    }

    [AvaloniaFact]
    public void Bezier_Control_Handle_Modifies_The_Curve_And_Line_Style_Can_Be_Changed()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var tools = window.FindControl<ListBox>("ToolBox");
        ClickControl(window, tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Line"));
        var mode = window.FindControl<ComboBox>("LineMode");
        mode.SelectedIndex = 1;
        window.FindControl<NumericUpDown>("BrushSize").Value = 8;
        DragCanvas(window, view, 200, 300, 600, 300);
        DragCanvas(window, view, 333, 300, 333, 160);
        ClickButton(window, "Finish");
        Assert.InRange(PixelAt(view, 333, 238) & 255, 0, 32);
        Assert.Equal(-1, PixelAt(view, 333, 300));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 333, 238));

        mode.SelectedIndex = 0;
        window.FindControl<ComboBox>("LineStyle").SelectedIndex = 1;
        DragCanvas(window, view, 200, 300, 600, 300);
        ClickButton(window, "Finish");
        var dashedPixels = Px.Get(view.Document.Active.Bmp).AsSpan(300 * view.Document.W + 220, 350).ToArray();
        Assert.Contains(-1, dashedPixels);
        Assert.Contains(unchecked((int)0xff000000), dashedPixels);

        DragCanvas(window, view, 200, 350, 600, 350);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(JsonValueKind.Null, State(window).GetProperty("pendingEdit").ValueKind);
        Assert.Equal(-1, PixelAt(view, 400, 350));
    }

    [AvaloniaFact]
    public void Rectangle_Outline_And_Fill_Preview_And_Commit_Are_Clipped_To_The_Selection()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        Assert.Equal("Rectangle", State(window).GetProperty("activeTool").GetString());
        Execute(window, "select_rectangle", new { x = 260, y = 220, width = 220, height = 220 });
        DragCanvas(window, view, 200, 250, 530, 420);

        ClickButton(window, "Finish");
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 350, 250));
        Assert.Equal(-1, PixelAt(view, 350, 330));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);

        var center = ToWindow(view, window, 350, 330);
        var outside = ToWindow(view, window, 230, 330);
        DragCanvas(window, view, 200, 250, 530, 420);
        window.FindControl<ComboBox>("ShapeFill").SelectedIndex = 1;
        using var fill = CaptureFrame(window);
        Assert.Equal(0, fill.GetPixel((int)center.X, (int)center.Y).Red);
        Assert.Equal(255, fill.GetPixel((int)outside.X, (int)outside.Y).Red);
        Assert.False(view.Document.Dirty);

        ClickButton(window, "Finish");
        Assert.Equal("Rectangle", view.Document.Hist[view.Document.HI].Name);
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 350, 330));
        Assert.Equal(-1, PixelAt(view, 230, 330));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 350, 330));
        Assert.True(view.Document.HasSel);
    }

    [AvaloniaFact]
    public void Ellipse_Preset_Resizes_And_Applies_Separate_Fill_And_Outline_Colors()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        window.FindControl<ComboBox>("ShapePreset").SelectedIndex = 3;
        Assert.Equal("Ellipse", State(window).GetProperty("activeTool").GetString());
        ClickButton(window, "#F70808");
        ClickButton(window, "Swap");
        ClickButton(window, "#000000");
        window.FindControl<ComboBox>("ShapeFill").SelectedIndex = 2;
        DragCanvas(window, view, 200, 200, 500, 390, modifiers: RawInputModifiers.Shift);
        var circle = State(window).GetProperty("pendingEdit");
        Assert.Equal(circle.GetProperty("width").GetSingle(), circle.GetProperty("height").GetSingle(), 3);
        DragCanvas(window, view, 500, 500, 560, 440);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("Ellipse", view.Document.Hist[view.Document.HI].Name);
        Assert.Equal(unchecked((int)0xfff70808), PixelAt(view, 380, 320));
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 200, 320));
        Assert.Equal(-1, PixelAt(view, 205, 205));
        Assert.Equal(-1, PixelAt(view, 380, 480));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 380, 320));
    }

    [AvaloniaFact]
    public void Rounded_Rectangle_Uses_The_WinForms_Radius_And_Clamps_It_For_Small_Bounds()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        for (int index = 0; index < 3; index++) window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        Assert.Equal("RoundedRectangle", State(window).GetProperty("activeTool").GetString());
        var preset = window.FindControl<ComboBox>("ShapePreset");
        Assert.Equal("Rounded Rectangle", Assert.IsType<string>(preset.SelectedItem));
        ClickButton(window, "#F70808");
        ClickButton(window, "Swap");
        ClickButton(window, "#000000");
        var fill = window.FindControl<ComboBox>("ShapeFill");
        fill.SelectedIndex = 2;
        DragCanvas(window, view, 200, 200, 380, 320);

        Assert.Equal("Rounded Rectangle", State(window).GetProperty("pendingEdit").GetProperty("name").GetString());
        using var preview = CaptureFrame(window);
        var center = ToWindow(view, window, 260, 260);
        Assert.Equal(new SKColor(247, 8, 8), preview.GetPixel((int)center.X, (int)center.Y));
        Assert.Equal(-1, PixelAt(view, 260, 260));

        ClickButton(window, "Finish");
        Assert.Equal("Rounded Rectangle", view.Document.Hist[view.Document.HI].Name);
        Assert.Equal(unchecked((int)0xfff70808), PixelAt(view, 260, 260));
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 260, 200));
        Assert.Equal(-1, PixelAt(view, 202, 202));
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(view, 260, 260));

        fill.SelectedIndex = 1;
        DragCanvas(window, view, 200, 220, 300, 240);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(-1, PixelAt(view, 200, 220));
        Assert.Equal(unchecked((int)0xff000000), PixelAt(view, 215, 222));
        Assert.Equal(-1, PixelAt(view, 215, 242));

        window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);
        Assert.Equal("Ellipse", State(window).GetProperty("activeTool").GetString());
        preset.SelectedIndex = 2;
        window.Width = window.MinWidth;
        using var compactFrame = CaptureFrame(window);
        var cancel = window.FindControl<Button>("CancelEditAction");
        var rightEdge = cancel.TranslatePoint(new Point(cancel.Bounds.Width, 0), window);
        Assert.NotNull(rightEdge);
        Assert.InRange(rightEdge.Value.X, 0, window.Bounds.Width);
    }

    [AvaloniaFact]
    public void Rectangle_Select_Then_Deselect_Keyboard()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.None);
        var c = CenterOf(view);
        var p1 = ToWindow(view, window, c.X - 100, c.Y - 80);
        var p2 = ToWindow(view, window, c.X + 100, c.Y + 80);
        window.MouseDown(p1, MouseButton.Left);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(view.Document.Mask);
        Assert.False(view.Document.Dirty);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(view.Document.Mask);
        Assert.False(view.Document.Dirty);
    }

    [AvaloniaFact]
    public void Ellipse_Outline_Renders_The_Contour_And_Inversion_Keeps_The_Hole()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        var doc = view.Document;
        var pixels = new int[doc.W * doc.H];
        Array.Fill(pixels, unchecked((int)0xffa0a0a0));
        Px.Set(doc.Active.Bmp, pixels);
        doc.Commit("Gray background");
        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        var (x, y) = CenterOf(view);
        var start = ToWindow(view, window, x - 120, y - 80);
        var end = ToWindow(view, window, x + 120, y + 80);
        var curve = ToWindow(view, window, x - 85, y - 57);
        var imageEdge = ToWindow(view, window, x, 0);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        using var preview = CaptureFrame(window);
        Assert.True(HasStrokeNear(preview, curve));
        Assert.False(HasStrokeNear(preview, start));

        window.MouseUp(end, MouseButton.Left);
        using var ellipse = CaptureFrame(window);
        Assert.True(HasStrokeNear(ellipse, curve));
        Assert.False(HasStrokeNear(ellipse, start));

        window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.Control);
        using var inverted = CaptureFrame(window);
        Assert.True(HasStrokeNear(inverted, curve));
        Assert.False(HasStrokeNear(inverted, start));
        int edgeX = (int)Math.Round(imageEdge.X), edgeY = (int)Math.Round(imageEdge.Y);
        Assert.Contains(Enumerable.Range(edgeX - 8, 16), sx =>
            ellipse.GetPixel(sx, edgeY) != inverted.GetPixel(sx, edgeY));

        view.ZoomAt(view.ImageRect.Center, 1.25);
        using var zoomed = CaptureFrame(window);
        Assert.True(HasStrokeNear(zoomed, ToWindow(view, window, x - 85, y - 57)));
        Assert.False(HasStrokeNear(zoomed, curve));

        window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
        using var cleared = CaptureFrame(window);
        Assert.False(HasStrokeNear(cleared, ToWindow(view, window, x - 85, y - 57)));
    }

    [AvaloniaFact]
    public void Selection_Commands_Are_Undoable_Without_Marking_The_Document_Dirty()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int initial = doc.HI;

        s.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal(initial, doc.HI);

        s.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(doc.HasSel);
        Assert.Equal("Select All", doc.Hist[doc.HI].Name);

        s.Window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.Control);
        Assert.False(doc.HasSel);
        Assert.Equal("Invert Selection", doc.Hist[doc.HI].Name);

        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.True(doc.HasSel);
        Assert.False(doc.Dirty);

        s.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
        Assert.False(doc.HasSel);
        Assert.Equal("Deselect All", doc.Hist[doc.HI].Name);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Fill_And_Erase_Use_Selection_Coverage_And_Restore_Pixels_On_Undo()
    {
        using var s = new Session();
        var doc = s.View.Document;
        var mask = new byte[doc.W * doc.H];
        mask[0] = 255;
        mask[1] = 128;
        doc.SetSelection(mask, SelMode.Replace);
        doc.Commit("Test selection", pixels: false, selectionOnly: true);

        s.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        Assert.Equal("Fill Selection", doc.Hist[doc.HI].Name);
        Assert.Equal(new uint[] { 0xff000000, 0xff7f7f7f, 0xffffffff },
            Px.Get(doc.Active.Bmp).Take(3).Select(pixel => unchecked((uint)pixel)));

        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(doc.Dirty);
        s.Window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal("Erase Selection", doc.Hist[doc.HI].Name);
        // The mask lowers alpha, but the surviving straight RGB stays white.
        Assert.Equal(new uint[] { 0, 0x7fffffff, 0xffffffff },
            Px.Get(doc.Active.Bmp).Take(3).Select(pixel => unchecked((uint)pixel)));
        Assert.Same(mask, doc.Mask);

        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(-1, PixelAt(s.View, 0, 0));
        s.Window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(0, PixelAt(s.View, 0, 0));

        s.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
        s.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        Assert.All(Px.Get(doc.Active.Bmp), pixel => Assert.Equal(unchecked((int)0xff000000), pixel));
        s.Window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.All(Px.Get(doc.Active.Bmp), pixel => Assert.Equal(0, pixel));
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Clipboard_Copy_And_Paste_Adds_Cropped_Layer()
    {
        using var s = new Session();
        var window = s.Window;
        var view = s.View;
        window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.None);
        var c = CenterOf(view);
        var p1 = ToWindow(view, window, c.X - 100, c.Y - 60);
        var p2 = ToWindow(view, window, c.X + 100, c.Y + 60);
        window.MouseDown(p1, MouseButton.Left);
        window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(view.Document.Mask);

        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
        window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);

        var doc = view.Document;
        int layersBefore = doc.Layers.Count;
        for (int elapsed = 0; elapsed < 3000 && !window.HasPlacement; elapsed += 20)
            await System.Threading.Tasks.Task.Delay(20);
        Assert.True(window.HasPlacement, "pasting should begin a floating placement");
        Assert.Equal(layersBefore, doc.Layers.Count);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        for (int elapsed = 0; elapsed < 3000 && window.HasPlacement; elapsed += 20)
            await System.Threading.Tasks.Task.Delay(20);

        Assert.False(window.HasPlacement);
        Assert.Equal(layersBefore + 1, doc.Layers.Count);
        Assert.Equal("Pasted image", doc.Active.Name);
        var pasted = Px.Get(doc.Active.Bmp);
        Assert.Equal(255, (pasted[(10 * doc.W) + 10] >> 24) & 255);
        Assert.Equal(0, (pasted[(doc.H - 1) * doc.W + (doc.W - 1)] >> 24) & 255);
    }

    private static void DragLine(Session s, float x1, float y1, float x2, float y2)
    {
        var p1 = ToWindow(s.View, s.Window, x1, y1);
        var p2 = ToWindow(s.View, s.Window, x2, y2);
        s.Window.MouseDown(p1, MouseButton.Left);
        s.Window.MouseMove(new Point((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2), RawInputModifiers.LeftMouseButton);
        s.Window.MouseMove(p2, RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(p2, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Eraser_Removes_Painted_Stroke()
    {
        using var s = new Session();
        var c = CenterOf(s.View);
        int cx = (int)c.X, cy = (int)c.Y;
        int before = PixelAt(s.View, cx, cy);

        DragLine(s, c.X - 40, c.Y, c.X + 40, c.Y);
        Assert.NotEqual(before, PixelAt(s.View, cx, cy));

        s.Window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        DragLine(s, c.X - 40, c.Y, c.X + 40, c.Y);
        Assert.Equal(0, (PixelAt(s.View, cx, cy) >> 24) & 255);
    }

    [AvaloniaFact]
    public void Pencil_Click_Paints_A_Pixel()
    {
        using var s = new Session();
        var c = CenterOf(s.View);
        int before = PixelAt(s.View, (int)c.X, (int)c.Y);
        s.Window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
        var p = ToWindow(s.View, s.Window, c.X, c.Y);
        s.Window.MouseDown(p, MouseButton.Left);
        s.Window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(before, PixelAt(s.View, (int)c.X, (int)c.Y));
    }

    [AvaloniaFact]
    public void Paint_Bucket_Fills_White_Background()
    {
        using var s = new Session();
        var c = CenterOf(s.View);
        s.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var p = ToWindow(s.View, s.Window, c.X, c.Y);
        s.Window.MouseDown(p, MouseButton.Left);
        s.Window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        int filled = PixelAt(s.View, 3, 3);
        Assert.Equal(unchecked((int)0xFF000000), filled);
    }

    [Fact]
    public void Flood_Fill_Core_Marks_White_Region()
    {
        using var doc = new Document(64, 64, true);
        var pixels = Px.Get(doc.Active.Bmp);
        Assert.Equal(-1, pixels[0]);
        var region = Px.Flood(pixels, 64, 64, 32, 32, 0, true);
        Assert.Equal(255, region[0]);
        int color = unchecked((int)0xFF000000);
        for (int i = 0; i < pixels.Length; i++)
            if (region[i] != 0) pixels[i] = Px.Over(pixels[i], color);
        Px.Set(doc.Active.Bmp, pixels);
        Assert.Equal(color, Px.Get(doc.Active.Bmp)[0]);
    }

    [Fact]
    public void Ora_RoundTrip_Preserves_Layers_And_Pixels()
    {
        using var doc = new Document(48, 40, true);
        doc.Layers.Add(new Layer(Px.Make(48, 40), "Ink"));
        doc.Cur = doc.Layers.Count - 1;
        var px = Px.Get(doc.Active.Bmp);
        px[20 * 48 + 21] = unchecked((int)0xFF3366CC);
        Px.Set(doc.Active.Bmp, px);
        doc.Commit("Test");

        string path = Path.Combine(Path.GetTempPath(), "gmpdt-test-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            DocumentIo.Save(doc, path);
            Assert.True(File.Exists(path));

            using var reopened = DocumentIo.Open(path);
            Assert.Equal(2, reopened.Layers.Count);
            var data = Px.Get(reopened.Composite());
            Assert.Equal(unchecked((int)0xFF3366CC), data[20 * 48 + 21]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Png_Export_Round_Trip()
    {
        using var doc = new Document(32, 24, true);
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-test-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            DocumentIo.Export(doc.Composite(), path);
            using var loaded = DocumentIo.Open(path);
            Assert.Equal(32, loaded.W);
            Assert.Equal(24, loaded.H);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
