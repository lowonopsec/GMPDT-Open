# GMPDT plugin SDK v1

Use the starter to build C# filters and image generators for GMPDT. A package can contribute several effects. The editor builds the controls from their definitions and handles previews, selection clipping, alpha lock, and undo. Effects that opt in can also be used non-destructively on a layer or adjustment layer. MCP clients can discover and run the same effects without using the mouse.

The current first-party SDK and starter are distributed under
[GPL-3.0-or-later](../PluginSdk/LICENSE). If you copy starter code or
distribute a plugin using the current SDK, review your distribution
obligations. Previously distributed MIT copies retain that permission;
see [licensing and provenance](LICENSING.md).

## Build and try the starter

Get the matching source from https://github.com/lowonopsec/GMPDT-Open and keep
`PluginStarter/` beside `PluginSdk/`. The unified editor doesn't require a
separate starter ZIP. Install the .NET SDK specified in `global.json`. The starter
targets .NET 8 for compatibility with existing SDK consumers.

From the repository root, publish the example to a fresh output directory on
Windows or Linux (no PowerShell required):

```sh
dotnet publish PluginStarter/PaintClone.Example.csproj -c Release --self-contained false -o .plugins/example.starter
```

If you copy the starter outside the repository, build against the SDK DLL
shipped beside the editor executable in the build you target. Either copy
`PaintClone.PluginSdk.dll` beside the starter project or specify its full path:

```sh
dotnet publish PaintClone.Example.csproj -c Release --self-contained false -p:PaintCloneSdk="/path/to/installed/GMPDT/PaintClone.PluginSdk.dll" -o .plugins/example.starter
```

An explicit `PaintCloneSdk` path takes precedence. If it is incorrect, the build
reports `GMPDTSDK001` instead of silently building against a different SDK.
This reference is for compilation only: leave the SDK DLL out of the published
plugin package. The running editor supplies the contract.

The installable folder is `.plugins/example.starter`, not the source folder.
Alternatively, from **inside** `PluginStarter/` (or an extracted legacy starter
ZIP with its SDK assembly), run this PowerShell script:

```powershell
.\Build-Plugin.ps1
```

The script prints its own package folder and plugin ID. In the **unified Windows/Linux editor**, open **Settings → Plugins → Manage Plugins… → Open Plugins Folder** to find your catalog. On Windows this is `%LOCALAPPDATA%\PaintClone\Plugins`; on Linux the button shows the location for the running account. Keep the whole published package together.

1. Use **Settings → Plugins → Install Plugin From Folder…**, or copy the package into a direct child of the displayed catalog and click **Detect Plugins**. Installing does **not** grant approval. Detect can reload previously approved code.
2. Use **Details** beside the package to inspect its folder, API, assembly, entry type and status without changing approval. This reports catalog metadata, not a publisher or safety check.
3. Confirm you trust the author, source and dependencies. In **Manage Plugins…**, check the package, read the code-execution warning, then click **Apply**. Look under **Effects → Example Plugin** for the starter's tint and checkerboard. Reopen **Manage Plugins… → Details** to see any load or render error. For loaded packages, compare the menu paths, stable IDs and live-layer support. The starter registers `example.starter/tint` (filter with live layers) and `example.starter/checker` (generator).
4. Rebuilt, updated or otherwise changed packages need fresh consent, even if their ID and version text stayed the same. **Detect Plugins**, review the new contents, check the package and **Apply** again. **Apply** saves only the checkboxes you changed. **Detect Plugins** refreshes the other rows and keeps a staged enable only for the exact files you reviewed. Older saved ID-only approvals are not carried forward. Unchecking a package and clicking **Apply** prevents future loads; restart GMPDT to end the current session of previously loaded code. Launch with `--no-plugins` to bypass discovery and execution during recovery.

A .NET plugin runs **inside GMPDT with the current user's permissions**. The approval records a fingerprint of that exact package; it neither verifies the author nor sandboxes trusted code. Do not enable untrusted downloads. The MCP bridge may run installed effects but cannot install or authorize plugin packages.

Developers testing the **archived WinForms editor** can explicitly opt into a separate local package at launch:

```powershell
$editor = 'C:\path\to\GMPDT.exe'
$root = Join-Path $PWD '.plugins'
& $editor --enable-mcp --plugins-dir "$root" --enable-plugin example.starter
```

These developer overrides are not implemented by the unified editor. In WinForms a session opt-in covers the current build only; after rebuilding, restart with the same explicit command to test the new build. Use normal **Manage Plugins** approval for the unified editor.

## Package layout

```text
Plugins/
  example.starter/
    plugin.json
    PaintClone.Example.dll
    PaintClone.Example.deps.json
    other dependency files, when required
```

Package folders are direct children of the plugin root. Keep the .NET publish output together, including its dependency metadata. Build a framework-dependent class library and reference the host's `PaintClone.PluginSdk.dll` with `Private="false"`. The starter uses the SDK project beside it or the SDK assembly in an extracted starter ZIP.

```json
{
  "id": "yourname.example",
  "name": "Your Example",
  "description": "A short description for the plugin manager.",
  "version": "1.0.0",
  "apiVersion": 1,
  "assembly": "YourExample.dll",
  "entryType": "YourExample.MyPlugin"
}
```

Use a lowercase reverse-domain-style ID such as `yourname.image-tools`, using at least two dot-separated segments starting with lowercase ASCII letters. After each first letter, lowercase ASCII letters, digits and hyphens are allowed. Keep the ID within 96 characters. `assembly` is the DLL filename. `entryType` is the fully qualified name of a public class with a parameterless constructor implementing `IPaintClonePlugin`. Implement `Register(IPluginRegistrar registrar)` and call `registrar.AddEffect(definition, render)` for each entry. Define up to 64 effects per package and up to 12 controls per effect.

## Render contract

- `EffectDefinition` takes a lowercase local ID, display name, one menu category, a short description, and parameter definitions. Set `Kind` to `EffectKind.Generator` if the effect creates pixels from scratch. A filter normally reads the input. Both produce an image with the input dimensions.
- `EffectParameter.Integer` and `.Number` create sliders. `.Choice` creates a dropdown and passes a zero-based index to the renderer. `.Color` creates a picker and passes a signed ARGB integer stored in a `double`. Parameter names are unique within each effect. A control named `Seed` with integer bounds gets the editor's randomize button.
- The renderer receives width, height, read-only source pixels, ordered values, and a cancellation token. Fill every pixel of the separate output buffer before returning. Pixels are row-major `0xAARRGGBB` with straight alpha. A 1×1 image is valid. Do not retain the buffers after returning.
- Check cancellation at least once per row or tile and regularly inside expensive stages. The editor can call renderers off the UI thread. Use local state and deterministic output for a given input and seed. If you parallelize, write to disjoint ranges. The SDK leaves CPU SIMD and plugin-owned GPU dependencies available to plugin authors. The starter runs on the CPU.
- Set `SupportsLiveLayers: true` only for effects fast and predictable enough to run during document compositing. Keep the ID and parameter order stable for saved editable effects. For incompatible revisions, add a new effect ID. Missing or failing plugin effects are bypassed while rendering editable layers. Their settings are retained in OpenRaster so a compatible plugin can restore the appearance. Rasterized effects are ordinary image pixels.
- SDK v1 covers same-size raster filters, generators, and opt-in layer effects. GMPDT's existing MCP tools can chain them with layer, selection, gradient, text, and export commands to automate larger workflows.

## Test with AI or scripts through MCP

In your MCP client's stdio configuration, use the full path to `mcp/GMPDT.Mcp.exe` (Windows) or `mcp/GMPDT.Mcp` (Linux) as the command. If multiple GMPDT instances are open, pass `--pid` and the development instance's process ID as arguments. The editor must run with `--enable-mcp` or have **Settings → Automation → Enable local MCP control** checked.

```json
{
  "mcpServers": {
    "paintclone": {
      "command": "C:\\path\\to\\mcp\\GMPDT.Mcp.exe",
      "args": ["--pid", "12345"]
    }
  }
}
```

The bridge also works directly in PowerShell. Run the following from the Windows package's `mcp/` folder with a disposable editor session. Use the returned `id` for custom effects. Omitted named parameters use defaults. Choice labels and hex colors are accepted. A complete ordered `values` array also works.

```powershell
.\GMPDT.Mcp.exe --pid 12345 call list_plugins
'{"pluginId":"example.starter"}' | .\GMPDT.Mcp.exe --pid 12345 call list_effects -
'{"width":128,"height":128,"name":"Plugin smoke test","transparent":false}' |
    .\GMPDT.Mcp.exe --pid 12345 call new_image -
'{"effect":"example.starter/tint","parameters":{"Tint":"#FF6633","Strength":0.75,"Mode":"Mix"}}' |
    .\GMPDT.Mcp.exe --pid 12345 call apply_effect -
'{"x":0,"y":0}' | .\GMPDT.Mcp.exe --pid 12345 call sample_pixel -
'{"action":"undo"}' | .\GMPDT.Mcp.exe --pid 12345 call history -
```

In an MCP client, `get_preview` returns the canvas image. Use `sample_pixel` for exact color assertions. Use `set_layer_effect` or `set_adjustment` to test compatible effects non-destructively.

## Prompt to give another AI

> Build a GMPDT SDK v1 plugin for **[describe the effect and desired look]**. Read AGENTS.md and PAINTCLONE-PLUGIN-SDK.md. Start from ExamplePlugin.cs, update plugin.json, and choose a unique package ID. Expose controls for **[settings with ranges and defaults]**. Keep the source alpha unless the effect explicitly changes transparency. Use the supplied render buffers, check cancellation, and avoid external services. Run Build-Plugin.ps1. If GMPDT MCP is available, use a separate development editor to verify registration, run the effect on a disposable image, check a pixel or preview, and verify undo. Return the source, the package folder, a test result, and the effect ID.
