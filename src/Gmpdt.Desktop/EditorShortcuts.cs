// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Input;

namespace PaintClone;

[method: System.Text.Json.Serialization.JsonConstructor]
internal readonly record struct EditorChord(Key Key, KeyModifiers Modifiers)
{
    internal KeyGesture Gesture => new(Key, Modifiers);
    public override string ToString()
    {
        var prefix = Modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "";
        if (Modifiers.HasFlag(KeyModifiers.Alt)) prefix += "Alt+";
        if (Modifiers.HasFlag(KeyModifiers.Shift)) prefix += "Shift+";
        if (Modifiers.HasFlag(KeyModifiers.Meta)) prefix += "Meta+";
        string label = Key is >= Key.D0 and <= Key.D9 ? ((int)Key - (int)Key.D0).ToString() : Key.ToString();
        return prefix + label;
    }
}

[Flags]
internal enum ShortcutScope { Editor = 1, Timeline = 2, Shared = Editor | Timeline }

internal sealed record EditorShortcut(string Id, string Label, EditorChord? Default, bool Menu = true,
    ShortcutScope Scope = ShortcutScope.Editor, bool YieldToOverride = false)
{
    public override string ToString() => Label;
    internal bool Overlaps(EditorShortcut other) => (Scope & other.Scope) != 0;
}

internal static class EditorShortcuts
{
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers CtrlShift = Ctrl | KeyModifiers.Shift;

    private static readonly EditorShortcut[] BuiltIn =
    {
        S("find-command", "Help: Find Command", Key.P, CtrlShift) with { Scope = ShortcutScope.Shared },
        S("new", "File: New image", Key.N, Ctrl),
        S("open", "File: Open", Key.O, Ctrl),
        S("save", "File: Save", Key.S, Ctrl),
        S("save-as", "File: Save As", Key.S, CtrlShift),
        S("close", "File: Close tab", Key.W, Ctrl),
        S("undo", "Edit: Undo", Key.Z, Ctrl),
        S("redo", "Edit: Redo", Key.Y, Ctrl),
        S("cut", "Edit: Cut", Key.X, Ctrl),
        S("copy", "Edit: Copy", Key.C, Ctrl),
        S("copy-merged", "Edit: Copy merged", Key.C, CtrlShift),
        S("paste", "Edit: Paste", Key.V, Ctrl),
        S("paste-layer", "Edit: Paste into new layer", Key.V, CtrlShift),
        S("paste-image", "Edit: Paste as new image", Key.V, Ctrl | KeyModifiers.Alt),
        S("select-all", "Edit: Select all", Key.A, Ctrl),
        S("deselect", "Edit: Deselect", Key.D, Ctrl),
        S("invert-selection", "Edit: Invert selection", Key.I, Ctrl),
        S("zoom-in", "View: Zoom in", Key.OemPlus, Ctrl),
        S("zoom-out", "View: Zoom out", Key.OemMinus, Ctrl),
        S("fit", "View: Best fit", Key.B, Ctrl),
        S("actual", "View: Actual size", Key.D0, Ctrl),
        S("crop", "Image: Crop to selection", Key.X, CtrlShift),
        S("resize", "Image: Resize", Key.R, Ctrl),
        S("canvas-size", "Image: Canvas size", Key.R, CtrlShift),
        S("add-layer", "Layer: Add", Key.N, CtrlShift),
        S("duplicate-layer", "Layer: Duplicate", Key.D, CtrlShift),
        S("merge-layer", "Layer: Merge down", Key.M, Ctrl),
        S("quick-eraser", "Tool: Quick eraser", Key.Q),
        S("transparent-ink", "Tool: Transparent ink", Key.X),
        S("tool-wheel", "View: Tool wheel", Key.F2),
        S("brush", "Tool: Paintbrush", Key.B, menu: false),
        S("eraser", "Tool: Eraser", Key.E, menu: false),
        S("pencil", "Tool: Pencil", Key.P, menu: false),
        S("bucket", "Tool: Paint bucket", Key.F, menu: false),
        S("gradient", "Tool: Gradient", Key.G, menu: false),
        S("picker", "Tool: Color picker", Key.I, menu: false),
        S("rect-select", "Tool: Rectangle selection", Key.R, menu: false),
        S("zoom", "Tool: Zoom", Key.Z, menu: false),
        S("pan", "Tool: Pan", Key.H, menu: false),
        S("cycle-selection", "Tool: Cycle selections", Key.S, menu: false),
        S("cycle-move", "Tool: Cycle move tools", Key.M, menu: false),
        S("recolor", "Tool: Recolor", Key.C, menu: false),
        S("clone", "Tool: Clone stamp", Key.K, menu: false),
        S("text", "Tool: Text", Key.T, menu: false),
        S("cycle-shapes", "Tool: Cycle shapes", Key.O, menu: false),
        new("focus-next", "Focus: Next panel", new(Key.F7, KeyModifiers.None), false, ShortcutScope.Shared, true),
        new("focus-previous", "Focus: Previous panel", new(Key.F7, KeyModifiers.Shift), false, ShortcutScope.Shared, true),
        new("focus-canvas", "Focus: Canvas", new(Key.F8, KeyModifiers.None), false, ShortcutScope.Shared, true),
        new("focus-tools", "Focus: Tools", null, false, ShortcutScope.Shared),
        new("focus-brushes", "Focus: Brushes", null, false, ShortcutScope.Shared),
        new("focus-layers", "Focus: Layers", null, false, ShortcutScope.Shared),
        new("focus-history", "Focus: History", null, false, ShortcutScope.Shared),
        new("focus-colors", "Focus: Colors", null, false, ShortcutScope.Shared),
        new("focus-timeline", "Focus: Timeline", null, false, ShortcutScope.Shared),
        new("edit-parameter", "Edit: Exact parameter value", new(Key.F9, KeyModifiers.None), false, YieldToOverride: true),
        new("slider-value", "Slider: Enter exact value", new(Key.Enter, KeyModifiers.Shift), false),
        new("advanced-edit", "Edit: Advanced Edit", new(Key.F10, KeyModifiers.None), false, YieldToOverride: true),
        new("repeat-edit", "Edit: Repeat edit", new(Key.Enter, CtrlShift), false),
        Timeline("play", "Play or pause", Key.Space),
        Timeline("edit", "Edit selected frame", Key.Enter),
        Timeline("advanced", "Advanced Edit", Key.F10),
        Timeline("duplicate", "Duplicate frame", Key.D, Ctrl),
        Timeline("link", "Duplicate linked", Key.D, CtrlShift),
        Timeline("undo", "Undo timing edit", Key.Z, Ctrl),
        Timeline("redo", "Redo timing edit", Key.Y, Ctrl),
        Timeline("previous", "Step back", Key.Up, KeyModifiers.Alt),
        Timeline("next", "Step forward", Key.Down, KeyModifiers.Alt),
        Timeline("repeat", "Repeat range"),
        Timeline("unlink", "Make independent"),
        Timeline("step", "Frame step"),
    };

    internal static IReadOnlyList<EditorShortcut> Commands { get; } = BuiltIn
        .Concat(Enumerable.Range(1, 8).Select(i => new EditorShortcut($"sequence.{i}", $"Edit: Run sequence {i}", null, false)))
        .Concat(MainWindow.UnboundToolShortcuts(BuiltIn)).ToArray();

    private static EditorShortcut Timeline(string id, string label, Key key = Key.None, KeyModifiers modifiers = KeyModifiers.None)
        => new("timeline." + id, "Timeline: " + label, key == Key.None ? null : new EditorChord(key, modifiers),
            false, ShortcutScope.Timeline, YieldToOverride: true);

    private static EditorShortcut S(string id, string name, Key key, KeyModifiers modifiers = KeyModifiers.None, bool menu = true)
        => new(id, name, new EditorChord(key, modifiers), menu);

    private static readonly Dictionary<string, EditorShortcut> ById = Commands.ToDictionary(command => command.Id, StringComparer.Ordinal);
    private static readonly Dictionary<EditorChord, EditorShortcut> ByDefault = BuiltIn
        .Where(c => c.Default.HasValue && c.Scope != ShortcutScope.Timeline)
        .ToDictionary(c => c.Default.Value);
    private static readonly HashSet<EditorChord> Fixed = new()
    {
        new(Key.F1, KeyModifiers.None), new(Key.F4, KeyModifiers.None), new(Key.F6, KeyModifiers.None),
        new(Key.Delete, CtrlShift), new(Key.F, CtrlShift), new(Key.F, Ctrl),
        new(Key.H, Ctrl), new(Key.J, Ctrl), new(Key.K, Ctrl),
    };

    internal static EditorChord? Effective(EditorShortcut command, IReadOnlyDictionary<string, EditorChord?> overrides)
    {
        if (overrides.TryGetValue(command.Id, out var chord)) return chord;
        // These keys were free in earlier versions. Existing preferences take
        // precedence, including profiles opened in the shortcut editor.
        if ((command.YieldToOverride || command.Id is "quick-eraser" or "transparent-ink" or "tool-wheel") &&
            command.Default != null && overrides.Any(row => row.Value == command.Default &&
                ById.TryGetValue(row.Key, out var owner) && command.Overlaps(owner))) return null;
        return command.Default;
    }

    internal static bool TryStage(Dictionary<string, EditorChord?> staged, EditorShortcut command, EditorChord? chord, out string error)
    {
        var trial = new Dictionary<string, EditorChord?>(staged, StringComparer.Ordinal);
        if (chord == command.Default) trial.Remove(command.Id);
        else trial[command.Id] = chord;
        // A conflict must name the *other* command even if it appears later in the list.
        if (chord is EditorChord key &&
            Commands.FirstOrDefault(c => c.Id != command.Id && command.Overlaps(c) && Effective(c, trial) == key) is EditorShortcut owner)
        {
            error = $"{key} is already assigned to {owner.Label}. Unassign it there first.";
            return false;
        }
        if (!Validate(trial, out error)) return false;
        if (chord == command.Default) staged.Remove(command.Id);
        else staged[command.Id] = chord;
        return true;
    }

    internal static bool Validate(IReadOnlyDictionary<string, EditorChord?> bindings, out string error)
    {
        foreach (var row in bindings)
        {
            if (!ById.TryGetValue(row.Key, out var command))
            {
                error = "The shortcut file contains an unknown command.";
                return false;
            }
            if (row.Value is EditorChord chord && chord != command.Default && !Assignable(chord))
            {
                error = $"{chord} is reserved. Use a letter, Ctrl or Ctrl+Shift with a letter or digit, or an available F-key.";
                return false;
            }
        }

        var used = new Dictionary<(ShortcutScope, EditorChord), string>();
        foreach (var command in Commands)
        {
            if (Effective(command, bindings) is not EditorChord chord) continue;
            foreach (var scope in new[] { ShortcutScope.Editor, ShortcutScope.Timeline })
            {
                if ((command.Scope & scope) == 0) continue;
                if (used.TryGetValue((scope, chord), out string other))
                {
                    error = $"{chord} is already assigned to {other}.";
                    return false;
                }
                used[(scope, chord)] = command.Label;
            }
        }
        error = null;
        return true;
    }

    private static bool Assignable(EditorChord chord)
    {
        if (!Enum.IsDefined(chord.Key) || Fixed.Contains(chord)) return false;
        bool letter = chord.Key is >= Key.A and <= Key.Z;
        bool digit = chord.Key is >= Key.D0 and <= Key.D9;
        bool function = chord.Key is >= Key.F2 and <= Key.F12;
        // Do not intercept mnemonic/AltGr/OS accelerators, typing modifiers, or draft navigation.
        if (chord.Modifiers == KeyModifiers.None) return letter || function;
        if (chord.Modifiers == KeyModifiers.Shift) return function;
        if (chord.Modifiers is not (Ctrl or CtrlShift)) return false;
        // Ctrl+Shift aliases supported by the legacy app are left alone unless their base
        // command is reassigned; they are not offered as separate editable accelerators.
        return (letter || digit || function) &&
            (ByDefault.ContainsKey(chord) || LegacyCommand(chord) == null);
    }

    internal static string LegacyCommand(EditorChord chord)
    {
        if (ByDefault.TryGetValue(chord, out var exact)) return exact.Id;
        if (chord == new EditorChord(Key.Z, CtrlShift)) return "redo";
        // Some WinForms-era keyboard actions intentionally accepted extra modifiers.
        if (chord.Modifiers.HasFlag(Ctrl))
        {
            switch (chord.Key)
            {
                case Key.Z: return "undo";
                case Key.Y: return "redo";
                case Key.N: return "new";
                case Key.O: return "open";
                case Key.W: return "close";
                case Key.A: return "select-all";
                case Key.D: return "deselect";
                case Key.X: return "cut";
                case Key.C: return chord.Modifiers.HasFlag(KeyModifiers.Shift) ? "copy-merged" : "copy";
                case Key.V: return chord.Modifiers.HasFlag(KeyModifiers.Alt) ? "paste-image" :
                    chord.Modifiers.HasFlag(KeyModifiers.Shift) ? "paste-layer" : "paste";
                case Key.S: return chord.Modifiers.HasFlag(KeyModifiers.Shift) ? "save-as" : "save";
                case Key.OemPlus: return "zoom-in";
                case Key.OemMinus: return "zoom-out";
            }
        }
        else if (ByDefault.TryGetValue(new EditorChord(chord.Key, KeyModifiers.None), out var bare) && !bare.YieldToOverride)
            return bare.Id;
        return null;
    }
}

internal static class EditorShortcutStore
{
    private const int MaxBytes = 16 * 1024;
    private sealed record Data(int Version, Dictionary<string, EditorChord?> Bindings);

    internal static Dictionary<string, EditorChord?> Read(string path)
    {
        try
        {
            if (path == null || !File.Exists(path)) return new(StringComparer.Ordinal);
            using var input = File.OpenRead(path);
            var bytes = new byte[MaxBytes + 1];
            int length = input.ReadAtLeast(bytes, bytes.Length, false);
            if (length > MaxBytes) return new(StringComparer.Ordinal);
            var data = JsonSerializer.Deserialize<Data>(bytes.AsSpan(0, length));
            if (data?.Version != 1 || data.Bindings == null || !EditorShortcuts.Validate(data.Bindings, out _))
                return new(StringComparer.Ordinal);
            return new(data.Bindings, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return new(StringComparer.Ordinal);
        }
    }

    internal static void Write(string path, Dictionary<string, EditorChord?> bindings)
    {
        if (path == null) throw new IOException("The GMPDT configuration directory is unavailable.");
        if (!EditorShortcuts.Validate(bindings, out string error)) throw new ArgumentException(error, nameof(bindings));
        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, ".shortcuts-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(file, new Data(1, bindings));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
