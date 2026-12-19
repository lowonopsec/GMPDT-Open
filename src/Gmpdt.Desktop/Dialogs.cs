// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    internal enum SaveDecision { Cancel, Save, Discard }

    internal static partial class Dialogs
    {
        private static Window Shell(string title, double width, double height)
        {
            return new Window
            {
                Title = title,
                Width = width,
                Height = height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
        }

        private static StackPanel Buttons(Button accept, Button cancel)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
            };
            if (cancel != null) row.Children.Add(cancel);
            row.Children.Add(accept);
            return row;
        }

        private static Button Button(string text, bool primary = false)
        {
            var button = new Button { Content = text, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (primary) button.IsDefault = true;
            return button;
        }

        // Names, import diagnostics and plugin messages can span many lines. Keep
        // the decision row and any trust warning outside the scrolling message.
        private static Grid MessageLayout(string message, Control footer, string warning = null)
        {
            var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), Margin = new Thickness(18) };
            var messageView = new ScrollViewer
            {
                Focusable = true,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = ThemeSurfaces.Mark(new TextBlock
                {
                    Text = message, TextWrapping = TextWrapping.Wrap,
                }, ThemeSurfaces.Prose),
            };
            panel.Children.Add(messageView);
            if (!string.IsNullOrEmpty(warning))
            {
                var note = new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
                Grid.SetRow(note, 1);
                panel.Children.Add(note);
            }
            Grid.SetRow(footer, 2);
            panel.Children.Add(footer);
            return panel;
        }

        public static async Task Info(Window owner, string title, string message)
        {
            var window = Shell(title, 420, 200);
            window.CanResize = true;
            window.MinHeight = 140;
            window.MinWidth = 300;
            var ok = Button("OK", true);
            ok.IsCancel = true;
            window.Content = MessageLayout(message, Buttons(ok, null));
            ok.Click += (_, _) => window.Close();
            MainWindow.InheritDialogSkin(owner, window);
            await window.ShowDialog(owner);
        }

        public static async Task<bool> Confirm(Window owner, string title, string message, bool resizable = false,
            string warning = null)
        {
            var window = Shell(title, resizable ? 520 : 420, resizable ? 340 : 200);
            if (resizable)
            {
                window.CanResize = true;
                window.MinWidth = 320;
                window.MinHeight = 220;
            }
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            window.Content = MessageLayout(message, Buttons(ok, cancel), warning);
            bool result = false;
            ok.Click += (_, _) => { result = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            MainWindow.InheritDialogSkin(owner, window);
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<SaveDecision> ConfirmSave(Window owner, string name)
        {
            var window = Shell("Unsaved changes", 450, 152);
            var save = Button("Save", true);
            var discard = Button("Discard");
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            var buttons = Buttons(cancel, null);
            buttons.Children.Insert(0, discard);
            buttons.Children.Insert(0, save);
            window.CanResize = true;
            window.MinWidth = 360;
            window.MinHeight = 152;
            window.Content = MessageLayout($"Save changes to {name}?", buttons);
            SaveDecision result = SaveDecision.Cancel;
            save.Click += (_, _) => { result = SaveDecision.Save; window.Close(); };
            discard.Click += (_, _) => { result = SaveDecision.Discard; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            MainWindow.InheritDialogSkin(owner, window);
            if (ThemeSurfaces.HasPeriodChrome(owner))
            {
                // The same native buttons move to the scene, leaving the legacy layout untouched.
                buttons.Children.Clear();
                ConfigurePeriodSaveScene(owner, window, name, save, discard, cancel);
            }
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<string> Prompt(Window owner, string title, string label, string initial)
        {
            var window = Shell(title, 420, 210);
            var box = new TextBox { Text = initial ?? string.Empty };
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            AutomationProperties.SetName(box, label);
            window.Content = MessageLayout(label, new StackPanel { Spacing = 2, Children = { box, Buttons(ok, cancel) } });
            string result = null;
            ok.Click += (_, _) => { result = box.Text; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            window.Opened += (_, _) => box.Focus();
            MainWindow.InheritDialogSkin(owner, window);
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<(int Width, int Height)?> SizePicker(Window owner, string title,
            int width, int height, int max = 20000)
        {
            var size = await ImageSizePicker(owner, title, width, height, max, chooseBackground: false);
            return size is { } selected ? (selected.Width, selected.Height) : null;
        }


        private static async Task<(int Width, int Height, bool White)?> ImageSizePicker(Window owner, string title,
            int width, int height, int max, bool chooseBackground)
        {
            var window = Shell(title, 380, chooseBackground ? 265 : 230);
            var w = new NumericUpDown { Minimum = 1, Maximum = max, Value = Math.Clamp(width, 1, max), Increment = 1 };
            var h = new NumericUpDown { Minimum = 1, Maximum = max, Value = Math.Clamp(height, 1, max), Increment = 1 };
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            AutomationProperties.SetName(w, "Width");
            AutomationProperties.SetName(h, "Height");
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 10,
            };
            grid.Children.Add(new TextBlock { Text = "Width", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(w, 1);
            grid.Children.Add(w);
            var hLabel = new TextBlock { Text = "Height", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(hLabel, 1);
            grid.Children.Add(hLabel);
            Grid.SetColumn(h, 1);
            Grid.SetRow(h, 1);
            grid.Children.Add(h);
            ComboBox background = null;
            if (chooseBackground)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                background = new ComboBox { ItemsSource = new[] { "White", "Transparent" }, SelectedIndex = 0 };
                var label = new TextBlock { Text = "Background", VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(label, 2);
                Grid.SetRow(background, 2);
                Grid.SetColumn(background, 1);
                grid.Children.Add(label);
                grid.Children.Add(background);
            }
            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(18) };
            panel.Children.Add(grid);
            panel.Children.Add(Buttons(ok, cancel));
            window.Content = panel;
            (int, int, bool)? result = null;
            ok.Click += (_, _) =>
            {
                result = ((int)(w.Value ?? 1), (int)(h.Value ?? 1), background?.SelectedIndex != 1);
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            MainWindow.InheritDialogSkin(owner, window);
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<System.Drawing.Color?> ColorPicker(Window owner, System.Drawing.Color initial,
            string title = "Choose Color", bool allowAlpha = true)
        {
            var window = Shell(title, 540, 340);
            window.CanResize = true;
            window.MinWidth = 470;
            window.MinHeight = 310;
            window.Background = owner.Background ?? window.Background;
            window.Foreground = owner.Foreground;

            var original = Color.FromArgb(allowAlpha ? initial.A : (byte)255, initial.R, initial.G, initial.B);
            var current = original;
            var picker = new HsvColorPicker { MaxWidth = 320, MaxHeight = 320 };
            Avalonia.Automation.AutomationProperties.SetName(picker, title + " HSV picker");

            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,6*"), ColumnSpacing = 16 };
            var controls = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(controls, 1);
            body.Children.Add(picker);
            body.Children.Add(controls);

            var labels = new[] { "Red", "Green", "Blue", "Alpha" };
            var sliders = new Slider[allowAlpha ? 4 : 3];
            var readings = new TextBlock[sliders.Length];
            bool syncing = false;
            for (int i = 0; i < sliders.Length; i++)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,30"), ColumnSpacing = 4 };
                row.Children.Add(new TextBlock { Text = labels[i], VerticalAlignment = VerticalAlignment.Center });
                var slider = sliders[i] = new Slider
                {
                    Minimum = 0, Maximum = 255, SmallChange = 1, LargeChange = 10,
                    TickFrequency = 1, IsSnapToTickEnabled = true, Height = 28, MinHeight = 28
                };
                Avalonia.Automation.AutomationProperties.SetName(slider, labels[i]);
                var reading = readings[i] = new TextBlock
                {
                    TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(slider, 1);
                Grid.SetColumn(reading, 2);
                row.Children.Add(slider);
                row.Children.Add(reading);
                controls.Children.Add(row);
            }

            var hexRow = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), ColumnSpacing = 4 };
            hexRow.Children.Add(new TextBlock { Text = "Hex", VerticalAlignment = VerticalAlignment.Center });
            var hex = new TextBox { Padding = new Thickness(6, 3), VerticalContentAlignment = VerticalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(hex, "Hex color");
            ToolTip.SetTip(hex, allowAlpha ? "#RRGGBB or #AARRGGBB" : "#RRGGBB");
            Grid.SetColumn(hex, 1);
            hexRow.Children.Add(hex);
            controls.Children.Add(hexRow);

            var previews = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
            Border AddPreview(string label, int column)
            {
                var chip = new Border { Height = 26, BorderBrush = window.Foreground, BorderThickness = new Thickness(1) };
                var stack = new StackPanel { Spacing = 3 };
                stack.Children.Add(new TextBlock { Text = label, FontSize = 12 });
                stack.Children.Add(chip);
                Grid.SetColumn(stack, column);
                previews.Children.Add(stack);
                return chip;
            }
            AddPreview("Original", 0).Background = new SolidColorBrush(original);
            var preview = AddPreview("Current", 1);
            controls.Children.Add(previews);

            var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(14) };
            root.Children.Add(body);
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            var footer = Buttons(ok, cancel);
            Grid.SetRow(footer, 1);
            root.Children.Add(footer);
            var error = new TextBlock
            {
                Text = allowAlpha ? "Use #RRGGBB or #AARRGGBB" : "Use #RRGGBB",
                VerticalAlignment = VerticalAlignment.Center, IsVisible = false, FontSize = 12,
                Margin = new Thickness(0, 8, 184, 0), TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(error, 1);
            root.Children.Add(error);
            window.Content = root;

            // Keep edits local until OK. An echo into the HSV control preserves its remembered
            // hue even when a user drags through gray or black.
            void SetColor(Color value)
            {
                syncing = true;
                try
                {
                    current = allowAlpha ? value : Color.FromRgb(value.R, value.G, value.B);
                    picker.Color = current;
                    preview.Background = new SolidColorBrush(current);
                    hex.Text = allowAlpha ? $"#{current.A:X2}{current.R:X2}{current.G:X2}{current.B:X2}" :
                        EditorThemePalette.Hex(current);
                    error.IsVisible = false;
                    for (int i = 0; i < sliders.Length; i++)
                    {
                        byte channel = i switch { 0 => current.R, 1 => current.G, 2 => current.B, _ => current.A };
                        sliders[i].Value = channel;
                        readings[i].Text = channel.ToString(CultureInfo.InvariantCulture);
                    }
                }
                finally { syncing = false; }
            }
            SetColor(original);
            picker.ColorChanged += (_, _) => SetColor(picker.Color);
            foreach (var slider in sliders)
                slider.ValueChanged += (_, _) =>
                {
                    if (syncing) return;
                    byte Channel(int index) => (byte)Math.Round(sliders[index].Value);
                    SetColor(Color.FromArgb(allowAlpha ? Channel(3) : (byte)255, Channel(0), Channel(1), Channel(2)));
                };

            bool ApplyHex()
            {
                if (!TryParseHex(hex.Text, out var parsed))
                {
                    error.IsVisible = true;
                    return false;
                }
                SetColor(Color.FromArgb(parsed.A, parsed.R, parsed.G, parsed.B));
                return true;
            }
            hex.LostFocus += (_, _) => ApplyHex();
            System.Drawing.Color? result = null;
            void Accept()
            {
                if (!ApplyHex())
                {
                    hex.Focus();
                    hex.SelectAll();
                    return;
                }
                result = System.Drawing.Color.FromArgb(current.A, current.R, current.G, current.B);
                window.Close();
            }
            hex.KeyDown += (_, e) =>
            {
                if (e.Key != Avalonia.Input.Key.Enter) return;
                e.Handled = true;
                Accept();
            };
            ok.Click += (_, _) => Accept();
            cancel.Click += (_, _) => window.Close();
            MainWindow.InheritDialogSkin(owner, window);
            await window.ShowDialog(owner);
            return result;
        }

        public static bool TryParseHex(string text, out System.Drawing.Color color)
        {
            color = System.Drawing.Color.Black;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var value = text.Trim().TrimStart('#');
            if (value.Length == 6) value = "FF" + value;
            if (value.Length != 8 ||
                !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) return false;
            color = System.Drawing.Color.FromArgb((int)((argb >> 24) & 255), (int)((argb >> 16) & 255),
                (int)((argb >> 8) & 255), (int)(argb & 255));
            return true;
        }

        /// <summary>
        /// Builds the parameter dialog without showing it, so the caller can drive the live
        /// preview against the canvas. The caller owns the dialog lifecycle and result.
        /// <paramref name="defaults"/> supplies palette-resolved initial values (for example
        /// ColorSlot primary/secondary ARGB) without mutating the canonical Effect.
        /// </summary>
        public static EffectParameterDialog CreateEffectParameters(Effect effect, double[] defaults = null,
            bool standaloneChrome = false)
        {
            var window = Shell(effect.Name, 470, Math.Min(620, 240 + effect.Ps.Length * 58));
            var stack = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
            var readers = new List<Func<double>>();
            Action notifyChanged = null;

            if (effect.Description != null)
                stack.Children.Add(ThemeSurfaces.Mark(new TextBlock
                {
                    Text = effect.Description, FontSize = 12, Width = 285, TextWrapping = TextWrapping.Wrap,
                }, ThemeSurfaces.Prose));

            for (int i = 0; i < effect.Ps.Length; i++)
            {
                var parameter = effect.Ps[i];
                double initial = defaults != null && i < defaults.Length ? defaults[i] : parameter.Def;
                if (parameter.Choices != null)
                {
                    var combo = new ComboBox { ItemsSource = parameter.Choices, SelectedIndex = Math.Clamp((int)initial, 0, parameter.Choices.Length - 1) };
                    stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 12 });
                    stack.Children.Add(combo);
                    combo.SelectionChanged += (_, _) => notifyChanged?.Invoke();
                    readers.Add(() => Math.Clamp(combo.SelectedIndex, 0, parameter.Choices.Length - 1));
                    continue;
                }
                if (parameter.Color)
                {
                    var color = System.Drawing.Color.FromArgb(unchecked((int)(long)initial));
                    var hex = new TextBox { Text = $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}" };
                    var pick = Button("Pick…");
                    pick.Click += async (_, _) =>
                    {
                        TryParseHex(hex.Text, out var current);
                        var chosen = await ColorPicker(window, current, parameter.Name);
                        if (chosen is { } c) hex.Text = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
                    };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
                    row.Children.Add(hex);
                    Grid.SetColumn(pick, 1);
                    row.Children.Add(pick);
                    stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 12 });
                    stack.Children.Add(row);
                    hex.TextChanged += (_, _) => notifyChanged?.Invoke();
                    readers.Add(() =>
                    {
                        if (!TryParseHex(hex.Text, out var c)) return initial;
                        return unchecked((int)((uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | (uint)c.B));
                    });
                    continue;
                }

                var label = new TextBlock { Text = parameter.Name, FontSize = 12 };
                var valueLabel = new TextBlock { Text = Format(parameter, initial), HorizontalAlignment = HorizontalAlignment.Right };
                var slider = new Slider
                {
                    Minimum = parameter.Min,
                    Maximum = parameter.Max,
                    Value = Math.Clamp(initial, parameter.Min, parameter.Max),
                };
                Avalonia.Automation.AutomationProperties.SetName(slider, parameter.Name);
                slider.ValueChanged += (_, e) =>
                {
                    valueLabel.Text = Format(parameter, e.NewValue);
                    notifyChanged?.Invoke();
                };
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                header.Children.Add(label);
                Grid.SetColumn(valueLabel, 1);
                header.Children.Add(valueLabel);
                stack.Children.Add(header);
                stack.Children.Add(slider);
                readers.Add(() => parameter.Int ? Math.Round(slider.Value) : slider.Value);
            }

            var status = new TextBlock { Text = "Rendering preview…", FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var apply = Button("Apply", true);
            apply.IsEnabled = false;
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            stack.Children.Add(status);
            stack.Children.Add(Buttons(apply, cancel));
            var scroll = new ScrollViewer { Content = stack };
            window.Content = standaloneChrome ? ThemeSurfaces.Wrap(scroll, ThemeSurfaces.Effects) : scroll;

            var dialog = new EffectParameterDialog(window, apply, status,
                () => readers.ConvertAll(reader => reader()).ToArray());
            notifyChanged = dialog.NotifyChanged;
            apply.Click += (_, _) => dialog.Accept();
            cancel.Click += (_, _) => window.Close();
            return dialog;
        }

        private static string Format(Param parameter, double value) =>
            parameter.Int ? ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
                          : value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Parameter controls for an effect, driven by the caller through a live preview.</summary>
    internal sealed class EffectParameterDialog
    {
        private readonly Func<double[]> readValues;

        internal EffectParameterDialog(Window window, Button apply, TextBlock status, Func<double[]> readValues)
        {
            Window = window;
            Apply = apply;
            Status = status;
            this.readValues = readValues;
        }

        public Window Window { get; }
        public Button Apply { get; }
        public TextBlock Status { get; }
        public bool Accepted { get; private set; }

        public event Action Changed;

        public double[] ReadValues() => readValues();

        internal void NotifyChanged() => Changed?.Invoke();

        internal void Accept()
        {
            Accepted = true;
            Window.Close();
        }
    }
}
