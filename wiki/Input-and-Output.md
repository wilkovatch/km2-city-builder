# Input and Output

The classes in `Scripts/IO` save and load cities, export them for the core exporters, and load the meshes and textures used by a city.

## Saving and loading a city

### File format: `IO.SavedCity` (`IO/SavedCity.cs`)

`city.json.gz` is a gzip-compressed UTF-8 JSON serialization of the `SavedCity` struct. Names and text parameters preserve Unicode characters; older ASCII saves are also valid UTF-8 and remain readable.

The struct contains:

| Field | Content |
|---|---|
| `heightmapResolution`, `terrainSize`, `maxHeight` | Terrain settings. |
| `heightMap` | Terrain heights: raw bytes from `GameEngine.Terrain.GetHeightBytes`, Deflate-compressed, Base64-encoded (empty for a new city). |
| `terrain` | The terrain layers of the city (cores with a [heightmap terrain](Core-Heightmap-Terrain)): `layers` (`id`, `name`, `texture`, `textureSize`, `color`, `fields`), `defaultLayer` (an id) and `autoPaint` (the rules, layers by id). Omitted for the other cores; a city without it takes the core's layers. |
| `terrainPainting` | The layers painted by hand: three planes of one byte per heightmap sample, in the order of `heightMap`: the base layer ids, the overlay layer ids (255: what is under the painting) and the weights of the overlays (0-255), Deflate-compressed, Base64-encoded. Omitted when nothing was painted. The older `terrainLayers` (one plane of layer indices, before the layers were per city) is still read. |
| `terrain` | Only for the cores whose heightmap is the real ground (`terrain.export` in their `settings.json`): the grid, and the names of the files next to the JSON with the conformed heights, the painted layers (the stronger and weaker layer of each sample and the blend) and the holes, and the layers of the city (`layers`, `layerInfo`). See [Core Heightmap Terrain](Core-Heightmap-Terrain#export); `Files/python/ExportedTerrain.py` reads them. The program deletes the files with the JSON after running an exporter. |
| `cityProperties` | State of the city properties. |
| `meshes` | Mesh instances: `id`, `name`, `mesh` (relative path), `settings` (with the mesh instance type, `type`), `position`, `scale`, `rotation`. |
| `roads` | `id`, `name`, `state`, `instanceState`, control `points`, `pointRotations` (yaw and roll of each point in degrees, missing when they are all zero), `startIntersectionId`, `endIntersectionId` (-1 if none). |
| `intersections` | `id`, `name`, `roads` (road ids), `center`, `state`, `instanceState`. |
| `terrainPoints` | Every terrain point, with what it is anchored to: `linkType` (`None`, `Point`: an anchor of a road or intersection, `Line`: a point on a link between two terrain points, `Column`: the vertical line of a terrain point, `Centre`: the center of an intersection), `elementType` + `elementId` + `anchorIndex` to find the anchor, `percent` for line links, and the `dividing` flag. |
| `terrainPatches` | `id`, `name`, `state`, perimeter and internal point ids. Older cities can also have `borderMeshes`: they are ignored (with a warning) and a core migration converts them. |
| `buildingLines` | `id`, `name`, `state`, `instanceState`, line point ids, `buildings` (states) and `sides` (states). |
| `polygonalBuildings` | `id`, `name`, `state` (with the shared side `sideState`), `instanceState`, `points` (terrain point ids) and `wallStates` (the side state of the wall starting at each point, null for none; missing if no wall has one). |
| `customElements` | `id`, `name`, `state` (type and parameters; reference parameters as `{kind, id}` with the indices of the save), `points` (the structure of the control points of the type, with terrain point ids), `meshVertices` (terrain point ids), `triangles`, `uvs`, `containerId` (-1 if none), `source` (`{kind, id}` of the ghost it replaces). |

Roads and intersections have `ghost` when they were replaced by custom elements, the terrain points `rotation` and `scale` when they are rotatable and scalable points of custom elements (all left out otherwise).

Vectors and quaternions use the serializable structs from `States.Utils` and are in program coordinates. Element states are `ObjectState`s, so they appear as plain JSON objects with the parameter names as keys.

### `CityEncoder.JSON` (`IO/Export/CityEncoder/Formats/JSON.cs`)

Writes a `SavedCity` (with gzip when used for the city save). `EncodeCityAsync` runs over a few frames so that the progress bar can be shown, and returns null on success or the error message; `EncodeCity` runs it and shows the result in an alert.

### `CityDecoder.JSON` (`IO/Import/CityDecoder/Formats/JSON.cs`)

Loads a city:

1. Erases the current city and checks the versions (`CheckVersion`): no core in the preferences, or a core version different from the installed one, means a migration is needed; a city saved with a newer core feature version or an unknown core is an error.
2. Runs the migration if accepted (`Files/python/migrate.py`, see [Core Python Integration](Core-Python-Integration#migrations)).
3. Checks the Python modules of the core.
4. Loads the preferences (strings, formats, Python server), decompresses and deserializes the save and decodes its heightmap on a worker thread, then creates the terrain (from the saved heights or flat) on the main thread. Sets the city properties and recreates mesh instances, roads, intersections, terrain patches (with their terrain points, resolving the anchors they are attached to), building lines and custom elements. Presets are reloaded from the city folder on first use.
5. Stores the file in the `LastCity` setting (unless `LoadOptions.rememberAsLastCity` is false).

`DecodeCityAsync(manager, filename, options)` returns a `LoadResult` (`success`, or an `error` code and message); if the city can't be loaded it is closed. The questions (migration, missing Python modules) and the errors go through `options.interaction` (`Operations.IInteraction`): the editor's popups by default (`UiInteraction`), the answers given in advance for scripts (`FixedInteraction`). The progress is reported to `options.progress` as well as shown on the progress bar.

The worker reads plain managed data only; Godot nodes, meshes, textures and colliders stay on the main thread. Element creation yields after about 50 ms of work per batch, so the batch size follows the cost of the elements. Mesh instances use their saved names directly, avoiding a search through the existing instances for a temporary automatic name. Automatic `ElementManager` updates are suspended while loading; the loader explicitly rebuilds the roads and intersections before resolving their terrain anchors, and the complete city is updated after loading.

Loaded terrain points start with a hidden handle containing only their transform and logic. Its mesh and collision shape are created when the point is first shown, with the color, scale and movement layer already set. Large custom element geometry rebuilds then use the isolated Lua workers described in [Geometry Generation](Geometry-Generation#custom-elements).

The type and Lua caches are cleared once after loading the preferences, before recreating elements. The final UI refresh invalidates panel controls for the new city without constructing hidden editors or reloading the types a second time; panels initialize when opened.

### `CityExporter` and `CityImporter` (`IO/Export/CityExporter.cs`, `IO/Import/CityImporter.cs`)

* `CityImporter.LoadCity(manager, path)` sets the working directory to the folder of `city.json.gz`, clears the material cache and runs `CityDecoder.JSON`. `LoadCityAsync(manager, folder, options)` does the same and returns the `LoadResult`.
* `CityExporter.SaveCity(manager, path, gzipped)` dispatches by file extension: an extension matching a core exporter's `format` opens that exporter's dialog; `.json` writes the city save (gzipped) or the export JSON (plain); anything else shows an error.
* `CityExporter.SaveCityWithExporter(exporter, flags, manager, path)` writes the export JSON next to the output file and then runs the exporter's `export.py` asynchronously in its own console window, deleting the JSON when it finishes (see [Core Python Integration](Core-Python-Integration#exporters)). `ExportWithExporterAsync` does the same and returns the exit code and output of the exporter; without a console window (`showConsole` false, used by scripts) the output is captured. `FindExporter`, `GetExporterFlags` and `GetLockedFlags` find an exporter by format and compute its flags from their defaults and the `enables`/`disables` rules.

### Export format: `IO.ExportedCity` (`IO/ExportedCity.cs`) and `CityEncoder.JSON_Export`

The export JSON is meant for core exporters. Unlike the save, it contains the **generated geometry** of every element, not just its parameters. All coordinates are in the program's left-handed system. Large numeric arrays are Base64-encoded; the prefix of each field name tells the format:

| Prefix | Content |
|---|---|
| `b64v3_` | One Vector3: 3 little-endian float32. |
| `b64v2_` | One Vector2: 2 float32. |
| `b64q_` | One quaternion: 4 float32 (x, y, z, w). |
| `b64ia_` | int32 array: a uint32 element count followed by the values. |
| `b64v3a_` | Vector3 array: a uint32 *float* count (3 × vectors) followed by the floats. |
| `b64v2a_` | Vector2 array: a uint32 float count (2 × vectors) followed by the floats. |
| `b64f_` | Facade instances: a dictionary of lists of lists of 4×4 matrices, each one encoded as a float array (count + 16 floats). |

`Files/python/DecodeExportedJson.py` decodes all of them recursively and strips the prefixes, so exporters normally see plain lists.

The elements are encoded by `CityEncoder.ExportGeometry` (`IO/Export/CityEncoder/ExportGeometry.cs`), which builds the material and mesh dictionaries and encodes one element at a time; `JSON_Export` writes the whole city with it, and the scripting API gives the geometry of single elements with it (`elements.geometry`, see [Scripting API](Scripting-API#geometry)).

Top-level structure (`ExportedCity`):

| Field | Content |
|---|---|
| `materialDict` | Every material used, with `id` and `data.texture` (the texture path). |
| `meshDict` | Every mesh file used by props and mesh instances: `name` (path) and bounds. |
| `roads` | `data` (see below), `points`, intersection ids. |
| `intersections` | `data`, `center`, `roads` (ids), `roadsThrough` (road pieces generated across the intersection, same format as roads). |
| `terrainPatches` | `data`, perimeter and internal points. With a heightmap terrain, the patches painting a layer also have `terrainMode` and `paintLayer`. |
| `buildingLines` | `data`, `linePoints`, `sides`, `buildings` (each with `front`, `left`, `right`, `back` sides, `roof` and splines). Each side has its merged `data.mesh`, plus `meshDict`, `facades` and `paramMeshes` with the block instancing data. With `exportCells` in the side type's settings (see [Core Buildings](Core-Buildings#side_settingsjson)), each facade also has its grid: `origin` (the low end of its start), `right` (horizontal unit vector along it), `normal` (outwards), `length`, and `cells`, one per block: `floor` (from the bottom; the ground floor is 0 when the side has one), `part` (`upper`, or `bottom`, `middle` and `top` for the parts of the ground floor), `slice` (the first slice of the block along its floor), `count` (identical texture blocks merged into one), `block` (index in the side's `blockDict`), and `x`, `y`, `width`, `height` in the facade's frame (corners at `origin + right * x + up * y`). |
| `polygonalBuildings` | `data` (with the merged mesh and collider), `points` (the points of the outline, in its order), `wallPoints` (for each wall, the index of the point its edge starts at; the edge goes to the next point), `selfIntersecting` (the outline crosses itself), `roof` and `walls` (buildings as in the building lines, with only the `front` side). |
| `meshInstances` | `id`, `name`, `type` (the mesh instance type, null for the parametric objects), `settings`, `reference` (`meshId` into `meshDict`, position, scale, rotation). |
| `customElements` | The custom elements, see [Core Custom Elements](Core-Custom-Elements#export). The roads and intersections have `ghost` (replaced by custom elements: their geometry is not to be exported). |
| `cityProperties` | State of the city properties. |
| `typeAncestry` | For every type of the core: `category` (its folder in `elements`), `name` and `ancestry` (the type, then the types it extends, nearest first; see [Core Type Inheritance](Core-Type-Inheritance#exporters)). |
| `cityFolder` | The folder of the city project, with its own `geometry` and `texture` folders (MM2 packs them in the `.ar` archive). |
| `searchFolders` | The folders the relative asset paths are looked for in, as the editor does: the city folder, then the extra folders (e.g. the common folder of the core). For the files an exporter makes from the textures of the city, e.g. the ones of the [generators](Core-Generators). |

`BaseData` (the `data` field of most elements):

| Field | Content |
|---|---|
| `name` | Node name. |
| `fields` | The public fields of the element's generator, converted with `States.Utils.GetFieldsAsState`: in particular `state`, `instanceState`, `runtimeState` where present, plus scalar fields. For roads it also contains `lanes`: the traffic lanes and props line bounds, each with `name` and `b64v3a_points`. |
| `mesh` | `MeshData`: vertices, normals, UVs and `submeshes` (`materialId` into `materialDict` and the triangle indices). |
| `collider` | Same format, when the element has a separate collider mesh. |
| `propLines` | The placements of the road's prop rule, grouped by container name, in order, each a `MeshReference` (at its placement point, as the mesh instances). A place without a model has `meshId` -1, and the placements given by a [script](Core-Props-and-Objects#the-placement-callback) can have `data`. |

## Meshes and textures

### `MeshImporter` (`IO/Import/MeshImporter.cs`)

`LoadMesh(name, parent)` resolves the path with `PathHelper.FindInFolders`, then:

* `.obj`: loaded with the bundled Dummiesman OBJ importer (`CustomPackages/OBJImport`).
* An extension listed in the core's `customMeshFormats`: requested from the Python server (`mesh|<path>`) and decoded by the nested `MeshResponseReader`, which builds materials, LOD groups, meshes and child objects (the response format is in [Core Python Integration](Core-Python-Integration#mesh-response)).
* A name ending with `@handle`, a missing file or a loading error: a fallback cube (handle material or transparent material).

`GetSupportedFormats` returns `obj` plus the core's custom formats (used by the mesh selector). The `MeshDecoder` interface and its empty `Formats` folder are the extension point for meshes decoded directly in C#.

Mesh material textures are checked beside the mesh (beside the material file for OBJ) first. If missing, the same relative asset path is searched in the city folder, then the global and local paths. The texture filename is also searched directly in those roots, so a path can point at a shared texture folder. This applies to OBJ materials and the texture references returned by a core, including references without extensions.

### `TextureImporter` (`IO/Import/TextureImporter.cs`)

`LoadTexture(path)` dispatches by extension: `tga`, `dds` (DXT1, DXT3, DXT5, and uncompressed RGB, RGBA or luminance with bit masks such as RGB565 and ARGB4444, base level only with generated mipmaps; loaded flipped, top row at v = 0, like the textures of the cores), `bmp` (uncompressed or bitfields) through the C# decoders in `TextureDecoder/Formats` (`TGA`, `DDS`, `BMP`, implementing the `TextureDecoder` interface), `jpg`/`png` through Godot, and the core's `customTextureFormats` through the Python server (`texture|<path>`; `LoadTexture(path, out clamp)` also gives the axes where the file clamps). `FindTexture(nameWithoutExtension)` tries every supported extension in each search folder, in the order `tga, dds, bmp, jpg, jpeg, png`, then the custom formats. `FindMeshTexture(folder, filename, withoutExtension)` adds the nearby-folder priority and search-path fallback used by mesh materials.

### `BufferedBinaryReader` (`IO/BufferedBinaryReader.cs`)

A fast little-endian binary reader over a stream with an internal buffer (MIT licensed code by Jackson Dunstan), used by the texture decoders.

### `MaterialManager` (`IO/MaterialManager.cs`)

Caches one material per texture path.

* `GetMaterial(name)` resolves the path, loads the texture and creates a `Standard` material with it; textures with an alpha channel get the cutout blend mode. A missing texture gives a magenta material named after the path, so it is still exported with its name.
* `GetMaterial(name, absolute, fileWrap: true)`: for a texture whose file clamps (the flags of the [texture response](Core-Python-Integration#texture-response)), a copy of its material clamped on those axes (`_ClampUV` of the Standard shaders, half a texel inside the edges); the material itself otherwise. The copies are kept apart: `GetClampedMaterials` gives each with the material it copies, and the exporter treats them as that material.
* Built-in names: `_TRANSPARENT_` (a translucent material used for invisible terrain patches and fallback meshes) and `_HANDLE_`.
* `GetTextureName(state, entry)`: resolves an entry of a type's `textures` list: a built-in material name is used as is, anything else is the name of a state property containing the texture path.
* `GetHandleMaterial(color)`: unlit colored material for handles and lines.
* `GetAllMaterials` (used by the exporter), `ClearCache`, `SetBlendMode`.
