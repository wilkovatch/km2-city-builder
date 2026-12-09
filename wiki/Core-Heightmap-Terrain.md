# Core Heightmap Terrain

In most cores the heightmap is only a reference surface: the elements are projected onto it, and the ground of the game is made of terrain patches (Midtown Madness 1 and 2 have no heightmap terrain). A core for a game whose ground is a heightmap (BeamNG.drive, for example) can declare a `terrain` object in its `settings.json`. The heightmap then becomes the real ground of the city:

* **Conformed to the elements.** The roads, intersections, buildings and custom elements whose types have a `terrainStamp` flatten the terrain under them, with a blended shoulder, as roads do in BeamNG.drive.
* **Painted.** The terrain has layers (grass, asphalt, dirt...), with soft transitions: a sample can blend two layers. Each city has its own layers (the core gives the defaults), edited in the terrain panel. The user paints them by hand with the brushes, auto-paint rules paint them by slope and height, the elements paint them under their footprint, and so do the terrain patches in `paint` mode, which have no mesh.
* **Textured.** The core can have the editor draw the terrain with a texture per layer, as a game engine's terrain editor does, instead of the reference grid (`display`).
* **Holes.** A stamp can cut a hole in the terrain, for a tunnel entrance. A hole has no collision either.
* **Exported.** The conformed heights, the layers and the holes go into the export JSON (see [Export](#export)), so the core's exporter writes them in the game's own format.

## Base and conformed heights

The program keeps two heightmaps:

* The **base** heights are what the user sculpts with the terrain brushes or the API. They are saved with the city and undone, and the elements are projected onto them.
* The **conformed** heights are the base with the stamps of the elements. They are drawn, collided with (clicks, raycasts) and exported. They are derived from the base and the elements, so they are not saved or undone themselves.

The conformed heights follow every change: a road edit restamps the area of the road, and a brush stroke recomputes the stamps of the elements it touches. The work is done in tiles of 512 samples. The elements follow the base, not the conformed terrain, so a road never digs itself deeper. A road's height comes from the base, and the terrain then moves to the road.

`terrain.conform.bake` copies the conformed heights into the base, as one undoable terrain edit. The stamps then start from the new base, so their shoulders blend a second time.

## `settings.json`

```json
"terrain": {
    "conform": true,
    "export": true,
    "layers": [
        { "name": "grass", "color": [92, 132, 60], "texture": "texture/terrain_grass.png", "textureSize": 8, "fields": { "groundModel": "GRASS" } },
        { "name": "asphalt", "color": [64, 64, 66], "texture": "texture/terrain_asphalt.png", "textureSize": 4, "fields": { "groundModel": "ASPHALT" } },
        { "name": "rock", "color": [120, 110, 100], "texture": "texture/terrain_rock.png", "textureSize": 3, "fields": { "groundModel": "ROCK" } }
    ],
    "defaultLayer": "grass",
    "layerFields": [
        { "name": "groundModel", "label": "BNG_GROUND_MODEL", "tooltip": "BNG_GROUND_MODEL_TOOLTIP", "type": "enum",
          "values": ["ASPHALT", "GRASS", "ROCK"], "default": "GRASS" }
    ],
    "autoPaint": [ { "layer": "rock", "minSlope": 35, "fadeSlope": 5 } ],
    "display": "textures"
}
```

| Key | Default | Description |
|---|---|---|
| `conform` | `true` | The stamps of the elements shape the terrain, and the layers are painted. With `false` the heightmap is drawn as it is (but still exported if `export` is set). |
| `export` | `true` | The terrain is written in the export JSON (see [Export](#export)). |
| `layers` | none | The layers of a new city (see [The layers of the city](#the-layers-of-the-city)), at most 32: `name` (used by the stamps, the patches and the exporters), `color` (RGB 0-255: the tint of the layer on the grid, and its colour if its texture is missing), `texture` (the texture the textured display draws it with: a file of the city folders, such as `texture/terrain_grass.png`; if the city doesn't have it, the same file in the core's `templates/_common` folder), `textureSize` (default 4: the size in meters of one repetition of the texture) and `fields` (the values of the `layerFields`). |
| `defaultLayer` | the first layer | The layer of the samples nothing paints. It isn't tinted in the editor. |
| `layerFields` | none | Values every layer has for the core's exporters (the physics surface of BeamNG, for example), edited with the layers: `name`, `label` and `tooltip` (string keys of the core), `type` (`string` or `enum`), `values` and `valueLabels` (string keys, the values themselves if missing) of an enum, `default` (the first value of an enum if missing). |
| `autoPaint` | none | The auto-paint rules of a new city (see [Auto-paint](#auto-paint)), with the layer by name. |
| `display` | `grid` | How the editor draws the terrain: `grid` (the reference grid, with the layers as a tint) or `textures` (the texture of each layer, without the grid). The textures are resized to 512 × 512 pixels. The ground overlay (*View*) still replaces them. |

Cores without a `terrain` object behave as before: no conformed heights, no layers, nothing more in the export JSON.

## The layers of the city

A new city (and a city saved before the layers were per city) takes the layers and the auto-paint rules of the core. From then on they are the city's own, saved with it (`terrain` in `city.json.gz`, see [Input and Output](Input-and-Output)): the *Layers* tab of the terrain panel and the API (`terrain.layers.add`, `update`, `remove`, `move`, `setDefault`, `reset`) add and remove them, rename them, reorder them and change their texture, tile size, colour and fields. Each change is one undo step.

* Every layer has an **id** (0-254) that stays the same when the layer is renamed or moved; the painting refers to the ids, so it doesn't change. The ids of the core's defaults are their positions in the core's list.
* The **elements paint the layers by name** (the `paintLayer` of the stamps and of the patches). Renaming a layer doesn't rename it in the types: an element whose layer is missing paints nothing, with a warning.
* The **order** of the list is the order of the export (`layers` in the export JSON, the material order of a game).
* **Removing** a layer is refused for the last one. Its painting by hand then shows what is under it, its auto-paint rules are removed, and if it was the default layer the first layer becomes the default.
* *Reset to the core's layers* (`terrain.layers.reset`) puts back the core's layers and rules; the painting stays, by id.

## Soft painting

A sample holds two layers at most: a base layer, an overlay and the weight of the overlay (the blend, 0-255). Painting a layer with a strength below 1 blends it with what is there: the layer grows towards the strength, and when a third layer comes the weaker of the other two gives way. Terrain3D's control map keeps the same; a game with one layer per sample (the BeamNG.drive terrain file) takes the stronger one.

A sample shows, from the bottom up:

1. the default layer;
2. the auto-paint rules, in order;
3. the painting by hand (where it has a layer; its blends go over what is under it);
4. the terrain patches painting a layer, in the order of the city (solid inside);
5. the stamps of the elements: their footprint and margin solid, their shoulder blended with what is under it when `paintFalloff` is set.

The edges of the patches and of the stamps' paint are anti-aliased: the samples within half a sample of the edge get the layer blended by their exact distance from it (a ramp one sample wide, centred on the edge). The blend drawn between the samples then puts the edge where the outline is, instead of on a staircase of samples. The shoulders of the stamps use the exact distance from the footprint too, so their slopes (and the auto-paint rules that follow the slope) don't step along the grid either.

Painting under a road changes nothing until the road is moved away. The painting turns with the city (*Rotate city*).

## Auto-paint

The auto-paint rules paint a layer where the terrain, as drawn (the conformed heights), is within a range of slope and height. They are the city's (the *Auto-paint* tab of the terrain panel, `terrain.autoPaint.get`/`set`), applied in order, a later rule over an earlier one, under the painting by hand:

| Key | Default | Description |
|---|---|---|
| `layer` | | The layer (by name in the core's `settings.json`, by id in the city and the API, which also take names). |
| `minSlope`, `maxSlope` | `0`, `90` | The slope range, in degrees. |
| `minHeight`, `maxHeight` | none | The height range, in meters (no limit if missing). |
| `fadeSlope`, `fadeHeight` | `0` | Degrees and meters inside the ranges over which the layer fades in (only from the limits that are set: not from 0° or 90°, or a missing height). |
| `strength` | `1` | The weight of the layer inside the ranges. |

The rules follow the terrain: a brush stroke, a road or an import repaints the area it changes.

## Stamps

Roads, intersections and custom elements get a `terrainStamp` in the `settings.json` of their type, and buildings in the `line_settings.json` (building lines) and `polygon_settings.json` (polygonal buildings) of their building type:

```json
"terrainStamp": {
    "enabled": "true",
    "depth": "0",
    "margin": "1",
    "falloff": "terrainFalloff",
    "falloffCurve": "smooth",
    "maxRaise": "20",
    "maxLower": "20",
    "priority": 1,
    "paintLayer": "asphalt"
}
```

Each value is an expression over the variables of the element (its parameters and static definitions), or a literal. The values are evaluated when the element rebuilds its geometry, so a parameter can drive them, like `terrainFalloff` in the example.

| Key | Default | Description |
|---|---|---|
| `enabled` | `true` | Boolean expression: whether the element stamps the terrain. |
| `depth` | `0` | How far below the element's surface the terrain goes, in meters. `0` puts the terrain level with the surface (the BeamNG core drives on it), a small positive value hides it under a road mesh. |
| `margin` | `0` | Width of the full-depth band around the footprint, in meters. |
| `falloff` | `0` | Width of the shoulder, in meters: the terrain blends from the stamp back to the base. |
| `falloffCurve` | `smooth` | `smooth` (smoothstep) or `linear`. |
| `maxRaise`, `maxLower` | unlimited | How far the stamp may raise or lower the base, in meters. A road on a deep embankment can keep part of its slope this way. |
| `priority` | `0` | Integer. Where two stamps overlap, the footprint of one always beats the shoulder of another. Between two footprints the higher priority wins, then the lower surface. Two shoulders are blended (see below). |
| `hole` | `false` | Boolean expression: the footprint is a hole in the terrain (no render, no collision), e.g. a tunnel entrance. |
| `paintLayer` | none | The layer painted under the footprint (and the paint margin). |
| `paintMargin` | the `margin` | Width of the band around the footprint painted with the layer, in meters. A game that draws one layer per terrain sample shows the painted band wherever the element's own geometry doesn't cover it, so a smaller paint margin keeps it under the element while the height margin stays wide. |
| `paintFalloff` | `false` | Boolean expression: the layer is painted over the shoulder too. |
| `level` | `outline` | Not an expression. The height of a footprint given as an outline (buildings, the `terrainFootprints` of the custom elements): `outline` (at the heights of its points: a sloping outline gives a sloping footprint), or flat at the `lowest`, `highest` or `mean` height of its points. Not used for the footprints made from a mesh. |

The footprint is made from the element's own mesh: the triangles facing up (normal y at least 0.5) are drawn on the heightmap grid, and the target height of each sample is the lowest such surface over it, minus `depth`. The margin and the shoulder are measured from the outline of these triangles (the exact distance, not the distance between samples), and take the target height of the nearest footprint sample. A road with raised sidewalks is stamped at the road surface under the road and at the top of the sidewalks under them. The samples within one sample of a lower surface go down to it (the plane of that surface at the sample, within its own heights): the terrain between two samples is interpolated, and a sample at the top of a sidewalk next to one at the road would lift it through the road surface in a staircase along the curb. The terrain rises under the sidewalk instead. The roads through an intersection are part of its mesh, so they are stamped with it. Types without a `terrainStamp` (and cores without terrain settings) don't change the terrain.

Where the shoulders of two stamps overlap (two footprints a few meters apart, at different heights), each moves the terrain towards its own target, with a share that grows to all of it at its own footprint (`weight / (1 - weight)`, the weight being 1 in the footprint and the margin and 0 at the end of the shoulder), and the strongest weight sets how far the base moves. The terrain then goes from one footprint to the other without a step, and still meets each footprint exactly. Each shoulder keeps its own `maxRaise` and `maxLower`.

### Buildings

The buildings stamp their footprint, not their mesh (the roof is the only surface facing up). A polygonal building has one footprint, its outline. A building line has one per building: the front of the building along the line and its back at the building's depth. The walls stand on the points (their ground line goes from point to point), so with `level` `outline` the terrain meets the bottom of the walls. With `lowest` the walls on the higher side end above the flat pad, and with `highest` the walls on the lower side go into the ground (the BeamNG core uses `highest`). An outline crossing itself isn't stamped. The footprints follow the edits of the building, its points and its states, like the meshes.

### Custom elements

A custom element type with a `terrainStamp` stamps the up-facing triangles of the meshes of its geometry, like a road. Its geometry script can give the shapes to stamp instead, with `terrainFootprints` in its result (they are not drawn). A rail bed can then be wider than the rails, and a tunnel portal can cut the hole of its mouth:

```lua
return {
    meshes = meshes,
    terrainFootprints = {
        {outline = {p1, p2, p3, p4}},                    -- a closed outline (triangulated), levelled by `level`
        {vertices = bedVertices, triangles = bedTriangles}, -- triangles: 0-based indices, as for the meshes
        {outline = mouth, hole = true}                   -- only cuts the terrain (no heights, no paint)
    }
}
```

With `terrainFootprints` (even an empty list) the mesh isn't stamped. The other values (`depth`, `margin`, `paintLayer`, `hole`...) apply to all the footprints of the element, except those with `hole = true`, which only cut the terrain where they are. Spline custom elements and prop placers stamp their mesh.

## The terrain panel

*Edit→Toggle terrain edit menu* opens the terrain panel. In the cores with a heightmap terrain (a `terrain` object in their settings) it has three tabs: *Tools*, *Layers* and *Auto-paint*. In the other cores, where the terrain is only the reference grid, it has the tools only, without tab buttons. The tools work for every core (the heights of an MM2 city too); the paint tools appear with the layers.

| Tool | What it does | Shift | Ctrl+click |
|---|---|---|---|
| Raise | Raises the terrain (strength 1: 10 m per second, or 1 m per click) | lowers | |
| Smooth | Moves the heights towards the average of their neighbours | | |
| Flatten | Moves the heights towards the height under the start of the stroke, or the *Fixed height* | | picks the fixed height |
| Ramp | Drag from the start to the end: an even slope between the two points, as wide as the brush, fading over its softness | | |
| Noise | Adds fractal noise (*Noise scale*: the size of the largest bumps, *Seed*) | subtracts it | |
| Paint | Paints the layer, solid inside the brush and blended on its soft edge | erases the painting | picks the layer |
| Spray | Paints the layer little by little, blending it with what is there | erases softly | picks the layer |

The brush has a *Size* (its radius in meters), a *Strength* (0-1), a *Softness* (the share of the radius over which it fades out, with a smooth curve) and a *Shape*: round, square, or one of the grayscale images of `Textures/TerrainBrushes` (from Terrain3D), with a *Rotation*. With *Continuous* the brush works while the button is held (by its strength per second), otherwise once per click. A stroke is one undo step. The settings are preferences, kept between sessions.

Keys: `[` and `]` make the brush smaller and bigger, `1`-`7` pick the tools in the order of the toolbar (see *Help→Controls*).

The *Layers* tab lists the layers of the city with their texture, and edits the selected one: name, *Make default*, texture, tile size, colour and the core's layer fields. The *Auto-paint* tab lists the rules and edits the selected one.

The API has the same brushes: `terrain.brush` (one step: `raise`, `lower`, `smooth`, `flatten`, `level`, `noise`, `paint`, `spray`, `erase`, with `range`, `intensity`, `softness`, `shape`, `rotation`), `terrain.brush.shapes` and `terrain.ramp`. `terrain.layers.set` paints whole areas (with `overlays` and `blends`).

## Painted terrain patches

A terrain patch type can paint a layer instead of having a mesh, with two settings in its `settings.json` (see [Core Terrain Patches](Core-Terrain-Patches)):

```json
{ "terrainMode": "paint", "paintLayer": "layer" }
```

| Key | Description |
|---|---|
| `terrainMode` | `mesh` (the default: the patch is a mesh, as in the cores without terrain), `paint` (the patch paints a layer and its mesh is hidden) or `both`. |
| `paintLayer` | The layer: the name of a parameter of the patch, or a layer name. The parameter is best of type `terrainLayer`, a dropdown of the city's layers that stores the name (see [Parameters and UI](Parameters-and-UI)); a `string` holding a layer name works too, and an `enum` gives the position of the layer in the city's list. |

The patches paint in the order of the city: a later patch paints over an earlier one. The stamps of the elements paint over the patches.

## Import and export of images

*Edit→Import/export heightmap* and the API read and write the terrain as images, for other terrain tools and for the games' own importers. The images are north up, as seen from above (the first row is the +z edge), and the grid samples are on the corners of the pixels, so an image exported and imported again at the same size gives the same samples.

* **Heights** (`terrain.heights.import`, `terrain.heights.export`): 16-bit grayscale PNG or raw 16-bit (`.r16`/`.raw`, little endian, square); the import also reads any image Godot reads (8-bit). Black and white are two heights in meters: the import takes them (default 0 and the `maxHeight` of the terrain), the export writes the lowest and highest heights unless given, and returns them. The export writes the base heights, or the conformed ones, one pixel per sample or at a given size. The import is one undo step, and the image is resampled to the grid.
* **Layers** (`terrain.layers.exportMasks`, `terrain.layers.importMasks`): one 8-bit grayscale mask per layer, its weight, named after the layer. The export writes the layers as drawn (with the paints of the elements). The import replaces the painting by hand: each sample keeps its two strongest layers, and where the masks add up to less than white, what is under the painting (the default layer, the auto-paint rules) takes the rest. In the panel, the import reads `<layer name>.png` from a folder.

EXR is not supported: Godot reads and writes it only in the editor, not in the released program.

## Export

When the core's `terrain.export` is true, the export JSON has a `terrain` object:

```json
"terrain": {
    "size": 1024, "resolution": 1024, "samples": 1025, "pixelSize": 1.0, "origin": -512, "maxHeight": 200,
    "heightsFile": "city.heights.f32", "layersFile": "city.layers.u8", "overlaysFile": "city.overlays.u8",
    "blendsFile": "city.blends.u8", "holesFile": "city.holes.u8",
    "layers": ["grass", "asphalt", "dirt"], "defaultLayer": 0,
    "layerInfo": [ { "name": "grass", "texture": "texture/terrain_grass.png", "texturePath": "C:/.../texture/terrain_grass.png",
                     "textureSize": 8, "color": [92, 132, 60], "fields": { "groundModel": "GRASS" } } ]
}
```

The samples are in files next to the JSON (file names relative to its folder): the conformed heights in meters (little-endian float32), and one byte per sample for the stronger layer (its index in `layers`), the weaker one, the weight of the weaker one (0-127, 0 for the stronger layer alone) and the holes (1 for a hole). A game that keeps one layer per sample takes `layersFile` alone. `layers` and `layerInfo` are the city's layers, in their order: `layerInfo` has their texture (`texturePath`: the file found in the city folders, or null), tile size, colour and the core's layer fields. The rows go along +z from the origin corner, each row along +x: sample (x, z) is at (`origin + x * pixelSize`, `origin + z * pixelSize`), in the coordinates of the program (left-handed, y up). When the program runs an exporter it deletes the files with the JSON. `city.exportJson` leaves them next to its file.

Terrain patches that paint a layer have `terrainMode` (`paint` or `both`) and `paintLayer` (the name of the layer). An exporter can skip the mesh of `paint` patches: their layer is already in the layers file.

`Files/python/ExportedTerrain.py` reads the files:

```python
from ExportedTerrain import ExportedTerrain
terrain = ExportedTerrain.load(json_path, data.get("terrain"))   # None without terrain
terrain.height(x, z), terrain.layer(x, z), terrain.hole(x, z)    # by sample
terrain.overlay(x, z), terrain.blend(x, z)                       # the weaker layer and its weight
terrain.layer_info[i]                                            # name, texture, texturePath, textureSize, color, fields
terrain.sample_height(px, pz)                                    # bilinear, at a city position
heights, layers, holes = terrain.numpy_arrays()                  # [z, x] numpy arrays
overlays, blends = terrain.numpy_blends()
```

The cores without a `terrain` object have no `terrain` in their export JSON, and no new keys in their patches, so their exporters see the same file as before.

## API

| Command | Description |
|---|---|
| `terrain.info` | Also `conform` (whether the terrain is conformed to the elements) and `layers` (their names). |
| `terrain.height` | `layer`: `visible` (default, the conformed terrain) or `base`. |
| `terrain.heights.get` | `layer`: `base` (default) or `conformed`. |
| `terrain.heights.import`, `terrain.heights.export` | The heights as 16-bit images (see [Import and export of images](#import-and-export-of-images)). |
| `terrain.layers.list` | The layers of the city: id, name, texture (and the file found), tile size, colour, fields; the default layer. |
| `terrain.layers.add`, `update`, `remove`, `move`, `setDefault`, `reset` | Edit the layers of the city (by name or id), one undo step each. |
| `terrain.layers.get` | The layers (ids) of an area of the grid, row by row: `layers`, `overlays` and `blends`, and the holes. `layer`: `visible` (default: what is drawn and exported) or `painted` (only the painting by hand, -1 where none). |
| `terrain.layers.set` | Paints layers by hand on an area of the grid (names or ids, -1 or `none` to erase), with optional `overlays` and `blends`, as one undo step. |
| `terrain.layers.importMasks`, `terrain.layers.exportMasks` | The layers as grayscale masks. |
| `terrain.autoPaint.get`, `terrain.autoPaint.set` | The auto-paint rules of the city. |
| `terrain.brush` | One step of a brush: `raise`, `lower`, `smooth`, `flatten`, `level`, `noise`, `paint`, `spray` (with a `layer`) or `erase`, with `softness`, `shape` and `rotation`. |
| `terrain.brush.shapes` | The shapes of the brushes. |
| `terrain.ramp` | An even slope between two points. |
| `terrain.conform.bake` | Copies the conformed heights into the base (undoable). |
| `terrain.conform.refresh` | Makes the stamps of all the elements again (they normally follow the changes on their own). |

See [Scripting API](Scripting-API) for the parameters.

## In the editor

With the `grid` display the layers are drawn as a tint over the grid (the default layer is not tinted), in the colours of the city's layers, blended. With `textures`, Terrain3D's own material draws the textures of the two layers of each sample, blended, and a decal shows the brush: its weight as a red tint (with its shape, softness and rotation) inside a white circle. The engine side (Terrain3D control map and texture assets, collision with holes) is described in [Engine Abstraction](Engine-Abstraction).

This page was written with Claude Code.
