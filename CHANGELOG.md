# Changelog

## 2.6.0

- Install standalone theme packs with opt-in workspace layouts, custom menus, fonts, images, and interface sounds. The default layout and existing themes are unchanged. Botanical Nocturne is not bundled.
- Reduce stalls when undoing, redoing, and finishing brush strokes on large documents. Layer lists and Gaussian Blur also do less work.
- Save layer visibility presets for expression or lighting variants and export selected looks as PNGs in a ZIP. Copy and reuse editable effect stacks.
- Keep individual frame durations when editing effect animations, use less temporary memory when exporting APNG and animated GIF, and drag comic panel borders directly in the preview.
- Find tools and commands from the keyboard, share workspace layouts and shortcuts, and reuse custom palettes. Optional interface clicks are off by default.
- Protect original files when saving layered edits and honor JPEG orientation metadata.

## 2.5.0

- Start an illustration on an eight-layer canvas, with comic finishes, shading swatches, and offline brush sharing.
- Build editable flats beneath line art using Fill Enclosed or multiple color hints. Control gap closing separately from expanding color under soft ink edges, and protect existing paint.
- Keep pen strokes and pending edits intact while switching tools or navigating. Save editable artwork more safely and organize layers with grouping, reordering, and visibility presets.
- Bucket fills, clipped brush strokes, and large-canvas compositing do less redraw work. Selection masks now count toward the undo memory budget.

## 2.4.0

- Add full skins with distinctive controls, textures, popup styling, and consistent fonts, separate from color-only presets.
- Add a brush-size slider with precise entry and a size preview. Soft Airbrush builds color while you paint over the same area.
- The Brushes drawer now has a floating edge tab. Scrolling layer blend modes commits the final choice as one undo step.
- Ghost Archive is available as an [optional theme download](extras/themes/), not a built-in skin.
- GIF export preserves more subtle colors, reducing banding on animation and timelapses.
- Linux downloads include optional application-menu registration. Release checks enforce updater-compatible archives and complete downloads.

## 2.3.0

- Generate a Line Boil loop from the active canvas or a timeline frame.
- Shift-click an effect to apply its defaults while keeping the menu open. Compact menu and toolbar is available in Settings.
- Local MCP expands to 66 tools, with rotation, multi-stop gradient drafts, Brush Lab controls, comics, and animation.
- MCP can export MP4/WebM with local FFmpeg and animate plug-ins already approved and enabled in the editor.
- The user guide explains brush import fidelity and recovery without overwriting the original.

## 2.1.3

- Improve fit-to-window zoom and brush responsiveness on very large canvases with a reduced-resolution render cache. Smaller views keep the existing rendering path.

## 2.1.2

- Linux image save and export dialogs start in the configured Pictures folder.
- Layer thumbnails fit the canvas aspect ratio, and Layer Properties previews visibility as you toggle it.
- JPEG export lets you choose the compression quality.

## 2.1.1

- Type a letter in the font picker to jump to a family without switching tools.
- On the regular raster canvas, Alt-click samples color with Paintbrush or Pencil, and Alt-right-drag adjusts Paintbrush diameter without painting.
- Codec pack install and migration dialogs can be resized. Long format lists scroll without hiding the OK and Cancel buttons or the executable-code warning.
- Windows Setup registers built-in image and GMPDT project formats in **Open with**. The optional Default Apps step leaves the choice to Windows and never overwrites existing defaults.
- Manage Plugins only applies approval changes you made. A package whose files changed after review needs fresh approval.

## 2.1.0 \u2014 Editor polish integration

- Brush pane search is now the single brush-finding workflow across all collections (name, collection, custom group, usage notes), with favorites beside it; the duplicate modal brush finder was removed.
- Animated GIF/APNG files opened in the editor can no longer be saved over: the flattened first frame must be saved/exported to a different file, so remaining animation frames are never destroyed.
- Selection feathering and handles, incremental canvas refresh, editable workspace layouts (including per-panel inspector visibility), and fresher recovery copies.
- Updater now recognizes installs from the first 2.0.0 manual archives (four-line BUILD-INFO) so they can update normally; newly staged packages remain strict.

## 2.0.0 \u2014 Modular codec architecture

- Optional codecs are no longer compiled into GMPDT. Legacy and Modern formats ship as installable codec packages (.gmpdtcodecs ZIPs with real implementations) built against the new Gmpdt.CodecSdk; third-party developers can add entirely new formats without rebuilding GMPDT. See docs/CODEC-SDK.md.
- Codec code runs out-of-process in GMPDT.CodecWorker over a versioned IPC protocol (docs/CODEC-IPC.md): Windows builds run workers under a Job Object with a low-integrity token; crashes and hangs are contained. This is process isolation with resource limits, not a complete sandbox (network/read access limits are documented in CODEC-IPC.md).
- Packages are validated (archive safety, SHA-256 manifest hashes, descriptor cross-checks), installed atomically, updatable (newer versions only) and removable. Manifest-only packs from 1.x are detected and can be migrated to their modular replacements from Settings > Plugins > Image Codec Packs.
- Breaking change: schemaVersion 1 codec manifests are no longer accepted; install the 2.0.0 Legacy/Modern packages instead.


## Unified Windows and Linux release — 2026-12-08

[Release and downloads](https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-9b40302)

- One Avalonia editor for Windows x64 and Linux x64, packaged with the local MCP bridge, source, and checksums.
- Restored the familiar tool rail, effect icons, editable drafts, Studio workflows, and support for all 53 MCP commands.
- Preserved the original Windows version under `legacy-winforms`. The portable unified builds omit standard TIFF import and Save As; standalone CMYK TIFF export remains available.

## Original Windows launch — 2026-12-06

- Removed the embedded Help art and replaced fifteen built-in palettes with newly selected colors. Added notices for five retained MIT-licensed palettes.
- Windows releases use the installed .NET 10 Desktop Runtime and include single-file editor and MCP executables.
- Default Windows builds now use built-in Windows image codecs. The extended codec option remains available for private development. The publication audit records unresolved source and historical release rights.
- Added component licenses, contributor documentation, MCP setup and schema reference.
- Added Windows automation smoke tests and source-matched release packaging.

## Recent development builds

- New Image preserves entered dimensions when Windows rejects a canvas allocation.
- Large-canvas preview draws at viewport resolution and retries if a bitmap is temporarily locked.
- Normal raster edits update the affected compositing region and large undo history is bounded.
- Ctrl+V routes clipboard text to live text inputs. Denpa includes generators that work on transparent layers.

See [build releases](https://github.com/lowonopsec/GMPDT-Open/releases) for commit-specific history.
