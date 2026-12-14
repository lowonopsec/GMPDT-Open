// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class GbrBrushDropTests
{
    [AvaloniaFact]
    public async Task Drop_Previews_Cancels_Then_Saves_A_Copy_Without_Editing_The_Document()
    {
        var root = Directory.CreateTempSubdirectory("gmpdt-gbr-drop-");
        var store = new CustomBrushLibrary(Path.Combine(root.FullName, "library"));
        var window = new MainWindow { CustomBrushStore = store };
        try
        {
            window.Show();
            var originalBrush = window.CurrentBrush;
            string initialTabs = Tabs(window);
            store.Save(new BrushPreset("Ink", Grain: .5f));
            string path = Path.Combine(root.FullName, "color.GBR");
            byte[] gbr = MakeStamp();
            File.WriteAllBytes(path, gbr);
            Assert.Equal(new[] { path }, MainWindow.FilterDroppedLocalFiles(new[] { path }, out var reasons));
            Assert.Empty(reasons);

            foreach (bool accept in new[] { false, true })
            {
                var opening = window.OpenDroppedFilesAsync(new[] { path });
                var dialog = await WaitForPreviewAsync(window, opening);
                Assert.Equal("Import GIMP brush", dialog.Title);
                Assert.NotNull(dialog.GetLogicalDescendants().OfType<Image>().Single().Source);
                Assert.Same(originalBrush, window.CurrentBrush);
                Assert.Single(store.Load());
                var button = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(),
                    b => Equals(b.Content, accept ? "Import" : "Cancel"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opening;
                Assert.Empty(window.OwnedWindows);
            }

            Assert.Equal("Ink (import)", window.CurrentBrush.Name);
            var saved = Assert.Single(store.Load(), b => b.Name == "Ink (import)");
            Assert.Equal(new byte[] { 210, 10, 30, 255 }, Assert.Single(saved.Materials).Rgba);
            Assert.Equal(.5f, Assert.Single(store.Load(), b => b.Name == "Ink").Grain);
            Assert.Equal(gbr, File.ReadAllBytes(path));
            Assert.Equal(initialTabs, Tabs(window));
            window.ReloadCustomBrushLibrary();
            Assert.Equal(2, window.CustomBrushPresets.Count);
        }
        finally
        {
            window.Close();
            root.Delete(recursive: true);
        }
    }

    private static async Task<Window> WaitForPreviewAsync(MainWindow window, Task opening)
    {
        for (int i = 0; i < 200 && !opening.IsCompleted; i++)
        {
            if (window.OwnedWindows.FirstOrDefault() is { } dialog) return dialog;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("The GIMP brush preview did not open.");
    }

    private static string Tabs(MainWindow window) => JsonSerializer.SerializeToElement(
        window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })))
        .GetProperty("tabs").GetRawText();

    private static byte[] MakeStamp()
    {
        byte[] bytes = new byte[36];
        uint[] fields = { 32, 2, 1, 1, 4, 0x47494D50, 25 };
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4, 4), fields[i]);
        "Ink\0"u8.CopyTo(bytes.AsSpan(28));
        new byte[] { 210, 10, 30, 255 }.CopyTo(bytes, 32);
        return bytes;
    }
}
