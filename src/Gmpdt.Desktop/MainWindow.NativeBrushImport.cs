// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool nativeBrushImportInProgress;

    private static bool IsGbrBrushFile(string path) =>
        path?.EndsWith(".gbr", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsProcreateBrushFile(string path) =>
        path?.EndsWith(".brush", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsProcreateBrushSetFile(string path) =>
        path?.EndsWith(".brushset", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsClipStudioBrushFile(string path) =>
        path?.EndsWith(".sut", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsNativeTipImportFile(string path) =>
        IsGbrBrushFile(path) || IsProcreateBrushFile(path) || IsProcreateBrushSetFile(path) || IsClipStudioBrushFile(path);

    internal async Task ImportPickedNativeTipFileAsync(string path)
    {
        if (windowClosed || nativeBrushImportInProgress) return;
        bool collection = IsProcreateBrushSetFile(path);
        bool procreate = collection || IsProcreateBrushFile(path);
        bool clipStudio = IsClipStudioBrushFile(path);
        string sourceApp = clipStudio ? "Clip Studio" : procreate ? "Procreate" : "GIMP";
        nativeBrushImportInProgress = true;
        try
        {
            var decoded = await Task.Run(() =>
            {
                if (collection)
                {
                    var set = ProcreateBrushImport.ReadSet(path);
                    return (Brushes: set.Brushes.ToArray(), Skipped: set.Skipped, Labels: set.SkippedLabels?.ToArray() ?? Array.Empty<string>());
                }

                var brush = clipStudio ? ClipStudioBrushImport.Read(path)
                    : procreate ? ProcreateBrushImport.Read(path) : GbrBrushImport.Read(path);
                return (Brushes: new[] { brush }, Skipped: 0, Labels: Array.Empty<string>());
            });
            if (windowClosed) return;
            if (decoded.Brushes.Length == 0)
                throw new InvalidDataException("None of these brushes include their own shape image.");
            if (!await ConfirmNativeBrushImportAsync(decoded.Brushes, decoded.Skipped, decoded.Labels, procreate, collection, clipStudio)
                || windowClosed) return;

            var store = RequireBrushLibrary();
            var imported = SaveNativeBrushTips(store, decoded.Brushes);
            foreach (var brush in imported) RememberCustomBrush(brush);
            SelectCustomBrushPreset(imported[0]);
            RefreshBrushCatalog(showCustom: true);
            if (this.FindControl<TextBlock>("StatusLeft") is { } status)
                status.Text = collection
                    ? $"Imported {imported.Length} brush tips into Custom"
                    : $"Imported {imported[0].Name} into Custom brushes";
        }
        catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
        {
            if (!windowClosed) await Dialogs.Info(this, $"Could not import {sourceApp} brush", error.Message);
        }
        finally { nativeBrushImportInProgress = false; }
    }

    internal static BrushPreset[] SaveNativeBrushTips(CustomBrushLibrary store, IReadOnlyList<GbrBrushImport.Result> tips)
    {
        var names = store.Load().Concat(BrushPreset.Builtins).Concat(BuiltInBrushFamilies.All)
            .Select(brush => brush.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imported = tips.Select(tip =>
        {
            if (!CustomBrushLibrary.TryValidate(tip.Preset, out var validated, out var error))
                throw new InvalidDataException(error);
            return validated with { Name = BrushCatalog.UniqueName(validated.Name, names, "import") };
        }).ToArray();

        var files = new List<string>(imported.Length);
        try
        {
            foreach (var brush in imported) files.Add(store.SaveCatalogCopy(brush));
        }
        catch
        {
            foreach (string file in files)
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { Trace.WriteLine(error); }
            throw;
        }
        return imported;
    }

    private async Task<bool> ConfirmNativeBrushImportAsync(IReadOnlyList<GbrBrushImport.Result> brushes,
        int skipped, IReadOnlyList<string> skippedLabels, bool procreate, bool collection, bool clipStudio)
    {
        var sample = new Image
        {
            MaxWidth = 370, Height = 48, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(sample, "Sample stroke rendered in GMPDT");
        var summary = UpdateText("");
        var adjustments = UpdateText("");
        Avalonia.Media.Imaging.Bitmap preview = null;
        void ShowPreview(int index)
        {
            if (index < 0 || index >= brushes.Count) return;
            var decoded = brushes[index];
            var preset = decoded.Preset;
            using var swatch = BrushPresetRaster.RenderPreview(preset);
            var next = CreateThumbnail(swatch, 185, 24);
            sample.Source = next;
            preview?.Dispose();
            preview = next;
            string kind = clipStudio ? "Embedded raster tip" : procreate ? "Embedded shape" : preset.Materials is { Length: > 0 } ? "Colored stamp" : "Grayscale tip";
            summary.Text = $"{kind} • {decoded.SourceWidth} × {decoded.SourceHeight} px";
            int savedSide = preset.TipWidth > 0 ? preset.TipWidth : preset.Materials?[0]?.Width ?? 0;
            adjustments.Text = (decoded.Resized ? $"Stored at {savedSide} × {savedSide} px to cap brush memory. " : "") +
                (decoded.SpacingAdjusted ? "Spacing adjusted for GMPDT’s brush scale." : "");
            adjustments.IsVisible = adjustments.Text.Length != 0;
        }

        var confirm = new Button { Content = collection ? $"Import {brushes.Count} tips" : "Import", IsDefault = true, MinWidth = 80 };
        var cancel = UpdateButton("Cancel", cancel: true);
        var details = new StackPanel { Spacing = 9 };
        if (collection)
        {
            details.Children.Add(UpdateText(skipped > 0
                ? $"{brushes.Count} embedded tips ready. {skipped} skipped because they don’t include a shape image."
                : $"{brushes.Count} embedded tips ready."));
            var tips = new ComboBox
            {
                ItemsSource = brushes.Select(b => b.Preset.Name).ToArray(),
                SelectedIndex = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(tips, "Brush tip to preview");
            tips.SelectionChanged += (_, _) => ShowPreview(tips.SelectedIndex);
            details.Children.Add(tips);
            if (skippedLabels.Count > 0)
            {
                string more = skippedLabels.Count > 8 ? $"\n… and {skippedLabels.Count - 8} more" : "";
                details.Children.Add(new Expander
                {
                    Header = "Which brushes were skipped?",
                    Content = UpdateText(string.Join("\n", skippedLabels.Take(8)) + more),
                });
            }
        }
        else details.Children.Add(UpdateText(brushes[0].Preset.Name));
        details.Children.Add(summary);
        details.Children.Add(sample);
        details.Children.Add(adjustments);
        details.Children.Add(UpdateText(clipStudio
            ? "This imports a supported raster tip and basic settings. Multiple tip behavior, textures, pressure curves, and blending do not transfer."
            : procreate
                ? "Only the embedded shape and supported basic settings are imported. Grain, pressure curves, and blending do not transfer."
                : "The original file is not changed."));
        details.Children.Add(UpdateText("Imported tips are copied into Custom without replacing existing brushes."));
        ShowPreview(0);
        var dialog = new Window
        {
            Title = clipStudio ? "Import Clip Studio brush tip" : collection ? "Import Procreate brush set"
                : procreate ? "Import Procreate brush tip" : "Import GIMP brush", Width = 480, MinWidth = 320,
            SizeToContent = SizeToContent.Height, MaxHeight = 430, CanResize = true,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Grid
            {
                Margin = new Thickness(16), RowDefinitions = new RowDefinitions("*,Auto"),
            },
        };
        var layout = (Grid)dialog.Content;
        layout.Children.Add(new ScrollViewer { Content = details });
        var buttons = UpdateButtonRow(confirm, cancel);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(buttons, 1);
        layout.Children.Add(buttons);
        bool accepted = false;
        confirm.Click += (_, _) => { accepted = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        try { await dialog.ShowDialog(this); }
        finally
        {
            sample.Source = null;
            preview?.Dispose();
        }
        return accepted;
    }
}
