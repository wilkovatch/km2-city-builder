# Scripting API

The scripting API loads, reads, edits and exports cities without the mouse tools and editor panels. It is the base for command line and Python scripting, which talk to it with JSON commands. Everything the editor can do to a city can be done through it, in the same steps: a road is drawn point by point, a terrain patch gets its points as if they were clicked, a parameter is set like in its field, and so on.

## Layers

```
 scripts (JSON) ──▶ Api.CommandDispatcher    queue, method table, JSON conversions
						  │
						  ▼
 editor panels ──┐   Api.CityApi             references, validation, undo steps, updates
 and tools       │        │
				 └────────┴──▶ Operations.*  the editing logic, without UI
									│
					ElementManager, elements, presets, undo manager, IO
```

| Layer | Folder | Purpose |
|---|---|---|
| Operations | `Scripts/Operations` | The editing logic of the editor panels and placers (`RoadDrawing`, `Roads`, `Intersections`, `TerrainPatches`, `TerrainPoints`, `BuildingLines`, `GroupTransform`, `Properties`, `Anchors`, `Meshes`, `Props`, `States`, `Presets`, `Builtins`, `Terrain`, `City`, `CityFiles`). The panels and placers call it too, so the API can't behave differently from the editor. The operations return results instead of showing alerts. |
| API | `Scripts/Api` | `CityApi` (one method per command), `CommandDispatcher` (the JSON protocol), `ApiHost` (the node running the queued commands every frame), `ScriptRunner` (the transport of the Python scripts), `ApiSelfTest`. |
| Command line | `Scripts/Cli` | The commands of the command line (see [Command Line](Command-Line)), on top of `CommandDispatcher`. |

The long operations (loading, saving, exporting, whole city generation, rotation, heightmap import) are awaitable: they return a `Task` and report their progress through an `IProgress<(float, string)>`. The decisions they need from the user (migrating a city, installing Python modules) go through `Operations.IInteraction`: `UiInteraction` asks with the editor popups, `FixedInteraction` answers from the options of the call, so a script is never blocked by a popup.

## Running commands

`ApiHost` is created at startup (`CityBuilderMenuBar.ManualStart`) in every session. A transport sends a command with `ApiHost.Instance.Dispatcher.Enqueue(json, reply)`, which can be called from any thread: the commands run one at a time on the main thread, and `reply` is called with the response (and with the events of the command before it). Every frame the queued commands run for up to 8 ms (`frameBudgetMs`); after a command sent from another thread, the next one is waited for within that time, so a script waiting for each reply runs many commands per frame while the program stays responsive. The program can run without a window (`--headless`): the editor UI still exists, but it is not drawn.

When a command is given on the command line, the program is driven by it: the last city is not loaded at startup and Python is not checked until the command loads a city. The [Command Line](Command-Line) runs single commands (`call`), files of commands (`run`), or reads them from its standard input and writes the responses to its standard output (`serve`), so any program can drive the city builder with this protocol.

The Python scripts of the Scripts menu (and the one given with the `script` command) are run by `ScriptRunner`, which sends the lines written by the script to the dispatcher and writes the responses back to it: see [Python Scripts](Python-Scripts).

AI agents use the API through the [MCP Server](MCP-Server) (`Scripts/Mcp`), over HTTP in the editor or with the `mcp` command. `ApiHost.RunOnMainThread` runs work from other threads on the main thread outside of the dispatcher (the MCP `script_run` tool: a script sends its own commands to the dispatcher meanwhile).

### Self-test

```
<godot console executable> --path . [--headless] -- selftest api <new folder> [--core <core>] [--focus <focus>]
```

The selected core owns its scenarios and fixtures. The command compiles that core's developer test project and runs it in Godot, using the same JSON dispatcher as scripts. It requires the builder sources and the .NET SDK; normal builds and startup do not compile tests. With several installed cores, pass `--core`; an existing city selects its saved core.

The runner writes `api_selftest.log` next to the scratch folder, restores program settings and exits with code 1 on test or build failures (2 for invalid selectors). A window is required for rendered and input checks. See [Core Testing](Core-Testing) for the provider contract and [the MM2 test documentation](https://github.com/wilkovatch/km2cb-mm2-core/blob/main/tests/README.md) for its groups, fixtures and benchmarks.

## Protocol

Request:

```json
{"id": 1, "method": "roads.create", "params": {"points": [{"position": [0, 0, 0], "onGround": true}, {"position": [100, 0, 0], "onGround": true}]}}
```

Response, with the same `id`:

```json
{"id": 1, "result": 12}
{"id": 1, "error": {"code": "not_found", "message": "element 99 not found", "details": null}}
```

While a long command runs, events are sent before its response: `{"event": "progress", "for": 1, "value": 0.4, "text": "Loading the city..."}`.

The parameters are matched by name (see the method reference below); missing optional ones take their default, unknown ones are an error (`invalid_param`), so are values of the wrong type (`invalid_value`). `api.methods` lists every method with its parameters.

### Batches

```json
{"id": 2, "method": "batch", "params": {"commands": [
	{"method": "state.setBuiltin", "params": {"ref": 12, "name": "segments", "value": 8}},
	{"method": "roads.extend", "params": {"road": 12, "point": {"position": [150, 0, 30], "onGround": true}}}
], "atomic": true}}
```

The commands of a batch are a single undo step, and the result is the list of their results. With `atomic` (the default), if a command fails the ones before it are undone; the error has `details.index`, the index of the failed command. The long operations can't be part of a batch.

## Conventions

### Elements and references

Every element has an id (an integer) in the session: roads, intersections, terrain patches, building lines, mesh instances and terrain points. The city properties have the id `0`. The ids stay the same through undo and redo, but they are assigned again when a city is loaded: the names of the elements are saved with the city, so a script that must work on a city across sessions finds its elements by name (`elements.list`), or references them by name directly.

A reference (`ref` in the method reference) is one of:

| Form | Refers to |
|---|---|
| `12`, `{"id": 12}` | the element with the id |
| `"Main street"`, `{"name": "Main street", "kind": "road"}` | the element with the name (the kind is needed only if two elements of different kinds have the same name) |
| `{"line": <ref>, "building": 0}` | a building of a building line |
| `{"line": <ref>, "building": 0, "side": "front"}` | a side of a building (`front`, `left`, `right`, `back`) |
| `{"line": <ref>, "building": 0, "side": "front", "block": 1}` | a block of the block dictionary of a side |
| `{"polygon": <ref>, "wall": 2}` | the side of a wall of a polygonal building: the wall whose edge starts at its point 2 (the index in its points, see `walls` in `elements.get` with `derived`); when the walls share one side, any wall, or no `wall`, gives that side |
| `{"polygon": <ref>, "wall": 2, "block": 1}` | a block of the block dictionary of that side |
| `{"road": <ref>, "container": "right"}` | a props container of the prop rule of a road |
| `{"road": <ref>, "container": "right", "list": "elements", "index": 0}` | a props element of a list of the container |
| `{"parent": <ref>, "param": "trafficCars", "index": 0}` | an element of an array parameter (no `index`: a custom city properties parameter) |
| `{"owner": <ref>, "object": "trafficLight", "path": ["races.0"]}` | a parametric object (an `objectInstance` parameter) of a road or of the city properties; `path` lists the array elements leading to it, from the owner |

The kinds are `road`, `intersection`, `terrainPatch`, `buildingLine`, `polygonalBuilding`, `meshInstance`, `terrainPoint`, `cityProperties`, `customElement`, and for the parts of elements `building`, `buildingSide`, `buildingBlock`, `props`, `arrayElement`, `customCityProperties`, `parametricObject`.

### Points

The points of roads, terrain patches and building lines are given as what the click of the editor would have hit (`point` in the method reference), and they behave the same way:

| Form | Point | Used by |
|---|---|---|
| `{"position": [x, y, z], "onGround": true}` | a point (projected on the ground if `onGround`) | all |
| `{"terrainPoint": 34}` | an existing terrain point (shared with the element using it) | terrain patches, building lines |
| `{"anchor": {"of": <road or intersection>, "index": 3}}` | an anchor along the edge of a road or intersection (the point follows it; see the `anchors` of `elements.get` with `derived`) | terrain patches, building lines |
| `{"link": [34, 35], "position": [x, y, z]}` | a point on the segment between two terrain points (it stays on it) | terrain patches, building lines |
| `{"anchorLink": {"of": <road or intersection>, "index": 3}, "position": [x, y, z]}` | a point on the segment from an anchor to the next one along the same edge (it stays on it); without `position`, its middle. The automatic closing of a building line starts from such a point | terrain patches, building lines |
| `{"roadEnd": {"road": <ref>, "end": "start"}}` | the free end of another road: the roads are connected by an intersection | roads |
| `{"intersection": <ref>}` | an intersection: the road is connected to it; a point of a custom element goes on its center and follows it | roads, custom elements whose type has `intersectionTargets` |
| `{"roadMiddle": {"road": <ref>, "near": [x, y, z]}}` | the middle of another road, at the point closest to `near`: the road is split there and connected to the new intersection | roads |

With `followAnchors`, a point on an anchor adds the anchors between it and the previous anchor too (like the modifier key in the editor).

`patches.create` and `lines.create` return the id of the element; with `details` they return `{id, points, anchors}`: the id of the terrain point each target gave (the last one when a target gave several, `null` when it gave none, e.g. a point already in it) and, with `autoClose`, the anchors of the loop it was closed with.

The points of terrain patches and building lines (in `elements.get` with `derived`) tell what they are attached to: `anchor` (the generated anchor they are on), `pointAnchor` (the terrain point they follow), or `segment` (`{anchor, percent}` or `{points, percent}`). `terrainPoints.move` moves them as the gizmo does: a point on a segment slides along it, a point on a fixed anchor can't be moved. `terrainPoints.attach` attaches an existing point to a road or intersection anchor (`to: {anchor}`) or to a segment between their anchors (`to: {anchorLink}`, with an optional `position`, otherwise its middle). Building-line points can also follow a terrain-patch point (`to: {terrainPoint: id}`), including one already on an anchor or segment, or a patch edge (`to: {link: [pointId, pointId], position: [x, y, z]}`: the existing link between two patch points). It snaps to the anchor or the closest position on the segment, and rejects circular attachments. `terrainPoints.detach` clears the attachment at the current position; the normal ground projection of its elements resumes. Both keep the same point, so all the elements sharing it follow. Following a patch point keeps the building point separate from its source; detaching leaves the source unchanged. These commands don't split shared points or accept the anchors reserved for custom elements.

### Anchors

The anchors are the points along the edges of the roads and intersections where terrain patches and building lines attach. They are referenced as `{"of": <road or intersection>, "index": i}`, the index among the anchors of the element. The anchors of a road or intersection can be created again when it changes (e.g. its points or its width), so a script reads them again after changing roads. Each anchor is linked to the previous and next one (`prev`, `next`), across the elements too: around a block they form a closed loop, which is what the automatic closing follows.

- `anchors.list` gives every anchor of the city, in the order of the whole city generators, with its position, `insideDirection`, `prev`, `next` and `usedBy` (the patch and line points on it, or on its segment with `segment: true`). With `unusedBy` (`terrainPatch` or `buildingLine`), only the anchors with no point of that kind on them: the anchors the generators start from. The anchors across the road ends, only for the custom elements (`customElementsOnly`, see [Core Custom Elements](Core-Custom-Elements#control-points)), are listed only with `customElement: true` (and never with `unusedBy`).
- `anchors.loop` gives the anchors from one to another along the edges (without `to`: the loop around the block, ending with the anchor itself).
- `anchors.segment` gives the segment from an anchor to the next one (null at the end of an edge), where `anchorLink` points go.
- `patches.autoClose` and `lines.autoClose` return the anchors of the loop.

### Terrain heights

The heightmap is a grid of `gridSize` × `gridSize` samples (`terrain.info`), `pixelSize` meters apart: the sample `(x, z)` is at `(x * pixelSize + origin, z * pixelSize + origin)` in the city. `terrain.heights.get` and `terrain.heights.set` read and write the heights (in meters) of an area of the grid, row by row along z, as a list of rows (`encoding: "array"`) or as base64 little endian 32 bit floats (`"base64"`, the default, much smaller). The heights are limited to the range of the terrain (`-maxHeight` to `maxHeight`); `set` returns how many were clamped. A change is one undo step, and the elements on the ground follow the new heights. With a core whose heightmap is the real ground (see [Core Heightmap Terrain](Core-Heightmap-Terrain)), these are the base heights: the drawn and exported terrain is the base conformed to the elements (`layer: "conformed"`), and `terrain.layers.get` reads its painted layers and holes. `terrain.layers.set` and the `paint` and `spray` modes of `terrain.brush` paint layers by hand, under the paints of the elements; the layers themselves (`terrain.layers.list`, `add`, `update`, `remove`, `move`) and the auto-paint rules (`terrain.autoPaint.get`/`set`) belong to the city.

`terrain.brush` is one step of the brushes of the terrain panel (raise, lower, smooth, flatten, noise, paint, spray, erase), with their size (`range`), strength (`intensity`), `softness`, `shape` (`terrain.brush.shapes`) and `rotation`; `terrain.ramp` makes an even slope between two points. `terrain.heights.import` and `terrain.heights.export` read and write the heights as 16-bit grayscale images (PNG, or raw `.r16`/`.raw`), north up, and `terrain.layers.importMasks` and `terrain.layers.exportMasks` the layers as one grayscale mask per layer.

`terrain.rescale(maxHeight, rescaleHeights=false)` changes the range to `-maxHeight` through `+maxHeight`. By default it re-encodes samples to preserve elevations within the new float precision and rejects changes that would clip existing terrain. With `rescaleHeights=true` it keeps the normalized samples and multiplies elevations by `new maxHeight / previous maxHeight`, around zero. Horizontal size, grid resolution and authored element positions stay unchanged; ground-projected elements follow the terrain. The change, including the range, supports undo, redo and script transactions. The result contains `previousMaxHeight`, `maxHeight`, `heightScale` and `heightStep`.

`terrain.info.heightStep` is the nominal spacing in meters between normalized float32 samples on the positive side of zero (`maxHeight / 2^23`). Negative heights have finer spacing. The built-in [Rescale heightmap script](Python-Scripts#rescale-heightmap) offers convenient decimal-step ranges.

### Geometry

`elements.geometry` gives what is generated for an element (road, intersection, terrain patch, building line with its buildings, mesh instance or parametric object) in the format of the export JSON read by the exporters of the cores: meshes as base64 arrays (`b64v3a_vertices`, `b64ia_indices`...), with the material of each submesh, the lanes and props of the roads, the splines and sides of the buildings. `materials` and `meshes` have the entries of the material and mesh dictionaries it references. The roads and intersections are referenced by their ids (in the export file, by their index). The encoding is described in [Input and Output](Input-and-Output#export-format-ioexportedcity-ioexportedcitycs-and-cityencoderjson_export); `Files/python/DecodeExportedJson.py` decodes it.

### Values

Vectors are `[x, y, z]` (or `{"x": ..., "y": ..., "z": ...}`), quaternions `[x, y, z, w]`, rotations of mesh instances euler angles in degrees. Everything is in the program coordinates: left handed, Y up, +Z forward, the same as the saved and exported cities.

States (the values of an element) are plain JSON objects, as in the saved city. The values of the parameters of the core are set with `state.setParam`, by the type of the parameter: `bool`, `int`, `float`, `string`, `texture` and `mesh` (relative paths), `enum` (the index, or the name of the value). The arrays and custom city properties are edited with `state.array.*`, `state.customCityProperties.ensure` and their references, the parametric objects with `objects.*`. The properties the editor panels have for every type (the curve type of a road, the height of a building, the floors of a building side...) are set with `state.setBuiltin`; `state.schema` lists both for an element.

### Images

`view.render` renders the city offscreen, with a camera of its own (`Rendering.CityRenderer`): the view of the editor doesn't change. It needs a renderer: with `--headless` it fails with `no_renderer`. The image is in the result as base64 (`image`), or saved to `path`.

- `camera`: `top` (orthogonal, looking down, x to the right and z up in the image), `orbit` (perspective, `pitch` degrees below the horizon, `yaw` around the vertical axis, `distance` or the one fitting the area), `custom` (`position`, `target`, `fov`) or `editor` (the camera of the editor).
- The area shown: `elements` (fitted with `margin`), `bounds` `[minX, minZ, maxX, maxZ]`, `center` and `size`, or the whole city.
- `layers`: `buildings`, `terrain`, `geometry` (roads, intersections, terrain patches), `meshes`, `props`, `helpers` (control points, terrain points, links); by default everything but `helpers`. Every LOD is at its most detailed level and nothing is culled by distance (`bestLod: false`: as the camera of the render sees them). `wireframe`: the meshes as wireframe, on a plain background unless `background` or `transparent` is given.
- Over the 3D: `labels` (`roads`, `intersections`, `patches`, `lines`, `meshes` or `all`: name and id of each element, moved apart when they overlap), `highlight` (elements tinted with `highlightColor`, over everything), `grid` (lines every `grid` meters with their coordinates), `scaleBar`, and `overlays`: `{"type": "label" | "marker" | "polyline", "text", "position" | "points" | "element", "color", "size", "closed"}`.

The result also has `mapping`, from the pixels to the city: for the top view `metersPerPixel` and `origin` (the x, z of the top left corner: `x = origin[0] + px * metersPerPixel`, `z = origin[1] - py * metersPerPixel`); for the others the position, forward and up directions and fov of the camera. `labels` and `overlays` give the pixel of each label and overlay (`inView`: inside the image).

`view.screenshot` is the window as the user sees it, and `view.camera.get`, `view.camera.set` and `view.focus` move the camera of the editor (e.g. to show the user an element). `view.toggles` and `view.setToggle` read and switch the visibility toggles the core adds to the View menu (e.g. the room outlines of MM2), and `view.terrainHidden` and `view.setTerrainHidden` the *Hide terrain grid* option.

### Changes and undo

Each command changing the city is an undo step, like an action in the editor: `history.undo` and Edit > Undo undo it. If a command fails halfway, its partial change is undone. With `api.configure` and `history: false` the changes are not recorded (faster for large scripts), but then a failed command can't be undone.

After each change the city is updated, so that what is computed from the elements (curves, anchors, intersection sizes, buildings) can be read and used by the next command. With `autoFlush: false` the updates wait until `city.flush` (or the next frame).

A transaction makes several commands a single undo step, also when the script reads the city between them (unlike a batch): `history.begin` opens it, `history.commit` closes it, `history.rollback` closes it undoing its changes. Each command still fails alone: a failed command is undone, the transaction stays open. While a transaction is open, undo and redo are not possible (from the script or the Edit menu), nor are the city rotation, the heightmap import and loading, creating, reloading or closing a city; the changes made meanwhile in the editor become part of it. While a Python script runs with the transaction of its run, it can't open or close transactions itself.

When a script changes the city while the editor is open, the editors are closed first, as before an undo.

### Large scripts

A script making thousands of changes (e.g. generating a whole city) runs faster with:

- `api.configure` with `autoFlush: false`, and `city.flush` before reading what the changes derive (anchors, curves...);
- reads grouped in a `batch`, and `anchors.list` instead of reading the anchors of each element;
- a transaction, to make its changes a single undo step.

`roads.create` with position-only points defers all geometry work when `autoFlush` is off; adding each control point no longer forces a city update. Name numbering uses an index maintained as elements are added, removed or renamed, and the final editor visibility cleanup is shared until the flush or the next frame. This removes repeated city scans from a synchronous group of independent road creations. Connections to road ends/intersections and splits still update the city when they need existing curves or anchors. With the default `autoFlush: true`, each completed command still checks the city, so use deferred flushing for bulk generation:

```python
api.api.configure(autoFlush=False)
try:
	for points in road_paths:
		api.roads.create(points=points)
finally:
	api.city.flush()
	api.api.configure(autoFlush=True)
```

An element left with less points than it needs (a road with one point, a terrain patch with two perimeter points, a building line with one point) is deleted, as when its editor is closed: the commands removing points return `{"id", "deleted"}`.

### Long operations

`city.new`, `city.load`, `city.reload`, `city.save`, `city.exportJson`, `city.export`, `city.validate`, `city.generateTerrain`, `city.generateBuildings` and `city.rotate` last several frames and report their progress with events. No other command can run meanwhile (`busy`). `view.render` and `view.screenshot` last a few frames too.

`city.load` never asks anything: a city made with another version of its core is migrated only with `migrate: "always"` (which changes the city files), otherwise it fails with `migration_required`; the Python modules missing for the core are installed only with `installPythonModules`. A city loaded by a script is not loaded again when the program starts, unless `remember` is set.

## Errors

| Code | Meaning |
|---|---|
| `invalid_request` | the request is not valid JSON or has no method |
| `unknown_method` | no method with that name |
| `invalid_param` | a parameter is missing or unknown, or a reference is malformed |
| `invalid_value` | a value has the wrong type or is out of range |
| `no_city` | no city is loaded |
| `busy` | a long operation is running |
| `not_found` | the element, part, parameter, preset, template, exporter... does not exist |
| `wrong_kind` | the reference is to an element of another kind |
| `invalid_operation` | the change is not possible (e.g. adding a point after the end intersection of a road, deleting a parametric object generated by its element) |
| `limit_reached` | an array or props list is full |
| `autoclose_failed`, `no_loop_found` | the automatic closing of a terrain patch or building line failed |
| `already_exists` | `city.new` on a folder with a city |
| `core_not_found`, `city_for_newer_core`, `migration_required`, `migration_failed` | the city can't be loaded with the installed cores |
| `python_missing` | Python or the Python modules of the core are not available |
| `no_renderer` | `view.render` or `view.screenshot` without a renderer (`--headless`) |
| `no_camera` | the camera of the editor isn't available |
| `io_error`, `export_failed`, `batch_failed` | the operation failed (see the message; for `export_failed`, `details.items` has the warnings and errors reported by the exporter) |
| `internal_error` | an unexpected error (logged with its stack trace) |

## Example

A road ending on the middle of another road, a terrain patch along it, then the city saved and exported (25 stands for the id returned by the second command):

```json
{"id": 1, "method": "city.load", "params": {"folder": "C:/cities/test"}}
{"id": 2, "method": "roads.create", "params": {"points": [
	{"position": [0, 0, 0], "onGround": true},
	{"position": [200, 0, 0], "onGround": true},
	{"roadMiddle": {"road": "Road 3", "near": [400, 0, 0]}}]}}
{"id": 3, "method": "elements.get", "params": {"ref": 25, "derived": true}}
{"id": 4, "method": "patches.create", "params": {"perimeter": [
	{"anchor": {"of": 25, "index": 0}}, {"position": [0, 0, -50], "onGround": true}, {"position": [100, 0, -50], "onGround": true}]}}
{"id": 5, "method": "city.save"}
{"id": 6, "method": "city.export", "params": {"path": "C:/cities/test/out", "exporter": "psdl", "flags": {"bai": false}}}
```

## Method reference

### `api.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `api.configure` | `history: bool = null`<br>`autoFlush: bool = null` | object | Session settings: history (record the changes as undo steps), autoFlush (update the city after every change) |
| `api.version` | - | object | The version of the protocol and of the program |

### `city.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `city.batchParameters` | `kind: string` | object | The fields the batch update can use for a kind, by type of element |
| `city.batchUpdate` | `kind: string`<br>`update: string`<br>`where: string = ''` | int | Sets fields of every element of a kind satisfying the where expression (like Edit > Batch update), returns how many were updated |
| `city.close` | - | - | Closes the city (the unsaved changes are lost) |
| `city.eraseBuildings` | - | - | Deletes every building line and polygonal building |
| `city.eraseTerrain` | - | - | Deletes every terrain patch |
| `city.export` | `path: string`<br>`exporter: string`<br>`flags: {id: bool} = null`<br>`showConsole: bool = false` | object | Exports the city with an exporter of the core (by one of its formats, see exporters.list), with the given flags (the others keep their default, the ones with a format are set by it) |
| `city.exportJson` | `path: string` | object | Writes the export JSON of the city (with the generated geometry, as read by the exporters of the cores) |
| `city.flush` | - | - | Rebuilds the changed elements now (needed only with autoFlush off) |
| `city.generateBuildings` | `linePreset: string`<br>`buildingPresets: string[]`<br>`minLength: number = 15`<br>`maxLength: number = 15`<br>`subdivide: bool = true`<br>`nullOnly: bool = false` | object | Creates building lines around the blocks between the roads (like Create > Whole city buildings), split into buildings with the presets |
| `city.generateTerrain` | `distance: number = 5`<br>`segmentLength: number = 100`<br>`fusionDistance: number = 0`<br>`smoothing: int = 0`<br>`internalDistance: number = 0`<br>`texture: string = null` | object | Creates terrain patches between the roads (like Create > Whole city terrain) |
| `city.info` | - | object | The city loaded: folder, core, terrain settings and element counts |
| `city.load` | `folder: string`<br>`migrate: string = 'never'`<br>`installPythonModules: bool = false`<br>`remember: bool = false` | object | Loads the city of a folder. migrate: 'always' to migrate a city made with another version of its core (the city files are changed), 'never' to fail instead. remember: load it again when the program starts |
| `city.new` | `folder: string`<br>`core: string`<br>`template: string`<br>`terrainSize: int = 4096`<br>`heightmapResolution: int = 4096`<br>`maxHeight: number = 1000`<br>`installPythonModules: bool = false` | object | Creates a city in a folder from a template of a core (see cores.templates) and loads it |
| `city.reload` | - | object | Loads the current city again from its saved file (the unsaved changes are lost) |
| `city.rotate` | `angle: string` | object | Rotates the whole city (elements and terrain): 90ccw, 90cw or 180 |
| `city.save` | - | object | Saves the city in its folder |
| `city.validate` | `exporter: string = null` | object | Validates the city with the exporters of the core that can (or the one of the format): a dry export to a temporary folder, returning the warnings and errors the exporters reported (level, message, element {name, kind}, code, position, details, exporter); ok: no errors. See [Validation](Validation) |

### `history.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `history.begin` | `label: string = 'script'` | object | Opens a transaction: the changes until history.commit become a single undo step (each command still fails alone) |
| `history.commit` | - | object | Closes the transaction: its changes become a single undo step |
| `history.redo` | - | object | Redoes the last undone change, like Edit > Redo |
| `history.rollback` | - | object | Closes the transaction undoing its changes |
| `history.state` | - | object | Whether there are changes to undo or redo, and the label of the open transaction (null if none) |
| `history.undo` | - | object | Undoes the last change, like Edit > Undo |

### `cores.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `cores.list` | - | object | The installed cores |
| `cores.templates` | `core: string` | object | The city templates of a core (the name is used by city.new) |

### `types.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `types.list` | `kind: string` | object | The types of an element kind of the current core, with their parameters, built-in properties and ancestry (the type, then the types it extends) |

### `presets.*`

Custom element types opt in with `settings.json` `presets: true`. Their category is `customElement/<type>` (for example `customElement/decal`), and the existing `state.schema`, `state.applyPreset` and `state.saveAsPreset` commands support their elements. Applying or syncing a preset preserves geometry, attachments, container/source relationships, element references and parameters marked `instanceSpecific`. Saves reject a mismatched type or a spline curve mode excluded by the type. The editor's remembered preset does not affect `customElement.create`, imports or converters.

| Method | Parameters | Result | Description |
|---|---|---|---|
| `presets.delete` | `category: string`<br>`name: string` | - | Deletes a preset (not the default one); linked elements, including enabled custom element types, are unlinked from it |
| `presets.get` | `category: string`<br>`name: string` | state | The values of a preset |
| `presets.list` | `category: string` | string[] | The names of the presets of a category (road, intersection, buildingLine, polygonalBuilding, building, buildingSide, buildingBlock, props/<type> for the props types, roadPropRule, or a container such as rail); the first one is the default |
| `presets.save` | `category: string`<br>`name: string`<br>`values: state` | - | Saves a preset with the given values (overwriting the one with the same name) |
| `presets.sync` | `category: string`<br>`name: string` | - | Gives the current values of a preset to linked roads, intersections, building parts or enabled custom element types |

### `assets.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `assets.list` | `kind: string`<br>`regex: string = null` | string[] | The textures or meshes available to the city (its folder and the extra folders), optionally filtered with a regular expression |

### `exporters.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `exporters.list` | - | object | The exporters of the current core, with their flags; validates: the exporter can validate a city (city.validate) |

### `elements.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `elements.check` | `check: string`<br>`elements: ref[] = null`<br>`containers: string[] = null` | object | Checks elements and property containers (their identities, e.g. races) with a check of the core (checks.list), without changing anything: the warnings, errors and infos it reported (level, message, element {name, kind}, code, position, overlay); ok: no errors. See [Core Checks](Core-Checks) |
| `elements.copyProperties` | `from: ref`<br>`to: ref[]` | int | Gives the elements (to) the properties of another element of the same kind (from), as the property eyedropper of the editor: what a preset of the element would hold, without saving one. Roads, intersections, terrain patches, building lines, buildings (`{line, building}`), polygonal buildings, custom elements and mesh instances (the last two only between elements of the same type). The points, the instance specific values (e.g. the values of the spline of a road), the references and the container of each element are kept. Returns the number of elements changed |
| `elements.convert` | `elements: ref[]`<br>`converter: string` | object | Converts elements to custom elements with a converter of the core (converters.list): the converter replaces them (roads and intersections become ghosts: hidden, not exported, kept for the elements connected to them; the other elements are deleted; some converters change existing elements instead). Returns the ids of the custom elements created, then of the elements changed |
| `elements.duplicate` | `elements: ref[]`<br>`offset: vec3 = null`<br>`rotation: number = 0` | list | Copies the elements as `prefab.capture` and places the copy at once, moved by the offset and rotated by rotation (degrees around the vertical axis, positive to the right) around the center of the elements on the ground. Returns the ids of the elements created (without their terrain points) |
| `elements.geometry` | `ref: ref` | object | The generated geometry of a road, intersection, terrain patch, building line (with its buildings), polygonal building (with its walls), mesh instance or parametric object, as in the export JSON (base64 arrays), with the materials and meshes it references |
| `elements.get` | `ref: ref`<br>`derived: bool = false` | object | An element as stored in the saved city (ids as references); derived: also the data computed from it (curve, anchors, buildings, the sidewalks of an intersection with their actual segments..., and the values of the generators of the core with whether new ones are pending) |
| `elements.list` | `kind: string = null`<br>`name: string = null`<br>`type: string = null` | list | The elements of the city (optionally of a kind, with a name or of a type): id, kind, name, type |
| `elements.rename` | `ref: ref`<br>`name: string` | object | Renames an element |
| `elements.runtimeValue` | `ref: ref`<br>`variable: string`<br>`valueType: string = 'float'` | object | The value of a definition of the type of a road (as computed for its last update) |
| `elements.transform` | `elements: ref[]`<br>`offset: vec3 = null`<br>`rotation: number = 0`<br>`scale: vec3 = null`<br>`pivot: vec3 = null` | object | Moves, rotates and scales several elements of any kind together, as the multiple selection of the editor: every position is scaled (scale: a vector, on the world axes), then rotated (rotation: degrees around the vertical axis, positive to the right) around the pivot (by default the center of what moves), then moved by the offset. What follows something else stays with it: the points on the anchors of roads and intersections, on a segment or on another point, and the end of a road on an intersection that is not among the elements; an intersection moves the ends of its roads. The mesh instances and the points of the custom elements also get the rotation, and the mesh instances a uniform scale. Returns `{moved, pivot}` |

### `prefab.*`

Copy and paste: groups of elements captured with the links between them, and placed again as new elements (see [City Elements](City-Elements#prefabs)).

| Method | Parameters | Result | Description |
|---|---|---|---|
| `prefab.capture` | `elements: ref[]` | object | Captures the elements (of any kind, as `elements.transform`) as a prefab, as Edit → Copy: with them come the contents of the custom elements and the ghosts they replace, the intersections whose roads are all among them, and their terrain points. An intersection without roads among them is left out. The links to the other elements are cut (a road end on an intersection becomes free, a point on an anchor, a segment or another point becomes free where it is, a reference or a container becomes empty). Returns the prefab (`core`, `coreFeatureVersion`, `pivot`: the center of its bounds on the ground, `size`, `cutLinks`: the number of links cut, `outlines`: its footprint around the pivot, `city`: the elements, in the format of the city files) for `prefab.place` |
| `prefab.place` | `prefab: object`<br>`position: vec3`<br>`rotation: number = 0`<br>`onGround: bool = false` | list | Places a prefab of `prefab.capture` (made for the core and the version of the core of the city) as new elements, as Edit → Paste: its pivot goes to the position (projected on the ground with onGround), rotated by rotation (degrees around the vertical axis, positive to the right). The numbered names ("Road 3") continue the numbers of the city. Returns the ids of the elements created (without their terrain points), in the order of the arrays of the prefab |

### `anchors.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `anchors.list` | `unusedBy: string = null`<br>`customElements: bool = false` | list | Every anchor of the city (in the order of the city-wide generators): owner, index, position, previous and next anchor, the points attached to it, customElementsOnly, roadEnd; unusedBy (terrainPatch or buildingLine): only the anchors no point of that kind is on; customElements: also the anchors only for the custom elements (customElementsOnly: across the road ends, not for terrain patches and building lines; roadEnd: the two ends of a road, only for the types with roadEndAnchors) |
| `anchors.loop` | `anchor: anchor`<br>`to: anchor = null`<br>`invert: bool = false` | list | The anchors from an anchor to another one (to: none for the loop around the block, ending with the anchor itself), along the shorter way (invert: the longer one), as followed when adding points between two anchors |
| `anchors.segment` | `anchor: anchor` | object | The segment from an anchor to the next one along the same edge (where a point can be placed with anchorLink), null at the end of the edge |

### `state.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `state.applyContainerPreset` | `ref: ref`<br>`container: string`<br>`name: string` | object | Gives the parameters of a container (e.g. the rails of a road) the values of a preset of the container |
| `state.applyPreset` | `ref: ref`<br>`name: string` | object | Gives the element the values of a preset (the instance specific values are kept) |
| `state.array.add` | `ref: ref`<br>`param: string` | int | Adds an element with the default values to an array parameter, returns its index |
| `state.array.clone` | `ref: ref`<br>`param: string`<br>`index: int` | int | Adds a copy of an element at the end of an array parameter, returns its index |
| `state.array.move` | `ref: ref`<br>`param: string`<br>`index: int`<br>`direction: string` | int | Swaps an element of an array parameter with the previous (up) or next (down) one, returns its new index |
| `state.array.remove` | `ref: ref`<br>`param: string`<br>`index: int` | - | Removes an element of an array parameter |
| `state.customCityProperties.ensure` | `ref: ref`<br>`param: string` | - | Creates the state of a custom city properties parameter if missing |
| `state.get` | `ref: ref` | object | The state (and instance state) of an element or part of one |
| `state.getParam` | `ref: ref`<br>`name: string` | object | The value of a parameter or built-in property (null if not set: the default applies) |
| `state.saveAsPreset` | `ref: ref`<br>`name: string` | object | Saves the values of the element as a preset (overwriting the one with the same name); the element gets linked to it |
| `state.saveContainerPreset` | `ref: ref`<br>`container: string`<br>`name: string` | object | Saves the parameters of a container of the element (e.g. the rails of a road) as a preset of the container |
| `state.schema` | `ref: ref` | object | The parameters of the core and the built-in properties an element or part of one can have, and its types and presets |
| `state.setBuiltin` | `ref: ref`<br>`name: string`<br>`value: any` | object | Sets a built-in property (see state.schema), e.g. the curve type of a road or the slices of a building side |
| `state.setParam` | `ref: ref`<br>`name: string`<br>`value: any` | object | Sets a parameter of the core (bool, int, float, enum, string, texture, mesh) |
| `state.setType` | `ref: ref`<br>`type: string` | object | Changes the type: the other values are kept (the missing ones read as defaults). A props state keeps only what its new type allows, see [Core Props and Objects](Core-Props-and-Objects) |

### `roads.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `roads.create` | `points: point[]`<br>`preset: string = null`<br>`type: string = null` | int | Creates a road through the points (in order, as clicked with the road tool). The first point can be a road end, an intersection or the middle of a road, and so can the last one |
| `roads.delete` | `road: ref` | - | Deletes a road (and the intersections left with no road) |
| `roads.extend` | `road: ref`<br>`point: point`<br>`atStart: bool = false` | - | Adds a point at the end of a road (before its start if atStart), as with the road tool in add after last (add before first) mode (a road end, an intersection or the middle of a road connect the road there) |
| `roads.insertPoint` | `road: ref`<br>`index: int`<br>`position: vec3`<br>`onGround: bool = false` | - | Inserts a control point at the index, as with the road tool in insert mode |
| `roads.split` | `road: ref`<br>`near: vec3` | object | Splits a road at the point of its free part (outside the intersections at its ends) closest to near, as with the road tool in split mode: the road keeps the first part, a new road with the same properties gets the second one, and a new seamless intersection connects them (see intersections.setSeamless). Returns {newRoad, intersection} |
| `roads.movePoint` | `road: ref`<br>`index: int`<br>`position: vec3`<br>`onGround: bool = false` | - | Moves a control point of a road |
| `roads.props.applyRulePreset` | `road: ref`<br>`preset: string` | - | Gives the prop rule of a road the values of a prop rule preset (of its road type) |
| `roads.props.enable` | `road: ref`<br>`container: string`<br>`enabled: bool` | - | Enables or disables a props container of the prop rule of a road |
| `roads.props.saveRulePreset` | `road: ref`<br>`name: string` | - | Saves the prop rule of a road as a preset |
| `roads.removePoint` | `road: ref`<br>`index: int = null` | object | Removes a control point (the road must keep two), or the last one if no index is given (detaching the road from its end intersection, the road is deleted if it is left with one point) |
| `roads.setPointRotation` | `road: ref`<br>`index: int`<br>`yaw: float = null`<br>`roll: float = null` | object | Sets the yaw (around the vertical axis, positive to the right) and the roll (banking, positive raises the right side) of the sections at a control point, in degrees relative to the direction of the curve (up to 75). The values not given are kept. They are stored even where they have no effect: an axis the road type doesn't allow, or beyond 60 degrees of yaw at an end on an intersection. Returns `{yaw, roll, effectiveYaw, effectiveRoll}` |

### `intersections.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `intersections.delete` | `intersection: ref` | - | Deletes an intersection (the roads are detached from it) |
| `intersections.mergeRoads` | `intersection: ref`<br>`keep: ref = null` | int | Merges the two roads of an intersection into one road, deleting the intersection (keep: the road whose settings are kept, by default the first one; the end on the intersection gets the properties of the far end of the other road). The other road is reversed if needed, only its geometry: its left and right properties are not swapped. The merged road keeps the curve type of the kept road: the merge is exact for roads with the same curve (two Bézier roads only if they are the two parts of a curve, as after a split), otherwise its curve follows both roads as closely as its type allows. Returns the id of the merged road |
| `intersections.move` | `intersection: ref`<br>`position: vec3`<br>`onGround: bool = false` | - | Moves an intersection (the roads follow it) |
| `intersections.setSeamless` | `intersection: ref`<br>`seamless: bool = true` | - | Makes the two roads of an intersection join seamlessly (or not): the intersection has no surface and no size, and the ends of the roads share their direction and roll (no yaw). Kept with more than two roads, but without effect |
| `intersections.setSidewalkOverride` | `intersection: ref`<br>`road: ref`<br>`innerSegments: int = null`<br>`outerSegments: int = null`<br>`outerSkipsCrosswalks: bool = null`<br>`clear: bool = false` | - | Gives the sidewalk of an intersection starting at a road (the one between it and the next road clockwise, see `sidewalks` in `elements.get` with `derived`) its own segments: innerSegments (of the side along the road surface; ignored beside a road through the intersection), outerSegments (of the side away from the road, 0 for the same as the inner side) and outerSkipsCrosswalks (the outer side curves from road end to road end). The values not given are kept, or taken from the intersection (its sidewalkSegments, sidewalkOuterSegments and sidewalkOuterSkipsCrosswalks). clear: the sidewalk takes the segments of the intersection again. Not stored in the presets |

### `patches.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `patches.addInternalPoint` | `patch: ref`<br>`point: point` | - | Adds an internal point to a terrain patch (to add vertices inside it) |
| `patches.addPerimeterPoint` | `patch: ref`<br>`point: point`<br>`followAnchors: bool = false` | int or null | Adds a point at the end of the perimeter of a terrain patch, returns the terrain point id (null if not added, e.g. already in it) |
| `patches.autoClose` | `patch: ref` | object | Closes the perimeter following the anchors from its single point (on an anchor), returns the anchors of the loop |
| `patches.carve` | `patch: ref`<br>`outline: vec3[]`<br>`at: int = null`<br>`onGround: bool = false` | object | Carves the polygon of the outline (positions inside a terrain patch, at least three; with at, a point of its perimeter it starts and ends on, two) out of the patch: a new patch with the same properties gets the polygon, and the ring left around it is split in two along cuts from the polygon to the perimeter, chosen by the program (two, or one with at). The patch keeps one half of the ring, a new patch gets the other one. Free points are added at the positions, and where a cut ends on a side of the perimeter; the patches share the points of the polygon and of the cuts, and each internal point goes to the patch it is in. Returns {polygon, ring: the id of the new patch with the other half of the ring} |
| `patches.create` | `perimeter: point[]`<br>`internalPoints: point[] = null`<br>`type: string = null`<br>`followAnchors: bool = false`<br>`autoClose: bool = false`<br>`details: bool = false` | object | Creates a terrain patch with the perimeter points (as clicked, followAnchors: follow the anchors between two anchors, like with the modifier key) and the internal points; autoClose: close the perimeter from its single anchor point. Returns the id, or with details {id, points: the point id given by each perimeter target, anchors: the anchors of the loop} |
| `patches.delete` | `patch: ref` | - | Deletes a terrain patch |
| `patches.generateInternalPoints` | `patch: ref`<br>`distance: number` | int[] | Fills a terrain patch without internal points with internal points at the distance from each other and from the perimeter, returns their ids |
| `patches.insertPerimeterPoint` | `patch: ref`<br>`position: vec3`<br>`index: int = null`<br>`onGround: bool = false` | int | Inserts a free point in the perimeter of a terrain patch, in the segment closest to the position (or before the perimeter point at the index), as a click on a segment of the patch being edited. Returns the terrain point id |
| `patches.merge` | `patch: ref`<br>`other: ref` | - | Merges a terrain patch (other) into another one (patch), which keeps its properties: the two patches must share one continuous side (two or more perimeter points that are the same points, on the same anchors or at the same positions), which is removed. The internal points of both are kept, the other patch is deleted |
| `patches.removeLastPerimeterPoint` | `patch: ref` | object | Removes the last perimeter point (the patch is deleted if left with less than three) |
| `patches.removePoint` | `patch: ref`<br>`point: int` | object | Removes a perimeter or internal point from a terrain patch (the patch is deleted if left with less than three perimeter points) |
| `patches.split` | `patch: ref`<br>`from: int`<br>`to: int`<br>`through: vec3[] = null`<br>`onGround: bool = false` | int | Splits a terrain patch along the line from a point of its perimeter to another one (terrain point ids; not next to each other for a straight line), through the positions inside it (through; free points are added there). The line must stay inside the patch without crossing itself. The patch keeps the perimeter from the second point to the first one, a new patch with the same properties gets the rest. Both patches share the points of the line, and each internal point goes to the patch it is in. Returns the id of the new patch |

### `terrainPoints.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `terrainPoints.move` | `point: int`<br>`position: vec3`<br>`onGround: bool = false` | vec3 | Moves a point of terrain patches and building lines, as with the gizmo: a point on a segment slides along it, a point on an anchor can't be moved. Returns the new position |
| `terrainPoints.attach` | `point: int`<br>`to: point` | int | Attaches an existing point to `{anchor}` or `{anchorLink}` (optional position for the segment). Building points also accept `{terrainPoint}` for a patch corner, or `{link, position}` for a patch edge. Keeps its id and shared references; returns the point id |
| `terrainPoints.detach` | `point: int` | int | Clears the attachment, keeping the point, its position and shared references; returns the point id |

### `lines.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `lines.addPoint` | `line: ref`<br>`point: point`<br>`dividing: bool = false`<br>`followAnchors: bool = false` | int or null | Adds a point at the end of a building line, returns the terrain point id (null if not added) |
| `lines.applyBuildingPreset` | `line: ref`<br>`preset: string` | - | Gives every building of a line the values of a building preset |
| `lines.autoClose` | `line: ref`<br>`presets: string[]`<br>`minLength: number = 15`<br>`maxLength: number = 15`<br>`subdivide: bool = true` | object | Closes a building line following the anchors from its single point (on a segment between two anchors, see anchorLink), splitting it into buildings with the presets; returns the anchors of the loop |
| `lines.create` | `points: point[]`<br>`preset: string = null`<br>`type: string = null`<br>`dividing: int[] = null`<br>`followAnchors: bool = false`<br>`autoClose: object = null`<br>`details: bool = false` | object | Creates a building line through the points (dividing: the indices of the points splitting two buildings); autoClose: close it from its single point on a segment between two anchors (see anchorLink), splitting it into buildings with the presets. Returns the id, or with details {id, points: the point id given by each target, anchors: the anchors of the loop} |
| `lines.delete` | `line: ref` | - | Deletes a building line |
| `lines.insertPoint` | `line: ref`<br>`position: vec3`<br>`index: int = null`<br>`dividing: bool = false`<br>`onGround: bool = false` | int | Inserts a free point in a building line, in the segment closest to the position (or before the point at the index), as a click on a segment of the line being edited (dividing: it splits two buildings). Returns the terrain point id |
| `lines.merge` | `line: ref`<br>`other: ref` | - | Joins a building line (other) to another one of the same type (line), which keeps its properties: the ends of the two lines closest to each other are joined, into one point if they are at the same position, otherwise with a new building between them. The buildings keep their properties, the other line is deleted (not for looping lines) |
| `lines.removeLastPoint` | `line: ref` | object | Removes the last point of a building line (the line is deleted if left with one point) |
| `lines.removePoint` | `line: ref`<br>`point: int` | object | Removes a point from a building line (the line is deleted if left with one point) |
| `lines.split` | `line: ref`<br>`point: int` | int | Splits a building line at one of its points (a terrain point id, not an end; not for looping lines): the line keeps the points up to it, a new line with the same properties gets the ones from it. Both lines share the point, and the buildings keep their properties. Returns the id of the new line |
| `lines.toggleDividing` | `line: ref`<br>`point: int` | bool | Switches a point of a building line between dividing two buildings or not |

### `polygonalBuildings.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `polygonalBuildings.addPoint` | `building: ref`<br>`point: point`<br>`followAnchors: bool = false` | int or null | Adds a point at the end of the outline of a polygonal building (between its last and first points), returns the terrain point id (null if not added) |
| `polygonalBuildings.create` | `points: point[]`<br>`preset: string = null`<br>`type: string = null`<br>`followAnchors: bool = false`<br>`details: bool = false` | object | Creates a polygonal building (a building on the closed outline through its points, in their order, which can be concave: a wall on each edge, always facing outwards, and a flat roof). followAnchors: follow the anchors between two anchors, like with the modifier key. Returns the id, or with details {id, points: the point id given by each target} |
| `polygonalBuildings.delete` | `building: ref` | - | Deletes a polygonal building |
| `polygonalBuildings.insertPoint` | `building: ref`<br>`position: vec3`<br>`index: int = null`<br>`onGround: bool = false` | int | Inserts a free point in a polygonal building, in the edge closest to the position (or before the point at the index), as a click on an edge of the building being edited. With individual sides, the new wall gets a copy of the side of the wall it splits. Returns the terrain point id |
| `polygonalBuildings.removeLastPoint` | `building: ref` | object | Removes the last point of a polygonal building (the building is deleted if left with less than three points) |
| `polygonalBuildings.removePoint` | `building: ref`<br>`point: int` | object | Removes a point from a polygonal building (the building is deleted if left with less than three points) |
| `polygonalBuildings.setIndividualSides` | `building: ref`<br>`individual: bool` | - | One side for every wall of a polygonal building, or one each (each wall starts with a copy of the shared one); the side of a wall is {polygon, wall: the index of the point it starts at} |

### `buildings.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `buildings.setAllSidesEqual` | `building: ref`<br>`equal: bool` | - | With all sides equal, the other sides of a building use the front one |
| `buildings.setEnabled` | `building: ref`<br>`enabled: bool` | - | Enables or disables a building of a line |

### `sides.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `sides.addBlock` | `side: ref` | int | Adds a block (of the first block type) to the dictionary of a building side, returns its index |
| `sides.addFloor` | `side: ref` | int | Adds an upper floor to a building side, returns its index |
| `sides.addSlice` | `side: ref`<br>`floor: int = -1` | int | Adds a slice to a floor of a building side (floor -1: the ground floor), returns its index |
| `sides.removeBlock` | `side: ref`<br>`block: int` | - | Removes a block from the dictionary of a building side |
| `sides.removeFloor` | `side: ref`<br>`floor: int` | - | Removes an upper floor of a building side |
| `sides.removeSlice` | `side: ref`<br>`floor: int`<br>`slice: int` | - | Removes a slice of a floor of a building side (floor -1: the ground floor) |

### `customElement.*`

Spline-driven custom elements keep kind `customElement`. Their point array is `spline`: for example `customElement.create(type="decal", points={"spline":[{"position":[0,0,0]},{"position":[0,0,10]}]})` in a core defining that type. Set curve parameters through `state.setParam`; allowed curve modes come from the core. Single point types (`point` in their settings) have one point, `center`: `customElement.create(type="decalSingle", points={"center":{"position":[0,0,0],"rotation":[0,45,0],"scale":[2,1,10]}})` (`rotation` and `scale` are only valid for points the type lets be rotated or scaled; a new scalable point gets the default scale of the type). Derived element data and export JSON include evaluated `spline.sections` and `spline.pieces`. For a type with an `ownerReference` (see [Custom elements](Core-Custom-Elements#the-owner-of-the-points)), the first point sets the owner; when it is on several possible owners, give the reference in `state` (`invalid_param` otherwise).

| Method | Parameters | Result | Description |
|---|---|---|---|
| `customElement.attachPoint` | `element: ref`<br>`to: point = null`<br>`path: string = null`<br>`vertex: int = null`<br>`line: int[] = null`<br>`column: int = null` | int | Replaces a control point (path) or a vertex (vertex) of a custom element with an existing terrain point (to: {terrainPoint}, shared from now on), or attaches it to an anchor or segment (to: {anchor} or {anchorLink}), to the line between two terrain points (line: [id, id], it stays where it is closest to it), to the vertical line of a terrain point (column: id, it keeps its height and follows the x and z of that point; moved horizontally, that point follows), or to the center of an intersection (to: {intersection}, only for the types with intersectionTargets: it follows the intersection) |
| `customElement.create` | `type: string`<br>`position: vec3 = null`<br>`points: any = null`<br>`mesh: object = null`<br>`state: object = null`<br>`container: ref = null`<br>`name: string = null`<br>`propertyContainer: string = null` | int | Creates a custom element of a type of the core: its control points with the default layout around position, or as given in points (the structure of the control points of the type, each point a point target: position, terrainPoint to share an existing point, anchor, anchorLink...), its mesh (vertices: point targets, triangles: indices, uvs: [u, v] per vertex), its parameters (state, with propRule for the types with props containers, see customElement.setPropRule), its container and the property container owning it (propertyContainer: its identity, e.g. the difficulty of a race for an opponent). Returns its id |
| `customElement.delete` | `element: ref` | - | Deletes a custom element (the elements it contains are left without a container); the ghost it replaces is deleted with the last element replacing it |
| `customElement.detachPoint` | `element: ref`<br>`path: string = null`<br>`vertex: int = null` | int | A control point (path) or vertex (vertex) of a custom element stops being shared with the other elements (it gets a copy of the point), or, if only the element uses it, stops following its anchor. Returns the id of the point |
| `customElement.insert` | `element: ref`<br>`array: string`<br>`index: int = null`<br>`position: vec3 = null`<br>`to: point = null` | object | Adds an element to an array of the control points (path: e.g. "sections" or "sections.2.lanes") at the index (the end by default), as with the Add before/after buttons: its points between the ones around it (or continuing the array); in a uniform array, every instance gets one. With position (only at the start or end of the array), the element is centered there and turned as the direction of the array changes, as with the Add at the start/end click modes. With to (a point target, in an array of points), the new point goes on it as with the click modes; the types accepting only some targets (acceptTarget) need it. Returns the paths of the new points |
| `customElement.merge` | `from: ref`<br>`into: ref` | - | Moves the contents of a container into another one (of a type that can contain them all) and deletes it |
| `customElement.move` | `element: ref`<br>`offset: vec3 = null`<br>`position: vec3 = null` | int | Moves a custom element with its contents (and theirs) by an offset, or by the offset from the center of their points to a position, as with the move handle of a container: the points shared with other elements move too, the points on the anchors of roads and intersections stay there (the ones on the anchors of a ghost leave them and move), the points on a line follow its ends. Returns the number of points moved |
| `customElement.movePoint` | `element: ref`<br>`position: vec3`<br>`path: string = null`<br>`vertex: int = null`<br>`rotation: vec3 = null`<br>`scale: vec3 = null` | - | Moves a control point (path) or a vertex of the mesh (vertex) of a custom element, as with the gizmo (the constraints of the type run at the next update; a point on an anchor leaves it); rotation: the euler angles of a rotatable point; scale: the scale of a scalable point |
| `customElement.remove` | `element: ref`<br>`array: string`<br>`index: int` | - | Removes the element of an array of the control points at the index (in every instance of a uniform array) |
| `customElement.removePoint` | `element: ref`<br>`path: string = null`<br>`vertex: int = null` | - | Removes a control point (path) or a vertex of the mesh (vertex, with its triangles) of a custom element, as with the Delete key: a control point takes with it the element of the outermost editable array containing it (e.g. the section of a lane point; customElement.remove removes from a given array). The point is deleted if no other element uses it |
| `customElement.reverse` | `element: ref` | - | Puts the points of a spline custom element in the opposite order: the spline goes the other way (e.g. its strip is on the other side), as the Reverse button |
| `customElement.setContainer` | `element: ref`<br>`container: ref = null` | - | Puts a custom element in a container (another custom element whose type can contain it), or out of any container (container: null) |
| `customElement.setMesh` | `element: ref`<br>`mesh: object` | - | Replaces the mesh of a custom element: vertices (point targets), triangles (indices), uvs ([u, v] per vertex) |
| `customElement.setPropRule` | `element: ref`<br>`rule: object = null` | - | Sets the prop rule of a custom element of a type with props containers (rule: {container: props container state, as in the prop rules of the roads}, null to remove it); the props are placed along the prop lines of its geometry |
| `customElement.setUV` | `element: ref`<br>`vertex: int`<br>`uv: vec2` | - | Sets the texture coordinates of a vertex of the mesh (types with editable uvs) |

### Prop placers

[PropPlacers](Core-Prop-Placers) use `customElement.create` and the normal `customElement.*` point, move, attachment and delete methods. Their point arrays are `spline` or `perimeter`; state includes `projectToGround`, spline settings and `propRule`, or polygon `seed` and `models`. Core-defined strip restrictions and model caps also apply to API edits and presets. Use `state.import` for nested model arrays and `state.setParam` for scalar values. Scoped strip profiles are reflected in the prop-element state schema. Props-container/element references accept custom-element owners through their existing `road` owner field.

`customElement.import(data)` applies the `points`/`elements` payload described in [Core Custom Elements](Core-Custom-Elements#converters), returning `{points: {localId: apiId}, elements: {localId: apiId}}`. It checks local IDs, references, meshes and cyclic attachments before applying. `updates`, `replace` and procedural `source` are forbidden. The normal 1 cm welding/anchor behavior applies; `weld: false` preserves a distinct new point. One local ID used repeatedly always shares that point.

`state.import(ref, values, append: string[] = null)` imports core parameter state, including nested arrays/custom city properties and object transforms. It normalizes numeric values against the core schema; `append` names arrays whose existing contents are retained. Other supplied parameters replace their current values. This is an undoable API for importer scripts; use `state.setParam` for ordinary scalar edits.

### `checks.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `checks.list` | - | object | The checks of the core: name, label, the kinds they check (customElement/<type>, propertyContainer/<type>, ...) |

### `converters.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `converters.list` | - | object | The converters of the core: name, label, the kinds and types they convert |

### `ghosts.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `ghosts.list` | - | object | The ghosts: the roads and intersections replaced by custom elements, with the elements replacing them |
| `ghosts.restore` | `element: ref` | - | Brings back a ghost: the custom elements replacing it are deleted |
| `ghosts.set` | `element: ref`<br>`ghost: bool = true` | - | Makes a road or intersection a ghost (hidden, not exported, kept for the elements connected to it), or a normal element again (ghost: false) |

### `meshes.*`

Every mesh instance has a mesh instance type (see [Core Custom Elements](Core-Custom-Elements#mesh-instance-elements)), in `settings.type`: it is the `type` of the element in `elements.list` and `elements.get`, and `types.list` with kind `meshInstance` lists the types with their parameters, `massPlacement`, `randomRotation` and `compatibleTypes`.

| Method | Parameters | Result | Description |
|---|---|---|---|
| `meshes.create` | `mesh: string`<br>`position: vec3`<br>`type: string = null`<br>`settings: state = null`<br>`rotation: vec3 = null`<br>`scale: vec3 = null`<br>`randomRotation: bool = false`<br>`onGround: bool = false` | int | Places a mesh instance of a mesh instance type (type: optional if the core has only one, or if the settings have it; onGround: on the layers the instances of the type are placed on) |
| `meshes.delete` | `mesh: ref` | - | Deletes a mesh instance |
| `meshes.eraseInRadius` | `center: vec3`<br>`radius: number`<br>`type: string = null`<br>`settings: state = null` | int | Deletes the mesh instances of the type within the radius (like the delete mode of the mesh tool; only for the types with massPlacement), returns how many |
| `meshes.projectToGround` | `mesh: ref` | - | Puts a mesh instance on the ground under it, on the surfaces it is placed on (with the terrain hidden, on those without the terrain, or at the zero height) |
| `meshes.replaceMesh` | `mesh: ref`<br>`newMesh: string` | int | Replaces the mesh of a mesh instance, keeping its transform (and id) |
| `meshes.scatter` | `mesh: string`<br>`center: vec3`<br>`radius: number`<br>`count: int`<br>`type: string = null`<br>`settings: state = null`<br>`randomRotation: bool = false` | int[] | Places count mesh instances at random points within the radius, on the ground (like the multiple placement of the mesh tool; only for the types with massPlacement) |
| `meshes.setType` | `mesh: ref`<br>`type: string` | - | Switches a mesh instance to one of the compatible types of its type (compatibleTypes): the parameters of both types are kept |
| `meshes.setTransform` | `mesh: ref`<br>`position: vec3 = null`<br>`rotation: vec3 = null`<br>`quaternion: quaternion = null`<br>`scale: vec3 = null` | - | Sets the position, rotation (euler angles in degrees, or quaternion) and scale of a mesh instance |

### `objects.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `objects.delete` | `object: ref` | - | Deletes the array element of a parametric object (the other parametric objects are generated by their element and can't be deleted) |
| `objects.get` | `object: ref` | object | A parametric object: its mesh and its transform relative to its base |
| `objects.projectToGround` | `object: ref` | - | Puts a parametric object on the ground under it, on the surfaces it is placed on (with the terrain hidden, on those without the terrain, or at the zero height) |
| `objects.setMesh` | `object: ref`<br>`mesh: string` | - | Replaces the mesh of a parametric object (if it allows a custom one) |
| `objects.setTransform` | `object: ref`<br>`localPosition: vec3 = null`<br>`localRotation: vec3 = null`<br>`localScale: vec3 = null` | - | Sets the transform of a parametric object relative to its base (rotation: euler angles in degrees), on the axes it allows |

### `props.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `props.element.meshes.add` | `element: ref`<br>`mesh: string` | - | Adds a mesh to the list of meshes of a props element |
| `props.element.meshes.remove` | `element: ref`<br>`index: int` | - | Removes a mesh from the list of meshes of a props element |
| `props.element.meshes.set` | `element: ref`<br>`index: int`<br>`mesh: string` | - | Replaces a mesh of the list of meshes of a props element |
| `props.element.setMesh` | `element: ref`<br>`mesh: string` | - | Sets the mesh of a props element with a single one |
| `props.elements.add` | `container: ref`<br>`list: string` | int | Adds a props element (the first preset of its first allowed type) to a list of a props container or element, returns its index |
| `props.elements.remove` | `container: ref`<br>`list: string`<br>`index: int` | - | Removes a props element from a list of a props container or element |

### `terrain.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `terrain.autoPaint.get` | - | object | The auto-paint rules of the city: each paints a layer where the terrain (as drawn) is within the slope (degrees) and height (meters) ranges, fading in over fadeSlope degrees and fadeHeight meters, with a strength (0-1); in order, under the painting by hand |
| `terrain.autoPaint.set` | `rules: any` | - | Replaces the auto-paint rules of the city: a list of {layer (name or id), minSlope, maxSlope, minHeight, maxHeight, fadeSlope, fadeHeight, strength}, all but layer optional (slopes 0-90 degrees, heights null for no limit) |
| `terrain.brush` | `mode: string`<br>`position: vec3`<br>`range: number = 3`<br>`intensity: number = 1`<br>`height: number = null`<br>`layer: any = null`<br>`softness: number = 0`<br>`shape: string = 'round'`<br>`rotation: number = 0`<br>`noiseScale: number = 20`<br>`seed: int = 0` | - | One step of a terrain brush at the position, range meters wide (radius): mode raise or lower (by intensity meters), smooth (towards the average of the neighbours), flatten (towards height, or the height under the center), level (flatten with intensity squared), noise (adds fractal noise up to intensity meters, noiseScale meters wide, seed), paint (layer solid where the brush is full), spray (layer blended with what is there by intensity) or erase (the painting by hand, by intensity). The blending modes take intensity as a strength (0-1). softness: the share of the radius over which the brush fades (0-1); shape: round, square or one of terrain.brush.shapes; rotation: degrees. layer: a layer name or id of terrain.layers.list (cores with a heightmap terrain) |
| `terrain.brush.shapes` | - | string[] | The shapes of the terrain brushes: round and square (shaped by the softness), then images |
| `terrain.conform.bake` | - | - | Copies the conformed terrain (the base with the stamps of the elements) into the base heights, as one terrain edit |
| `terrain.conform.refresh` | - | - | Makes the stamps of all the elements on the terrain again (they normally follow the changes of the elements) |
| `terrain.height` | `x: number`<br>`z: number`<br>`layer: string = 'visible'` | number | The height of the ground (terrain and generated meshes) under a point; layer: visible (the terrain as drawn: conformed to the elements when the core has a heightmap terrain) or base (the base heights the elements follow) |
| `terrain.heights.export` | `path: string`<br>`conformed: bool = false`<br>`size: int = 0`<br>`min: number = null`<br>`max: number = null` | object | Writes the heights as a 16-bit grayscale image, north up: PNG or raw (.r16/.raw) by the extension of path; conformed: as conformed to the elements (else the base heights); size: the pixels of a side (default the grid, see terrain.info); black is min and white max meters (default the lowest and highest height). Returns the range written |
| `terrain.heights.get` | `x: int`<br>`z: int`<br>`width: int`<br>`depth: int`<br>`encoding: string = 'base64'`<br>`layer: string = 'base'` | object | The heights (in meters) of an area of the heightmap grid (see terrain.info), row by row along z; encoding: base64 (little endian float32) or array (a list of rows); layer: base (edited, saved and followed by the elements, what terrain.heights.set writes) or conformed (the base with the stamps of the elements, drawn and exported, see terrain.info conform) |
| `terrain.heights.import` | `file: string`<br>`min: number = 0`<br>`max: number = null` | object | Sets the base heights from a grayscale image, north up (the first row is the +z edge): a 16-bit PNG, raw 16-bit (.r16/.raw, little endian, square) or an image of another format (8-bit); file: in the city or extra folders, or a full path. Black is min, white max meters (default 0 and the maxHeight of the terrain). The image is resampled to the grid, its corners on the corners of the terrain. Returns how many samples were clamped |
| `terrain.heights.set` | `x: int`<br>`z: int`<br>`width: int`<br>`depth: int`<br>`heights: any`<br>`encoding: string = 'base64'` | object | Sets the heights (in meters) of an area of the heightmap grid, as terrain.heights.get gives them; returns how many were out of the range of the terrain and clamped |
| `terrain.importHeightmap` | `file: string`<br>`scale: number = 1` | object | Sets the terrain heights from a grayscale image (in the city or extra folders), scale: the height of white (terrain.heights.import with min 0 and max scale) |
| `terrain.info` | - | object | The terrain settings, and the heightmap grid (gridSize samples per side, pixelSize apart; the sample x, z is at x * pixelSize + origin, z * pixelSize + origin) |
| `terrain.layers.add` | `name: string`<br>`texture: string = null`<br>`textureSize: number = null`<br>`color: any = null`<br>`fields: any = null`<br>`position: int = -1` | object | Adds a terrain layer to the city (at position, the end if not given); returns its id. texture: a file of the city folders (e.g. texture/rock.png), textureSize: meters per repetition, color: [r, g, b] 0-255, fields: values of the core's layer fields |
| `terrain.layers.exportMasks` | `folder: string`<br>`prefix: string = ''` | object | Writes the weight of every terrain layer, as drawn and exported (with the paints of the elements), as an 8-bit grayscale PNG <prefix><layer name>.png in the folder, north up, one pixel per grid sample; returns the files by layer name |
| `terrain.layers.get` | `x: int`<br>`z: int`<br>`width: int`<br>`depth: int`<br>`layer: string = 'visible'` | object | The layers of an area of the heightmap grid, row by row along z, as arrays of rows of layer ids (see terrain.layers.list): each sample has a base layer, an overlay layer and the weight of the overlay (blends, 0-255); empty if the core has no heightmap terrain. layer: visible (what is drawn and exported: the auto-paint rules, the painting by hand and the paints of the elements over it, with the holes) or painted (only the painting by hand, -1 for what is under it) |
| `terrain.layers.importMasks` | `masks: {string: string}` | object | Replaces the painting by hand with grayscale masks, north up, resampled to the grid: masks maps layers (names or ids) to images (in the city or extra folders, or full paths). Each sample keeps its two strongest layers; where the masks add up to less than white, what is under the painting (the default layer, the auto-paint rules) takes the rest |
| `terrain.layers.list` | - | object | The terrain layers of the city (cores with a heightmap terrain): id (stable, what the painting refers to), name (what the elements paint), texture (a file of the city folders, and texturePath where it was found), textureSize (meters per repetition), color (RGB 0-255) and the core's layer fields; in their order (the order of the export); the default layer, the auto-paint rules and the core's layerFields |
| `terrain.layers.move` | `layer: any`<br>`position: int` | - | Moves a terrain layer of the city (a name or id) to a position of the list (the order of the export) |
| `terrain.layers.remove` | `layer: any` | - | Removes a terrain layer of the city (a name or id): its painting by hand shows what is under it, its auto-paint rules are removed, the elements painting it paint nothing |
| `terrain.layers.reset` | - | - | Replaces the terrain layers and the auto-paint rules of the city with the core's defaults (the painting by hand stays, by layer id) |
| `terrain.layers.set` | `x: int`<br>`z: int`<br>`width: int`<br>`depth: int`<br>`layers: any`<br>`overlays: any = null`<br>`blends: any = null` | - | Paints layers by hand on an area of the heightmap grid: layers is a list of rows along z of layer names or ids (see terrain.layers.list), -1 or none for what is under the painting (erasing it); overlays and blends (optional, the same shape): a second layer per sample and its weight (0-255). The paints of the elements (roads, intersections, painted patches) stay over it |
| `terrain.layers.setDefault` | `layer: any` | - | Sets the layer (a name or id) of the samples nothing paints |
| `terrain.layers.update` | `layer: any`<br>`name: string = null`<br>`texture: string = null`<br>`textureSize: number = null`<br>`color: any = null`<br>`fields: any = null` | - | Changes a terrain layer of the city (a name or id): the values given (texture "" for none). Renaming a layer doesn't rename it in the elements: the types of the core and the patches paint the layers by name |
| `terrain.ramp` | `start: vec3`<br>`end: vec3`<br>`range: number = 5`<br>`softness: number = 0.3`<br>`onGround: bool = true`<br>`strength: number = 1` | - | Makes an even slope of the base heights from start to end, range meters wide on each side, fading over softness (0-1); onGround: from the terrain heights at the two points (else the y of start and end); strength: how much of the way to the slope (0-1) |
| `terrain.rescale` | `maxHeight: number`<br>`rescaleHeights: bool = false` | object | Changes the heightmap range to -maxHeight..+maxHeight, preserving elevations (within float precision) or scaling them around zero with rescaleHeights; rejects range-only changes that would clip terrain |

### `project.*`

| Method | Parameters | Result | Description |
|---|---|---|---|
| `project.settings.get` | - | object | The settings of the city: extra asset folders (of the city, and global) and ground overlay texture |
| `project.settings.set` | `extraFolders: string[] = null`<br>`overlayTexture: string = null` | object | Changes the settings of the city: extra asset folders of the city and ground overlay texture |

### `script.*`

Only while a Python script is running (see [Python Scripts](Python-Scripts)); otherwise they fail with `invalid_operation`.

| Method | Parameters | Result | Description |
|---|---|---|---|
| `script.alert` | `text: string`<br>`title: string = null` | - | Shows a message when the running script ends |
| `script.inputs` | - | any | The values entered in the input panel of the running script, by parameter name (enums as indices, arrays as lists of objects) |
| `script.log` | `text: string`<br>`level: string = 'info'` | - | Writes a line in the log of the program; level: info, warning or error |
| `script.progress` | `value: number`<br>`text: string = null` | - | Shows the progress of the running script (value from 0 to 1), with a text (null: keeps the last one) |
| `script.selection` | - | int[] | The ids of the elements selected or being edited when the running script was started |

### `view.*`

See [Images](#images).

| Method | Parameters | Result | Description |
|---|---|---|---|
| `view.camera.get` | - | object | The camera of the editor: position, forward direction, fov (vertical, degrees) |
| `view.camera.set` | `position: vec3`<br>`target: vec3` | object | Moves the camera of the editor to the position, looking at the target |
| `view.focus` | `ref: ref` | - | Moves the camera of the editor to show an element (as the zoom of the object list) |
| `view.render` | `camera: string = 'top'`<br>`elements: ref[] = null`<br>`bounds: number[] = null`<br>`center: vec3 = null`<br>`size: number = null`<br>`margin: number = 1.1`<br>`pitch: number = 50`<br>`yaw: number = 30`<br>`distance: number = null`<br>`position: vec3 = null`<br>`target: vec3 = null`<br>`fov: number = 50`<br>`width: int = 1024`<br>`height: int = 1024`<br>`layers: string[] = null`<br>`labels: string[] = null`<br>`labelSize: number = 14`<br>`highlight: ref[] = null`<br>`highlightColor: string = null`<br>`overlays: object[] = null`<br>`grid: number = 0`<br>`scaleBar: bool = false`<br>`background: string = null`<br>`transparent: bool = false`<br>`bestLod: bool = true`<br>`wireframe: bool = false`<br>`format: string = 'png'`<br>`quality: number = 0.9`<br>`path: string = null` | object | Renders the city offscreen and returns the image with the mapping between its pixels and the city coordinates, and the pixel positions of the labels and overlays |
| `view.screenshot` | `format: string = 'png'`<br>`quality: number = 0.9`<br>`path: string = null` | object | The view of the editor as the user sees it (with its panels) |
| `view.setTerrainHidden` | `hidden: bool` | object | Hides or shows the terrain (View->Hide terrain grid): a hidden terrain isn't drawn and the clicks and the placement snaps skip it, while the roads and the projected geometry still follow it; saved with the city preferences, not an undo step |
| `view.setToggle` | `name: string`<br>`on: bool` | object | Turns a visibility toggle of the core (see view.toggles) on or off; saved with the city preferences, not an undo step |
| `view.terrainHidden` | - | object | Whether the terrain is hidden (View->Hide terrain grid) |
| `view.toggles` | - | object | The visibility toggles of the core (in the View menu) and whether they're on |

### Dispatcher

| Method | Parameters | Result | Description |
|---|---|---|---|
| `batch` | `commands: [{method, params}]`<br>`atomic: bool = true` | list | Runs the commands as a single undo step (see [Batches](#batches)) |
| `api.methods` | - | list | Every method with its parameters |

### Core-defined spline choices

Road curve choices are filtered by their core type. In `state.schema`/`types.list`, the curve builtin has parallel `enumValues` (stable names) and `enumIds` (saved IDs), which need not be consecutive. `state.setBuiltin` accepts either. Existing `bezier`, `hermite` and `lowPoly` names keep their IDs 0?2. Custom element spline types continue to use an integer `curveType` parameter. Custom road split/merge calls use core callbacks and reject unsupported operations. See [Core Spline Types](Core-Splines).

Exporter JSON retains authored custom element spline controls in `points.spline` and road controls in `b64v3a_points` (`points` after decoding); these are distinct from evaluated preview samples.
