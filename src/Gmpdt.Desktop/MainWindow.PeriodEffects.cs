// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly IImmutableBrush PeriodEffectInk = new ImmutableSolidColorBrush(Color.Parse("#F2E3DB"));
    private static readonly IImmutableBrush PeriodEffectQuiet = new ImmutableSolidColorBrush(Color.Parse("#C8B8AD"));
    private static readonly IImmutableBrush PeriodEffectAccent = new ImmutableSolidColorBrush(Color.Parse("#FF5947"));
    private static readonly IImmutableBrush PeriodEffectRule = new ImmutableSolidColorBrush(Color.Parse("#804B3C"));
    private static readonly string[] PeriodBlurTiles =
        ["Gaussian Blur", "Box Blur", "Surface Blur", "Zoom Blur", "Motion Blur", "Radial Blur"];

    private const string RepeatPeriodEffect = "command:repeat-effect";
    private Grid periodEffectOverlay;
    private OverlayLayer periodEffectHost;
    private InputElement periodEffectReturnFocus;
    private bool periodEffectOpening;
    private Window periodEffectLibraryWindow;

    private sealed record PeriodEffectRow(string Name, EffectDiscoveryEntry Entry = null, string Command = null, string Hint = null);

    private void InitializePeriodEffects()
    {
        var menu = this.FindControl<MenuItem>("EffectsMenu");
        if (menu == null) return;
        menu.SubmenuOpened += (_, e) =>
        {
            if (e.Source != menu || periodEffectOpening || periodEffectOverlay != null
                || !ThemeSurfaces.HasPeriodChrome(this))
                return;
            periodEffectOpening = true;
            // Let Avalonia finish its own selection/open transaction first. It
            // keeps native keyboard/mnemonic handling, including Alt+C.
            Dispatcher.UIThread.Post(() =>
            {
                periodEffectOpening = false;
                if (!menu.IsSubMenuOpen || windowClosed || !ThemeSurfaces.HasPeriodChrome(this) ||
                    OverlayLayer.GetOverlayLayer(Content as Visual ?? this) is not { } host)
                    return;
                menu.IsSubMenuOpen = false;
                OpenPeriodEffects(host, menu);
            }, DispatcherPriority.Input);
        };
        AddHandler(KeyDownEvent, SuppressPeriodEditorShortcuts, RoutingStrategies.Tunnel);
        PluginsRefreshed += () => ClosePeriodEffects();
        Closed += (_, _) => ClosePeriodEffects(restoreFocus: false);
    }

    private void SuppressPeriodEditorShortcuts(object sender, KeyEventArgs e)
    {
        if (periodEffectOverlay == null) return;
        // Only overlay navigation reaches the ordinary controls. Global editor
        // commands (including remapped commands, canvas nudges and Ctrl+Tab)
        // must not act on an artwork whose controls are currently covered.
        if (e.KeyModifiers == KeyModifiers.None &&
            e.Key is Key.Escape or Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or
                     Key.Space or Key.Home or Key.End or Key.PageDown or Key.PageUp or Key.Tab)
            return;
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.Shift) return;
        e.Handled = true;
    }

    private static string PeriodCategory(EffectDiscoveryEntry entry) =>
        entry.Category.Split('/')[0];

    private void OpenPeriodEffects(OverlayLayer host, MenuItem returnItem)
    {
        if (periodEffectOverlay != null || effectDiscoveryOpen || windowClosed) return;
        var ownerTab = activeTab;
        var catalog = EffectDiscovery.Catalog()
            .Where(entry => !entry.Id.StartsWith("adjustment:", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var categoryNames = catalog.Select(PeriodCategory).Distinct(EffectDiscovery.Ids).OrderBy(name => name, EffectDiscovery.Ids).ToArray();
        var order = Fx.Effects.Select((effect, index) => (effect, index)).DistinctBy(row => row.effect)
            .ToDictionary(row => row.effect, row => row.index);
        var categories = new ListBox
        {
            ItemsSource = categoryNames.Select(name => new PeriodEffectRow(name, Hint: "›")).ToArray(),
            ItemTemplate = new FuncDataTemplate<PeriodEffectRow>((row, _) => PeriodChoice(row)),
        };
        var results = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<PeriodEffectRow>((row, _) => PeriodChoice(row, allowQuick: true)),
        };
        MarkPeriodList(categories, "Effects categories", "PeriodEffectCategories");
        MarkPeriodList(results, "Effects in selected category", "PeriodEffectCommands");

        var back = PeriodEffectAction(this, "BACK", "Back to editing", "PeriodEffectBack");
        var open = PeriodEffectAction(this, "OPEN", "Open selected effect", "PeriodEffectOpen");
        var library = PeriodEffectAction(this, "Effects Library…", "Effects Library", "PeriodEffectLibrary", false);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 25d,
            Children = { back, open, library },
        };
        var commandRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("2*,3*"), ColumnSpacing = 21d,
            Children = { categories, results },
        };
        Grid.SetColumn(results, 1);

        var choiceScene = new Grid
        {
            MaxWidth = 470, Margin = new Thickness(56, 44, 35, 35),
            HorizontalAlignment = HorizontalAlignment.Left,
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            RowSpacing = 11,
        };
        var title = PeriodEffectTitle("EFFECTS", 32d);
        if (ThemeSurfaces.PeriodHeadingFont(this) is { } headingFont) title.FontFamily = headingFont;
        var rule = new Border { Height = 1, Background = PeriodEffectRule, Opacity = .53 };
        Grid.SetRow(rule, 1);
        Grid.SetRow(commandRow, 2);
        Grid.SetRow(footer, 3);
        choiceScene.Children.Add(title);
        choiceScene.Children.Add(rule);
        choiceScene.Children.Add(commandRow);
        choiceScene.Children.Add(footer);

        var field = new Grid
        {
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromArgb(154, 4, 2, 2)),
            Focusable = true,
        };
        AutomationProperties.SetName(field, "Effects");
        AutomationProperties.SetAutomationId(field, "PeriodQuickEffects");
        KeyboardNavigation.SetTabNavigation(field, KeyboardNavigationMode.Cycle);
        AddPeriodEffectStyles(field.Styles);
        var backdrop = new Border
        {
            Background = ThemeSurfaces.PeriodArt(this, "workspace"),
            Opacity = .54, MaxWidth = 620, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 620,
        };
        var legibility = new Border
        {
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
            Width = 710,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(144, 3, 2, 2), 0),
                    new GradientStop(Color.FromArgb(217, 3, 2, 2), .33),
                    new GradientStop(Color.FromArgb(175, 3, 2, 2), .72),
                    new GradientStop(Color.FromArgb(0, 3, 2, 2), 1),
                },
            },
        };
        field.Children.Add(backdrop);
        field.Children.Add(legibility);
        field.Children.Add(choiceScene);

        PeriodEffectRow Chosen() => results.SelectedItem as PeriodEffectRow;

        void FillResults()
        {
            if (categories.SelectedItem is not PeriodEffectRow section) return;
            var effects = catalog.Where(entry => EffectDiscovery.Ids.Equals(PeriodCategory(entry), section.Name));
            // Preserve the built-in registration order from the regular menu,
            // then place additional plugin or special entries in catalog order.
            var rows = effects.OrderBy(entry => entry.Definition != null && order.TryGetValue(entry.Definition, out var index) ? index : int.MaxValue)
                .Select(entry => new PeriodEffectRow(entry.Name, entry, Hint: entry.Category.Contains('/')
                    ? entry.Category[(entry.Category.IndexOf('/') + 1)..] : null)).ToList();
            if (HasRepeatableEffect && EffectDiscovery.Ids.Equals(section.Name, "Blurs"))
                rows.Add(new PeriodEffectRow(RepeatEffectMenuHeader, Command: RepeatPeriodEffect, Hint: "Ctrl+F"));
            results.ItemsSource = rows;
            var prefer = rows.FindIndex(row => row.Entry?.Name == "Gaussian Blur");
            results.SelectedIndex = prefer >= 0 ? prefer : rows.Count == 0 ? -1 : 0;
        }

        async Task RunSelectionAsync(PeriodEffectRow row, bool quick)
        {
            if (row == null || ownerTab == null || !ReferenceEquals(ownerTab, activeTab)) return;
            // Resolve again when activating. A package might unload between selecting
            // a row and pressing Enter (or while its keyboard focus is elsewhere).
            var entry = row.Entry == null ? null : EffectDiscovery.Catalog()
                .FirstOrDefault(candidate => EffectDiscovery.Ids.Equals(candidate.Id, row.Entry.Id));
            if (row.Entry != null && entry == null) return;
            if (quick && entry?.Definition is { Run: not null, Special: null } quickEffect)
            {
                await QueueQuickEffectAsync(quickEffect);
                return;
            }
            if (quick) return;
            ClosePeriodEffects();
            if (row.Command == RepeatPeriodEffect) await RepeatLastEffectAsync();
            else if (entry is { CustomFilter: true }) await EditCustomPixelFilterAsync();
            else if (entry != null) await ApplyEffect(entry.Definition);
        }

        bool TryFindChoice(object source, out PeriodEffectRow row)
        {
            row = null;
            if (source is not Visual visual) return false;
            var container = visual as ListBoxItem ?? visual.FindAncestorOfType<ListBoxItem>();
            row = container?.Content as PeriodEffectRow;
            return row != null;
        }

        results.AddHandler(PointerReleasedEvent, async (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || !TryFindChoice(e.Source, out var row)) return;
            if (e.KeyModifiers != KeyModifiers.None && e.KeyModifiers != KeyModifiers.Shift) return;
            e.Handled = true;
            results.SelectedItem = row;
            await RunSelectionAsync(row, e.KeyModifiers == KeyModifiers.Shift);
        }, RoutingStrategies.Tunnel);
        back.Click += (_, _) => ClosePeriodEffects();
        open.Click += async (_, _) => await RunSelectionAsync(Chosen(), false);
        library.Click += async (_, _) =>
        {
            ClosePeriodEffects();
            await ShowEffectDiscoveryAsync();
        };
        results.SelectionChanged += (_, _) =>
            open.IsEnabled = ownerTab != null && Chosen() != null;
        categories.SelectionChanged += (_, _) => FillResults();

        field.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None) return;
            switch (e.Key)
            {
                case Key.Escape:
                    e.Handled = true; ClosePeriodEffects(); break;
                case Key.Right when categories.IsKeyboardFocusWithin:
                    e.Handled = true; FocusPeriodList(results); break;
                case Key.Left when results.IsKeyboardFocusWithin:
                    e.Handled = true; FocusPeriodList(categories); break;
                case Key.Enter when categories.IsKeyboardFocusWithin:
                    e.Handled = true; FocusPeriodList(results); break;
                case Key.Enter when results.IsKeyboardFocusWithin:
                    e.Handled = true; await RunSelectionAsync(Chosen(), false); break;
            }
        }, RoutingStrategies.Tunnel);
        // Consume remaining navigation keys before they hit the editor's usual
        // key bindings; leave the routed default Tab mechanism intact.
        field.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Tab) e.Handled = true;
        }, RoutingStrategies.Bubble);

        periodEffectHost = host;
        periodEffectOverlay = field;
        periodEffectReturnFocus = returnItem;
        host.Children.Add(field);
        host.SizeChanged += ResizePeriodEffects;
        ResizePeriodEffects(host, null);
        int blurIndex = Array.FindIndex(categoryNames, name => EffectDiscovery.Ids.Equals(name, "Blurs"));
        categories.SelectedIndex = blurIndex >= 0 ? blurIndex : categoryNames.Length > 0 ? 0 : -1;
        Dispatcher.UIThread.Post(() =>
        {
            if (periodEffectOverlay == field) FocusPeriodList(categories);
        }, DispatcherPriority.Loaded);
    }

    private void ResizePeriodEffects(object sender, SizeChangedEventArgs e)
    {
        if (periodEffectOverlay == null || periodEffectHost == null) return;
        periodEffectOverlay.Width = periodEffectHost.Bounds.Width;
        periodEffectOverlay.Height = periodEffectHost.Bounds.Height;
    }

    internal void DismissPeriodEffects()
    {
        ClosePeriodEffects();
        periodEffectLibraryWindow?.Close();
    }

    private void ClosePeriodEffects(bool restoreFocus = true)
    {
        if (periodEffectOverlay == null) return;
        var host = periodEffectHost;
        var overlay = periodEffectOverlay;
        var returnFocus = periodEffectReturnFocus;
        periodEffectHost = null;
        periodEffectOverlay = null;
        periodEffectReturnFocus = null;
        host.SizeChanged -= ResizePeriodEffects;
        host.Children.Remove(overlay);
        if (restoreFocus && !windowClosed && returnFocus?.Focus() != true)
            view.Focus();
    }

    private static void FocusPeriodList(ListBox list)
    {
        if (list.SelectedIndex >= 0)
        {
            list.ScrollIntoView(list.SelectedItem);
            if (list.ContainerFromIndex(list.SelectedIndex) is Control focused && focused.Focus()) return;
        }
        list.Focus();
    }

    private static void MarkPeriodList(ListBox list, string name, string id)
    {
        list.Classes.Add("periodEffectList");
        list.Background = Brushes.Transparent;
        list.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(list, name);
        AutomationProperties.SetAutomationId(list, id);
    }

    private static void AddPeriodEffectStyles(Styles styles)
    {
        // Native item containers retain their keyboard and automation peers. The
        // little petal is only paint, not a separate interactive descendant.
        var row = new Style(s => s.OfType<ListBox>().Class("periodEffectList").Descendant().OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(2, 2)),
                new Setter(ListBoxItem.MinHeightProperty, 20d),
                new Setter(ListBoxItem.BackgroundProperty, Brushes.Transparent),
                new Setter(ListBoxItem.ForegroundProperty, PeriodEffectQuiet),
            },
        };
        styles.Add(row);
        styles.Add(new Style(s => s.OfType<Path>().Class("periodEffectPetal"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 0d) },
        });
        styles.Add(new Style(s => s.OfType<ListBox>().Class("periodEffectList").Descendant()
            .OfType<ListBoxItem>().Class(":selected").Descendant().OfType<Path>().Class("periodEffectPetal"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 1d) },
        });
        styles.Add(new Style(s => s.OfType<ListBox>().Class("periodEffectList").Descendant()
            .OfType<ListBoxItem>().Class(":selected").Descendant().OfType<TextBlock>().Class("periodEffectLabel"))
        {
            Setters = { new Setter(TextBlock.ForegroundProperty, PeriodEffectInk) },
        });
        foreach (string state in new[] { ":selected", ":pointerover", ":pressed", ":focus-visible" })
            styles.Add(new Style(s => s.OfType<ListBox>().Class("periodEffectList").Descendant().OfType<ListBoxItem>()
                .Class(state).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>())
            {
                Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Brushes.Transparent) },
            });
    }

    private static Control PeriodChoice(PeriodEffectRow row, bool allowQuick = false)
    {
        if (row == null) return null;
        var petal = new Path
        {
            Data = StreamGeometry.Parse("M0 3 Q5 5 12 0 Q10 4 5 7 Q5 4 0 3Z"),
            Width = 9, Height = 5, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Fill = PeriodEffectAccent,
            Stretch = Stretch.Fill, IsHitTestVisible = false,
        };
        petal.Classes.Add("periodEffectPetal");
        var label = new TextBlock { Text = row.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        label.Classes.Add("periodEffectLabel");
        var hint = new TextBlock { Text = row.Hint, FontSize = 11, Foreground = PeriodEffectQuiet,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 92, Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center };
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("13,*,Auto"), Children = { petal, label, hint } };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(hint, 2);
        if (allowQuick && row.Entry?.Definition is { Special: null, Run: not null })
            ToolTip.SetTip(panel, "Shift+click to apply defaults and keep the menu open.");
        else if (row.Entry is { Description: { Length: > 0 } description })
            ToolTip.SetTip(panel, description);
        if (row.Entry?.Name != null) AutomationProperties.SetName(panel, row.Entry.Name);
        return panel;
    }

    private static TextBlock PeriodEffectTitle(string text, double size) => ThemeSurfaces.Mark(
        new TextBlock { Text = text, FontSize = size, Foreground = PeriodEffectInk,
            FontWeight = FontWeight.SemiBold, LetterSpacing = 1.4,
            Effect = new DropShadowEffect { Color = Color.Parse("#AE2617"), BlurRadius = 9,
                OffsetX = 0, OffsetY = 0, Opacity = .8 } },
        ThemeSurfaces.Heading);

    private static Button PeriodEffectAction(Window chrome, string text, string name, string id, bool display = true)
    {
        var button = new Button { Content = text, Padding = new Thickness(5, 4), MinHeight = 27 };
        PeriodSceneVisuals.Word(button, text, display ? "#F2E3DB" : "#C8B8AD", "#AA2416",
            display ? 21 : 13, chrome);
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    // Real built-in previews on a bounded snapshot of the active layer. They
    // neither run plugin code nor touch the editor's live preview, document or
    // selection. Clicking an example selects that effect in the normal picker.
    private Control BuildPeriodEffectSamples(Window window, Func<string, bool> select)
    {
        var host = new WrapPanel { Orientation = Orientation.Horizontal, ItemWidth = 121, ItemHeight = 70 };
        AutomationProperties.SetName(host, "Blur examples from the active layer");
        if (activeTab?.Document.Active?.Bmp is not { } source) return host;
        double scale = Math.Min(96d / source.Width, 55d / source.Height);
        int w = Math.Max(1, (int)Math.Round(source.Width * scale));
        int h = Math.Max(1, (int)Math.Round(source.Height * scale));
        int[] snapshot;
        using (var tiny = SampleLargeThumbnail(source, w, h)) snapshot = Px.Get(tiny);
        var examples = PeriodBlurTiles.Select(name => Fx.Effects.FirstOrDefault(effect => effect.Name == name))
            .Where(effect => effect is { Run: not null, Special: null })
            .Select(effect => (effect, values: ResolveEffectDefaults(effect))).ToArray();
        var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        bool closed = false, started = false;
        window.Closed += (_, _) =>
        {
            closed = true;
            cancellation.Cancel();
            foreach (var card in host.Children.OfType<Button>())
                if (card.Content is DockPanel child && child.Children.OfType<Image>().FirstOrDefault() is { } img)
                {
                    (img.Source as Bitmap)?.Dispose();
                    img.Source = null;
                }
            if (!started) cancellation.Dispose();
        };
        window.Opened += async (_, _) =>
        {
            if (closed || started) return;
            started = true;
            try
            {
                foreach (var (effect, values) in examples)
                {
                    if (closed) break;
                    try
                    {
                        var result = await Task.Run(() => RenderEffectPixels(effect, snapshot, w, h, values, null, false, token), token);
                        if (closed) break;
                        using var bitmap = Px.Make(w, h);
                        Px.Set(bitmap, result);
                        using var stream = new MemoryStream();
                        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                        stream.Position = 0;
                        var image = new Image { Source = new Bitmap(stream), Width = 97, Height = 49,
                            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
                        var name = new TextBlock { Text = effect.Name, FontSize = 10,
                            Foreground = PeriodEffectQuiet, TextTrimming = TextTrimming.CharacterEllipsis };
                        DockPanel.SetDock(name, Dock.Bottom);
                        var content = new DockPanel { Children = { name, image } };
                        var tile = new Button { Content = content, Padding = new Thickness(4),
                            Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                        AutomationProperties.SetName(tile, "Select " + effect.Name);
                        tile.Click += (_, _) => select("effect:" + effect.Key);
                        host.Children.Add(tile);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException)
                    {
                        System.Diagnostics.Trace.WriteLine(error);
                    }
                }
            }
            finally
            {
                if (closed) cancellation.Dispose();
                else started = false;
            }
        };
        return host;
    }
}
