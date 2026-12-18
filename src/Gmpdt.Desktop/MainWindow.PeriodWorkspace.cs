// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool periodWorkspaceActive;
    private bool syncingPeriodTool;
    private ComboBox periodToolPicker;
    private Panel periodOriginalDrawerToggleHost;
    private RowDefinition periodBrushRow;
    private bool periodTemporaryInspectorOrder;
    private readonly List<(RowDefinition Row, GridLength Height, double Min, double Max)>
        periodOriginalRows = new();
    private double periodOriginalBrushWidth;
    private readonly List<(TextBlock Label, string Text)> periodHeaderLabels = new();

    // Called after package resources are applied, and when the ordinary Studio
    // layout has initialized. The package chooses a layout, never editor logic.
    private void ApplyPeriodWorkspaceLayout()
    {
        if (!studioInitialized) return;

        var authored = ThemeSurfaces.PeriodWorkspaceLayout(this);
        if (authored == null) ApplyAuthoredWorkspaceLayout(null);
        ApplyLegacyPeriodWorkspaceLayout(authored == null && ThemeSurfaces.HasPeriodChrome(this));
        if (authored != null) ApplyAuthoredWorkspaceLayout(authored);
    }

    private void ApplyLegacyPeriodWorkspaceLayout(bool enabled)
    {
        var underlay = this.FindControl<Border>("PeriodWorkspaceUnderlay");
        var art = enabled ? ThemeSurfaces.PeriodArt(this, "workspace") : null;
        underlay.Background = art is ImageBrush image
            ? new ImageBrush(image.Source) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom, Opacity = image.Opacity }
            : art;
        underlay.IsVisible = art != null;
        if (enabled == periodWorkspaceActive) return;
        studioToolsWidth = ReadColumnWidth(studioToolsColumn, studioToolsWidth);
        studioInspectorWidth = ReadColumnWidth(studioInspectorColumn, studioInspectorWidth);
        periodWorkspaceActive = enabled;
        if (enabled) Classes.Add("periodWorkspace");
        else Classes.Remove("periodWorkspace");

        var chrome = this.FindControl<DockPanel>("WorkspaceChrome");
        var canvas = this.FindControl<DockPanel>("WorkspaceCanvasDock");
        var tabs = this.FindControl<Border>("DocumentStripFrame");
        var toolOptions = this.FindControl<Border>("RasterToolOptions");
        if (enabled)
        {
            canvas.Children.Remove(tabs);
            chrome.Children.Insert(chrome.Children.IndexOf(toolOptions), tabs);
            periodTemporaryInspectorOrder = workspacePanelOrder == "HLC";
            foreach (var label in studioLayoutGrid.GetLogicalDescendants().OfType<TextBlock>()
                .Where(label => label.Classes.Contains("workspaceHeader") &&
                    label.Text is "Tools" or "Brushes" or "Layers" or "History" or "Colors"))
            {
                periodHeaderLabels.Add((label, label.Text));
                label.Classes.Remove("workspaceHeader");
                label.Classes.Add("periodWorkspaceHeading");
                label.Text = label.Text.ToUpperInvariant();
            }
            foreach (var panel in workspacePanels)
            {
                periodOriginalRows.Add((panel.Row, panel.Row.Height, panel.Row.MinHeight, panel.Row.MaxHeight));
                panel.Row.MinHeight = panel.Key switch { 'H' => 62, 'L' => 102, _ => 118 };
            }

            var brushPane = this.FindControl<DockPanel>("BrushPane");
            periodOriginalBrushWidth = brushPane.Width;
            periodBrushRow = new RowDefinition();
            PreparePeriodToolPicker();
            if (this.FindControl<ToggleButton>("BrushDrawerToggle") is { Parent: Panel owner } toggle)
            {
                periodOriginalDrawerToggleHost = owner;
                owner.Children.Remove(toggle);
                var row = this.FindControl<WrapPanel>("RasterToolStrip");
                row.Children.Insert(row.Children.IndexOf(periodToolPicker) + 1, toggle);
                toggle.Classes.Add("periodBrushToggle");
            }
            SetWorkspacePanelOrder(periodTemporaryInspectorOrder ? "LHC" : workspacePanelOrder);
        }
        else
        {
            chrome.Children.Remove(tabs);
            canvas.Children.Insert(0, tabs);
            if (this.FindControl<ToggleButton>("BrushDrawerToggle") is { Parent: Panel owner } toggle &&
                periodOriginalDrawerToggleHost != null)
            {
                owner.Children.Remove(toggle);
                periodOriginalDrawerToggleHost.Children.Add(toggle);
                toggle.Classes.Remove("periodBrushToggle");
            }
            periodOriginalDrawerToggleHost = null;
            PlacePeriodBrushPane(false);
            periodBrushRow = null;
            foreach (var (row, height, min, max) in periodOriginalRows)
            {
                row.MaxHeight = max;
                row.MinHeight = min;
                row.Height = height;
            }
            periodOriginalRows.Clear();
            foreach (var (label, text) in periodHeaderLabels)
            {
                label.Classes.Remove("periodWorkspaceHeading");
                label.Classes.Add("workspaceHeader");
                label.Text = text;
            }
            periodHeaderLabels.Clear();
            SetWorkspacePanelOrder(periodTemporaryInspectorOrder && workspacePanelOrder == "LHC" ? "HLC" : workspacePanelOrder);
            periodTemporaryInspectorOrder = false;
        }

        foreach (var tab in workspaceTabs)
            if (tab.SelectButton.Content is Grid content)
            {
                content.ColumnDefinitions[0].Width = new GridLength(enabled ? 0 : 38);
                content.ColumnSpacing = enabled ? 0 : 6;
            }

        ApplySide(studioToolsColumn, studioToolsSplitterColumn, studioToolsSplitter,
            studioToolsPanel, studioToolsVisible, studioToolsWidth, DefaultToolsMinWidth, DefaultToolsMaxWidth);
        ApplyDockedInspectorVisibility();
        SyncBrushDrawerVisibility();
    }

    private void PreparePeriodToolPicker()
    {
        if (periodToolPicker != null) return;
        var picker = new ComboBox
        {
            Name = "PeriodToolPicker",
            ItemsSource = WorkspaceToolOrder.Select(index => ToolNames[index]).ToArray(),
            Width = 160,
            MinHeight = 23,
            Padding = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        picker.Classes.Add("periodToolPicker");
        AutomationProperties.SetName(picker, "Editing tool");
        picker.SelectionChanged += (_, _) =>
        {
            if (periodWorkspaceActive && !syncingPeriodTool && picker.SelectedIndex >= 0)
                SelectTool(WorkspaceToolOrder[picker.SelectedIndex]);
        };
        periodToolPicker = picker;
        this.FindControl<WrapPanel>("RasterToolStrip").Children.Insert(0, picker);
    }

    private void SyncPeriodToolPicker()
    {
        if (periodToolPicker == null) return;
        periodToolPicker.IsVisible = periodWorkspaceActive && studioToolsVisible && ActivePrecisionPane == null;
        if (!periodToolPicker.IsVisible) return;
        int index = Array.IndexOf(WorkspaceToolOrder, (int)tool);
        if (index < 0 && IsShapeTool)
            index = Array.IndexOf(WorkspaceToolOrder, (int)PaintTool.Rectangle);
        syncingPeriodTool = true;
        try { periodToolPicker.SelectedIndex = index; }
        finally { syncingPeriodTool = false; }
    }

    private void PlacePeriodBrushPane(bool intoInspector)
    {
        if (studioInspectorPanel is not Grid inspector ||
            this.FindControl<DockPanel>("WorkspaceCanvasDock") is not { } canvas ||
            this.FindControl<DockPanel>("BrushPane") is not { } pane) return;

        var target = intoInspector ? (Panel)inspector : canvas;
        bool moved = !target.Children.Contains(pane);
        if (moved)
        {
            if (pane.Parent is Panel owner) owner.Children.Remove(pane);
            if (intoInspector) inspector.Children.Add(pane);
            else canvas.Children.Insert(canvas.Children.Count - 1, pane);
        }
        pane.Width = intoInspector ? double.NaN : periodOriginalBrushWidth;
        DockPanel.SetDock(pane, periodWorkspaceActive ? Dock.Right : Dock.Left);
        if (moved) SetWorkspacePanelOrder(workspacePanelOrder);
        SyncPeriodBrushRow();
    }

    private void AddPeriodWorkspaceBrushRow(Grid inspector)
    {
        if (!periodWorkspaceActive || periodBrushRow == null ||
            this.FindControl<DockPanel>("BrushPane") is not { } pane ||
            !inspector.Children.Contains(pane)) return;
        Grid.SetRow(pane, 0);
        inspector.RowDefinitions.Add(periodBrushRow);
        SyncPeriodBrushRow();
    }

    private void SyncPeriodBrushRow()
    {
        if (periodBrushRow == null ||
            this.FindControl<DockPanel>("BrushPane") is not { } pane ||
            studioInspectorPanel is not Grid inspector ||
            !inspector.Children.Contains(pane)) return;
        bool expanded = pane.IsVisible;
        if (expanded)
        {
            periodBrushRow.MaxHeight = 266;
            periodBrushRow.MinHeight = 158;
            periodBrushRow.Height = new GridLength(2.4, GridUnitType.Star);
        }
        else
        {
            periodBrushRow.MinHeight = 0;
            periodBrushRow.MaxHeight = 0;
            periodBrushRow.Height = new GridLength(0);
        }
    }
}
