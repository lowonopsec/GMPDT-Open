// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class StandaloneThemeCaptureTests
{
    [AvaloniaFact]
    public async Task CapturePackageInActualMainWindowAndSecondarySurfaces()
    {
        var path = Environment.GetEnvironmentVariable("GMPDT_STANDALONE_THEME_CAPTURE_PACKAGE");
        var output = Environment.GetEnvironmentVariable("GMPDT_STANDALONE_THEME_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(output)) return;
        Assert.False(string.IsNullOrWhiteSpace(path), "Set GMPDT_STANDALONE_THEME_CAPTURE_PACKAGE.");
        Assert.False(string.IsNullOrWhiteSpace(output), "Set GMPDT_STANDALONE_THEME_CAPTURE_DIR.");
        Assert.True(File.Exists(path), "The theme package must already have been built.");
        Directory.CreateDirectory(output);
        var storage = Directory.CreateTempSubdirectory("gmpdt-theme-captures-").FullName;
        var editor = new MainWindow((string)null!) { Width = 1360, Height = 920 };
        editor.ApplyEditorTheme(EditorThemePalette.Black);
        editor.Show();

        try
        {
            editor.FindControl<DocumentView>("View")!.Fit();
            Capture(editor, "default-workspace");
            var theme = EditorThemePackage.Read(path);
            Assert.True(editor.InstallStandaloneTheme(path, storage));
            foreach (string variant in theme.Variants.Keys)
            {
                Assert.True(editor.ApplyStandaloneThemeOptions(editor.CurrentStandaloneThemeOptions with { Variant = variant }));
                Capture(editor, variant + "-workspace");

                var settingsTask = editor.ShowEditorSettingsAsync();
                var settings = AwaitOwned("Settings");
                try { Capture(settings, variant + "-settings"); }
                finally { settings.Close(); }
                await settingsTask;

                editor.FindControl<Button>("LayerPropertiesAction")!
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var layer = AwaitOwned("Layer Properties");
                try { Capture(layer, variant + "-layer-properties"); }
                finally { layer.Close(); }

                if (variant == theme.DefaultVariant)
                {
                    var brushTask = editor.EditBrushDynamicsAsync(BrushPreset.Builtins[0]);
                    var lab = AwaitOwned("Brush Lab");
                    try { Capture(lab, variant + "-brush-lab"); }
                    finally { lab.Close(); }
                    await brushTask;
                }
            }

            editor.DeactivateStandaloneTheme();
            Capture(editor, "restored-workspace");
        }
        finally
        {
            foreach (var child in editor.OwnedWindows.ToArray()) child.Close();
            editor.Close();
            Directory.Delete(storage, recursive: true);
        }

        Window AwaitOwned(string title)
        {
            Dispatcher.UIThread.RunJobs();
            return Assert.Single(editor.OwnedWindows, child => child.Title == title);
        }

        void Capture(Window window, string file)
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(output, file + ".png"));
        }
    }
}
