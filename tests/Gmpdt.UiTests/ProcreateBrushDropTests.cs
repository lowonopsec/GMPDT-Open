// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ProcreateBrushDropTests
{
    [AvaloniaFact]
    public void Brush_Menu_Leads_With_Direct_Import()
    {
        var window = new MainWindow();
        try
        {
            var menu = window.CreateBrushCatalogMenu();
            Assert.Equal("Import brushes…", Assert.IsType<MenuItem>(menu.Items[0]).Header);
            Assert.Equal("Supported brush formats…", Assert.IsType<MenuItem>(menu.Items[1]).Header);
            Assert.DoesNotContain(menu.Items.OfType<MenuItem>(),
                item => Equals(item.Header, "How to convert brushes…"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Embedded_Procreate_Shape_Drop_Explains_Limits_And_Copies_Only_On_Consent()
    {
        var root = Directory.CreateTempSubdirectory("gmpdt-procreate-drop-");
        var store = new CustomBrushLibrary(Path.Combine(root.FullName, "library"));
        var window = new MainWindow { CustomBrushStore = store };
        try
        {
            string path = Path.Combine(root.FullName, "Night Ink.BRUSH");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var stream = archive.CreateEntry("Shape.png").Open())
                using (var shape = new SD.Bitmap(4, 4))
                {
                    shape.SetPixel(1, 1, SD.Color.White);
                    shape.SetPixel(2, 1, SD.Color.White);
                    shape.SetPixel(2, 2, SD.Color.White);
                    shape.Save(stream, SD.Imaging.ImageFormat.Png);
                }
                using var metadata = archive.CreateEntry("Brush.archive").Open();
                metadata.Write("Opaque test metadata; never interpreted."u8);
            }
            byte[] original = File.ReadAllBytes(path);
            window.Show();
            Assert.Equal(new[] { path }, MainWindow.FilterDroppedLocalFiles(new[] { path }, out var reasons));
            Assert.Empty(reasons);

            foreach (bool accept in new[] { false, true })
            {
                var opening = window.OpenDroppedFilesAsync(new[] { path });
                Window dialog = null;
                for (int i = 0; i < 200 && !opening.IsCompleted && dialog == null; i++)
                {
                    dialog = window.OwnedWindows.FirstOrDefault();
                    if (dialog == null) await Task.Delay(10);
                }
                Assert.NotNull(dialog);
                Assert.Equal("Import Procreate brush tip", dialog.Title);
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                    b => b.Text?.Contains("Only the embedded shape", StringComparison.Ordinal) == true);
                Assert.NotNull(dialog.GetLogicalDescendants().OfType<Image>().Single().Source);
                Assert.Empty(store.Load());
                var button = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "Import" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opening;
                if (!accept) Assert.Empty(store.Load());
            }

            Assert.Equal("Night Ink", window.CurrentBrush.Name);
            var saved = Assert.Single(store.Load());
            Assert.Equal("Night Ink", saved.Name);
            Assert.Contains((byte)255, saved.Tip);
            Assert.Contains((byte)0, saved.Tip);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            window.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task BrushSet_Drop_Previews_Tips_And_Saves_After_Consent()
    {
        var root = Directory.CreateTempSubdirectory("gmpdt-procreate-set-drop-");
        var store = new CustomBrushLibrary(Path.Combine(root.FullName, "library"));
        var window = new MainWindow { CustomBrushStore = store };
        try
        {
            string path = Path.Combine(root.FullName, "Ink pack.BRUSHSET");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (archive.CreateEntry("brushset.plist").Open()) { }
                foreach (var (folder, size) in new[] { ("Fine", 3), ("Broad", 5), ("Missing", 0) })
                {
                    using (archive.CreateEntry(folder + "/Brush.archive").Open()) { }
                    if (size == 0) continue;
                    using var stream = archive.CreateEntry(folder + "/Shape.png").Open();
                    using var shape = new SD.Bitmap(size, size);
                    shape.SetPixel(1, 1, SD.Color.White);
                    shape.Save(stream, SD.Imaging.ImageFormat.Png);
                }
            }
            byte[] original = File.ReadAllBytes(path);
            window.Show();
            Assert.Equal(new[] { path }, MainWindow.FilterDroppedLocalFiles(new[] { path }, out var reasons));
            Assert.Empty(reasons);
            foreach (bool accept in new[] { false, true })
            {
                var opening = window.OpenDroppedFilesAsync(new[] { path });
                Window dialog = null;
                for (int i = 0; i < 200 && !opening.IsCompleted && dialog == null; i++)
                {
                    dialog = window.OwnedWindows.FirstOrDefault();
                    if (dialog == null) await Task.Delay(10);
                }

                Assert.NotNull(dialog);
                Assert.Equal("Import Procreate brush set", dialog.Title);
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                    b => b.Text?.Contains("1 skipped", StringComparison.Ordinal) == true);
                var list = Assert.Single(dialog.GetLogicalDescendants().OfType<ComboBox>());
                Assert.Equal(2, list.Items.Count);
                var image = Assert.Single(dialog.GetLogicalDescendants().OfType<Image>());
                var first = image.Source;
                list.SelectedIndex = 1;
                Assert.NotSame(first, image.Source);
                Assert.Empty(store.Load());
                var button = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "Import 2 tips" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opening;
                if (!accept) Assert.Empty(store.Load());
            }

            var saved = store.Load();
            Assert.Equal(2, saved.Count);
            Assert.Equal(new[] { 3, 5 }, saved.Select(brush => brush.TipWidth).OrderBy(width => width).ToArray());
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            window.Close();
            root.Delete(recursive: true);
        }
    }

}
