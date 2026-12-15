// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static IBrush ArchiveRuledPlate(bool lacquer)
    {
        static Color C(string hex) => Color.Parse(hex);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(lacquer ? 0 : 1, 1, RelativeUnit.Relative),
            GradientStops = lacquer
                ? new GradientStops { new(C("#70805D"), 0), new(C("#333D30"), .06),
                    new(C("#242E24"), .12), new(C("#090D0A"), .52),
                    new(C("#171E18"), .56), new(C("#303F2A"), .92), new(C("#667A54"), 1) }
                : new GradientStops { new(C("#111714"), 0), new(C("#29392D"), .30),
                    new(C("#222B23"), .31), new(C("#1A231C"), .67), new(C("#354738"), .68),
                    new(C("#111714"), 1) },
        };
    }

    private static void ApplyArchivePanelStyles(Styles styles, string scope, Bitmap texture)
    {
        static SolidColorBrush Ink(string hex) => new(Color.Parse(hex));

        void Add(System.Func<Selector, Selector> selector, params Setter[] setters)
        {
            var style = new ScopedSkinStyle(scope, selector);
            foreach (var setter in setters) style.Setters.Add(setter);
            styles.Add(style);
        }

        Add(s => s.OfType<DockPanel>().Class("archiveBay"),
            new Setter(Layoutable.MarginProperty, new Thickness(4, 2, 3, 3)),
            new Setter(Panel.BackgroundProperty, ArchiveRuledPlate(false)));
        Add(s => s.OfType<DockPanel>().Class("layersBay"),
            new Setter(Panel.BackgroundProperty, ArchiveRuledPlate(true)));

        // The strip is a real visual underneath its real panel name. It does
        // not replace the caption or touch the panel controls' hit targets.
        Add(s => s.OfType<Grid>().Class("archivePanelHeader").Descendant().OfType<TextBlock>().Class("workspaceHeader"),
            new Setter(TextBlock.BackgroundProperty, Brushes.Transparent),
            new Setter(TextBlock.ForegroundProperty, Ink("#151E16")),
            new Setter(TextBlock.PaddingProperty, new Thickness(14, 6, 0, 0)),
            new Setter(TextBlock.LetterSpacingProperty, .7d));

        IBrush DarkTexture(double x, double y)
        {
            if (texture == null) return Brushes.Transparent;
            return new ImageBrush(texture)
            {
                SourceRect = new RelativeRect(x, y, .51, .51, RelativeUnit.Relative),
                Stretch = Stretch.UniformToFill, Opacity = .19,
            };
        }
        foreach (var (name, x, y) in new[] { ("HistoryList", .04, .44), ("LayerList", .46, .37),
            ("BrushPaneList", .12, .11) })
        {
            Add(s => s.OfType<ListBox>().Name(name),
                new Setter(TemplatedControl.BackgroundProperty, DarkTexture(x, y)));
            var active = new EditorSkinPaint("#444F3C", "#252D25", "#B7DD82", "#F3FAEC",
                "#9ABA76", Finish: "photocopy");
            Add(s => s.OfType<ListBox>().Name(name).Descendant().OfType<ListBoxItem>().Class(":selected")
                    .Template().OfType<ContentPresenter>(),
                new Setter(ContentPresenter.BackgroundProperty, Gradient(Color.Parse(active.Top),
                    Color.Parse(active.Bottom), active.Highlight, active.Finish)),
                new Setter(ContentPresenter.BorderBrushProperty, Ink(active.Edge)),
                new Setter(ContentPresenter.BorderThicknessProperty, new Thickness(3, 1, 0, 1)));
        }

        Add(s => s.OfType<StackPanel>().Name("LayerControls"),
            new Setter(Panel.BackgroundProperty, ArchiveRuledPlate(true)));
        Add(s => s.OfType<UniformGrid>().Name("PaletteGrid"),
            new Setter(Panel.BackgroundProperty, Ink("#131A14")));

        // Denser staggered rail with narrow chrome plates, no change to the
        // actual tool inventory, accessibility or keyboard bindings.
        Add(s => s.OfType<ListBox>().Name("ToolBox").Descendant().OfType<ListBoxItem>(),
            new Setter(Layoutable.WidthProperty, 34d),
            new Setter(Layoutable.HeightProperty, 27d),
            new Setter(Layoutable.MarginProperty, new Thickness(2, 1)));
        Add(s => s.OfType<ListBox>().Name("ToolBox").Descendant().OfType<ListBoxItem>().NthChild(2, 0),
            new Setter(Layoutable.MarginProperty, new Thickness(2, 5, 2, 0)));
    }
}
