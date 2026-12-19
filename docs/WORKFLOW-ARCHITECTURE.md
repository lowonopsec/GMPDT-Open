# Keyboard, editing sequences and animation

[Artist guide and complete shortcut reference](user-guide/keyboard-workflows.md)

## Why these interactions

The 2.6.0 baseline already had 45 remappable actions, direct tool IDs, menu
search, saved workspaces, multi-layer selection, layered cels, effect tweens
and a strict eight-step effect recipe. The implementation builds on those
systems. The workspace keeps its original arrangement and mouse paths.

| Research and observed use | GMPDT decision |
|---|---|
| [Keyboard focus](https://tutorials.renoise.com/wiki/Keyboard_Shortcuts), [focus conflicts](https://forum.renoise.com/t/77870), [second displays](https://forum.renoise.com/t/45064) | Cycle visible controls across windows. Reuse chords when contexts are disjoint. Keep Ctrl+Tab for documents and F6 for panel visibility. |
| [Community command palette](https://www.renoise.com/tools/command-palette) and [Preferences](https://tutorials.renoise.com/wiki/Preferences) | Find Command accepts numeric targets and values. Direct actions can remain unbound until needed. |
| [Advanced Edit](https://tutorials.renoise.com/wiki/Advanced_Edit) | Resolve scope separately from the operation. Filtering pixels explicitly requires the selection mask. Timing has a stride through selected indices. |
| [Pattern Matrix](https://tutorials.renoise.com/wiki/Pattern_Matrix), [aliased duplication](https://forum.renoise.com/t/47589) and [Phrase Editor](https://tutorials.renoise.com/wiki/Phrase_Editor) | Loop selected exposures, repeat a reusable span, then make one drawing independent to vary it. |
| [Graphical Automation](https://tutorials.renoise.com/wiki/Graphical_Automation) and [intermediate values](https://forum.renoise.com/t/37496) | Interpolate one interval at a time. Honor interior keys and optionally weight time by frame holds. |
| [Sampler macros](https://tutorials.renoise.com/wiki/Sampler#Macros), [modulation](https://tutorials.renoise.com/wiki/Sampler_Modulation), [Meta Devices](https://tutorials.renoise.com/wiki/Meta_Devices), [effect chains](https://tutorials.renoise.com/wiki/Effect_Chains) and [nested mapping](https://forum.renoise.com/t/78165) | Name a control, map multiple bounded targets and keep each individual effect editable. A/B swaps staged versions without changing the document. |
| [Lua Tools](https://tutorials.renoise.com/wiki/Tools) and [ScriptingTool](https://renoise.github.io/xrnx/API/renoise/renoise.ScriptingTool.html) | Use stable action IDs, context checks and existing extension boundaries. Local sequences are declarative. There is no script interpreter or new remote command surface. |

## Dispatch and compatibility

EditorShortcuts describes IDs, optional defaults and scopes. The editor and
timeline dictionaries are rebuilt when bindings change. The same scoped
conflict rules apply to import, recording and reset. Explicit older mappings
win over newly introduced defaults. Editor-only and timeline-only actions
can overlap. Shared actions reserve their chord in both contexts. Text entry,
popups and in-progress interactions retain their own controls. Find Command
still discovers enabled menu items at runtime and rechecks their identity
before invoking them. Numeric arguments validate the original document and
target. Slot names are read once per picker opening.

The v1 shortcut profile, tool wire IDs, theme formats, plug-in approval and
local MCP permissions remain unchanged. New command IDs require an updated
reader when sharing profiles. Existing 16-bit tabs keep their restricted
set of shared commands.

## Sequence execution

An editing sequence has a target scope, name and up to 32 steps. Version 1
`.gmpseq` files are bounded to 256 KiB, reject unknown fields and carry
concrete recipe data. The eight local slots live beside the workspace
preferences. A recorded edit stores the operation and committed values.
It cannot call another sequence, access a file path, launch a tool or grant
plug-in permission. A mapping selects a recipe occurrence, effect key and
parameter index. Endpoint reversal and smooth scaling are per target.
Mapping validation rejects overlapping drivers and nonnumeric parameters.
Only concrete v1 recipes enter layer settings, snapshots and project files.

LayerSequence first resolves targets in document order and validates every
step. Visibility and opacity operate on metadata. Appends preserve seeds
and reject unsupported legacy effects. Masked rendering uses private pixel
buffers on a worker and stages changed bitmaps under the 24 Mi-pixel budget.
Selection coverage blends each filtered result with its input. Alpha lock
is applied before publication. Recheck the tab, layer identities, history
snapshot, selection mask and cancellation token before publishing. Commit
once, marking only replaced raster layers dirty. Dismissing a preview keeps
the original canvas and history.

## Animation storage and timing

Frame identity tracks an occurrence across moves. Artwork identity joins
linked occurrences to one canvas tab. The most recently edited occurrence
selects the onion neighbors. Each frame owns its preview bitmap and duration.
Linked layered frames reuse immutable cel bytes in memory. A successful
canvas sync stages all replacement images before disposing previous images.
This preserves the existing ownership rules and aggregate pixel limits.

A v1 or v2 animation still includes every rendered PNG or layered ORA.
An optional zero-based LinkedTo points to the first occurrence. The loader
rejects forward references, chains, mismatched payloads and links into
effect clips. Optional tween fields Keys, Stepped and Elapsed retain the
interpolation instructions. Previous builds can render the stored frames
but discard new relationships on resave. Limits remain 240 frames,
4096 pixels per side, 120 million aggregate pixels and 256 MiB per project.

Timing undo tracks up to 60 sets of frame identities, positions and
before/after durations. A stale history entry cannot edit a replacement
frame. Timing changes update captions without recreating images. The
separate timeline history keeps canvas undo available for drawing edits.

## Verification

Run the Release build and the workflow test classes in Gmpdt.UiTests.
WorkflowKeyboardTests exercises real headless keys and floating windows.
EditingSequenceTests and SequenceDialogTests cover output pixels, rollback,
replay, mapping and dialogs. AnimationRangeTests and AnimationEffectTweenTests
exercise saved payloads, sparse playback and interpolation. Include existing
shortcut, compatibility, theme, layer, preview and project tests in regression
runs. ArchitectureBenchmarks.ProfileEditorCore accepts GMPDT_BENCH_OUTPUT,
GMPDT_BENCH_EDGE and GMPDT_BENCH_SAMPLES for comparison on the same machine.
The candidate workflow separately exercises Windows and Linux development
and portable builds. No physical tablet or native driver claims follow from
the headless checks.
