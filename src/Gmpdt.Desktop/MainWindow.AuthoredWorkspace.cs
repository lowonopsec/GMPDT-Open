// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private EditorThemeWorkspaceLayout authoredWorkspaceLayout;
    private string authoredInspectorOrder;
    private bool authoredOriginalSideSwap;
    private readonly List<IDisposable> authoredWorkspaceValues = new();
    private readonly List<Action> authoredWorkspaceRepairs = new();
    private RowDefinition authoredToolRow;
    private RowDefinition authoredBrushRow;
    private DockPanel authoredBrushPane;

    // Theme layouts are a projection of the live editor, not new controls wired
    // to a parallel editing state. Undo all owned changes before changing skins.
    private void ApplyAuthoredWorkspaceLayout(EditorThemeWorkspaceLayout layout)
    {
        if (SameAuthoredWorkspaceLayout(authoredWorkspaceLayout, layout))
        {
            if (layout != null)
            {
                authoredWorkspaceLayout = layout;
                RefreshAuthoredWorkspacePlate();
                ApplyThemedWorkspaceControls(true);
            }
            return;
        }

        if (authoredWorkspaceLayout != null)
        {
            // Variant switches preserve existing live text row visuals. Rebuilding
            // them twice in the same render transaction invalidates cached text
            // and focus and is unnecessary even when the rails change positions.
            if (layout == null) ApplyThemedWorkspaceControls(false);
            foreach (var value in authoredWorkspaceValues) value.Dispose();
            authoredWorkspaceValues.Clear();
            for (int i = authoredWorkspaceRepairs.Count - 1; i >= 0; --i) authoredWorkspaceRepairs[i]();
            authoredWorkspaceRepairs.Clear();

            authoredWorkspaceLayout = null;
            authoredInspectorOrder = null;
            authoredToolRow = null;
            authoredBrushRow = null;
            authoredBrushPane = null;
            Classes.Remove("authoredWorkspace");
            Classes.Remove("authoredWorkspaceNavigation");
            Classes.Remove("periodWorkspace");

            if (studioSidesSwapped != authoredOriginalSideSwap)
                SetStudioSidesSwapped(authoredOriginalSideSwap, preserveWidths: true);
            ApplyAuthoredWorkspaceRails();
            Resources.Remove("AuthoredWorkspacePlate");
            view.ShowWorkspacePlate = false;
        }

        if (layout == null) return;

        // Remember the real user widths before the package's slot widths are applied.
        studioToolsWidth = ReadColumnWidth(studioToolsColumn, studioToolsWidth);
        studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
        authoredOriginalSideSwap = studioSidesSwapped;
        authoredWorkspaceLayout = layout;
        authoredInspectorOrder = string.Concat(layout.Right.Select(role => role switch
        {
            "history" => 'H', "layers" => 'L', _ => 'C',
        }));
        Classes.Add("periodWorkspace");
        Classes.Add("authoredWorkspace");
        if (layout.Navigation == "under-canvas") Classes.Add("authoredWorkspaceNavigation");
        if (studioSidesSwapped) SetStudioSidesSwapped(false, preserveWidths: true);

        SizeChanged += OnAuthoredWorkspaceSizeChanged;
        authoredWorkspaceRepairs.Add(() => SizeChanged -= OnAuthoredWorkspaceSizeChanged);
        var canvas = this.FindControl<DockPanel>("WorkspaceCanvasDock");
        var tools = this.FindControl<DockPanel>("ToolsPanel");
        var options = this.FindControl<Border>("RasterToolOptions");
        var status = this.FindControl<Border>("EditorStatusBar");
        var brush = this.FindControl<DockPanel>("BrushPane");
        var toolBox = this.FindControl<ListBox>("ToolBox");
        var toolsHeading = this.FindControl<TextBlock>("WorkspaceToolsHeading");
        var strip = this.FindControl<Border>("DocumentStripFrame");
        var rail = new Grid { Name = "AuthoredWorkspaceToolRail", ClipToBounds = true };
        var toolSection = new DockPanel { ClipToBounds = true };
        authoredToolRow = new RowDefinition();
        authoredBrushRow = new RowDefinition();
        bool toolsFirst = layout.Left[0] == "tools";
        rail.RowDefinitions.Add(toolsFirst ? authoredToolRow : authoredBrushRow);
        rail.RowDefinitions.Add(toolsFirst ? authoredBrushRow : authoredToolRow);
        Grid.SetRow(toolSection, toolsFirst ? 0 : 1);
        rail.Children.Add(toolSection);
        tools.Children.Add(rail);
        authoredWorkspaceRepairs.Add(() => tools.Children.Remove(rail));
        MoveAuthoredControl(toolsHeading, toolSection, 0, Dock.Top);
        MoveAuthoredControl(toolBox, toolSection, 1);
        MoveAuthoredControl(brush, rail, 1, row: toolsFirst ? 1 : 0);
        authoredBrushPane = brush;
        brush.PropertyChanged += OnAuthoredBrushPanePropertyChanged;
        authoredWorkspaceRepairs.Add(() => brush.PropertyChanged -= OnAuthoredBrushPanePropertyChanged);
        RefreshAuthoredBrushRows();
        AuthoredValue(brush, WidthProperty, double.NaN);
        ConstrainAuthoredRailContent(tools, brush, toolBox);

        if (this.FindControl<ToggleButton>("BrushDrawerToggle") is { } toggle &&
            this.FindControl<WrapPanel>("RasterToolStrip") is { } stripControls)
        {
            MoveAuthoredControl(toggle, stripControls, stripControls.Children.Count);
            toggle.Classes.Add("periodBrushToggle");
            authoredWorkspaceRepairs.Add(() => toggle.Classes.Remove("periodBrushToggle"));
        }

        // DockPanel consumes bottom children in declaration order. The action
        // row goes first so the actual brush controls remain nearest the image.
        if (layout.Navigation == "under-canvas")
        {
            MoveAuthoredControl(status, canvas, canvas.Children.Count - 1, Dock.Bottom);
            CompactAuthoredNavigation(status);
        }
        if (layout.BrushControls == "under-canvas")
            MoveAuthoredControl(options, canvas, canvas.Children.Count - 1, Dock.Bottom);

        var title = new TextBlock
        {
            Name = "AuthoredWorkspaceTitle",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Height = 29,
            Margin = new Thickness(0, 5, 0, 0),
            FontSize = 23,
            FontWeight = FontWeight.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.Bind(TextBlock.TextProperty, new Binding(nameof(Title))
        {
            Source = this,
            Converter = new FuncValueConverter<string, string>(value =>
                value?.EndsWith(" - GMPDT", StringComparison.Ordinal) is true ? value[..^8].ToUpperInvariant() : value),
        });
        DockPanel.SetDock(title, Dock.Top);
        canvas.Children.Insert(0, title);
        authoredWorkspaceRepairs.Add(() => canvas.Children.Remove(title));

        foreach (var heading in studioLayoutGrid.GetLogicalDescendants().OfType<TextBlock>()
            .Where(label => label.Classes.Contains("workspaceHeader") &&
                label.Text is "Tools" or "Brushes" or "Layers" or "History" or "Colors").ToArray())
        {
            string original = heading.Text;
            heading.Classes.Remove("workspaceHeader");
            heading.Classes.Add("periodWorkspaceHeading");
            heading.Text = original.ToUpperInvariant();
            authoredWorkspaceRepairs.Add(() =>
            {
                heading.Text = original;
                heading.Classes.Remove("periodWorkspaceHeading");
                heading.Classes.Add("workspaceHeader");
            });
        }

        ConstrainAuthoredInspectorRows(layout);

        AuthoredValue(this, MinWidthProperty, 800.0);
        AuthoredValue(this, MinHeightProperty, 600.0);
        AuthoredValue(studioLayoutGrid, MarginProperty, new Thickness(layout.Padding, 0, layout.Padding, layout.Padding));
        AuthoredValue(tools, MarginProperty, new Thickness(0, 46, 0, 0));
        AuthoredValue(studioInspectorPanel, MarginProperty, new Thickness(0, 46, 0, 0));
        AuthoredValue(tools, Panel.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(brush, Panel.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(toolBox, TemplatedControl.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(studioInspectorPanel as Panel, Panel.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(strip, Border.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(strip, Border.BorderThicknessProperty, new Thickness(0));
        AuthoredValue(options, Border.BackgroundProperty, Brushes.Transparent);
        AuthoredValue(options, Border.BorderThicknessProperty, new Thickness(0));
        if (layout.Navigation == "under-canvas")
        {
            AuthoredValue(status, Border.BackgroundProperty, Brushes.Transparent);
            AuthoredValue(status, Border.BorderThicknessProperty, new Thickness(0));
        }
        if (this.FindControl<Menu>("EditorMenu") is { } menu)
            AuthoredValue(menu, TemplatedControl.BackgroundProperty, Brushes.Transparent);
        if (this.FindControl<StackPanel>("LayerControls") is { } controls)
            CompactAuthoredLayerControls(controls);
        if (layout.ColorPicker == "hue-strip" && this.FindControl<HsvColorPicker>("ColorWheel") is { } picker)
            CompactAuthoredColors(picker);

        ApplyThemedWorkspaceControls(true);
        ApplyAuthoredWorkspaceRails();
        RefreshAuthoredWorkspacePlate();
        SyncBrushDrawerVisibility();
    }

    private static bool SameAuthoredWorkspaceLayout(EditorThemeWorkspaceLayout a, EditorThemeWorkspaceLayout b) =>
        ReferenceEquals(a, b) || (a != null && b != null &&
            a.LeftWidth == b.LeftWidth && a.RightWidth == b.RightWidth && a.Gap == b.Gap &&
            a.Padding == b.Padding && a.BrushControls == b.BrushControls && a.Navigation == b.Navigation &&
            (a.ColorPicker == "hue-strip") == (b.ColorPicker == "hue-strip") &&
            a.Left.SequenceEqual(b.Left, StringComparer.Ordinal) && a.Right.SequenceEqual(b.Right, StringComparer.Ordinal));

    private void OnAuthoredWorkspaceSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (authoredWorkspaceLayout == null || args.PreviousSize.Width == args.NewSize.Width) return;
        ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
            studioToolsPanel, studioToolsVisible, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
        ApplyDockedInspectorVisibility();
    }

    private double AuthoredRailWidth(EditorThemeWorkspaceLayout layout, bool tools)
    {
        double windowWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        if (!double.IsFinite(windowWidth)) windowWidth = 800;
        double available = Math.Max(208, windowWidth - 320 - 2 * (layout.Gap + layout.Padding));
        double total = layout.LeftWidth + layout.RightWidth;
        if (total <= available) return tools ? layout.LeftWidth : layout.RightWidth;
        // Keep both rails usable at the authored minimum, while reserving space
        // for real editing and the focusable controls beneath the canvas.
        double left = Math.Clamp(Math.Floor(available * layout.LeftWidth / total),
            96, available - 112);
        return tools ? left : available - left;
    }

    private void ApplyAuthoredWorkspaceRails()
    {
        SetWorkspacePanelOrder(workspacePanelOrder);
        ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
            studioToolsPanel, studioToolsVisible, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
        ApplyDockedInspectorVisibility();
        SyncStudioMenuState();
    }

    private void OnAuthoredBrushPanePropertyChanged(object sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == IsVisibleProperty) RefreshAuthoredBrushRows();
    }

    private void RefreshAuthoredBrushRows()
    {
        if (authoredBrushRow == null) return;
        bool shown = authoredBrushPane?.IsVisible == true;
        // The list must not steal the collection, search or command controls
        // when the app is maximized into the desktop work area instead of into
        // the nominal display size. Hidden shelves consume no space at all.
        authoredToolRow.MinHeight = shown ? 76 : 0;
        authoredBrushRow.MinHeight = shown ? 204 : 0;
        authoredToolRow.Height = new GridLength(shown ? 0.35 : 1, GridUnitType.Star);
        authoredBrushRow.Height = shown ? new GridLength(0.65, GridUnitType.Star) : new GridLength(0);
        if (authoredBrushPane?.Parent is Grid rail) rail.RowSpacing = shown ? 6 : 0;
    }

    private void RefreshAuthoredWorkspacePlate()
    {
        IBrush art = ThemeSurfaces.PeriodArt(this, "workspace");
        // The plate is authored edge-to-edge: preserve both left and lower
        // ornaments at a wide desktop ratio without cropping them away.
        Resources["AuthoredWorkspacePlate"] = art is ImageBrush image
            ? new ImageBrush(image.Source) { Stretch = Stretch.Fill, Opacity = image.Opacity }
            : art ?? Brushes.Transparent;
        view.ShowWorkspacePlate = art != null;
        if (this.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(x => x.Name == "AuthoredWorkspaceTitle") is { } title)
        {
            if (ThemeSurfaces.PeriodHeadingFont(this) is { } font) title.FontFamily = font;
            else title.ClearValue(TextBlock.FontFamilyProperty);
        }
    }

    private void CompactAuthoredNavigation(Border status)
    {
        if (status.Child is not Grid fields) return;
        var old = fields.ColumnDefinitions;
        fields.ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,48,22,47,22");
        authoredWorkspaceRepairs.Add(() => fields.ColumnDefinitions = old);
        foreach (var button in fields.Children.OfType<Button>())
        {
            string label = button.Tag switch { "Best Fit" => "FIT", "Zoom Out" => "−", "Zoom In" => "+", _ => null };
            if (label == null) continue;
            AuthoredValue(button, ContentControl.ContentProperty, (object)label);
            AuthoredValue(button, WidthProperty, Equals(button.Tag, "Best Fit") ? 48d : 22d);
            if (Equals(button.Tag, "Best Fit")) button.Classes.Add("authoredNavAction");
            authoredWorkspaceRepairs.Add(() => button.Classes.Remove("authoredNavAction"));
        }
        if (this.FindControl<TextBlock>("StatusPosition") is { } position)
            AuthoredValue(position, IsVisibleProperty, false);
        if (this.FindControl<TextBlock>("StatusSize") is { } size)
            AuthoredValue(size, MinWidthProperty, 0d);
        if (this.FindControl<StackPanel>("PeriodStatusActions") is { } actions)
            foreach (var button in actions.Children.OfType<Button>())
            {
                button.Classes.Add("authoredNavAction");
                authoredWorkspaceRepairs.Add(() => button.Classes.Remove("authoredNavAction"));
            }
    }

    private void ConstrainAuthoredRailContent(DockPanel tools, DockPanel brush, ListBox toolBox)
    {
        AuthoredValue(tools, ClipToBoundsProperty, true);
        AuthoredValue(brush, ClipToBoundsProperty, true);
        AuthoredValue(toolBox, ClipToBoundsProperty, true);
        AuthoredValue(toolBox, ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        if (this.FindControl<ListBox>("BrushPaneList") is { } presets)
            AuthoredValue(presets, ClipToBoundsProperty, true);
        if (this.FindControl<TextBlock>("BrushPaneDetails") is { } details)
            AuthoredValue(details, IsVisibleProperty, false);
    }

    private void ConstrainAuthoredInspectorRows(EditorThemeWorkspaceLayout layout)
    {
        foreach (var panel in workspacePanels)
        {
            double prior = panel.Row.MinHeight;
            panel.Row.MinHeight = panel.Key switch
            {
                'H' => 58,
                'L' => 136,
                _ when layout.ColorPicker == "hue-strip" => 236,
                _ => 160,
            };
            authoredWorkspaceRepairs.Add(() => panel.Row.MinHeight = prior);
            AuthoredValue(panel.Control, ClipToBoundsProperty, true);
        }

        // Keep controls in their own viewport when a neighboring section has
        // many items. Preserve ordinary floating-panel geometry on reset.
        foreach (var name in new[] { "LayerList", "HistoryList" })
            if (this.FindControl<ListBox>(name) is { } list)
                AuthoredValue(list, ClipToBoundsProperty, true);
    }

    private void CompactAuthoredLayerControls(StackPanel controls)
    {
        AuthoredValue(controls, Panel.BackgroundProperty, Brushes.Transparent);
        if (controls.Children.FirstOrDefault() is not StackPanel row) return;
        var compact = new WrapPanel { Orientation = Orientation.Horizontal };
        controls.Children.Insert(0, compact);
        authoredWorkspaceRepairs.Add(() => controls.Children.Remove(compact));
        foreach (var button in row.Children.OfType<Button>().ToArray())
        {
            MoveAuthoredControl(button, compact, compact.Children.Count);
            AuthoredValue(button, WidthProperty, 20d);
            AuthoredValue(button, HeightProperty, 22d);
            AuthoredValue(button, MinWidthProperty, 0d);
        }
        AuthoredValue(row, IsVisibleProperty, false);

        if (controls.Children.OfType<Grid>().FirstOrDefault() is { } originalFields &&
            this.FindControl<CheckBox>("LayerVisible") is { } visible &&
            this.FindControl<Slider>("LayerOpacity") is { } opacity &&
            this.FindControl<ComboBox>("BlendBox") is { } blend)
        {
            // A layer mode is a name, not only an arrow. Give it a full line
            // so opacity and visibility never squeeze the text out.
            var fields = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                Margin = originalFields.Margin,
                ColumnSpacing = 6,
                RowSpacing = 2,
            };
            controls.Children.Insert(controls.Children.IndexOf(originalFields), fields);
            authoredWorkspaceRepairs.Add(() => controls.Children.Remove(fields));
            AuthoredValue(originalFields, IsVisibleProperty, false);
            MoveAuthoredControl(visible, fields, 0, row: 0, column: 0);
            MoveAuthoredControl(opacity, fields, 1, row: 0, column: 1);
            MoveAuthoredControl(blend, fields, 2, row: 1, column: 0);
            int span = Grid.GetColumnSpan(blend);
            Grid.SetColumnSpan(blend, 2);
            authoredWorkspaceRepairs.Add(() => Grid.SetColumnSpan(blend, span));
        }
    }

    private void CompactAuthoredColors(HsvColorPicker picker)
    {
        AuthoredValue(picker, HsvColorPicker.UseHueStripProperty, true);
        AuthoredValue(picker, WidthProperty, double.NaN);
        AuthoredValue(picker, HeightProperty, double.NaN);
        if (picker.Parent is not Grid layout || layout.Parent is not Panel host ||
            layout.Children.OfType<StackPanel>().FirstOrDefault() is not { } fields ||
            fields.Children.OfType<Grid>().ToArray() is not [var swatches, var hex]) return;

        // Do not overwrite the standard Grid's row/column collections. It retains
        // its measured definitions and scroll extent for the unthemed picker.
        // Lease a separate layout and move only the native, stateful controls.
        var authored = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,29"),
            RowDefinitions = new RowDefinitions("56,Auto"),
            ColumnSpacing = 5,
            Margin = layout.Margin,
        };
        var swatchRail = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*"),
            RowDefinitions = new RowDefinitions("16,16,19"),
            Height = 51,
        };
        Grid.SetColumn(swatchRail, 1);
        authored.Children.Add(swatchRail);
        host.Children.Insert(host.Children.IndexOf(layout), authored);
        authoredWorkspaceRepairs.Add(() => host.Children.Remove(authored));
        AuthoredValue(layout, IsVisibleProperty, false);
        MoveAuthoredControl(picker, authored, 0, row: 0, column: 0);
        MoveAuthoredControl(hex, authored, authored.Children.Count, row: 1, column: 0);
        int span = Grid.GetColumnSpan(hex);
        Grid.SetColumnSpan(hex, 2);
        authoredWorkspaceRepairs.Add(() => Grid.SetColumnSpan(hex, span));
        AuthoredValue(hex, MarginProperty, new Thickness(0, 3, 0, 0));

        var slots = swatches.Children.ToArray();
        for (int i = 0; i < slots.Length; ++i)
        {
            var control = slots[i];
            MoveAuthoredControl(control, swatchRail, swatchRail.Children.Count, row: i, column: 0);
            if (i == 2)
            {
                AuthoredValue(control, HeightProperty, 19d);
                AuthoredValue(control, MinHeightProperty, 0d);
            }
        }
    }

    private void MoveAuthoredControl(Control child, Panel next, int index, Dock? dock = null,
        int? row = null, int? column = null)
    {
        if (child.Parent is not Panel old) return;
        int prior = old.Children.IndexOf(child);
        Dock priorDock = DockPanel.GetDock(child);
        int priorRow = Grid.GetRow(child);
        int priorColumn = Grid.GetColumn(child);
        old.Children.RemoveAt(prior);
        if (dock.HasValue) DockPanel.SetDock(child, dock.Value);
        if (row.HasValue) Grid.SetRow(child, row.Value);
        if (column.HasValue) Grid.SetColumn(child, column.Value);
        next.Children.Insert(index, child);
        authoredWorkspaceRepairs.Add(() =>
        {
            next.Children.Remove(child);
            if (dock.HasValue) DockPanel.SetDock(child, priorDock);
            if (row.HasValue) Grid.SetRow(child, priorRow);
            if (column.HasValue) Grid.SetColumn(child, priorColumn);
            old.Children.Insert(prior, child);
        });
    }

    private void AuthoredValue<T>(AvaloniaObject host, StyledProperty<T> property, T value)
    {
        if (host?.SetValue(property, value, BindingPriority.Animation) is { } lease)
            authoredWorkspaceValues.Add(lease);
    }
}
