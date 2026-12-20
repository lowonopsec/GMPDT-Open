// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool CanNavigatePanels => ActivePrecisionPane == null && !CanvasGestureActive &&
        !HasCanvasDraft && periodEffectOverlay == null && !windowClosed;

    private static bool IsWorkflowCommand(EditorShortcut command) => command.Id is
        "edit-parameter" or "slider-value" or "advanced-edit" or "repeat-edit" ||
        command.Id.StartsWith("sequence.", StringComparison.Ordinal) ||
        command.Id.StartsWith("focus-", StringComparison.Ordinal) || command.Scope == ShortcutScope.Timeline;

    private bool CanRunWorkflow(EditorShortcut command)
    {
        if (!CanNavigatePanels) return false;
        return command.Id switch
        {
            "focus-next" or "focus-previous" or "focus-timeline" => true,
            "slider-value" => FocusedSlider() != null,
            _ when command.Id.StartsWith("focus-", StringComparison.Ordinal) =>
                VisiblePanelTargets().Any(target => target.Id == command.Id),
            _ when command.Scope == ShortcutScope.Timeline => timelineFrameList is { IsEffectivelyVisible: true },
            _ => doc != null,
        };
    }

    private void RunWorkflowCommand(EditorShortcut command)
    {
        if (command.Scope == ShortcutScope.Timeline) InvokeTimelineCommand(command.Id);
        else if (command.Id.StartsWith("focus-", StringComparison.Ordinal)) FocusPanel(command.Id);
        else if (command.Id is "edit-parameter" or "slider-value") EnterParameterValue();
        else InvokeWorkflowEdit(command.Id);
    }

    private IEnumerable<(string Id, Control Target)> VisiblePanelTargets()
    {
        yield return ("focus-canvas", view);
        if (Available(this.FindControl<ListBox>("ToolBox")) is { } tools) yield return ("focus-tools", tools);
        if (Available(this.FindControl<ListBox>("BrushPaneList")) is { } brushes) yield return ("focus-brushes", brushes);
        foreach (char key in VisibleInspectorOrder)
        {
            var (id, name) = key switch
            {
                'L' => ("focus-layers", "LayerList"),
                'C' => ("focus-colors", "ColorWheel"),
                _ => ("focus-history", "HistoryList"),
            };
            if (Available(this.FindControl<Control>(name)) is { } panel) yield return (id, panel);
        }
        if (Available(timelineFrameList) is { } frames) yield return ("focus-timeline", frames);

        static Control Available(Control control) => control is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } &&
            TopLevel.GetTopLevel(control) is Window { IsVisible: true } ? control : null;
    }

    private void FocusPanel(string id)
    {
        if (id == "focus-timeline") ShowAnimationTimeline();
        var targets = VisiblePanelTargets().ToArray();
        int index = Array.FindIndex(targets, target => target.Id == id);
        if (id is "focus-next" or "focus-previous")
        {
            var current = Array.FindIndex(targets, target => target.Target.IsKeyboardFocusWithin &&
                TopLevel.GetTopLevel(target.Target) is Window { IsActive: true });
            index = (Math.Max(current, 0) + (id == "focus-next" ? 1 : -1) + targets.Length) % targets.Length;
        }
        if (index < 0) return;
        var (targetId, target) = targets[index];
        if (TopLevel.GetTopLevel(target) is not Window host) return;
        if (!host.IsActive) host.Activate();
        if (target is ListBox list) FocusRow(list, list.SelectedIndex);
        else target.Focus(NavigationMethod.Tab);
        this.FindControl<TextBlock>("StatusPosition").Text = EditorShortcuts.Commands.First(c => c.Id == targetId).Label;
    }

    private static void FocusRow(ListBox list, int index)
    {
        if (index >= 0 && index < list.ItemCount)
        {
            list.ScrollIntoView(index);
            if (list.ContainerFromIndex(index)?.Focus(NavigationMethod.Tab) == true) return;
        }
        list.Focus(NavigationMethod.Tab);
    }

    // Some selectors return focus to the canvas after a click. Consecutive keyboard
    // steps should stay in that panel and preserve the existing layer range anchor.
    private bool NavigateList(KeyEventArgs e)
    {
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) ||
            e.Key is not (Key.Up or Key.Down or Key.Home or Key.End) || e.Source is not Visual source ||
            source.GetSelfAndVisualAncestors().OfType<ListBox>().FirstOrDefault() is not { } list ||
            list.Name is not ("ToolBox" or "LayerList" or "HistoryList" or "BrushPaneList")) return false;
        if (!CanNavigatePanels || list.ItemCount == 0) return true;
        bool layers = list.Name == "LayerList" && doc != null;
        int current = layers ? doc.Layers.Count - 1 - doc.Cur : list.SelectedIndex;
        int index = e.Key switch
        {
            Key.Home => 0,
            Key.End => list.ItemCount - 1,
            _ => Math.Clamp(current + (e.Key == Key.Up ? -1 : 1), 0, list.ItemCount - 1),
        };
        if (layers) SelectKeyboardLayer(index, e.KeyModifiers == KeyModifiers.Shift);
        else list.SelectedIndex = index;
        FocusRow(list, index);
        return true;
    }

    private void SelectKeyboardLayer(int index, bool extend)
    {
        var list = this.FindControl<ListBox>("LayerList");
        if (list.ItemsSource is not LayerRow[] rows || index < 0 || index >= rows.Length) return;
        var state = CurrentLayerSelection();
        var anchor = extend ? Array.FindIndex(rows, row => row.Identity == state.Anchor) : index;
        if (anchor < 0) anchor = rows.Length - 1 - doc.Cur;
        state.Anchor = rows[anchor].Identity;
        var ids = new HashSet<long>();
        for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++) ids.Add(rows[i].Identity);
        ApplyLayerRowSelection(list, ids, rows[index].Identity);
        list.ScrollIntoView(index);
    }
}
