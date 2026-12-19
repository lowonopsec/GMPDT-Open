// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    partial void InvokeTimelineCommand(string id)
    {
        ShowAnimationTimeline();
        animationTimelineWindow?.InvokeCommand(id);
    }
}

internal sealed partial class AnimationTimelineWindow
{
    internal ListBox FrameList => list;
    private int frameStep = 1;

    private int[] SelectedFrames() => list.Selection.SelectedIndexes
        .Where(i => i >= 0 && i < timeline.Count).Order().ToArray();

    internal void InvokeCommand(string id)
    {
        try
        {
            switch (id)
            {
                case "timeline.play":
                    if (timer.IsEnabled) PausePlayback();
                    else StartPlayback();
                    return;
                case "timeline.edit": EditSelectedFrame(); return;
                case "timeline.duplicate": DuplicateFrame(); return;
                case "timeline.previous":
                case "timeline.next":
                    if (timeline.Count == 0) return;
                    StopPlayback();
                    int next = Math.Clamp(current + (id == "timeline.next" ? frameStep : -frameStep), 0, timeline.Count - 1);
                    list.SelectedIndex = next;
                    list.ScrollIntoView(next);
                    return;
                case "timeline.undo":
                case "timeline.redo":
                    if (timeline.RestoreTiming(id == "timeline.redo")) RefreshTiming();
                    else framePosition.Text = "No matching timing edit";
                    return;
                case "timeline.link":
                case "timeline.unlink":
                    if (list.SelectedIndex < 0) return;
                    StopPlayback();
                    owner.SyncEditedAnimationCel();
                    if (id == "timeline.link") RefreshList(timeline.RepeatRange(SelectedFrames(), 1, linked: true));
                    else
                    {
                        int selected = list.SelectedIndex;
                        if (timeline.MakeIndependent(selected)) RefreshList(selected);
                    }
                    return;
                case "timeline.advanced":
                case "timeline.repeat":
                case "timeline.step":
                    _ = EditRangeAsync(id);
                    return;
            }
        }
        catch (Exception error) { ShowError("Edit frames", error.Message); }
    }

    // Preserve selection and avoid any bitmap, onion or list rebuild for timing edits.
    private void RefreshTiming()
    {
        int index = list.SelectedIndex;
        if (timer.IsEnabled || index < 0 || index >= timeline.Count || previewedFrame != timeline[index].Image ||
            list.ItemsSource is not FrameCaption[] captions || captions.Length != timeline.Count)
        {
            if (index < 0 || index >= timeline.Count || list.ItemCount != timeline.Count)
            {
                RefreshList(index);
                return;
            }
            ShowSelected();
        }
        if (list.ItemsSource is not FrameCaption[] rows) return;
        syncing = true;
        try
        {
            for (int i = 0; i < rows.Length; i++)
            {
                string caption = Caption(i);
                if (rows[i].Text != caption) rows[i].Update(caption);
            }
            delay.Value = timeline[index].Delay;
        }
        finally { syncing = false; }
    }

    private async Task EditRangeAsync(string id)
    {
        try
        {
            StopPlayback();
            int[] selected = SelectedFrames();
            bool repeat = id == "timeline.repeat", stepping = id == "timeline.step";
            if (selected.Length == 0 && !stepping) return;
            var original = selected.Select(i => timeline[i]).ToArray();
            long project = timeline.ProjectGeneration;
            var dialog = new Window
            {
                Title = stepping ? "Frame step" : repeat ? "Repeat range" : "Advanced Edit",
                Width = 370, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            dialog.Content = panel;
            if (!stepping)
                panel.Children.Add(new TextBlock { Text = $"Selected frames: {selected.Length} in timeline order" });

            NumericUpDown Number(string name, int initial, int min, int max)
            {
                var field = new NumericUpDown
                {
                    Minimum = min, Maximum = max, Value = initial, Increment = 1, FormatString = "0",
                    Width = 142, ClipValueToMinMax = true
                };
                AutomationProperties.SetName(field, name);
                var row = new DockPanel();
                DockPanel.SetDock(field, Dock.Right);
                row.Children.Add(field);
                row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
                panel.Children.Add(row);
                return field;
            }

            var operation = new ComboBox
            {
                ItemsSource = new[] { "Set duration", "Offset duration", "Scale duration", "Reverse durations", "Interpolate durations" },
                SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(operation, "Duration operation");
            if (!repeat && !stepping) panel.Children.Add(operation);
            var step = Number(stepping ? "Step in frames" : repeat ? "Extra copies" : "Every Nth selected",
                stepping ? frameStep : 1, 1, AnimationTimeline.MaxFrames);
            var linked = new CheckBox { Content = "Link artwork to original cels", IsChecked = true };
            if (repeat) panel.Children.Add(linked);
            NumericUpDown value = null, end = null;
            if (!repeat && !stepping)
            {
                value = Number("Duration (ms)", original[0].Delay, AnimationTimeline.MinimumDelay, AnimationTimeline.MaximumDelay);
                end = Number("End duration (ms)", original[^1].Delay, AnimationTimeline.MinimumDelay, AnimationTimeline.MaximumDelay);
                var startRow = (DockPanel)value.Parent;
                var endRow = (DockPanel)end.Parent;
                endRow.IsVisible = false;
                operation.SelectionChanged += (_, _) =>
                {
                    var action = (TimingAction)operation.SelectedIndex;
                    startRow.IsVisible = action != TimingAction.Reverse;
                    endRow.IsVisible = action == TimingAction.Interpolate;
                    string label = action switch
                    {
                        TimingAction.Offset => "Offset (ms)", TimingAction.Scale => "Scale (%)",
                        TimingAction.Interpolate => "Start duration (ms)", _ => "Duration (ms)"
                    };
                    ((TextBlock)startRow.Children[1]).Text = label;
                    AutomationProperties.SetName(value, label);
                    value.Minimum = action == TimingAction.Offset ? -60000 : action == TimingAction.Scale ? 1 : 20;
                    value.Value = action == TimingAction.Offset ? 0 : action == TimingAction.Scale ? 100 : original[0].Delay;
                };
                panel.Children.Add(new TextBlock
                {
                    Text = "The first selected frame is included. Durations are rounded to milliseconds and limited to 20–60000 ms.",
                    TextWrapping = TextWrapping.Wrap
                });
            }
            var apply = new Button { Content = "Apply", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            apply.Click += (_, _) => dialog.Close(true);
            cancel.Click += (_, _) => dialog.Close(false);
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                Children = { cancel, apply }
            });
            if (!await dialog.ShowDialog<bool>(this) || !IsVisible || owner.AnimationOwnerClosed) return;
            if (project != timeline.ProjectGeneration || !selected.SequenceEqual(SelectedFrames()) ||
                !original.SequenceEqual(selected.Select(i => timeline[i])))
                throw new InvalidOperationException("The selected frames have changed. Select them again.");
            int n = (int)(step.Value ?? 1);
            if (stepping) frameStep = n;
            else if (repeat)
            {
                owner.SyncEditedAnimationCel();
                RefreshList(timeline.RepeatRange(selected, n, linked.IsChecked == true));
            }
            else if (timeline.EditTiming(selected, (TimingAction)operation.SelectedIndex,
                (int)(value.Value ?? 0), (int)(end.Value ?? 0), n)) RefreshTiming();
            list.Focus();
        }
        catch (Exception error) { if (IsVisible) ShowError("Edit frames", error.Message); }
    }
}
