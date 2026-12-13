using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class StudioLayoutTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session(bool initialize = true)
        {
            Window = new MainWindow();
            if (initialize) Window.InitializeStudioLayout();
            Window.Show();
            Relayout();
        }

        public void Relayout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public Grid LayoutGrid => Window.GetLogicalDescendants().OfType<Grid>()
            .First(grid => grid.ColumnDefinitions.Count == 5 &&
                           grid.Children.Any(child => child.Name == "ToolsPanel"));

        public Menu Menu => Window.GetLogicalDescendants().OfType<Menu>().First();

        public DocumentView View => Window.FindControl<DocumentView>("View");

        public MenuItem Item(string name) => FindItem(Menu.Items, name);

        private static MenuItem FindItem(System.Collections.IEnumerable items, string name)
        {
            foreach (var item in items.OfType<MenuItem>())
            {
                if (AutomationProperties.GetName(item) == name) return item;
                var nested = FindItem(item.Items, name);
                if (nested != null) return nested;
            }
            return null;
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void IllustrationBrushControlsMirrorActiveSettingsAndAreOptional()
    {
        using var s = new Session();
        s.Window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
        s.Relayout();
        var pane = s.Window.FindControl<DockPanel>("BrushPane");
        Assert.DoesNotContain(pane.Children, child => child.Name == "IllustrationBrushProperties");

        s.Window.ApplyIllustrationWorkspace();
        s.Relayout();
        var controls = Assert.Single(pane.Children.OfType<StackPanel>(),
            p => p.Name == "IllustrationBrushProperties");
        Assert.True(controls.IsVisible);
        var numbers = controls.GetLogicalDescendants().OfType<NumericUpDown>().ToArray();
        var activeSize = s.Window.FindControl<NumericUpDown>("BrushSize");
        var activeOpacity = s.Window.FindControl<Slider>("OpacitySlider");
        var quickSize = Assert.Single(numbers, n => n.Name == "IllustrationBrushSize");
        var quickOpacity = Assert.Single(numbers, n => n.Name == "IllustrationBrushOpacity");
        quickSize.Value = 23;
        quickOpacity.Value = 42;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(23m, activeSize.Value);
        Assert.Equal(42d, activeOpacity.Value);
        activeSize.Value = 7;
        activeOpacity.Value = 72;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(7m, quickSize.Value);
        Assert.Equal(72m, quickOpacity.Value);

        var quickSizes = Assert.Single(controls.Children.OfType<WrapPanel>());
        var shortcut = Assert.IsType<Button>(quickSizes.Children[0]);
        shortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string label = AutomationProperties.GetName(shortcut);
        Assert.Equal(decimal.Parse(label.Split((char)32)[0]), activeSize.Value);

        s.Window.RestoreDefaultStudioLayout();
        Assert.False(controls.IsVisible);
        Assert.True(s.Window.FindControl<TextBlock>("BrushPaneDetails").IsVisible);
    }

    [AvaloniaFact]
    public void Workflows_Have_Separate_Menus_Before_Settings()
    {
        using var s = new Session();

        var order = s.Menu.Items.OfType<MenuItem>()
            .Select(item => (item.Header as string ?? string.Empty).Replace("_", string.Empty))
            .ToList();
        int effects = order.IndexOf("Effects");
        int studio = order.IndexOf("Studio");
        int help = order.IndexOf("Help");
        Assert.True(effects >= 0, "Effects menu should still be present");
        Assert.Equal(effects + 1, order.IndexOf("Comics"));
        Assert.Equal(effects + 2, order.IndexOf("Animation"));
        Assert.Equal(effects + 3, studio);
        Assert.Equal(studio + 1, order.IndexOf("Settings"));
        Assert.Equal(studio + 2, help);

        var studioMenu = s.Menu.Items.OfType<MenuItem>()
            .Single(item => AutomationProperties.GetName(item) == "Studio");
        Assert.Equal(new[] { "Show Tools", "Show Inspector", "Wide Canvas", "Workspace Layouts",
            "Illustration Workspace", "Arrange Panels", "Local Artwork Gallery", "Place QR Code",
            "Export CMYK TIFF", "CMYK Soft Proof", "Document Print Profile", "Export CMYK PSD" },
            studioMenu.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)));
        var comics = s.Menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Comics");
        Assert.Equal(new[] { "Create Comic Page", "Create Cover Spread", "Open Comic Project", "Save Comic Project",
            "Divide Comic Panel", "Edit Comic Panel Borders", "Toggle Manuscript Guides", "Toggle Paper Preview",
            "Export Comic Print PNG", "Export Comic Project Pages", "Export Open Tabs as Comic Pages" },
            comics.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)));

        var showTools = s.Item("Show Tools");
        var showInspector = s.Item("Show Inspector");
        Assert.Equal(MenuItemToggleType.CheckBox, showTools.ToggleType);
        Assert.Equal(MenuItemToggleType.CheckBox, showInspector.ToggleType);
        Assert.True(showTools.IsChecked);
        Assert.True(showInspector.IsChecked);
    }

    [AvaloniaFact]
    public void Illustration_Workspace_Is_Opt_In_And_Reversible()
    {
        using var s = new Session();
        Assert.Equal(276, s.LayoutGrid.ColumnDefinitions[4].Width.Value);
        s.Window.ShowWideCanvas();
        s.Item("Illustration Workspace").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(s.Window.StudioToolsVisible);
        Assert.True(s.Window.StudioInspectorVisible);
        Assert.Equal(132, s.LayoutGrid.ColumnDefinitions[0].Width.Value);
        Assert.Equal(340, s.LayoutGrid.ColumnDefinitions[4].Width.Value);
        var strip = ((DockPanel)s.Window.Content).Children.OfType<WrapPanel>()
            .Single(panel => panel.Name == "IllustrationQuickTools");
        Assert.True(strip.IsVisible);
        Assert.Contains(strip.Children.OfType<Button>(), b => Equals("Reference Image…", b.Content));
        s.Window.RestoreDefaultStudioLayout();
        Assert.False(strip.IsVisible);
        Assert.Equal(100, s.LayoutGrid.ColumnDefinitions[0].Width.Value);
        Assert.Equal(276, s.LayoutGrid.ColumnDefinitions[4].Width.Value);
    }

    [AvaloniaFact]
    public void Default_Layout_Uses_Original_Widths_And_Constraints()
    {
        using var s = new Session();
        var columns = s.LayoutGrid.ColumnDefinitions;

        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(55, columns[0].MinWidth);
        Assert.Equal(225, columns[0].MaxWidth);
        Assert.Equal(5, columns[1].Width.Value);
        Assert.Equal(5, columns[3].Width.Value);
        Assert.Equal(276, columns[4].Width.Value);
        Assert.Equal(260, columns[4].MinWidth);
        Assert.Equal(520, columns[4].MaxWidth);

        Assert.True(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.True(s.Window.FindControl<Grid>("InspectorPanel").IsVisible);
        Assert.True(s.Window.StudioToolsVisible);
        Assert.True(s.Window.StudioInspectorVisible);
        Assert.True(s.Window.StudioLayoutInitialized);
    }

    [AvaloniaFact]
    public void Hiding_Tools_Collapses_Column_And_Splitter_And_The_Canvas_Gains_Space()
    {
        using var s = new Session();
        var columns = s.LayoutGrid.ColumnDefinitions;
        double before = s.View.Bounds.Width;

        s.Window.SetStudioToolsVisible(false);
        s.Relayout();

        Assert.Equal(0, columns[0].Width.Value);
        Assert.Equal(0, columns[0].MinWidth);
        Assert.Equal(0, columns[1].Width.Value);
        Assert.False(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.False(s.Window.StudioToolsVisible);
        Assert.False(s.Item("Show Tools").IsChecked);
        Assert.Equal(276, columns[4].Width.Value);
        Assert.InRange(s.View.Bounds.Width - before, 95, 115);

        s.Window.SetStudioToolsVisible(true);
        s.Relayout();

        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(55, columns[0].MinWidth);
        Assert.Equal(5, columns[1].Width.Value);
        Assert.True(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.True(s.Window.StudioToolsVisible);
        Assert.True(s.Item("Show Tools").IsChecked);
        Assert.InRange(Math.Abs(s.View.Bounds.Width - before), 0, 1);
    }

    [AvaloniaFact]
    public void Toggling_Preserves_A_User_Adjusted_Width_And_Reset_Restores_The_Default()
    {
        using var s = new Session();
        var columns = s.LayoutGrid.ColumnDefinitions;

        // Simulate the pixel width the grid splitter would leave behind after a drag.
        columns[0].Width = new GridLength(180);
        s.Relayout();

        s.Window.SetStudioToolsVisible(false);
        s.Relayout();
        s.Window.SetStudioToolsVisible(true);
        s.Relayout();
        Assert.Equal(180, columns[0].Width.Value);

        s.Window.RestoreDefaultStudioLayout();
        s.Relayout();
        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(276, columns[4].Width.Value);
    }

    [AvaloniaFact]
    public void Wide_Canvas_Hides_Both_Sides_And_Restore_Default_Brings_Them_Back()
    {
        using var s = new Session();
        var columns = s.LayoutGrid.ColumnDefinitions;
        double before = s.View.Bounds.Width;

        s.Window.ShowWideCanvas();
        s.Relayout();

        Assert.Equal(0, columns[0].Width.Value);
        Assert.Equal(0, columns[1].Width.Value);
        Assert.Equal(0, columns[3].Width.Value);
        Assert.Equal(0, columns[4].Width.Value);
        Assert.False(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.False(s.Window.FindControl<Grid>("InspectorPanel").IsVisible);
        Assert.False(s.Window.StudioToolsVisible);
        Assert.False(s.Window.StudioInspectorVisible);
        Assert.False(s.Item("Show Tools").IsChecked);
        Assert.False(s.Item("Show Inspector").IsChecked);
        Assert.InRange(s.View.Bounds.Width - before, 370, 400);

        s.Window.RestoreDefaultStudioLayout();
        s.Relayout();

        Assert.Equal(100, columns[0].Width.Value);
        Assert.Equal(55, columns[0].MinWidth);
        Assert.Equal(276, columns[4].Width.Value);
        Assert.Equal(260, columns[4].MinWidth);
        Assert.True(s.Window.FindControl<DockPanel>("ToolsPanel").IsVisible);
        Assert.True(s.Window.FindControl<Grid>("InspectorPanel").IsVisible);
        Assert.True(s.Window.StudioToolsVisible);
        Assert.True(s.Window.StudioInspectorVisible);
        Assert.True(s.Item("Show Tools").IsChecked);
        Assert.True(s.Item("Show Inspector").IsChecked);
        Assert.InRange(Math.Abs(s.View.Bounds.Width - before), 0, 1);
    }

    [AvaloniaFact]
    public void Repeated_Initialization_Does_Not_Duplicate_The_Studio_Menu()
    {
        var window = new MainWindow();
        try
        {
            window.InitializeStudioLayout();
            window.InitializeStudioLayout();
            window.InitializeStudioLayout();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();

            var menu = window.GetLogicalDescendants().OfType<Menu>().First();
            Assert.Equal(1, menu.Items.OfType<MenuItem>()
                .Count(item => AutomationProperties.GetName(item) == "Studio"));

            var studio = menu.Items.OfType<MenuItem>()
                .Single(item => AutomationProperties.GetName(item) == "Studio");
            Assert.Equal(1, studio.Items.OfType<MenuItem>()
                .Count(item => AutomationProperties.GetName(item) == "Show Tools"));
            Assert.Equal(1, studio.Items.OfType<MenuItem>()
                .Count(item => AutomationProperties.GetName(item) == "Workspace Layouts"));
            Assert.True(window.StudioLayoutInitialized);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
