# From a sketch to a colored illustration

These instructions cover the regular raster canvas in the Windows and Linux editor. The separate 16-bit workspace has its own tools. Use the [brush guide](brushes-and-inking.md) for brush recipes and [converted brushes](converted-brushes.md) for imported presets.

## Set up the canvas

Choose **File → New** (Ctrl+N). Pick dimensions and a background, then set **Layers** to **Illustration (8 layers)**. The default is still **Single layer**.

![New Image showing the illustration stack and the recovery size warning](images/illustration-start.png)

1. Draw on **Sketch**. Its opacity is 30% so you can ink over it.
2. Select **Line Art** for the clean lines. It is already the fill reference. Hide Sketch when you finish tracing so it stays out of exports.
3. Paint **Base Colors** inside **Coloring**. **Blush** and Multiply **Shadows** clip to that base. They stay invisible until it has paint.
4. Use Screen **Light** and Additive **Highlights** above the ink. For lighting confined to an existing shape, choose the base and use **Layers → Illustration layers → New Clipped Highlight** or **New Clipped Shadow**. The new layer goes above that clipping stack, inside the same folder.

**Save early.** Use a GMPDT project for history. The eight-layer starter allows up to 6 million pixels per layer. Above 3 million per layer this stack exceeds the recovery pixel budget, even if automatic recovery is enabled. Additional layers also count. See **Image → Drawing Statistics** for a size check, stroke count for this session and editing time recorded by timelapse. Memory shown is the raw RGBA pixel estimate, excluding history and caches.

## Ink and navigate

Choose **Studio → Illustration Workspace** for brush properties, quick sizes and common drawing commands. **View → Floating Brush Controls** puts the current size and opacity sliders in a separate window. They follow the toolbar.

| Action | Control |
| --- | --- |
| Sample without changing drawing tools | Alt + left mouse click while using Paintbrush or Pencil |
| Switch to Eraser and back | Q. Eraser remembers its own size for the session |
| Erase with the current brush tip and dynamics | X or **Erase with brush**. Toggle again to paint |
| Choose among eight drawing tools | F2 or **View → Tool Wheel**. Escape cancels |
| Mirror, turn 90° or restore the drawing view | **View → Canvas Orientation**. Each tab keeps its own view. Exports keep the artwork's orientation |
| Redo | Ctrl+Y or Ctrl+Shift+Z |

Existing shortcut assignments take priority. Change shortcuts in **Settings → User Interface → Keyboard Shortcuts**. On a touchscreen, **Reserve touch for two-finger pan and zoom** on that settings page suppresses single-finger drawing on the regular canvas. Leave it off if you draw with a finger.

In **Settings → Pen & Tablet**, optionally enable tilt to widen the brush or barrel rotation to turn image tips. An inverted pen can erase with the brush. These depend on driver support. **Post-correction** smooths a freehand Paintbrush stroke when you lift the pen or mouse. Start around 20% and adjust. Zero keeps the live path. Guided strokes and strokes beyond the replay budget retain their live shape.

## Fill transparent ink

Use the **Paint Bucket** on a paint layer separate from the ink. Select **Reference layer/folder** for the starter's Line Art. **Line art above** samples visible layers above the destination, so hide other colored layers first. Use **Contiguous** for gap closing. Start with a small gap and 1 px of expansion.

- **Unpainted only** protects all existing paint, including faint antialiased pixels, during normal and enclosed fills.
- **Fill enclosed** uses the primary color and current opacity in every closed shape. To target a few shapes, select around their entire outlines. A selection cutting through a shape leaves it open.
- **Flats from hints** needs a clear, unclipped paint layer. Put one color dab inside each area, then click the button. The result is a new **Flats** layer below the original marks. Hide the marks to inspect it. The nearest dab wins inside each connected shape. Open shapes and unmarked shapes stay empty. Dab opacity does not weaken the generated color. Undo removes the generated layer.

For hints in the starter, make a new hints layer above **Shadows** and below **Line Art**. Add clipped shadows or highlights directly to the generated **Flats**. The original shadow layer still clips to **Base Colors**.

## Shade, finish and compare

From the palette dropdown choose **Append shading and harmony colors**. The twelve new swatches include shadows, the current primary color, lights, analogous colors, a triad and a complement. To reuse the result in another session, choose **Save to palette library…** and enter a name. Open **Saved and imported palettes** to load it again. Use **Export palette…** only when you want a separate file to share or move to another computer.

In **Effects → Comic**, use **Line Weight** on transparent ink, with negative values to thin lines. **Sticker Outline** adds a colored border behind a cutout. **Cel Shadow** darkens the inside edge toward the chosen angle. **Chromatic Edge Light** lights opposite edges with two colors. Both rely on a transparent silhouette. **Hair Highlight** fits a broken arc across the painted bounds. Put hair on its own layer first. Use **Iris** on a clear layer and adjust the center, radius, width, pupil, color and catchlights. Try a selection or an editable layer effect to keep control over the result.

- **Layers → Find Layer** searches names, folder paths, color labels, blend modes,
  recipe names and individual effects. Filter for reference, masked, clipped,
  visible, hidden or alpha-locked layers. Selecting a hidden layer leaves it hidden.
- To find a look you used earlier, filter by **Effects** and type a step name
  such as *Film Grain*. Even disabled steps match. Choose **Edit effects…** to
  select the layer and open its [stack](layers-and-effects.md#reuse-a-nondestructive-effect-recipe),
  single effect or adjustment. The Layers panel shows the number of enabled
  steps out of the total (for example, **FX 2/3**). Hover for the full line.
- Ctrl-click or Shift-click adjacent siblings and choose **Layers → Selected Layers → Create Folder from Selection**. Drag rows to reorder within a folder. Include the base and all its clips when moving a clipping group. Escape cancels a drag.
- When a folder offset would crop paint or mask details, review the warning. Cancel and enlarge the canvas to keep those details. Selected-layer transforms stop before cutting off mask coverage.
- Use **Layers → Visibility Presets → Save Current Visibility** to capture up to 16 variants. Apply a named look, update it or delete it. New layers keep their current visibility when you apply an older look. Use `.gmpdt` or `.ora` for these states. Third-party editors may discard GMPDT-specific settings.
- Use **File → Export** for the final PNG. Save asks for a layered format when a single layer has hidden artwork, transparency settings or other editable data.

## Export character expressions together

Keep the body, clothes and ink on shared layers. Make a layer or folder for
each expression, then hide the background if you need transparent sprites.

1. Show just the first expression over the shared art. Choose **Layers →
   Visibility Presets → Save Current Visibility…** and name it **Smile**.
2. Switch to another expression and save it as **Blink**. Repeat as needed.
   Presets remember visibility, not old pixels: touching up the shared line
   art updates every look. Layers added later use their current visibility
   until you update a preset. Use **Visibility Presets → Rename** to
   change a name in one undo step without recapturing the visible layers.
3. Choose **Layers → Visibility Presets → Export PNGs to ZIP…**. Uncheck
   any looks you don't want to share, then choose **Save ZIP…**. Extract
   the ZIP to get full-canvas PNGs such as `01 Blink.png` and `02 Smile.png`.
   The numbers keep filenames distinct even if names contain characters
   that must be replaced. The checklist shows the exact output filenames.
   Exporting just **Smile** still gives you `02 Smile.png` as long as the
   list of saved preset names hasn't changed. Every PNG has the same origin
   and dimensions.

To export only a few looks, choose **Clear selection**, then check just
what you need. **Select all** restores the whole list.

Unlike **Export All Layers as PNG**, this renders the combined artwork with
layer masks, clips, folder blending and effects. Draft layers stay out.
Exporting doesn't apply a preset to your canvas or add undo or timelapse
steps. Cancel between looks to discard the staged archive.

## Share a brush

Open **…** in the brush library to return to **Recent brushes** or choose **Share selected brush as QR**. Save the PNG or copy the text. To import, scan with a QR reader, choose **Import brush code** and paste the decoded text. Check the preset name before confirming. GMPDT adds a new custom brush. This format is specific to GMPDT. Use a brush file or **Export GMPDT brush pack** for large tips and texture sets.
