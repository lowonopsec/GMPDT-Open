# Advanced themes

A palette changes the editor’s colors. A **skin** can also change control
shapes, lighting, borders, and how a button responds to a press. Neither
changes the colors in your document.

## Try a look without committing to it

1. Open **Settings → User Interface → Customize / Import / Export Theme…**.
2. Pick from **Full skin**. The **Color palette theme** picker is separate and returns to standard controls. Try **Luna** for a warm workspace and gold
   hover feedback, **Aqua** for rounded blue controls, or **Aero** for cool
   glassy surfaces. **Web Gloss**, **Y2K Chrome**, **Crystal**, and
   **Skeuomorphic** offer other starting points. **SGI Indigo Magic** has
   square slate-teal bevels, **Technozen** pairs pearl keycaps with a pixel coastal town,
   **Kawaii Web** uses lavender gingham and pixel hearts, **Heisei Retro** uses pink glass and glossy hearts,
   **Strawberry Pillow** uses butter-yellow panels and strawberry stationery,
   **Ink Rhythm** pairs brushed-silver keys with sumi-inspired ink on paper, and
   **Summer Save** pairs blue visual-novel controls with a cloud-and-scrollwork backdrop.
   **Ghost Archive** is an [optional download](../extras/themes/), not a built-in
   skin. It adds a Yabujin-inspired collage and cut-paper panels without
   changing document colors or pixels.
3. Check the difference between an idle button, a hovered button, and a
   pressed one. Use **Tab** to check keyboard focus, too. Choose **Cancel**
   to restore the previous look, or **Apply** to keep it across launches.

To save a variation, use **Export…** and give it a new `.json` name.
**Import…** loads a preview; it doesn't overwrite the file you import.
**Reset to Black** previews the original appearance. Click **Apply** to
make that reset permanent.

**Compact menu and toolbar** is a separate spacing preference. You don't
need to rearrange your panels or change your keyboard shortcuts to use a skin.

## Make a skin

In the theme preview, select a preset and open **Advanced Skin…**.

1. Adjust **Corner radius**, **Border width**, **Fade (ms)**, or **Toolbar
   arrows**. **Interface font** applies one family across the editor,
   menus and dialogs. It does not alter text on the canvas. These changes take
   effect when you preview or use the skin.
2. Open **Edit Control Colors…** to pick a control and state, set the
   gradient endpoints, edit the outline or label, add a gloss highlight, or choose a surface finish.
   You can also edit the JSON directly. The text box contains only the
   `skin` object, not the whole theme file. Click **Preview skin** to test
   the sample buttons in that dialog.
3. Choose **Use Skin** to see the result in the main window, then **Apply**
   in the theme preview to save. **Use Colors Only** drops the skin but
   keeps your palette.

To try a small *complete* theme from scratch, save this as `lagoon.json`
and use **Import…** in the theme preview:

```json
{
  "version": 2,
  "colors": {
    "window": "#172A34", "surface": "#203B48", "raised": "#325364",
    "canvas": "#13242D", "border": "#527382", "text": "#EEFAFF",
    "muted": "#BDD7DF", "accent": "#88F2D6", "selection": "#315C6A"
  },
  "skin": {
    "radius": 8,
    "border": 1,
    "transitionMs": 90,
    "tabNavigation": "default",
    "controls": {
      "button": {
        "normal": {
          "top": "#407689", "bottom": "#234453", "highlight": "#78A7B2",
          "edge": "#648999", "text": "#FFFFFF"
        },
        "hover": { "top": "#376E72", "bottom": "#21575E", "edge": "#88F2D6" },
        "pressed": { "top": "#122D37", "bottom": "#305464" },
        "focus": { "edge": "#FDE99F" }
      }
    },
    "overlay": { "selection": "#8FFCE2", "guide": "#FFCC84" }
  }
}
```

The pressed state reverses the light and dark edges so the surface appears
to sink. A contrasting focus edge helps keyboard users find the next action.

### File reference

- **Version 1** is the original color-only format (maximum 64 KiB). It
  needs `colors` but no `skin`. Use it for older builds that only support
  palettes. **Version 2** needs both objects and fits in 512 KiB including
  any embedded texture.
- **Colors** are opaque `#RRGGBB` strings. The example names all nine
  palette roles. Missing palette colors come from Black, not the theme you
  happened to be using when you imported the file.
- **Metrics** are optional. Corner `radius` runs from 0 to 20 (default 4);
  `border` from 0 to 3 (default 1). `transitionMs` is an integer from
  0 to 250; use 0 for immediate feedback.
- **Control families** under `controls` are `button`, `toolbar`, `menu`,
  `tab`, `slider`, `scrollbar`, and `panel`. A family can specify
  `normal`, `hover`, `pressed`, `checked`, `disabled`, and `focus`.
  Each state can set `top` and `bottom` for the gradient, `highlight` for
  the shine, `edge` for the outline, and `text` for the label.
  Optional `finish` values: `flat`, `bevel`, `pearl`, `glass`, `candy`, `metal`,
  `facet`, `leather`, `workstation`, `keycap`, `hinge`, and `vn-lacquer`.
  Only meaningful states are visible: a panel isn't a checkable button.
- **Interface font** is optional: `uiFont` may be `"default"`, `"serif"`,
  or `"monospace"`. Skin files cannot load external fonts.
- **Overlay** uses `selection` and `guide` for editing cues. These are not
  the same as the palette’s `selection` color for selected interface items.
- **Keyboard**: leave `tabNavigation` at `"default"` for ordinary navigation.
  With `"cycle"` or `"contained"`, focus a button in the top action strip
  (New, Open, Save, etc.). Use **Left** and **Right** to move between
  enabled buttons, or **Home** and **End** to jump to the first and last.
  **Arrows wrap** cycles at the ends; **Arrows stop at ends** keeps focus
  on the first or last button. **Tab** and **Shift+Tab**
  still work normally. These settings do not rebind editor commands.

The tool rail follows the skin's panel and button materials. Toolbar and tool
glyphs keep their original shapes, but the editor adapts their color and
button highlights for readable contrast.

### Add an image to the canvas surround or a control

In **Advanced Skin…**, choose **Set canvas texture…** and select a PNG you
have permission to share. Each side must be at most 512 pixels and the PNG
file must be no larger than 256 KiB. If you previously chose a solid color
around the canvas, right-click that area and choose **Theme Default** to
see the texture.

To use that same PNG instead of a gradient on one control state, add
`"image": true` inside it. For example, set the button’s hover state to
`"hover": { "image": true, "text": "#152534", "edge": "#087376" }`.
Pick an image with enough contrast for the label. Set `surroundOpacity`
to 0 if you want it only on the controls.

When writing a theme by hand instead of using the picker, set
`skin.overlay.surroundTexture` to the **base64 text of the PNG itself**,
not its filename, a URL, or a `data:image/png;base64,` prefix. Set
`surroundOpacity` to a number between 0 and 1; the default is 0.12.

To get a single line of base64, use one of these commands in the directory
containing your PNG:

- Linux: `base64 -w 0 texture.png`
- Windows PowerShell: `[Convert]::ToBase64String([IO.File]::ReadAllBytes((Resolve-Path .\texture.png).Path))`

The image travels inside the JSON. If you share the file, you share that
image too. The surround isn't a document layer or part of the exported art.

### If a file won't load

Check the version, field spelling, numeric ranges, and PNG dimensions.
Use each field just once. Version 2 is data only: don't include scripts,
XAML, external asset links, or command bindings. If the saved theme cannot
be loaded at startup, the editor falls back to Black.

[Back to the user guide](user-guide/README.md#change-app-settings)
