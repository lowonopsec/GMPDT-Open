# Illustration workflow audit

**Scope** · [GMPDT-Open at 606380d](https://github.com/lowonopsec/GMPDT-Open/tree/606380db86eae8a65acea16fd69f1a8091bfd19f), the unified Windows and Linux editor. This review follows an artist from a new drawing through inking, flat colors, lighting, layer revisions, saving and recovery. It covers the regular raster editor. The precision workspace has separate tools and storage. See [the artist guide](user-guide/illustration.md) for the new controls.

## Findings addressed in this candidate

| Priority | Artist-visible problem | Change and regression coverage |
| --- | --- | --- |
| High | A single PNG layer could be hidden or made translucent and saved back over the source as flattened pixels. The tab would then look saved. | The picker and `DocumentIo.Save` now share an editable-layer check. Export remains explicit. `AtomicDocumentSaveTests` checks original bytes, dirty state and native reopen. |
| High | Adding a hidden layer could change how an expanded all-visible bucket treated a thin black boundary. | Determine whether another layer actually contributes before applying same-layer protection. `SelectionOptionsTests` checks the divider, soft paint, references and undo. |
| High | Moving a folder off-canvas could crop hidden paint or masks. A group transform checked paint bounds but could lose mask details. | Folder moves warn before clipping. Group transforms reject a mask that would be cut off. `LayerFoldersParityTests` and `LayerMultiSelectionTests` cover cancellation, disabled masks and history. |
| High | Zooming or panning could throw away a pending edit. Ctrl+Shift+Z could fall through to Undo. | Preserve the draft and refresh its viewport. Route redo through the existing shortcuts. `ArtistWorkspaceTests` covers a pending paste, gradient cancellation and history. |
| High | A short pencil or eraser gesture with no interim move events could lose the release segment. Another pointer could interfere with an active stroke. | Track the initiating pointer and button, finish using the original tool, and apply the release position. `PenPressureTests` exercises routed input. |
| Medium | A clockwise turn followed by its inverse could shift a multi-layer drawing when its width and height had different parity. | Use matching integer pivots in both directions. `LayerMultiSelectionTests` checks the raw pixels and masks. |
| Medium | The undo budget omitted selections. Forty-three distinct 5000 × 5000 one-byte masks alone exceed 1 GiB. | Count distinct selection and layer masks together. `NativeProjectHistoryTests` exercises the budget with a small fixture and shared buffers. |
| Medium | Small strokes on clipping groups could rebuild the full composite. A feathered selection could add full-canvas temporary copies. | Redraw the damaged region for local compositing operations. Use live clipping or touched tiles for selected strokes. `ClippedCompositeRegionTests` checks pixels, allocation and the full-render fallback for effects. Stroke commits still snapshot changed layers. |

## Reconciliation with the earlier ten areas

| Area | Existing Open workflow retained | Work added here |
| --- | --- | --- |
| 1. Inking | Brush Lab pad, pressure curves, live stabilization, tapers, anime brush families and favorites | Recent brushes, independent eraser size, optional post-correction, pen ownership and release fixes |
| 2. Flats | Line art above, reference layer or folder, gaps, expansion, selection | Unpainted-only bucket and enclosed fill on separate transparent ink |
| 3. Canvas | Alt sampling, recent colors, compact chrome and Navigator | Per-tab canvas mirror and quarter turns, quick eraser, transparent brush and floating controls |
| 4. Illustration layers | Color labels, alpha lock, clipping and folders | Opt-in eight-layer template, fast clipped Multiply and Additive layers |
| 5. Finishing | Extract Line Drawing, Change Drawing Color, Bloom, Dream, screentones, radial and speed lines | Line Weight, colored Sticker Outline and Chromatic Edge Light |
| 6. Large projects | Incremental recovery, native history and atomic writes | Selection budgeting, regional redraw, fewer stroke copies, save and recovery warnings |
| 7. Brush workshop | Pressure and flow dynamics, textures, wet pigment pickup, brush packs | Optional tilt and twist, inverted tip, bounded local QR codes using existing preset validation |
| 8. Layer organization | Nested and isolated folders, multi-layer transforms and layered PSD | Search, filtering, sibling drag, group from selection, visibility presets and transform guards |
| 9. Anime color | Skin, eye, hair and accent brushes, editable effects | Flats from hints, shading and harmony swatches, directional Cel Shadow, Hair Highlight and Iris |
| 10. Workspace | Custom shortcuts, floating inspector panels and named layouts | Tool wheel, opt-in two-finger pan and zoom, drawing statistics and navigation fixes |

These are workflow equivalents. The earlier editor's brush list, project format, UI handlers and keyboard map were not copied. Presets stay in Open's library. Visibility variants use GMPDT layer settings in native and OpenRaster files. PSD exchange and the 16-bit workspace retain their existing feature limits.

## Highest-value follow-up work

1. **Widen recovery coverage safely.** The 1536 × 2048 starter uses 25,165,824 layer pixels. That is inside the 48-million project limit and outside the 24-million recovery limit. `RecoveryStore.CopyCommitted` still copies a committed stack on the editor thread before writing deltas. Measure peak memory and time away from drawing, then test a bounded background snapshot against simultaneous edits, crash recovery and disk-full failures. The 16-bit editor still needs its own recovery path.
2. **Test tablet behavior on devices.** Check tilt, twist, inverted tips, accidental contact, two-finger navigation and fast strokes using native Windows, X11/XWayland and Wayland input. Record which signals the driver delivers, pen-to-pixel latency and dropped samples. Synthetic pointer tests establish editor behavior only.
3. **Make size limits visible throughout the editor.** The starter, generated flats and quick shading commands check the expanded pixel limit. Other ways of adding layers can still exceed storage budgets. Show a shared projected cost before large imports and duplications, and include raster masks, ink, undo and archive limits. Preserve access to a delivery export if an editable save is too large.
4. **Extend view and transform precision.** Canvas turns currently use 90° steps. Test free rotation and multi-layer scaling against off-canvas masks, editable objects, selections, guides and pixel-art sampling before exposing them. Preserve one-step undo and round-trip layer identities.
5. **Benchmark the remaining rendering paths.** Compare small pen dabs on plain layers, 8-layer clipping groups, isolated folders and live effects. Track median and 95th-percentile frame times, allocated bytes and undo memory separately. Regional composition avoids some full refreshes. It does not establish end-to-end GPU speed or real tablet latency.
