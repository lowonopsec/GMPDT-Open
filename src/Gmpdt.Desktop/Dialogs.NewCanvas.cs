// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

internal readonly record struct NewCanvasOptions(int Width, int Height, SD.Color Background,
    int? Dpi, bool OpenExisting = false, bool Illustration = false);

internal sealed record NewCanvasPreset(string Group, string Name, int Width, int Height, bool Paper = false)
{
    internal static readonly string[] Groups = { "Illustration", "Print", "Animation" };
    internal static readonly NewCanvasPreset[] All =
    {
        new("Illustration", "Album cover / square (3K)", 3000, 3000),
        new("Illustration", "Illustration 3:4", 1536, 2048),
        new("Illustration", "Vertical 9:16", 1080, 1920),
        new("Illustration", "Wide header", 1500, 500),
        new("Illustration", "Webcomic strip", 800, 4096),
        new("Print", "A4", 210, 297, true),
        new("Print", "A5", 148, 210, true),
        new("Print", "Manga B4 (JIS)", 257, 364, true),
        new("Print", "Manga B5 (JIS)", 182, 257, true),
        new("Print", "Japanese postcard", 100, 148, true),
        new("Print", "US Letter", 0, 0, true),
        new("Animation", "HD widescreen", 1920, 1080),
        new("Animation", "HD portrait", 1080, 1920),
        new("Animation", "Square loop", 1080, 1080),
        new("Animation", "Pixel sprite", 256, 256),
    };

    internal (int Width, int Height) Pixels(int dpi, bool landscape)
    {
        (int w, int h) = Paper
            ? Name == "US Letter" ? (Round(8.5 * dpi), 11 * dpi) : (Round(Width * dpi / 25.4), Round(Height * dpi / 25.4))
            : (Width, Height);
        return landscape ? (h, w) : (w, h);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
    public override string ToString() => Name;
}

internal static partial class Dialogs
{
    public static async Task<NewCanvasOptions?> NewImage(Window owner)
    {
        var window = Shell("New Image", 592, 467);
        window.CanResize = true;
        window.MinWidth = 490;
        window.MinHeight = 340;
        window.Background = owner.Background ?? window.Background;
        window.Foreground = owner.Foreground;
        var group = new ComboBox { Name = "NewCanvasGroup", ItemsSource = NewCanvasPreset.Groups, SelectedIndex = 0 };
        var preset = new ComboBox { Name = "NewCanvasPreset", HorizontalAlignment = HorizontalAlignment.Stretch };
        var background = new ComboBox { Name = "NewCanvasBackground", ItemsSource = new[] { "White", "Transparent", "Black", "Custom color" }, SelectedIndex = 0 };
        AutomationProperties.SetName(group, "Preset category");
        AutomationProperties.SetName(preset, "Canvas preset");
        AutomationProperties.SetName(background, "Canvas background");
        ToolTip.SetTip(preset, "Edit either dimension to switch to Custom. For print presets, DPI sets the pixel dimensions.");
        var w = Number("NewCanvasWidth", 800, 1, 20000);
        var h = Number("NewCanvasHeight", 600, 1, 20000);
        var dpi = Number("NewCanvasDpi", 300, 72, 1200);
        var swap = new Button { Content = "Swap width / height" };
        var color = new Button { Content = "Choose color…", IsVisible = false };
        var import = new Button { Content = "Open Image…" };
        var ok = Button("OK", true);
        var cancel = Button("Cancel");
        cancel.IsCancel = true;
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .8 };
        var thumbnail = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        var sample = new StackPanel { Width = 145, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { new Border { Height = 120, Background = new SolidColorBrush(Color.Parse("#383838")), Child = thumbnail }, hint } };
        var fields = new StackPanel { Spacing = 6 };
        fields.Children.Add(Field("Category", group));
        fields.Children.Add(Field("Preset", preset));
        fields.Children.Add(Field("Width (px)", w));
        fields.Children.Add(Field("Height (px)", h));
        var dpiRow = Field("Print DPI", dpi);
        fields.Children.Add(dpiRow);
        fields.Children.Add(swap);
        fields.Children.Add(Field("Background", background));
        fields.Children.Add(color);
        var illustration = new ComboBox { Name = "NewIllustrationLayers", ItemsSource = new[] { "Single layer", "Illustration (8 layers)" }, SelectedIndex = 0 };
        AutomationProperties.SetName(illustration, "Starting layers");
        ToolTip.SetTip(illustration, "Start on a faint sketch. Includes a coloring folder, clipped shadows, line art and lights.");
        fields.Children.Add(Field("Layers", illustration));
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,145"), ColumnSpacing = 18 };
        Grid.SetColumn(sample, 1);
        body.Children.Add(fields);
        body.Children.Add(sample);

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(16) };
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(import, Dock.Left);
        footer.Children.Add(import);
        var actions = Buttons(ok, cancel);
        actions.Margin = new Thickness(0);
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        window.Content = root;

        SD.Color custom = SD.Color.FromArgb(255, 180, 200, 214);
        bool landscape = false, filling = false;
        NewCanvasOptions? result = null;
        int Width() => (int)(w.Value ?? 1);
        int Height() => (int)(h.Value ?? 1);
        int Dpi() => (int)(dpi.Value ?? 300);
        bool Print() => group.SelectedIndex == 1;
        SD.Color Background() => background.SelectedIndex switch
        {
            1 => SD.Color.Transparent, 2 => SD.Color.Black, 3 => custom, _ => SD.Color.White,
        };
        void Refresh()
        {
            int width = Width(), height = Height();
            double scale = 100d / Math.Max(width, height);
            thumbnail.Width = Math.Max(3, width * scale);
            thumbnail.Height = Math.Max(3, height * scale);
            var fill = Background();
            thumbnail.Background = new SolidColorBrush(Color.FromArgb(fill.A, fill.R, fill.G, fill.B));
            hint.Text = $"{width:N0} × {height:N0} px" +
                (Print() ? $"\n{width / (double)Dpi() * 2.54:0.##} × {height / (double)Dpi() * 2.54:0.##} cm at {Dpi()} DPI" : "") +
                (fill.A == 0 ? "\nTransparent" : "");
            color.IsVisible = background.SelectedIndex == 3;
            ok.IsEnabled = illustration.SelectedIndex == 0 || IllustrationLayers.Fits(width, height);
            if (!ok.IsEnabled) hint.Text += "\nReduce the canvas to 6 MP or less to save all 8 layers.";
            else if (illustration.SelectedIndex == 1 && (long)width * height * 8 > RecoveryStore.MaxLayerPixels)
                hint.Text += "\nToo large for recovery copies. Save regularly as .gmpdt.";
        }
        void ApplyPreset()
        {
            if (filling || preset.SelectedItem is not NewCanvasPreset selected) return;
            var size = selected.Pixels(Dpi(), landscape);
            SetDimensions(size.Width, size.Height);
        }
        void SetDimensions(decimal? width, decimal? height)
        {
            // Preset and swap update two dependent fields; neither is a manual edit.
            filling = true;
            try { w.Value = width; h.Value = height; }
            finally { filling = false; }
            Refresh();
        }
        void DimensionEdited()
        {
            if (filling) return;
            if (preset.SelectedIndex > 0) preset.SelectedIndex = 0;
            Refresh();
        }
        void SetGroup()
        {
            filling = true;
            var groupName = NewCanvasPreset.Groups[Math.Max(0, group.SelectedIndex)];
            preset.ItemsSource = new object[] { "Custom" }.Concat(NewCanvasPreset.All.Where(item => item.Group == groupName));
            preset.SelectedIndex = 0;
            dpiRow.IsVisible = Print();
            filling = false;
            Refresh();
        }
        group.SelectionChanged += (_, _) => SetGroup();
        preset.SelectionChanged += (_, _) => { landscape = false; ApplyPreset(); };
        dpi.ValueChanged += (_, _) => { if (Print()) ApplyPreset(); Refresh(); };
        w.ValueChanged += (_, _) => DimensionEdited();
        h.ValueChanged += (_, _) => DimensionEdited();
        background.SelectionChanged += (_, _) => Refresh();
        swap.Click += (_, _) => { landscape = !landscape; SetDimensions(h.Value, w.Value); };
        color.Click += async (_, _) =>
        {
            if (await ColorPicker(window, custom, "Canvas background color", allowAlpha: false) is { } chosen && window.IsVisible)
            {
                custom = chosen;
                Refresh();
            }
        };
        illustration.SelectionChanged += (_, _) => Refresh();
        ok.Click += (_, _) => { result = new(Width(), Height(), Background(), Print() ? Dpi() : null,
            Illustration: illustration.SelectedIndex == 1); window.Close(); };
        import.Click += (_, _) => { result = new(0, 0, default, null, OpenExisting: true); window.Close(); };
        cancel.Click += (_, _) => window.Close();
        SetGroup();
        MainWindow.InheritDialogSkin(owner, window);
        await window.ShowDialog(owner);
        return result;
    }

    private static NumericUpDown Number(string name, int value, int min, int max)
    {
        var field = new NumericUpDown { Name = name, Minimum = min, Maximum = max, Value = value, Increment = 1,
            FormatString = "0", ClipValueToMinMax = true };
        AutomationProperties.SetName(field, name switch
        {
            "NewCanvasWidth" => "Canvas width", "NewCanvasHeight" => "Canvas height", _ => "Print DPI",
        });
        return field;
    }

    private static Control Field(string name, Control control)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("105,*"), ColumnSpacing = 8 };
        Grid.SetColumn(control, 1);
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }
}
