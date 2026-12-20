# Field Lab

This experiment is available on the `candidate/field-evolution` branch when
[built with Field Lab enabled](../FIELD-LAB.md). The formulas it makes work
in the standard GMPDT 2.6 Custom Pixel Filter.

Try this on a landscape with a smooth sky and a textured foreground. The aim
is to borrow a sky treatment from one variation and a foreground treatment
from another. The lab looks for a single mathematical rule that produces
both. Each mark gives it examples of the colors you want at those locations.
That rule can travel to a second picture without a painted mask.

![A synthetic sunset in Field Lab with two bands of painted examples and the grid of variations.](images/field-lab.png)

1. Select a regular raster layer. Choose **Effects → Custom Pixel Filter… → Field Lab…**.
2. Click a numbered tile or press **1–9**. The large view shows the selected formula.
   The columns show how far the pattern departs from the source brightness.
   The lower rows have more variation between neighboring samples. A dim empty
   cell means the search found no example in that range.
3. Drag across part of the sky in the large view. Choose another tile and
   drag over the foreground. The small inset shows both requests. For a
   region that should stay close to the original, check **Source** and brush
   there. Right-drag to erase, or press **Ctrl+Z** to undo the last mark.
4. Optionally choose **Suggest spot**. A ring shows a region where leading
   formulas disagree. Compare tiles while the ring stays in place. Choose
   **Mark spot** to add the currently displayed colors inside the ring.
   Existing marks in the ring are protected. You can also ignore the ring
   and paint anywhere.
5. Choose **Evolve** to breed from your selection. **New grid** starts a
   new population with the same marks. The lab selects its highest scoring
   tile. Lower sample error means a closer match on the marked pixels.
   Check the rest of the picture, too. **Back** restores the previous grid
   and its marks. **Clear** removes all examples.
6. Choose **Use formula** to return to the [formula editor](../CUSTOM-PIXEL-FILTER.md).
   Adjust **p** for effect strength, **q** for the balance between the two
   pigments, and **t** for contrast. Wait for **Preview ready**. Check details
   on the canvas at full size. Choose **Save preset…** for a reusable
   `.gmppixel` file, **Apply** for a single undoable edit, or **Cancel** to
   leave the document as it was.

The grid samples the active layer at up to 96 pixels on its long side.
The large view inspects up to 384 pixels along that edge and switches
to the sample grid while you paint. Small details can disappear or alias. A selection limits the final edit.
The search sees the entire active layer, including pixels outside the
selection. A source mark is a preference, so use a selection to protect
pixels exactly. Transparent samples have no influence on the score.

The lab keeps up to 24 mark snapshots and eight previous rounds in memory.
Closing it discards those examples. Presets contain only formulas and three
slider values. No search state is added to a project. If the lab button is
disabled, try a smaller copy. The editor limits the work per image and
large layers restrict how complex a formula the lab can try.
