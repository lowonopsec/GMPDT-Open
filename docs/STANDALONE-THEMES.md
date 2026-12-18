# Standalone theme packages (v3)

Keep standalone themes separate from the GMPDT application package. Existing palette and skin JSON files remain supported. In a build with v3 support, use **Settings → User Interface → Install Standalone Theme…**, choose a `.gmpdt-theme` file, then use **Theme Options…** to switch variants or adjust the theme. Applying a normal palette or full skin leaves the package inactive. The Options dialog can remove the installed copy; it never deletes the source download.

## Package format

A `.gmpdt-theme` is an ordinary, non-ZIP64 ZIP with `manifest.json` and a flat `assets/` namespace. Put only referenced runtime assets and indexed license notices in the ZIP. The app never extracts archive paths and does not evaluate scripts, XAML, SVG, URLs, or custom control code from a manifest. Keep editable vectors outside the runtime ZIP; export bounded PNGs for use by the editor.

- `version`: `3`; `id`: stable lowercase package ID; `name`: user-visible label; `defaultVariant`: key from `variants`.
- `assets`: map of asset ID to a case-sensitive flat path such as `assets/edge.png`. Runtime assets are PNG, TTF/OTF or WAV; `.txt` can hold license notices.
- `variants`: named entries, each with a complete v2 skin/palette under `theme`. Optional `name` overrides the display label. Optional `chrome` provides `surface`, `ornament`, `headingFont`, `bodyFont`, `proseFont` asset IDs, and PNG `menuFrame` / `menuCrest` art slots. Leave attributes out to use safe inherited brush or font fallbacks.
- Optional `chrome.controls`: `sliderThumb` (`default`/`pointed`), `buttons` (`default`/`text`), `tabs` (`default`/`underline`), `checkMarks` (`default`/`geometric`), `menus` (`default`/`ruled`/`engraved`/`specimen`/`vascular`). These select editor-owned styles; native focus, keyboard navigation, native slider input, and control automation stay in place.
- Optional `settings` provides defaults for `decoration` (0–1), `reducedMotion`, `audioEnabled`, and `audioVolume` (0–1). Local settings stay separate per package ID. Reduced motion turns off v2 skin transitions for that variant.
- Optional `audio` maps `navigation`, `confirmation`, `cancellation`, `dialogTransition`, and `error` to objects with `asset` and `cooldownMs`. Use one short, mono, 44.1 kHz, 16-bit PCM WAV per sound, maximum one second. Up to five audio assets total are shared across variants. No asset is required. An unmapped event retains stock behavior. Global interface sounds always take precedence. No automatic sound is routed from painting, scrolling, or live slider dragging.

Packages have hard archive, entry, image-dimension, decoded-pixel and font-table bounds. Images are shared across the attached windows rather than decoded by each view. Install only assets you may redistribute, and record their origin and license in the editable source. Theme styling does not change document pixels, color swatches, or brush sample composition.

See [the test protocol](STANDALONE-THEME-VALIDATION.md) for desktop and regression checks.

### Menu art

The three newer menu treatments are independently selectable by any package. `engraved` is pale etched stock, `specimen` is dark ruled glass, and `vascular` is an asymmetric high-contrast organic rail. `menuFrame` is a transparent portrait PNG: confine ornament to its outer edges and leave the list's center readable. `menuCrest` is a wide transparent PNG for the right of the editor menu bar. Neither asset participates in input or canvas rendering. The package decoration option can hide the art while preserving native command states and contrast.

### Optional period scene layout

Set `chrome.layout` to `"period-scene"` to opt a variant into the editor-owned
period workspace, Effects menu/library, CONFIG, save confirmation, and local
artwork browser. Leave it out for the usual desktop layout. This is a layout
preset, not a fixed 800 × 600 application size: live controls remain usable
and scrollable in smaller windows.

`chrome.scenes` may map any of these keys to indexed PNGs: `workspace`,
`settings`, `effects`, `dialog`, `gallery`, and `title`. CONFIG additionally
recognizes optional transparent `settings-title`, `settings-apply` and
`settings-exit` sprites. Keep action artwork transparent and don't include
labels or alternate commands in the decorative plates. Real controls own the
focus, accessibility labels, hit areas and input. A missing role uses the
normal background or readable text. At 0% decoration, the layout remains
active without the PNGs. Paint only in the chrome; document artwork continues
to use its original pixels and colors.

Scene art is bounded by the same asset, dimension, and aggregate pixel limits
as the rest of a package. The parser rejects unknown scene keys, asset kinds
other than PNG, missing references, and use of scene art without the layout.
No new execution capability is granted to a theme.

Set optional `chrome.galleryLayout` to `pearl`, `index` or `contact-sheet` to select the artwork browser treatment, independent of the variant name.


### Custom workspace rails

A period-scene variant can also supply an optional `chrome.workspaceLayout`
object. Here is a `chrome` fragment (add an indexed `workspace-art` PNG to
`assets`, or omit `scenes` to use the theme colors alone):

```json
{
  "layout": "period-scene",
  "scenes": { "workspace": "workspace-art" },
  "workspaceLayout": {
    "leftWidth": 128,
    "rightWidth": 156,
    "gap": 12,
    "padding": 16,
    "left": ["tools", "brushes"],
    "right": ["layers", "history", "colors"],
    "brushControls": "under-canvas",
    "navigation": "under-canvas",
    "colorPicker": "hue-strip"
  }
}
```

All fields except `colorPicker` are required when the object is present:

- Widths, gaps, and padding are integer logical pixels, not physical pixels
  or fixed window dimensions. `leftWidth` is 96–320, `rightWidth` 112–360,
  `gap` 0–32, and `padding` 0–48. Widths plus two gaps and twice the padding
  may not exceed 680.
- `left` orders Tools and Brushes; `right` orders Layers, History, and Colors.
  Each role must appear exactly once on its assigned rail. The ordered native
  controls remain live; a package cannot replace their actions or bindings.
- `brushControls` is `top` or `under-canvas`. `navigation` is `status-bar`
  or `under-canvas`. Only the workspace opts into these positions; project
  content, editing behavior, and the user's normal workspace are unaffected.
- Optional `colorPicker` selects `ring` (the ordinary hue ring) or `hue-strip`
  (a rectangular saturation/value field with a vertical hue strip). Omit it
  or use `null` to keep the ring. Both styles edit the same color state.

Treat the artwork as a backplate, not a screenshot: never paint the canvas,
labels, controls, or hit targets into the image. The viewport and editing
panels still come from the editor, and the package remains usable at zero
decoration. Switching to a package variant without `workspaceLayout` restores
that variant's original workspace. Deactivating the package restores the
ordinary layout and leaves other themes unchanged.
