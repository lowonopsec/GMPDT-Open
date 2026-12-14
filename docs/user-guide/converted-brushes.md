# Bring bitmap brushes from other apps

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
GMPDT can also import [GIMP GBR brushes](brushes-and-inking.md#import-gimp-gbr-brushes),
[Procreate brush tips with embedded shapes](brushes-and-inking.md#import-procreate-brushes-and-sets),
[Clip Studio Paint SUT tips](brushes-and-inking.md#import-clip-studio-paint-brush-tips),
and [sampled Photoshop ABR tips](brushes-and-inking.md#import-photoshop-abr-tips)
directly from the brush panel's normal **Import** button. The converter does not support
ibisPaint. This path imports brushes into GMPDT, not the reverse.

Import works locally, without sending your brushes to a service. PNGs must
be regular files in the same folder as the JSON. Import up to 64 brushes
at once; break larger exports into smaller batches if they exceed limits.