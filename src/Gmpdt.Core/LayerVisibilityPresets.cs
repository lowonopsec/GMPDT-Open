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

    internal static bool Apply(Document document, string name)
    {
        bool changed = false;
        foreach (var layer in document.Layers)
        {
            // A layer added after capture has no entry. Keep its current visibility.
            if (layer.Settings.VisibilityPresets is not { } entries ||
                !entries.TryGetValue(name, out bool value) || layer.Visible == value) continue;
            layer.Visible = value;
            changed = true;
        }
        if (changed) document.Commit("Apply Visibility Preset", false);
        return changed;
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
