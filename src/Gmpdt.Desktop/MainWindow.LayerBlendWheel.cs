// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed record LayerBlendWheelEdit(Document Document, Layer Layer, Snapshot Start, BlendMode Mode);
    private LayerBlendWheelEdit pendingLayerBlendWheel;
    private DispatcherTimer layerBlendWheelTimer;
    private bool showingLayerBlendWheelSelection;

    private void InitializeLayerBlendWheel()
    {
        layerBlendWheelTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        layerBlendWheelTimer.Tick += (_, _) => CommitLayerBlendWheel();

        // A user action immediately after wheeling must see the pending mode,
        // including switching layers/tabs, opening a dialog or undoing the change.
        AddHandler(PointerPressedEvent, (_, _) => CommitLayerBlendWheel(), RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, _) => CommitLayerBlendWheel(), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CommitLayerBlendWheel();
        Closed += (_, _) => CancelLayerBlendWheel();
    }

    private void QueueLayerBlendWheel(ComboBox box, int index)
    {
        if (doc == null || doc.HI < 0 || syncing) return;
        var mode = (BlendMode)index;
        if (pendingLayerBlendWheel == null)
            CommitLayerOpacity();

        // The control stays responsive and can step through modes immediately.
        // No composite, snapshot, timelapse or layer-row rebuild happens per tick.
        showingLayerBlendWheelSelection = true;
        try { box.SelectedIndex = index; }
        finally { showingLayerBlendWheelSelection = false; }

        layerBlendWheelTimer.Stop();
        if (doc.Active.Blend == mode)
        {
            pendingLayerBlendWheel = null;
            return;
        }

        pendingLayerBlendWheel = new(doc, doc.Active, doc.Hist[doc.HI], mode);
        layerBlendWheelTimer.Start();
    }

    private void CommitLayerBlendWheel()
    {
        var edit = pendingLayerBlendWheel;
        CancelLayerBlendWheel();
        if (edit == null || !ReferenceEquals(edit.Document, doc) || doc.HI < 0 ||
            !ReferenceEquals(edit.Layer, doc.Active) || !ReferenceEquals(edit.Start, doc.Hist[doc.HI]) ||
            edit.Layer.Blend == edit.Mode)
            return;
        edit.Layer.Blend = edit.Mode;
        doc.Commit("Blend Mode", pixels: false);
    }

    private void CancelLayerBlendWheel()
    {
        pendingLayerBlendWheel = null;
        layerBlendWheelTimer?.Stop();
    }
}
