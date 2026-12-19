# Animation, comics, and print

Choose the editable file for what you want to reopen:

| What you want to keep editing | Save this |
| --- | --- |
| A timed sequence of layered cels | **Animation Timeline → Save project…** as `.gmpanim` |
| A drawing and its available edit history or timelapse | **File → Save As…** as `.gmpdt` |
| Ordered comic pages or a cover spread | **Comics → Save Comic Project…** as `.gmpcomic` |

A `.gmpdt` drawing does not save the animation timeline. If you need both
the timed loop and the drawing's working history, save both files. GIF,
APNG, video and print exports are rendered copies, not editable masters.

[Back to the guide](README.md)

## Make a frame-by-frame loop

The timeline is for frames you deliberately create and time. A *cel* is the artwork for a frame; one cel can have separate ink, color, and background layers.

1. Start a small transparent canvas, for example **256 × 256 px**. Paint a ball on its own layer and leave empty space around it. Or open the [layered Afterimage practice file](examples/afterimage-starter.ora) and animate one layer across a few cels without resizing the canvas. Open **Animation → Animation Timeline…** and click **Capture canvas** to make the first frame.
2. Use **Duplicate frame** to start from the same art, or **New blank frame** to draw a pose from scratch. Select a row and click **Edit selected frame** to edit that cel's layers in a linked canvas tab. Repeat for the contact and rebound poses. Use **Earlier** and **Later** to change the order. **Replace frame** is for intentionally replacing the selected frame with the current canvas, not the normal way to save changes to a linked cel.
3. Turn on **Onion skin** while editing a cel. Open **Onion settings…** to choose which neighboring frames to see, give them contrasting tints, and adjust opacity. Try 25% opacity. If the white paper in an adjacent cel hides its drawing, enable **Remove white paper from ghosts**. **Show first frame behind the current cel** is useful for lining up a recurring background; neither it nor the other ghosts becomes part of the artwork or export.
4. Select each frame and set **Duration (ms)**. Try **120 ms** in the air, **70 ms** at contact, and **90 ms** on the rebound. Use **Play** and **Pause** below the preview to check the loop. Pausing selects the frame you stopped on. Use **Manage** to replace, remove, duplicate, or move a frame. Every frame must have the same canvas size; make an intentionally smaller pose on a layer, not by resizing its cel. For long animations, use separate shots: the timeline caps at 240 frames and 4096 px per side, and large timelines can hit the total pixel limit sooner.
5. Use **Save project…** in the timeline to keep the layered cels, order, and timings in a `.gmpanim` file. Reopen it with **Open project…** in the timeline, not **File → Open**. You can save with a cel tab still open; saving the timeline syncs its edits. Keep the project even if all you need to share is one rendered loop.

![Animation Timeline with arrows to New blank frame, the frame list, and the Play and Pause controls.](images/walkthrough-animation.png)

**Export → APNG…** keeps full per-pixel transparency, so it is the better choice for an antialiased ball over a transparent background when the viewer supports it. An APNG can have a `.png` extension; check the loop in an animation-capable viewer. **Export → GIF…** is useful when a destination requires GIF, but its indexed palette and limited transparency can change gradients or soft edges. **Import → GIF…** and **Import → APNG…** bring in rendered frames, not their original layers. They must match the existing timeline dimensions, or you can start a fresh timeline. To bring in all frames of an existing GIF or animated PNG, use the timeline’s **Import** menu rather than opening it as a still. Export under a new filename to keep the original.

### Reuse drawings and edit timing

In the frame list, **Shift** extends a range and **Ctrl** toggles individual
frames. **Space** starts or pauses playback. With two or more rows selected,
playback loops just those rows in timeline order. A single selection plays
the whole timeline. Exports always use the full timeline. **Enter** opens
the selected drawing. **Home** and **End** jump to the first and last rows.
Set **Manage → Frame step…** to 2 to jump by twos with **Alt+Up** and
**Alt+Down**. The step resets when you close the timeline.

- **Ctrl+D** duplicates the current frame as an independent drawing.
- **Ctrl+Shift+D** duplicates the selected drawings with linked artwork.
  **Manage → Repeat range…** inserts one or more copies after the last
  selected row. Clear **Link artwork to original cels** for independent
  copies. Use ordinary frames for these commands.
- A **↔** and the first linked frame number mark shared artwork. Editing
  any occurrence opens the same canvas tab. Each occurrence retains its own
  duration. **Manage → Make independent** detaches the current occurrence
  with its artwork intact. Replacing a linked frame also detaches it.
  Older builds can open each drawing independently and discard link metadata
  when they save the project.
- **F10** opens **Manage → Advanced Edit…**. Set, offset, scale, reverse
  or interpolate the selected durations. For example, select five rows,
  choose **Interpolate durations**, set **Every Nth selected** to **2**,
  and enter **60** and **180**. Rows 1, 3 and 5 of the selection become
  60, 120 and 180 ms. The other two keep their original holds.
- In the frame list **Ctrl+Z** and **Ctrl+Y** undo and redo timing edits.
  These commands track the last 60 changes in memory. They leave canvas
  history alone. Moving or deleting a target frame can invalidate a timing
  edit. Canvas edits and structural changes have separate behavior.

### Export MP4 or WebM with optional audio

1. Install [FFmpeg](https://ffmpeg.org/download.html) separately. GMPDT
   does not download or bundle it. If the timeline cannot find it, click
   **Locate FFmpeg** and choose your installed executable.
2. In **Animation Timeline**, choose **Export → Video…**. Choose **MP4** for
   H.264 or **WebM** for VP9. The FFmpeg build needs the corresponding
   encoders. Leave audio blank for a silent clip, or click **Choose audio**
   to attach one local file.
3. Export a copy. Video uses the durations you set on the frames; audio that
   runs past the last frame is trimmed. Short audio ends in silence. This
   attaches a soundtrack to the exported video; it does not create an
   editable audio track in the project. Transparent pixels become black.
   Keep APNG if you need transparency. Confirm the final filename before
   replacing an existing export.

### Animate an effect with keyframes

1. Open **Animation Timeline**. With an empty timeline, **Animate effect…** uses a snapshot of the ordinary active canvas. With a populated timeline, select an ordinary frame to use as the source.
2. Choose a built-in effect or an enabled effect plug-in. Under **Animate**, pick a numeric parameter or **Effect strength (%)** to fade between the original and fully effected frames. Set the start and end values, frame count, and duration. Choose **Linear**, **Ease in and out** or **Stepped** to hold each value until the next key. Expand **Interior keyframes**, enter a frame number and value, and choose **Set key**. Repeat for each turning point. Use **Remove key** to clear one. Scrub the preview to check exactly what intermediate frames look like.
3. Click **Add frames** to append the clip. The source artwork remains unchanged. Play or export the timeline as GIF or APNG as usual.
4. Save a **.gmpanim** project to keep the source snapshot and keyframes. Select any frame in an intact effect clip and click **Animate effect…** again to change the endpoints or timing and **Update frames**. Updates replace only the generated clip; unrelated frames are left in place.
   If you've set different holds on individual frames, those durations are kept
   by default when the frame count stays the same. Clear **Keep individual frame
   durations** to apply one duration, or change the frame count to use the
   displayed duration for the new frames. With different holds, enable
   **Interpolate by elapsed time** to weight the changes by time between
   frame starts. The default gives each frame equal weight. Old versions
   can display the rendered clip but may discard interior keys or easing
   metadata when editing or saving it.

Moving, removing, painting into, replacing, or inserting a duplicate between individual effect frames turns that clip into ordinary frames. To preserve the editable keyframes, change them in the effect dialog instead. One parameter is animated at a time; other settings stay at their defaults. Plug-in clips keep their rendered frames when the plug-in is unavailable, but require the enabled plug-in to regenerate. Animation projects with editable effect clips require a build that supports the newer project version. GIF and APNG files contain rendered frames only.

### Give a still drawing a hand-drawn loop

1. Open **Animation Timeline → Line boil…**. It uses the selected frame, or the active
   canvas composite if no frame is selected. Start with an empty timeline for a loop
   with no extra still frame.
2. Try **3 frames at 8 FPS**. Increase **Wobble** for more movement, lower **Spacing**
   for tighter ripples, or change **Seed** for a different variation. Leave **Favor
   outlines** enabled to keep flat areas still. Toggle **Play loop preview** to pause.
3. Click **Add frames**. GMPDT appends ordinary animation frames without editing
   the original. Save the timeline as **.gmpanim** or export **APNG** to preserve
   soft transparent edges.

### Record a drawing process instead

1. Turn on **Animation → Record Timelapse** before drawing. It records edits
   to your artwork, not your screen. You can pause and resume without losing
   footage already recorded.
2. To finish another day, choose **File → Save As** and save a **GMPDT Project
   (.gmpdt)**. Reopen it through **File → Open** to keep working or export an
   existing recording. See [what a GMPDT project keeps](../NATIVE-PROJECT.md).
3. Choose **Animation → Export Timelapse…** to make a GIF. Set playback speed
   and choose whether to include a project summary. You need at least two
   captures; edits made before recording are not included.

On builds without an **Animation** menu, look under **Studio → Timelapse**.
Use a `.gmpanim` project for a hand-timed animation instead. Before sharing a
timelapse, preview it for sketches or earlier versions you meant to keep
private. To share only the finished artwork, export a still image.

## Organize a comic and lay out a cover

1. Choose **Comics → Create Comic Page…**. Start with **US Comic at 300 ppi** for a print exercise or **Web page, 1080 × 1920** for a vertical read. Set **Panel rows**, **Panel columns**, and **Border margin**. For a six-panel page, try 3 rows and 2 columns.
2. To split one frame into two, use **Rectangle Select** around that frame and choose **Comics → Divide Comic Panel…**. Choose rows or columns, the panel count, gutter, and border thickness. Preview the result and click **Apply**. The borders land on a new, undoable layer; the tool does not cut or erase existing artwork. With no selection, the division applies to the page inside its inset margin.
3. Open or create the other pages and choose **Comics → Save Comic Project…**. Use the organizer to order them, exclude scratch tabs without closing them, and save a `.gmpcomic` project. **Open Comic Project…** restores them in reading order. Saving a page tab alone does not update that project: run **Save Comic Project…** again after changes. Projects allow up to 128 pages and have file-size and layered-pixel limits, so split large books into volumes.
4. Use **Comics → Export Comic Project Pages…** to produce numbered PNGs in project order. **Export Open Tabs as Comic Pages…** is a different command: it includes all open tabs in their present order. Neither is a substitute for the per-page crop and DPI choices in **Export Comic Print PNG…**.

### Example: a 6 × 9 inch paperback cover

Ask the printer for the exact face size, spine width, bleed, and safe inset before creating real files. The spine depends on the paper and page count. Convert inches to pixels by multiplying by the requested DPI and rounding to the nearest pixel.

- In **Studio → Create Cover Spread…**, try **1800 px** face width and **2700 px** height, **90 px** spine, **38 px** outer bleed, **75 px** safe inset, and **300** Print DPI. These are example numbers, not a printer's specification.
- The spread is **3766 × 2776 px**: back cover on the left, spine in the middle, front cover on the right. Extend background art to the outer edge and keep text inside the face's safe guides. **Comics → Toggle Manuscript Guides** toggles the overlay without adding marks to the image. Save with **Save Comic Project…**; saving only an ORA keeps the art, not the cover's print geometry.
- Open **Comics → Export Comic Print PNG…** on that tab. **Full canvas / bleed** keeps all **3766 × 2776 px**; **Trimmed page** removes the outer bleed for **3690 × 2700 px**; **Safe area** crops farther in, so don't send that to a printer requesting bleed. The guides and draft layers are not printed. Changing **Print DPI** updates the PNG density tag, not its pixel count or sample detail. If a printer asks for more detail, pick the correct dimensions before drawing rather than retagging at a higher DPI.

![Comic cover spread with arrows to trim, spine, and safe area.](images/walkthrough-cover.png)

The screenshot uses a small mountain-cover study to show the guides. Apply your own printer's dimensions for a production spread.

### Change a panel after creating it

1. In **Layers**, select the **Panel Borders** template layer or **Comic Panel Borders** division layer.
2. Choose **Comics → Edit Comic Panel Borders…**. Click a frame in the preview to select it, or drag it to move it. The full border stays inside the page. Use the dropdown if frames overlap, and use **X**, **Y**, **Width**, or **Height** for exact adjustment. X and Y start at the page's upper-left corner. The blue preview outline identifies the selected panel.
3. Use **Add panel** or **Remove panel** to change that layer’s layout. **All borders** changes the shared thickness. Keep the full border inside the page, then click **Apply**. The whole edit is one undo step; it doesn't move the drawing underneath.

The geometry survives save/reopen in GMPDT's `.gmpcomic` and `.ora` files, which also contain an ordinary visible raster fallback. Keep your artwork on separate layers: painting directly on a border layer or rasterizing it removes the editable geometry. Older raster-only borders cannot be reconstructed automatically. These are rectangular outlines, not panel clipping masks.

### Point a speech balloon at a speaker

1. Choose **Shapes** (O), then **Ellipse Callout**. Turn on **Vector layer** if you want to edit it after placing it. For a white balloon with a black edge, use black as the primary color, white as the secondary, and **Filled With Outline**.
2. Drag out the balloon. The four square handles resize it. Drag the **round handle** at the bottom toward the speaker: the tail can point in any direction without moving the body. Put the handle inside the oval to hide the tail. Press **Enter** to finish, or **Esc** to cancel.
3. Add dialogue on a separate **Text** layer. To move the tail later, select the balloon layer and choose **Layers > Illustration layers > Edit Vector Layer**. Save a layered **.ora** master; exporting a PNG flattens it.

The Rectangular, Rounded and Cloud Callouts keep their fixed tail shapes. Existing Ellipse Callouts also keep the original silhouette unless you drag the round handle.

## Soft-proof and deliver a print file

1. Work in the normal sRGB canvas. Ask the print provider which CMYK output profile and file type they need. Use **Studio → Document Print Profile… → Choose ICC…** to assign their `.icc` or `.icm`. Save the working artwork to ORA; GMPDT stores the profile with it. Assigning it does not recolor the layers, and you can undo the change or use **Clear Profile**.
2. Open **Studio → CMYK Soft Proof…**. Compare **Original (sRGB)** with **CMYK proof**. Use **Simulate paper white** to see the expected change in paper tone. For example, if an electric blue loses separation from nearby purple in the proof, adjust those colors in the sRGB master, then open a fresh proof. The view is a snapshot on white, not an always-on display filter or a monitor-calibrated proof.
3. Export the format approved by the provider. Keep the ORA for future edits.

| Delivery option | What it produces |
| --- | --- |
| **Studio → Export CMYK PSD…** | A flattened, 8-bit-per-channel CMYK PSD with the printer ICC embedded. It composites transparency onto white and excludes draft layers. If no profile is assigned, the exporter lets you select one for this export without changing the document. |
| **Studio → Export CMYK TIFF…** | A flattened, 8-bit-per-channel CMYK TIFF, also composited onto white. It uses the separate generic conversion with no embedded printer ICC; it does not use the assigned profile or the soft-proof settings. |
| **Comics → Export Comic Print PNG…** | A raster PNG with the requested crop and density tag, not the profiled CMYK conversion. |

If soft proof or CMYK PSD reports a dependency error, check for Little CMS 2 (`liblcms2.so.2` on Linux or `lcms2.dll` available to GMPDT on Windows). The app does not bundle the library or printer profiles. An RGB display profile is not a CMYK printer output profile. If the printer requires profiled TIFF, layered CMYK, or 16-bit CMYK, these export commands do not supply it. Ordinary layered PSD interchange supports a subset of 8-bit **RGB**, not layered CMYK.

## Edit and export at 16 bits per channel

Use the [latest unified release](https://github.com/lowonopsec/GMPDT-Open/releases/latest)
of GMPDT for this workflow. The archived WinForms build does not have this
16-bit workspace. Check [Get started](README.md#get-started) if these commands
are missing.

1. Choose **File → New 16-bit Document** for a transparent project, or **File → Open** for a still 16-bit PNG or a compatible `.gmp16` file. This opens a precision tab next to your ordinary tabs. **File → 16-bit PNG Tool** opens the same workspace in a separate window.
2. Select **Paint**, enter `1234ABCD6789` in **RGB hex**, and draw on a clear area at full opacity. Switch to **Inspect** and click the solid center of the line. The exact readout is R 4660, G 43981, B 26505, and A 65535. **Erase** changes the full 16-bit alpha channel.
3. Choose **New Layer** for another editable layer, or **Add PNG Layer** for a 16-bit PNG with matching dimensions and color metadata. Set layer visibility, opacity, or a blend mode and choose **Apply Layer Settings**. The inspector reads the selected layer, not the visible composite.
4. Choose **Select rectangle**, drag around the area to protect everything outside it, or set **Feather** first for a soft boundary. Paint and erase respect the selection. Use **Clear Selection** before working on the whole canvas again.
5. To hide parts of a layer without changing its pixels, choose **Add Mask** and turn on **Edit Mask**. Paint with 0 to hide, 65,535 to reveal, or a value in between. Turn off **Enable Mask** to compare with the unmasked layer without deleting your mask.
6. Use **Save Layered Project** to keep editable 16-bit layers and masks in `.gmp16`, or **Save PNG Copy** to export the visible result at 16 bits per channel. Keep the layered project if you want to edit it again.

![Example precision workspace showing two layers, exact RGBA values, and 16-bit export controls](images/precision-workspace.png)

**Gradient** supports 16-bit RGB and alpha. **Clip to Layer Below** keeps paint
within the base group's existing alpha without increasing it. Mirror and
quarter-turn operations transform the whole precision canvas and its masks
together. **Save Brush Preset** exchanges precision brush settings and an
optional texture in `.gmp16brush`. See the
[16-bit tool guide](../HIGH-BIT-DEPTH.md) for bucket fill, polygon selection,
smudge, and active-layer effect previews.

**Color:** The 8-bit screen preview is not color-managed and never changes
the stored samples. Use **Linear sRGB** for sRGB-tagged or untagged artwork.
For a PNG with a supported embedded RGB ICC profile, **Convert ICC to sRGB**
uses Little CMS to convert the stored 16-bit values without changing alpha
or masks.

**Limits:** This isn't arbitrary ICC or CMYK editing. The precision tab
doesn't edit layered 16-bit PSD files or run the ordinary editor's full brush,
plugin, and filter library. Physical tablets and native Wayland pressure
have not been verified.

Further references: [Illustration workflows](../ILLUSTRATION-WORKFLOWS.md), [Comic workflow](../COMIC-WORKFLOW.md), [Print profiles](../PRINT-PROFILES.md), [Layered PSD interchange](../LAYERED-PSD.md), and [High-bit-depth PNG](../HIGH-BIT-DEPTH.md).

### Set vertical dialogue to read right to left

Choose **Text**, enable **Vert**, then turn on **RTL cols**. Click where the **first (rightmost) column** should begin. Characters stack downward; **Shift+Enter** starts a new column to the left. **Enter** commits the text. Leave **RTL cols** off for the original left-to-right column order. Editable text layers in an OpenRaster (`.ora`) project remember the choice. This changes column order only, not punctuation orientation, ruby annotations, or glyph shaping.
