// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Immutable;
using System.Linq;

namespace PaintClone;

internal static class LayerVisibilityPresets
{
    internal const int MaxCount = 16;
    internal const int MaxNameLength = 40;

    private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) &&
        name.Length <= MaxNameLength && name == name.Trim() && !name.Any(char.IsControl);

    internal static bool Valid(LayerSettings settings) => settings.VisibilityPresets is not { } entries ||
        entries.Count is > 0 and <= MaxCount && entries.Keys.All(ValidName);

    internal static string[] Names(Document document) => document.Layers
        .SelectMany(layer => layer.Settings.VisibilityPresets?.Keys ?? Array.Empty<string>())
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    internal static bool Capture(Document document, string name)
    {
        if (!ValidName(name)) throw new ArgumentException($"Choose a name of up to {MaxNameLength} characters.");
        var names = Names(document);
        if (names.Length >= MaxCount && !names.Contains(name))
            throw new InvalidOperationException($"Delete a visibility preset before adding more than {MaxCount}.");
        bool changed = false;
        foreach (var layer in document.Layers)
        {
            var entries = layer.Settings.VisibilityPresets ?? ImmutableDictionary<string, bool>.Empty;
            if (entries.TryGetValue(name, out bool value) && value == layer.Visible) continue;
            layer.Settings = layer.Settings with { VisibilityPresets = entries.SetItem(name, layer.Visible) };
            changed = true;
        }
        if (changed) document.Commit("Save Visibility Preset", false);
        return changed;
    }

    // Layers added after capture have no entry. Applying and exporting must agree.
    private static bool VisibleFor(Layer layer, string name) =>
        layer.Settings.VisibilityPresets is { } entries && entries.TryGetValue(name, out bool value)
            ? value : layer.Visible;

    internal static System.Drawing.Bitmap RenderExport(Document document, string name)
    {
        if (!Names(document).Contains(name))
            throw new InvalidOperationException("The visibility preset is no longer available.");
        // Keep hidden bases in their original slots so clips cannot attach to other layers.
        // Views borrow the source pixels; only the composed result belongs to the caller.
        return Document.Compose(document.Layers.Select(layer =>
        {
            var view = layer.View(layer.Bmp);
            view.Visible = !layer.Settings.Draft && VisibleFor(layer, name);
            return view;
        }), document.W, document.H);
    }

    internal static bool Apply(Document document, string name)
    {
        bool changed = false;
        foreach (var layer in document.Layers)
        {
            bool value = VisibleFor(layer, name);
            if (layer.Visible == value) continue;
            layer.Visible = value;
            changed = true;
        }
        if (changed) document.Commit("Apply Visibility Preset", false);
        return changed;
    }

    internal static bool Rename(Document document, string name, string replacement)
    {
        if (!ValidName(replacement)) throw new ArgumentException($"Choose a name of up to {MaxNameLength} characters.");
        var names = Names(document);
        if (name == replacement || !names.Contains(name)) return false;
        if (names.Contains(replacement)) throw new InvalidOperationException("Choose an unused preset name.");
        // Don't recapture: new layers must remain outside the saved set.
        foreach (var layer in document.Layers)
        {
            if (layer.Settings.VisibilityPresets is not { } entries || !entries.TryGetValue(name, out bool visible)) continue;
            layer.Settings = layer.Settings with { VisibilityPresets = entries.Remove(name).Add(replacement, visible) };
        }
        document.Commit("Rename Visibility Preset", false);
        return true;
    }

    internal static bool Delete(Document document, string name)
    {
        bool changed = false;
        foreach (var layer in document.Layers)
        {
            if (layer.Settings.VisibilityPresets is not { } entries || !entries.ContainsKey(name)) continue;
            layer.Settings = layer.Settings with { VisibilityPresets = entries.Count == 1 ? null : entries.Remove(name) };
            changed = true;
        }
        if (changed) document.Commit("Delete Visibility Preset", false);
        return changed;
    }
}
