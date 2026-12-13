# GMPDT editor reference

This page covers the current unified Windows and Linux editor. Start with the
[illustrated user guide](user-guide/README.md) if you want steps and screenshots,
or [install a build with .NET included](../README.md#downloads). The old
[WinForms reference](REFERENCE.md) describes a different build.

| What you want to do | Where to start |
| --- | --- |
| Paint, ink, adjust pressure, or make a brush | [Brushes and inking](user-guide/brushes-and-inking.md), [Brush Lab](BRUSH-LAB.md), [Photoshop ABR sampled tips](user-guide/brushes-and-inking.md#import-photoshop-abr-tips) |
| Organize a layered illustration or paint a mask | [Layers, selections, and effects](user-guide/layers-and-effects.md), [editable raster masks](ILLUSTRATION-WORKFLOWS.md#layer-masks-and-exchange), [1-bit and 8-bit ink layers](MONOCHROME-INK.md) |
| Find glitch, dithering, Denpa, or photo effects | [Find and compare effects](user-guide/layers-and-effects.md#find-and-compare-effects), [effect recipes](user-guide/layers-and-effects.md#reuse-a-nondestructive-effect-recipe) |
| Draw in perspective or along a curve | [Drawing guides and vanishing points](ILLUSTRATION-WORKFLOWS.md#inking-and-flat-colors), [Bézier snap and projected axes](user-guide/brushes-and-inking.md#draw-along-curves-and-projected-axes) |
| Letter a comic, make a loop, or prepare print art | [Text and lettering](user-guide/text-and-lettering.md), [animation, comics, and print](user-guide/animation-comics-print.md) |
| Retouch a photo or prepare accurate color | [White balance, sampled healing, and JPEG metadata](user-guide/photo-retouch.md), [16-bit workspace](HIGH-BIT-DEPTH.md), [CMYK soft proof and export](PRINT-PROFILES.md) |
| Exchange or add image formats | [Layered Photoshop PSD](LAYERED-PSD.md), [codec packs](CODEC-PACKS.md) |
| Change the workspace or troubleshoot tablet input | [Workspaces, shortcuts, and input troubleshooting](user-guide/workspace-and-automation.md), [graphics diagnostics](UI-RENDERER.md) |

## File formats and limits

- **Painting:** Save an editable master as **OpenRaster (.ora)**. Raster layer
  masks stay editable in GMPDT. Use PNG, JPEG, or WebP for a rendered copy.
  GMPDT remembers up to eight levels of [organizational folders](user-guide/layers-and-effects.md#nested-folders)
  in its own ORA metadata. Other editors see a flat layer stack. Folders do
  not add a separate blend, opacity, or visibility control.
- **PSD interchange:** Supported layered **8-bit RGB PSDs** can be opened and
  exported, with raster masks and single-level pass-through groups. Keep the
  original PSD if it uses unsupported features such as nested groups or smart
  objects. The [PSD guide](LAYERED-PSD.md) separately explains the restricted
  16-bit import path. Do not assume SVG/PDF document interchange.
- **Animation:** Save layers, frames, and timing in **.gmpanim**. The timeline
  caps at **240 frames and 4096 px per side**, with a total pixel limit that
  can be reached sooner. Render to GIF or APNG, or use optional FFmpeg for
  MP4/WebM. Attaching audio to a video export does not create editable audio tracks.
- **Comics and print:** Use **.gmpcomic** for editable ordered pages or a cover
  spread. Comic print PNG can write DPI metadata and crop to bleed, trim, or
  safe area. Changing DPI alone does not add pixels. Monochrome ink layers
  are not a full-document 1-bit print mode. The optional Little CMS path can
  soft-proof or export a flattened CMYK PSD with an embedded output profile;
  the regular editing canvas remains sRGB, and CMYK TIFF is unprofiled.
- **Brushes and tablets:** ABR import covers sampled tip shapes, not Photoshop's
  brush engine. Pen pressure requires the platform backend to deliver pressure
  events; it is not guaranteed on every tablet or native Wayland setup.
- **Photo editing:** White Balance and Clone Stamp's sampled Heal work on
  rendered images. JPEG can optionally carry camera make, model, and lens
  model on an exported copy; it does not preserve the full EXIF block. Keep
  the source photo for original metadata.

## Optional developer tools

[Build and packaging](AVALONIA-PACKAGING.md) · [Plugin SDK](PAINTCLONE-PLUGIN-SDK.md) · [Local MCP automation](MCP.md)
