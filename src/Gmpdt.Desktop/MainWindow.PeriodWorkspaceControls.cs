// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly PaintTool[] PeriodTextToolPriority =
    {
        PaintTool.Brush, PaintTool.Eraser, PaintTool.PaintBucket, PaintTool.Gradient,
        PaintTool.RectSelect, PaintTool.MoveSelectedPixels, PaintTool.ColorPicker, PaintTool.Pan,
    };

    private bool periodTextControlsActive;
    private ITemplate<Panel> periodOriginalToolItemsPanel;
    private ListBoxItem[] periodOriginalToolRows;
    private readonly Dictionary<ListBoxItem, (object Original, TextBlock Shortcut)> periodToolRows = new();
    private readonly List<IDisposable> periodControlValues = new();
    private readonly Dictionary<BrushPreset, Bitmap> periodBrushSwatches = new(ReferenceEqualityComparer.Instance);
    private Color? periodBrushInk;
    private StackPanel brushCommandStrip;
    private WrapPanel periodBrushCommands;
    private Control[] periodOriginalBrushOptions;
    private StackPanel periodExtraOptions;
    private Flyout periodExtraOptionsFlyout;

    // The scene host owns placement. The controls are the editor's live controls, not copies:
    // they retain their existing focus, automation, shortcuts, history, and preset handlers.
    private void ApplyThemedWorkspaceControls(bool active)
    {
        if (periodTextControlsActive == active)
        {
            if (active)
            {
                RefreshPeriodToolShortcuts();
                RefreshPeriodBrushSwatches();
            }
            return;
        }

        periodTextControlsActive = active;
        if (active)
        {
            EnterPeriodTextToolRail();
            EnterPeriodBrushCommands();
            EnterPeriodToolOptions();
            RefreshPeriodToolShortcuts();
            RefreshPeriodBrushSwatches();
        }
        else
        {
            LeavePeriodToolOptions();
            LeavePeriodBrushCommands();
            LeavePeriodTextToolRail();
            foreach (var value in periodControlValues) value.Dispose();
            periodControlValues.Clear();
            // Rebuild detaches the old preview sources before freeing their
            // bitmaps; the presenter may render again before removing its old rows.
            RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
            DisposePeriodBrushSwatches(defer: true);
        }
    }

    private void EnterPeriodTextToolRail()
    {
        var list = this.FindControl<ListBox>("ToolBox");
        periodOriginalToolItemsPanel = list.ItemsPanel;
        periodOriginalToolRows = list.Items.OfType<ListBoxItem>().ToArray();
        list.ItemsPanel = new FuncTemplate<Panel>(() => new StackPanel());
        foreach (var item in periodOriginalToolRows)
        {
            if (item.Tag is not int index) continue;
            var label = PeriodTextLabel(PeriodToolDisplayName((PaintTool)index), alignRight: false);
            var shortcut = PeriodTextLabel("", alignRight: true);
            shortcut.MaxWidth = 42;
            shortcut.Classes.Add("periodTextShortcut");
            shortcut.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("GmpdtThemeMuted"));
            periodToolRows.Add(item, (item.Content, shortcut));
            item.Content = CreatePeriodControlRow(item, label, shortcut, "Auto");
            item.Classes.Add("periodTextToolRow");
            OverridePeriodValue(item, WidthProperty, double.NaN);
            OverridePeriodValue(item, HeightProperty, 19d);
            OverridePeriodValue(item, MinHeightProperty, 19d);
            OverridePeriodValue(item, MarginProperty, default(Thickness));
            OverridePeriodValue(item, PaddingProperty, new Thickness(3, 0, 4, 0));
            OverridePeriodValue(item, HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
        }
        OverridePeriodValue(list, PaddingProperty, new Thickness(4, 0, 3, 0));
        ReorderPeriodToolItems(list, periodOriginalToolRows.OrderBy(row =>
        {
            var priority = row.Tag is int index ? Array.IndexOf(PeriodTextToolPriority, (PaintTool)index) : -1;
            return priority < 0 ? int.MaxValue : priority;
        }).ToArray());
    }

    private void LeavePeriodTextToolRail()
    {
        var list = this.FindControl<ListBox>("ToolBox");
        foreach (var (item, (original, _)) in periodToolRows)
        {
            item.Content = original;
            item.Classes.Remove("periodTextToolRow");
        }
        periodToolRows.Clear();
        ReorderPeriodToolItems(list, periodOriginalToolRows);
        list.ItemsPanel = periodOriginalToolItemsPanel;
        periodOriginalToolRows = null;
        periodOriginalToolItemsPanel = null;
    }

    private void ReorderPeriodToolItems(ListBox list, ListBoxItem[] order)
    {
        var selection = list.SelectedItem;
        var previous = syncing;
        syncing = true;
        try
        {
            list.Items.Clear();
            foreach (var row in order) list.Items.Add(row);
            list.SelectedItem = selection;
        }
        finally { syncing = previous; }
    }

    // The ordinary icon rail keeps its established slot order. The opt-in text rail
    // prioritizes everyday tools but maps selection by the same stable tool index.
    private int FindPeriodTextToolSlot(ListBox list, int index)
    {
        for (int i = 0; i < list.Items.Count; i++)
            if (list.Items[i] is ListBoxItem { Tag: int tag } && tag == index)
                return i;
        return -1;
    }

    private void RefreshPeriodToolShortcuts()
    {
        foreach (var (item, (_, label)) in periodToolRows)
        {
            var paintTool = (PaintTool)(int)item.Tag;
            string direct = ToolCommands.FirstOrDefault(command => command.Tool == paintTool)?.Shortcut is { } key
                ? EditorShortcuts.Effective(key, shortcutOverrides)?.ToString() : null;
            string cycleCommand = paintTool switch
            {
                PaintTool.RectSelect => "cycle-selection",
                PaintTool.MoveSelectedPixels => "cycle-move",
                _ => null,
            };
            var cycle = cycleCommand == null ? null : EditorShortcuts.Commands.FirstOrDefault(command => command.Id == cycleCommand);
            label.Text = direct ?? (cycle == null ? "" : EditorShortcuts.Effective(cycle, shortcutOverrides)?.ToString() ?? "");
        }
    }

    private static string PeriodToolDisplayName(PaintTool value) => value switch
    {
        PaintTool.PaintBucket => "Fill",
        PaintTool.RectSelect => "Selection",
        PaintTool.MoveSelectedPixels => "Move",
        _ => ToolNames[(int)value],
    };

    private static TextBlock PeriodTextLabel(string text, bool alignRight) => new()
    {
        Text = text,
        FontSize = alignRight ? 9 : 11,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static Grid CreatePeriodControlRow(ListBoxItem item, TextBlock label, Control accessory, string accessoryWidth)
    {
        var marker = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L5,3.5 L0,7 Z"),
            Width = 5,
            Height = 7,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        marker.Classes.Add("periodTextMarker");
        marker.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, new DynamicResourceExtension("GmpdtThemeAccent"));
        marker.Bind(IsVisibleProperty, new Binding(nameof(ListBoxItem.IsSelected)) { Source = item });
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("10,*," + accessoryWidth),
            ColumnSpacing = 3,
            ClipToBounds = true,
            IsHitTestVisible = false,
        };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(accessory, 2);
        row.Children.Add(marker);
        row.Children.Add(label);
        row.Children.Add(accessory);
        return row;
    }

    private ListBoxItem CreatePeriodBrushRow(BrushPreset preset, bool deferPreview)
    {
        var preview = new Image
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Height = 12,
            Stretch = Stretch.Fill,
        };
        if (!deferPreview) preview.Source = GetPeriodBrushSwatch(preset);
        else preview.Loaded += (_, _) =>
        {
            if (!windowClosed && periodTextControlsActive) preview.Source ??= GetPeriodBrushSwatch(preset);
        };

        var item = new ListBoxItem { Tag = preset, MinHeight = 19, Height = 19, Padding = new Thickness(3, 0, 4, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        item.Classes.Add("periodTextBrushRow");
        item.Content = CreatePeriodControlRow(item, PeriodTextLabel(preset.Name, alignRight: false), preview, "30");
        AutomationProperties.SetName(item, preset.Name);
        if (BuiltInBrushFamilies.UseCaseFor(preset) is { } use)
        {
            ToolTip.SetTip(item, use);
            AutomationProperties.SetHelpText(item, use);
        }
        return item;
    }

    private Bitmap GetPeriodBrushSwatch(BrushPreset preset)
    {
        if (periodBrushSwatches.TryGetValue(preset, out var image)) return image;
        var ink = periodBrushInk ?? CurrentEditorTheme[EditorThemeRole.Text];
        using var swatch = BrushPresetRaster.RenderPreview(preset, System.Drawing.Color.FromArgb(ink.R, ink.G, ink.B));
        image = CreateThumbnail(swatch, 82, 11);
        periodBrushSwatches.Add(preset, image);
        return image;
    }

    private void RefreshPeriodBrushSwatches()
    {
        var ink = CurrentEditorTheme[EditorThemeRole.Text];
        if (periodBrushInk == ink) return;
        var firstProjection = periodBrushInk == null;
        var previous = periodBrushSwatches.Values.ToArray();
        periodBrushSwatches.Clear();
        periodBrushInk = ink;
        var list = this.FindControl<ListBox>("BrushPaneList");
        if (firstProjection) RebuildBrushList(list);
        else
        {
            // A variant can recolor these actual rows without replacing their
            // labels, selection, scroll, or compositing nodes. Lazy swatches
            // that have not loaded yet already read the updated ink on load.
            foreach (var item in list.Items.OfType<ListBoxItem>())
                if (item.Tag is BrushPreset preset && item.Content is Grid row &&
                    row.Children.OfType<Image>().FirstOrDefault() is { Source: not null } preview)
                    preview.Source = GetPeriodBrushSwatch(preset);
        }
        if (previous.Length > 0)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Let the render pass release its old image references first.
                foreach (var image in previous) image.Dispose();
            }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private static void ClearPeriodBrushPreviewSources(ListBox list)
    {
        if (list == null) return;
        foreach (var item in list.Items.OfType<ListBoxItem>())
            if (item.Classes.Contains("periodTextBrushRow") && item.Content is Grid row &&
                row.Children.OfType<Image>().FirstOrDefault() is { } preview)
                preview.Source = null;
    }

    private void DisposePeriodBrushSwatches(bool defer = false)
    {
        ClearPeriodBrushPreviewSources(this.FindControl<ListBox>("BrushPaneList"));
        var old = periodBrushSwatches.Values.ToArray();
        periodBrushSwatches.Clear();
        periodBrushInk = null;
        if (old.Length == 0) return;

        void Release()
        {
            foreach (var image in old) image.Dispose();
        }
        if (defer)
            Avalonia.Threading.Dispatcher.UIThread.Post(Release, Avalonia.Threading.DispatcherPriority.Background);
        else
            Release();
    }

    private void EnterPeriodBrushCommands()
    {
        if (brushCommandStrip?.Parent is not DockPanel pane) return;
        var list = this.FindControl<ListBox>("BrushPaneList");
        var rows = brushCommandStrip.Children.ToArray();
        if (rows.Length < 4 || rows[0] is not Button import || rows[1] is not Button edit) return;
        brushCommandStrip.Children.Clear();
        OverridePeriodValue(brushCommandStrip, IsVisibleProperty, false);
        OverridePeriodValue(import, ContentControl.ContentProperty, "Import…");
        OverridePeriodValue(edit, ContentControl.ContentProperty, "Brush Lab…");
        // Place the original actions beneath the list. Keep Export and the brush
        // catalog reachable instead of replacing them with mockup labels.
        periodBrushCommands = new WrapPanel { ItemSpacing = 4, LineSpacing = 1, Margin = new Thickness(5, 3, 4, 1) };
        periodBrushCommands.Classes.Add("periodBrushCommands");
        foreach (var action in new[] { rows[1], rows[0], rows[2], rows[3] })
        {
            action.Classes.Add("periodTextAction");
            periodBrushCommands.Children.Add(action);
        }
        DockPanel.SetDock(periodBrushCommands, Dock.Bottom);
        pane.Children.Insert(pane.Children.IndexOf(list), periodBrushCommands);
    }

    private void LeavePeriodBrushCommands()
    {
        if (periodBrushCommands?.Parent is not Panel pane) return;
        var rows = periodBrushCommands.Children.ToArray();
        periodBrushCommands.Children.Clear();
        foreach (var action in new[] { rows[1], rows[0], rows[2], rows[3] })
        {
            action.Classes.Remove("periodTextAction");
            brushCommandStrip.Children.Add(action);
        }
        pane.Children.Remove(periodBrushCommands);
        periodBrushCommands = null;
    }

    private void EnterPeriodToolOptions()
    {
        var original = this.FindControl<StackPanel>("BrushOptions");
        var strip = this.FindControl<WrapPanel>("RasterToolStrip");
        var size = this.FindControl<NumericUpDown>("BrushSize");
        var slider = this.FindControl<Slider>("BrushSizeSlider");
        var label = this.FindControl<TextBlock>("BrushWidthLabel");
        var preview = this.FindControl<Popup>("BrushSizePreviewPopup");
        var ink = this.FindControl<ToggleButton>("VectorInkBrush");
        var opacity = this.FindControl<StackPanel>("PaintOpacityOptions");
        periodOriginalBrushOptions = original.Children.ToArray();
        original.Children.Clear();

        periodExtraOptions = new StackPanel { Spacing = 3, MinWidth = 116 };
        foreach (var control in periodOriginalBrushOptions)
            if (control != size && control != slider && control != label && control != preview && control != ink && control is not Separator)
                periodExtraOptions.Children.Add(control);

        periodExtraOptionsFlyout = new Flyout { Content = periodExtraOptions };
        var optionsButton = new Button { Content = "Options…", Flyout = periodExtraOptionsFlyout };
        optionsButton.Classes.Add("periodTextAction");
        AutomationProperties.SetName(optionsButton, "More brush and stroke options");

        original.Children.Add(label);
        original.Children.Add(slider);
        original.Children.Add(size);
        original.Children.Add(preview);
        original.Children.Add(optionsButton);
        strip.Children.Insert(strip.Children.IndexOf(opacity) + 1, ink);
        OverridePeriodValue(label, TextBlock.TextProperty, "Size");
        OverridePeriodValue(size, WidthProperty, 43d);
        OverridePeriodValue(slider, WidthProperty, 68d);
        OverridePeriodValue(this.FindControl<Slider>("OpacitySlider"), WidthProperty, 65d);
        foreach (var separator in opacity.Children.OfType<Separator>())
            OverridePeriodValue(separator, IsVisibleProperty, false);
    }

    private void LeavePeriodToolOptions()
    {
        periodExtraOptionsFlyout?.Hide();
        periodExtraOptions.Children.Clear();
        var ink = this.FindControl<ToggleButton>("VectorInkBrush");
        this.FindControl<WrapPanel>("RasterToolStrip").Children.Remove(ink);
        var original = this.FindControl<StackPanel>("BrushOptions");
        original.Children.Clear();
        foreach (var child in periodOriginalBrushOptions) original.Children.Add(child);
        periodOriginalBrushOptions = null;
        periodExtraOptions = null;
        periodExtraOptionsFlyout = null;
    }

    // Scoped property overrides preserve the original local values and any active
    // style bindings, and are removed in full when returning to a prior appearance.
    private void OverridePeriodValue<T>(AvaloniaObject target, StyledProperty<T> property, T value)
    {
        if (target.SetValue(property, value, BindingPriority.Animation) is { } restore)
            periodControlValues.Add(restore);
    }
}
