// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Number the entire preset list, not the checked subset. A replacement
    // expression should keep its destination when exported by itself.
    private static string PresetEntryName(string name, int index) =>
        $"{index + 1:D2} {LayerOutputFileStem(name)}.png";

    private async Task ShowPresetExportAsync()
    {
        var target = doc;
        if (target == null) return;
        FinishPendingOperation();
        CommitLayerOpacity();
        if (windowClosed || doc != target) return;
        var revision = target.DisplayRevision;
        var names = LayerVisibilityPresets.Names(target);
        if (names.Length == 0) return;

        var choices = new StackPanel();
        var checks = names.Select((name, i) =>
        {
            string filename = PresetEntryName(name, i);
            var check = new CheckBox
            {
                Content = new TextBlock { Text = filename, TextWrapping = TextWrapping.Wrap },
                IsChecked = true,
            };
            AutomationProperties.SetName(check, $"{name}: {filename}");
            ToolTip.SetTip(check, name);
            return check;
        }).ToArray();
        var export = new Button { Content = "Save ZIP…", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap,
            Text = "One full-canvas PNG per checked look. Draft layers are omitted. New layers keep their current visibility." };
        var selectAll = new Button { Content = "Select all" };
        var clearSelection = new Button { Content = "Clear selection" };
        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var selectionTools = new WrapPanel { Orientation = Orientation.Horizontal,
            ItemSpacing = 8, LineSpacing = 4, Children = { selectAll, clearSelection, summary } };
        bool busy = false;
        void RefreshSelection()
        {
            int count = checks.Count(check => check.IsChecked == true);
            summary.Text = $"{count} of {checks.Length} selected";
            selectAll.IsEnabled = !busy && count < checks.Length;
            clearSelection.IsEnabled = export.IsEnabled = !busy && count > 0;
        }
        foreach (var check in checks)
        {
            check.IsCheckedChanged += (_, _) => RefreshSelection();
            choices.Children.Add(check);
        }
        selectAll.Click += (_, _) => { foreach (var check in checks) check.IsChecked = true; };
        clearSelection.Click += (_, _) => { foreach (var check in checks) check.IsChecked = false; };
        RefreshSelection();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, export } };
        var panel = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8 };
        var scroll = new ScrollViewer { Content = choices };
        Grid.SetRow(selectionTools, 1);
        Grid.SetRow(scroll, 2);
        Grid.SetRow(actions, 3);
        panel.Children.Add(status);
        panel.Children.Add(selectionTools);
        panel.Children.Add(scroll);
        panel.Children.Add(actions);
        var dialog = new Window
        {
            Title = "Export visibility presets", Width = 420, Height = 366, MinWidth = 320, MinHeight = 250,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
        };
        SetThemeResources(dialog, CurrentEditorTheme);
        using var lifetime = new CancellationTokenSource();
        dialog.Closed += (_, _) => lifetime.Cancel();
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => checks[0].Focus();
        export.Click += async (_, _) =>
        {
            if (!export.IsEnabled) return;
            var selected = names.Where((_, i) => checks[i].IsChecked == true).ToArray();
            busy = true;
            choices.IsEnabled = false;
            RefreshSelection();
            var token = lifetime.Token;
            try
            {
                using var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Export visibility presets",
                    SuggestedFileName = LayerOutputFileStem(Path.GetFileNameWithoutExtension(target.Name)) + " variants.zip",
                    DefaultExtension = "zip", ShowOverwritePrompt = false,
                    FileTypeChoices = new[] { new FilePickerFileType("ZIP archive") { Patterns = new[] { "*.zip" } } },
                });
                if (file == null || token.IsCancellationRequested) return;
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) throw new IOException("Choose a local ZIP file.");
                if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) path += ".zip";
                bool replace = File.Exists(path);
                if (replace && !await Dialogs.Confirm(dialog, "Replace existing ZIP?", $"Replace {Path.GetFileName(path)}?")) return;

                await ExportVisibilityPresetsAsync(target, revision, selected, path, replace, token,
                    (n, name) => status.Text = $"Exporting {n} of {selected.Length}: {name}");
                if (!token.IsCancellationRequested) dialog.Close();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) status.Text = "Export failed: " + error.Message;
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    busy = false;
                    choices.IsEnabled = true;
                    RefreshSelection();
                }
            }
        };
        await dialog.ShowDialog(this);
    }

    internal Task ExportVisibilityPresetsAsync(Document target, long revision, string[] names,
        string path, bool replace, CancellationToken token, Action<int, string> progress = null)
    {
        if (names.Length == 0) throw new ArgumentException("Select at least one preset.");
        var allNames = LayerVisibilityPresets.Names(target);
        // Live layers stay on the UI thread. Take one owned composite at a time, then
        // encode off-thread. A change between renders must not produce a mixed ZIP.
        return Task.Run(() => AtomicDocumentWrite.Write(path, staging =>
        {
            using (var zip = ZipFile.Open(staging, ZipArchiveMode.Create))
            {
                for (int i = 0; i < names.Length; i++)
                {
                    string name = names[i];
                    using var pixels = Dispatcher.UIThread.Invoke(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        if (windowClosed || doc != target || target.DisplayRevision != revision)
                            throw new InvalidOperationException("The image changed. Close this window and try again.");
                        progress?.Invoke(i + 1, name);
                        return LayerVisibilityPresets.RenderExport(target, name);
                    }, DispatcherPriority.Background, token);
                    token.ThrowIfCancellationRequested();
                    string entry = PresetEntryName(name, Array.IndexOf(allNames, name));
                    using var output = zip.CreateEntry(entry, CompressionLevel.NoCompression).Open();
                    pixels.Save(output, SD.Imaging.ImageFormat.Png);
                }
            }
            token.ThrowIfCancellationRequested();
        }, overwrite: replace), token);
    }
}
