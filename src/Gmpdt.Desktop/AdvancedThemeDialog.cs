// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal static class AdvancedThemeDialog
{
    internal static async Task<(bool Accepted, EditorThemeSkin Skin)> EditAsync(Window owner, EditorThemePalette palette)
    {
        var initial = palette.Skin ?? EditorThemeSkin.Presets[0].Palette.Skin;
        string Serialize(EditorThemeSkin spec) => JsonSerializer.Serialize(spec, EditorThemeSkin.JsonOptions);

        var dialog = new Window
        {
            Title = "Advanced Theme", Width = 760, Height = 630, MinWidth = 470, MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        MainWindow.InheritDialogSkin(owner, dialog);
        var editor = new TextBox
        {
            Text = Serialize(initial), AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("monospace"), MaxLength = EditorThemeSkin.MaxFileBytes,
        };
        AutomationProperties.SetName(editor, "Skin JSON");
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(message, "Advanced theme status");
        var explanation = new TextBlock
        {
            Text = "Tune the basic controls here. Edit the JSON below for individual control states, images and overlays. Preview checks your changes before applying them.",
            TextWrapping = TextWrapping.Wrap,
        };
        var radius = new NumericUpDown { Minimum = 0, Maximum = 20, Value = (decimal)initial.Radius, Width = 86, FormatString = "0.#" };
        var edge = new NumericUpDown { Minimum = 0, Maximum = 3, Value = (decimal)initial.Border, Width = 86, FormatString = "0.#" };
        var speed = new NumericUpDown { Minimum = 0, Maximum = 250, Increment = 10, Value = initial.TransitionMs, Width = 94, FormatString = "0" };
        var navigation = new ComboBox
        {
            ItemsSource = new[] { "Default", "Arrows wrap", "Arrows stop at ends" },
            SelectedIndex = initial.TabNavigation == "cycle" ? 1 : initial.TabNavigation == "contained" ? 2 : 0,
        };
        static int FontIndex(string font) => font switch { "serif" => 1, "monospace" => 2, _ => 0 };
        var interfaceFont = new ComboBox
        {
            ItemsSource = new[] { "App default", "Serif", "Monospace" },
            SelectedIndex = FontIndex(initial.UiFont),
        };
        static StackPanel Field(string label, Control input)
        {
            AutomationProperties.SetName(input, label);
            return new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label }, input } };
        }
        var basics = new WrapPanel { ItemSpacing = 12, LineSpacing = 6, Children =
            { Field("Corner radius", radius), Field("Border width", edge), Field("Fade (ms)", speed), Field("Toolbar arrows", navigation), Field("Interface font", interfaceFont) } };
        var paint = new Button { Content = "Edit Control Colors…" };
        var preview = new Button { Content = "Preview skin" };
        var texture = new Button { Content = "Set canvas texture…" };
        var use = new Button { Content = "Use Skin", IsDefault = true };
        var remove = new Button { Content = "Use Colors Only" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var tray = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { paint, preview, texture, use, remove, cancel } };
        var sample = new ToggleButton { Content = "Toggle preview", MinWidth = 110 };
        var sampleButton = new Button { Content = "Button preview", MinWidth = 110 };
        var unavailable = new Button { Content = "Disabled preview", IsEnabled = false };
        var sampleRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { sample, sampleButton, unavailable } };
        var rows = new Grid { Margin = new Thickness(14), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"), RowSpacing = 9 };
        void Row(Control c, int i) { Grid.SetRow(c, i); rows.Children.Add(c); }
        Row(explanation, 0);
        Row(basics, 1);
        Row(editor, 2);
        Row(sampleRow, 3);
        Row(message, 4);
        Row(tray, 5);
        dialog.Content = rows;
        bool closed = false, syncing = false, basicsEdited = false;
        void Changed() { if (!syncing) basicsEdited = true; }
        radius.ValueChanged += (_, _) => Changed();
        edge.ValueChanged += (_, _) => Changed();
        speed.ValueChanged += (_, _) => Changed();
        navigation.SelectionChanged += (_, _) => Changed();
        interfaceFont.SelectionChanged += (_, _) => Changed();
        dialog.Closed += (_, _) => closed = true;
        (bool Accepted, EditorThemeSkin Skin) result = default;

        EditorThemeSkin Validate()
        {
            var value = editor.Text ?? "";
            if (Encoding.UTF8.GetByteCount(value) > EditorThemeSkin.MaxFileBytes - 1024)
                throw new InvalidDataException("Skin JSON is too large.");
            using var parsed = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 12 });
            var spec = EditorThemeSkin.Read(parsed.RootElement);
            return !basicsEdited ? spec : spec with
            {
                Radius = (double)(radius.Value ?? 0), Border = (double)(edge.Value ?? 0),
                TransitionMs = (int)(speed.Value ?? 0),
                TabNavigation = navigation.SelectedIndex switch { 1 => "cycle", 2 => "contained", _ => "default" },
                UiFont = interfaceFont.SelectedIndex switch { 1 => "serif", 2 => "monospace", _ => null },
            };
        }
        void Refresh(EditorThemeSkin spec)
        {
            syncing = true;
            try
            {
                radius.Value = (decimal)spec.Radius;
                edge.Value = (decimal)spec.Border;
                speed.Value = spec.TransitionMs;
                navigation.SelectedIndex = spec.TabNavigation == "cycle" ? 1 : spec.TabNavigation == "contained" ? 2 : 0;
                interfaceFont.SelectedIndex = FontIndex(spec.UiFont);
                if (basicsEdited) editor.Text = Serialize(spec);
                basicsEdited = false;
            }
            finally { syncing = false; }
            MainWindow.SetThemeResources(dialog, new EditorThemePalette(
                EditorThemePalette.Roles.Select(role => palette[role]), spec));
            message.Text = "Valid skin. Use Skin to preview it in the editor.";
        }
        void Apply(bool accepted)
        {
            try
            {
                var next = Validate();
                Refresh(next);
                if (accepted) { result = (true, next); dialog.Close(); }
            }
            catch (Exception ex) when (EditorThemePreferences.IsFileError(ex))
            { message.Text = ex.Message; }
        }
        paint.Click += async (_, _) =>
        {
            try
            {
                var spec = Validate();
                var edited = await EditPaintAsync(dialog, spec);
                if (edited != null && !closed)
                {
                    editor.Text = Serialize(edited);
                    Refresh(edited);
                }
            }
            catch (Exception ex) when (EditorThemePreferences.IsFileError(ex))
            { if (!closed) message.Text = ex.Message; }
        };
        preview.Click += (_, _) => Apply(false);
        use.Click += (_, _) => Apply(true);
        remove.Click += (_, _) => { result = (true, null); dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        texture.Click += async (_, _) =>
        {
            try
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose a canvas surround texture", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("PNG image") { Patterns = new[] { "*.png" } } },
                });
                if (files.Count == 0) return;
                using var file = files[0];
                if (closed) return;
                using var stream = await file.OpenReadAsync();
                var bytes = new byte[EditorThemeSkin.MaxPngBytes + 1];
                var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false);
                if (closed) return;
                if (count > EditorThemeSkin.MaxPngBytes) throw new InvalidDataException("Canvas texture is larger than 256 KiB.");
                var encoded = Convert.ToBase64String(bytes, 0, count);
                using var image = EditorThemeSkin.DecodeTexture(encoded);
                var spec = Validate();
                spec = spec with { Overlay = (spec.Overlay ?? new()) with { SurroundTexture = encoded } };
                editor.Text = Serialize(spec);
                Refresh(spec);
            }
            catch (Exception ex) when (EditorThemePreferences.IsFileError(ex))
            { if (!closed) message.Text = ex.Message; }
        };
        await dialog.ShowDialog(owner);
        return result;
    }

    private static async Task<EditorThemeSkin> EditPaintAsync(Window owner, EditorThemeSkin skin)
    {
        var dialog = new Window
        {
            Title = "Control Colors", Width = 500, MinWidth = 420, Height = 455, MinHeight = 390,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        MainWindow.InheritDialogSkin(owner, dialog);
        var role = new ComboBox { ItemsSource = EditorThemeSkin.Roles.Select(r => char.ToUpperInvariant(r[0]) + r[1..]).ToArray(), SelectedIndex = 0 };
        var state = new ComboBox { ItemsSource = new[] { "Normal", "Hover", "Pressed", "Checked / selected", "Disabled", "Keyboard focus" }, SelectedIndex = 0 };
        var finish = new ComboBox
        {
            ItemsSource = new[] { "Inherit finish" }.Concat(EditorThemeSkin.Finishes).ToArray(),
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(finish, "Surface finish");
        var image = new CheckBox { Content = "Use embedded PNG instead of gradient", IsEnabled = skin.Overlay?.SurroundTexture != null };
        var fields = new TextBox[5];
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var help = new TextBlock { Text = "Empty colors inherit. Choose a role and state, then edit its appearance.", TextWrapping = TextWrapping.Wrap };
        var use = new Button { Content = "Use Colors", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var stack = new StackPanel { Margin = new Thickness(14), Spacing = 8, Children = { help } };
        var controls = skin.Controls ?? new System.Collections.Generic.Dictionary<string, EditorSkinStates>(StringComparer.Ordinal);
        EditorSkinStates States() => controls.TryGetValue(EditorThemeSkin.Roles[role.SelectedIndex], out var states) ? states : new();
        EditorSkinPaint Paint() => (state.SelectedIndex switch
        {
            0 => States().Normal, 1 => States().Hover, 2 => States().Pressed,
            3 => States().Checked, 4 => States().Disabled, _ => States().Focus,
        }) ?? new();
        void Load()
        {
            var p = Paint();
            var values = new[] { p.Top, p.Bottom, p.Edge, p.Text, p.Highlight };
            for (var i = 0; i < fields.Length; i++) fields[i].Text = values[i];
            image.IsChecked = p.Image;
            finish.SelectedIndex = Array.IndexOf(EditorThemeSkin.Finishes, p.Finish) + 1;
            status.Text = "";
        }
        var choices = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { role, state, finish } };
        AutomationProperties.SetName(role, "Control role");
        AutomationProperties.SetName(state, "Control state");
        stack.Children.Add(choices);
        var names = new[] { "Top color", "Bottom color", "Edge color", "Text color", "Gloss highlight" };
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i] = new TextBox { Watermark = "#RRGGBB or inherit" };
            AutomationProperties.SetName(field, names[i]);
            var pick = new Button { Content = "Pick…" };
            AutomationProperties.SetName(pick, "Pick " + names[i].ToLowerInvariant());
            pick.Click += async (_, _) =>
            {
                var old = EditorThemePalette.TryParseColor(field.Text, out var color)
                    ? System.Drawing.Color.FromArgb(color.R, color.G, color.B) : System.Drawing.Color.White;
                var target = (role.SelectedIndex, state.SelectedIndex);
                var chosen = await Dialogs.ColorPicker(dialog, old, "Choose Skin Color");
                if (dialog.IsVisible && target == (role.SelectedIndex, state.SelectedIndex) && chosen is { } c)
                    field.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("116,*,Auto"), ColumnSpacing = 8 };
            row.Children.Add(new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(field, 1); row.Children.Add(field);
            Grid.SetColumn(pick, 2); row.Children.Add(pick);
            stack.Children.Add(row);
        }
        image.IsThreeState = true;
        stack.Children.Add(image);
        stack.Children.Add(status);
        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { use, cancel } });
        dialog.Content = new ScrollViewer { Content = stack };
        role.SelectionChanged += (_, _) => Load();
        state.SelectionChanged += (_, _) => Load();
        Load();
        EditorThemeSkin result = null;
        use.Click += (_, _) =>
        {
            var c = fields.Select(f => string.IsNullOrWhiteSpace(f.Text) ? null : f.Text.Trim()).ToArray();
            if (c.Any(x => x != null && !EditorThemePalette.TryParseColor(x, out _)))
            {
                status.Text = "Use #RRGGBB or leave the color empty.";
                return;
            }
            var p = new EditorSkinPaint(c[0], c[1], c[2], c[3], c[4], image.IsChecked,
                finish.SelectedIndex > 0 ? EditorThemeSkin.Finishes[finish.SelectedIndex - 1] : null);
            var old = States();
            var changed = state.SelectedIndex switch
            {
                0 => old with { Normal = p }, 1 => old with { Hover = p }, 2 => old with { Pressed = p },
                3 => old with { Checked = p }, 4 => old with { Disabled = p }, _ => old with { Focus = p },
            };
            var next = new System.Collections.Generic.Dictionary<string, EditorSkinStates>(controls, StringComparer.Ordinal)
            {
                [EditorThemeSkin.Roles[role.SelectedIndex]] = changed,
            };
            result = skin with { Controls = next };
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return result;
    }
}
