// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private BrushPreset brushPreset = BrushPreset.Builtins[0];
        // The Windows reference splits the builtin library into "Digital illustration" and
        // "Other brushes" at Watercolor; keep the same boundary and source order.
        private static readonly int OtherBrushesStart =
            Array.FindIndex(BrushPreset.Builtins, preset => preset.Name == "Watercolor");
        private static readonly BrushPreset[] DigitalIllustrationPresets =
            BrushPreset.Builtins.Take(OtherBrushesStart).ToArray();
        private static readonly BrushPreset[] OtherBrushPresets =
            BrushPreset.Builtins.Skip(OtherBrushesStart).ToArray();

        private readonly Dictionary<BrushPreset, Bitmap> brushPreviews = new();
        private ComboBox brushCollectionBox;
        private TextBox brushSearchBox;
        private Button brushFavoriteButton;
        private TextBlock brushListEmpty;
        private bool syncingBrushList;

        // Avalonia geometries belong to the dispatcher that created them.
        private readonly Geometry showBrushDrawerChevron = Geometry.Parse("M2.5,2.5 L6.5,7 L2.5,11.5");
        private readonly Geometry hideBrushDrawerChevron = Geometry.Parse("M6.5,2.5 L2.5,7 L6.5,11.5");
        private bool brushDrawerCollapsed;

        private void OnBrushDrawerToggle(object sender, RoutedEventArgs e)
        {
            if (tool != PaintTool.Brush || sender is not ToggleButton toggle) return;
            brushDrawerCollapsed = toggle.IsChecked != true;
            SyncBrushDrawerVisibility();
        }

        private void SyncBrushDrawerVisibility()
        {
            bool raster = ActivePrecisionPane == null;
            bool paintbrush = raster && tool == PaintTool.Brush;
            if (this.FindControl<Control>("BrushPane") is { } pane)
                pane.IsVisible = (raster && tool == PaintTool.Recolor) || (paintbrush && !brushDrawerCollapsed);
            if (this.FindControl<ToggleButton>("BrushDrawerToggle") is { } toggle)
            {
                toggle.IsVisible = paintbrush;
                toggle.IsChecked = !brushDrawerCollapsed;
                if (toggle.Content is Avalonia.Controls.Shapes.Path chevron)
                    chevron.Data = brushDrawerCollapsed ? showBrushDrawerChevron : hideBrushDrawerChevron;
                ToolTip.SetTip(toggle, brushDrawerCollapsed ? "Show Brushes drawer" : "Hide Brushes drawer");
            }
            SyncPeriodToolPicker();
            SyncPeriodBrushRow();
        }

        private void InitializeBrushPane()
        {
            var list = this.FindControl<ListBox>("BrushPaneList");
            if (list == null) return;

            InstallBrushCollectionSwitch();
            InstallBrushSearch(list);
            InstallCustomBrushActions();

            Closed += (_, _) =>
            {
                foreach (var preview in brushPreviews.Values) preview?.Dispose();
                brushPreviews.Clear();
                DisposePeriodBrushSwatches();
            };

            RefreshBrushCatalog();
        }

        private static void StyleBrushCollection(ComboBox combo, EditorThemePalette palette)
        {
            if (combo == null) return;
            if (palette.Skin == null)
            {
                combo.Background = Brushes.Black;
                combo.BorderBrush = new SolidColorBrush(Color.Parse("#9A9A9A"));
                combo.BorderThickness = new Thickness(1);
            }
            else
            {
                // The foreground and state surfaces must come from the same skin resources.
                combo.ClearValue(BackgroundProperty);
                combo.ClearValue(BorderBrushProperty);
                combo.ClearValue(BorderThicknessProperty);
            }
        }

        // Replaces the static "Digital illustration" caption with the original collection
        // switch, keeping its DockPanel.Top slot and blocky border styling.
        private void InstallBrushCollectionSwitch()
        {
            var pane = this.FindControl<DockPanel>("BrushPane");
            var placeholder = pane?.Children.OfType<Border>()
                .FirstOrDefault(border => border.Child is TextBlock { Text: "Digital illustration" });

            var combo = new ComboBox
            {
                Margin = new Thickness(2, 0, 6, 0),
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            StyleBrushCollection(combo, CurrentEditorTheme);
            AutomationProperties.SetName(combo, "Brush collection");
            combo.Items.Add("Digital illustration");
            combo.Items.Add("Other brushes");
            combo.Items.Add("Custom");
            combo.Items.Add("Favorites");
            combo.SelectedIndex = 0;
            DockPanel.SetDock(combo, Dock.Top);
            combo.SelectionChanged += OnBrushCollectionChanged;
            brushCollectionBox = combo;

            if (pane == null) return;
            if (placeholder != null)
            {
                int index = pane.Children.IndexOf(placeholder);
                pane.Children.RemoveAt(index);
                pane.Children.Insert(index, combo);
            }
            else
            {
                pane.Children.Insert(Math.Min(1, pane.Children.Count), combo);
            }
        }

        private void InstallBrushSearch(ListBox list)
        {
            var pane = this.FindControl<DockPanel>("BrushPane");
            if (pane == null || brushCollectionBox == null) return;
            var row = new DockPanel { Margin = new Thickness(2, 2, 6, 2) };
            brushFavoriteButton = new Button { Margin = new Thickness(4, 0, 0, 0), MinWidth = 30 };
            brushFavoriteButton.Click += async (_, _) =>
            {
                try { if (!windowClosed) ToggleCurrentBrushFavorite(); }
                catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
                {
                    if (!windowClosed) await Dialogs.Info(this, "Brush library", error.Message);
                }
            };
            DockPanel.SetDock(brushFavoriteButton, Dock.Right);
            row.Children.Add(brushFavoriteButton);
            brushSearchBox = new TextBox { PlaceholderText = "Find a brush", FontSize = 11, MaxLength = 128 };
            ToolTip.SetTip(brushSearchBox, "Search all brush collections by name, collection, group, or usage notes");
            AutomationProperties.SetName(brushSearchBox, "Search all brush presets");
            brushSearchBox.TextChanged += (_, _) =>
            {
                if (!syncingBrushList && !windowClosed) RebuildBrushList(list);
            };
            brushSearchBox.KeyDown += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(brushSearchBox.Text)) return;
                if (e.Key == Key.Escape) ClearBrushSearch();
                else if (e.Key == Key.Enter && list.ItemCount > 0) list.SelectedIndex = 0;
                else return;
                e.Handled = true;
            };
            row.Children.Add(brushSearchBox);
            DockPanel.SetDock(row, Dock.Top);
            int index = pane.Children.IndexOf(brushCollectionBox) + 1;
            pane.Children.Insert(index, row);
            brushListEmpty = new TextBlock { FontSize = 11, Margin = new Thickness(8, 6), IsVisible = false };
            DockPanel.SetDock(brushListEmpty, Dock.Top);
            pane.Children.Insert(index + 1, brushListEmpty);
        }

        private void ClearBrushSearch()
        {
            if (brushSearchBox?.Text?.Length > 0) brushSearchBox.Text = "";
        }

        // The pane search is the single brush-finding workflow: it spans every
        // collection (digital, other, Anime / VN, custom and custom groups)
        // and matches name, collection/family, group assignment, and usage
        // notes. Favorites remain a collection of their own next to it.
        private BrushPreset[] SearchBrushPresets(string query)
        {
            var terms = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            var assignments = ReadBrushCatalog().Assignments;
            return BrushPreset.Builtins.Concat(BuiltInBrushFamilies.All).Concat(CustomBrushPresets)
                .Where(preset =>
                {
                    string purpose = BuiltInBrushFamilies.UseCaseFor(preset);
                    string collection = BuiltInBrushFamilies.CollectionFor(preset);
                    string family = FamilyFor(preset, assignments);
                    return terms.All(term => preset.Name.Contains(term, comparison) ||
                        purpose?.Contains(term, comparison) == true || collection?.Contains(term, comparison) == true ||
                        family?.Contains(term, comparison) == true);
                })
                .OrderBy(preset => preset.Name.Equals(query, comparison) ? 0 :
                    preset.Name.StartsWith(query, comparison) ? 1 :
                    terms.All(term => preset.Name.Contains(term, comparison)) ? 2 : 3)
                .ToArray();
        }

        private static string FamilyFor(BrushPreset preset, IReadOnlyDictionary<string, string> assignments)
        {
            if (DigitalIllustrationPresets.Any(item => ReferenceEquals(item, preset))) return "Digital illustration";
            if (OtherBrushPresets.Any(item => ReferenceEquals(item, preset))) return "Other brushes";
            if (BuiltInBrushFamilies.CollectionFor(preset) is { } collection) return collection;
            if (assignments.TryGetValue(preset.Name, out var group)) return $"Custom / {group}";
            return "Custom";
        }

        private void UpdateBrushFavoriteButton()
        {
            if (brushFavoriteButton == null) return;
            var favorite = FavoriteFor(brushPreset);
            bool added = ReadBrushFavorites().Any(favorite.Matches);
            brushFavoriteButton.Content = added ? "★" : "☆";
            brushFavoriteButton.IsEnabled = !favorite.Custom || FindCustomBrush(favorite.Name) != null;
            string action = added ? "Remove current brush from favorites" : "Add current brush to favorites";
            AutomationProperties.SetName(brushFavoriteButton, action);
            ToolTip.SetTip(brushFavoriteButton, action);
        }

        private void InstallCustomBrushActions()
        {
            var pane = this.FindControl<DockPanel>("BrushPane");
            if (pane == null || brushCollectionBox == null) return;
            var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4) };
            brushCommandStrip = commands;
            DockPanel.SetDock(commands, Dock.Top);
            pane.Children.Insert(pane.Children.IndexOf(brushCollectionBox) + 1, commands);
            Add("Import", ImportBrushPresetAsync, true);
            Add("Edit", async () => { await EditBrushDynamicsAsync(); }, true);
            Add("Export", async () => await ExportBrushPresetAsync(), false);
            commands.Children.Add(CreateBrushCatalogButton());

            void Add(string label, Func<System.Threading.Tasks.Task> run, bool revealCustom)
            {
                var button = new Button { Content = label, Padding = new Thickness(6, 3) };
                ToolTip.SetTip(button, label + " brush preset");
                button.Click += async (_, _) =>
                {
                    var original = brushPreset;
                    await run();
                    if (windowClosed || !revealCustom || ReferenceEquals(original, brushPreset)) return;
                    ClearBrushSearch();
                    brushCollectionBox.SelectedIndex = 2;
                    RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
                };
                commands.Children.Add(button);
            }
        }

        private void OnBrushCollectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingBrushList) return;
            ClearBrushSearch();
            RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
        }

        private void RebuildBrushList(ListBox list)
        {
            if (list == null) return;
            string query = brushSearchBox?.Text?.Trim();
            bool searching = !string.IsNullOrEmpty(query);
            var presets = searching ? SearchBrushPresets(query) : brushCollectionBox?.SelectedItem switch
            {
                BrushGroupChoice group => GroupPresets(group.Name),
                AnimeBrushCollection collection => collection.Entries.Select(entry => entry.Preset).ToArray(),
                "Other brushes" => OtherBrushPresets,
                "Custom" => CustomBrushPresets.ToArray(),
                "Favorites" => FavoriteBrushPresets(),
                _ => DigitalIllustrationPresets,
            };

            // Repopulating while a preset is selected must not load brush defaults again:
            // track selection through the Tag and suppress the SelectionChanged handler.
            syncingBrushList = true;
            try
            {
                // A detached compact row can still have a presentation pass
                // pending. Strip its themed source while the cache is alive.
                if (periodBrushSwatches.Count > 0) ClearPeriodBrushPreviewSources(list);
                list.Items.Clear();
                foreach (var preset in presets)
                    list.Items.Add(CreateBrushRow(preset, deferPreview: searching || brushCollectionBox?.SelectedItem is "Favorites"));
                list.SelectedIndex = Array.FindIndex(presets, preset => ReferenceEquals(preset, brushPreset));
            }
            finally { syncingBrushList = false; }

            if (brushListEmpty != null)
            {
                brushListEmpty.IsVisible = presets.Length == 0 &&
                    (searching || brushCollectionBox?.SelectedItem is "Favorites");
                brushListEmpty.Text = searching ? "No matching brushes" : "No favorite brushes yet";
            }
            UpdateBrushDetails();
        }

        // Prefer the current view (including Favorites and search results) if it
        // already contains the new brush. Otherwise reveal its home collection.
        private void RevealSelectedBrush(BrushPreset preset)
        {
            if (syncingBrushList || brushCollectionBox == null ||
                this.FindControl<ListBox>("BrushPaneList") is not { } list) return;

            var target = list.Items.OfType<ListBoxItem>().FirstOrDefault(row => ReferenceEquals(row.Tag, preset));
            syncingBrushList = true;
            try
            {
                if (target != null)
                {
                    // Mirror the active preset without applying its defaults a second time.
                    list.SelectedItem = target;
                    return;
                }

                ClearBrushSearch();
                brushCollectionBox.SelectedItem = BuiltInBrushFamilies.CollectionFor(preset) is { } family
                    ? BuiltInBrushFamilies.Collections.Single(collection => collection.Name == family)
                    : DigitalIllustrationPresets.Any(item => ReferenceEquals(item, preset)) ? "Digital illustration"
                    : OtherBrushPresets.Any(item => ReferenceEquals(item, preset)) ? "Other brushes" : "Custom";
            }
            finally { syncingBrushList = false; }
            RebuildBrushList(list);
        }

        private ListBoxItem CreateBrushRow(BrushPreset preset, bool deferPreview)
        {
            if (periodTextControlsActive) return CreatePeriodBrushRow(preset, deferPreview);
            var row = new DockPanel { Height = illustrationBrushControls ? 27 : 48, Margin = new Thickness(5, 0, 2, 0) };
            var label = new TextBlock { Text = preset.Name, FontSize = 11, Margin = new Thickness(0, 1, 0, 1) };
            var preview = new Image
            {
                Width = illustrationBrushControls ? 64 : 185, Height = illustrationBrushControls ? 20 : 24,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            if (!deferPreview) preview.Source = GetBrushPreview(preset);
            else preview.Loaded += (_, _) =>
            {
                if (!windowClosed) preview.Source ??= GetBrushPreview(preset);
            };
            if (illustrationBrushControls)
            {
                DockPanel.SetDock(preview, Dock.Left);
                preview.Margin = new Thickness(0, 2, 6, 0);
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(preview);
                row.Children.Add(label);
            }
            else
            {
                DockPanel.SetDock(label, Dock.Top);
                row.Children.Add(label);
                row.Children.Add(preview);
            }
            var item = new ListBoxItem { Content = row, Tag = preset };
            AutomationProperties.SetName(item, preset.Name);
            if (BuiltInBrushFamilies.UseCaseFor(preset) is { } use)
            {
                ToolTip.SetTip(item, use);
                AutomationProperties.SetHelpText(item, use);
            }
            return item;
        }

        private Bitmap GetBrushPreview(BrushPreset preset)
        {
            if (brushPreviews.TryGetValue(preset, out var cached)) return cached;
            using var swatch = BrushPresetRaster.RenderPreview(preset);
            var preview = CreateThumbnail(swatch, 185, 24);
            brushPreviews[preset] = preview;
            return preview;
        }

        private void UpdateBrushDetails()
        {
            UpdateBrushFavoriteButton();
            SyncIllustrationBrushStabilization();
            var details = this.FindControl<TextBlock>("BrushPaneDetails");
            if (details == null) return;
            bool smoothing = this.FindControl<ToggleButton>("BrushSmoothing")?.IsChecked != false;
            details.Text = $"{brushPreset.Name}\nTaper {brushPreset.Taper:P0}  ·  Opacity {brushPreset.Opacity:P0}" +
                $"\nStabilization: {brushPreset.Stabilization:P0} ({(smoothing ? "Smooth stroke" : "raw")})";
            var use = BuiltInBrushFamilies.UseCaseFor(brushPreset);
            if (use != null)
            {
                details.Text += "\n" + use;
                details.TextWrapping = TextWrapping.Wrap;
                details.Height = double.NaN;
                details.MinHeight = 44;
                details.MaxHeight = 112;
            }
            else
            {
                details.Height = 44;
                details.TextWrapping = TextWrapping.NoWrap;
            }
            ToolTip.SetTip(details, use ??
                "Smooth stroke filters pointer moves by the preset stabilization, then applies the release point raw.");
        }

        private void OnBrushPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingBrushList) return;
            if ((sender as ListBox)?.SelectedItem is not ListBoxItem { Tag: BrushPreset preset }) return;
            if (!IsBuiltInBrush(preset))
            {
                SelectCustomBrushPreset(preset);
                return;
            }
            brushPreset = preset;
            UpdateBrushDetails();
            OnBrushPresetSelected(preset);
        }
    }
}
