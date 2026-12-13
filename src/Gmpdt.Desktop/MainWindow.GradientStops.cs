// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;
using Stop = PaintClone.GradientRamp.Stop;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Null means follow the live primary/secondary swatches. Custom ramps are
    // immutable snapshots, so no per-move rebuilding while dragging handles.
    private Stop[] customGradient;
    private GradientRamp cachedGradient;
    private (Stop[] Custom, int First, int Second, int Spread, bool Reverse, int Opacity) cachedGradientKey;
    private int GradientOpacityPercent => (int)Math.Round(this.FindControl<Slider>("GradientOpacity").Value);
    private bool ReverseRamp => this.FindControl<CheckBox>("GradientReverse").IsChecked == true;

    private Stop[] ActiveStops() => customGradient ?? new[] { new Stop(0, primary.ToArgb()), new Stop(100, secondary.ToArgb()) };

    private (int First, int Second, GradientRamp Ramp) GradientColors(PendingGradient pending)
    {
        int first = primary.ToArgb(), second = secondary.ToArgb();
        bool reverse = pending.Reverse ^ ReverseRamp;
        int spread = this.FindControl<ComboBox>("GradientSpread").SelectedIndex;
        int opacityPercent = GradientOpacityPercent;
        if (customGradient == null && spread == 0 && opacityPercent == 100)
            return reverse ? (second, first, null) : (first, second, null);

        var key = (customGradient, first, second, spread, reverse, opacityPercent);
        if (cachedGradient == null || key != cachedGradientKey)
        {
            cachedGradient = new GradientRamp(ActiveStops(), (GradientRamp.Spread)spread, reverse, opacityPercent);
            cachedGradientKey = key;
        }
        return (first, second, cachedGradient);
    }

    private void OnGradientReverse(object sender, RoutedEventArgs args)
    {
        RefreshGradientStrip();
        RefreshGradientPreview();
    }

    private void OnGradientOpacity(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (this.FindControl<TextBlock>("GradientOpacityLabel") is not { } label) return;
        label.Text = $"{args.NewValue:0}%";
        RefreshGradientPreview();
    }

    private void RefreshGradientStrip()
    {
        if (this.FindControl<Border>("GradientStrip") is { } strip)
            strip.Background = StopBrush(ActiveStops(), ReverseRamp);
    }

    private static LinearGradientBrush StopBrush(Stop[] stops, bool reverse)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(reverse ? 1 : 0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(reverse ? 0 : 1, 0, RelativeUnit.Relative),
        };
        foreach (var stop in stops)
            brush.GradientStops.Add(new GradientStop(Color.FromUInt32((uint)stop.Argb), stop.Percent / 100d));
        return brush;
    }

    private async void OnEditGradientStops(object sender, RoutedEventArgs args)
    {
        var target = doc;
        var active = doc?.Active;
        var original = customGradient;
        var stops = new List<Stop>(ActiveStops());
        var editor = new Window
        {
            Title = "Gradient stops", Width = 480, MinWidth = 440, Height = 340, MinHeight = 325,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Background, Foreground = Foreground
        };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(14), RowSpacing = 10 };
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var strip = new Border { Height = 30, BorderThickness = new Thickness(1), BorderBrush = Foreground };
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("145,*"), ColumnSpacing = 12 };
        var list = new ListBox();
        AutomationProperties.SetName(list, "Gradient stops");
        var edit = new StackPanel { Spacing = 6 };
        var position = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, SmallChange = 1, IsSnapToTickEnabled = true };
        AutomationProperties.SetName(position, "Stop position in percent");
        var label = new TextBlock();
        var colorChip = new Border { Width = 36, Height = 18, BorderBrush = Foreground, BorderThickness = new Thickness(1) };
        var colorButton = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { colorChip, new TextBlock { Text = "Color and alpha…" } } }
        };
        AutomationProperties.SetName(colorButton, "Edit stop color and alpha");
        var add = new Button { Content = "Add stop" };
        var remove = new Button { Content = "Remove" };
        edit.Children.Add(colorButton);
        edit.Children.Add(label);
        edit.Children.Add(position);
        edit.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { add, remove } });
        fields.Children.Add(list);
        fields.Children.Add(edit);
        Grid.SetColumn(edit, 1);
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var apply = new Button { Content = "Use gradient", IsDefault = true };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, apply } };
        foreach (Control part in new Control[] { presets, strip, fields, footer })
        {
            Grid.SetRow(part, layout.Children.Count);
            layout.Children.Add(part);
        }
        editor.Content = layout;
        int selected = 0;
        bool syncing = false, accepted = false, closed = false;
        bool Valid() => !windowClosed && doc == target && doc?.Active == active;
        void ShowSelection()
        {
            var stop = stops[selected];
            colorChip.Background = ToBrush(SD.Color.FromArgb(stop.Argb));
            label.Text = $"Position: {stop.Percent}%";
            remove.IsEnabled = selected > 0 && selected < stops.Count - 1;
            position.IsEnabled = remove.IsEnabled && stops[selected + 1].Percent - stops[selected - 1].Percent > 2;
            position.Value = stop.Percent;
            add.IsEnabled = stops.Count < 16;
        }
        void Refresh(int index, bool change, bool follow = false)
        {
            syncing = true;
            selected = index;
            list.ItemsSource = stops.Select(s => $"{s.Percent,3}%   #{s.Argb:X8}").ToArray();
            list.SelectedIndex = index;
            ShowSelection();
            syncing = false;
            var ramp = stops.ToArray();
            strip.Background = StopBrush(ramp, false);
            if (!change || !Valid()) return;
            customGradient = follow ? null : ramp;
            RefreshGradientStrip();
            RefreshGradientPreview();
        }
        list.SelectionChanged += (_, _) =>
        {
            if (syncing || list.SelectedIndex < 0) return;
            syncing = true;
            selected = list.SelectedIndex;
            ShowSelection();
            syncing = false;
        };
        position.ValueChanged += (_, e) =>
        {
            if (syncing || selected <= 0 || selected >= stops.Count - 1) return;
            int percent = Math.Clamp((int)Math.Round(e.NewValue), stops[selected - 1].Percent + 1, stops[selected + 1].Percent - 1);
            stops[selected] = stops[selected] with { Percent = percent };
            Refresh(selected, true);
        };
        add.Click += (_, _) =>
        {
            if (stops.Count >= 16) return;
            int gap = Math.Min(selected, stops.Count - 2);
            if (stops[gap + 1].Percent - stops[gap].Percent < 2)
                gap = Enumerable.Range(0, stops.Count - 1).MaxBy(i => stops[i + 1].Percent - stops[i].Percent);
            var a = stops[gap];
            var b = stops[gap + 1];
            int mid = (a.Percent + b.Percent) / 2;
            stops.Insert(gap + 1, new Stop(mid, Px.Lerp(a.Argb, b.Argb, (mid - a.Percent) * 255 / (b.Percent - a.Percent))));
            Refresh(gap + 1, true);
        };
        remove.Click += (_, _) =>
        {
            if (selected <= 0 || selected >= stops.Count - 1) return;
            stops.RemoveAt(selected);
            Refresh(selected - 1, true);
        };
        colorButton.Click += async (_, _) =>
        {
            int index = selected;
            var before = stops[index];
            var color = await Dialogs.ColorPicker(editor, SD.Color.FromArgb(before.Argb), "Gradient stop color");
            if (color == null || closed || !Valid() || index >= stops.Count || stops[index] != before) return;
            stops[index] = before with { Argb = color.Value.ToArgb() };
            Refresh(index, true);
        };
        void Preset(string name, bool follow, params Stop[] colors)
        {
            var button = new Button { Content = name };
            button.Click += (_, _) =>
            {
                stops.Clear();
                stops.AddRange(colors);
                Refresh(0, true, follow);
            };
            presets.Children.Add(button);
        }
        Preset("Swatches", true, new Stop(0, primary.ToArgb()), new Stop(100, secondary.ToArgb()));
        Preset("Fade out", false, new Stop(0, primary.ToArgb()), new Stop(100, primary.ToArgb() & 0xFFFFFF));
        Preset("Dusk", false, new Stop(0, SD.Color.FromArgb(24, 27, 66).ToArgb()), new Stop(45, SD.Color.FromArgb(144, 69, 171).ToArgb()), new Stop(78, SD.Color.FromArgb(255, 125, 92).ToArgb()), new Stop(100, SD.Color.FromArgb(255, 237, 173).ToArgb()));
        Preset("Spectrum", false, new Stop(0, SD.Color.Red.ToArgb()), new Stop(17, SD.Color.Yellow.ToArgb()),
            new Stop(33, SD.Color.Lime.ToArgb()), new Stop(50, SD.Color.Cyan.ToArgb()), new Stop(67, SD.Color.Blue.ToArgb()),
            new Stop(83, SD.Color.Magenta.ToArgb()), new Stop(100, SD.Color.Red.ToArgb()));
        cancel.Click += (_, _) => editor.Close();
        apply.Click += (_, _) => { accepted = true; editor.Close(); };
        editor.Closed += (_, _) => closed = true;
        Refresh(0, false);
        await editor.ShowDialog(this);
        if (!accepted || !Valid()) customGradient = original;
        if (windowClosed) return;
        RefreshGradientStrip();
        RefreshGradientPreview();
        view.Focus();
    }
}
