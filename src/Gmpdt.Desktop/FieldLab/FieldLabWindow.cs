// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using PaintClone.FieldLab;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Button FieldLabButton(Window owner, EditorTab tab, Action<CustomPixelFilterPreset> setPreset)
    {
        var doc = tab.Document;
        var layer = doc.Active;
        int width = doc.W, height = doc.H, index = doc.Cur;
        var snapshot = doc.Hist[doc.HI];
        int limit = Genome.Limit(width * height, CustomPixelFilter.MaxWeightedWork);
        var launch = new Button { Content = "Field Lab…", IsEnabled = limit >= 1 };
        ToolTip.SetTip(launch, limit >= 1 ? "Evolve a formula by painting examples." :
            "This layer exceeds the formula work budget. Try a smaller copy.");
        bool Current() => owner.IsVisible && EffectTargetIsCurrent(tab, doc, layer, index, width, height, snapshot);
        launch.Click += async (_, _) =>
        {
            if (!Current()) return;
            try
            {
                var pixels = Px.Get(layer.Bmp);
                var samples = new Samples(pixels, width, height);
                if (!samples.Pixels.Any(p => p >>> 24 != 0))
                {
                    await Dialogs.Info(owner, "Field Lab", "No visible pixels in the sample grid. Try a filled layer or a closer crop.");
                    return;
                }
                var lab = new FieldLabWindow(samples, Samples.Inspection(pixels, width, height), limit);
                var preset = await lab.ShowDialog<CustomPixelFilterPreset?>(owner);
                if (preset != null && Current()) setPreset(preset);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException)
            {
                if (owner.IsVisible) await Dialogs.Info(owner, "Field Lab", error.Message);
            }
        };
        return launch;
    }
}

/// <summary>A transient search over a frozen sample. The only result is an ordinary preset.</summary>
internal sealed partial class FieldLabWindow : Window
{
    private static readonly IBrush Accent = Brush.Parse("#83E5C1");
    private static readonly IBrush Muted = Brush.Parse("#BBC7D6");
    private static readonly IBrush Well = Brush.Parse("#0E121A");
    private readonly Samples samples, inspection;
    private readonly FieldEvaluator inspector;
    private readonly int[] detailed;
    private Genome? lastInspected;
    private readonly Button suggest = new() { Content = "Suggest spot" };
    private readonly Border ring = new()
    {
        IsHitTestVisible = false, IsVisible = false, BorderBrush = Brushes.Black, BorderThickness = new Thickness(2),
        CornerRadius = new CornerRadius(128), HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top, Child = new Border
        {
            BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(128)
        }
    };
    private int suggestion = -1;
    private readonly int limit;
    private readonly Button[] tiles = new Button[9];
    private readonly Image[] thumbnails = new Image[9];
    private readonly Image stage = new() { Stretch = Stretch.Uniform };
    private readonly Image guide = new() { Stretch = Stretch.Uniform };
    private readonly Button evolve = new() { Content = "Evolve" };
    private readonly Button fresh = new() { Content = "New grid" };
    private readonly Button back = new() { Content = "Back" };
    private readonly Button use = new() { Content = "Use formula", IsEnabled = false };
    private readonly Button undo = new() { Content = "Undo mark" };
    private readonly Button clear = new() { Content = "Clear" };
    private readonly CheckBox original = new() { Content = "Source" };
    private readonly TextBlock status = Caption("Preparing sample…");
    private readonly TextBlock match = Caption("");
    private readonly TextBlock marks = Caption("");
    private readonly TextBlock formula = Caption("");
    private readonly Grid workspace;
    private readonly List<Round> history = new();
    private readonly List<int[]> strokes = new();
    private readonly int[] targets;
    private readonly int[] display;
    private readonly WriteableBitmap guideSurface, stageSurface;
    private Round? round;
    private CancellationTokenSource? search;
    private bool closed;
    private sealed record Round(Atlas Atlas, Elite Chosen, int Number, int[] Marks);

    internal FieldLabWindow(Samples samples, Samples inspection, int limit)
    {
        this.samples = samples;
        this.inspection = inspection;
        detailed = new int[inspection.Pixels.Length];
        inspector = new FieldEvaluator(inspection,
            System.Numerics.Vector.IsHardwareAccelerated ? Schedule.Vector : Schedule.Scalar);
        this.limit = limit;
        targets = new int[samples.Pixels.Length];
        display = new int[targets.Length];
        Title = "Field Lab";
        Width = 984;
        Height = 692;
        MinWidth = 810;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        RequestedThemeVariant = ThemeVariant.Dark;
        Background = Brush.Parse("#191E28");
        Foreground = Brushes.White;
        guide.Source = guideSurface = Surface(samples);
        stage.Source = stageSurface = Surface(inspection);
        AutomationProperties.SetName(stage, "Paint examples");
        AutomationProperties.SetName(status, "Field Lab status");
        AutomationProperties.SetName(marks, "Marked samples");
        stage.Cursor = new Cursor(StandardCursorType.Cross);
        stage.PointerPressed += BeginStroke;
        stage.PointerMoved += ContinueStroke;
        stage.PointerReleased += EndStroke;
        stage.PointerCaptureLost += (_, _) => { drawing = null; if (!closed) RefreshStage(); };

        var grid = new Grid
        {
            ColumnDefinitions = new("*,*,*"), RowDefinitions = new("*,*,*"), ColumnSpacing = 6, RowSpacing = 6
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            int cell = i;
            var image = thumbnails[i] = new Image { Stretch = Stretch.Uniform, Source = Surface(samples) };
            var label = Caption((i + 1).ToString());
            label.Background = Well;
            label.Padding = new Thickness(5, 1);
            label.VerticalAlignment = VerticalAlignment.Top;
            label.HorizontalAlignment = HorizontalAlignment.Left;
            var button = tiles[i] = new Button
            {
                Content = new Grid { Children = { image, label } },
                Padding = new Thickness(2), Background = Well, BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetName(button, $"Variation {i + 1}");
            button.Click += (_, _) => Select(cell);
            Add(grid, button, i % 3, i / 3);
        }

        var heading = Caption("FIELD LAB");
        heading.Foreground = Accent;
        heading.FontSize = 19;
        heading.FontWeight = FontWeight.Bold;
        var header = Row(heading, Caption("Choose a tile. Brush over details you like in the large view. Combine examples, then evolve."));
        var left = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 8 };
        Add(left, Row(original, undo, clear, suggest), 0, 0);
        Add(left, new Grid { Background = Well, ClipToBounds = true, Children = { stage, ring } }, 0, 1);
        var requests = new Grid { ColumnDefinitions = new("108,*"), ColumnSpacing = 12, Height = 72 };
        Add(requests, new Border { Background = Well, Child = guide }, 0, 0);
        Add(requests, new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 4,
            Children = { Row(Caption("Painted examples"), marks), Caption("Right-drag to erase. Source shows the original."), match }
        }, 1, 0);
        Add(left, requests, 0, 2);
        formula.TextTrimming = TextTrimming.CharacterEllipsis;
        formula.FontFamily = new FontFamily("monospace");
        formula.Foreground = Accent;
        Add(left, formula, 0, 3);

        var right = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10 };
        Add(right, Caption("Left to right     •     closer to source tones  →  more remapped"), 0, 0);
        Add(right, grid, 0, 1);
        Add(right, Caption("Top to bottom     •     smoother  →  more texture"), 0, 2);
        workspace = new Grid { ColumnDefinitions = new("1.1*,*"), ColumnSpacing = 22 };
        Add(workspace, left, 0, 0);
        Add(workspace, right, 1, 0);
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        use.Background = Accent;
        use.Foreground = Well;
        ToolTip.SetTip(suggest, "Find a region where the leading formulas disagree. Choose a tile, then mark that spot.");
        suggest.Click += (_, _) => SuggestOrMark();
        stage.LayoutUpdated += (_, _) => { if (suggestion >= 0) PositionRing(); };
        var footer = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        status.TextWrapping = TextWrapping.Wrap;
        Add(footer, status, 0, 0);
        Add(footer, Row(back, fresh, evolve, cancel, use), 1, 0);
        var root = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 14, Margin = new Thickness(20) };
        Add(root, header, 0, 0);
        Add(root, workspace, 0, 1);
        Add(root, Caption("Sampled active layer only. Check the full-resolution selection in Custom Pixel Filter before applying."), 0, 2);
        Add(root, footer, 0, 3);
        Content = root;

        Opened += async (_, _) => await Explore(false);
        Closed += (_, _) =>
        {
            closed = true;
            search?.Cancel();
            foreach (var image in thumbnails) (image.Source as WriteableBitmap)?.Dispose();
            guideSurface.Dispose();
            stageSurface.Dispose();
        };
        original.IsCheckedChanged += (_, _) => RefreshStage();
        undo.Click += (_, _) => UndoMark();
        clear.Click += (_, _) => { Snapshot(); Array.Clear(targets); RefreshStage(); };
        fresh.Click += async (_, _) => await Explore(false);
        evolve.Click += async (_, _) => await Explore(true);
        back.Click += (_, _) =>
        {
            if (history.Count == 0) return;
            var previous = history[^1];
            history.RemoveAt(history.Count - 1);
            previous.Marks.CopyTo(targets, 0);
            strokes.Clear();
            Publish(previous);
        };
        cancel.Click += (_, _) => Close();
        use.Click += (_, _) =>
        {
            if (round == null || search != null) return;
            var preset = new CustomPixelFilterPreset(1, round.Chosen.Genome.Formula(), Ink.Strength, .5, .5);
            preset.Compile();
            Close(preset);
        };
        KeyDown += (_, e) =>
        {
            if (search != null || drawing != null) return;
            if (e.Key is >= Key.D1 and <= Key.D9 && e.KeyModifiers == KeyModifiers.None)
            {
                Select(e.Key - Key.D1);
                e.Handled = true;
            }
            else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
            {
                UndoMark();
                e.Handled = true;
            }
        };
    }

    private async Task Explore(bool inherit)
    {
        if (search != null || closed) return;
        using var source = new CancellationTokenSource();
        search = source;
        workspace.IsEnabled = back.IsEnabled = evolve.IsEnabled = use.IsEnabled = fresh.IsEnabled = false;
        status.Text = "Testing formulas…";
        int number = (round?.Number ?? 0) + 1;
        var parent = inherit ? round?.Chosen.Genome : null;
        var requests = (int[])targets.Clone();
        try
        {
            var atlas = await Task.Run(() => Evolution.Search(samples, requests, limit,
                unchecked(0x8f32ab1u * (uint)number), parent, cancel: source.Token), source.Token);
            if (closed) return;
            foreach (var elite in atlas.Occupied) CustomPixelFilter.Parse(elite.Genome.Formula());
            if (round != null)
            {
                if (history.Count >= 8) history.RemoveAt(0);
                history.Add(round with { Marks = requests });
            }
            Publish(new Round(atlas, atlas.Best, number, requests));
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!closed) status.Text = "Search failed. " + error.Message;
        }
        finally
        {
            search = null;
            if (!closed)
            {
                workspace.IsEnabled = fresh.IsEnabled = true;
                evolve.IsEnabled = use.IsEnabled = round != null;
                back.IsEnabled = history.Count > 0;
            }
        }
    }

    private void Publish(Round next)
    {
        HideSuggestion();
        round = next;
        for (int i = 0; i < tiles.Length; i++)
        {
            var e = next.Atlas.Cells[i];
            tiles[i].IsEnabled = thumbnails[i].IsVisible = e != null;
            ToolTip.SetTip(tiles[i], e?.Genome.Root.Formula() ?? "No candidate in this range.");
            if (e != null) Draw(thumbnails[i], (WriteableBitmap)thumbnails[i].Source!, e.Pixels);
        }
        back.IsEnabled = history.Count > 0;
        status.Text = $"Round {next.Number}    •    {next.Atlas.Evaluated} trials    •    {next.Atlas.Schedule}";
        Select(next.Chosen.Cell);
    }

    private void Select(int cell)
    {
        if (round?.Atlas.Cells[cell] is not { } chosen) return;
        round = round with { Chosen = chosen };
        original.IsChecked = false;
        for (int i = 0; i < tiles.Length; i++)
            tiles[i].BorderBrush = i == cell ? Accent : Brushes.Transparent;
        ToolTip.SetTip(formula, chosen.Genome.Formula());
        formula.Text = $"#{cell + 1}   {chosen.Genome.Root.Formula()}";
        RefreshStage();
    }

    private static WriteableBitmap Surface(Samples grid) => new(new PixelSize(grid.Width, grid.Height),
        new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);

    private static void Draw(Image image, WriteableBitmap bitmap, int[] pixels)
    {
        using (var frame = bitmap.Lock())
            for (int y = 0; y < bitmap.PixelSize.Height; y++)
                Marshal.Copy(pixels, y * bitmap.PixelSize.Width, IntPtr.Add(frame.Address, y * frame.RowBytes), bitmap.PixelSize.Width);
        image.InvalidateVisual();
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }

    private static void Add(Grid grid, Control child, int col, int row)
    {
        Grid.SetColumn(child, col);
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }
}
