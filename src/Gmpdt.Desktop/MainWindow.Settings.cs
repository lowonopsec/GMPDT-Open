// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Window settingsWindow;
    private Border settingsSidebar;
    private Border settingsShell;
    private Border settingsFooter;
    private Border settingsVnBanner;
    private Border settingsPackageBanner;
    private Control settingsVnHints;
    private Action syncInterfaceThemePickers;
    private ListBox settingsCategories;
    private bool settingsUsePeriod;
    private bool settingsUsePackageChrome;
    private Size settingsStandardSize;
    private string settingsPageId;
    private Action<string> settingsPeriodNav;
    private Action refreshPeriodSettings;
    private Control settingsStartFocus;
    private Window SettingsDialogOwner => settingsWindow is { IsVisible: true } ? settingsWindow : this;

    private async void OnOpenSettings(object sender, RoutedEventArgs e) =>
        await ShowEditorSettingsAsync();

    private async void OnOpenUpdateSettings(object sender, RoutedEventArgs e) =>
        await ShowEditorSettingsAsync("updates");

    internal async Task ShowEditorSettingsAsync(string page = "interface")
    {
        if (windowClosed) return;
        if (settingsWindow != null)
        {
            SelectPage(page);
            settingsWindow.Activate();
            return;
        }

        var window = new Window
        {
            Title = "Settings", Width = 668, Height = 515, MinWidth = 490, MinHeight = 385,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        settingsWindow = window;
        settingsPageId = page;
        settingsStandardSize = new Size(window.Width, window.Height);
        var period = ThemeSurfaces.HasPeriodChrome(this);
        if (period) SetSettingsWindowSize(window, period: true);
        try
        {
            BuildSettingsLayout(window, period);
            RefreshSettingsTheme(CurrentEditorTheme);
            window.Opened += (_, _) => settingsStartFocus?.Focus();
            await window.ShowDialog(this);
        }
        finally
        {
            settingsWindow = null;
            ClearSettingsLayoutReferences();
        }
    }

    private void ClearSettingsLayoutReferences()
    {
        settingsSidebar = null;
        settingsShell = null;
        settingsFooter = null;
        settingsVnBanner = null;
        settingsPackageBanner = null;
        settingsVnHints = null;
        syncInterfaceThemePickers = null;
        settingsCategories = null;
        recoverySettingsToggle = null;
        localMcpSettingsToggle = null;
        settingsPeriodNav = null;
        refreshPeriodSettings = null;
        settingsStartFocus = null;
    }

    private void BuildSettingsLayout(Window window, bool period)
    {
        ClearSettingsLayoutReferences();
        settingsUsePeriod = period;
        settingsUsePackageChrome = ThemeSurfaces.HasPackageChrome(this);
        window.WindowDecorations = period ? WindowDecorations.BorderOnly : WindowDecorations.Full;
        if (period) BuildPeriodSettingsLayout(window);
        else BuildStandardSettingsLayout(window);
        SelectPage(settingsPageId);
    }

    private void SetSettingsWindowSize(Window window, bool period)
    {
        window.Width = period ? 800 : settingsStandardSize.Width;
        window.Height = period ? 600 : settingsStandardSize.Height;
    }

    private void BuildStandardSettingsLayout(Window window)
    {
        var categories = new ListBox { Name = "SettingsCategories" };
        AutomationProperties.SetName(categories, "Settings categories");
        var content = new ContentControl { Name = "SettingsPageContent", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var scroll = new ScrollViewer { Content = content, Padding = new Thickness(20, 16) };
        var sidebar = new Border { Child = categories, Padding = new Thickness(4), BorderThickness = new Thickness(0, 0, 1, 0) };
        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("166,*"),
            Children = { sidebar, scroll },
        };
        Grid.SetColumn(scroll, 1);
        var close = new Button { Content = "Close", MinWidth = 82, HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
        close.Click += (_, _) => window.Close();
        // Optional framing only; the existing Settings pages and their controls stay put.
        var hints = new TextBlock { Text = "TAB  Select     ESC  Close", FontSize = 11,
            Foreground = Brushes.WhiteSmoke,
            VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        var footerContent = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        footerContent.Children.Add(close);
        footerContent.Children.Add(hints);
        var footer = new Border { Padding = new Thickness(10, 8), Child = footerContent,
            BorderThickness = new Thickness(0, 1, 0, 0) };
        var titleBlock = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12,
            Children =
            {
                new TextBlock { Text = "◈", Foreground = new SolidColorBrush(Color.Parse("#D8ECFF")), FontSize = 27,
                    VerticalAlignment = VerticalAlignment.Center },
                new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "Settings", FontSize = 24,
                            FontWeight = FontWeight.SemiBold, Foreground = Brushes.White },
                        new TextBlock { Text = "SUMMER SAVE", FontSize = 10, LetterSpacing = 2,
                            Foreground = new SolidColorBrush(Color.Parse("#CFDEFB")) },
                    },
                },
            },
        };
        var vnBanner = new Border { Name = "SummerSettingsBanner", Child = titleBlock, IsVisible = false,
            Padding = new Thickness(13, 6), Margin = new Thickness(5, 5, 5, 4),
            BorderBrush = new SolidColorBrush(Color.Parse("#789BDA")), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6) };
        DockPanel.SetDock(vnBanner, Dock.Top);
        var packageTitle = ThemeSurfaces.Mark(new TextBlock
        {
            Text = "SETTINGS", FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center,
        }, ThemeSurfaces.Heading);
        // Independent theme packages may frame the Settings hub without changing
        // where preferences live or borrowing another theme's dedicated layout.
        var packageBanner = ThemeSurfaces.Wrap(packageTitle, ThemeSurfaces.HeadingRule);
        packageBanner.Name = "PackageSettingsBanner";
        packageBanner.IsVisible = false;
        packageBanner.Padding = new Thickness(12, 9);
        DockPanel.SetDock(packageBanner, Dock.Top);
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(vnBanner);
        root.Children.Add(packageBanner);
        root.Children.Add(footer);
        root.Children.Add(split);
        // Some native window templates paint their own backdrop. Put the opaque theme
        // on the content root as well, so the Settings page never falls back to black.
        var shell = new Border { Name = "SettingsAppearanceShell", Child = root };
        window.Content = shell;

        var sections = new (string Id, string Name, string Icon, Func<Control> Build)[]
        {
            ("interface", "User Interface", "Workspace Panels", () => BuildInterfaceSettingsPage(window)),
            ("pen", "Pen & Tablet", "Paintbrush", () => BuildPenSettingsPage(window)),
            ("graphics", "Graphics", "Graphics Diagnostics", () => BuildGraphicsSettingsPage(window)),
            ("updates", "Updates", "Check for Updates", () => BuildUpdateSettingsPage(window)),
            ("recovery", "Recovery", "History", () => BuildRecoverySettingsPage(window)),
            ("plugins", "Plugins", "Manage Plugins", () => BuildPluginSettingsPage(window)),
            ("automation", "Automation", "Automation", () => BuildAutomationSettingsPage()),
        };

        foreach (var section in sections)
        {
            var symbol = OriginalMenuIcon(EditorIcons.Get(section.Icon));
            symbol.Width = symbol.Height = 17;
            var entryLabel = new TextBlock { Text = section.Name, VerticalAlignment = VerticalAlignment.Center };
            var item = new ListBoxItem
            {
                Tag = section.Id,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { symbol, entryLabel } },
            };
            AutomationProperties.SetName(item, section.Name);
            categories.Items.Add(item);
        }

        var pages = new Control[sections.Length];
        categories.SelectionChanged += (_, _) =>
        {
            int index = categories.SelectedIndex;
            if ((uint)index >= sections.Length) return;
            var section = sections[index];
            settingsPageId = section.Id;
            content.Content = pages[index] ??= SettingsSection(section.Name, section.Build());
            scroll.Offset = default;
        };

        settingsSidebar = sidebar;
        settingsShell = shell;
        settingsFooter = footer;
        settingsVnBanner = vnBanner;
        settingsPackageBanner = packageBanner;
        settingsVnHints = hints;
        settingsCategories = categories;
        settingsStartFocus = categories;
    }

    private void SelectPage(string id)
    {
        settingsPageId = id;
        if (settingsPeriodNav != null) { settingsPeriodNav(id); return; }
        if (settingsCategories == null) return;
        var target = settingsCategories.Items.OfType<ListBoxItem>().FirstOrDefault(item => Equals(item.Tag, id));
        settingsCategories.SelectedItem = target ?? settingsCategories.Items[0];
    }

    private void RefreshSettingsTheme(EditorThemePalette palette)
    {
        if (settingsWindow == null) return;
        SetThemeResources(settingsWindow, palette);
        bool period = ThemeSurfaces.HasPeriodChrome(settingsWindow);
        var packageChrome = ThemeSurfaces.HasPackageChrome(settingsWindow);
        if (period != settingsUsePeriod)
        {
            if (period) settingsStandardSize = new Size(settingsWindow.Width, settingsWindow.Height);
            SetSettingsWindowSize(settingsWindow, period);
            BuildSettingsLayout(settingsWindow, period);
        }
        else if (packageChrome != settingsUsePackageChrome)
            BuildSettingsLayout(settingsWindow, period);
        if (period)
        {
            refreshPeriodSettings?.Invoke();
            syncInterfaceThemePickers?.Invoke();
            return;
        }
        var finish = palette.Skin?.Controls?.GetValueOrDefault("menu")?.Normal?.Finish;
        var useSky = !packageChrome && finish == "vn-lacquer";
        var archive = !packageChrome && finish == "photocopy";
        settingsPackageBanner.IsVisible = packageChrome;
        settingsShell.Background = packageChrome ? ThemeSurfaces.PackageSettingsShell(settingsWindow)
            : useSky && AppliedSkins.TryGetValue(settingsWindow, out var applied) && applied.Image != null
                ? new ImageBrush(applied.Image) { Stretch = Stretch.UniformToFill, Opacity = .56 }
                : archive ? ArchiveRuledPlate(false) : new SolidColorBrush(palette[EditorThemeRole.Window]);
        settingsSidebar.Background = packageChrome ? ThemeSurfaces.PackageSettingsRail(settingsWindow)
            : archive ? ArchiveRuledPlate(true)
            : new SolidColorBrush(palette[EditorThemeRole.Surface]);
        settingsSidebar.BorderBrush = new SolidColorBrush(palette[EditorThemeRole.Border]);
        settingsCategories.Background = palette.Skin == null ? null : Brushes.Transparent;
        settingsWindow.Resources.TryGetResource("GmpdtSkinToolbar", settingsWindow.ActualThemeVariant, out var toolbar);
        settingsVnBanner.IsVisible = settingsVnHints.IsVisible = useSky;
        settingsVnBanner.Background = useSky ? toolbar as IBrush : null;
        settingsFooter.Background = packageChrome ? ThemeSurfaces.PackageSettingsRail(settingsWindow) :
            useSky || archive ? toolbar as IBrush :
            palette.Skin == null ? null : new SolidColorBrush(palette[EditorThemeRole.Surface]);
        settingsFooter.BorderBrush = palette.Skin == null ? null : new SolidColorBrush(palette[EditorThemeRole.Border]);
        syncInterfaceThemePickers?.Invoke();
    }

    private Control SettingsSection(string title, Control body)
    {
        var heading = new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.SemiBold };
        Control titleContent = ThemeSurfaces.HasPackageChrome(this)
            ? ThemeSurfaces.Wrap(ThemeSurfaces.Mark(heading, ThemeSurfaces.Heading), ThemeSurfaces.HeadingRule)
            : heading;
        return new StackPanel { Spacing = 14, Children = { titleContent, body } };
    }

    private static StackPanel SettingsStack(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 11 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static TextBlock SettingsDescription(string text) =>
        ThemeSurfaces.Mark(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, ThemeSurfaces.Prose);

    private static Button SettingsAction(string label, Func<Task> action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private Control BuildInterfaceSettingsPage(Window owner, bool showOverviewControls = true)
    {
        var palettePresets = new[] { ("Default · Black", EditorThemePalette.Black) }
            .Concat(EditorThemePalette.Presets).ToArray();
        var skinPresets = EditorThemeSkin.Presets;
        var palettePicker = new ComboBox { MinWidth = 205 };
        var skinPicker = new ComboBox { MinWidth = 205 };
        AutomationProperties.SetName(palettePicker, "Color palette theme");
        AutomationProperties.SetName(skinPicker, "Full skin theme");
        AddFullSkinPreviews(skinPicker);
        var applyPalette = new Button { Content = "Apply Colors" };
        var applySkin = new Button { Content = "Apply Skin" };

        void Configure(ComboBox picker, Button button, IReadOnlyList<(string Name, EditorThemePalette Palette)> presets,
            string prompt, string custom)
        {
            picker.ItemsSource = new[] { prompt }.Concat(presets.Select(x => x.Name)).Append(custom).ToArray();
            picker.SelectionChanged += (_, _) =>
                button.IsEnabled = picker.SelectedIndex > 0 && picker.SelectedIndex <= presets.Count &&
                    !CurrentEditorTheme.SameAppearance(presets[picker.SelectedIndex - 1].Palette);
            button.Click += async (_, _) =>
            {
                if (!button.IsEnabled || picker.SelectedIndex < 1 || picker.SelectedIndex > presets.Count) return;
                try
                {
                    var path = EditorThemePreferences.StartupPath ?? throw new IOException("No local settings folder is available.");
                    var selected = presets[picker.SelectedIndex - 1].Palette;
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    selected.Write(path);
                    if (standaloneThemeStorage is { } root) File.Delete(Path.Combine(root, PackageSelectionFile));
                    ApplyEditorTheme(selected);
                    Sync();
                }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error))
                {
                    await Dialogs.Info(owner, "Could not save theme", error.Message);
                }
            };
        }

        void Sync()
        {
            var palette = CurrentEditorTheme.Skin == null;
            int index = Array.FindIndex(palettePresets, x => CurrentEditorTheme.SameAppearance(x.Item2));
            palettePicker.SelectedIndex = !palette ? 0 : index >= 0 ? index + 1 : palettePresets.Length + 1;
            index = Enumerable.Range(0, skinPresets.Count)
                .FirstOrDefault(i => CurrentEditorTheme.SameAppearance(skinPresets[i].Palette), -1);
            skinPicker.SelectedIndex = palette ? 0 : index >= 0 ? index + 1 : skinPresets.Count + 1;
            applyPalette.IsEnabled = applySkin.IsEnabled = false;
        }

        Configure(palettePicker, applyPalette, palettePresets, "Choose colors…", "Custom color palette");
        Configure(skinPicker, applySkin, skinPresets, "Choose a full skin…", "Custom skin");
        syncInterfaceThemePickers = Sync;
        Sync();
        static TextBlock Section(string title) => new() { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15 };
        var settings = SettingsStack(
            Section("Full Skins"),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { skinPicker, applySkin } },
            Section("Color Palette Themes"),
            new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { palettePicker, applyPalette } },
            SettingsAction("Customize / Import / Export Theme…", async () =>
            {
                await EditEditorThemeAsync(EditorThemePreferences.StartupPath, owner);
                Sync();
            }));
        if (showOverviewControls)
        {
            settings.Children.Add(SettingsAction("Keyboard Shortcuts…", () => ShowEditorShortcutsAsync(owner)));
            settings.Children.Add(BuildCompactEditorChromeSetting(owner));
            settings.Children.Add(BuildTouchNavigationSetting(owner));
            settings.Children.Add(BuildSmoothZoomSetting(owner));
            settings.Children.Add(BuildSoundSetting(owner));
        }
        // Add package intake after existing options, without reordering legacy controls.
        settings.Children.Add(SettingsAction("Install Standalone Theme…", async () =>
        {
            await PickStandaloneThemeAsync(owner);
            Sync();
        }));
        settings.Children.Add(BuildStandaloneThemeSettings(owner));
        return settings;
    }

    private Control BuildGraphicsSettingsPage(Window owner) => SettingsStack(
        SettingsDescription("See the active display backend, interface renderer, and effect acceleration."),
        SettingsAction("Graphics Diagnostics…", () => UiRendererDiagnostics.ShowAsync(owner,
            () => EffectComputeTelemetry.Shared.Describe(Environment.GetEnvironmentVariable("GMPDT_GPU_EFFECTS")))));

    private Control BuildPluginSettingsPage(Window owner) => SettingsStack(
        SettingsDescription("Install or manage trusted plugins. Loaded plugin effects still appear in Effects."),
        SettingsAction("Manage Plugins…", () => ShowManagePluginsAsync(DefaultPluginManagerContext(), owner)),
        SettingsAction("Install Plugin From Folder…", () => PickPluginFolderAsync(owner)),
        SettingsDescription("Add image import and export formats with data-only codec packs. These never run plugin code."),
        SettingsAction("Image Codec Packs…", () => ShowImageCodecPacksAsync(owner)));

    private CheckBox localMcpSettingsToggle;
    private Control BuildAutomationSettingsPage()
    {
        var toggle = new CheckBox { Content = "Enable local MCP control", IsChecked = automation != null };
        localMcpSettingsToggle = toggle;
        toggle.Click += (_, _) => SetLocalMcpEnabled(toggle.IsChecked == true);
        return SettingsStack(toggle, SettingsDescription(
            "Lets local automation clients control this editor session. Off by default. It does not stay enabled after restarting."));
    }
}
