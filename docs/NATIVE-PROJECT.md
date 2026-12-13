# Save a GMPDT project with edit history

Use the default **GMPDT Project (.gmpdt)** format in **File → Save As…** to keep your editable layers,
the available undo and redo history, and your drawing timelapse in one file.
Reopen it through **File → Open** and keep working, undo earlier edits, or use
**Studio → Timelapse → Export Timelapse…** to make a GIF. You need at least
two recorded frames to export. Pausing recording does not erase earlier footage
and opening a project does not add an extra frame.

Older edits that have already fallen out of Undo cannot be recovered. Recording
also has a frame and size budget and thins older footage on long projects.
The ordinary layered editor's [OpenRaster size limits](user-guide/layers-and-effects.md#opening-and-saving-large-openraster-projects)
also apply to the current artwork in a native project.
Converting an existing .ora preserves any timelapse it already contains, but
cannot bring back undo history discarded in a previous session.

Use OpenRaster (.ora) or PSD when exchanging editable layers with another
editor. Share an exported PNG or a GIF instead of the project if you do not
want to include undoable edits or unreleased versions of your artwork.
This format is for the standard editor; .gmpanim and .gmp16 remain the
separate editable formats for animation timelines and the 16-bit workspace.

## Format version 1

The file is a ZIP container with MIME `application/x-gmpdt-project` and
`gmpdt/project-version` set to `1` followed by a newline. It reuses GMPDT's
OpenRaster layer data and PNG timelapse entries, with a versioned
`gmpdt/history.bin` for the undo/redo state. The reader checks the version before
loading layers, enforces archive and history limits, and never extracts entries
to the filesystem. The save operation replaces the original only after the
whole archive has been written and closed.
