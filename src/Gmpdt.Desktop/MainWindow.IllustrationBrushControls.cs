// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool illustrationBrushControls;
    private StackPanel illustrationBrushPanel;
    private WrapPanel illustrationBrushSizes;
    private NumericUpDown illustrationStabilization;
    private BrushPreset illustratedTuningPreset;
    private float illustratedTuning;
    private bool syncingIllustrationBrush;
    private static readonly decimal[] StandardIllustrationSizes = { 2, 4, 8, 16, 32, 64 };

    private float LiveBrushStabilization =>
        illustrationBrushControls && ReferenceEquals(illustratedTuningPreset, brushPreset)
            ? illustratedTuning : brushPreset.Stabilization;

    private void SetIllustrationBrushControls(bool enabled)
    {
        if (illustrationBrushControls == enabled) return;
        illustrationBrushControls = enabled;
        illustratedTuningPreset = null;
        if (enabled && illustrationBrushPanel == null) InstallIllustrationBrushControls();
        UpdateIllustrationBrushControlsVisibility();
        if (this.FindControl<ListBox>("BrushPaneList") is { } list) RebuildBrushList(list);
        RefreshIllustrationBrushSizes();
        SyncIllustrationBrushStabilization();
    }

    private void UpdateIllustrationBrushControlsVisibility()
    {
        bool enabled = illustrationBrushControls && tool == PaintTool.Brush;
        if (illustrationBrushPanel != null) illustrationBrushPanel.IsVisible = enabled;
        if (this.FindControl<TextBlock>("BrushPaneDetails") is { } details) details.IsVisible = !enabled;
    }

    private void InstallIllustrationBrushControls()
    {
        var pane = this.FindControl<DockPanel>("BrushPane");
        var list = this.FindControl<ListBox>("BrushPaneList");
        var size = this.FindControl<NumericUpDown>("BrushSize");
        var opacity = this.FindControl<Slider>("OpacitySlider");
        var smoothing = this.FindControl<ToggleButton>("BrushSmoothing");
        if (pane == null || list == null || size == null || opacity == null || smoothing == null) return;

        var panel = new StackPanel { Name = "IllustrationBrushProperties", Margin = new Thickness(6, 4, 6, 6), Spacing = 3 };
        illustrationBrushPanel = panel;
        panel.Children.Add(new TextBlock { Text = "Brush properties", FontWeight = FontWeight.SemiBold, FontSize = 12 });
        var linkedSize = Number("IllustrationBrushSize", "Brush size in pixels", size.Minimum, size.Maximum, "0.##");
        var linkedOpacity = Number("IllustrationBrushOpacity", "Stroke opacity in percent", (decimal)opacity.Minimum,
            (decimal)opacity.Maximum, "0");
        linkedSize.Bind(NumericUpDown.ValueProperty, new Binding(nameof(NumericUpDown.Value)) { Source = size, Mode = BindingMode.TwoWay });
        // A slider uses double while NumericUpDown uses nullable decimal. Programmatic sync
        // keeps the canonical slider and its existing effect on the brush unchanged.
        linkedOpacity.Value = (decimal)opacity.Value;
        opacity.ValueChanged += (_, e) => linkedOpacity.Value = (decimal)e.NewValue;
        linkedOpacity.ValueChanged += (_, _) =>
        {
            if (linkedOpacity.Value is decimal value && Math.Abs((double)value - opacity.Value) > .0001)
                opacity.Value = (double)value;
        };

        illustrationStabilization = Number("IllustrationBrushStabilization", "Brush stabilization in percent", 0, 95, "0");
        illustrationStabilization.ValueChanged += (_, _) =>
        {
            if (syncingIllustrationBrush || !illustrationBrushControls ||
                illustrationStabilization.Value is not decimal value) return;
            illustratedTuningPreset = brushPreset;
            illustratedTuning = (float)value / 100;
            if (value > 0) smoothing.IsChecked = true;
        };
        ToolTip.SetTip(illustrationStabilization, "Changes the active brush for this workspace session without overwriting its preset.");
        panel.Children.Add(Row("Size (px)", linkedSize));
        panel.Children.Add(Row("Opacity (%)", linkedOpacity));
        panel.Children.Add(Row("Stabilization (%)", illustrationStabilization));

        illustrationBrushSizes = new WrapPanel { Name = "IllustrationBrushFavoriteSizes", ItemSpacing = 3, LineSpacing = 3 };
        AutomationProperties.SetName(illustrationBrushSizes, "Quick brush sizes");
        panel.Children.Add(illustrationBrushSizes);
        DockPanel.SetDock(panel, Dock.Bottom);
        pane.Children.Insert(pane.Children.IndexOf(list), panel);

        static NumericUpDown Number(string name, string accessible, decimal min, decimal max, string format)
        {
            var n = new NumericUpDown { Name = name, Minimum = min, Maximum = max, Increment = 1,
                Width = 64, Padding = new Thickness(4, 1), ShowButtonSpinner = false, FormatString = format };
            AutomationProperties.SetName(n, accessible);
            return n;
        }

        static Control Row(string label, Control control)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            return row;
        }
    }

    private void SyncIllustrationBrushStabilization()
    {
        if (illustrationStabilization == null || !illustrationBrushControls) return;
        if (!ReferenceEquals(illustratedTuningPreset, brushPreset)) illustratedTuningPreset = null;
        syncingIllustrationBrush = true;
        try { illustrationStabilization.Value = (decimal)Math.Round(LiveBrushStabilization * 100); }
        finally { syncingIllustrationBrush = false; }
    }

    private void RefreshIllustrationBrushSizes()
    {
        if (illustrationBrushSizes == null || !illustrationBrushControls) return;
        illustrationBrushSizes.Children.Clear();
        var choices = FavoriteBrushSizes.Count > 0 ? FavoriteBrushSizes : StandardIllustrationSizes;
        foreach (decimal size in choices.Take(8))
        {
            var dotSize = Math.Clamp(3 + Math.Log2((double)size + 1) * 1.9, 4, 14);
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = dotSize, Height = dotSize,
                Fill = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = size.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture),
                FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center };
            var cell = new StackPanel { Children = { new Border { Height = 15, Child = dot }, label } };
            var button = new Button { Content = cell, Padding = new Thickness(3, 0), MinWidth = 26 };
            AutomationProperties.SetName(button, label.Text + " px brush size");
            ToolTip.SetTip(button, label.Text + " px brush size");
            button.Click += (_, _) => { ApplyFavoriteBrushSize(size); view.Focus(); };
            illustrationBrushSizes.Children.Add(button);
        }
    }
}