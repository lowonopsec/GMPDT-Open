// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ClipStudioBrushDropTests
{
    [AvaloniaFact]
    public async Task Embedded_ClipStudio_Tip_Drop_Previews_And_Saves_Only_On_Consent()
    {
        var root = Directory.CreateTempSubdirectory("gmpdt-sut-drop-");
        var store = new CustomBrushLibrary(Path.Combine(root.FullName, "library"));
        var window = new MainWindow { CustomBrushStore = store };
        try
        {
            string path = Path.Combine(root.FullName, "Ink.SUT");
            ClipStudioBrushImportTests.WriteFixture(path);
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
                Assert.Equal("Import Clip Studio brush tip", dialog.Title);
                Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("Multiple tip behavior", StringComparison.Ordinal) == true);
                Assert.NotNull(dialog.GetLogicalDescendants().OfType<Image>().Single().Source);
                Assert.Empty(store.Load());

                var button = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "Import" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opening;
                if (!accept) Assert.Empty(store.Load());
            }

            Assert.Equal("Studio Ink", window.CurrentBrush.Name);
            var saved = Assert.Single(store.Load());
            Assert.Equal("Studio Ink", saved.Name);
            Assert.Equal(20f, saved.DefaultSize);
            Assert.Contains(saved.Tip, b => b != 0);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            window.Close();
            root.Delete(recursive: true);
        }
    }
}
