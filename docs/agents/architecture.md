# Architecture and program internals

Read the [repository instructions](../../AGENTS.md) first. Paths and command examples below are relative to this repository root unless another working directory is specified. Builder CLI and self-test commands run from the builder root.

For execution and exporter workflows, also read [Development](development.md); for verification and test pitfalls, read [Testing](testing.md).

## Repository layout

| Path | What |
|---|---|
| `Scripts/UI` | Menu bar, editor panels (`EditorPanel/EditorPanels`), placers and terrain modifiers, camera, debug console, guide panel (`Guide`) |
| `Files/guides` | The guides of the program (Markdown, see `wiki/Core-Guides.md`). Keep them up to date when the workflows they describe change |
| `Scripts/CityElements/Logic` | Roads, intersections, patches, building lines, mesh instances, custom elements, city properties |
| `Scripts/CityElements/Geometry` | Mesh generators driven by the core's type definitions |
| `Scripts/CityElements/Types` | Core JSON type loading (`TypeParser`, `Parsers/TypeInheritance.cs` for `extends`) and runtime types |
| `Scripts/RuntimeCalculator` | Expression parser/evaluator, Lua scripting |
| `Scripts/IO` | Save/load, export, import, settings |
| `Scripts/History` | Undo/redo (`UndoManager`); core-owned scenarios use the developer test runner |
| `Scripts/Api`, `Scripts/Operations` | Scripting API (JSON commands, `CommandDispatcher`, `CityApi.*`) and the operations shared by the API and the editor; core-owned API scenarios use the developer test runner |
| `Scripts/Testing`, `Tests` | Generic core-test loader and contract; developer-only shared test support and runner regressions |
| `Scripts/Cli` | Command line (`-- <command>`), see `wiki/Command-Line.md` |
| `Scripts/Mcp` | MCP server (stdio and in-editor HTTP), see `wiki/MCP-Server.md` |
| `Scripts/Rendering` | Offscreen `CityRenderer`, view toggles, selection outlines |
| `Scripts/GameEngine.cs` | The only place that talks to Godot directly, including the coordinate conversion |
| `ExpressionParser/` | ANTLR grammar. The generated C# is **not tracked**: run `compile.bat` with `antlr-4.13.2-complete.jar` after every grammar change (output goes to `CustomPackages/expressions-antlr4`) |
| `Files/cores/<Core>` | Installed cores, each its own git repo (gitignored here) |
| `Files/common/<Core>` | User-provided stock game assets (gitignored) |
| `Files/python` | Python side of the program (server, `citybuilder` scripting package) |
| `python/` | Bundled embeddable Python (gitignored, runtime) |
| `wiki/` | Documentation, published to the GitHub wiki |
| `addons/terrain_3d` | Terrain3D addon (`setupDependencies.ps1`/`.sh` restores it) |

Runtime files created in the project folder when running from the editor (gitignored): `settings.json` (program settings: `LastCity`, Python, MCP settings; **not** in app_userdata), `pythonLog.txt` (Python errors), `python/`.

## Coordinates

See the [coordinate conventions](../../AGENTS.md#coordinates) in the entry file.

## Program internals worth knowing

- **Top-level nodes:** `GetParentNode3D()` returns null for a `TopLevel` node (`LineRenderer`, `RoadSplitLine`), so walk up with `GetParent() as Node3D`.
- **Update loop:** the UI never regenerates elements directly. Edits change state and mark dirty, and `ElementManager` rebuilds once per frame after every other node.
- **Freed before `_Process`:** input runs before the physics step, which flushes the delete queue, so an element a button or key deleted with `QueueFree` can already be freed when `_Process` runs in the same frame. `ProcessUpdate` must call `Cleanup` before touching the element lists, and an exception before `worldChanged` resets repeats every frame. To test this, delete from an `await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame)` continuation.
- **Renderer** (`Scripts/Rendering/CityRenderer`): a SubViewport sharing the main World3D. Render layer bit 17 (`GameEngine.Camera.RenderOnlyLayer`) is hidden from the editor camera, and bit 18 is the gizmo. During a render it forces the best LOD, suspends cull distances and points Terrain3D at the render camera.
- **MCP:** the HTTP server is hand-written on a loopback `TcpListener` (HttpListener would need a URL ACL), default port 7810, Bearer token, settings `mcpServerEnabled/Port/Token`. stdio `mcp` handles messages sequentially. `script_run` must not go through the dispatcher (deadlock), so it uses `ApiHost.RunOnMainThread`.
- **Custom elements** (generic element types defined by the core, not necessarily low-level representations: e.g. the MM2 decals, trains and bridges): core folder `elements/customElements/<type>/`, save key `customElements`, API kind `customElement`, preset/reference/converter prefix `customElement/<type>`. They used to be called "low-level elements": cities saved before the rename (`lowLevelElements`, `lowLevel` references, `lowLevel/<type>` preset categories) are still read. Don't confuse them with the `customCityProperties` parameter type (`customCityPropertiesType`, types in `elements/customCityPropertiesTypes/`), the nested parameter groups of the city properties (formerly `customElement`/`customTypes`). Converted roads/intersections become hidden `ghost`s whose references resolve to their replacements at export. The generic mechanism is in `wiki/Core-Custom-Elements.md`, the core specifics in its README and [agent instructions](../../Files/cores/MidtownMadness2/AGENTS.md), and its exporter documentation ([The PSDL exporter](../../Files/cores/MidtownMadness2/docs/exporter.md)).
- **Generators** (`Scripts/IO/GeneratorCatalog.cs`, `Scripts/Operations/Generation.cs`, `wiki/Core-Generators.md`): core Python scripts (`generators/<name>/`) run in the background when an element's converter-style input (without its geometry) changed and stayed stable for 0.5 s. They write into `<temp>/km2cb_generated/<city hash>/` (wiped by `EraseCity`), never the city. Their values are runtime only (`ctx.generated`, `elements.get` `derived`), not saved or undone, and a new result rebuilds the element through `CustomElement.InvalidateGenerated`. Exporters make the real files themselves. Name the files by content: the mesh/texture caches are keyed by path. `PathHelper.FindInFolders` passes absolute paths through, and a PKG outside the search roots finds its textures in the same-named folder of each root.
- **Extras** (`Scripts/CityElements/Geometry/ElementExtras.cs`, `wiki/Core-Extras.md`): the `extras` of road and intersection types, Lua functions run after the element's rebuild while their condition is true. Their meshes go in an `Extras` child that is not the element's first mesh, so they are not exported with it or picked, and their `export` tables go to `fields.extras`. Roads rebuild before intersections, and an intersection change rebuilds its roads (`RecalculateSize`), so each side can read the other. The `enabledWhen` of the ui.json fields shares `CoreElementTool.Evaluate` with the converters.
- **Intersection algorithms** (`Scripts/CityElements/Types/IntersectionAlgorithms.cs`, `IntersectionGenerator.Scripted.cs`, `wiki/Core-Intersections.md` "Generation algorithms"): an intersection type's `settings.json` `algorithm` names a Lua algorithm of the core's `intersectionAlgorithms.json` (`size` hooks into `Intersection.RecalculateSize` before the crosswalks are added, `generate` replaces the whole `IntersectionGenerator.RebuildMesh`: meshes with their `partsInfo`, anchor lines, sidewalks, `export` as `fields.algorithmData`). No roads through such intersections; seamless and geometry-less ones keep the built-in paths; a failing script builds the intersection empty. The MM2 roundabouts use it.
- **Prefabs / copy and paste** (`Scripts/Operations/Prefabs.cs`, `ElementPlacer.PrefabPlacer`, `CityApi.Prefabs.cs`, `wiki/City-Elements.md` "Prefabs"): a prefab is the element arrays of a city file with references as array indices, captured with `ElementSnapshot.Capture*` and recreated with `CreateSkeleton` + `Apply` and an `ElementSnapshot.Resolver` (the indices instead of registry ids). Saved prefab files and their migration (through a temporary city folder) are the next phase, not done yet.
- **Core view toggles:** core `settings.json` `viewToggles`, stored in the city `preferences.json` as `viewToggle.<name>`. Core settings must not be read before a city is loaded (that once cached the wrong settings and broke `.tex` decoding).
- **Spline values:** the values of a road's spline are in its `instanceState` (presets neither store nor change them), with initial values in the road type's `settings.json`. A road created in the editor copies them from `PresetManager.lastRoadInstanceState`, set by `RoadPlacer`; API roads always use the defaults. Curves get both states merged (`SplineCurves.ForRoad`). Terrain patches have no presets and no instance state.
- **Terrain3D** snaps heightmap imports to its region grid; the region size is `min(256, resolution/2)`.
- An exactly vertical physics ray on an edge of the Terrain3D heightmap cells can miss the terrain (Godot physics: whole coordinates at negative X near the origin, where the snapped clicks are). `DoRaycast` and `TryProjectPoint` retry vertical rays a little off the edges (`IntersectVerticalRay`); raw vertical `IntersectRay` calls need the same.
- Forward+ wireframe works without `RenderingServer.SetDebugGenerateWireframes` (needed only on the Compatibility renderer).
- Graphics settings (`renderingMode`, `shadowsEnabled`, `propsCullingDistance`) are global, in `settings.json` (Settings→Preferences→Graphics). Local paths and the ground overlay stay per city in `preferences.json`.
