// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace PaintClone;

public sealed partial class MainWindow
{
    // The scene is only a presentation of real preferences. In particular, the
    // existing editor settings save in their own handlers; only the theme rows
    // form an APPLY transaction. Other Settings entry points use the same pages.
    private void BuildPeriodSettingsLayout(Window window)
    {
        var ink = new SolidColorBrush(Color.Parse("#EBECE6"));
        var secondary = new SolidColorBrush(Color.Parse("#B1BCB7"));
        var rule = new SolidColorBrush(Color.Parse("#356459"));
        var accent = new SolidColorBrush(Color.Parse("#82ECD0"));
        var backdrop = new SolidColorBrush(Color.Parse("#090D10"));
        var ui = PeriodSceneVisuals.WordFace;

        void PlainConfigButton(Button button)
        {
            button.Template = new FuncControlTemplate<Button>((source, _) =>
            {
                var content = new ContentPresenter
                {
                    Content = source.Content,
                    HorizontalContentAlignment = source.HorizontalContentAlignment,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = source.Padding,
                };
                var field = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    Child = content,
                };
                var hover = new SolidColorBrush(Color.Parse("#27205046"));
                void Update()
                {
                    field.Background = source.IsPointerOver && source.IsEnabled ? hover : Brushes.Transparent;
                    field.BorderBrush = source.IsFocused && source.IsEnabled ? accent : Brushes.Transparent;
                    content.Opacity = source.IsEnabled ? 1 : .57;
                }
                EventHandler<AvaloniaPropertyChangedEventArgs> onState = (_, args) =>
                {
                    if (args.Property == InputElement.IsPointerOverProperty || args.Property == InputElement.IsFocusedProperty ||
                        args.Property == InputElement.IsEnabledProperty) Update();
                };
                field.AttachedToVisualTree += (_, _) => { source.PropertyChanged += onState; Update(); };
                field.DetachedFromVisualTree += (_, _) => { source.PropertyChanged -= onState; };
                return field;
            });
        }

        TextBlock Text(string text, double size = 12, IBrush brush = null) => new()
        {
            Text = text, FontFamily = ui, FontSize = size, FontWeight = FontWeight.Normal,
            Foreground = brush ?? ink, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var titleFallback = Text("CONFIG", 29);
        titleFallback.HorizontalAlignment = HorizontalAlignment.Center;
        titleFallback.LetterSpacing = 4;
        var title = new Border
        {
            Name = "PeriodConfigTitle", Width = 132, Height = 46, Child = titleFallback,
            HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            Margin = new Thickness(0, 12, 0, 9),
        };
        AutomationProperties.SetName(title, "CONFIG");

        (Button Button, Border Art, TextBlock Fallback) FooterChoice(string name, string label, double width)
        {
            var fallback = Text(label, 23, accent);
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            var sprite = new Border
            {
                Width = width, Height = 44, Child = fallback, IsHitTestVisible = false,
            };
            var button = new Button
            {
                Name = name, Content = sprite,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(3, 0),
            };
            button.Classes.Add("periodConfigChoice");
            button.Classes.Add("unskinned");
            AutomationProperties.SetName(button, label);
            PlainConfigButton(button);
            return (button, sprite, fallback);
        }

        var apply = FooterChoice("PeriodConfigApply", "APPLY", 104);
        var exit = FooterChoice("PeriodConfigExit", "EXIT", 72);
        var back = FooterChoice("PeriodConfigBack", "BACK", 86);
        exit.Button.IsCancel = true;
        exit.Button.Click += (_, _) => window.Close();
        ToolTip.SetTip(apply.Button, "Save the theme settings on this screen.");
        ToolTip.SetTip(exit.Button, "Close Settings without saving unapplied theme changes.");
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 9, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { back.Button, apply.Button, exit.Button },
        };
        var status = Text("", 11, secondary);
        AutomationProperties.SetName(status, "Theme settings status");
        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(10, 2, 16, 12), ColumnSpacing = 12,
        };
        Grid.SetColumn(actions, 1);
        footer.Children.Add(status);
        footer.Children.Add(actions);

        (Button Button, TextBlock Value) Link(string label, Func<Task> click)
        {
            var button = SettingsAction(label, click);
            var caption = Text(label);
            var value = Text("", 11, secondary);
            value.TextAlignment = TextAlignment.Right;
            value.MaxWidth = 144;
            value.TextWrapping = TextWrapping.NoWrap;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            var prompt = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,12"), ColumnSpacing = 6,
                Children = { caption, value },
            };
            var indicator = Text("›", 17, accent);
            Grid.SetColumn(value, 1);
            Grid.SetColumn(indicator, 2);
            prompt.Children.Add(indicator);
            button.Content = prompt;
            button.Classes.Add("periodConfigLink");
            button.Classes.Add("unskinned");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(3, 1);
            AutomationProperties.SetName(button, label);
            PlainConfigButton(button);
            return (button, value);
        }

        Border Row(Control item) => new()
        {
            MinHeight = 26,
            BorderBrush = rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = item,
        };

        Grid BankGroup(string label, params Control[] rows)
        {
            var name = Text(label, 10, secondary);
            name.VerticalAlignment = VerticalAlignment.Top;
            name.Margin = new Thickness(0, 6, 2, 0);
            var stack = new StackPanel();
            foreach (var row in rows) stack.Children.Add(Row(row));
            var result = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("69,*"),
                Margin = new Thickness(0, 0, 0, 3), Children = { name, stack },
            };
            Grid.SetColumn(stack, 1);
            return result;
        }

        var variant = new ComboBox { Name = "PeriodConfigVariant", HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(variant, "Theme visual variant");
        var decoration = Percent("PeriodConfigDecoration", "Decoration intensity", 1);
        var reducedMotion = new CheckBox { Name = "PeriodConfigReduceMotion", Content = "Reduce theme motion" };
        var themeSound = new CheckBox { Name = "PeriodConfigSound", Content = "Theme sounds" };
        var volume = Percent("PeriodConfigVolume", "Theme volume", 1);
        var soundSupported = new StackPanel { Children = { Row(themeSound), Row(volume.Row) } };
        var themeLabel = Link("Full skins and color palettes", () => NavigateAsync("appearance"));
        var themeOptions = Link("Manage theme package", () => ShowStandaloneThemeOptions(window));
        var restore = Link("Restore previous theme", async () =>
        {
            try { DeactivateStandaloneTheme(); }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                await Dialogs.Info(window, "Could not restore theme", error.Message);
            }
        });
        var compact = BuildCompactEditorChromeSetting(window);
        settingsStartFocus = compact;
        var variantCaption = Text("Theme variant");
        var variantRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8, Children = { variantCaption, variant },
        };
        Grid.SetColumn(variant, 1);

        var left = new StackPanel
        {
            Name = "PeriodConfigLeftBank",
            Children =
            {
                BankGroup("BASIC", restore.Button, compact,
                    BuildSmoothZoomSetting(window), BuildTouchNavigationSetting(window)),
                BankGroup("DISPLAY", themeLabel.Button, Link("Graphics diagnostics", () => NavigateAsync("graphics")).Button),
                BankGroup("TABLET", Link("Pressure and dynamics", () => NavigateAsync("pen")).Button),
                BankGroup("KEYS", Link("Keyboard shortcuts", () => ShowEditorShortcutsAsync(window)).Button),
                BankGroup("FILES", Link("Recovery copies", () => NavigateAsync("recovery")).Button,
                    Link("Updates", () => NavigateAsync("updates")).Button),
            },
        };
        var plugins = BuildPluginSettingsPage(window);
        var pluginRows = ((StackPanel)plugins).Children.OfType<Button>().ToArray();
        foreach (var item in pluginRows)
        {
            ((StackPanel)plugins).Children.Remove(item);
            item.Classes.Add("periodConfigLink");
            item.Classes.Add("unskinned");
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            item.Padding = new Thickness(3, 1);
            PlainConfigButton(item);
        }
        var right = new StackPanel
        {
            Name = "PeriodConfigRightBank",
            Children =
            {
                BankGroup("SOUND", BuildSoundSetting(window), soundSupported),
                BankGroup("PLUGINS", pluginRows),
                BankGroup("MCP", Link("Local MCP control", () => NavigateAsync("automation")).Button),
                BankGroup("THEME", variantRow, decoration.Row, reducedMotion, themeOptions.Button),
            },
        };
        var banks = new Grid
        {
            Name = "PeriodConfigBanks", ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 18, Children = { left, right },
        };
        Grid.SetColumn(right, 1);
        var narrow = false;
        banks.SizeChanged += (_, e) =>
        {
            bool shouldStack = e.NewSize.Width < 685;
            if (narrow == shouldStack) return;
            narrow = shouldStack;
            banks.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(right, narrow ? 0 : 1);
            Grid.SetRow(right, narrow ? 1 : 0);
        };
        var page = new ContentControl
        {
            Name = "PeriodConfigPage", Content = banks,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var scroll = new ScrollViewer
        {
            Content = page, Padding = new Thickness(9, 2, 9, 3),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { title, scroll, footer },
        };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        var shell = new Border { Name = "PeriodConfigScene", Child = grid, Background = backdrop };
        AddConfigStyles(shell.Styles, ui, ink, accent, rule);
        window.Content = shell;

        var pages = new Dictionary<string, (string Name, Func<Control> Build)>(StringComparer.Ordinal)
        {
            ["appearance"] = ("Full skins and color palettes", () => BuildInterfaceSettingsPage(window, showOverviewControls: false)),
            ["graphics"] = ("Graphics diagnostics", () => BuildGraphicsSettingsPage(window)),
            ["pen"] = ("Pressure and dynamics", () => BuildPenSettingsPage(window)),
            ["updates"] = ("Updates", () => BuildUpdateSettingsPage(window)),
            ["recovery"] = ("Recovery copies", () => BuildRecoverySettingsPage(window)),
            ["plugins"] = ("Plugins", () => BuildPluginSettingsPage(window)),
            ["automation"] = ("Local MCP control", () => BuildAutomationSettingsPage()),
        };
        var built = new Dictionary<string, Control>(StringComparer.Ordinal);

        Task NavigateAsync(string id)
        {
            SelectPage(id);
            return Task.CompletedTask;
        }
        settingsPeriodNav = id =>
        {
            if (!pages.TryGetValue(id, out var detail))
            {
                page.Content = banks;
                back.Button.IsVisible = false;
                settingsStartFocus = compact;
                if (window.IsVisible) compact.Focus();
            }
            else
            {
                if (!built.TryGetValue(id, out var content))
                {
                    content = new StackPanel
                    {
                        Name = "PeriodConfigDetail", Spacing = 8, Margin = new Thickness(20, 5, 20, 8),
                        Children = { Text(detail.Name, 16), detail.Build() },
                    };
                    built.Add(id, content);
                }
                page.Content = content;
                back.Button.IsVisible = true;
                settingsStartFocus = back.Button;
                if (window.IsVisible) back.Button.Focus();
            }
            scroll.Offset = default;
        };
        back.Button.Click += (_, _) => SelectPage("interface");

        void Sprite(string role, Border sprite, TextBlock fallback)
        {
            sprite.Background = ThemeSurfaces.PeriodArt(window, role);
            fallback.IsVisible = sprite.Background == null;
        }

        EditorThemePackage seenPackage = null;
        StandaloneThemeOptions seenOptions = null;
        string[] variantIds = Array.Empty<string>();
        refreshPeriodSettings = () =>
        {
            window.RequestedThemeVariant = ThemeVariant.Dark;
            shell.Background = ThemeSurfaces.PeriodArt(window, "settings") ?? backdrop;
            Sprite("settings-title", title, titleFallback);
            Sprite("settings-apply", apply.Art, apply.Fallback);
            Sprite("settings-exit", exit.Art, exit.Fallback);
            if (_standaloneTheme is not { } package || CurrentStandaloneThemeOptions is not { } options)
                return;

            if (ReferenceEquals(seenPackage, package) && seenOptions == options) return;
            seenPackage = package;
            seenOptions = options;
            var variants = package.Variants.ToArray();
            variantIds = variants.Select(item => item.Key).ToArray();
            variant.ItemsSource = variants.Select(item => item.Value.Name).ToArray();
            variant.SelectedIndex = Array.IndexOf(variantIds, options.Variant);
            decoration.Slider.Value = options.Decoration * 100;
            reducedMotion.IsChecked = options.ReducedMotion;
            themeSound.IsChecked = options.AudioEnabled;
            volume.Slider.Value = options.AudioVolume * 100;
            themeLabel.Value.Text = package.Name;
            ToolTip.SetTip(themeLabel.Button, package.Name);
            soundSupported.IsVisible = package.Audio.Count > 0;
            RefreshPending();
        };
        static double ReadFraction(Slider slider, double original) =>
            Math.Abs(slider.Value - original * 100) < .00001 ? original : slider.Value / 100;

        StandaloneThemeOptions Draft() =>
            seenOptions == null || variant.SelectedIndex < 0 || variant.SelectedIndex >= variantIds.Length ? null
            : new StandaloneThemeOptions(variantIds[variant.SelectedIndex],
                ReadFraction(decoration.Slider, seenOptions.Decoration), reducedMotion.IsChecked == true,
                themeSound.IsChecked == true, ReadFraction(volume.Slider, seenOptions.AudioVolume));

        void RefreshPending()
        {
            volume.Slider.IsEnabled = themeSound.IsChecked == true;
            var draft = Draft();
            apply.Button.IsEnabled = draft != null;
            status.Text = draft != null && draft != seenOptions ? "Theme options not yet applied." : "";
        }
        variant.SelectionChanged += (_, _) => RefreshPending();
        themeSound.IsCheckedChanged += (_, _) => RefreshPending();
        reducedMotion.IsCheckedChanged += (_, _) => RefreshPending();
        decoration.Slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) RefreshPending(); };
        volume.Slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) RefreshPending(); };
        apply.Button.Click += (_, _) =>
        {
            if (!ReferenceEquals(seenPackage, _standaloneTheme) || Draft() is not { } next)
                return;
            try
            {
                status.Text = ApplyStandaloneThemeOptions(next) ? "Theme options applied." : "Could not apply theme options.";
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                ReportThemeAudioError(window);
                status.Text = "Could not apply theme options.";
                ToolTip.SetTip(status, error.Message);
            }
        };
    }

    private static void AddConfigStyles(Styles styles, FontFamily body, IBrush ink, IBrush accent, IBrush rule)
    {
        void Add(Func<Selector, Selector> selector, params Setter[] setters)
        {
            var style = new Style(selector);
            foreach (var setter in setters) style.Setters.Add(setter);
            styles.Add(style);
        }

        foreach (var name in new[] { "periodConfigLink", "periodConfigChoice" })
        {
            Add(s => s.OfType<Button>().Class(name),
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderBrushProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(1)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(0)));
            Add(s => s.OfType<Button>().Class(name).Class(":pointerover").Template().OfType<ContentPresenter>(),
                new Setter(ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.Parse("#25205046"))),
                new Setter(ContentPresenter.BorderBrushProperty, rule));
            Add(s => s.OfType<Button>().Class(name).Class(":focus-visible").Template().OfType<ContentPresenter>(),
                new Setter(ContentPresenter.BorderBrushProperty, accent));
        }
        Add(s => s.Is<TemplatedControl>(),
            new Setter(TemplatedControl.FontFamilyProperty, body),
            new Setter(TemplatedControl.FontSizeProperty, 12d),
            new Setter(TemplatedControl.ForegroundProperty, ink));
        Add(s => s.OfType<TextBlock>(),
            new Setter(TextBlock.FontFamilyProperty, body),
            new Setter(TextBlock.FontSizeProperty, 12d),
            new Setter(TextBlock.ForegroundProperty, ink));
        Add(s => s.OfType<CheckBox>(),
            new Setter(CheckBox.MinHeightProperty, 24d),
            new Setter(CheckBox.PaddingProperty, new Thickness(2, 1)),
            new Setter(CheckBox.FontSizeProperty, 12d));
        Add(s => s.OfType<ComboBox>(),
            new Setter(ComboBox.MinHeightProperty, 23d),
            new Setter(ComboBox.PaddingProperty, new Thickness(4, 1)));
    }
}
