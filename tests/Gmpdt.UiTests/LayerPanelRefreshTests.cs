// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LayerPanelRefreshTests
{
    [AvaloniaFact]
    public void Pixel_and_selection_commits_keep_layer_containers_and_refresh_the_changed_thumbnail()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            var list = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            var source = list.ItemsSource;
            Assert.Same(list.Items[0], Assert.Single(list.SelectedItems.Cast<object>()));
            var active = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(0));
            var lower = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(1));
            var preview = active.GetVisualDescendants().OfType<Image>().Last();
            var original = preview.Source;
            var other = lower.GetVisualDescendants().OfType<Image>().Last();
            var otherSource = other.Source;

            doc.Active.Bmp.SetPixel(50, 50, System.Drawing.Color.Magenta);
            doc.Commit("Stroke");
            Render(window);
            Assert.Same(source, list.ItemsSource);
            Assert.Same(active, list.ContainerFromIndex(0));
            Assert.Same(lower, list.ContainerFromIndex(1));
            Assert.NotSame(original, preview.Source);
            Assert.Same(otherSource, other.Source);
            var painted = preview.Source;
            doc.Commit("Select", pixels: false, selectionOnly: true);
            Render(window);
            Assert.Same(source, list.ItemsSource);
            Assert.Same(painted, preview.Source);

            doc.Undo();
            doc.Undo();
            Render(window);
            Assert.Same(original, preview.Source);
            doc.Redo();
            Render(window);
            Assert.Same(painted, preview.Source);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void Layer_visibility_hotkey_keeps_the_same_eye_focused_for_a_second_toggle()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            var list = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            var lower = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(1));
            var eye = lower.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("layerVisibility"));
            Assert.True(eye.Focus(NavigationMethod.Tab));
            foreach (bool expected in new[] { false, true })
            {
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Render(window);
                Assert.Equal(expected, doc.Layers[0].Visible);
                Assert.Equal(expected, eye.IsChecked);
                Assert.Equal(1, doc.Cur);
                Assert.True(eye.IsFocused);
            }
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void History_appends_in_place_and_discarded_redo_entries_do_not_survive_a_new_edit()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            var list = window.FindControl<ListBox>("HistoryList")!;
            var source = list.ItemsSource;
            doc.Commit("Paint", pixels: false);
            doc.Commit("Paint", pixels: false);
            Assert.Same(source, list.ItemsSource);
            Assert.Equal(doc.HI, list.SelectedIndex);
            doc.Undo();
            Assert.Equal(doc.HI, list.SelectedIndex);
            doc.Commit("Layer properties", pixels: false);
            Assert.Equal(doc.Hist.Select(s => s.Name), list.Items.Cast<string>());
            Assert.Equal(doc.HI, list.SelectedIndex);
            Assert.False(window.FindControl<Button>("RedoAction")!.IsEnabled);
            for (int i = 0; i < 65; i++) doc.Commit($"Layer {i}", pixels: false);
            Assert.Equal(doc.Hist.Select(s => s.Name), list.Items.Cast<string>());
            Assert.Equal(doc.HI, list.SelectedIndex);
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void Updated_layer_metadata_stays_available_when_the_column_is_narrow()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.Active.Settings = doc.Active.Settings with { Draft = true };
            doc.Active.RasterMask = new byte[doc.W * doc.H];
            doc.Commit("Layer metadata", pixels: false);
            var list = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            var row = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(0));
            var caption = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.Contains("Draft") == true);
            Assert.Contains("Mask", caption.Text);
            Assert.Equal(caption.Text, ToolTip.GetTip(caption));
            doc.Active.RasterMaskEnabled = false;
            doc.Commit("Disable mask", pixels: false);
            Render(window);
            Assert.Contains("Mask off", caption.Text);
            Assert.Equal(caption.Text, ToolTip.GetTip(caption));
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task FindDisabledEffectByStepAndEditItsStackWithoutUnhidingLayer()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.CanvasSize(48, 32, 0, 0);
            var recipe = EffectRecipe.VhsCover;
            doc.Active.Settings = doc.Active.Settings with
            {
                EffectStack = recipe with { Steps = recipe.Steps.SetItem(2, recipe.Steps[2] with { Enabled = false }) }
            };
            doc.Active.Visible = false;
            doc.Commit("Look", pixels: false);
            doc.AddLayer();
            int history = doc.HI;
            var list = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            var row = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(1));
            var caption = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), b => b.Text?.Contains("FX 2/3") == true);
            Assert.Contains("VHS Cover", caption.Text);
            Assert.Equal(caption.Text, ToolTip.GetTip(caption));
            window.FindControl<MenuItem>("LayerFinder")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var finder = Assert.Single(window.OwnedWindows);
            Render(finder);
            var controls = finder.GetVisualDescendants().ToArray();
            var results = Assert.Single(controls.OfType<ListBox>(), box => box.GetType() == typeof(ListBox));
            var query = Assert.Single(controls.OfType<TextBox>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Search layers");
            var edit = Assert.Single(controls.OfType<Button>(), button => Equals(button.Content, "Edit effects…"));
            Assert.False(edit.IsVisible);
            Assert.Single(controls.OfType<ComboBox>()).SelectedItem = "Effects";
            Assert.Equal(1, results.ItemCount);
            query.Text = "not a match";
            Render(finder);
            Assert.Equal(0, results.ItemCount);
            Assert.False(edit.IsVisible);
            query.Text = "film grain";
            Render(finder);
            Assert.Contains("Film Grain (off)", Assert.Single(results.Items.Cast<object>()).ToString());
            Assert.True(edit.IsVisible);
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 100 && !window.OwnedWindows.Any(w => w.Title == "Layer Effect Stack"); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            var dialog = Assert.Single(window.OwnedWindows, w => w.Title == "Layer Effect Stack");
            Render(dialog);
            Assert.Equal(0, doc.Cur);
            Assert.False(doc.Active.Visible);
            Assert.Equal(history, doc.HI);
            Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>()).SelectedIndex = 2;
            foreach (string name in new[] { "Toggle Effect", "Apply" })
                Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, name))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 100 && doc.HI == history; i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Render(window);
            Assert.Equal(history + 1, doc.HI);
            Assert.False(doc.Active.Visible);
            Assert.Contains("FX 3/3", caption.Text);
            doc.Undo();
            Render(window);
            Assert.Contains("FX 2/3", caption.Text);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            doc.MarkSaved();
            window.Close();
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }
}
