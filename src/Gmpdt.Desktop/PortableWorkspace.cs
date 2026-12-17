// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace PaintClone;

// Only one named layout OR a set of shortcut overrides travels with the artist.
// Never copy the settings directory, paths, scripts, startup choices or artwork.
internal static class PortableWorkspace
{
    internal const string LayoutSuffix = ".gmpdt-layout.json";
    internal const string KeysSuffix = ".gmpdt-keys.json";
    private const int MaxBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 6, WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<Key>(allowIntegerValues: false),
            new JsonStringEnumConverter<KeyModifiers>(allowIntegerValues: false),
        },
    };

    private sealed record Keys(int Version, Dictionary<string, EditorChord?> Overrides);
    private sealed record Layout(int Version, string Name, bool ToolsVisible, bool InspectorVisible,
        double ToolsWidth, double InspectorWidth, bool DockSwapped, string InspectorOrder,
        int FloatingPanels, int HiddenPanels, bool IllustrationShortcuts, bool IllustrationBrushControls);

    private static T Read<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[MaxBytes + 1];
        int count = stream.ReadAtLeast(buffer, buffer.Length, false);
        if (count > MaxBytes) throw new InvalidDataException("This file is too large for a GMPDT layout or shortcut set.");
        try
        {
            return JsonSerializer.Deserialize<T>(buffer.AsSpan(0, count), Json)
                ?? throw new InvalidDataException("This settings file is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid settings. Choose the matching layout or shortcuts file exported by GMPDT.", ex);
        }
    }

    internal static Dictionary<string, EditorChord?> ReadKeys(string path)
    {
        var data = Read<Keys>(path);
        if (data.Version != 1 || data.Overrides == null) throw new InvalidDataException("Unsupported shortcut file.");
        if (!EditorShortcuts.Validate(data.Overrides, out string error)) throw new InvalidDataException(error);
        return data.Overrides;
    }

    internal static byte[] ExportKeys(Dictionary<string, EditorChord?> bindings)
    {
        if (!EditorShortcuts.Validate(bindings, out string error)) throw new InvalidDataException(error);
        return JsonSerializer.SerializeToUtf8Bytes(new Keys(1, bindings), Json);
    }

    internal static StudioProfile ReadLayout(string path)
    {
        var p = Read<Layout>(path);
        if (p.Version != 1 || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > StudioProfileStore.MaxNameLength ||
            p.Name.Any(char.IsControl) || p.InspectorOrder != StudioProfile.NormalizeInspectorOrder(p.InspectorOrder) ||
            p.FloatingPanels is < 0 or > StudioProfile.AllInspectorPanels ||
            p.HiddenPanels is < 0 or > StudioProfile.AllInspectorPanels ||
            (p.FloatingPanels & p.HiddenPanels) != 0 ||
            p.ToolsWidth is < StudioProfileStore.MinToolsWidth or > StudioProfileStore.MaxToolsWidth ||
            p.InspectorWidth is < StudioProfileStore.MinInspectorWidth or > StudioProfileStore.MaxInspectorWidth)
            throw new InvalidDataException("Invalid or unsupported GMPDT layout.");
        return new StudioProfile(p.Name.Trim(), p.ToolsVisible, p.InspectorVisible, p.ToolsWidth, p.InspectorWidth,
            p.DockSwapped, p.InspectorOrder, p.FloatingPanels)
        {
            HiddenPanels = p.HiddenPanels, IllustrationShortcuts = p.IllustrationShortcuts,
            IllustrationBrushControls = p.IllustrationBrushControls,
        };
    }

    internal static byte[] ExportLayout(StudioProfile p) =>
        JsonSerializer.SerializeToUtf8Bytes(new Layout(1, p.Name, p.ToolsVisible, p.InspectorVisible,
            p.ToolsWidth, p.InspectorWidth, p.DockSwapped, p.InspectorOrder, p.FloatingPanels, p.HiddenPanels,
            p.IllustrationShortcuts, p.IllustrationBrushControls), Json);

    private static FilePickerFileType Type(string suffix) => new("GMPDT (*" + suffix + ")")
        { Patterns = new[] { "*" + suffix } };

    internal static async Task<string> Pick(Window owner, string title, string suffix)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false, FileTypeFilter = new[] { Type(suffix) },
        });
        if (files.Count == 0) return null;
        using var file = files[0];
        if (!owner.IsVisible) return null;
        return file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
    }

    internal static async Task Export(Window owner, string name, string suffix, byte[] data)
    {
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export " + name, SuggestedFileName = name + suffix, ShowOverwritePrompt = false,
            FileTypeChoices = new[] { Type(suffix) },
        });
        if (file == null || !owner.IsVisible) return;
        var path = file.TryGetLocalPath() ?? throw new IOException("Choose a folder on this computer.");
        if (!path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) path += suffix;
        bool overwrite = File.Exists(path);
        if (overwrite && !await Dialogs.Confirm(owner, "Replace file?", $"Replace {Path.GetFileName(path)}?")) return;
        if (owner.IsVisible) AtomicDocumentWrite.Write(path, temp => File.WriteAllBytes(temp, data), overwrite);
    }

    internal static bool IsFileError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException;
}
