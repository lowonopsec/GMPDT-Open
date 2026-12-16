// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Headless coverage for the Tolerance, Contiguous/Global, selection Mode and
/// sampling options. These drive the real Avalonia controls and canvas tools;
/// no interactive desktop is involved.
/// </summary>
public class SelectionOptionsTests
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

    private static void ClickControl(Window window, Control control)
    {
        var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(p);
        window.MouseDown(p.Value, MouseButton.Left);
        window.MouseUp(p.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickTool(Window window, string name)
    {
        var item = window.FindControl<ListBox>("ToolBox").Items.OfType<ListBoxItem>()
            .Single(entry => AutomationProperties.GetName(entry) == name);
        ClickControl(window, item);
    }

    private static void ClickCanvas(Window window, DocumentView view, float ix, float iy)
    {
        var p = ToWindow(view, window, ix, iy);
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void DragRectangle(Window window, DocumentView view, float x0, float y0, float x1, float y1)
    {
        window.MouseDown(ToWindow(view, window, x0, y0), MouseButton.Left);
        window.MouseMove(ToWindow(view, window, x1, y1), RawInputModifiers.LeftMouseButton);
        window.MouseUp(ToWindow(view, window, x1, y1), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void SetCombo(Window window, string name, int index)
    {
        window.FindControl<ComboBox>(name).SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static bool Visible(Window window, string name) =>
        window.FindControl<StackPanel>(name).IsVisible;

    private static void SeedRectangle(Document doc, int x0, int y0, int x1, int y1)
    {
        var mask = new byte[doc.W * doc.H];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                mask[y * doc.W + x] = 255;
        doc.SetSelection(mask, SelMode.Replace);
        doc.Commit("Rectangle Select", pixels: false, selectionOnly: true);
    }

    private static void PaintWandStrip(Document doc)
    {
        const int red = unchecked((int)0xFFFF0000);
        const int blue = unchecked((int)0xFF0000FF);
        const int white = unchecked((int)0xFFFFFFFF);
        var pixels = Px.Get(doc.Active.Bmp);
        Array.Fill(pixels, white);
        for (int x = 100; x < 150; x++) pixels[100 * doc.W + x] = red;
        for (int x = 150; x < 200; x++) pixels[100 * doc.W + x] = blue;
        for (int x = 200; x < 250; x++) pixels[100 * doc.W + x] = red;
        Px.Set(doc.Active.Bmp, pixels);
        doc.Commit("Setup");
        doc.MarkSaved();
    }

    [AvaloniaFact]
    public void Tolerance_Defaults_To_Fifty_And_Clamps_To_Zero_Through_Hundred()
    {
        using var s = new Session();
        var tolerance = s.Window.FindControl<NumericUpDown>("Tolerance");
        Assert.NotNull(tolerance);
        Assert.Equal(50m, tolerance.Value);
        Assert.Equal(0m, tolerance.Minimum);
        Assert.Equal(100m, tolerance.Maximum);
        Assert.True(tolerance.ClipValueToMinMax);
    }

    [AvaloniaFact]
    public void Options_Are_Only_Visible_For_Their_Tools()
    {
        using var s = new Session();
        var window = s.Window;
        string[] panels = { "ToleranceOptions", "SelectionModeOptions", "SamplingOptions" };
        Assert.All(panels, name => Assert.False(Visible(window, name)));

        ClickTool(window, "Magic Wand");
        Assert.Equal("MagicWand", State(window).GetProperty("activeTool").GetString());
        Assert.True(Visible(window, "ToleranceOptions"));
        Assert.True(Visible(window, "SelectionModeOptions"));
        Assert.True(Visible(window, "SamplingOptions"));

        ClickTool(window, "Paint Bucket");
        Assert.True(Visible(window, "ToleranceOptions"));
        Assert.False(Visible(window, "SelectionModeOptions"));
        Assert.True(Visible(window, "SamplingOptions"));

        ClickTool(window, "Color Picker");
        Assert.False(Visible(window, "ToleranceOptions"));
        Assert.False(Visible(window, "SelectionModeOptions"));
        Assert.True(Visible(window, "SamplingOptions"));

        ClickTool(window, "Rectangle Select");
        Assert.False(Visible(window, "ToleranceOptions"));
        Assert.True(Visible(window, "SelectionModeOptions"));
        Assert.False(Visible(window, "SamplingOptions"));
    }

    [AvaloniaFact]
    public void Wand_Contiguous_Option_Selects_Only_The_Connected_Region()
    {
        using var s = new Session();
        var doc = s.View.Document;
        PaintWandStrip(doc);

        ClickTool(s.Window, "Magic Wand");
        SetCombo(s.Window, "ContiguousMode", 0);
        ClickCanvas(s.Window, s.View, 120, 100);

        Assert.NotNull(doc.Mask);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 120]);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 140]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 160]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 220]);
    }

    [AvaloniaFact]
    public void Wand_Global_Option_Selects_All_Matching_Pixels()
    {
        using var s = new Session();
        var doc = s.View.Document;
        PaintWandStrip(doc);

        ClickTool(s.Window, "Magic Wand");
        SetCombo(s.Window, "ContiguousMode", 1);
        ClickCanvas(s.Window, s.View, 120, 100);

        Assert.NotNull(doc.Mask);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 120]);
        Assert.Equal(0, (int)doc.Mask[100 * doc.W + 160]);
        Assert.Equal(255, (int)doc.Mask[100 * doc.W + 220]);
    }

    [AvaloniaFact]
    public void Marquee_Selection_Mode_Combines_Masks_With_Actual_Pixels()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;

        ClickTool(window, "Rectangle Select");

        // Union: both the overlap and both exclusive regions remain selected.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 1);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(255, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(255, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(255, (int)doc.Mask[230 * doc.W + 230]);

        // Intersect: only the overlap between the old and new rectangles survives.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 3);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(0, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(255, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(0, (int)doc.Mask[230 * doc.W + 230]);

        // Xor: the overlap is removed while both exclusive regions stay selected.
        SeedRectangle(doc, 100, 100, 200, 200);
        SetCombo(window, "SelectionMode", 4);
        DragRectangle(window, s.View, 150, 150, 250, 250);
        Assert.Equal(255, (int)doc.Mask[110 * doc.W + 110]);
        Assert.Equal(0, (int)doc.Mask[170 * doc.W + 170]);
        Assert.Equal(255, (int)doc.Mask[230 * doc.W + 230]);
    }

    [AvaloniaFact]
    public void Color_Picker_Samples_The_Active_Layer_Or_The_Composite()
    {
        using var s = new Session();
        var window = s.Window;
        var doc = s.View.Document;

        const int red = unchecked((int)0xFFFF0000);
        const int blue = unchecked((int)0xFF0000FF);
        Px.Set(doc.Active.Bmp, Enumerable.Repeat(blue, doc.W * doc.H).ToArray());
        doc.AddLayer(false);
        var top = Px.Get(doc.Active.Bmp);
        for (int y = 100; y < 200; y++)
            for (int x = 100; x < 200; x++)
                top[y * doc.W + x] = red;
        Px.Set(doc.Active.Bmp, top);
        doc.Cur = 0;
        doc.Touch();
        doc.Commit("Setup");
        doc.MarkSaved();

        var hex = window.FindControl<TextBox>("PrimaryHex");

        ClickTool(window, "Color Picker");
        SetCombo(window, "SamplingMode", 0);
        ClickCanvas(window, s.View, 150, 150);
        Assert.Equal("#0000FF", hex.Text);

        SetCombo(window, "SamplingMode", 1);
        ClickCanvas(window, s.View, 150, 150);
        Assert.Equal("#FF0000", hex.Text);
    }
    [AvaloniaFact]
    public void Reference_Bucket_And_Wand_Close_A_Gap_Without_Changing_The_Ink_Layer()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.View.Document;
        doc.AddLayer(false);
        var ink = Px.Get(doc.Active.Bmp);
        int black = unchecked((int)0xFF000000);
        for (int x = 100; x <= 160; x++)
        {
            if (x != 130) ink[100 * doc.W + x] = black;
            ink[160 * doc.W + x] = black;
        }
        for (int y = 100; y <= 160; y++)
        {
            ink[y * doc.W + 100] = black;
            ink[y * doc.W + 160] = black;
        }
        Px.Set(doc.Active.Bmp, ink);
        doc.Active.Name = "Ink";
        doc.Commit("Draw outlines");

        ClickTool(window, "Paint Bucket");
        SetCombo(window, "SamplingMode", 2);
        window.ToggleActiveFloodReference();
        Assert.True(doc.Active.Settings.FloodReference);

        doc.Cur = 0;
        window.FindControl<NumericUpDown>("Tolerance").Value = 0;
        var gap = window.GetVisualDescendants().OfType<NumericUpDown>()
            .Single(control => AutomationProperties.GetName(control) == "Close gaps (pixels)");
        gap.Value = 1;
        ClickCanvas(window, session.View, 130.5f, 130.5f);
        Assert.Equal(black, doc.Active.Bmp.GetPixel(130, 130).ToArgb());
        Assert.Equal(-1, doc.Active.Bmp.GetPixel(50, 50).ToArgb());
        Assert.Equal(0, doc.Layers[1].Bmp.GetPixel(130, 100).A);
        Assert.True(doc.Layers[1].Settings.FloodReference);

        ClickTool(window, "Magic Wand");
        ClickCanvas(window, session.View, 130.5f, 130.5f);
        Assert.Equal(255, doc.Mask[130 * doc.W + 130]);
        Assert.Equal(0, doc.Mask[50 * doc.W + 50]);
        Assert.Equal(0, doc.Mask[100 * doc.W + 130]);

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            Ora.Save(doc, path);
            using var restored = Ora.Load(path);
            Assert.True(restored.Layers.Single(layer => layer.Name == "Ink").Settings.FloodReference);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void Reference_Folder_Uses_Both_Ink_Layers_For_Wand_And_Samples_The_Folder_Color()
    {
        using var session = new Session();
        var window = session.Window;
        var doc = session.View.Document;
        doc.AddLayer(false);
        var side = doc.Active;
        side.Name = "Left and top";
        side.Settings = side.Settings with { FolderId = "ink", FolderName = "Inks" };
        doc.AddLayer(false);
        var other = doc.Active;
        other.Name = "Right and bottom";
        other.Settings = other.Settings with { FolderId = "ink", FolderName = "Inks" };
        for (int i = 100; i <= 158; i++)
        {
            side.Bmp.SetPixel(i, 100, System.Drawing.Color.Blue);
            side.Bmp.SetPixel(100, i, System.Drawing.Color.Blue);
            other.Bmp.SetPixel(158, i, System.Drawing.Color.Red);
            other.Bmp.SetPixel(i, 158, System.Drawing.Color.Red);
        }
        doc.Commit("Ink folder");
        ClickTool(window, "Magic Wand");
        SetCombo(window, "SamplingMode", 2);
        window.SetActiveFloodReference(folder: true);
        Assert.True(other.Settings.FloodReferenceFolder);
        doc.Cur = 0;
        ClickCanvas(window, session.View, 130.5f, 130.5f);
        Assert.Equal(255, doc.Mask[130 * doc.W + 130]);
        Assert.Equal(0, doc.Mask[80 * doc.W + 80]);
        ClickTool(window, "Color Picker");
        SetCombo(window, "SamplingMode", 2);
        ClickCanvas(window, session.View, 113.5f, 100.5f);
        Assert.Equal("#0000FF", window.FindControl<TextBox>("PrimaryHex").Text);
        ClickCanvas(window, session.View, 158.5f, 111.5f);
        Assert.Equal("#FF0000", window.FindControl<TextBox>("PrimaryHex").Text);
        Assert.Equal(System.Drawing.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(113, 100).ToArgb());
    }

    [Fact]
    public void Gap_Closing_Does_Not_Seal_Long_Gaps_Or_Change_Global_Mode()
    {
        const int size = 15, black = unchecked((int)0xFF000000);
        int[] pixels = new int[size * size];
        for (int i = 2; i <= 12; i++)
        {
            if (i < 6 || i > 8) pixels[2 * size + i] = black;
            pixels[12 * size + i] = black;
            pixels[i * size + 2] = black;
            pixels[i * size + 12] = black;
        }
        Assert.Equal(255, FloodGapClosing.FindRegion(pixels, size, size, 7, 7, 0, true, 2)[0]);
        Assert.Equal(0, FloodGapClosing.FindRegion(pixels, size, size, 7, 7, 0, true, 3)[0]);
        Assert.Equal(255, FloodGapClosing.FindRegion(pixels, size, size, 7, 7, 0, false, 3)[0]);
        Assert.Equal(0, pixels[2 * size + 7]);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public void Tolerance_Includes_Exact_Channel_Limits(bool contiguous, int gap)
    {
        int[] colors = { 0, 153, 154, 255, -1 };
        byte[] Region(int percent) => FloodGapClosing.FindRegion(colors, 5, 1, 0, 0, percent, contiguous, gap);
        Assert.Equal(new byte[] { 255, 255, 0, 0, 0 }, Region(60));
        Assert.Equal(new byte[] { 255, 255, 255, 255, 255 }, Region(100));
    }

    [AvaloniaFact]
    public void Right_Bucket_Paints_Secondary_Through_Soft_Selection_And_Undoes_Once()
    {
        using var s = new Session();
        var doc = s.View.Document;
        doc.AddLayer(false);
        doc.Mask = new byte[doc.W * doc.H];
        int start = 100 * doc.W + 100;
        doc.Mask[start] = 128;
        doc.Mask[start + 1] = 255;
        doc.Commit("Transparent layer");
        doc.MarkSaved();
        int history = doc.HI;
        ClickTool(s.Window, "Paint Bucket");
        var point = ToWindow(s.View, s.Window, 100.5f, 100.5f);
        s.Window.MouseDown(point, MouseButton.Right);
        s.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(new[] { unchecked((int)0x80FFFFFF), -1, 0 },
            Px.Get(doc.Active.Bmp).AsSpan(start, 3).ToArray());
        s.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.False(doc.Dirty);
        Assert.Equal(0, doc.Active.Bmp.GetPixel(100, 100).A);
        Assert.Equal(128, doc.Mask[start]);
    }

    [AvaloniaFact]
    public void Unchanged_Bucket_Preserves_The_Savepoint_And_Redo()
    {
        using var s = new Session();
        var doc = s.View.Document;
        ClickTool(s.Window, "Paint Bucket");
        ClickCanvas(s.Window, s.View, 100, 100);
        Assert.True(doc.Dirty);
        doc.MarkSaved();
        doc.AddLayer();
        doc.Undo();
        var redo = doc.Hist[doc.HI + 1];
        ClickCanvas(s.Window, s.View, 100, 100);
        Assert.False(doc.Dirty);
        Assert.Same(redo, doc.Hist[doc.HI + 1]);
    }

    [Fact]
    public void Soft_Fill_Uses_Straight_Color_And_Alpha_Lock_Prevents_Erasing()
    {
        using var doc = new Document(3, 2, false);
        doc.Mask = new byte[] { 0, 0, 0, 0, 128, 255 };
        const int orange = unchecked((int)0xFFFF8800);
        Assert.True(RasterRegion.Replace(doc, orange, "Fill Selection"));
        int[] expected = { 0, 0, 0, 0, unchecked((int)0x80FF8800), orange };
        Assert.Equal(expected, Px.Get(doc.Active.Bmp));
        doc.Active.Settings = doc.Active.Settings with { AlphaLock = true };
        doc.Commit("Lock alpha", pixels: false);
        doc.MarkSaved();
        Assert.False(RasterRegion.Replace(doc, 0, "Erase Selection"));
        Assert.False(RasterRegion.Bucket(doc, null, new byte[] { 0, 0, 0, 0, 255, 255 }));
        Assert.False(doc.Dirty);
        Assert.Equal(expected, Px.Get(doc.Active.Bmp));
    }
}
