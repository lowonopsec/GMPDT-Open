// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed record LayerDrag(Document Document, long Revision, Layer[] Layers, IPointer Pointer, Point Start)
    {
        internal bool Active;
        internal ListBoxItem Marker;
    }
    private LayerDrag layerDrag;

    private void ArmLayerDrag(ListBox list, LayerRow row, PointerPressedEventArgs e)
    {
        // Keep the original selection for a drag, even if ListBox selects just
        // the pressed row. Ordinary clicks and double-clicks remain native.
        var source = doc.Layers.Find(layer => layer.EditIdentity == row.Identity);
        if (source == null) return;
        var selected = SelectedLayers;
        if (!selected.Contains(source)) selected = new[] { source };
        layerDrag = new LayerDrag(doc, doc.DisplayRevision, selected, e.Pointer, e.GetPosition(list));
    }

    private void InitializeLayerDrag(ListBox list)
    {
        list.AddHandler(PointerMovedEvent, MoveLayerDrag, RoutingStrategies.Tunnel);
        list.AddHandler(PointerReleasedEvent, ReleaseLayerDrag, RoutingStrategies.Tunnel);
        list.PointerCaptureLost += (_, e) =>
        {
            if (e.Source == list && layerDrag?.Pointer == e.Pointer) CancelLayerDrag(list);
        };
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || layerDrag?.Active != true) return;
            e.Handled = true;
            CancelLayerDrag(list);
        }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CancelLayerDrag(list);
    }

    private void CancelLayerDrag(ListBox list)
    {
        var drag = layerDrag;
        layerDrag = null;
        if (drag?.Active != true) return;
        if (drag.Marker != null) drag.Marker.ClearValue(AdornerLayer.AdornerProperty);
        if (drag.Pointer.Captured == list) drag.Pointer.Capture(null);
        UpdateStatus();
    }

    private void MoveLayerDrag(object sender, PointerEventArgs e)
    {
        if (sender is not ListBox list || layerDrag is not { } drag || drag.Pointer != e.Pointer) return;
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed ||
            drag.Document != doc || drag.Revision != doc.DisplayRevision)
        {
            CancelLayerDrag(list);
            return;
        }
        if (!drag.Active)
        {
            if (Math.Abs(e.GetPosition(list).Y - drag.Start.Y) < 6) return;
            drag.Active = true;
            e.Pointer.Capture(list);
        }
        e.Handled = true;
        if (drag.Marker != null) drag.Marker.ClearValue(AdornerLayer.AdornerProperty);
        drag.Marker = null;
        int slot = DropSlot(list, e, out var row, out bool above);
        bool valid = CanDropLayers(doc, drag.Layers, slot);
        if (valid)
        {
            drag.Marker = row;
            row.SetValue(AdornerLayer.AdornerProperty, new Border
            {
                IsHitTestVisible = false,
                BorderBrush = Brushes.DeepSkyBlue,
                BorderThickness = above ? new Thickness(0, 3, 0, 0) : new Thickness(0, 0, 0, 3)
            });
        }
        this.FindControl<TextBlock>("StatusLeft").Text = valid
            ? "Release to reorder layers · Esc to cancel"
            : "Move adjacent layers within their folder and keep clipping chains together.";
    }

    private int DropSlot(ListBox list, PointerEventArgs e, out ListBoxItem row, out bool above)
    {
        row = (list.InputHitTest(e.GetPosition(list)) as Visual)?.GetSelfAndVisualAncestors()
            .OfType<ListBoxItem>().FirstOrDefault();
        above = false;
        if (row?.DataContext is not LayerRow target) return -1;
        int index = doc.Layers.FindIndex(layer => layer.EditIdentity == target.Identity);
        above = e.GetPosition(row).Y < row.Bounds.Height / 2;
        // The list displays the top layer first. The model stores it last.
        return index < 0 ? -1 : index + (above ? 1 : 0);
    }

    internal static bool CanDropLayers(Document document, Layer[] layers, int slot)
    {
        var stack = document.Layers;
        if (slot < 0 || slot > stack.Count || layers.Length == 0) return false;
        int first = stack.IndexOf(layers[0]);
        int end = first + layers.Length;
        if (first < 0 || end > stack.Count || (slot >= first && slot <= end)) return false;
        for (int i = 0; i < layers.Length; i++)
            if (stack[first + i] != layers[i]) return false;
        if (layers[0].IsClipped || (end < stack.Count && stack[end].IsClipped) ||
            (slot < stack.Count && stack[slot].IsClipped)) return false;
        var parent = layers[0].Settings.Folder;
        for (int i = Math.Min(first, slot); i < Math.Max(end, slot); i++)
            if (stack[i].Settings.Folder != parent) return false;
        return true;
    }

    private void ReleaseLayerDrag(object sender, PointerReleasedEventArgs e)
    {
        if (sender is not ListBox list || layerDrag is not { } drag || drag.Pointer != e.Pointer) return;
        CancelLayerDrag(list);
        if (!drag.Active) return;
        e.Handled = true;
        if (drag.Document != doc || drag.Revision != doc.DisplayRevision) return;
        int slot = DropSlot(list, e, out _, out _);
        if (!CanDropLayers(doc, drag.Layers, slot)) return;
        FinishPendingOperation();
        CommitLayerOpacity();
        if (drag.Document != doc || !CanDropLayers(doc, drag.Layers, slot)) return;
        var active = doc.Active;
        int first = doc.Layers.IndexOf(drag.Layers[0]);
        doc.Layers.RemoveRange(first, drag.Layers.Length);
        doc.Layers.InsertRange(slot > first ? slot - drag.Layers.Length : slot, drag.Layers);
        doc.Cur = doc.Layers.IndexOf(active);
        var selection = CurrentLayerSelection();
        selection.Primary = active.EditIdentity;
        selection.Ids.Clear();
        selection.Ids.UnionWith(drag.Layers.Select(layer => layer.EditIdentity));
        doc.Commit("Reorder Layers", false);
    }
}
