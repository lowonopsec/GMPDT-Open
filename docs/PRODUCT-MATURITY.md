# Creative workflow and platform assessment

Baseline: GMPDT-Open `857c929e7f7968026932751cb560a4a5cb2823be` (Phase II, including the warm-zoom change). This is a source and workflow assessment, not a rating of feature count or ease of use. Headless runs check editor behavior but do not represent physical tablet input, Windows shell integration, or Wayland presentation.

| Area | Baseline strength | Gap or validation needed |
| --- | --- | --- |
| Learning and everyday use | [Illustration walkthrough](user-guide/illustration.md), workspace presets, keyboard command search | Check the first new document, tool help in context, and whether errors explain how to recover. |
| Feature depth and workflow completeness | [Brush Lab](BRUSH-LAB.md), masks, editable ink, animation and comic tools; [layer groups and recipes](user-guide/layers-and-effects.md) | Assess repeated variants and effect reuse as complete tasks, not isolated menu items. |
| Discoverability and accessibility | [Workspace and keyboard guide](user-guide/workspace-and-automation.md), tooltips, compact layout | Verify keyboard-only focus and escape paths, accessible control names, and clipped or obscured dialog actions on smaller displays. |
| Customizability | Workspace layouts, keyboard customization, interface density, full skins and palettes | Check how much setup can be moved to another machine without changing global defaults or including private paths. |
| Modularity and extensibility | [Effect SDK and starter](PAINTCLONE-PLUGIN-SDK.md), [codec worker contract](CODEC-IPC.md), separate [data-only Exchange packs](CODEC-PACKS.md) | Keep host failures diagnosable; treat executable plugins as trusted code and do not confuse compatibility checks with isolation. |
| Feature composability | Editable layer effects, recipe files, built-in and opt-in plugin effects in animation | Check whether adjustments can be combined or copied without flattening pixels or creating unnecessary history. |
| Automation | [MCP schemas and documentation](MCP.md), local editor commands, shortcut customization | Verify the same edit invoked through UI and MCP has the same result, availability, undo, and history. Do not infer parity from tool count. |
| Interoperability | [Layered PSD](LAYERED-PSD.md), OpenRaster, native projects, common image/animation export, multiple brush import formats | Preserve the distinction between an imported raster tip and a complete native brush engine; use round-trip evidence for editable formats. |
| Documentation | [Editor reference](EDITOR-REFERENCE.md), [user guide](user-guide/README.md), SDK instructions | Describe cancellation, compatibility limits, and whether a workflow updates the source or only exports a copy. |
| Reliability | [Recovery](RECOVERY.md), native save with editing history, focused UI and codec tests | Check save/reopen, cancellation, and target changes around delayed dialogs and inputs. |
| Performance and platform consistency | [Phase II benchmark suite](ARCHITECTURE-BENCHMARKS.md), common Windows/Linux editor | Keep existing render quality and performance tests. Actual KDE/Hyprland, Windows graphics, and hardware input require native sessions. |
| Distinctiveness | Dither and glitch tooling alongside inking, animation, comics, and retro full-interface themes | Integrate with existing artist workflows; avoid new top-level UI or generic restyling where existing controls suffice. |

## Verification matrix

Use real editor state (or a disposable window using the headless Avalonia platform) rather than menu presence:

- **Illustration:** Create a known-size canvas, configure a brush, ink and fill, apply a mask or effect, undo it, save the editable project, reopen and compare both layer state and pixels.
- **Variants and delivery:** Keep the base illustration and multiple appearances in one project. Check that exported variants are transparent where expected, preserve layer order and blending, and leave the open document unchanged.
- **Composing and recovery:** Combine effects without baking or discarding the current stack; test Apply, Cancel, Undo, and Reopen. Verify a delayed clipboard read does not commit a newer floating edit.
- **Keyboard and personalization:** Find a tool without its menu location, verify current shortcuts, move a layout between clean profiles, and check that existing preferences are not overwritten without confirmation.
- **Extensibility and interoperability:** Inspect installed extensions without granting trust. Check supported extension contracts, existing PSD/ORA and native round trips, plus stable tool selection through UI and MCP when local transport is available.

## Priorities beyond this candidate

1. **Protect artwork and predictable interaction.** Expand save/reopen coverage to more real layered PSDs, plug-in-backed projects and interrupted edits. Run manual brush/tablet, keyboard, scaling and display checks on Linux and Windows, not just headless tests.
2. **Complete recurring artist workflows before adding new modes.** Assess selection reuse, exposure editing, and delivery of multiple export formats against concrete sample projects; prioritize eliminating repeated work.
3. **Extend established interfaces incrementally.** Carry stable IDs to more editing commands only where UI availability, macro safety, undo and timelapse behavior can be shared and tested. Provide explicit capability contracts and compatibility fixtures before opening more extension points.
4. **Avoid broad platform rewrites without evidence.** Keep per-workspace contexts, arbitrary macros, procedural graphs and third-party dock widgets as separate projects until their benefits, compatibility, and trust boundaries are demonstrated.

## Comparative references

These were used as interaction references, not as source code or compatibility claims:

- [Krita shortcut schemes](https://docs.krita.org/en/reference_manual/preferences/shortcut_settings.html) and [Renoise keyboard-first navigation](https://tutorials.renoise.com/wiki/Introduction_To_Renoise): independent portable keymaps and a shortcut editor that does not require the mouse.
- [Blender operator search](https://docs.blender.org/manual/en/3.0/interface/controls/templates/operator_search.html): search the operation or tool, not just the menu where it lives.
- [Clip Studio Layer Comps](https://help.clip-studio.com/en-us/manual_en/180_layers/Layer_comps.htm): one editable document can hold presentation states; export should not require applying each state to the live canvas.
- [Photoshop Smart Filters](https://helpx.adobe.com/photoshop/desktop/effects-filters/smart-filters/apply-and-manage-smart-filters.html): reusable effects remain ordered and editable rather than baked into the layer.
- [GIMP’s Plug-In Browser](https://docs.gimp.org/3.0/en/plug-in-plug-in-details.html) and [Krita’s activation guidance](https://docs.krita.org/en/user_manual/python_scripting/install_custom_python_plugin.html): inspecting capabilities should be separate from the trust decision.

## Verified workflow changes

| Workflow | Before | In this candidate |
| --- | --- | --- |
| One project, multiple expressions | Apply each saved visibility state to the canvas, export it, then restore the prior state. | Pick multiple visibility presets in one export and save one ZIP of same-size PNGs; no preset is applied to the open artwork. |
| Reuse an effect look | Save and reopen a recipe file to copy a stack; opening replaced the staged steps. | Append another layer's stack or a saved recipe; duplicate a single step. Apply once for one undo, or Cancel without an edit. |
| Find tools by keyboard | Command search walked menus; some direct tools were not entries, and scripts chose tools by display label. | Search direct tools, aliases and shortcuts. MCP and the editor share stable tool identifiers while keeping the previous labels accepted. |
| Move a workspace to another machine | Saved layouts and key assignments were local; a rename could lose panel visibility choices. | Import/export layouts and shortcut sets separately. Imports are staged or saved under a new name; renames retain panel choices. |
| Inspect a plugin | Selecting a different package was coupled to its approval checkbox; the SDK guide could fail to open in a unified build. | Read Details without changing approval, see loaded effect capabilities, and open the bundled SDK guide offline. |
| Paste during an edit | A delayed clipboard response could finish a newer placement, even though the document and its history had not changed. | A newer floating edit stays editable and cancelable. The stale paste is declined instead of making a history entry. |
| Learn the current tool | F1 opened About; printing defaults could overwrite manually typed dimensions on a DPI change. | F1 opens offline, context-specific help with current bindings. Manual dimensions explicitly switch New Image to Custom; DPI no longer overwrites them. Long alert content can scroll without moving the action buttons out of view. |

Concrete follow-ons: check whether rapid Enter in Find Effects can execute the
previous result as Find Command did. Test whether a successful MCP effect
becomes the repeat-last effect without disturbing failure/cancel semantics.
Expose whole-stack automation or keyframes only after preserving native
round trips, plugin capability boundaries, step ordering and undo.
