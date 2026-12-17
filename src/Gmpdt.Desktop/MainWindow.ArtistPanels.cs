// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Window brushControlsWindow;

    private void OnFloatBrushControls(object sender, RoutedEventArgs e)
    {
        if (doc == null) return;
        if (brushControlsWindow != null) { brushControlsWindow.Activate(); return; }
        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 5 };
        var window = new Window
        {
            Title = "Brush Controls",
            Width = 260,
            MinWidth = 185,
            SizeToContent = SizeToContent.Height,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };
        // Link the actual logarithmic size track and stroke opacity to preserve
        // preset changes, independent eraser sizes and keyboard updates.
        var size = this.FindControl<NumericUpDown>("BrushSize");
        var opacity = this.FindControl<Slider>("OpacitySlider");
        AddTrack("Brush size", this.FindControl<Slider>("BrushSizeSlider"), size, "0.## px");
        AddTrack("Opacity", opacity, opacity, "0'%'");
        void AddTrack(string name, Slider source, Control readout, string format)
        {
            var label = new TextBlock();
            label.Bind(TextBlock.TextProperty, new Binding("Value") { Source = readout, StringFormat = name + "   {0:" + format + "}" });
            var slider = new Slider { Minimum = source.Minimum, Maximum = source.Maximum };
            AutomationProperties.SetName(slider, name);
            slider.Bind(Slider.ValueProperty, new Binding(nameof(Slider.Value)) { Source = source, Mode = BindingMode.TwoWay });
            panel.Children.Add(label);
            panel.Children.Add(slider);
        }
        InheritDialogSkin(this, window);
        window.Closed += (_, _) => brushControlsWindow = null;
        brushControlsWindow = window;
        window.Show(this);
    }

    private sealed record LayerMatch(Layer Layer, string Label, bool CanEditEffects)
    {
        public override string ToString() => Label;
    }

    private async void OnFindLayer(object sender, RoutedEventArgs e)
    {
        var target = doc;
        if (target == null || CanvasGestureActive) return;
        var query = new TextBox { Watermark = "Name, folder, label, blend mode or effect" };
        AutomationProperties.SetName(query, "Search layers");
        var filter = new ComboBox
        {
            ItemsSource = new[] { "All", "Visible", "Hidden", "Clipped", "Alpha locked", "Reference", "Masked", "Effects" },
            SelectedIndex = 0,
            MinWidth = 125
        };
        AutomationProperties.SetName(filter, "Filter layers");
        var rows = target.Layers.AsEnumerable().Reverse().Select((layer, i) =>
        {
            string path = layer.Name;
            for (var folder = layer.Settings.Folder; folder != null; folder = folder.Parent)
                path = folder.Name + " / " + path;
            string label = layer.Settings.ColorLabel == LayerColorLabel.None ? "" : " · " + layer.Settings.ColorLabel;
            // Index once per search dialog, never while refreshing brush strokes or on each keystroke.
            var stack = layer.Settings.EffectStack;
            var single = layer.Settings.Adjustment ?? layer.Settings.LayerEffect;
            var resolved = single?.Resolve();
            string effects = stack != null
                ? $" · {stack.Name}: " + string.Join(", ", stack.Steps.Select(step => step.Effect + (step.Enabled ? "" : " (off)")))
                : single != null ? $" · {resolved?.Name ?? single.Effect}" : "";
            return new LayerMatch(layer, $"{target.Layers.Count - i}   {path} · {layer.Blend}{label}" +
                (layer.Visible ? "" : " · Hidden") + effects,
                !layer.HasClippedCoverage && (stack != null || resolved?.SupportsLiveLayers == true));
        }).ToArray();
        var results = new ListBox();
        bool editEffects = false;
        var edit = new Button { Content = "Edit effects…", IsVisible = false };
        results.SelectionChanged += (_, _) => edit.IsVisible = results.SelectedItem is LayerMatch { CanEditEffects: true };
        var select = new Button { Content = "Select layer", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(filter, 1);
        fields.Children.Add(query);
        fields.Children.Add(filter);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { edit, cancel, select }
        };
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(14) };
        body.Children.Add(fields);
        Grid.SetRow(results, 1);
        body.Children.Add(results);
        Grid.SetRow(actions, 2);
        body.Children.Add(actions);
        var dialog = new Window
        {
            Title = "Find Layer",
            Width = 500,
            Height = 425,
            MinWidth = 360,
            MinHeight = 225,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = body
        };
        void Refresh()
        {
            string text = query.Text?.Trim() ?? "";
            bool Match(Layer layer) => filter.SelectedIndex switch
            {
                1 => layer.Visible,
                2 => !layer.Visible,
                3 => layer.IsClipped,
                4 => layer.Settings.AlphaLock,
                5 => layer.Settings.FloodReference,
                6 => layer.RasterMask != null,
                7 => layer.Settings.EffectStack != null || layer.Settings.LayerEffect != null || layer.Settings.Adjustment != null,
                _ => true
            };
            var matches = rows.Where(r => Match(r.Layer) && r.Label.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
            results.ItemsSource = matches;
            results.SelectedItem = matches.FirstOrDefault();
            select.IsEnabled = matches.Length > 0;
        }
        void Choose() { if (results.SelectedItem is LayerMatch match) dialog.Close(match.Layer); }
        query.TextChanged += (_, _) => Refresh();
        filter.SelectionChanged += (_, _) => Refresh();
        results.DoubleTapped += (_, _) => Choose();
        query.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Up or Key.Down) || results.ItemCount == 0) return;
            args.Handled = true;
            results.SelectedIndex = Math.Clamp(results.SelectedIndex + (args.Key == Key.Up ? -1 : 1), 0, results.ItemCount - 1);
            results.ScrollIntoView(results.SelectedIndex);
        };
        edit.Click += (_, _) =>
        {
            if (results.SelectedItem is not LayerMatch { CanEditEffects: true }) return;
            editEffects = true;
            Choose();
        };
        select.Click += (_, _) => Choose();
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => query.Focus();
        Refresh();
        InheritDialogSkin(this, dialog);
        var selected = await dialog.ShowDialog<Layer>(this);
        if (selected == null || windowClosed || target != doc || !target.Layers.Contains(selected)) return;
        var list = this.FindControl<ListBox>("LayerList");
        long id = selected.EditIdentity;
        CurrentLayerSelection().Anchor = id;
        ApplyLayerRowSelection(list, new HashSet<long> { id }, id);
        list.ScrollIntoView(list.SelectedIndex);
        view.Focus();
        if (!editEffects || target != doc || target.Active != selected) return;
        if (selected.Settings.Adjustment != null) await EditAdjustment(false);
        else if (selected.Settings.EffectStack != null || selected.Settings.LayerEffect != null) await EditLayerEffect();
    }
}
