// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FileExportDestinationTests
{
    [AvaloniaFact]
    public async Task ExportRejectsAConflictingSelectedFormatBeforeAnyOverwritePrompt()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-export-format-");
        var window = new MainWindow();
        window.Show();
        Task pending = Task.CompletedTask;
        try
        {
            var doc = window.FindControl<DocumentView>("View")!.Document;
            var jpeg = Assert.Single(MainWindow.ExportTypes(CodecPluginRegistry.Default),
                choice => choice.Patterns?.Contains("*.jpeg") == true);
            string path = Path.Combine(folder.FullName, "cover.PNG");
            byte[] old = "existing cover"u8.ToArray();
            File.WriteAllBytes(path, old);

            pending = window.ExportPickedImageAsync(doc, path, jpeg);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("Export format and filename disagree", dialog.Title);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
                label => label.Text?.Contains(".jpg or .jpeg") == true && label.Text.Contains(".PNG"));

            dialog.Close();
            await pending;
            Assert.Equal(old, File.ReadAllBytes(path));
            Assert.Single(folder.EnumerateFiles());
            Assert.False(doc.Dirty);

            // Explicit extensions remain valid when a native picker cannot report
            // its selected type, and compatible aliases retain their spelling.
            string alias = Path.Combine(folder.FullName, "compatible.JPEG");
            foreach (var selected in new[] { jpeg, null })
            {
                if (File.Exists(alias)) File.Delete(alias);
                pending = window.ExportPickedImageAsync(doc, alias, selected);
                Dispatcher.UIThread.RunJobs();
                var options = Assert.Single(window.OwnedWindows);
                Assert.Equal("JPEG export options", options.Title);
                Assert.Single(options.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Export JPEG"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
                byte[] saved = File.ReadAllBytes(alias);
                Assert.Equal(new byte[] { 0xff, 0xd8, 0xff }, saved[..3]);
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            await pending;
            window.Close();
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ExportConfirmsTheActualPngNameAndHonorsCancelOrReplace()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-export-name-");
        var window = new MainWindow();
        window.Show();
        try
        {
            var doc = window.FindControl<DocumentView>("View")!.Document;
            string stem = Path.Combine(folder.FullName, "cover"), path = stem + ".png";
            byte[] old = "previous artwork"u8.ToArray();
            File.WriteAllBytes(path, old);
            foreach (var (chosen, accept) in new[] { (stem, false), (path, false), (stem, true) })
            {
                var export = window.ExportPickedImageAsync(doc, chosen, null);
                Dispatcher.UIThread.RunJobs();
                var prompt = Assert.Single(window.OwnedWindows);
                Assert.Equal("Replace existing export?", prompt.Title);
                Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("cover.png") == true);
                Assert.Equal(old, File.ReadAllBytes(path));
                var button = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "OK" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await export;
                Assert.Empty(window.OwnedWindows);
                if (!accept) Assert.Equal(old, File.ReadAllBytes(path));
            }
            Assert.False(File.Exists(stem));
            using var saved = DocumentIo.Open(path);
            Assert.Equal((doc.W, doc.H), (saved.W, saved.H));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            folder.Delete(recursive: true);
        }
    }
}
