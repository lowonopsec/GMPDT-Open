// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private EditingSequence lastWorkflowEdit;
    private List<EditStep> recordingSteps;
    private bool workflowBusy;

    private void OnAdvancedEdit(object sender, RoutedEventArgs e) => InvokeWorkflowEdit("advanced-edit");
    private void OnRepeatWorkflowEdit(object sender, RoutedEventArgs e) => InvokeWorkflowEdit("repeat-edit");
    partial void InvokeWorkflowEdit(string id) => _ = RunWorkflowEditAsync(id);

    private void OnRecordSequence(object sender, RoutedEventArgs e)
    {
        if (workflowBusy || ActivePrecisionPane != null || doc == null || CanvasGestureActive || HasCanvasDraft) return;
        CommitLayerOpacity();
        if (recordingSteps == null)
        {
            recordingSteps = new();
            UpdateRecordingCaption();
            this.FindControl<TextBlock>("StatusPosition").Text =
                "Recording opacity, visibility, effect stacks and Advanced Edit. Choose Stop Recording to review.";
            return;
        }
        var captured = recordingSteps;
        recordingSteps = null;
        UpdateRecordingCaption();
        _ = RunWorkflowEditAsync("advanced-edit", new(1, "Recorded edits", EditScope.Active, captured.ToImmutableArray()));
    }

    private void UpdateRecordingCaption() =>
        this.FindControl<MenuItem>("RecordSequenceMenu").Header = recordingSteps == null
            ? "Record Editing Sequence" : $"Stop Recording ({recordingSteps.Count}/{EditingSequence.MaxSteps})…";

    private void RememberLayerEdit(EditStep step) =>
        RememberSequence(new(1, ActionTitle(step.Action), EditScope.Active, [step]));

    private void RememberSequence(EditingSequence sequence)
    {
        lastWorkflowEdit = sequence;
        if (recordingSteps == null) return;
        if (recordingSteps.Count + sequence.Steps.Length > EditingSequence.MaxSteps)
        {
            this.FindControl<TextBlock>("StatusPosition").Text = "Recording full. Stop recording to save the existing steps.";
            return;
        }
        recordingSteps.AddRange(sequence.Steps);
        UpdateRecordingCaption();
    }

    private static string SequencePath(int slot)
    {
        if (slot is < 1 or > 8) throw new InvalidDataException("Select a sequence slot.");
        string directory = StudioProfileStore.ResolveDirectory() ?? throw new IOException("No settings directory.");
        return Path.Combine(directory, $"sequence-{slot}.gmpseq");
    }

    private static EditingSequence ReadSequence(string path)
    {
        using var stream = File.OpenRead(path);
        return EditingSequence.Read(stream);
    }

    // Read once when a picker opens, never on the hot key or search-as-you-type path.
    private static Dictionary<string, string> SequenceNames()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i <= 8; i++)
        {
            try
            {
                string path = SequencePath(i);
                if (File.Exists(path)) names["sequence." + i] = ReadSequence(path).Name;
            }
            catch (Exception ex) when (PortableWorkspace.IsFileError(ex)) { }
        }
        return names;
    }

    private async Task RunWorkflowEditAsync(string id, EditingSequence initial = null)
    {
        if (workflowBusy || windowClosed || doc == null || ActivePrecisionPane != null || periodEffectOverlay != null ||
            CanvasGestureActive || HasCanvasDraft) return;
        workflowBusy = true;
        try
        {
            CommitLayerOpacity();
            var tab = activeTab;
            var document = doc;
            var snapshot = document.Hist[document.HI];
            var selected = SelectedLayers;
            var layer = document.Active;
            int index = document.Cur, width = document.W, height = document.H;
            var mask = document.Mask;
            bool Current() => EffectTargetIsCurrent(tab, document, layer, index, width, height, snapshot) &&
                !HasCanvasDraft && !CanvasGestureActive && document.Mask == mask && SelectedLayers.SequenceEqual(selected);
            EditingSequence sequence;
            if (id == "advanced-edit")
                sequence = await BuildSequenceDialog(initial).ShowDialog<EditingSequence>(this);
            else if (id == "repeat-edit")
                sequence = lastWorkflowEdit ?? throw new InvalidOperationException("Use Advanced Edit or change layer opacity, visibility or a stack first.");
            else if (id.StartsWith("sequence.", StringComparison.Ordinal) && int.TryParse(id.AsSpan(9), out int slot))
            {
                var path = SequencePath(slot);
                if (!File.Exists(path)) throw new InvalidOperationException($"Save a sequence in slot {slot} from Advanced Edit first.");
                sequence = ReadSequence(path);
            }
            else return;
            if (sequence == null || !Current()) return;

            using var cancellation = new CancellationTokenSource();
            Window progressWindow = null;
            var progress = new ProgressBar { Minimum = 0, Maximum = 100 };
            if (sequence.Steps.Any(s => s.Action == EditAction.FilterSelection))
            {
                var stop = new Button { Content = "Cancel", IsCancel = true };
                stop.Click += (_, _) => cancellation.Cancel();
                progressWindow = WorkflowWindow("Applying " + sequence.Name, 380, 170,
                    new StackPanel { Spacing = 12, Children = { progress, stop } });
                progressWindow.Closed += (_, _) => cancellation.Cancel();
                _ = progressWindow.ShowDialog(this);
            }
            try
            {
                if (await LayerSequence.ApplyAsync(document, selected, sequence, Current, cancellation.Token,
                    new Progress<int>(percent => progress.Value = percent)))
                {
                    RememberSequence(sequence);
                    view.Refresh();
                }
            }
            finally { if (progressWindow?.IsVisible == true) progressWindow.Close(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!windowClosed) await Dialogs.Info(this, "Advanced Edit", error.Message);
        }
        finally { workflowBusy = false; }
    }

    private static string ActionTitle(EditAction action) => action switch
    {
        EditAction.SetOpacity => "Set opacity (%)",
        EditAction.OffsetOpacity => "Offset opacity (points)",
        EditAction.ScaleOpacity => "Scale opacity (%)",
        EditAction.ReverseOpacity => "Reverse opacity",
        EditAction.InterpolateOpacity => "Interpolate opacity (%)",
        EditAction.Show => "Show layers",
        EditAction.Hide => "Hide layers",
        EditAction.ToggleVisibility => "Toggle visibility",
        EditAction.ReplaceStack => "Replace live stack",
        EditAction.AppendStack => "Append live stack",
        EditAction.AdjustStack => "Adjust linked parameters",
        EditAction.RampStack => "Interpolate linked controls (%)",
        EditAction.FilterSelection => "Filter selected pixels",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private Window WorkflowWindow(string title, int width, int height, Control content)
    {
        var dialog = new Window
        {
            Title = title, Width = width, Height = height, MinWidth = Math.Min(width, 420),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = new ScrollViewer { Content = content, Padding = new Thickness(14) }
        };
        InheritDialogSkin(this, dialog);
        return dialog;
    }

    private static StackPanel WorkflowField(string label, Control control)
    {
        AutomationProperties.SetName(control, label);
        return new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label }, control } };
    }

    private static WrapPanel WorkflowRow(params Control[] controls)
    {
        var row = new WrapPanel();
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 0, 6, 4);
            row.Children.Add(control);
        }
        return row;
    }

    private static NumericUpDown WorkflowNumber(decimal value = 0) =>
        new() { Minimum = -10000, Maximum = 10000, Value = value, Increment = 1, MinWidth = 110 };

    internal Window BuildSequenceDialog(EditingSequence initial = null)
    {
        var panel = new StackPanel { Spacing = 8 };
        var window = WorkflowWindow("Advanced Edit", 610, 640, panel);
        var name = new TextBox { Text = "Layer edits", MaxLength = 80, MinWidth = 220 };
        var scope = new ComboBox { ItemsSource = new[] { "Active layer", "Selected layers", "Visible layers" },
            SelectedIndex = SelectedLayers.Length > 1 ? 1 : 0 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var steps = new List<EditStep>();
        var list = new ListBox { Height = 125 };
        var operation = new ComboBox { ItemsSource = Enum.GetValues<EditAction>().Select(ActionTitle).ToArray(), SelectedIndex = 0 };
        var value = WorkflowNumber(100);
        var end = WorkflowNumber(100);
        var firstField = WorkflowField("Value", value);
        var endField = WorkflowField("End", end);
        var slot = new ComboBox { SelectedIndex = 0 };
        var active = doc.Active.Settings.EffectStack;
        var recipe = active;
        ImmutableArray<MacroControl> controls = [];
        var stackLabel = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var effects = new StackPanel { Spacing = 4 };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var apply = new Button { Content = "Apply", IsDefault = true };
        var update = new Button { Content = "Update step" };

        Button ActionButton(string title, Action run)
        {
            var button = new Button { Content = title };
            button.Click += (_, _) => { try { run(); } catch (Exception ex) { status.Text = ex.Message; } };
            return button;
        }
        Button AsyncButton(string title, Func<Task> run)
        {
            var button = new Button { Content = title };
            button.Click += async (_, _) =>
            {
                try { await run(); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            return button;
        }
        void RefreshSlots(int index)
        {
            slot.ItemsSource = Enumerable.Range(1, 8).Select(i =>
            {
                try { return $"{i} · " + (File.Exists(SequencePath(i)) ? ReadSequence(SequencePath(i)).Name : "Empty"); }
                catch (Exception ex) when (PortableWorkspace.IsFileError(ex)) { return $"{i} · Unavailable"; }
            }).ToArray();
            slot.SelectedIndex = index;
        }
        void UpdateFields()
        {
            var action = (EditAction)operation.SelectedIndex;
            firstField.IsVisible = action is EditAction.SetOpacity or EditAction.OffsetOpacity or
                EditAction.ScaleOpacity or EditAction.InterpolateOpacity or EditAction.RampStack;
            endField.IsVisible = action is EditAction.InterpolateOpacity or EditAction.RampStack;
            effects.IsVisible = action >= EditAction.ReplaceStack;
            stackLabel.Text = (recipe?.Name ?? "Choose a recipe") + $" · {controls.Length} linked controls" +
                (action switch
                {
                    EditAction.FilterSelection => " · Changes raster pixels inside the selection",
                    EditAction.AdjustStack => " · Updates only mapped parameters in matching layer stacks",
                    EditAction.RampStack => " · Drives every linked control from Value to End across matching layer stacks",
                    _ => ""
                });
            update.IsEnabled = list.SelectedIndex >= 0;
        }
        EditStep EditorStep()
        {
            var action = (EditAction)operation.SelectedIndex;
            var step = action >= EditAction.ReplaceStack
                ? new EditStep(action, (double)(value.Value ?? 0), (double)(end.Value ?? 100), recipe, controls)
                : new EditStep(action, (double)(value.Value ?? 0), (double)(end.Value ?? 100));
            step.Resolve();
            return step;
        }
        void Refresh(int index)
        {
            list.ItemsSource = steps.Select((s, i) => $"{i + 1}. {ActionTitle(s.Action)} " +
                (s.Recipe?.Name ?? (s.Action == EditAction.InterpolateOpacity ? $"{s.Value} → {s.End}" :
                    s.Action <= EditAction.ScaleOpacity ? s.Value.ToString() : ""))).ToArray();
            list.SelectedIndex = Math.Min(index, steps.Count - 1);
            status.Text = steps.Count == 0 ? "Apply runs the current operation. Add steps to build a sequence." :
                "Apply runs the listed steps. Choose Update step after changing a selected step.";
            UpdateFields();
        }
        void Load(EditingSequence sequence)
        {
            name.Text = sequence.Name;
            scope.SelectedIndex = (int)sequence.Scope;
            steps = sequence.Steps.ToList();
            Refresh(0);
        }
        EditingSequence Capture()
        {
            var result = new EditingSequence(1, name.Text?.Trim(), (EditScope)scope.SelectedIndex,
                steps.Count == 0 ? [EditorStep()] : steps.ToImmutableArray());
            result.Validate();
            return result;
        }
        void Move(int delta)
        {
            int i = list.SelectedIndex, j = i + delta;
            if (i < 0 || j < 0 || j >= steps.Count) return;
            (steps[i], steps[j]) = (steps[j], steps[i]);
            Refresh(j);
        }

        list.SelectionChanged += (_, _) =>
        {
            if ((uint)list.SelectedIndex < steps.Count)
            {
                var step = steps[list.SelectedIndex];
                operation.SelectedIndex = (int)step.Action;
                value.Value = (decimal)step.Value;
                end.Value = (decimal)step.End;
                recipe = step.Recipe ?? active;
                controls = step.Controls.IsDefault ? [] : step.Controls;
            }
            UpdateFields();
        };
        operation.SelectionChanged += (_, _) =>
        {
            if ((EditAction)operation.SelectedIndex is EditAction.RampStack or EditAction.InterpolateOpacity)
            {
                value.Value = 0;
                end.Value = 100;
            }
            UpdateFields();
        };
        effects.Children.Add(stackLabel);
        effects.Children.Add(WorkflowRow(
            ActionButton("Use active stack", () => { recipe = active; controls = []; UpdateFields(); }),
            AsyncButton("Open recipe…", async () =>
            {
                var path = await PortableWorkspace.Pick(window, "Choose an effect recipe", ".gmpfx");
                if (path == null) return;
                using var input = File.OpenRead(path);
                recipe = EffectRecipe.Read(input);
                controls = [];
                UpdateFields();
            }),
            AsyncButton("Map controls…", async () =>
            {
                if (recipe == null) throw new InvalidOperationException("Choose an effect stack first.");
                var result = await EditMacroControls(window, recipe, controls);
                if (result.HasValue) controls = result.Value;
                UpdateFields();
            })));
        update.Click += (_, _) =>
        {
            try { int i = list.SelectedIndex; steps[i] = EditorStep(); Refresh(i); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        apply.Click += (_, _) =>
        {
            try { window.Close(Capture()); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        cancel.Click += (_, _) => window.Close();
        panel.Children.Add(WorkflowRow(WorkflowField("Sequence name", name), WorkflowField("Target", scope)));
        panel.Children.Add(WorkflowField("Steps · bottom layer to top", list));
        panel.Children.Add(WorkflowRow(ActionButton("Earlier", () => Move(-1)), ActionButton("Later", () => Move(1)),
            ActionButton("Remove", () => { int i = list.SelectedIndex; if (i >= 0) { steps.RemoveAt(i); Refresh(i); } })));
        panel.Children.Add(WorkflowRow(WorkflowField("Operation", operation), firstField, endField));
        panel.Children.Add(effects);
        panel.Children.Add(WorkflowRow(ActionButton("Add step", () =>
        {
            if (steps.Count >= EditingSequence.MaxSteps) throw new InvalidOperationException("The sequence is full.");
            steps.Add(EditorStep()); Refresh(steps.Count - 1);
        }), update));
        panel.Children.Add(new Separator());
        panel.Children.Add(WorkflowRow(WorkflowField("Keyboard slot", slot),
            ActionButton("Load", () => Load(ReadSequence(SequencePath(slot.SelectedIndex + 1)))),
            AsyncButton("Save to slot", async () =>
            {
                var sequence = Capture();
                var bytes = sequence.Encode();
                int index = slot.SelectedIndex;
                var path = SequencePath(index + 1);
                bool exists = File.Exists(path);
                if (exists && !await Dialogs.Confirm(window, "Replace sequence?", $"Replace slot {index + 1}?")) return;
                if (!window.IsVisible) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                AtomicDocumentWrite.Write(path, temp => File.WriteAllBytes(temp, bytes), exists);
                RefreshSlots(index);
                status.Text = "Saved. Assign the slot in Keyboard Shortcuts.";
            }),
            AsyncButton("Import…", async () =>
            {
                var path = await PortableWorkspace.Pick(window, "Import editing sequence", ".gmpseq");
                if (path != null) Load(ReadSequence(path));
            }), AsyncButton("Export…", () => PortableWorkspace.Export(window, "Sequence", ".gmpseq", Capture().Encode()))));
        panel.Children.Add(status);
        panel.Children.Add(WorkflowRow(apply, cancel));
        RefreshSlots(0);
        if (initial != null) Load(initial); else Refresh(-1);
        return window;
    }
}
