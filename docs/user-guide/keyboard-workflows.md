# Keyboard workflows and shortcut reference

[User guide](README.md) · [Shortcut profiles](workspace-and-automation.md#find-and-share-keyboard-shortcuts) · [Animation](animation-comics-print.md#reuse-drawings-and-edit-timing)

Press **Ctrl+Shift+P** to open Find Command. Type **size 12.5**, press Enter,
and paint a stroke. Open search again and enter **size *=2** to double the
brush size. Try **zoom 150**, **opacity 70**, **layer opacity -=10**, **layer 2**,
**layer Ink** or **frame 3**. Numbers start at 1, counting layers from the top.
Frame lookup opens the timeline. Search also accepts a tool ID such as
`tool.heart`, an assigned key or words from the menu path.

**F9** opens exact entry for the focused slider, layer list or current tool.
Use a number or a relative change such as `+=5`, `-=2`, `*=1.5` or `/=2`.
Enter accepts a value inside the displayed range. Esc cancels. When a field
is already accepting text, edit it directly. Finish or cancel pending artwork
before switching contexts. These editing commands are for ordinary raster
documents. Precision tabs retain their own tool and input rules.

## Build a repeatable edit

1. Select the intended layers. Press **F10** or choose **Edit → Advanced Edit**.
   Choose the active layer, selected layers or all visible layers. This scope
   is resolved again each time the sequence runs.
2. Choose **Set opacity (%)**, enter **60**, and choose **Add step**.
   Select **Hide layers** and choose **Add step** again.
3. Name the sequence **Fade and hide**. Use **Earlier**, **Later** or
   **Remove** to change the list. Select a step, edit its fields and choose
   **Update step** to change it. Add it again for a separate copy.
4. Choose a slot and **Save to slot** to reuse it. **Apply** runs the list as
   one undoable edit. When the list is empty, Apply runs just the current
   operation. **Ctrl+Shift+Enter** repeats the last eligible edit on the
   current target. **Ctrl+Z** undoes a run.

![Advanced Edit with a two-step sequence to set opacity and hide a layer](images/advanced-edit.png)

To build from existing actions, choose **Edit → Record Editing Sequence**.
Change layer opacity or visibility, apply a nonempty effect stack, or run
Advanced Edit. **Edit → Stop Recording** opens the captured steps for review.
Recording captures up to 32 operations. It records values without layer
identities, so choose a common target before replay. It leaves your original
edits in place. To save without replaying, save to a slot and close with Cancel.
Brush strokes, file commands and arbitrary plug-in commands are excluded.

Search for a saved name in Find Command, or bind **Run sequence 1** through
**Run sequence 8** in Keyboard Shortcuts. Export or import a `.gmpseq` to
exchange the steps and mappings. Save imported steps to the intended slot.
A shortcut profile refers to the slot number and travels separately.

## Reuse effects and vary them across layers

Open **Layers → Effect Stack…**. Build or open a recipe. Select **Map
controls**. Enter a name such as **Atmosphere**, choose a numeric parameter,
set its endpoints and click **Link parameter**. Choose another parameter
and link it with the same control name. Swap the endpoints on one parameter
for inverse movement. **Ease in and out** slows changes near both ends.
Adjust the amount from 0 to 100 and inspect the preview. Select a link to
edit it or unlink it. Each target has one driver. A sequence step can hold
eight named controls with up to 64 targets each.

**Export as sequence** keeps the mappings. **Use controls** returns the
resolved values to the stack. **A/B** swaps the staged version with a second
version initialized from the original. **Apply** commits the displayed
version. The layer and ordinary `.gmpfx` recipes keep editable numeric values.
To reuse the links, load the exported sequence in Advanced Edit.

In Advanced Edit, start with the active layer's stack or **Open recipe**.
Use **Map controls** to configure the links. Choose an operation.

| Operation | Result |
|---|---|
| Replace or append live stack | Keep source pixels intact. Each stack holds up to eight supported built-in effects. |
| Adjust linked parameters | Change mapped parameters only. Matching steps must be in the same positions on all targets. |
| Interpolate linked controls | Sweep all mapped controls from Value to End across the chosen layers, bottom to top. Other settings stay intact. |
| Filter selected pixels | Apply the recipe to raster pixels under the current selection. Feathering and alpha lock are respected. |
| Offset or scale opacity | Add percentage points or multiply by a percentage. Scaling 60% by 50% gives 30%. |
| Reverse or interpolate opacity | Reverse existing values or distribute new values from the bottom target to the top. |

Filtering selected pixels requires ordinary raster layers and a selection.
The combined canvas area of the targeted layers is limited to 24 × 1024²
pixels for this operation. Use live stacks on larger targets. Stack preview
retains its 4 MP limit. A failed validation or canceled render leaves the
whole sequence unapplied.

## Shortcut reference for Windows and Linux

These are the defaults. **Settings → User Interface → Keyboard Shortcuts**
shows current assignments. Search with **Ctrl+F** and use `=B` to look up
an exact key. Press Enter to record a replacement or Esc to cancel recording.
Unassign, reset, import and export are available in the same window.
Shared bindings apply in both the editor and timeline. Editor and timeline
commands can reuse a key. Older assignments take priority over new defaults.

### Navigation and controls

| Keys | Action |
|---|---|
| F1 | Quick Help for the current tool |
| Ctrl+Shift+P | Find Command |
| Up / Down, Enter, Esc in search | Select, run or dismiss |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous document |
| F6 | Toggle workspace panels |
| F7 / Shift+F7 | Next / previous visible panel, including floating inspector panels |
| F8 | Return to canvas |
| Up / Down, Home / End | Navigate focused tools, brush list, layers, history or frames |
| Shift+Up / Down, Shift+Home / End | Extend layer or frame selection |
| F9 / Shift+Enter on a slider | Exact value |
| F10 | Advanced Edit for layers or for the focused frame list |
| Ctrl+Shift+Enter | Repeat last eligible layer edit |
| Tab / Shift+Tab | Move between dialog controls |
| Enter / Esc | Accept or cancel an active edit or dialog where supported |
| Left / Right in Colors | Decrease / increase saturation |
| Up / Down in Colors | Increase / decrease brightness |
| Page Up / Page Down in Colors | Increase / decrease hue. Hold Shift for steps of ten on all color axes. |

### Documents, layers and pixels

| Keys | Action |
|---|---|
| Ctrl+N / O / W | New / open / close tab |
| Ctrl+S / Ctrl+Shift+S | Save / Save As |
| Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z | Undo / redo |
| Ctrl+X / C / V | Cut / copy / paste |
| Ctrl+Shift+C / Ctrl+Shift+V / Ctrl+Alt+V | Copy merged / paste into new layer / paste as new image |
| Ctrl+A / D / I | Select all / deselect / invert selection |
| Delete / Backspace | Erase / fill selection |
| Ctrl+Shift+X | Crop to selection |
| Ctrl+R / Ctrl+Shift+R | Resize image / canvas size |
| Ctrl+H / J / K | Rotate counterclockwise / clockwise / 180 degrees |
| Ctrl+Shift+N / Ctrl+Shift+D | Add / duplicate layer |
| Ctrl+Shift+Delete / Ctrl+M / Ctrl+Shift+F | Delete layer / merge down / flatten |
| F4 | Layer properties |
| Ctrl+F | Repeat last effect |
| Ctrl+Up / Ctrl+Down in stack list | Move effect earlier / later |
| Space / Enter in stack list | Bypass or enable / edit parameters |
| Ctrl+Plus / Ctrl+Minus | Zoom in / out |
| Ctrl+B / Ctrl+0 | Best fit / actual size |
| Ctrl+` | Toggle pixel grid |

### Drawing and canvas edits

| Keys | Action |
|---|---|
| B / E / P | Paintbrush / eraser / pencil |
| F / G / I | Bucket / gradient / color picker |
| R / S / M | Rectangle selection / cycle selection tools / cycle move tools |
| C / K / T / O | Recolor / clone stamp / text / cycle shapes |
| H / Z | Pan / zoom |
| Q / X / F2 | Quick eraser / transparent ink / tool wheel |
| [ / ] | Smaller / larger brush. Hold Ctrl for steps of five. |
| Space held while dragging | Pan |
| Arrows / Ctrl+Arrows | Nudge placed artwork or a selection transform by 1 / 10 pixels |
| Enter / Shift+Enter / Esc in canvas text | Commit / line break / cancel |
| Esc | Cancel a draft, drag, or search. With no pending canvas action, deselect. |

### Timeline frame list

| Keys | Action |
|---|---|
| Space / Enter | Play or pause / edit current drawing |
| Ctrl+D / Ctrl+Shift+D | Duplicate independent frame / duplicate linked selection |
| Alt+Up / Alt+Down | Jump backward / forward by the configured frame step |
| F10 | Batch duration operations |
| Ctrl+Z / Ctrl+Y | Undo / redo timing edits |

Shift selects a range. Ctrl-click toggles an individual frame or layer.
Two or more selected frames play as a loop. [Timeline examples](animation-comics-print.md#reuse-drawings-and-edit-timing)

### Actions with no default key

Bind direct focus for Tools, Brushes, Layers, History, Colors and Timeline,
any of the eight sequence slots, **Make independent**, **Repeat range** and
**Frame step**. All individual tools can also be assigned directly, including
selection variants, move tools, Pick Layer, Eraser Bucket, Smudge, Blur Brush,
Liquify Push, Lasso Fill, Lasso Eraser, Selection Brush, Ruler Anchor, Line,
Freeform Shape, and every individual shape in the tool rail.
