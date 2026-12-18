// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PeriodWorkspaceTests
{
    [AvaloniaFact]
    public void PackageOnlyLayoutMovesLiveControlsAndSwitchesBackWithoutAnEdit()
    {
        using var folder = new Scratch();
        var window = new MainWindow((string)null!) { Width = 1010, Height = 690 };
        window.ApplyEditorTheme(EditorThemePalette.Black);
        window.InitializeStudioLayout();
        window.Show();
        try
        {
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            Render(window);
            var dock = window.FindControl<DockPanel>("WorkspaceCanvasDock")!;
            var chrome = window.FindControl<DockPanel>("WorkspaceChrome")!;
            var strip = window.FindControl<Border>("DocumentStripFrame")!;
            var brushes = window.FindControl<DockPanel>("BrushPane")!;
            var inspector = window.FindControl<Grid>("InspectorPanel")!;
            var tools = window.FindControl<DockPanel>("ToolsPanel")!;
            var view = window.FindControl<DocumentView>("View")!;
            var document = view.Document;
            var history = document.HI;
            var revision = document.DisplayRevision;
            Assert.Same(dock, strip.Parent);
            Assert.Same(dock, brushes.Parent);
            Assert.Equal(Dock.Left, DockPanel.GetDock(brushes));
            Assert.True(tools.IsVisible);
            Assert.Equal(3, inspector.RowDefinitions.Count);
            var originalWidth = window.FindControl<Grid>("WorkspaceLayoutGrid")!.ColumnDefinitions[0].Width;

            Assert.True(window.InstallStandaloneTheme(folder.Path, folder.Installed));
            Render(window);
            Assert.True(ThemeSurfaces.HasPeriodChrome(window));
            Assert.Contains("periodWorkspace", window.Classes);
            Assert.Same(chrome, strip.Parent);
            Assert.Same(inspector, brushes.Parent);
            Assert.Equal(0, Grid.GetRow(brushes));
            Assert.False(tools.IsVisible);
            Assert.True(window.StudioToolsVisible);
            Assert.Equal(4, inspector.RowDefinitions.Count);
            Assert.True(inspector.RowDefinitions[0].ActualHeight > 0);
            var picker = Assert.Single(window.GetVisualDescendants().OfType<ComboBox>(),
                candidate => candidate.Name == "PeriodToolPicker");
            Assert.Equal("Paintbrush", picker.SelectedItem);
            picker.SelectedItem = "Eraser";
            Render(window);
            Assert.Equal("Eraser", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.False(brushes.IsVisible);
            Assert.Equal(0d, inspector.RowDefinitions[0].ActualHeight);
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            Render(window);
            Assert.Equal("Paintbrush", picker.SelectedItem);
            Assert.True(brushes.IsVisible);

            window.SetStudioInspectorVisible(false);
            Render(window);
            Assert.Same(dock, brushes.Parent);
            Assert.Equal(Dock.Right, DockPanel.GetDock(brushes));
            window.SetStudioInspectorVisible(true);
            Assert.Same(inspector, brushes.Parent);
            window.SetStudioToolsVisible(false);
            Assert.False(picker.IsVisible);
            window.SetStudioToolsVisible(true);

            window.DeactivateStandaloneTheme();
            Render(window);
            Assert.False(ThemeSurfaces.HasPeriodChrome(window));
            Assert.DoesNotContain("periodWorkspace", window.Classes);
            Assert.Same(dock, strip.Parent);
            Assert.Same(dock, brushes.Parent);
            Assert.Equal(Dock.Left, DockPanel.GetDock(brushes));
            Assert.Equal(220, brushes.Width);
            Assert.True(tools.IsVisible);
            Assert.False(picker.IsVisible);
            Assert.Equal(3, inspector.RowDefinitions.Count);
            Assert.Equal(originalWidth, window.FindControl<Grid>("WorkspaceLayoutGrid")!.ColumnDefinitions[0].Width);
            Assert.Same(document, view.Document);
            Assert.Equal(history, document.HI);
            Assert.Equal(revision, document.DisplayRevision);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Scratch : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("gmpdt-period-workspace-");
        internal string Path => System.IO.Path.Combine(root.FullName, "workspace.gmpdt-theme");
        internal string Installed => System.IO.Path.Combine(root.FullName, "installed");

        internal Scratch()
        {
            const string manifest = """
                {
                  "version":3,"id":"qa-workspace","name":"Test workspace","defaultVariant":"period",
                  "assets":{},
                  "variants":{"period":{"theme":{"version":2,"colors":{"window":"#151214"},"skin":{}},
                                       "chrome":{"layout":"period-scene"}}}
                }
                """;
            using var zip = ZipFile.Open(Path, ZipArchiveMode.Create);
            using var output = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            output.Write(manifest);
        }

        public void Dispose() => root.Delete(recursive: true);
    }
}
