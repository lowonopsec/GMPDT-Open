// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    internal Func<Window, string, string, Task<string>> PickWorkspaceProfile { get; set; } = PortableWorkspace.Pick;

    private async Task ManageStudioLayoutProfilesAsync()
    {
        var store = EnsureStudioProfiles();
        if (store == null)
        {
            await Dialogs.Info(this, "Manage Layouts", "Layout profiles are unavailable on this system.");
            return;
        }

        var profiles = new ListBox();
        AutomationProperties.SetName(profiles, "Saved workspace layouts");
        var empty = new TextBlock { Text = "Save a layout from the Studio menu or import one here.", TextWrapping = TextWrapping.Wrap };
        var import = new Button { Content = "Import…" };
        var export = new Button { Content = "Export…" };
        ToolTip.SetTip(import, "Add a saved layout without changing the current workspace");
        ToolTip.SetTip(export, "Share only the selected layout, without your keyboard shortcuts or artwork");
        var rename = new Button { Content = "Rename…" };
        var remove = new Button { Content = "Delete…" };
        var close = new Button { Content = "Close", IsCancel = true };
        var buttons = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 4,
            Children = { import, export, rename, remove, close },
        };
        var dialog = new Window
        {
            Title = "Manage Layouts", Width = 490, Height = 320, MinWidth = 300, MinHeight = 215,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = new Grid
            {
                Margin = new Thickness(14), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 8,
                Children = { profiles, empty, buttons },
            },
        };
        Grid.SetRow(buttons, 1);

        void Refresh(string keep = null)
        {
            var names = store.Load().Select(profile => profile.Name).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            profiles.ItemsSource = names;
            profiles.SelectedItem = keep;
            if (profiles.SelectedIndex < 0 && names.Length > 0) profiles.SelectedIndex = 0;
            empty.IsVisible = names.Length == 0;
            profiles.IsVisible = names.Length > 0;
            RefreshStudioProfileEntries();
        }

        void UpdateButtons() => export.IsEnabled = rename.IsEnabled = remove.IsEnabled = profiles.SelectedItem is string;
        profiles.SelectionChanged += (_, _) => UpdateButtons();
        close.Click += (_, _) => dialog.Close();
        import.Click += async (_, _) =>
        {
            try
            {
                var path = await PickWorkspaceProfile(dialog, "Import layout", PortableWorkspace.LayoutSuffix);
                if (path == null) return;
                var layout = PortableWorkspace.ReadLayout(path);
                var name = layout.Name;
                while (dialog.IsVisible)
                {
                    name = await Dialogs.Prompt(dialog, "Import Layout", "Save a copy as", name);
                    if (name == null || !dialog.IsVisible) return;
                    if (store.Save(layout.WithName(name), replace: false))
                    {
                        Refresh(name.Trim());
                        return;
                    }
                    await Dialogs.Info(dialog, "Layout name in use", "Choose a different name to keep both layouts.");
                }
            }
            catch (Exception error) when (PortableWorkspace.IsFileError(error))
            {
                if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not import layout", error.Message);
            }
        };
        export.Click += async (_, _) =>
        {
            if (profiles.SelectedItem is not string name) return;
            try
            {
                var selected = store.Find(name) ?? throw new InvalidOperationException("This layout is no longer available.");
                await PortableWorkspace.Export(dialog, "Layout", PortableWorkspace.LayoutSuffix, PortableWorkspace.ExportLayout(selected));
            }
            catch (Exception error) when (PortableWorkspace.IsFileError(error))
            {
                if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not export layout", error.Message);
            }
        };
        rename.Click += async (_, _) =>
        {
            if (profiles.SelectedItem is not string name) return;
            string replacement = await Dialogs.Prompt(dialog, "Rename Layout", "New layout name", name);
            if (replacement == null || !dialog.IsVisible) return;
            try
            {
                if (!store.Rename(name, replacement)) throw new InvalidOperationException("The saved layout is no longer available.");
                Refresh(replacement.Trim());
            }
            catch (Exception error) { await Dialogs.Info(dialog, "Could not rename layout", error.Message); }
        };
        remove.Click += async (_, _) =>
        {
            if (profiles.SelectedItem is not string name ||
                !await Dialogs.Confirm(dialog, "Delete Layout?", $"Delete the saved layout “{name}”?") || !dialog.IsVisible) return;
            try
            {
                store.Delete(name);
                Refresh();
            }
            catch (Exception error) { await Dialogs.Info(dialog, "Could not delete layout", error.Message); }
        };

        Refresh();
        UpdateButtons();
        await dialog.ShowDialog(this);
    }
}
