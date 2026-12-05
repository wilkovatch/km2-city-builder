# Core Heightmap Terrain

In most cores the heightmap is only a reference surface: the elements are projected onto it, and the ground of the game is made of terrain patches (Midtown Madness 1 and 2 have no heightmap terrain). A core for a game whose ground is a heightmap (BeamNG.drive, for example) can declare a `terrain` object in its `settings.json`. The heightmap then becomes the real ground of the city:

* **Conformed to the elements.** The roads and intersections whose types have a `terrainStamp` flatten the terrain under them, with a blended shoulder, as roads do in BeamNG.drive.
* **Painted.** The terrain has layers (grass, asphalt, dirt...). The user paints them by hand with the terrain brush, the elements paint them under their footprint, and so do the terrain patches in `paint` mode, which have no mesh.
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
        { "name": "grass", "color": [92, 132, 60], "texture": "texture/terrain_grass.png", "textureSize": 8 },
        { "name": "asphalt", "color": [64, 64, 66], "texture": "texture/terrain_asphalt.png", "textureSize": 4 },
        { "name": "dirt", "color": [126, 98, 70], "texture": "texture/terrain_dirt.png", "textureSize": 6 }
    ],
    "defaultLayer": "grass",
    "display": "textures"
}
```

| Key | Default | Description |
|---|---|---|
| `conform` | `true` | The stamps of the elements shape the terrain, and the layers are painted. With `false` the heightmap is drawn as it is (but still exported if `export` is set). |
| `export` | `true` | The terrain is written in the export JSON (see [Export](#export)). |
| `layers` | none | The painted layers, at most 32: `name` (used by the stamps, the patches and the exporters), `color` (RGB 0-255: the tint of the layer on the grid, and its colour if its texture is missing), `texture` (the texture the textured display draws it with: a file of the city folders, such as `texture/terrain_grass.png`; if the city doesn't have it, the same file in the core's `templates/_common` folder) and `textureSize` (default 4: the size in meters of one repetition of the texture). |
| `defaultLayer` | the first layer | The layer of the samples nothing paints. It isn't tinted in the editor. |
| `display` | `grid` | How the editor draws the terrain: `grid` (the reference grid, with the layers as a tint) or `textures` (the texture of each layer, without the grid). The textures are resized to 512 × 512 pixels. The ground overlay (*View*) still replaces them. |

Cores without a `terrain` object behave as before: no conformed heights, no layers, nothing more in the export JSON.

## Stamps

Roads and intersections get a `terrainStamp` in the `settings.json` of their type:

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
| `priority` | `0` | Integer. Where two stamps overlap, the footprint of one always beats the shoulder of another. Between two footprints the higher priority wins, then the lower surface. Between two shoulders the stronger one wins. |
| `hole` | `false` | Boolean expression: the footprint is a hole in the terrain (no render, no collision), e.g. a tunnel entrance. |
| `paintLayer` | none | The layer painted under the footprint (and the margin). |
| `paintFalloff` | `false` | Boolean expression: the layer is painted over the shoulder too. |

The footprint is made from the element's own mesh: the triangles facing up (normal y at least 0.5) are drawn on the heightmap grid, and the target height of each sample is the lowest such surface over it, minus `depth`. A road with raised sidewalks is stamped at the road surface, not at the top of the sidewalks. The roads through an intersection are part of its mesh, so they are stamped with it. Types without a `terrainStamp` (and cores without terrain settings) don't change the terrain.

## Painting by hand

The terrain editor (*Edit→Toggle terrain edit menu*) has a *Paint layer* modifier in the cores with layers: it paints the chosen *Layer* in a circle of the brush *Range*, or erases the painting (*(erase painting)*). The API does the same with `terrain.brush` (`mode: "paint"`, `layer`) and `terrain.layers.set`.

The painting by hand is the base of the layers, as the base heights are for the heights: it is saved with the city (`terrainLayers`, see [Input and Output](Input-and-Output)) and undone, and the elements paint over it. A sample shows, in order of priority: the layer of a stamp's footprint, else of the last terrain patch painting it, else the layer painted by hand, else the default layer. Painting under a road changes nothing until the road is moved away. The painting turns with the city (*Rotate city*).

## Painted terrain patches

A terrain patch type can paint a layer instead of having a mesh, with two settings in its `settings.json` (see [Core Terrain Patches](Core-Terrain-Patches)):

```json
{ "terrainMode": "paint", "paintLayer": "layer" }
```

| Key | Description |
|---|---|
| `terrainMode` | `mesh` (the default: the patch is a mesh, as in the cores without terrain), `paint` (the patch paints a layer and its mesh is hidden) or `both`. |
| `paintLayer` | The layer: the name of a parameter of the patch (an `enum`, whose index is the index of the layer, or a string holding a layer name), or a layer name. |

The patches paint in the order of the city: a later patch paints over an earlier one. The stamps of the elements paint over the patches.

## Export

When the core's `terrain.export` is true, the export JSON has a `terrain` object:

```json
"terrain": {
    "size": 1024, "resolution": 1024, "samples": 1025, "pixelSize": 1.0, "origin": -512, "maxHeight": 200,
    "heightsFile": "city.heights.f32", "layersFile": "city.layers.u8", "holesFile": "city.holes.u8",
    "layers": ["grass", "asphalt", "dirt"], "defaultLayer": 0
}
```

The samples are in three files next to the JSON (file names relative to its folder): the conformed heights in meters (little-endian float32), the layer index of each sample (one byte) and the holes (one byte, 1 for a hole). The rows go along +z from the origin corner, each row along +x: sample (x, z) is at (`origin + x * pixelSize`, `origin + z * pixelSize`), in the coordinates of the program (left-handed, y up). When the program runs an exporter it deletes the files with the JSON. `city.exportJson` leaves them next to its file.

Terrain patches that paint a layer have `terrainMode` (`paint` or `both`) and `paintLayer` (the name of the layer). An exporter can skip the mesh of `paint` patches: their layer is already in the layers file.

`Files/python/ExportedTerrain.py` reads the files:

```python
from ExportedTerrain import ExportedTerrain
terrain = ExportedTerrain.load(json_path, data.get("terrain"))   # None without terrain
terrain.height(x, z), terrain.layer(x, z), terrain.hole(x, z)    # by sample
terrain.sample_height(px, pz)                                    # bilinear, at a city position
heights, layers, holes = terrain.numpy_arrays()                  # [z, x] numpy arrays
```

The cores without a `terrain` object have no `terrain` in their export JSON, and no new keys in their patches, so their exporters see the same file as before.

## API

| Command | Description |
|---|---|
| `terrain.info` | Also `conform` (whether the terrain is conformed to the elements) and `layers` (their names). |
| `terrain.height` | `layer`: `visible` (default, the conformed terrain) or `base`. |
| `terrain.heights.get` | `layer`: `base` (default) or `conformed`. |
| `terrain.layers.get` | The layer indices and the holes of an area of the grid, row by row. `layer`: `visible` (default: what is drawn and exported) or `painted` (only the painting by hand, -1 where none). |
| `terrain.layers.set` | Paints layers by hand on an area of the grid (names or indices, -1 or `none` to erase), as one undo step. |
| `terrain.brush` | `mode: "paint"` with a `layer` (name, index, or `none` to erase) paints a circle. |
| `terrain.conform.bake` | Copies the conformed heights into the base (undoable). |
| `terrain.conform.refresh` | Makes the stamps of all the elements again (they normally follow the changes on their own). |

See [Scripting API](Scripting-API) for the parameters.

## In the editor

With the `grid` display the layers are drawn as a tint over the grid (the default layer is not tinted), in the colours of the core. With `textures`, Terrain3D's own material draws the texture of each layer, and a decal shows the circle of the brush. The engine side (Terrain3D control map and texture assets, collision with holes) is described in [Engine Abstraction](Engine-Abstraction).

This page was written with Claude Code.
