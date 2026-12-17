# GMPDT MCP integration

GMPDT.Mcp is a local stdio JSON-RPC 2.0 bridge. It forwards requests to a running editor through a current-user-only Windows named pipe or Unix domain socket. The editor must be enabled through **Settings → Automation → Enable local MCP control** or started with `--enable-mcp`. The bridge can connect automatically when exactly one enabled editor is running from its own directory. Add `--pid <editor-pid>` for a particular window or separate build folders. Exit the client or turn off local MCP control when done.

## Avalonia (Windows and Linux)

Start the editor with `--enable-mcp` or check **Settings → Automation → Enable local MCP control**. It is
off by default, and switching it off stops accepting calls. Pass the editor's PID explicitly to
the same stdio bridge on either OS. For example, once the editor is open:

```bash
dotnet build Mcp/PaintClone.Mcp.csproj -c Release
dotnet Mcp/bin/Release/net10.0/GMPDT.Mcp.dll --pid 12345 call get_state # replace 12345 with the editor PID
```

The bridge publishes the canonical tool schema, and Avalonia routes the commands listed below.
`detect_plugins` uses the same trusted refresh as the desktop plugin manager; it does not install or
authorize packages. Routing is not a guarantee of option-level parity with WinForms. See [the port's implemented subset](LINUX-PORT.md#known-limitations) and
[parity ledger](WINFORMS-PARITY.md). In particular, `get_preview` renders the **committed** composite;
use `get_state` for pending edit state. MCP tests do not exercise native clipboard, drag and drop,
file picker or window focus behavior.

`dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release --filter FullyQualifiedName~McpBridgeParityTests`
launches the production MCP executable against a disposable headless editor, by explicit PID, with
no discovery of the user's editor. It exercises protocol and schema listing, opt-in and PID isolation,
and representative editing, undo, preview, effect and palette workflows, and temporary file round
trips. Separate headless editor tests exercise the command handlers in more detail.

## Qoder IDE and CLI

In Qoder IDE, open **Settings → MCP → My Servers → Add**. Paste the configuration below, save, open a project, and use Agent mode. The JSON format also works in the Qoder CLI MCP settings. The command is the bridge executable. Start `GMPDT.exe` separately. [Qoder IDE MCP settings](https://docs.qoder.com/user-guide/chat/model-context-protocol) · [Qoder CLI MCP setup](https://docs.qoder.com/cli/mcp-servers)

```json
{
  "mcpServers": {
    "gmpdt": {
      "command": "C:\\Tools\\GMPDT\\GMPDT.Mcp.exe",
      "args": []
    }
  }
}
```

For scoped CLI registration use `qoder mcp add gmpdt -- "C:\Tools\GMPDT\GMPDT.Mcp.exe"`. The bridge commands below are also useful for testing independently of an MCP client.

```powershell
.\GMPDT.Mcp.exe list
.\GMPDT.Mcp.exe call get_state
'{"width":512,"height":512,"transparent":true}' | .\GMPDT.Mcp.exe call new_image -
'{"maxSize":512}' | .\GMPDT.Mcp.exe call get_preview -
```

## Editing workflows

- **Layered effects** · Inspect the active tab with `get_state`. Use `edit_layers` to duplicate a raster layer, find a stable effect ID and its parameters with `list_effects`, then call `apply_effect`. Use `get_preview` to inspect the merged image and `history` with `action: "undo"` to undo.
- **Programmatic artwork** · Start with `new_image`, use `add_layer` and `paint_stroke`, then `save_as` with a fully qualified local path to a file you own. Use the .ora extension to preserve layers.
- **Plugin development** · Compile the [starter plugin](PAINTCLONE-PLUGIN-SDK.md), approve it in the editor, then verify with `list_plugins` and `list_effects`. Rescan from the plugin manager or through `detect_plugins`. Enable executable plugins only from the editor.

For gradient stops, supply strictly increasing integer percentages starting at 0
and ending at 100, each with a `color` in `#RRGGBB` or `#AARRGGBB`. Choose
`spread` (`clamp`, `repeat`, `mirror`), `reverse`, or `opacity` (0–100).
Use either `stops` or the legacy `first` and `second` colors. To revise a
staged MCP gradient, call `draw_gradient` again with its full settings.
`finish_edit` commits the draft once; `cancel_edit` leaves committed pixels unchanged.

For rotation, `degrees` is an absolute clockwise angle around the center of the
unrotated bounds, from -360 to 360. In `set_placement`, omit it to preserve the
current angle, or pass 0 to reset it.

### Timeline add-ons and Brush Lab assets

- **Plug-in effects:** `animate_effect` accepts a plug-in effect ID from
  `list_effects` only with `plugin: true`. The plug-in must already be approved
  and enabled in the editor. The call never installs or approves a plug-in.
- **Line Boil:** `animation` with `action: "line_boil"` appends a loop from the
  active canvas or an explicit timeline `index`. Adjust `count`, `fps`, `amount`,
  `wavelength`, `seed`, or `outline`; the desktop frame and pixel caps also apply.
- **MP4/WebM:** `action: "export_video"` takes a local `path` and optional
  `audioPath`. It uses FFmpeg from PATH, does not accept an executable path,
  and refuses overwrites unless approved in the call. Poll `video_status` or
  request `video_cancel` with the returned `jobId`.
- **Brush Lab:** `brush_lab_assets` inspects or edits tip, material stack, and
  paper texture. It protects factory presets by saving custom copies. Request a
  separate copy with `saveAs`; an export does not overwrite by default.
  `preview_brush` returns the desktop brush swatch or a disposable pressure-aware test pad without editing artwork.
  Pass `custom: true` for a custom preset or `custom: false` for a factory preset
  together with `name` when a name is shared. These selectors also work with
  `select_brush`, `get_brush_settings`, `update_brush_settings` and `brush_lab_assets`.
  Bare names keep factory-first compatibility; editing a factory brush never replaces a same-named custom preset.

## Protocol, errors and trust

- UTF-8 and one JSON-RPC message per line on stdin and stdout. The bridge advertises MCP versions 2025-11-25, 2025-06-18, 2025-03-26 and 2024-11-05, preferring the requested advertised version. Use `initialize`, `notifications/initialized`, and then `tools/list`.
- Ids can be strings or numbers and are echoed. Notifications get no reply. Syntax, request and argument errors use JSON-RPC error responses. An editor or pipe failure during a valid tool call returns MCP content with `isError: true`.
- Normal results are text blocks containing JSON. `get_preview` returns an MCP image block with PNG bytes encoded as Base64. The CLI `call` exposes the editor JSON response directly.
- Stdio request frames and pipe requests are limited to 2,000,000 characters. An oversized stdio frame ends that bridge session. Pipe reads have a 10-second request deadline. A bridge call waits up to five minutes for the editor reply. A timeout does not establish that the requested mutation was cancelled.
- The current-user-only pipe is a local transport. Any same-user program able to reach it can act with editor capabilities while enabled. File tools require an absolute path. On Windows they accept ordinary paths on local drives, not UNC paths, mapped network drives, devices or alternate streams. On Linux an absolute path may refer to a mounted filesystem. These checks do not confine operations to a folder: files reachable through links or other local aliases remain in the trust boundary. See [security policy](../SECURITY.md).

## Tool reference

[Mcp/tools.json](../Mcp/tools.json) is the canonical schema, with types, bounds, enum values and tool annotations. The command names and required top-level arguments follow.

| Tool | Required arguments | Purpose |
| --- | --- | --- |
| `get_state` | — | Read tabs, active tool, layers, pending canvas edit, and undo history. |
| `get_preview` | — | Render the committed composite to a PNG image for visual inspection. |
| `sample_pixel` | x, y | Read a committed pixel as #AARRGGBB. Coordinates are image pixels. |
| `new_image` | dimensions or preset | Open an editor preset or explicit canvas size, with optional background, DPI, and orientation. |
| `open_image` | path | Open a local image, OpenRaster, or supported layered 8-bit RGB PSD file in a new tab. |
| `select_tab` | index | Activate a tab using its zero-based index. |
| `close_tab` | index | Close a tab without prompting. Dirty or pending work requires discard=true. |
| `add_layer` | — | Create a transparent layer above the active layer. |
| `select_layer` | index | Select a layer by zero-based index from the bottom of the stack. |
| `set_layer` | — | Set active layer name, opacity, visibility, or blend mode. |
| `place_image` | path | Stage a local image on the active layer or a new layer. Supports `degrees`; `finish` defaults to false. |
| `set_placement` | x, y, width, height | Move and resize a pending image, shape, or selection using image-pixel bounds. Image and selection drafts support optional `degrees`; image placements support optional resampling. |
| `finish_edit` | — | Commit the pending canvas edit in one undo entry. |
| `cancel_edit` | — | Discard the pending canvas edit without changing committed pixels. |
| `draw_text` | x, y, text | Draw text at an image position; set finish=false to leave it active on the canvas. |
| `draw_shape` | shape, x, y, width, height | Draw an editable geometric shape; use fill 0 for outline, 1 for fill, or 2 for both. finish defaults to true. |
| `paint_stroke` | points | Paint an undoable path through the supplied points using the brush engine. |
| `draw_gradient` | start, end | Draw a gradient with two colors or 2–16 stops. Modes 0 linear, 1 reflected, 2 diamond, 3 radial, 4 angular, 5 square. Pass `finish=false` to stage an editable draft. |
| `list_plugins` | — | List discovered PaintClone plugins, load or render errors, supported SDK version, and registered effect IDs. |
| `list_effects` | — | List stable effect IDs, descriptions, live-layer support, parameter names, choices, ranges, and defaults. |
| `apply_effect` | effect | Apply an effect to the active layer. Use the ID from list_effects. Provide named parameters or a complete ordered values array. Returns changed=false for a pixel-identical result. A changed result makes one history entry and updates Repeat Last Effect. |
| `history` | action | Undo or redo one change on the active tab. Returns `index`, `changed` (whether history stepped), `canUndo` and `canRedo`. Pending layer opacity/blend changes and brush strokes are handled like the keyboard shortcut. Finish or cancel a pending gradient, shape or other canvas draft first. |
| `save_as` | path | Save a local .ora or supported layered 8-bit RGB .psd, or export PNG, JPEG, BMP, GIF, TIFF, WebP, ICO, AVIF, JPEG XL, QOI, TGA, JPEG 2000, or DDS. Raster exports flatten multilayer documents. Existing files require overwrite=true. |
| `update_text` | — | Edit the contents or position of an active text draft. |
| `select_rectangle` | x, y, width, height | Replace the current selection with a rectangular selection. |
| `clear_selection` | — | Remove the current selection. |
| `transform_selection` | x, y, width, height | Stage a move, copy, or resize of selected pixels or the selection outline. Supports `degrees` for both pixels and the selection outline. |
| `resize_canvas` | width, height | Resize the canvas anchored at its top-left corner, without scaling pixels. |
| `get_palette` | — | List swatch names, palette positions, and colors. |
| `list_palettes` | — | List the default, professional, full-size, and imported palettes available in the Colors panel. |
| `select_palette` | id | Select a palette by the id returned from list_palettes. |
| `load_palette` | path | Load a palette file into the Colors panel. Append is optional. |
| `save_palette` | path | Export the active palette by the file extension. |
| `use_swatch` | index | Set the primary or secondary color from a swatch, preserving its opacity. |
| `load_brush` | path | Import a local image tip or PaintClone JSON brush preset. |
| `select_brush` | name | Choose a factory or loaded custom brush. Pass the `Name` and optional `custom` flag from `list_brushes` as `name` and `custom`. |
| `set_adjustment` | effect | Add or update an editable effect layer for the stack below it. |
| `set_layer_effect` | — | Apply an editable effect to only the active layer, or remove it. |
| `edit_text_layer` | — | Open the current editable text layer for update_text, finish_edit or cancel_edit. |
| `edit_vector_layer` | — | Open the current vector shape layer for editing and placement. |
| `warp_layer` | points | Stage a warp from 9 (mesh) or 4 (perspective) destination coordinates; row-major order. |
| `export_layer_png` | path | Export the raw active layer with transparency. |
| `export_cmyk` | path | Export the committed composite as a generic CMYK TIFF. |
| `place_qr` | text | Generate a local QR code and place it on a new layer using the draft workflow. |
| `resize_selection` | radius | Expand or contract the current selection radius in pixels. |
| `get_editor` | — | Inspect `toolId`, tool name, brush settings and colors. `toolCommands` lists stable `id`, display `name`, and direct `shortcut` (empty if unassigned or reached only by cycling). The original `tools` name list is retained. |
| `set_editor` | — | Use a stable ID like `{"tool":"tool.picker"}` or an existing name like `{"tool":"Color Picker"}`. Search the same ID with **Find Command**. Optional `brushSize` (0.25–500), `hardness` (0–100), `primary` and `secondary` are validated before switching. Omit size to restore the tool’s remembered brush or eraser width. |
| `list_brushes` | — | List built-in and loaded custom brushes; Anime / VN entries include collection and useCase. Pass `Name` as `name`; use the `custom` flag when names collide. |
| `detect_plugins` | — | Rescan the installed plugin catalog and reload enabled packages. Does not install or authorize code. |
| `edit_selection` | action | Select all, invert, fill, or erase selection. Fill and erase return changed=true only when active-layer pixels changed and an undo entry was added. |
| `edit_image` | action | Resize the image with a choice of resampling, crop to a selection, flip, rotate, or flatten. |
| `edit_layers` | action | Operate on the active layer. Changes are undoable. |
| `timelapse` | action | Inspect, record, pause, or export the active document timelapse as an animated GIF. |
| `add_screentone` | — | Add a dot screentone layer, clipped to the current selection. Optionally set `color`, `spacing`, and `dotSizePercent`. |
| `comic_page` | — | Create an A5, US comic, or web portrait page with an editable panel grid. |
| `comic_panel_layout` | action | Preview, commit, or cancel a panel split on the same document. Commit adds one undo step. |
| `manuscript_guides` | — | Set or toggle the screen-only manuscript guides. |
| `get_brush_settings` | — | Inspect settings for the active or named preset; optional `custom` disambiguates a name. |
| `update_brush_settings` | settings | Save a settings patch. Factory brushes become custom copies; custom brushes update in place. |
| `load_brush_pack` | path | Import a local GMPDT brush pack as new custom presets without replacing existing ones. |
| `animation` | action | Inspect and edit the timeline, manage editable projects, animate built-in effects, or export GIF/APNG. See the schema for per-action arguments. |
| `copy_brush_materials` | sourceName | Copy material components from an installed brush to a new custom preset. If source names collide, pass the `custom` flag from `list_brushes` as `sourceCustom`. The reply includes the resolved source origin. Without the flag, the factory preset takes precedence. |
| `comic_project` | action | List or organize pages, save a new native comic project, or open pages without closing existing tabs. |
| `export_comic_print` | path | Export a DPI-tagged PNG of the trim, full canvas, or safe area; overwrite is off by default. |
| `brush_lab_assets` | action | Inspect, import, edit or export the active or named brush’s assets. |
| `preview_brush` | — | Return the desktop preview swatch for the active or named brush. |
