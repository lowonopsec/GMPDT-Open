// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool effectDiscoveryOpen;
    internal string EffectFavoritesPath { get; set; }
    internal string EffectRecentsPath { get; set; }
    private string[] sessionRecentEffects = Array.Empty<string>();

    private static bool IsEffectPreferenceError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException;

    // Called only by RememberCommittedEffect after an editor command has finished
    // applying. Performed after the history commit; preference I/O cannot undo an edit.
    private void RememberRecentEffect(Effect effect)
    {
        string id = effect.PluginEffectId != null ? "plugin:" + effect.PluginEffectId :
            effect is CustomPixelFilter.AuthoredEffect ? EffectDiscovery.CustomFilterId :
            Fx.Adjust.Contains(effect) ? "adjustment:" + effect.Key :
            Fx.Effects.Contains(effect) ? "effect:" + effect.Key : null;
        if (id == null) return;
        sessionRecentEffects = EffectRecentsStore.Promote(id, sessionRecentEffects);
        try
        {
            if (EffectRecentsPath != null)
                EffectRecentsStore.Write(EffectRecentsPath,
                    EffectRecentsStore.Promote(id, EffectRecentsStore.Read(EffectRecentsPath)));
        }
        catch (Exception error) when (IsEffectPreferenceError(error)) { System.Diagnostics.Trace.WriteLine(error); }
    }

    private string[] RecentEffectIds()
    {
        try
        {
            return sessionRecentEffects.Concat(EffectRecentsStore.Read(EffectRecentsPath))
                .Distinct(EffectDiscovery.Ids).Take(EffectRecentsStore.MaxEntries).ToArray();
        }
        catch (Exception error) when (IsEffectPreferenceError(error))
        {
            // A damaged preference file is not auto-overwritten; this session still works.
            return sessionRecentEffects;
        }
    }

    private void InitializeEffectDiscovery()
    {
        var config = StudioProfileStore.ResolveDirectory();
        EffectFavoritesPath = config == null ? null : Path.Combine(config, "effect-favorites.json");
        EffectRecentsPath = config == null ? null : Path.Combine(config, "effect-recents.json");
        var menu = this.FindControl<MenuItem>("EffectsMenu");
        if (menu == null) return;
        var item = new MenuItem
        {
            Name = "FindEffectsMenu",
            Header = "_Find Effects…",
        };
        AutomationProperties.SetName(item, "Find Effects");
        item.Click += async (_, _) => await ShowEffectDiscoveryAsync();
        menu.Items.Insert(2, item);
    }

    internal async Task ShowEffectDiscoveryAsync()
    {
        if (effectDiscoveryOpen || windowClosed) return;
        effectDiscoveryOpen = true;
        try
        {
            string id = await ChooseEffectAsync();
            if (id == null || windowClosed) return;
            // Plugin catalog may have changed during the modal or via local MCP. Never run
            // a stale captured plugin object or a different effect with the same display name.
            var entry = EffectDiscovery.Catalog().FirstOrDefault(item => EffectDiscovery.Ids.Equals(item.Id, id));
            if (entry == null) return;
            if (entry.CustomFilter) { await EditCustomPixelFilterAsync(); return; }
            if (!entry.HasPreview) { await ApplyEffect(entry.Definition); return; }
            var tab = activeTab;
            if (tab != null && await PrepareEffectCommandAsync(tab))
                await ShowEffectPreview(tab, entry.Definition);
        }
        finally { effectDiscoveryOpen = false; }
    }

    private async Task<string> ChooseEffectAsync()
    {
        var window = new Window
        {
            Title = ThemeSurfaces.HasPeriodChrome(this) ? "Effects Library" : "Find Effects", Width = 490, Height = 560,
            MinWidth = 365, MinHeight = 390, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        bool period = ThemeSurfaces.HasPeriodChrome(this);
        var ownerTab = activeTab;
        var search = new TextBox { PlaceholderText = "Search effects, adjustments, and plugins", MaxLength = 96 };
        AutomationProperties.SetName(search, "Search effects");
        var category = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(category, "Effect category");
        var onlyFavorites = new CheckBox { Content = "Favorites only", VerticalAlignment = VerticalAlignment.Center };
        var onlyRecent = new CheckBox { Content = "Recent only", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(onlyRecent, "Recently applied effects, newest first. Opening or canceling a preview does not add to this list.");
        var results = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<EffectDiscoveryEntry>((entry, _) =>
            {
                // A recycled container temporarily has a null Content during list replacement.
                if (entry == null) return null;
                if (period) return PeriodChoice(new PeriodEffectRow(entry.Name, entry, Hint: entry.Category));
                var icon = OriginalMenuIcon(EditorIcons.ForEffect(entry.Name));
                var text = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = entry.Category.Replace("/", " / "), FontSize = 11, Opacity = .72,
                            TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                };
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8,
                    Children = { icon, text },
                };
                Grid.SetColumn(text, 1);
                AutomationProperties.SetName(row, entry.Name);
                return row;
            }),
        };
        AutomationProperties.SetName(results, "Effect results");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        AutomationProperties.SetName(status, "Effect discovery status");
        var count = new TextBlock { FontSize = 12, Opacity = .78 };
        AutomationProperties.SetName(count, "Effect result count");
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(detail, "Effect details");
        var favorite = new Button { Content = "Add Favorite", IsEnabled = false };
        AutomationProperties.SetName(favorite, "Toggle favorite effect");
        var preview = new Button { Content = "Preview…", IsEnabled = false, MinWidth = 85 };
        AutomationProperties.SetName(preview, "Preview selected effect");
        var cancel = new Button { Content = "Close", IsCancel = true, MinWidth = 75 };

        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
            Children = { category, onlyFavorites, onlyRecent } };
        Grid.SetColumn(onlyFavorites, 1);
        Grid.SetColumn(onlyRecent, 2);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
            Children = { favorite, cancel, preview } };
        favorite.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(cancel, 1);
        Grid.SetColumn(preview, 2);
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), RowSpacing = 8,
            Margin = new Thickness(14), Children = { search, filters, results, count, detail, status, actions },
        };
        for (int index = 1; index < panel.Children.Count; index++) Grid.SetRow(panel.Children[index], index);
        window.Content = panel;

        bool favoritesWritable = EffectFavoritesPath != null;
        HashSet<string> favorites;
        try { favorites = EffectFavoritesStore.Read(EffectFavoritesPath); }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            favorites = new(EffectDiscovery.Ids);
            favoritesWritable = false;
            status.Text = "Favorites could not be loaded. The saved file has not been changed.";
        }

        var recentIds = RecentEffectIds();
        var catalog = Array.Empty<EffectDiscoveryEntry>();
        var filtered = Array.Empty<EffectDiscoveryEntry>();
        string accepted = null;
        bool refreshing = false;
        bool CanPreview() => ownerTab != null && ReferenceEquals(ownerTab, activeTab);
        EffectDiscoveryEntry Selected() => results.SelectedItem as EffectDiscoveryEntry;

        void UpdateSelection()
        {
            var row = Selected();
            preview.IsEnabled = row != null && CanPreview();
            preview.Content = period ? "OPEN" : row != null && !row.HasPreview ? "Open Tool…" : "Preview…";
            AutomationProperties.SetName(preview, row != null && !row.HasPreview ? "Open selected tool" : "Preview selected effect");
            favorite.IsEnabled = row != null && favoritesWritable;
            favorite.Content = row != null && favorites.Contains(row.Id) ? "Remove Favorite" : "Add Favorite";
            detail.Text = row != null ?
                row.Description ?? (row.HasPreview ? "Opens a live canvas preview without applying the effect." : "Opens the existing tool; it has no standard live preview.")
                : "";
        }

        void FilterRows(string previous = null)
        {
            if (refreshing) return;
            previous ??= Selected()?.Id;
            bool showingRecent = onlyRecent.IsChecked == true;
            var byId = showingRecent ? catalog.ToDictionary(entry => entry.Id, EffectDiscovery.Ids) : null;
            var candidates = showingRecent
                ? recentIds.Where(byId.ContainsKey).Select(id => byId[id])
                : catalog;
            filtered = EffectDiscovery.Filter(candidates, search.Text, category.SelectedItem as string,
                onlyFavorites.IsChecked == true, favorites);
            results.ItemsSource = filtered;
            int selected = Array.FindIndex(filtered, item => EffectDiscovery.Ids.Equals(item.Id, previous));
            results.SelectedIndex = selected >= 0 ? selected : filtered.Length > 0 ? 0 : -1;
            int unavailable = onlyFavorites.IsChecked == true ? favorites.Count(id =>
                !catalog.Any(row => EffectDiscovery.Ids.Equals(row.Id, id))) : 0;
            count.Text = filtered.Length == 0 ? "No matching effects." :
                $"{filtered.Length} {(filtered.Length == 1 ? "result" : "results")}";
            if (showingRecent && recentIds.Length == 0) count.Text = "No effects applied yet.";
            if (unavailable > 0) count.Text += $" {unavailable} saved {(unavailable == 1 ? "favorite is" : "favorites are")} currently unavailable.";
            UpdateSelection();
        }

        void RefreshCatalog()
        {
            string previousCategory = category.SelectedItem as string;
            string previous = Selected()?.Id;
            refreshing = true;
            try
            {
                catalog = EffectDiscovery.Catalog();
                var categories = EffectDiscovery.Categories(catalog);
                category.ItemsSource = categories;
                category.SelectedItem = categories.FirstOrDefault(item => EffectDiscovery.Ids.Equals(item, previousCategory))
                    ?? EffectDiscovery.AllCategories;
            }
            finally { refreshing = false; }
            FilterRows(previous);
        }

        void Accept()
        {
            if (Selected() is not { } row || !CanPreview()) return;
            accepted = row.Id;
            window.Close();
        }

        if (period)
        {
            periodEffectLibraryWindow = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(periodEffectLibraryWindow, window)) periodEffectLibraryWindow = null;
            };
            window.Width = 800;
            window.Height = 600;
            window.MinWidth = 640;
            window.MinHeight = 475;
            window.Background = new SolidColorBrush(Color.Parse("#090505"));
            MarkPeriodList(results, "Effect results", "PeriodEffectLibraryResults");
            foreach (var text in new[] { count, detail, status }) text.Foreground = PeriodEffectQuiet;
            foreach (var check in new[] { onlyFavorites, onlyRecent }) check.Foreground = PeriodEffectInk;
            cancel.Content = "BACK";
            cancel.Margin = new Thickness(10, 0);
            preview.Content = "OPEN";
            foreach (var action in new[] { cancel, preview })
            {
                action.FontSize = 18;
                action.Foreground = PeriodEffectInk;
                if (ThemeSurfaces.PeriodHeadingFont(this) is { } heading) action.FontFamily = heading;
                action.Background = Brushes.Transparent;
                action.BorderThickness = new Thickness(0);
            }
            var title = PeriodEffectTitle("EFFECTS LIBRARY", 30);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            if (ThemeSurfaces.PeriodHeadingFont(this) is { } family) title.FontFamily = family;

            bool SelectExample(string id)
            {
                if (search.Text?.Length > 0) search.Text = "";
                category.SelectedItem = EffectDiscovery.AllCategories;
                onlyFavorites.IsChecked = false;
                onlyRecent.IsChecked = false;
                FilterRows(id);
                if (!EffectDiscovery.Ids.Equals(Selected()?.Id, id)) return false;
                FocusPeriodList(results);
                return true;
            }

            var samples = BuildPeriodEffectSamples(window, SelectExample);
            var film = new Border
            {
                Child = samples, Width = 484, Height = ownerTab == null ? 0 : 142,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            panel.Children.Clear();
            filters.Children.Clear();
            actions.Children.Clear();
            var sections = new StackPanel
            {
                Spacing = 9, Children = { category, onlyFavorites, onlyRecent, count, favorite },
            };
            var browser = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("164,*"), ColumnSpacing = 15,
                Children = { sections, results },
            };
            Grid.SetColumn(results, 1);

            // Reuse the real discovery controls, listeners and state. The themed
            // scene changes geometry only; the default palette keeps its picker.
            PeriodSceneVisuals.Word(cancel, "BACK", "#F2E3DB", "#AA2416", 22, window);
            PeriodSceneVisuals.Word(preview, "OPEN", "#F2E3DB", "#AA2416", 22, window);
            var lower = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { cancel, preview },
            };
            var scene = new Grid
            {
                Margin = new Thickness(42, 22, 42, 19), MaxWidth = 655, RowSpacing = 8,
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto,Auto"),
                Children = { title, film, search, browser, detail, status, lower },
            };
            for (int i = 1; i < scene.Children.Count; i++) Grid.SetRow(scene.Children[i], i);
            var art = new Border
            {
                Background = ThemeSurfaces.PeriodArt(this, "effects"), IsHitTestVisible = false,
            };
            var legibility = new Border { Background = new SolidColorBrush(Color.FromArgb(73, 0, 0, 0)), IsHitTestVisible = false };
            var root = new Grid { ClipToBounds = true, Children = { art, legibility, scene } };
            AutomationProperties.SetAutomationId(root, "PeriodEffectsLibrary");
            AddPeriodEffectStyles(root.Styles);
            window.Content = root;
        }

        // TextChanged is deferred. Keep the result and its action in sync
        // before the next Enter, even if the dispatcher has not painted yet.
        search.TextChanging += (_, _) => FilterRows();
        category.SelectionChanged += (_, _) => FilterRows();
        onlyFavorites.IsCheckedChanged += (_, _) =>
        {
            if (onlyFavorites.IsChecked == true && onlyRecent.IsChecked == true) onlyRecent.IsChecked = false;
            FilterRows();
        };
        onlyRecent.IsCheckedChanged += (_, _) =>
        {
            if (onlyRecent.IsChecked == true && onlyFavorites.IsChecked == true) onlyFavorites.IsChecked = false;
            FilterRows(onlyRecent.IsChecked == true ? recentIds.FirstOrDefault() : null);
        };
        results.SelectionChanged += (_, _) => UpdateSelection();
        results.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control source && (source is ListBoxItem ||
                source.FindAncestorOfType<ListBoxItem>() != null)) Accept();
        };
        preview.Click += (_, _) => Accept();
        cancel.Click += (_, _) => window.Close();
        favorite.Click += (_, _) =>
        {
            if (Selected() is not { } row || !favoritesWritable) return;
            var updated = new HashSet<string>(favorites, EffectDiscovery.Ids);
            if (!updated.Remove(row.Id)) updated.Add(row.Id);
            try
            {
                EffectFavoritesStore.Write(EffectFavoritesPath, updated);
                favorites = updated;
                status.Text = favorites.Contains(row.Id) ? "Favorite saved." : "Favorite removed.";
                FilterRows(row.Id);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                status.Text = "Could not update favorites: " + error.Message;
            }
        };

        window.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (category.IsDropDownOpen || e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                window.Close();
                return;
            }
            if (e.Key == Key.Enter && (search.IsKeyboardFocusWithin || results.IsKeyboardFocusWithin))
            {
                e.Handled = true;
                Accept();
            }
            else if (search.IsKeyboardFocusWithin && e.Key is Key.Up or Key.Down && filtered.Length > 0)
            {
                // Only proxy arrows from search. When a row has focus, the
                // ListBox moves focus and selection together itself.
                e.Handled = true;
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, filtered.Length - 1);
                results.ScrollIntoView(results.SelectedItem);
            }
        }, RoutingStrategies.Tunnel);
        if (ownerTab == null) status.Text = "Open an image to preview or apply an effect.";
        window.Opened += (_, _) => search.Focus();
        RefreshCatalog();
        PluginsRefreshed += RefreshCatalog;
        try { await window.ShowDialog(this); }
        finally { PluginsRefreshed -= RefreshCatalog; }
        // Do not switch a preview to another document if the active tab changed while browsing.
        return CanPreview() ? accepted : null;
    }
}
