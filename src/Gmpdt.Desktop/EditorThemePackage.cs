// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaintClone;

internal sealed record EditorThemeChrome(string Surface = null, string Ornament = null,
    string HeadingFont = null, string BodyFont = null, string ProseFont = null,
    EditorSkinControlGeometry Controls = null, string MenuFrame = null, string MenuCrest = null,
    string Layout = null, Dictionary<string, string> Scenes = null, string GalleryLayout = null,
    EditorThemeWorkspaceLayout WorkspaceLayout = null);

// Bounded placement of native workspace controls. Package data never supplies
// visual trees, command bindings, input handlers, or persistent panel settings.
internal sealed record EditorThemeWorkspaceLayout(
    [property: JsonRequired] int LeftWidth,
    [property: JsonRequired] int RightWidth,
    [property: JsonRequired] int Gap,
    [property: JsonRequired] int Padding,
    [property: JsonRequired] string[] Left,
    [property: JsonRequired] string[] Right,
    [property: JsonRequired] string BrushControls,
    [property: JsonRequired] string Navigation,
    string ColorPicker = null);

internal sealed record EditorThemeVariant(string Name, EditorThemePalette Palette, EditorThemeChrome Chrome)
{
    internal EditorSkinControlGeometry Controls => Chrome.Controls;
}

internal sealed record EditorThemePackageSettings(double Decoration = 1, bool ReducedMotion = false,
    bool AudioEnabled = true, double AudioVolume = .7);

internal sealed record EditorThemeSound(string Asset, int CooldownMs = 150);

/// <summary>A validated data-only standalone theme. The archive is not extracted.</summary>
internal sealed partial class EditorThemePackage
{
    private const int MaxArchiveBytes = 16 * 1024 * 1024;
    private const int MaxExpandedBytes = 16 * 1024 * 1024;
    private const int MaxManifestBytes = 512 * 1024;
    private const int MaxAssets = 32;
    private const int MaxVariants = 12;
    private const int MaxPackagePixels = 6 * 1024 * 1024;
    private const int MaxSounds = 5;

    internal const string PeriodLayout = "period-scene";

    private static readonly HashSet<string> PeriodSceneRoles = new(StringComparer.Ordinal)
    {
        "workspace", "settings", "effects", "dialog", "gallery", "title",
        "settings-title", "settings-apply", "settings-exit"
    };

    private static readonly HashSet<string> SoundEvents = new(StringComparer.Ordinal)
    {
        "navigation", "confirmation", "cancellation", "dialogTransition", "error"
    };

    private sealed record Manifest(int Version, string Id, string Name, string DefaultVariant,
        Dictionary<string, string> Assets, Dictionary<string, VariantSpec> Variants,
        EditorThemePackageSettings Settings = null, Dictionary<string, EditorThemeSound> Audio = null);
    private sealed record VariantSpec(JsonElement Theme, EditorThemeChrome Chrome = null, string Name = null);

    private readonly IReadOnlyDictionary<string, EditorThemeAsset> assets;
    internal string Id { get; }
    internal string Name { get; }
    internal string DefaultVariant { get; }
    internal IReadOnlyDictionary<string, EditorThemeVariant> Variants { get; }
    internal EditorThemePackageSettings Settings { get; }
    internal IReadOnlyDictionary<string, EditorThemeSound> Audio { get; }

    private EditorThemePackage(Manifest manifest, Dictionary<string, EditorThemeAsset> assets,
        Dictionary<string, EditorThemeVariant> variants)
    {
        Id = manifest.Id;
        Name = manifest.Name;
        DefaultVariant = manifest.DefaultVariant;
        Settings = manifest.Settings ?? new();
        Audio = new ReadOnlyDictionary<string, EditorThemeSound>(manifest.Audio ?? new(StringComparer.Ordinal));
        Variants = new ReadOnlyDictionary<string, EditorThemeVariant>(variants);
        this.assets = new ReadOnlyDictionary<string, EditorThemeAsset>(assets);
    }

    internal bool TryGetAsset(string id, out EditorThemeAsset asset)
    {
        asset = null;
        return id != null && assets.TryGetValue(id, out asset);
    }

    internal static EditorThemePackage Read(string path)
    {
        using var source = File.OpenRead(path);
        return Read(source);
    }

    /// <summary>Read from the start of a bounded seekable stream, leaving it open.</summary>
    internal static EditorThemePackage Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek || source.Position != 0 || source.Length is < 22 or > MaxArchiveBytes)
            throw new InvalidDataException("Theme package must be a ZIP archive no larger than 16 MiB.");

        try
        {
            CheckArchiveEnvelope(source);
            using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count is < 1 or > MaxAssets + 1)
                throw new InvalidDataException("A theme package contains too many files.");
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            var insensitivePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var item in zip.Entries)
            {
                var name = item.FullName;
                if ((name != "manifest.json" && !IsAssetPath(name)) || !insensitivePaths.Add(name) ||
                    ((uint)item.ExternalAttributes >> 16 & 0xF000) is 0xA000 or 0x4000)
                    throw new InvalidDataException("Theme package contains an invalid or duplicate path.");
                long maximum = name == "manifest.json" ? MaxManifestBytes : AssetLimit(AssetKind(name));
                if (item.Length < 1 || item.Length > maximum || (total += item.Length) > MaxExpandedBytes)
                    throw new InvalidDataException("Theme package exceeds its file or expanded data limit.");
                files.Add(name, item);
            }
            if (!files.Remove("manifest.json", out var manifestEntry))
                throw new InvalidDataException("Theme package needs a manifest.json file.");
            using var document = JsonDocument.Parse(ReadEntry(manifestEntry), new JsonDocumentOptions { MaxDepth = 16 });
            // The v3 typed manifest can use slot arrays. Embedded v2 skins
            // are independently checked with their original no-array rules.
            EditorThemeSkin.CheckUniqueProperties(document.RootElement, allowArrays: true);
            var manifest = document.RootElement.Deserialize<Manifest>(EditorThemeSkin.JsonOptions);
            ValidateManifest(manifest);

            var assets = new Dictionary<string, EditorThemeAsset>(StringComparer.Ordinal);
            uint pixelCount = 0;
            int sounds = 0;
            foreach (var (id, path) in manifest.Assets)
            {
                if (!IsId(id) || path == null || !files.Remove(path, out var entry))
                    throw new InvalidDataException("Theme assets must have unique IDs and indexed package files.");
                var kind = AssetKind(path);
                byte[] bytes = ReadEntry(entry);
                switch (kind)
                {
                    case EditorThemeAssetKind.Png:
                        pixelCount += ValidatePng(bytes);
                        if (pixelCount > MaxPackagePixels)
                            throw new InvalidDataException("Theme image pixel budget exceeded.");
                        break;
                    case EditorThemeAssetKind.Wav:
                        if (++sounds > MaxSounds)
                            throw new InvalidDataException("A theme can contain at most five sound assets.");
                        ValidateWav(bytes);
                        break;
                    case EditorThemeAssetKind.Font:
                        ValidateFont(bytes);
                        break;
                    case EditorThemeAssetKind.Text:
                        ValidateText(bytes);
                        break;
                }
                assets.Add(id, new EditorThemeAsset(kind, path, bytes));
            }
            if (files.Count != 0)
                throw new InvalidDataException("All package assets must be indexed in the manifest.");

            void ExpectKind(string id, EditorThemeAssetKind expected, bool required = false)
            {
                if (id == null && !required) return;
                if (id == null || !assets.TryGetValue(id, out var asset) || asset.Kind != expected)
                    throw new InvalidDataException($"Theme reference needs an indexed {expected} asset.");
            }

            var variants = new Dictionary<string, EditorThemeVariant>(StringComparer.Ordinal);
            foreach (var (id, spec) in manifest.Variants)
            {
                if (!IsId(id) || spec == null || spec.Name != null && !IsLabel(spec.Name))
                    throw new InvalidDataException("Invalid theme variant ID or name.");
                var palette = EditorThemePalette.ReadPackageVariant(spec.Theme);
                var chrome = spec.Chrome ?? new();
                ExpectKind(chrome.Surface, EditorThemeAssetKind.Png);
                ExpectKind(chrome.Ornament, EditorThemeAssetKind.Png);
                ExpectKind(chrome.MenuFrame, EditorThemeAssetKind.Png);
                ExpectKind(chrome.MenuCrest, EditorThemeAssetKind.Png);
                ExpectKind(chrome.HeadingFont, EditorThemeAssetKind.Font);
                ExpectKind(chrome.BodyFont, EditorThemeAssetKind.Font);
                ExpectKind(chrome.ProseFont, EditorThemeAssetKind.Font);
                if (chrome.Layout is not (null or PeriodLayout) ||
                    (chrome.Scenes != null && chrome.Layout != PeriodLayout))
                    throw new InvalidDataException("Unknown theme layout or scene roles without a period layout.");
                if (chrome.GalleryLayout is not (null or "pearl" or "index" or "contact-sheet") ||
                    (chrome.GalleryLayout != null && chrome.Layout != PeriodLayout))
                    throw new InvalidDataException("Unknown gallery layout or gallery layout without a period layout.");
                ValidateWorkspaceLayout(chrome);
                if (chrome.Scenes != null)
                    foreach (var (role, assetId) in chrome.Scenes)
                    {
                        if (!PeriodSceneRoles.Contains(role))
                            throw new InvalidDataException("Unknown period theme scene role.");
                        ExpectKind(assetId, EditorThemeAssetKind.Png, required: true);
                    }
                if (chrome.Controls is { } geometry &&
                    (geometry.SliderThumb is not ("default" or "pointed") ||
                     geometry.Buttons is not ("default" or "text") ||
                     geometry.Tabs is not ("default" or "underline") ||
                     geometry.CheckMarks is not ("default" or "geometric") ||
                     geometry.Menus is not ("default" or "ruled" or "engraved" or "specimen" or "vascular")))
                    throw new InvalidDataException("Unknown native control geometry token.");
                variants.Add(id, new(spec.Name ?? id, palette, chrome));
            }

            if (manifest.Audio != null)
                foreach (var (name, sound) in manifest.Audio)
                {
                    if (!SoundEvents.Contains(name) || sound == null || sound.CooldownMs is < 0 or > 5000)
                        throw new InvalidDataException("Unknown theme sound event or invalid cooldown.");
                    ExpectKind(sound.Asset, EditorThemeAssetKind.Wav, required: true);
                }

            return new EditorThemePackage(manifest, assets, variants);
        }
        catch (Exception error) when (error is JsonException or EndOfStreamException or NotSupportedException)
        {
            throw new InvalidDataException("Could not read the theme package.", error);
        }
    }

    private static bool IsId(string value) => value is { Length: >= 1 and <= 64 } &&
        value[0] is >= 'a' and <= 'z' && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool IsLabel(string value) => value is { Length: >= 1 and <= 100 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    private static bool IsAssetPath(string path)
    {
        if (!path.StartsWith("assets/", StringComparison.Ordinal) || path.Length > 111) return false;
        var filename = path.AsSpan(7);
        var dot = filename.LastIndexOf('.');
        if (dot < 1) return false;
        foreach (char c in filename[..dot])
            if (c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_'))
                return false;
        return filename[dot..].ToString().ToLowerInvariant() is ".png" or ".wav" or ".ttf" or ".otf" or ".txt";
    }

    private static void ValidateWorkspaceLayout(EditorThemeChrome chrome)
    {
        if (chrome.WorkspaceLayout is not { } workspace) return;
        if (chrome.Layout != PeriodLayout)
            throw new InvalidDataException("A workspace layout requires the period-scene layout.");
        if (workspace.LeftWidth is < 96 or > 320 || workspace.RightWidth is < 112 or > 360 ||
            workspace.Gap is < 0 or > 32 || workspace.Padding is < 0 or > 48 ||
            workspace.LeftWidth + workspace.RightWidth + 2 * (workspace.Gap + workspace.Padding) > 680)
            throw new InvalidDataException("Period workspace widths, gap, or padding exceed their layout bounds.");
        if (workspace.Left is not { Length: 2 } left ||
            !left.Contains("tools", StringComparer.Ordinal) || !left.Contains("brushes", StringComparer.Ordinal) ||
            workspace.Right is not { Length: 3 } right ||
            !right.Contains("layers", StringComparer.Ordinal) || !right.Contains("history", StringComparer.Ordinal) ||
            !right.Contains("colors", StringComparer.Ordinal))
            throw new InvalidDataException("The left period rail needs Tools and Brushes; the right needs Layers, History, and Colors, each exactly once.");
        if (workspace.BrushControls is not ("top" or "under-canvas") ||
            workspace.Navigation is not ("status-bar" or "under-canvas"))
            throw new InvalidDataException("Unknown placement for period workspace brush controls or navigation.");
        if (workspace.ColorPicker is not (null or "ring" or "hue-strip"))
            throw new InvalidDataException("Unknown period workspace color picker style.");
    }

    private static void ValidateManifest(Manifest manifest)
    {
        if (manifest == null || manifest.Version != 3 || !IsId(manifest.Id) || !IsLabel(manifest.Name) ||
            !IsId(manifest.DefaultVariant) || manifest.Variants is not { Count: >= 1 and <= MaxVariants } ||
            !manifest.Variants.ContainsKey(manifest.DefaultVariant) || manifest.Assets is not { Count: <= MaxAssets })
            throw new InvalidDataException("Invalid version, name, default variant, or asset index in theme manifest.");
        if (manifest.Settings is { } settings &&
            (!double.IsFinite(settings.Decoration) || settings.Decoration is < 0 or > 1 ||
             !double.IsFinite(settings.AudioVolume) || settings.AudioVolume is < 0 or > 1))
            throw new InvalidDataException("Theme decoration and volume must be between 0 and 1.");
    }

    // Bound the directory before ZipArchive constructs its per-entry metadata.
    // ZIP64 and multi-part archives are unnecessary at the package size limit.
    private static void CheckArchiveEnvelope(Stream source)
    {
        int tailLength = (int)Math.Min(source.Length, 65535 + 22);
        Span<byte> signature = stackalloc byte[4];
        source.ReadExactly(signature);
        if (BinaryPrimitives.ReadUInt32LittleEndian(signature) != 0x04034B50)
            throw new InvalidDataException("Expected a regular theme ZIP archive.");
        var tail = new byte[tailLength];
        source.Position = source.Length - tailLength;
        source.ReadExactly(tail);
        source.Position = 0;
        for (int index = tailLength - 22; index >= 0; index--)
        {
            var record = tail.AsSpan(index);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x06054B50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(record[20..]) != record.Length - 22) continue;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record[4..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(record[8..]) != count ||
                count is < 1 or > MaxAssets + 1 || size is < 46 or > 64 * 1024 ||
                (long)offset + size != source.Length - tailLength + index)
                break;
            return;
        }
        throw new InvalidDataException("Theme ZIP has a missing, oversized, or unsupported central directory.");
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var input = entry.Open();
        var bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("Theme ZIP entry size does not match its declaration.");
        return bytes;
    }
}
