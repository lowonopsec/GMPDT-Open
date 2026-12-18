// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly FilePickerFileType EditorThemeFileType = new("GMPDT theme (*.json)")
        {
            Patterns = new[] { "*.json" },
        };

        internal static async Task<bool> ExportPickedEditorThemeAsync(Window owner, string path,
            EditorThemePalette palette, Func<bool> canContinue)
        {
            if (!canContinue()) return false;
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".json";
            bool overwrite = File.Exists(path);
            if (overwrite && !await Dialogs.Confirm(owner, "Replace existing theme?",
                $"Replace {Path.GetFileName(path)} with the exported theme?")) return false;
            if (!canContinue()) return false;

            palette.Write(path, overwrite);
            return true;
        }

        internal EditorThemePalette CurrentEditorTheme { get; private set; } = EditorThemePalette.Black;
        private bool editingEditorTheme;

        private void InitializeEditorTheme()
        {
            if (!RestoreStandaloneTheme(StandaloneThemeRoot))
                ApplyEditorAppearance(EditorThemePreferences.LoadStartup());
            Closed += (_, _) => ClearStandaloneTheme();
        }

        internal void ApplyEditorTheme(EditorThemePalette palette, Window dialog = null)
        {
            ClearStandaloneTheme();
            ApplyEditorAppearance(palette, dialog);
        }

        private void ApplyEditorAppearance(EditorThemePalette palette, Window dialog = null)
        {
            var previous = CurrentEditorTheme;
            bool packageTransition = ThemeSurfaces.HasPackageChrome(this) || StandaloneChromeByPalette.TryGetValue(palette, out _);
            var inherited = packageTransition
                ? Descendants(this).Where(x => x.IsVisible && AppliedSkins.TryGetValue(x, out var applied) &&
                    ReferenceEquals(applied.Palette, previous)).ToArray()
                : Array.Empty<Window>();
            DismissPeriodEffects();
            CurrentEditorTheme = palette;
            SetThemeResources(this, palette);
            ApplyPeriodWorkspaceLayout();
            ApplySkinOverlays(palette.Skin);
            StyleBrushCollection(brushCollectionBox, palette);
            ThemeFloatingStudioPanels(palette);
            RefreshSettingsTheme(palette);
            foreach (var owned in inherited) SetThemeResources(owned, palette);
            if (dialog != null) SetThemeResources(dialog, palette);
        }

        private static IEnumerable<Window> Descendants(Window owner)
        {
            foreach (var child in owner.OwnedWindows)
            {
                yield return child;
                foreach (var deeper in Descendants(child)) yield return deeper;
            }
        }

        internal static void SetThemeResources(Window target, EditorThemePalette palette)
        {
            foreach (var role in EditorThemePalette.Roles)
                target.Resources["GmpdtTheme" + role] = new SolidColorBrush(palette[role]);
            bool packageTransition = ThemeSurfaces.HasPackageChrome(target) || StandaloneChromeByPalette.TryGetValue(palette, out _);
            if (!packageTransition) SetWindowInk();
            target.RequestedThemeVariant = palette.Skin == null ? ThemeVariant.Default :
                IsLight(palette[EditorThemeRole.Surface]) ? ThemeVariant.Light : ThemeVariant.Dark;
            SetSkinStyles(target, palette);
            // ThemeVariant first: changing Fluent's variant can invalidate a window's
            // previous theme-local current value in already-open package dialogs.
            if (packageTransition) SetWindowInk();

            void SetWindowInk()
            {
                target.SetCurrentValue(BackgroundProperty, new SolidColorBrush(palette[EditorThemeRole.Window]));
                target.SetCurrentValue(ForegroundProperty, new SolidColorBrush(palette[EditorThemeRole.Text]));
            }
        }

        internal async Task EditEditorThemeAsync(string startupPath, Window owner = null)
        {
            if (editingEditorTheme || windowClosed) return;
            editingEditorTheme = true;
            var original = CurrentEditorTheme;
            bool saved = false;
            try
            {
                await ShowEditorThemeDialogAsync(startupPath, original, () => saved = true, owner ?? this);
            }
            finally
            {
                if (!saved && _standaloneTheme == null) ApplyEditorTheme(original);
                editingEditorTheme = false;
            }
        }

        private async Task ShowEditorThemeDialogAsync(string startupPath, EditorThemePalette original, Action markSaved, Window owner)
        {
            var dialog = new Window
            {
                Title = "GMPDT Theme", Width = 540, SizeToContent = SizeToContent.Height, MaxHeight = 720,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, CanResize = true,
            };

            var preset = new ComboBox
            {
                Width = 250,
                ItemsSource = new[] { "Choose a preset…" }
                    .Concat(EditorThemePalette.Presets.Select(x => x.Name)).ToArray(),
                SelectedIndex = 0,
            };
            AutomationProperties.SetName(preset, "Theme preset");
            var skinPreset = new ComboBox
            {
                Width = 250, SelectedIndex = 0,
                ItemsSource = new[] { "Choose a full skin…" }.Concat(EditorThemeSkin.Presets.Select(x => x.Name)).ToArray(),
            };
            AutomationProperties.SetName(skinPreset, "Full skin theme");
            AddFullSkinPreviews(skinPreset);
            var fields = new Dictionary<EditorThemeRole, TextBox>();
            var chips = new Dictionary<EditorThemeRole, Button>();
            var rows = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("155,*"),
                RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", EditorThemePalette.Roles.Count + 3))),
                RowSpacing = 7,
            };

            void AddRow(int row, string label, Control input)
            {
                if (label != null)
                {
                    var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetRow(caption, row);
                    rows.Children.Add(caption);
                }
                Grid.SetRow(input, row);
                Grid.SetColumn(input, 1);
                if (label == null)
                {
                    Grid.SetColumn(input, 0);
                    Grid.SetColumnSpan(input, 2);
                }
                rows.Children.Add(input);
            }

            AddRow(0, "Full skin", skinPreset);
            AddRow(1, "Color palette theme", preset);
            foreach (var role in EditorThemePalette.Roles)
            {
                string label = role switch
                {
                    EditorThemeRole.Window => "Window and menus",
                    EditorThemeRole.Surface => "Panels and toolbars",
                    EditorThemeRole.Raised => "Headers and hover",
                    EditorThemeRole.Canvas => "Canvas surround",
                    EditorThemeRole.Muted => "Secondary text",
                    _ => role.ToString(),
                };
                var field = new TextBox { Width = 134 };
                var chip = new Button { Content = "Pick…", Width = 74, HorizontalContentAlignment = HorizontalAlignment.Center };
                AutomationProperties.SetName(field, label + " hex color");
                chip.Classes.Add("unskinned");
                AutomationProperties.SetName(chip, "Pick " + label.ToLowerInvariant() + " color");
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                pair.Children.Add(field);
                pair.Children.Add(chip);
                fields.Add(role, field);
                chips.Add(role, chip);
                AddRow((int)role + 2, label, pair);
            }

            var import = new Button { Content = "Import…" };
            var export = new Button { Content = "Export…" };
            var advanced = new Button { Content = "Advanced Skin…" };
            var reset = new Button { Content = "Reset to Black" };
            var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            actions.Children.Add(import);
            actions.Children.Add(export);
            actions.Children.Add(advanced);
            actions.Children.Add(reset);
            AddRow(EditorThemePalette.Roles.Count + 2, null, actions);

            var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 70 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 70 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(status, "Theme status");
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
            footer.Children.Add(status);
            Grid.SetColumn(apply, 1);
            Grid.SetColumn(cancel, 2);
            footer.Children.Add(apply);
            footer.Children.Add(cancel);
            var layout = new DockPanel { Margin = new Thickness(14) };
            footer.Margin = new Thickness(0, 12, 0, 0);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(new ScrollViewer { Content = rows });
            dialog.Content = layout;

            EditorThemePalette validPalette = original;
            EditorThemeSkin skin = original.Skin;
            bool updating = false;
            bool closed = false;
            dialog.Closed += (_, _) => closed = true;

            void Preview()
            {
                if (updating || closed || windowClosed) return;
                var colors = new Color[EditorThemePalette.Roles.Count];
                foreach (var role in EditorThemePalette.Roles)
                {
                    if (!EditorThemePalette.TryParseColor(fields[role].Text, out colors[(int)role]))
                    {
                        status.Text = "Use a hex color such as #202020.";
                        apply.IsEnabled = export.IsEnabled = false;
                        return;
                    }
                }

                if (validPalette.Skin != skin || !validPalette.SameColors(new EditorThemePalette(colors)))
                    validPalette = new EditorThemePalette(colors, skin);
                updating = true;
                try
                {
                    preset.SelectedIndex = 1 + Enumerable.Range(0, EditorThemePalette.Presets.Count)
                        .FirstOrDefault(i => validPalette.SameAppearance(EditorThemePalette.Presets[i].Palette), -1);
                    skinPreset.SelectedIndex = 1 + Enumerable.Range(0, EditorThemeSkin.Presets.Count)
                        .FirstOrDefault(i => validPalette.SameAppearance(EditorThemeSkin.Presets[i].Palette), -1);
                }
                finally { updating = false; }

                foreach (var role in EditorThemePalette.Roles)
                {
                    var color = validPalette[role];
                    chips[role].Background = new SolidColorBrush(color);
                    chips[role].Foreground = (color.R * 299 + color.G * 587 + color.B * 114) < 128000
                        ? Brushes.White : Brushes.Black;
                }
                status.Text = "";
                apply.IsEnabled = export.IsEnabled = true;
                if (_standaloneTheme == null) ApplyEditorTheme(validPalette, dialog);
                else SetThemeResources(dialog, validPalette);
            }

            void Populate(EditorThemePalette palette)
            {
                if (closed || windowClosed) return;
                skin = palette.Skin;
                updating = true;
                try
                {
                    foreach (var role in EditorThemePalette.Roles)
                        fields[role].Text = EditorThemePalette.Hex(palette[role]);
                }
                finally { updating = false; }
                Preview();
            }

            preset.SelectionChanged += (_, _) =>
            {
                if (!updating && preset.SelectedIndex > 0)
                    Populate(EditorThemePalette.Presets[preset.SelectedIndex - 1].Palette);
            };
            skinPreset.SelectionChanged += (_, _) =>
            {
                if (!updating && skinPreset.SelectedIndex > 0)
                    Populate(EditorThemeSkin.Presets[skinPreset.SelectedIndex - 1].Palette);
            };
            foreach (var role in EditorThemePalette.Roles)
            {
                fields[role].TextChanged += (_, _) => Preview();
                chips[role].Click += async (_, _) =>
                {
                    var color = validPalette[role];
                    var chosen = await Dialogs.ColorPicker(dialog, System.Drawing.Color.FromArgb(color.R, color.G, color.B),
                        "Choose Theme Color");
                    if (!closed && !windowClosed && chosen is { } value)
                        fields[role].Text = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
                };
            }
            advanced.Click += async (_, _) =>
            {
                var edited = await AdvancedThemeDialog.EditAsync(dialog, validPalette);
                if (edited.Accepted && !closed && !windowClosed)
                {
                    skin = edited.Skin;
                    Preview();
                }
            };
            reset.Click += (_, _) => Populate(EditorThemePalette.Black);
            import.Click += async (_, _) =>
            {
                try
                {
                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Import Theme", AllowMultiple = false, FileTypeFilter = new[] { EditorThemeFileType },
                    });
                    if (files.Count == 0) return;
                    using var file = files[0];
                    if (closed || windowClosed) return;
                    var path = file.TryGetLocalPath() ?? throw new IOException("Choose a theme file on this computer.");
                    Populate(EditorThemePalette.Read(path));
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not import theme", error.Message);
                }
            };
            export.Click += async (_, _) =>
            {
                if (!export.IsEnabled) return;
                var toExport = validPalette;
                try
                {
                    using var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Export Theme", ShowOverwritePrompt = false, SuggestedFileName = "GMPDT Theme.json", DefaultExtension = "json",
                        FileTypeChoices = new[] { EditorThemeFileType },
                    });
                    if (file == null || closed || windowClosed) return;
                    var path = file.TryGetLocalPath() ?? throw new IOException("Choose a location on this computer.");
                    await ExportPickedEditorThemeAsync(dialog, path, toExport, () => !closed && !windowClosed);
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not export theme", error.Message);
                }
            };
            apply.Click += async (_, _) =>
            {
                if (!apply.IsEnabled || closed || windowClosed) return;
                try
                {
                    if (string.IsNullOrWhiteSpace(startupPath)) throw new IOException("No configuration folder is available.");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(startupPath))!);
                    validPalette.Write(startupPath);
                    if (_standaloneTheme != null)
                    {
                        if (standaloneThemeStorage is { } root) File.Delete(Path.Combine(root, PackageSelectionFile));
                        ApplyEditorTheme(validPalette);
                    }
                    markSaved();
                    dialog.Close();
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    if (!closed && !windowClosed) await Dialogs.Info(dialog, "Could not save theme", error.Message);
                }
            };
            cancel.Click += (_, _) => dialog.Close();

            Populate(original);
            await dialog.ShowDialog(owner);
        }
    }
}
