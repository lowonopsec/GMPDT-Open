// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;

namespace PaintClone;

public sealed partial class MainWindow
{
    private void InitializeLayerPresets(MenuItem layersMenu)
    {
        var presets = new MenuItem { Header = "_Visibility Presets" };
        AutomationProperties.SetName(presets, "Layer Visibility Presets");
        var save = new MenuItem { Header = "_Save Current Visibility…" };
        AutomationProperties.SetName(save, "Save Current Visibility");
        save.Click += async (_, _) => await SaveLayerVisibilityAsync();
        presets.Items.Add(save);
        var apply = new MenuItem { Header = "_Apply", IsEnabled = false };
        var update = new MenuItem { Header = "_Update from Current Visibility", IsEnabled = false };
        var rename = new MenuItem { Header = "_Rename", IsEnabled = false };
        var delete = new MenuItem { Header = "_Delete", IsEnabled = false };
        presets.Items.Add(apply);
        presets.Items.Add(update);
        presets.Items.Add(rename);
        presets.Items.Add(delete);
        var export = new MenuItem { Header = "_Export PNGs to ZIP…", IsEnabled = false };
        AutomationProperties.SetName(export, "Export visibility presets as PNGs to ZIP");
        export.Click += async (_, _) => await ShowPresetExportAsync();
        presets.Items.Add(export);
        layersMenu.Items.Add(presets);
        layersMenu.SubmenuOpened += (_, e) =>
        {
            if (e.Source != layersMenu) return;
            var target = doc;
            presets.IsEnabled = target != null;
            var names = target == null ? Array.Empty<string>() : LayerVisibilityPresets.Names(target);
            export.IsEnabled = names.Length > 0;
            Populate(apply, (d, n) => LayerVisibilityPresets.Apply(d, n));
            Populate(update, (d, n) => LayerVisibilityPresets.Capture(d, n));
            Populate(rename, async (_, n) => await SaveLayerVisibilityAsync(n));
            Populate(delete, (d, n) => LayerVisibilityPresets.Delete(d, n));

            void Populate(MenuItem parent, Action<Document, string> action)
            {
                parent.Items.Clear();
                parent.IsEnabled = names.Length > 0;
                foreach (string name in names)
                {
                    var item = new MenuItem { Header = name.Replace("_", "__") };
                    AutomationProperties.SetName(item, name);
                    item.Click += (_, _) =>
                    {
                        if (target != doc) return;
                        FinishVisibilityPresetOperation();
                        if (target == doc && LayerVisibilityPresets.Names(target).Contains(name))
                            action(target, name);
                    };
                    parent.Items.Add(item);
                }
            }
        };
    }

    private void FinishVisibilityPresetOperation()
    {
        // A keyboard or accessibility command can invoke the preset while the
        // canvas still owns the mask pointer. Settle it as its own edit before
        // a preset snapshot or export reads that temporary coverage.
        EndMaskStroke(true);
        FinishPendingOperation();
        CommitLayerOpacity();
    }

    internal async Task SaveLayerVisibilityAsync(string renameFrom = null)
    {
        if (doc == null) return;
        FinishVisibilityPresetOperation();
        var target = doc;
        var revision = target.DisplayRevision;
        var name = new TextBox { Text = renameFrom, MaxLength = LayerVisibilityPresets.MaxNameLength, Watermark = "e.g. Night lighting" };
        string title = renameFrom == null ? "Save layer visibility" : "Rename visibility preset";
        if (!await ShowLayerFolderDialog(title, ("Preset name", name)) ||
            doc != target || revision != target.DisplayRevision) return;
        string value = name.Text?.Trim();
        if (renameFrom == null && LayerVisibilityPresets.Names(target).Contains(value))
        {
            await Dialogs.Info(this, "Visibility presets", "That preset already exists. Choose Update from Current Visibility to replace it.");
            return;
        }
        try
        {
            if (renameFrom == null) LayerVisibilityPresets.Capture(target, value);
            else LayerVisibilityPresets.Rename(target, renameFrom, value);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            await Dialogs.Info(this, "Visibility presets", error.Message);
        }
    }

    internal async Task GroupSelectedLayersAsync()
    {
        if (doc == null) return;
        FinishPendingOperation();
        CommitLayerOpacity();
        var target = doc;
        var selected = SelectedLayers;
        if (selected.Length < 2) return;
        var revision = target.DisplayRevision;
        var parent = selected[0].Settings.Folder;
        int first = target.Layers.IndexOf(selected[0]);
        int next = first + selected.Length;
        if (target.Layers.IndexOf(selected[^1]) != next - 1 ||
            selected.Any(layer => layer.Settings.Folder != parent) ||
            selected[0].IsClipped || (next < target.Layers.Count && target.Layers[next].IsClipped))
        {
            await Dialogs.Info(this, "Create folder", "Select adjacent layers in the same folder, including complete clipping chains.");
            return;
        }
        string id = Guid.NewGuid().ToString("N");
        var child = new LayerFolderAncestor(id, DefaultLayerFolderName, parent);
        if (!selected[0].Settings.WithFolder(child).ValidFolderAncestry())
        {
            await Dialogs.Info(this, "Create folder", "Choose a valid folder less than eight levels deep.");
            return;
        }
        var name = new TextBox { Text = DefaultLayerFolderName, MaxLength = 100 };
        if (!await ShowLayerFolderDialog("Group selected layers", ("Name", name)) || target != doc ||
            revision != target.DisplayRevision || !SelectedLayers.SequenceEqual(selected) ||
            selected.Any(layer => layer.Settings.Folder != parent)) return;
        if (!string.IsNullOrWhiteSpace(name.Text)) child = child with { Name = name.Text.Trim() };
        foreach (var layer in selected) layer.Settings = layer.Settings.WithFolder(child);
        target.Commit("Group Selected Layers", false);
    }
}
