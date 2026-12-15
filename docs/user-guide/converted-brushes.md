# Bring bitmap brushes from other apps

## Try direct import first

Use **Import** in the **Brushes** pane for supported original files. You
don't need Python or a converter for these:

| Source | File to select | What GMPDT can use |
| --- | --- | --- |
| GIMP | [`.gbr`](brushes-and-inking.md#import-gimp-gbr-brushes) | GBR v2 raster tips |
| Procreate | [`.brush` or `.brushset`](brushes-and-inking.md#import-procreate-brushes-and-sets) | Embedded shapes and compatible basic settings |
| Clip Studio Paint | [`.sut`](brushes-and-inking.md#import-clip-studio-paint-brush-tips) | A supported embedded raster tip |
| Photoshop | [`.abr`](brushes-and-inking.md#import-photoshop-abr-tips) | Sampled tip masks and some names and spacing |

If a brush is skipped, check for a reason in the import preview when one is
shown. A Procreate brush that only refers to a built-in shape, for example,
doesn't include the shape for GMPDT to read. If the brush imports but looks
different, compare a straight stroke and a turn at the same size and opacity
in both apps before tuning the copy under **Custom → Edit**. A matching
stamp doesn't imply matching pressure, grain, or dual-tip behavior.

## Import an already converted brush

GMPDT can read the intermediate JSON and PNGs produced by
[VarunVF's brush_converter](https://github.com/VarunVF/brush_converter).
It is a separate tool; GMPDT does not bundle or run it.

1. In brush_converter, choose the brush's source app and use **Load As JSON**.
   Keep the generated PNGs next to the JSON. Some source brushes may not
   export a bitmap; check the converter's own format table for limitations.
2. In GMPDT's brush panel, open the **Brush library actions** menu and choose
   **Supported brush formats… → Import converted JSON…**. Pick the exported JSON.
3. Look in **Custom**. The first imported brush is selected; use **Edit** to
   tune it if the result feels different from the source.

Bitmap tips and basic size, opacity, and pressure settings transfer.
Advanced effects, spacing, and rotation may not match the source engine.
This path doesn't support ibisPaint and imports into GMPDT, not the reverse.

Import works locally, without sending your brushes to a service. PNGs must
be regular files in the same folder as the JSON. Import up to 64 brushes
at once; break larger exports into smaller batches if they exceed limits.
