// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed class AppliedSkin
    {
        public EditorThemePalette Palette;
        public Styles Styles;
        public ResourceDictionary ControlResources;
        public string StyleScope;
        public Bitmap Image;
        public string Texture;
    }

    private static readonly ConditionalWeakTable<Window, AppliedSkin> AppliedSkins = new();
    private Bitmap skinCanvasImage;
    private string skinCanvasTexture;

    internal static void InheritDialogSkin(Window owner, Window dialog)
    {
        ConnectDialogSound(owner, dialog);
        // A default-themed dialog is visually unchanged, but still follows its
        // owner if an install or reset switches layouts while it is open.
        if (!AppliedSkins.TryGetValue(owner, out var applied) || applied.Palette == null) return;
        if (applied.Palette.Skin != null) SetThemeResources(dialog, applied.Palette);
        else
        {
            var inherited = AppliedSkins.GetOrCreateValue(dialog);
            inherited.Palette ??= applied.Palette;
        }
    }

    internal static void ApplyOwnedWindowSkin(Window window)
    {
        // Settings, floating panels and skin editors can explicitly style themselves
        // (including a different preview palette). Do not replace that palette.
        if (window.Owner is Window owner && !AppliedSkins.TryGetValue(window, out _))
            InheritDialogSkin(owner, window);
    }

    private static void SetSkinStyles(Window window, EditorThemePalette palette)
    {
        var applied = AppliedSkins.GetOrCreateValue(window);
        if (ReferenceEquals(applied.Palette, palette)) return;
        var texture = palette.Skin?.Overlay?.SurroundTexture;
        var bitmap = applied.Texture == texture ? applied.Image : texture == null ? null : EditorThemeSkin.DecodeTexture(texture);
        var nextScope = palette.Skin == null ? null : "gmpdtSkin_" + Guid.NewGuid().ToString("N");
        var next = nextScope == null ? null : BuildSkinStyles(palette, nextScope, bitmap);
        StandaloneChromeByPalette.TryGetValue(palette, out var chrome);
        var menuTreatment = chrome == null ? null : palette.Skin?.Geometry?.Menus;
        if (chrome?.PeriodVariant != null || menuTreatment is not ("engraved" or "specimen" or "vascular"))
            menuTreatment = null;
        if (next != null && chrome != null)
        {
            if (chrome.Body != null)
                next.Add(new Style(s => s.Is<Window>().Class(nextScope))
                {
                    Setters = { new Setter(TemplatedControl.FontFamilyProperty, chrome.Body) },
                });
            ThemeSurfaces.AddPackageStyles(next, nextScope, palette, chrome.Surface, chrome.Ornament, chrome.Heading, chrome.Prose);
            if (menuTreatment != null)
            {
                AddMenuPopupRowStyles(next, nextScope, palette, menuTreatment);
                AddStandaloneMenuHeaderStyles(next, nextScope, palette, menuTreatment, chrome.MenuCrest, window);
            }
        }
        ThemeSurfaces.SetResources(window, palette, chrome != null, chrome?.Surface, chrome?.Ornament);
        ThemeSurfaces.SetPeriodResources(window, chrome?.PeriodVariant, chrome?.SceneArt, chrome?.Heading, chrome?.Prose,
            chrome?.GalleryLayout, chrome?.Body, chrome?.WorkspaceLayout);
        if (menuTreatment != null) window.Resources["GmpdtStandaloneMenuTreatment"] = menuTreatment;
        else
        {
            window.Resources.Remove("GmpdtStandaloneMenuTreatment");
            window.Resources["GmpdtMenuRailVisible"] = false;
            foreach (var name in new[] { "Face", "Crest", "Sigil", "Ink", "Seam" })
                window.Resources.Remove("GmpdtMenuRail" + name);
        }
        if (window is MainWindow)
        {
            window.Resources["GmpdtPackageToolbarDecoration"] = chrome?.ToolbarDecoration ?? Brushes.Transparent;
            window.Resources["GmpdtPackageToolbarDecorationVisible"] = chrome?.ToolbarDecoration != null;
        }
        // Avalonia detaches removed style setters via the logical tree. Presenters in
        // existing templates can outlive that pass. Disable the old selectors first,
        // which clears their values even inside templates or an open popup.
        if (applied.StyleScope != null) window.Classes.Remove(applied.StyleScope);
        if (applied.Styles != null) window.Styles.Remove(applied.Styles);
        if (!ReferenceEquals(applied.Image, bitmap)) applied.Image?.Dispose();
        if (applied.Image == null && applied.Palette == null)
            window.Closed += (_, _) => { applied.Image?.Dispose(); applied.Image = null; };
        applied.Image = bitmap;
        applied.Texture = texture;
        EditorSkinPaint BasePaint(string role) => palette.Skin?.Controls?.GetValueOrDefault(role)?.Normal;
        IBrush ChromeFill(string role, EditorThemeRole fallback)
        {
            var paint = BasePaint(role);
            if (paint?.Image == true && bitmap != null) return new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            var top = Parse(paint?.Top, palette[fallback]);
            return Gradient(top, Parse(paint?.Bottom, top), paint?.Highlight, paint?.Finish);
        }
        var toolbarFill = ChromeFill("toolbar", EditorThemeRole.Surface);
        window.Resources["GmpdtSkinToolbar"] = toolbarFill;
        bool inkHandset = BasePaint("toolbar")?.Finish == "hinge";
        window.Resources["GmpdtSkinInkHandset"] = inkHandset;
        bool ghostArchive = BasePaint("toolbar")?.Finish == "photocopy";
        window.Resources["GmpdtSkinStandardToolHeader"] = !inkHandset && !ghostArchive;
        window.Resources["GmpdtSkinArchiveRail"] = ghostArchive;
        window.Resources["GmpdtSkinArchiveArt"] = ghostArchive && bitmap != null
            ? new ImageBrush(bitmap)
            {
                Stretch = Stretch.UniformToFill,
                SourceRect = new RelativeRect(.46, .10, .48, .56, RelativeUnit.Relative),
            } : Brushes.Transparent;
        window.Resources["GmpdtSkinHandsetArt"] = inkHandset && bitmap != null
            ? new ImageBrush(bitmap)
            {
                Stretch = Stretch.UniformToFill,
                SourceRect = new RelativeRect(.015, .02, .28, .88, RelativeUnit.Relative),
            } : toolbarFill;
        // Put the tool labels on a pale backing like the VN reference, while keeping
        // the buttons and top-level action strip lacquered blue.
        window.Resources["GmpdtSkinToolOptions"] = BasePaint("toolbar")?.Finish == "vn-lacquer"
            ? ChromeFill("panel", EditorThemeRole.Surface) : toolbarFill;
        var archiveBed = new SolidColorBrush(palette[EditorThemeRole.Window]);
        IBrush archiveChrome = ghostArchive ? ArchiveRuledPlate(true) : archiveBed;
        window.Resources["GmpdtSkinStatus"] = archiveChrome;
        window.Resources["GmpdtSkinInspector"] = ghostArchive ? ArchiveRuledPlate(false)
            : new SolidColorBrush(palette[EditorThemeRole.Surface]);
        window.Resources["GmpdtSkinBrushPanel"] = ghostArchive ? ArchiveRuledPlate(false)
            : new SolidColorBrush(palette[EditorThemeRole.Surface]);
        window.Resources["GmpdtSkinToolbarEdge"] =
            new SolidColorBrush(Parse(BasePaint("toolbar")?.Edge, palette[EditorThemeRole.Border]));
        var menuFill = ChromeFill("menu", EditorThemeRole.Window);
        window.Resources["GmpdtSkinMenu"] = menuFill;
        window.Resources["GmpdtMainMenuInputBackground"] = menuTreatment != null ? Brushes.Transparent : menuFill;
        window.Resources["GmpdtSkinMenuText"] =
            new SolidColorBrush(Parse(BasePaint("menu")?.Text, palette[EditorThemeRole.Text]));
        // The rail now follows skin panel materials instead of forcing every light skin onto a navy strip.
        window.Resources["GmpdtSkinToolRail"] = ChromeFill("panel", EditorThemeRole.Surface);
        window.Resources["GmpdtSkinToolRailSelection"] = new SolidColorBrush(palette[EditorThemeRole.Selection]);
        if (applied.ControlResources != null)
            window.Resources.MergedDictionaries.Remove(applied.ControlResources);
        applied.ControlResources = palette.Skin == null ? null : BuildSkinControlResources(palette);
        if (applied.ControlResources != null)
        {
            if (menuTreatment != null)
                ApplyMenuPopupShellResources(applied.ControlResources, palette, chrome.MenuFrame, menuTreatment);
            window.Resources.MergedDictionaries.Add(applied.ControlResources);
        }
        applied.Palette = palette;
        applied.Styles = next;
        applied.StyleScope = nextScope;
        if (next != null)
        {
            window.Styles.Add(next);
            window.Classes.Add(nextScope);
        }
    }

    private sealed class ScopedSkinStyle : Style
    {
        internal ScopedSkinStyle(string scope, Func<Selector, Selector> select)
            : base(s => select(s.Is<Window>().Class(scope).Descendant())) { }
    }

    private static Styles BuildSkinStyles(EditorThemePalette palette, string scope, Bitmap bitmap)
    {
        var skin = palette.Skin;
        var styles = new Styles();
        var font = skin?.UiFont switch
        {
            "serif" => new FontFamily("Georgia, Liberation Serif, Noto Serif, Times New Roman, serif"),
            "monospace" => new FontFamily("Consolas, Liberation Mono, DejaVu Sans Mono, monospace"),
            _ => null,
        };
        if (font != null)
        {
            // FontFamily is inherited across the editor chrome. Owned dialogs get
            // their own matching skin scope; switching it off restores the app font.
            styles.Add(new Style(s => s.Is<Window>().Class(scope))
            {
                Setters = { new Setter(TemplatedControl.FontFamilyProperty, font) },
            });
        }
        if (skin?.Controls == null)
        {
            if (skin != null) ApplySkinControlGeometry(styles, scope, palette);
            return styles;
        }
        var radius = new CornerRadius(skin.Radius);
        var border = new Thickness(skin.Border);
        Color Role(EditorThemeRole role) => palette[role];


        void Add(Func<Selector, Selector> select, EditorSkinPaint paint, EditorSkinPaint fallback,
            AvaloniaProperty fill, AvaloniaProperty edge = null, AvaloniaProperty ink = null,
            AvaloniaProperty corners = null, AvaloniaProperty thickness = null, bool transition = false)
        {
            if (paint == null && fallback == null) return;
            var style = new ScopedSkinStyle(scope, select);
            var top = Parse(paint?.Top ?? fallback?.Top, Role(EditorThemeRole.Raised));
            var bottom = Parse(paint?.Bottom ?? paint?.Top ?? fallback?.Bottom ?? fallback?.Top, top);
            var highlight = paint?.Highlight ?? fallback?.Highlight;
            IBrush brush = (paint?.Image ?? fallback?.Image) == true && bitmap != null
                ? new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill }
                : Gradient(top, bottom, highlight, paint?.Finish ?? fallback?.Finish);
            style.Setters.Add(new Setter(fill, brush));
            if (edge != null)
                style.Setters.Add(new Setter(edge, new SolidColorBrush(Parse(paint?.Edge ?? fallback?.Edge, Role(EditorThemeRole.Border)))));
            if (ink != null)
                style.Setters.Add(new Setter(ink, new SolidColorBrush(Parse(paint?.Text ?? fallback?.Text, Role(EditorThemeRole.Text)))));
            if (corners != null) style.Setters.Add(new Setter(corners, radius));
            if (thickness != null) style.Setters.Add(new Setter(thickness, border));
            if (transition && skin.TransitionMs > 0)
                style.Setters.Add(new Setter(Animatable.TransitionsProperty, new Transitions
                {
                    new BrushTransition { Property = fill, Duration = TimeSpan.FromMilliseconds(skin.TransitionMs) },
                }));
            styles.Add(style);
        }

        static Selector State(Selector s, string state) => state == null ? s : s.Class(state);
        if (skin.Controls.TryGetValue("button", out var buttons))
        {
            void ButtonFace(EditorSkinPaint paint, EditorSkinPaint fallback, string state, bool toggle = false)
            {
                Add(s =>
                {
                    var control = toggle ? s.OfType<ToggleButton>().Not(x => x.Class("layerVisibility"))
                                         : s.OfType<Button>().Not(x => x.Class("workspaceAction")).Not(x => x.Name("PrimarySwatch")).Not(x => x.Name("SecondarySwatch"));
                    return State(control.Not(x => x.Class("unskinned")), state)
                        .Template().OfType<ContentPresenter>();
                }, paint, fallback, ContentPresenter.BackgroundProperty, ContentPresenter.BorderBrushProperty,
                    ContentPresenter.ForegroundProperty, ContentPresenter.CornerRadiusProperty,
                    ContentPresenter.BorderThicknessProperty, state == null);
            }

            void PaletteFace(EditorSkinPaint paint, string state)
            {
                if (paint == null) return;
                Selector Header(Selector s) => State(s.OfType<Button>().Class("paletteHeader"), state);
                var face = IconFace(paint, Role(EditorThemeRole.Raised), preferLight: null);
                Add(s => Header(s).Template().OfType<ContentPresenter>(), face, null,
                    ContentPresenter.BackgroundProperty, ContentPresenter.BorderBrushProperty, ContentPresenter.ForegroundProperty);
                styles.Add(new ScopedSkinStyle(scope, s => Header(s).Descendant().OfType<SkinGlyph>())
                {
                    Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(Parse(face.Text, Role(EditorThemeRole.Text)))) },
                });
            }
            ButtonFace(buttons.Normal, null, null); ButtonFace(buttons.Normal, null, null, true);
            ButtonFace(buttons.Hover, buttons.Normal, ":pointerover"); ButtonFace(buttons.Hover, buttons.Normal, ":pointerover", true);
            if (buttons.Checked != null) ButtonFace(buttons.Checked, buttons.Normal, ":checked", true);
            ButtonFace(buttons.Pressed, buttons.Normal, ":pressed"); ButtonFace(buttons.Pressed, buttons.Normal, ":pressed", true);
            if (buttons.Disabled != null)
            {
                ButtonFace(buttons.Disabled, buttons.Normal, ":disabled");
                ButtonFace(buttons.Disabled, buttons.Normal, ":disabled", true);
            }
            if (buttons.Focus != null)
            {
                ButtonFace(buttons.Focus, buttons.Normal, ":focus-visible");
                ButtonFace(buttons.Focus, buttons.Normal, ":focus-visible", true);
            }
            PaletteFace(buttons.Normal, null);
            PaletteFace(buttons.Hover, ":pointerover");
            PaletteFace(buttons.Pressed, ":pressed");
            PaletteFace(buttons.Disabled, ":disabled");
        }
        if (skin.Controls.TryGetValue("toolbar", out var toolbar))
        {
            void Action(EditorSkinPaint paint, string state)
            {
                if (paint == null) return;
                Selector SelectorFor(Selector s) =>
                    State(s.OfType<Button>().Class("workspaceAction").Not(x => x.Class("tabAction")), state);
                var face = IconFace(paint, Role(EditorThemeRole.Surface), preferLight: null);
                Add(s => SelectorFor(s).Template().OfType<ContentPresenter>(), face, null,
                    ContentPresenter.BackgroundProperty, ContentPresenter.BorderBrushProperty, ContentPresenter.ForegroundProperty,
                    ContentPresenter.CornerRadiusProperty, ContentPresenter.BorderThicknessProperty, state == null);
                styles.Add(new ScopedSkinStyle(scope, s => SelectorFor(s).Descendant().OfType<SkinGlyph>())
                {
                    Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(Parse(face.Text, Colors.Black))) },
                });
            }
            Action(toolbar.Normal, null); Action(toolbar.Hover, ":pointerover"); Action(toolbar.Pressed, ":pressed");
            Action(toolbar.Disabled, ":disabled"); Action(toolbar.Focus, ":focus-visible");
            if (toolbar.Normal is { } basePaint)
            {
                var contrasting = IconFace(basePaint, Role(EditorThemeRole.Surface), preferLight: null);
                styles.Add(new ScopedSkinStyle(scope, s => s.OfType<SkinGlyph>().Name("CurrentToolIcon"))
                {
                    Setters =
                    {
                        new Setter(SkinGlyph.InkProperty, new SolidColorBrush(Parse(contrasting.Text, Colors.Black))),
                        new Setter(SkinGlyph.PlateProperty, new SolidColorBrush(Parse(contrasting.Top, Colors.White))),
                    },
                });
            }
        }

        var railStates = skin.Controls.GetValueOrDefault("button") ?? new EditorSkinStates();
        var panelPaint = skin.Controls.GetValueOrDefault("panel")?.Normal;
        var panelBase = Role(EditorThemeRole.Surface);
        var panelTop = Parse(panelPaint?.Top, panelBase);
        var panelBottom = Parse(panelPaint?.Bottom, panelBase);
        var normalEyeBg = Fade(panelTop, panelBottom, .5);
        static Color EyeInk(Color background) => Luminance(background) > .26 ? Color.Parse("#122033") : Colors.White;
        styles.Add(new ScopedSkinStyle(scope, s => s.OfType<SkinGlyph>().Class("layerEyeGlyph"))
        {
            Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(EyeInk(normalEyeBg))) },
        });

        styles.Add(new ScopedSkinStyle(scope, s => s.OfType<ListBox>().Name("LayerList").Descendant().OfType<ListBoxItem>()
            .Class(":selected").Descendant().OfType<SkinGlyph>().Class("layerEyeGlyph"))
        {
            Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(EyeInk(Role(EditorThemeRole.Selection)))) },
        });

        void ToolTile(EditorSkinPaint paint, string state, Color fallback, bool? preferLight = null)
        {
            Selector SelectorFor(Selector s) => State(s.OfType<ListBox>().Name("ToolBox").Descendant().OfType<ListBoxItem>()
                .Not(t => t.OfType<ListBoxItem>().Class("periodTextToolRow")), state);
            var face = IconFace(paint, fallback, preferLight);
            if (state == null)
                Add(SelectorFor, face, null, TemplatedControl.BackgroundProperty, TemplatedControl.BorderBrushProperty,
                    null, TemplatedControl.CornerRadiusProperty, TemplatedControl.BorderThicknessProperty);
            Add(s => SelectorFor(s).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"), face, null,
                ContentPresenter.BackgroundProperty, ContentPresenter.BorderBrushProperty, null,
                ContentPresenter.CornerRadiusProperty, ContentPresenter.BorderThicknessProperty);
            styles.Add(new ScopedSkinStyle(scope, s => SelectorFor(s).Descendant().OfType<SkinGlyph>())
            {
                Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(Parse(face.Text, Colors.Black))) },
            });
        }
        ToolTile(railStates.Normal, null, panelBase);
        ToolTile(railStates.Hover ?? railStates.Normal, ":pointerover", Role(EditorThemeRole.Raised));
        // Derive the persistent tool selection from the accent, rather than merely reusing hover.
        var selection = Role(EditorThemeRole.Selection);
        var accent = Role(EditorThemeRole.Accent);
        var top = Fade(selection, accent, .32);
        var down = Fade(selection, accent, .75);
        ToolTile(new EditorSkinPaint(EditorThemePalette.Hex(top), EditorThemePalette.Hex(down),
            EditorThemePalette.Hex(accent), Highlight: EditorThemePalette.Hex(Fade(top, Colors.White, .28)),
            Finish: railStates.Checked?.Finish ?? railStates.Normal?.Finish), ":selected", selection);
        if (skin.Controls.GetValueOrDefault("toolbar")?.Normal?.Finish == "hinge")
        {
            // Actual three-column handset keypad on the default rail width, with the
            // original tool objects, actions, names, shortcut bindings and wrap panel.
            styles.Add(new ScopedSkinStyle(scope, s => s.OfType<ListBox>().Name("ToolBox"))
            {
                Setters = { new Setter(Layoutable.MaxWidthProperty, 98d),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(3, 4, 3, 4)) },
            });
            Selector Keypad(Selector s) => s.OfType<ListBox>().Name("ToolBox").Descendant().OfType<ListBoxItem>();
            styles.Add(new ScopedSkinStyle(scope, Keypad)
            {
                Setters = { new Setter(Layoutable.WidthProperty, 26d), new Setter(Layoutable.HeightProperty, 27d),
                    new Setter(Layoutable.MarginProperty, new Thickness(2)) },
            });
            styles.Add(new ScopedSkinStyle(scope, s => Keypad(s).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(ContentPresenter.CornerRadiusProperty, new CornerRadius(13)) },
            });
        }

        // Keep command artwork unchanged on palette-only builds. Full skins read their
        // glyphs against the same actual fill used by each interactive menu state.
        Color ForegroundFor(Color top, Color bottom) =>
            Luminance(Fade(top, bottom, .5)) >= .27 ? Color.Parse("#101A28") : Colors.White;
        styles.Add(new ScopedSkinStyle(scope, s => s.OfType<SkinGlyph>().Class("commandGlyph"))
        {
            Setters = { new Setter(SkinGlyph.InkProperty, new SolidColorBrush(ForegroundFor(panelTop, panelBottom))) },
        });

        if (skin.Controls.TryGetValue("menu", out var menu))
        {
            void Menu(EditorSkinPaint paint, string state)
            {
                if (paint == null) return;
                var face = IconFace(paint, Role(EditorThemeRole.Surface), preferLight: null);
                Selector Item(Selector s) => State(s.OfType<MenuItem>(), state);
                Add(Item, face, null, TemplatedControl.BackgroundProperty,
                    TemplatedControl.BorderBrushProperty, TemplatedControl.ForegroundProperty);
                var fg = new SolidColorBrush(Parse(face.Text, Role(EditorThemeRole.Text)));
                styles.Add(new ScopedSkinStyle(scope, s => Item(s).Descendant().OfType<SkinGlyph>().Class("commandGlyph"))
                {
                    Setters = { new Setter(SkinGlyph.InkProperty, fg) },
                });
                var header = new ScopedSkinStyle(scope, s => Item(s).Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter"));
                header.Setters.Add(new Setter(ContentPresenter.ForegroundProperty, fg));
                styles.Add(header);
                var gesture = new ScopedSkinStyle(scope, s => Item(s).Template().OfType<TextBlock>().Name("PART_InputGestureText"));
                gesture.Setters.Add(new Setter(TextBlock.ForegroundProperty, fg));
                styles.Add(gesture);
                Add(s => Item(s).Template().OfType<Border>().Name("PART_LayoutRoot"),
                    face, null, Border.BackgroundProperty, Border.BorderBrushProperty);
            }
            Menu(menu.Normal, null); Menu(menu.Hover, ":pointerover"); Menu(menu.Hover, ":selected");
            Menu(menu.Pressed, ":pressed"); Menu(menu.Disabled, ":disabled"); Menu(menu.Focus, ":focus-visible");
        }

        void SettingsCategory(Color background, string state)
        {
            Selector Row(Selector s) => State(s.OfType<ListBox>().Name("SettingsCategories").Descendant().OfType<ListBoxItem>(), state);
            var blueMenu = skin.Controls.GetValueOrDefault("menu");
            var paint = blueMenu?.Normal?.Finish == "vn-lacquer" ? state switch
            {
                ":selected" => blueMenu.Hover,
                ":pointerover" => blueMenu.Pressed,
                _ => blueMenu.Normal,
            } : null;
            var face = IconFace(paint, background, preferLight: null);
            Add(Row, face, null, TemplatedControl.BackgroundProperty, ink: TemplatedControl.ForegroundProperty);
            Add(s => Row(s).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"), face, null,
                ContentPresenter.BackgroundProperty, edge: paint == null ? null : ContentPresenter.BorderBrushProperty,
                ink: ContentPresenter.ForegroundProperty, corners: paint == null ? null : ContentPresenter.CornerRadiusProperty,
                thickness: paint == null ? null : ContentPresenter.BorderThicknessProperty);
            var ink = new SolidColorBrush(Parse(face.Text, Role(EditorThemeRole.Text)));
            styles.Add(new ScopedSkinStyle(scope, s => Row(s).Descendant().OfType<SkinGlyph>().Class("commandGlyph"))
            {
                Setters = { new Setter(SkinGlyph.InkProperty, ink) },
            });
        }
        SettingsCategory(Role(EditorThemeRole.Surface), null);
        SettingsCategory(Role(EditorThemeRole.Raised), ":pointerover");
        SettingsCategory(Role(EditorThemeRole.Selection), ":selected");

        if (skin.Controls.TryGetValue("tab", out var tab))
        {
            Add(s => s.OfType<Border>().Class("documentTab"), tab.Normal, null, Border.BackgroundProperty,
                Border.BorderBrushProperty, null, Border.CornerRadiusProperty);
            Add(s => s.OfType<Border>().Class("documentTab").Class(":pointerover"), tab.Hover, null,
                Border.BackgroundProperty, Border.BorderBrushProperty);
            Add(s => s.OfType<Border>().Class("documentTab").Class("selected"), tab.Checked, null,
                Border.BackgroundProperty, Border.BorderBrushProperty);
            void TabInk(bool selected)
            {
                var paint = selected ? tab.Checked ?? tab.Normal : tab.Normal;
                if (paint?.Text == null) return;
                styles.Add(new ScopedSkinStyle(scope, s =>
                {
                    var root = s.OfType<Border>().Class("documentTab");
                    if (selected) root = root.Class("selected");
                    return root.Descendant().OfType<TextBlock>();
                }) { Setters = { new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Parse(paint.Text, Role(EditorThemeRole.Text)))) } });
            }
            TabInk(false); TabInk(true);
            Add(s => s.OfType<TabItem>().Template().OfType<Border>().Name("PART_LayoutRoot"), tab.Normal, null,
                Border.BackgroundProperty, Border.BorderBrushProperty);
            Add(s => s.OfType<TabItem>().Class(":selected").Template().OfType<Border>().Name("PART_LayoutRoot"), tab.Checked, null,
                Border.BackgroundProperty, Border.BorderBrushProperty);
        }
        void Thumbs<T>(string role) where T : StyledElement
        {
            if (!skin.Controls.TryGetValue(role, out var states)) return;
            void Thumb(EditorSkinPaint paint, string state)
            {
                Add(s => State(s.OfType<T>().Template().OfType<Thumb>(), state),
                    paint, null, TemplatedControl.BackgroundProperty, TemplatedControl.BorderBrushProperty, null,
                    TemplatedControl.CornerRadiusProperty);
                Add(s => State(s.OfType<T>().Template().OfType<Thumb>(), state).Template().OfType<Border>(),
                    paint, null, Border.BackgroundProperty, Border.BorderBrushProperty, null, Border.CornerRadiusProperty);
                if (typeof(T) == typeof(Slider))
                    Add(s => State(s.OfType<Slider>().Class("workspaceSlider").Template().OfType<Thumb>(), state)
                        .Template().OfType<Avalonia.Controls.Shapes.Ellipse>(),
                        paint, null, Avalonia.Controls.Shapes.Shape.FillProperty);
            }
            Thumb(states.Normal, null); Thumb(states.Hover, ":pointerover"); Thumb(states.Pressed, ":pressed");
            Thumb(states.Disabled, ":disabled");
        }
        Thumbs<Slider>("slider");
        Thumbs<ScrollBar>("scrollbar");

        if (skin.Controls.TryGetValue("panel", out var panel))
        {
            Add(s => s.OfType<TextBlock>().Class("workspaceHeader"), panel.Normal, null, TextBlock.BackgroundProperty,
                null, TextBlock.ForegroundProperty);
            Add(s => s.OfType<Border>().Class("skinPanel"), panel.Normal, null, Border.BackgroundProperty,
                Border.BorderBrushProperty, null, Border.CornerRadiusProperty);
        }
        if (skin.Controls.GetValueOrDefault("toolbar")?.Normal?.Finish == "workstation")
        {
            styles.Add(new ScopedSkinStyle(scope, s => s.OfType<TextBlock>().Class("workspaceHeader"))
            {
                Setters = { new Setter(TextBlock.FontStyleProperty, FontStyle.Italic) },
            });
            styles.Add(new ScopedSkinStyle(scope, s => s.OfType<MenuItem>().Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter"))
            {
                Setters = { new Setter(ContentPresenter.FontStyleProperty, FontStyle.Italic) },
            });
        }
        if (skin.Controls.GetValueOrDefault("toolbar")?.Normal?.Finish == "photocopy")
            ApplyArchivePanelStyles(styles, scope, bitmap);
        ApplySkinControlGeometry(styles, scope, palette);
        return styles;
    }

    private static bool IsLight(Color color) => (color.R * 299 + color.G * 587 + color.B * 114) >= 145000;
    private static Color Fade(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount),
        (byte)(a.B + (b.B - a.B) * amount));

    private static Color Parse(string value, Color fallback) =>
        EditorThemePalette.TryParseColor(value, out var color) ? color : fallback;

    internal static double Luminance(Color c)
    {
        static double Channel(byte value)
        {
            double x = value / 255d;
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }
        return .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
    }

    // Clamp all paint endpoints into a safe zone for the glyph, so glare and bevels do not
    // wash out icons mid-gradient. Text and action icons share the same contrast choice.
    internal static EditorSkinPaint IconFace(EditorSkinPaint paint, Color fallback, bool? preferLight)
    {
        var top = Parse(paint?.Top, fallback);
        var bottom = Parse(paint?.Bottom, top);
        var highlight = Parse(paint?.Highlight, Fade(top, Colors.White, .45));
        bool light = preferLight ?? Luminance(Fade(top, bottom, .5)) >= .27;
        Color Constrain(Color color)
        {
            bool Safe(Color c) => light ? Luminance(c) >= .32 : Luminance(c) <= .16;
            if (Safe(color)) return color;
            var limit = light ? Colors.White : Colors.Black;
            double lo = 0, hi = 1;
            for (int n = 0; n < 10; n++)
            {
                double middle = (lo + hi) / 2;
                if (Safe(Fade(color, limit, middle))) hi = middle; else lo = middle;
            }
            return Fade(color, limit, hi);
        }
        return new EditorSkinPaint(EditorThemePalette.Hex(Constrain(top)), EditorThemePalette.Hex(Constrain(bottom)),
            paint?.Edge, light ? "#101A28" : "#FFFFFF",
            EditorThemePalette.Hex(Constrain(highlight)), Finish: paint?.Finish);
    }

    private static IBrush Gradient(Color top, Color bottom, string highlight, string finish = null)
    {
        if (finish == "flat" || (top == bottom && highlight == null)) return new SolidColorBrush(top);
        var shine = Parse(highlight, Fade(top, Colors.White, .45));
        if (finish == "candy")
            return new RadialGradientBrush
            {
                Center = new RelativePoint(.38, .10, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(.38, .07, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(.87, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(.91, RelativeUnit.Relative),
                GradientStops = new GradientStops { new(shine, 0), new(top, .27), new(bottom, 1) },
            };
        var stops = new GradientStops { new(top, 0) };
        void Stop(Color value, double at) => stops.Add(new GradientStop(value, at));
        switch (finish)
        {
            case "photocopy":
                Stop(shine, .045); Stop(top, .065); Stop(top, .19);
                Stop(Fade(top, bottom, .45), .20); Stop(bottom, .23); Stop(bottom, .86);
                Stop(Fade(bottom, top, .28), .87); Stop(top, .94); Stop(bottom, .96);
                break;
            case "workstation":
                Stop(shine, .055); Stop(top, .12); Stop(bottom, .13);
                Stop(bottom, .87); Stop(Fade(bottom, Colors.Black, .08), .92);
                break;
            case "hinge":
                Stop(shine, .08); Stop(top, .18); Stop(Fade(top, bottom, .34), .46);
                Stop(Fade(top, bottom, .62), .49); Stop(Fade(top, bottom, .49), .53);
                Stop(bottom, .91); Stop(Fade(bottom, top, .37), .96);
                break;
            case "vn-lacquer":
                Stop(shine, .045); Stop(top, .10); Stop(top, .34);
                Stop(Fade(top, bottom, .64), .46); Stop(bottom, .94);
                Stop(Fade(bottom, top, .45), .975);
                break;
            case "keycap":
                Stop(shine, .12); Stop(Fade(top, bottom, .28), .55);
                Stop(bottom, .80); Stop(Fade(bottom, top, .45), .96);
                break;
            case "bevel":
                Stop(shine, .055); Stop(top, .16); Stop(top, .52); Stop(bottom, .94);
                break;
            case "pearl":
                Stop(shine, .13); Stop(Fade(top, bottom, .38), .61);
                Stop(bottom, .87); Stop(Fade(bottom, shine, .35), .96);
                break;
            case "glass":
                Stop(shine, .12); Stop(Fade(shine, top, .72), .35);
                Stop(bottom, .60); Stop(Fade(bottom, top, .64), .95);
                break;
            case "metal":
                Stop(shine, .16); Stop(Fade(top, bottom, .80), .43);
                Stop(Fade(top, bottom, .97), .46); Stop(top, .74);
                break;
            case "facet":
                Stop(shine, .22); Stop(top, .32); Stop(top, .62);
                Stop(Fade(top, bottom, .63), .63); Stop(shine, .83);
                break;
            case "leather":
                Stop(Fade(top, shine, .60), .07); Stop(top, .18);
                Stop(Fade(top, bottom, .6), .79); Stop(Fade(bottom, Colors.Black, .26), .97);
                break;
            default:
                if (highlight != null)
                {
                    Stop(shine, .07); Stop(top, .46); Stop(Fade(top, bottom, .75), .48);
                }
                break;
        }
        Stop(bottom, 1);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(finish == "facet" ? 1 : 0, 1, RelativeUnit.Relative),
            GradientStops = stops,
        };
    }

    private void ApplySkinOverlays(EditorThemeSkin skin)
    {
        if (view == null) return;
        var overlay = skin?.Overlay;
        if (!string.Equals(skinCanvasTexture, overlay?.SurroundTexture, StringComparison.Ordinal))
        {
            var next = overlay?.SurroundTexture == null ? null : EditorThemeSkin.DecodeTexture(overlay.SurroundTexture);
            skinCanvasImage?.Dispose();
            skinCanvasImage = next;
            skinCanvasTexture = overlay?.SurroundTexture;
        }
        view.SetSkinOverlays(
            skinCanvasImage == null ? null : new ImageBrush(skinCanvasImage)
            {
                Stretch = Stretch.UniformToFill,
                Opacity = overlay.SurroundOpacity,
            },
            EditorThemePalette.TryParseColor(overlay?.Selection, out var selection) ? selection : null);
        SetSkinGuideColor(EditorThemePalette.TryParseColor(overlay?.Guide, out var guide) ? guide : null);
    }

    private void InitializeSkinKeyboard()
    {
        if (this.FindControl<StackPanel>("ActionStrip") is not { } strip) return;
        strip.AddHandler(KeyDownEvent, (_, e) =>
        {
            var mode = CurrentEditorTheme.Skin?.TabNavigation;
            if (mode is not ("cycle" or "contained") || e.KeyModifiers != KeyModifiers.None ||
                e.Source is not Button active || !strip.Children.Contains(active) ||
                e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
            var buttons = strip.Children.OfType<Button>().Where(b => b.IsEffectivelyEnabled && b.IsEffectivelyVisible && b.Focusable).ToArray();
            var index = Array.IndexOf(buttons, active);
            if (index < 0) return;
            var target = e.Key switch
            {
                Key.Home => 0, Key.End => buttons.Length - 1,
                Key.Left => index - 1, _ => index + 1,
            };
            if (mode == "cycle") target = (target + buttons.Length) % buttons.Length;
            if (target >= 0 && target < buttons.Length)
                buttons[target].Focus(NavigationMethod.Directional);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
