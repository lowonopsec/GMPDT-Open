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
    private bool convertedBrushPickerOpen;

    private void AddBrushImportActions(ContextMenu menu)
    {
        menu.Items.Add(CatalogAction("Import brushes…", ImportBrushPresetAsync));
        menu.Items.Add(CatalogAction("Supported brush formats…", ShowBrushImportFormatsAsync));
        menu.Items.Add(new Separator());
    }

    private async Task ShowBrushImportFormatsAsync()
    {
        var converted = UpdateButton("Import converted JSON…");
        var converter = UpdateButton("Open external converter");
        var close = UpdateButton("Close", cancel: true);
        var dialog = UpdateDialog("Supported brush formats",
            UpdateText("Import directly: GIMP GBR v2, sampled Photoshop ABR, Procreate BRUSH/BRUSHSET with embedded tips, and Clip Studio SUT with an embedded raster tip. You can also import GMPDT presets and PNG, BMP, or GIF tip images."),
            UpdateText("For formats GMPDT can’t read directly, you can use VarunVF’s separate brush_converter. Export JSON from that tool, keep its PNG files next to it, then choose Import converted JSON below."),
            UpdateButtonRow(converted, converter, close));
        bool importJson = false;
        close.Click += (_, _) => dialog.Close();
        converted.Click += (_, _) => { importJson = true; dialog.Close(); };
        converter.Click += async (_, _) =>
        {
            try { using var browser = Process.Start(new ProcessStartInfo(BrushConverterPage) { UseShellExecute = true }); }
            catch (Exception error) when (IsExpectedUpdateFailure(error))
            { await Dialogs.Info(dialog, "Open converter project", BrushConverterPage); }
        };
        await dialog.ShowDialog(this);
        if (importJson && !windowClosed) await PickConvertedBrushesAsync();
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