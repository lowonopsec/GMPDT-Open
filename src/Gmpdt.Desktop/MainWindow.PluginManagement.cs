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
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    /// <summary>
    /// Avalonia parity for the WinForms <c>PluginUi.cs</c> trusted local plugin manager.
    /// Discovery, validation, enable/disable policy and the trusted settings file all come
    /// from the shared <see cref="PluginHost"/> in Core; this file only adds the portable UI
    /// and the hook surface the desktop root needs.
    ///
    /// Effect listings are refreshed with the catalog. Installing from an explicitly
    /// picked local folder still requires consent; folder drops are not install actions.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal const string PluginManagerTitle = "GMPDT Plugins";
        internal const string PluginDetectHint =
            "Detect refreshes the list. Apply saves your changes and runs newly enabled plugins.";
        internal const string PluginEnableConsent =
            "Trust and run this version of the plugin? Its code runs inside GMPDT with your account permissions. " +
            "Any changed package needs new approval. Disabling it prevents future loads; restart to end this session.";
        internal const string PluginInstallConsentFormat =
            "Install {0} ({1}) without enabling it? Review it in Manage Plugins before granting code your account permissions.";

        /// <summary>
        /// Raised after <see cref="RefreshPlugins"/> reloads the trusted catalog. The root
        /// uses this to rebuild the plugin menu, invalidate tab composites and audit the
        /// reload. This file never touches the menu or tabs itself.
        /// </summary>
        internal event Action PluginsRefreshed;

        /// <summary>
        /// Optional audited transport for "Open Plugins Folder".
        /// The argument is an absolute path to an existing plugins root. When
        /// null, the manager opens no process and only reports the path.
        /// </summary>
        internal Func<string, Task> PluginPathLauncher { get; set; }

        /// <summary>Production catalog/settings view used by the manager UI.</summary>
        internal sealed class PluginManagerContext
        {
            public Func<string> Root;
            public Func<bool> UsePreferences;
            public Func<IReadOnlyList<PluginHost.Package>> Packages;
            public Func<string> CatalogError;
            public Func<HashSet<string>> ReadEnabled;
            public Action RefreshCatalog;
            public Action<IReadOnlyDictionary<string, string>> SaveEdits;
        }

        private PluginManagerContext DefaultPluginManagerContext() => new()
        {
            Root = () => PluginHost.Root,
            UsePreferences = () => PluginHost.UsePreferences,
            Packages = () => PluginHost.Packages,
            CatalogError = () => PluginHost.CatalogError,
            ReadEnabled = () => PluginHost.ReadEnabled(),
            RefreshCatalog = RefreshPlugins,
            SaveEdits = PluginHost.SaveApprovalEdits,
        };

        // ------------------------------------------------------------ policy helpers

        /// <summary>WinForms gating: only preference-driven toggles for reviewable packages.</summary>
        internal static bool CanTogglePackage(PluginHost.Package package, bool usePreferences) =>
            usePreferences &&
            package != null &&
            !package.Status.StartsWith("Invalid package", StringComparison.Ordinal) &&
            !package.Status.StartsWith("Duplicate plugin", StringComparison.Ordinal);

        internal static string PluginPackageLabel(PluginHost.Package package) =>
            package?.Manifest?.Name ?? Path.GetFileName(package?.Folder ?? "");

        /// <summary>Read catalog metadata only. Never review, reload or run an effect to inspect it.</summary>
        internal static string DescribePluginPackage(PluginHost.Package package)
        {
            if (package == null) return "";
            var lines = new List<string> { package.Status, package.RenderError };
            if (package.Manifest is { } manifest)
            {
                lines.Add($"{manifest.Name} {manifest.Version} ({manifest.Id})");
                lines.Add($"API {manifest.ApiVersion} · {manifest.Assembly} · {manifest.EntryType}");
            }
            lines.Add("Folder: " + Path.GetFileName(package.Folder));
            foreach (var effect in package.Effects.OrderBy(fx => fx.Cat).ThenBy(fx => fx.Name))
            {
                lines.Add($"Effects → {package.Manifest.Name} → {effect.Cat} → {effect.Name}");
                string live = effect.SupportsLiveLayers ? " · live layers" : "";
                lines.Add($"{effect.Key} · {effect.PluginKind}{live}");
            }
            lines.Add(package.Manifest?.Description);
            return string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrEmpty(line)));
        }

        // ------------------------------------------------------------ refresh hook

        /// <summary>
        /// Reloads the trusted catalog and resets the repeat target if a plugin effect it
        /// pointed at changed. Raises <see cref="PluginsRefreshed"/>; the root owns menu
        /// insertion, tab invalidation and native audit in response.
        /// </summary>
        internal void RefreshPlugins()
        {
            PluginHost.Refresh();
            if (lastEffect?.PluginEffectId != null)
            {
                var previous = lastEffectValues;
                var found = Fx.FindEffect(lastEffect.Key);
                bool invalid = found == null || previous == null ||
                    found.Ps.Length != previous.Length ||
                    found.Ps.Where((parameter, index) => !Fx.IsValidParameter(parameter, previous[index])).Any();
                if (invalid)
                {
                    lastEffect = null;
                    lastEffectValues = null;
                }
                else
                {
                    lastEffect = found;
                }
                RepeatEffectStateChanged?.Invoke();
            }
            PluginsRefreshed?.Invoke();
        }

        private readonly List<object> pluginMenuEntries = new();

        private void SyncPluginEffectMenu()
        {
            var menu = this.FindControl<MenuItem>("EffectsMenu");
            if (menu == null) return;
            foreach (var previous in pluginMenuEntries) menu.Items.Remove(previous);
            pluginMenuEntries.Clear();
            pluginMenuEntries.AddRange(CreatePluginMenuItems());
            foreach (var item in pluginMenuEntries)
            {
                if (item is MenuItem row) row.Classes.Add("pluginEffectMenu");
                menu.Items.Add(item);
            }
        }

        // ------------------------------------------------------------ menu hook

        /// <summary>
        /// Builds the plugin portion of the Effects menu. Returns a separator followed by
        /// one submenu per loaded package that declares effects, if any.
        /// The root inserts these; this method never touches the live menu.
        /// </summary>
        internal IReadOnlyList<object> CreatePluginMenuItems()
        {
            var additions = new List<object>();
            foreach (var package in PluginHost.Packages.Where(item => item.Effects.Length > 0))
            {
                var plugin = new MenuItem
                {
                    Header = package.Manifest.Name,
                    Icon = OriginalMenuIcon(EditorIcons.Get("Plugin Category")),
                };
                foreach (var group in package.Effects.GroupBy(effect => effect.Cat).OrderBy(group => group.Key))
                {
                    var category = new MenuItem
                    {
                        Header = group.Key,
                        Icon = OriginalMenuIcon(EditorIcons.ForCategory(group.Key)),
                    };
                    foreach (var effect in group.OrderBy(effect => effect.Name))
                    {
                        var item = EffectItem(effect);
                        ToolTip.SetTip(item, effect.Description);
                        category.Items.Add(item);
                    }
                    plugin.Items.Add(category);
                }
                if (additions.Count == 0) additions.Add(new Separator());
                additions.Add(plugin);
            }

            return additions;
        }

        // ------------------------------------------------------------ install hook

        /// <summary>
        /// Parity for the WinForms DropPluginFolder flow: safe metadata inspection, explicit
        /// trust consent, then the trusted install/copy. Never runs without confirmation and
        /// never downloads or shells. Called by the root from its reviewed intake only.
        /// </summary>
        private async Task PickPluginFolderAsync(Window owner)
        {
            try
            {
                var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Install GMPDT plugin",
                    AllowMultiple = false,
                });
                if (folders.Count == 0 || windowClosed) return;
                using var folder = folders[0];
                if (folder.TryGetLocalPath() is { } path) await InstallPluginFolderAsync(path, owner);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(owner, "Could not install plugin", error.Message);
            }
        }

        internal async Task InstallPluginFolderAsync(string folder, Window owner = null)
        {
            if (windowClosed || string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                var manifest = PluginHost.InspectFolder(folder);
                if (!await Dialogs.Confirm(owner ?? this, "Install GMPDT plugin",
                        string.Format(PluginInstallConsentFormat, manifest.Name, manifest.Id)))
                    return;
                if (windowClosed) return;

                RefreshPlugins();
                PluginHost.InstallFolder(folder, manifest);
                RefreshPlugins();

                await Dialogs.Info(owner ?? this, "Plugin installed",
                    "Installed, not enabled. Open Manage Plugins to review and enable this package.");
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(owner ?? this, "Could not install plugin", error.Message);
            }
        }

        // ------------------------------------------------------------ manager dialog

        // Show the matching build's SDK contract offline, including on systems with no Markdown viewer.
        private static Task ShowPluginGuideAsync(Window owner)
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Gmpdt.PluginGuide.md")
                ?? throw new FileNotFoundException("The plugin guide is missing from this build.");
            using var reader = new StreamReader(stream);
            var text = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, Text = reader.ReadToEnd(),
                TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top
            };
            AutomationProperties.SetName(text, "Plugin SDK guide");
            var close = new Button { Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetRow(close, 1);
            var dialog = new Window
            {
                Title = "Plugin Development Guide", Width = 700, Height = 540, MinWidth = 320, MinHeight = 240,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new Grid
                {
                    RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(12), RowSpacing = 8,
                    Children = { text, close }
                }
            };
            close.Click += (_, _) => dialog.Close();
            InheritDialogSkin(owner, dialog);
            return dialog.ShowDialog(owner);
        }

        internal Task ShowManagePluginsAsync() => ShowManagePluginsAsync(DefaultPluginManagerContext());

        internal async Task ShowManagePluginsAsync(PluginManagerContext context, Window owner = null)
        {
            if (windowClosed || context == null) return;
            bool usePreferences = context.UsePreferences();

            var window = new Window
            {
                Title = PluginManagerTitle,
                Width = 560,
                Height = 600,
                MinWidth = 360,
                MinHeight = 440,
                CanResize = true,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var path = new TextBox { IsReadOnly = true, Text = context.Root() ?? "" };
            AutomationProperties.SetName(path, "Plugins folder path");

            var rowsHost = new StackPanel { Spacing = 2 };
            var list = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = rowsHost,
            };

            var details = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
            };
            AutomationProperties.SetName(details, "Plugin details");

            var detect = new Button { Content = "Detect Plugins", MinWidth = 110 };
            var open = new Button { Content = "Open Plugins Folder", MinWidth = 150 };
            var guide = new Button { Content = "Plugin Development Guide", MinWidth = 170 };
            var actions = new WrapPanel
            {
                ItemSpacing = 6, LineSpacing = 4,
                Children = { detect, open, guide },
            };

            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
            AutomationProperties.SetName(note, "Plugin note");

            var apply = new Button
            {
                Content = "Apply",
                MinWidth = 84,
                IsDefault = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel",
                MinWidth = 84,
                IsCancel = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { cancel, apply },
            };

            var body = new Grid
            {
                RowSpacing = 6, Margin = new Thickness(14),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,*,Auto,Auto,Auto")
            };
            void AddRow(Control control)
            {
                Grid.SetRow(control, body.Children.Count);
                body.Children.Add(control);
            }
            AddRow(new TextBlock { Text = "Folder", FontSize = 12 });
            AddRow(path);
            AddRow(new TextBlock { Text = "Packages", FontSize = 12 });
            AddRow(list);
            AddRow(new TextBlock { Text = "Details", FontSize = 12 });
            AddRow(details);
            AddRow(actions);
            AddRow(new ScrollViewer { MaxHeight = 52, Content = note, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            AddRow(buttons);
            window.Content = body;
            InheritDialogSkin(owner ?? this, window);

            var packages = Array.Empty<PluginHost.Package>();
            var previous = new List<bool>();
            var baseline = new List<bool>();
            var edits = new Dictionary<string, string>(StringComparer.Ordinal);
            bool populating = false;
            string inspectedFolder = null;

            bool CanToggle(int index) => CanTogglePackage(packages[index], usePreferences);

            void UpdateApplyState()
            {
                apply.IsEnabled = usePreferences && edits.Count != 0;
            }

            void ShowDetails(int index)
            {
                if (index < 0 || index >= packages.Length) { details.Text = ""; return; }
                inspectedFolder = packages[index].Folder;
                details.Text = DescribePluginPackage(packages[index]);
                details.CaretIndex = 0;
            }

            void Populate()
            {
                var keptEdits = new Dictionary<string, string>(StringComparer.Ordinal);
                packages = context.Packages().ToArray();
                var enabled = packages
                    .Where(package => package.Enabled && package.Manifest != null)
                    .Select(package => package.Manifest.Id)
                    .ToHashSet(StringComparer.Ordinal);
                if (usePreferences)
                {
                    try
                    {
                        var stored = context.ReadEnabled?.Invoke();
                        if (stored != null) enabled = stored;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                        JsonException or InvalidDataException)
                    {
                    }
                }

                populating = true;
                rowsHost.Children.Clear();
                previous.Clear();
                baseline.Clear();
                for (int i = 0; i < packages.Length; i++)
                {
                    var package = packages[i];
                    int index = i;
                    bool canToggle = CanToggle(i);
                    string id = package.Manifest?.Id;
                    bool original = canToggle && id != null ? enabled.Contains(id) : package.Enabled;
                    baseline.Add(original);
                    bool isChecked = original;
                    if (canToggle && id != null && edits.TryGetValue(id, out string approved) &&
                        (approved != null) != original && (approved == null || approved == package.ReviewDigest))
                    {
                        isChecked = approved != null;
                        keptEdits[id] = approved;
                    }

                    var box = new CheckBox
                    {
                        Content = new TextBlock { Text = PluginPackageLabel(package), TextWrapping = TextWrapping.Wrap },
                        IsChecked = isChecked,
                        Tag = index,
                    };
                    AutomationProperties.SetName(box, PluginPackageLabel(package));
                    box.Click += (_, _) => OnRowClicked(box, index);
                    previous.Add(isChecked);

                    // Inspecting another package must not change its staged approval.
                    var inspect = new Button { Content = "Details", VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(inspect, "Details for " + PluginPackageLabel(package));
                    inspect.Click += (_, _) => ShowDetails(index);
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
                    row.Children.Add(box);
                    Grid.SetColumn(inspect, 1);
                    row.Children.Add(inspect);
                    rowsHost.Children.Add(row);
                }
                edits = keptEdits;
                populating = false;

                if (packages.Length > 0)
                    ShowDetails(Math.Max(0, Array.FindIndex(packages, package => package.Folder == inspectedFolder)));
                else
                {
                    inspectedFolder = null;
                    details.Text = "No plugin packages were found. Use Settings → Plugins → Install Plugin From Folder… for a trusted local package.";
                }

                note.Text = (context.CatalogError() ?? PluginDetectHint) +
                    (usePreferences ? "" : " Startup overrides are active.");
                UpdateApplyState();
            }

            async void OnRowClicked(CheckBox box, int index)
            {
                if (populating) return;
                ShowDetails(index);
                var displayedPackages = packages;
                bool newValue = box.IsChecked == true;
                bool oldValue = previous[index];

                void Revert()
                {
                    populating = true;
                    box.IsChecked = oldValue;
                    populating = false;
                    previous[index] = oldValue;
                    UpdateApplyState();
                }

                if (!CanToggle(index))
                {
                    Revert();
                    return;
                }
                if (newValue == oldValue) return;
                string approved = null;
                if (newValue)
                {
                    var reviewed = packages[index];
                    try
                    {
                        string digest = PluginHost.Review(reviewed);
                        bool confirmed = await Dialogs.Confirm(window, "Enable plugin", PluginEnableConsent +
                            Environment.NewLine + reviewed.Manifest.Name + " " + reviewed.Manifest.Version + " (" + reviewed.Manifest.Id + ")");
                        if (windowClosed || !ReferenceEquals(packages, displayedPackages)) return;
                        if (!confirmed)
                        {
                            Revert();
                            return;
                        }
                        reviewed.ReviewDigest = digest;
                        approved = digest;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                    {
                        if (windowClosed || !ReferenceEquals(packages, displayedPackages)) return;
                        Revert();
                        await Dialogs.Info(window, "Could not review plugin", error.Message);
                        return;
                    }
                }
                string id = packages[index].Manifest.Id;
                if (newValue == baseline[index]) edits.Remove(id);
                else edits[id] = approved;
                previous[index] = newValue;
                UpdateApplyState();
            }

            detect.Click += (_, _) =>
            {
                context.RefreshCatalog();
                Populate();
            };

            open.Click += async (_, _) =>
            {
                try
                {
                    string root = context.Root();
                    Directory.CreateDirectory(root);
                    if (PluginPathLauncher != null) await PluginPathLauncher(root);
                    else await Dialogs.Info(window, "Plugins folder",
                        root + Environment.NewLine + Environment.NewLine +
                        "Open this folder from your file manager to add trusted plugins.");
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(window, "Could not open plugins folder", error.Message);
                }
            };

            guide.Click += async (_, _) =>
            {
                try
                {
                    await ShowPluginGuideAsync(window);
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(window, "Could not open plugin guide", error.Message);
                }
            };

            cancel.Click += (_, _) => window.Close();

            apply.Click += async (_, _) =>
            {
                try
                {
                    if (!usePreferences || edits.Count == 0) return;
                    context.SaveEdits(edits);
                    context.RefreshCatalog();
                    window.Close();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    await Dialogs.Info(window, "Could not save plugin settings", error.Message);
                }
            };

            Populate();
            DragDrop.SetAllowDrop(window, true);
            window.AddHandler(DragDrop.DragEnterEvent, (_, e) =>
            {
                e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            window.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            window.AddHandler(DragDrop.DropEvent, async (_, e) =>
            {
                e.Handled = true;
                string[] folders = GetLocalDropPaths(e.DataTransfer)
                    .Where(IsDroppedPluginFolder)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                e.DragEffects = folders.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
                if (folders.Length == 0) return;
                await Task.Yield();
                foreach (string folder in folders)
                {
                    await InstallPluginFolderAsync(folder, window);
                    if (windowClosed) return;
                    Populate();
                }
            });
            await window.ShowDialog(owner ?? this);
        }
    }
}
