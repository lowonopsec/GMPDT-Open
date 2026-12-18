// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PeriodArtworkGalleryTests
{
    [AvaloniaFact]
    public void Preview_uses_actual_file_pixels_and_only_the_flattened_zip_entry()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-period-preview-");
        try
        {
            using var source = new SKBitmap(12, 6);
            source.Erase(new SKColor(12, 34, 56));
            using var image = SKImage.FromBitmap(source);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);

            var flat = Path.Combine(temp.FullName, "Flat.png");
            File.WriteAllBytes(flat, png.ToArray());
            foreach (string extension in new[] { ".ora", ".gmpdt" })
            {
                var project = Path.Combine(temp.FullName, "Layered" + extension);
                using (var archive = ZipFile.Open(project, ZipArchiveMode.Create))
                    Write(archive, "mergedimage.png", png.ToArray());
                PreviewMatches(project);
            }
            PreviewMatches(flat);
            Assert.DoesNotContain("Layered.gmpdt", MainWindow.ScanArtworkGallery(temp.FullName, CancellationToken.None));
            Assert.Contains("Layered.gmpdt", MainWindow.ScanArtworkGallery(temp.FullName, CancellationToken.None, includeNativeProjects: true));

            var invalid = Path.Combine(temp.FullName, "corrupt.png");
            File.WriteAllText(invalid, "not pixels");
            Assert.Null(MainWindow.ReadArtworkThumbnail(invalid, 140));
            var oversized = Path.Combine(temp.FullName, "oversized.png");
            using (var file = File.Create(oversized)) file.SetLength(23 * 1024 * 1024);
            Assert.Null(MainWindow.ReadArtworkThumbnail(oversized, 140));

            void PreviewMatches(string path)
            {
                var encoded = MainWindow.ReadArtworkThumbnail(path, 6);
                Assert.NotNull(encoded);
                using var thumb = SKBitmap.Decode(encoded);
                Assert.NotNull(thumb);
                Assert.Equal((6, 3), (thumb.Width, thumb.Height));
                Assert.Equal(new SKColor(12, 34, 56), thumb.GetPixel(0, 0));
            }
        }
        finally { temp.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task Contact_sheet_pages_real_artwork_and_open_uses_selected_file()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-period-gallery-");
        var editor = new MainWindow((string)null!) { Width = 1000, Height = 740 };
        editor.ApplyEditorTheme(EditorThemePalette.Black);
        editor.Show();
        try
        {
            var package = Path.Combine(temp.FullName, "test.gmpdt-theme");
            using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
            {
                // Intentionally not named for any shipped theme or variant: the
                // optional layout contract must support other theme authors.
                Write(zip, "manifest.json", """
                    {"version":3,"id":"gallery-test","name":"Gallery test","defaultVariant":"alternate",
                     "assets":{"notice":"assets/NOTICE.txt"},"variants":{"alternate":{
                       "theme":{"version":2,"colors":{"window":"#141113","surface":"#251918"},"skin":{}},
                       "chrome":{"layout":"period-scene","galleryLayout":"contact-sheet"}
                     }}}
                    """u8);
                Write(zip, "assets/NOTICE.txt", "Test fixture"u8);
            }
            Assert.True(editor.InstallStandaloneTheme(package, Path.Combine(temp.FullName, "installed")));
            var files = Directory.CreateDirectory(Path.Combine(temp.FullName, "artwork"));
            for (int i = 0; i < 16; ++i)
            {
                using var document = Px.Make(i + 2, 8);
                DocumentIo.Export(document, Path.Combine(files.FullName, $"{i:D2}.png"));
            }
            var run = editor.ShowArtworkGalleryAsync(files.FullName);
            Window dialog = null;
            await WaitUntil(() => run.IsCompleted ||
                (dialog = editor.OwnedWindows.SingleOrDefault(window => window.Title == "Local Artwork Gallery")) != null);
            if (run.IsCompleted) await run; // Report a fault at its source, not a missing window.
            Assert.NotNull(dialog);
            ListBox list = null;
            await WaitUntil(() => (list = dialog.GetVisualDescendants().OfType<ListBox>().SingleOrDefault())?.Items.Count == 15);
            Assert.Equal("00.png", list.SelectedItem.ToString());
            Find("Next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Single(list.Items);
            Assert.Equal("15.png", list.SelectedItem.ToString());
            Find("Open").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await run;
            var active = editor.FindControl<DocumentView>("View").Document;
            Assert.Equal("15.png", Path.GetFileName(active.FilePath));
            Assert.Equal((17, 8), (active.W, active.H));
            Assert.False(active.Dirty);

            Button Find(string content) =>
                Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, content));
        }
        finally
        {
            foreach (var window in editor.OwnedWindows.ToArray()) window.Close();
            editor.Close();
            temp.Delete(recursive: true);
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private static void Write(ZipArchive zip, string name, ReadOnlySpan<byte> contents)
    {
        using var target = zip.CreateEntry(name).Open();
        target.Write(contents);
    }
}
