# PaintClone plugin starter

Read PAINTCLONE-PLUGIN-SDK.md before changing this project. Target .NET 8. In the source tree the starter references the adjacent PluginSdk project. In a standalone starter, compile against the target editor’s PaintClone.PluginSdk.dll (beside the project or via -p:PaintCloneSdk); don't redistribute that DLL in the installable package. Use the starter's renderer signatures and register effects with stable IDs.

- Update plugin.json so the package ID, assembly filename, and fully qualified entry type match the project.
- Keep processing deterministic and cancellation-aware. Preserve alpha when the effect should leave transparency intact.
- Run Build-Plugin.ps1. If you can use the local PaintClone MCP bridge, verify list_plugins, list_effects, apply_effect, sample_pixel or get_preview, and undo in a disposable document.
- Report the package folder, the stable effect IDs, and any tests you could not run.
