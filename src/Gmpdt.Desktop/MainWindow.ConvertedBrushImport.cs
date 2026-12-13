// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const string BrushConverterPage = "https://github.com/VarunVF/brush_converter";
    private bool convertedBrushHintSeen;
    private bool convertedBrushPickerOpen;

    private void AddConvertedBrushActions(ContextMenu menu)
    {
        string marker = StudioProfileStore.ResolveDirectory() is { } root
            ? Path.Combine(root, "brush-converter-hint.txt") : null;
        if (!convertedBrushHintSeen && !File.Exists(marker))
        {
            menu.Items.Add(new MenuItem
            {
                Header = "Moving from another drawing app? Bring your brushes.",
                IsEnabled = false
            });
            menu.Opened += (_, _) =>
            {
                convertedBrushHintSeen = true;
                if (marker == null) return;
                try { UpdateStartupPreference.Save(marker, true); }
                catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error)) { }
            };
        }
        menu.Items.Add(CatalogAction("Import converted brushes…", PickConvertedBrushesAsync));
        menu.Items.Add(CatalogAction("How to convert brushes…", ShowBrushConverterHelpAsync));
        menu.Items.Add(new Separator());
    }

    private async Task ShowBrushConverterHelpAsync()
    {
        var open = UpdateButton("Open converter project");
        var close = UpdateButton("Close", cancel: true);
        var dialog = UpdateDialog("Convert brushes",
            UpdateText("Use VarunVF’s brush_converter separately. Choose your source app and Load As JSON; keep its exported PNGs next to that JSON. Then use Brush library → Import converted brushes."),
            UpdateText("This brings over bitmap tips and basic settings, not every original brush behavior. For sampled Photoshop ABR tips, you can also use GMPDT’s regular Import button. The converter does not support ibisPaint."),
            UpdateButtonRow(open, close));
        close.Click += (_, _) => dialog.Close();
        open.Click += async (_, _) =>
        {
            try { using var browser = Process.Start(new ProcessStartInfo(BrushConverterPage) { UseShellExecute = true }); }
            catch (Exception error) when (IsExpectedUpdateFailure(error))
            { await Dialogs.Info(dialog, "Open converter project", BrushConverterPage); }
        };
        await dialog.ShowDialog(this);
    }

    private async Task PickConvertedBrushesAsync()
    {
        if (convertedBrushPickerOpen) return;
        convertedBrushPickerOpen = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import brush_converter JSON",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Converted brush JSON") { Patterns = new[] { "*.json" } } }
            });
            if (files.Count == 0 || windowClosed) return;
            using var file = files[0];
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose the exported brush JSON on this computer.");
            var store = RequireBrushLibrary();
            var batch = await Task.Run(() => SaveConvertedBrushes(path, store));
            if (windowClosed) return;
            foreach (var brush in batch.Brushes) RememberCustomBrush(brush);
            SelectCustomBrushPreset(batch.Brushes[0]);
            RefreshBrushCatalog(showCustom: true);
            string skipped = batch.Skipped == 0 ? "" : $" Skipped {batch.Skipped} non-bitmap record(s).";
            await Dialogs.Info(this, "Converted brushes imported",
                $"Added {batch.Brushes.Count} brush(es) to Custom. Bitmap tips and basic settings were imported; original dynamics may differ.{skipped}");
        }
        finally { convertedBrushPickerOpen = false; }
    }

    internal static ConvertedBrushImport.Batch SaveConvertedBrushes(string path, CustomBrushLibrary store)
    {
        var batch = ConvertedBrushImport.Read(path);
        var names = store.Load().Concat(BrushPreset.Builtins).Concat(BuiltInBrushFamilies.All)
            .Select(brush => brush.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imported = batch.Brushes.Select(brush => brush with
        {
            Name = BrushCatalog.UniqueName(brush.Name, names, "import")
        }).ToArray();
        var saved = new List<string>(imported.Length);
        try
        {
            foreach (var brush in imported) saved.Add(store.SaveCatalogCopy(brush));
        }
        catch
        {
            foreach (string file in saved)
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { Trace.WriteLine(error); }
            throw;
        }
        return batch with { Brushes = imported };
    }
}