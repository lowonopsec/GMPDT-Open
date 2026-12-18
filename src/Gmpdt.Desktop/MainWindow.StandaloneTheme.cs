// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Fonts;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PaintClone;

internal sealed record StandaloneThemeOptions(string Variant, double Decoration, bool ReducedMotion,
    bool AudioEnabled, double AudioVolume);

public sealed partial class MainWindow
{
    private const int MaxInstalledPackageBytes = 16 * 1024 * 1024;
    private const string PackageSelectionFile = "active.json";
    private EditorThemePackage _standaloneTheme;
    private string standaloneThemeStorage;
    private StandaloneChrome standaloneChrome;
    private static readonly ConditionalWeakTable<EditorThemePalette, StandaloneChrome> StandaloneChromeByPalette = new();
    private static readonly FilePickerFileType StandaloneThemeFileType = new("GMPDT standalone theme (*.gmpdt-theme)")
    { Patterns = new[] { "*.gmpdt-theme" } };

    internal StandaloneThemeOptions CurrentStandaloneThemeOptions { get; private set; }
    internal string CurrentStandaloneThemeId => _standaloneTheme?.Id;

    private static string StandaloneThemeRoot =>
        EditorThemePreferences.StartupPath is { } path ? Path.Combine(Path.GetDirectoryName(path)!, "standalone-themes") : null;

    private static string PackageKey(string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant();

    private static byte[] ReadThemePackageBytes(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > MaxInstalledPackageBytes)
            throw new InvalidDataException("Standalone theme package exceeds the file size limit.");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static void WriteThemeFile(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, ".theme-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    private static T ReadThemeJson<T>(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 4096) return default;
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (Exception e) when (EditorThemePreferences.IsFileError(e)) { return default; }
    }

    private static StandaloneThemeOptions NormalizeThemeOptions(EditorThemePackage package, StandaloneThemeOptions value)
    {
        var defaults = package.Settings;
        return new(
            value?.Variant is { } id && package.Variants.ContainsKey(id) ? id : package.DefaultVariant,
            double.IsFinite(value?.Decoration ?? double.NaN) ? Math.Clamp(value.Decoration, 0, 1) : defaults.Decoration,
            value?.ReducedMotion ?? defaults.ReducedMotion,
            value?.AudioEnabled ?? defaults.AudioEnabled,
            double.IsFinite(value?.AudioVolume ?? double.NaN) ? Math.Clamp(value.AudioVolume, 0, 1) : defaults.AudioVolume);
    }

    internal bool InstallStandaloneTheme(string path, string storageRoot = null)
    {
        var bytes = ReadThemePackageBytes(path);
        using var input = new MemoryStream(bytes, writable: false);
        var package = EditorThemePackage.Read(input);
        var root = storageRoot ?? StandaloneThemeRoot ?? throw new IOException("No local settings folder is available.");
        var key = PackageKey(package.Id);
        var options = NormalizeThemeOptions(package, ReadThemeJson<StandaloneThemeOptions>(Path.Combine(root, key + ".json")));
        using var candidate = PrepareStandaloneTheme(package, options);
        // Only verified package bytes can be installed. Changing the selected ID is last.
        WriteThemeFile(Path.Combine(root, key + ".gmpdt-theme"), bytes);
        WriteThemeFile(Path.Combine(root, PackageSelectionFile), JsonSerializer.SerializeToUtf8Bytes(key));
        ActivateStandaloneTheme(package, root, options, candidate);
        return true;
    }

    internal bool RestoreStandaloneTheme(string storageRoot)
    {
        if (storageRoot == null) return false;
        var key = ReadThemeJson<string>(Path.Combine(storageRoot, PackageSelectionFile));
        if (key == null || key.Length != 64 || key.Any(c => !Uri.IsHexDigit(c))) return false;
        try
        {
            using var bytes = new MemoryStream(ReadThemePackageBytes(Path.Combine(storageRoot, key + ".gmpdt-theme")));
            var package = EditorThemePackage.Read(bytes);
            if (PackageKey(package.Id) != key) return false;
            var options = NormalizeThemeOptions(package, ReadThemeJson<StandaloneThemeOptions>(Path.Combine(storageRoot, key + ".json")));
            using var candidate = PrepareStandaloneTheme(package, options);
            ActivateStandaloneTheme(package, storageRoot, options, candidate);
            return true;
        }
        catch (Exception e) when (EditorThemePreferences.IsFileError(e)) { return false; }
    }

    internal bool ApplyStandaloneThemeOptions(StandaloneThemeOptions options)
    {
        if (_standaloneTheme == null || options?.Variant == null || !_standaloneTheme.Variants.ContainsKey(options.Variant)) return false;
        options = NormalizeThemeOptions(_standaloneTheme, options);
        if (options == CurrentStandaloneThemeOptions) return true;
        using var candidate = PrepareStandaloneTheme(_standaloneTheme, options);
        WriteThemeFile(Path.Combine(standaloneThemeStorage, PackageKey(_standaloneTheme.Id) + ".json"),
            JsonSerializer.SerializeToUtf8Bytes(options));
        ActivateStandaloneTheme(_standaloneTheme, standaloneThemeStorage, options, candidate);
        return true;
    }

    internal void DeactivateStandaloneTheme()
    {
        if (standaloneThemeStorage is { } root) File.Delete(Path.Combine(root, PackageSelectionFile));
        ApplyEditorTheme(EditorThemePreferences.LoadStartup());
    }

    internal void UninstallActiveStandaloneTheme()
    {
        if (_standaloneTheme == null || standaloneThemeStorage == null) return;
        var owned = Path.Combine(standaloneThemeStorage, PackageKey(_standaloneTheme.Id) + ".gmpdt-theme");
        DeactivateStandaloneTheme();
        File.Delete(owned);
    }

    private void ClearStandaloneTheme()
    {
        if (_standaloneTheme == null) return;
        _standaloneTheme = null;
        standaloneThemeStorage = null;
        CurrentStandaloneThemeOptions = null;
        ConfigureStandaloneThemeAudio(null, true, 1);
        RefreshStandaloneThemeSettingsVisibility();
        var old = standaloneChrome;
        standaloneChrome = null;
        if (old != null) Dispatcher.UIThread.Post(old.Dispose, DispatcherPriority.Background);
    }

    private sealed class PreparedStandaloneTheme(EditorThemePalette palette, StandaloneChrome chrome,
        IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> sounds) : IDisposable
    {
        internal EditorThemePalette Palette { get; } = palette;
        private StandaloneChrome owned = chrome;
        internal IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> Sounds { get; } = sounds;
        internal StandaloneChrome TakeChrome() { var value = owned; owned = null; return value; }
        public void Dispose() => TakeChrome()?.Dispose();
    }

    private static PreparedStandaloneTheme PrepareStandaloneTheme(EditorThemePackage package, StandaloneThemeOptions options)
    {
        var variant = package.Variants[options.Variant];
        var skin = variant.Palette.Skin ?? new EditorThemeSkin(Controls: new());
        skin = skin with { Geometry = variant.Chrome.Controls, TransitionMs = options.ReducedMotion ? 0 : skin.TransitionMs };
        var palette = new EditorThemePalette(EditorThemePalette.Roles.Select(role => variant.Palette[role]), skin);
        var sounds = new Dictionary<EditorThemeSoundEvent, EditorThemeAudioClip>();
        foreach (var (name, sound) in package.Audio)
        {
            if (EditorThemeAudioClip.TryParseEvent(name, out var evt) &&
                package.TryGetAsset(sound.Asset, out var asset))
                sounds[evt] = EditorThemeAudioClip.FromWave(asset.Bytes.Span, sound.CooldownMs);
        }
        return new(palette, new StandaloneChrome(package, variant.Chrome, options.Decoration, options.Variant), sounds);
    }

    private void ActivateStandaloneTheme(EditorThemePackage package, string root,
        StandaloneThemeOptions options, PreparedStandaloneTheme candidate)
    {
        var previous = standaloneChrome;
        standaloneChrome = candidate.TakeChrome();
        StandaloneChromeByPalette.Add(candidate.Palette, standaloneChrome);
        _standaloneTheme = package;
        standaloneThemeStorage = root;
        CurrentStandaloneThemeOptions = options;
        ApplyEditorAppearance(candidate.Palette);
        ConfigureStandaloneThemeAudio(candidate.Sounds, options.AudioEnabled, options.AudioVolume);
        RefreshStandaloneThemeSettingsVisibility();
        if (previous != null) Dispatcher.UIThread.Post(previous.Dispose, DispatcherPriority.Background);
    }

    private async Task PickStandaloneThemeAsync(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Install Standalone Theme", AllowMultiple = false, FileTypeFilter = new[] { StandaloneThemeFileType },
        });
        if (files.Count == 0) return;
        using var file = files[0];
        if (windowClosed || !owner.IsVisible) return;
        try { InstallStandaloneTheme(file.TryGetLocalPath() ?? throw new IOException("Choose a local theme package.")); }
        catch (Exception error) when (EditorThemePreferences.IsFileError(error))
        {
            ReportThemeAudioError(owner);
            await Dialogs.Info(owner, "Could not install standalone theme", error.Message);
        }
    }

    private sealed class StandaloneChrome : IDisposable
    {
        private Bitmap surface;
        private Bitmap ornament;
        private Bitmap menuFrame;
        private Bitmap menuCrest;
        private readonly Dictionary<string, Bitmap> sceneBitmaps = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IBrush> sceneArt = new(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string, IBrush> SceneArt => sceneArt;
        internal string PeriodVariant { get; }
        internal string GalleryLayout { get; }
        internal EditorThemeWorkspaceLayout WorkspaceLayout { get; }
        private readonly Dictionary<string, ThemeFontLease> fontLeases = new(StringComparer.Ordinal);
        internal IBrush Surface { get; }
        internal IBrush Ornament { get; }
        internal IBrush ToolbarDecoration { get; }
        internal IBrush MenuFrame { get; }
        internal IBrush MenuCrest { get; }
        internal FontFamily Heading { get; }
        internal FontFamily Body { get; }
        internal FontFamily Prose { get; }

        internal StandaloneChrome(EditorThemePackage package, EditorThemeChrome chrome, double opacity, string variant)
        {
            PeriodVariant = chrome.Layout == EditorThemePackage.PeriodLayout ? variant : null;
            GalleryLayout = chrome.GalleryLayout;
            WorkspaceLayout = chrome.WorkspaceLayout;
            try
            {
                surface = Decode(chrome.Surface);
                ornament = Decode(chrome.Ornament);
                menuFrame = Decode(chrome.MenuFrame);
                menuCrest = Decode(chrome.MenuCrest);
                if (opacity > 0 && chrome.Scenes != null)
                    foreach (var (role, asset) in chrome.Scenes)
                    {
                        if (!sceneBitmaps.TryGetValue(asset, out var scene))
                            sceneBitmaps[asset] = scene = Decode(asset);
                        if (scene != null)
                            sceneArt[role] = new ImageBrush(scene) { Stretch = Stretch.UniformToFill, Opacity = opacity };
                    }
                if (menuFrame != null) MenuFrame = new ImageBrush(menuFrame)
                    { Stretch = Stretch.Fill, Opacity = opacity };
                if (menuCrest != null) MenuCrest = new ImageBrush(menuCrest)
                    { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Right, Opacity = opacity };
                if (surface != null) Surface = new ImageBrush(surface) { Stretch = Stretch.UniformToFill, Opacity = opacity };
                if (ornament != null) Ornament = new ImageBrush(ornament)
                {
                    Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Top,
                    Opacity = opacity,
                };
                if (ornament != null) ToolbarDecoration = new ImageBrush(ornament)
                {
                    Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Top,
                    Opacity = opacity * .78,
                };
                Heading = LoadFont(chrome.HeadingFont);
                Body = LoadFont(chrome.BodyFont);
                Prose = LoadFont(chrome.ProseFont);

                FontFamily LoadFont(string id)
                {
                    if (id == null || !package.TryGetAsset(id, out var asset)) return null;
                    if (!fontLeases.TryGetValue(id, out var lease))
                        fontLeases.Add(id, lease = ThemeFontLease.Acquire(asset));
                    return lease.Family;
                }
            }
            catch { Dispose(); throw; }
            Bitmap Decode(string key)
            {
                if (key == null || !package.TryGetAsset(key, out var asset)) return null;
                using var stream = asset.OpenRead();
                try { return new Bitmap(stream); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException)
                { throw new InvalidDataException("A standalone theme texture could not be decoded.", e); }
            }
        }

        public void Dispose()
        {
            surface?.Dispose(); surface = null;
            ornament?.Dispose(); ornament = null;
            menuFrame?.Dispose(); menuFrame = null;
            menuCrest?.Dispose(); menuCrest = null;
            foreach (var bitmap in sceneBitmaps.Values) bitmap?.Dispose();
            sceneArt.Clear();
            sceneBitmaps.Clear();
            foreach (var lease in fontLeases.Values) lease.Release();
            fontLeases.Clear();
        }
    }

    // Variant and option changes prepare the new chrome before retiring the old one.
    // An asset shared by two variants must keep the same Avalonia font URI and
    // typeface through that handoff; otherwise presentation can shape detached text
    // against a just-unregistered collection. Separate collections also let two
    // authors use different fonts that happen to declare the same family name.
    private sealed class ThemeFontLease
    {
        private static readonly ConditionalWeakTable<EditorThemeAsset, ThemeFontLease> Active = new();
        private readonly EditorThemeAsset asset;
        private readonly ThemeFontCollection collection;
        private readonly FontManager manager;
        private int clients;
        internal FontFamily Family { get; }

        private ThemeFontLease(EditorThemeAsset asset)
        {
            this.asset = asset;
            manager = FontManager.Current;
            collection = new ThemeFontCollection();
            try
            {
                using var stream = asset.OpenRead();
                if (!collection.TryAddGlyphTypeface(stream, out var face) || face == null)
                    throw new InvalidDataException("A standalone theme font could not be opened.");
                var name = face.FamilyName;
                if (string.IsNullOrWhiteSpace(name) || name.Any(c => char.IsControl(c) || c is '#' or ','))
                    throw new InvalidDataException("A standalone theme font has an invalid family name.");
                Family = new FontFamily(collection.Key + "#" + name);
                manager.AddFontCollection(collection);
            }
            catch
            {
                (collection as IDisposable)?.Dispose();
                throw;
            }
        }

        internal static ThemeFontLease Acquire(EditorThemeAsset asset)
        {
            var lease = Active.GetValue(asset, key => new ThemeFontLease(key));
            lease.clients++;
            return lease;
        }

        internal void Release()
        {
            if (--clients != 0) return;
            // Let already-retained compositor nodes finish before unregistering a
            // truly inactive asset. A same-asset reactivation cancels retirement.
            Dispatcher.UIThread.Post(() =>
            {
                if (clients != 0 || !Active.TryGetValue(asset, out var registered) ||
                    !ReferenceEquals(registered, this)) return;
                Active.Remove(asset);
                manager.RemoveFontCollection(collection.Key);
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    private sealed class ThemeFontCollection : FontCollectionBase
    {
        public override Uri Key { get; } = new("fonts:GmpdtStandalone-" + Guid.NewGuid().ToString("N"));
    }
}
