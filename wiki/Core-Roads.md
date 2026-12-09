# Core Roads

A road type is a folder in `elements/roads/<type>/`:

```
roads/<type>/
├── ui.json
├── parameters.json
├── settings.json
└── components/<component>.json      components specific to this type
```

Components can also be placed in `elements/sharedComponents/`, where they can be used by several road types, intersection types and spline custom element types; a component is looked up in the type's own `components` folder first (then in those of the types it extends, see [Core Type Inheritance](Core-Type-Inheritance)).

The type name (folder name) is stored in each road's state and is used to name junction files (`<typeA>_<typeB>.json`), so it must not contain underscores.

The spline custom element types use the same component format (see [Core Custom Elements](Core-Custom-Elements#spline-driven-elements)).

## How a road is generated

1. The road curve is sampled into *sections* (one per segment boundary). For each section the program knows its center point, its direction and its `localRight` vector, rotated by the yaw and roll of the control points if the road has any (see [Rotated sections](#rotated-sections)).
2. The `sectionVertices` expressions give lateral offsets; section vertex `v<n>` is placed at `center + localRight * offset<n>`. These are the reference points of the cross section (edges of sidewalks, road, divider...).
3. If the type has a `postProcess` script, it can edit the sections (their centers, frames and section vertices), see [Post-processing](#post-processing).
4. Each **component** whose condition is true contributes a **cross-section** (a list of vertices, usually built from `v<n>`, heights and offsets) to every section, and faces that join each section to the previous one. Components can also have caps at the start and end of the road.
5. Faces are assigned to textures through `facesTextures` and `texturesMapping`; each texture becomes one submesh.
6. Anchors (for terrain patches and building lines), traffic lanes and props lines are computed from expressions at every section.

### Coordinate conventions

* Y is up, positions are in meters, and the coordinate system is left-handed.
* `localRight` is `normalize(cross(direction, up))`. In a left-handed system this vector points to the **left** of the direction of travel, so negative section offsets are on the right side (the MM2 core uses `v0` for the right edge, with an offset of `-0.5*totalWidth`, and `v6` for the left edge).
* Faces: a quad from vertex `j` to `j + 1` is visible from above when, looking along the direction of travel, vertex `j` is on the right and vertex `j + 1` on the left (that is, when the vertices are listed in increasing order of their offset along `localRight`). For vertical faces, think of the same rule rotated. If a face is invisible, swap the order of its two vertices.
* Cap triangles (start/end meshes) are visible from the side where they are listed clockwise.

### Rotated sections

The control points of a road can rotate its sections: a **yaw** around the vertical axis (positive to the right) and then a **roll** around the horizontal direction of the road (positive raises the right side, the side of the negative offsets). The values of the points are blended along the curve as the curve blends the points. A rotated section has:

* `localRight` rotated, and divided by the cosine of the yaw, so that the road keeps its width measured across it (the section vertices are farther apart along the skewed section).
* `localUp` rotated by the roll, so the parts built with it (heights, curbs, walls) lean with the road. The sections at an end connected to an intersection, and the roads through intersections, keep `localUp` vertical, as the intersections move their vertices only vertically.
* `localForward` rotated by the yaw (`cross(localUp, localRight)`).

A core that builds every vertex from `v<n>`, `localRight` and `localUp` needs nothing else. A road type can disable either rotation with `allowYaw` and `allowRoll` (for example, when the target game can't handle banked roads). The [post-processing](#post-processing) script of a type is told whether the road is rolled (`ctx.rolled`), e.g. to leave it as it is (the MM2 core doesn't make the sections of a rolled road coplanar).

## `settings.json`

```json
{
    "variableSections": false,
    "sectionVertices": ["-0.5*totalWidthI", "-0.5*roadWidthT", "-0.5*trueDivWidth", "0",
                        "0.5*trueDivWidth", "0.5*roadWidthT", "0.5*totalWidthI"],
    "anchors": ["v6-anchorH", "v0-anchorH"],
    "propsContainers": ["right", "left", "middle"],
    "propsLines": [ ... ],
    "trafficTypes": [ { "name": "forward", "color": [0, 128, 255] } ],
    "trafficLanes": [ ... ],
    "textures": ["texture0", "texture1"],
    "texturesMapping": { "singleRoad": [1], "sidewalk_left": [0] },
    "widths": ["totalWidth", "roadWidth"],
    "getters": { "totalWidth": "totalWidthI", "roadWidth": "roadWidthT", ... },
    "components": [
        { "name": "sidewalk_right", "condition": "hasRealSidewalks" },
        { "name": "singleRoad", "condition": "not isDouble" }
    ]
}
```

| Key | Required | Description |
|---|---|---|
| `sectionVertices` | yes | Float expression array: the lateral offsets of the section vertices `v0`, `v1`, ... |
| `variableSections` | no | If true, the dynamic definitions are evaluated before computing each section's vertices, so offsets can vary along the road (by default they only use parameters and static definitions). |
| `allowYaw` | no | Default true. If false, the yaw of the control points has no effect on roads of this type (see [Rotated sections](#rotated-sections)). |
| `allowRoll` | no | Default true. If false, the roll of the control points has no effect on roads of this type. |
| `yawRequires`, `rollRequires` | no | Name of a `bool` city property [injected on roads](Core-City-Properties#injectable-parameters). While it is off, the yaw or the roll can't be edited in the editor (its field and the rotation gizmo axis are disabled). This only limits the editing: a value already set still applies and is exported, and the API can still set it. |
| `anchors` | no | Vec3 expression array: one terrain anchor line per entry (evaluated at every section). Usually the outer edges of the road. Components can add more. Without anchors, terrain patches and building lines cannot snap to the road. |
| `endAnchors` | no | Vec3 expression array, evaluated at the first and the last section: the points of the road end, from left to right. The intersection at that end turns them into an anchor line across the end of the road (points within 1 cm of the previous one are skipped), for the points of the custom elements only (see [Core Custom Elements](Core-Custom-Elements#control-points)): e.g. all the points of the end section of a road converted to custom elements, not only the ones on the anchors of the junctions. These anchors are not shown to the terrain patches and building lines, nor used by the city-wide generators. |
| `components` | yes | List of `{name, condition}`: the components of the road, in drawing order. The condition is a boolean expression evaluated per section; it can depend on dynamic variables. |
| `textures` | yes | List of texture *names*: each entry is the name of a parameter (or state property) holding a texture path, or a built-in material (`_TRANSPARENT_`). One submesh per entry. |
| `textureFileWrap` | no | `true`: the textures repeat or clamp as their files say (as `fileWrap` of the meshes of the [custom elements](Core-Custom-Elements#geometry)), e.g. for the decal splines of a game that clamps some decal textures. Default `false`: they always repeat. |
| `texturesMapping` | yes | For each component, the list of indices into `textures` that its `facesTextures` values refer to. Component face texture `k` uses `textures[texturesMapping[component][k]]`. |
| `propsContainers` | yes | Names of the props containers of this road type (see [Props](#props-lines)). Can be empty. |
| `propsLines` | no | Props lines defined at road level (components can define more). |
| `trafficTypes` | if lanes are used | List of lane types with a `name` and an RGB `color` (0-255) used to draw them. |
| `trafficLanes` | no | Traffic lanes defined at road level (components can define more). |
| `postProcess` | no | `<module>.<function>` of the [Lua scripts](Core-Lua-Scripts) of the core: edits the sections once they are computed, see [Post-processing](#post-processing). |
| `extras` | no | Optional geometries made by [Lua scripts](Core-Lua-Scripts) while their conditions are true, e.g. decals along the road, see [Core Extras](Core-Extras). |
| `terrainStamp` | no | How the roads of this type flatten and paint the heightmap, in the cores whose heightmap is the real ground. See [Core Heightmap Terrain](Core-Heightmap-Terrain#stamps). |
| `geometryless` | no | Default false. If true, the roads of this type have no geometry, only their traffic, see [Roads without geometry](#roads-without-geometry). |
| `widths` | no | Names of the float parameters that are widths. With low-poly curves (or *adjust low-poly width*), they are multiplied at each section by `1 / cos(half the turning angle)` so that the road keeps its width at the corners. |
| `getters` | yes | Standard getters, see below. |

Keys not listed here are ignored by the program.

### Standard getters

Intersections, junctions and other parts of the program need some information about any road, regardless of its type. `getters` maps each standard name to a definition (or, for strings, a parameter) of the road type:

| Getter | Type | Used for |
|---|---|---|
| `totalWidth` | float | Full width of the road; used to size intersections. |
| `roadWidth` | float | Width of the drivable part; used for the intersection road surface. |
| `height` | float | Height of the road surface below the sidewalks (curb height); used by intersections. |
| `hasSidewalks` | bool | Whether the road has sidewalks (intersections check whether their roads agree). |
| `canBeSimplified` | bool | If true, a straight road with only two points is generated with a single segment. |
| `startCrosswalkTex`, `endCrosswalkTex` | string | Parameters holding the crosswalk textures of the start and end of the road, referenced by the intersection type settings. The crosswalk mesh itself is defined by the intersection type (see [Core Intersections](Core-Intersections#crosswalks)). |
| any other name | | Can be used in a junction's `standardFloatsBoolsAndInts`, `standardVec3s`, `standardVec2s` (see [Core Intersections](Core-Intersections#junction-files)). |

A getter that is missing, or points to a missing definition, logs a warning once and returns 0/false.

### Built-in parameters

Besides the core's parameters, every road has these built-in state properties (edited in `mainGroup` and `intersectionGroup`): `type`, `startCrosswalkSize`, `endCrosswalkSize`, `startIntersectionAdd`, `endIntersectionAdd`, `startIntersectionTexture`, `endIntersectionTexture`, `propRule`. Preset values for them should be provided by the templates.

These are in the instance state, so presets never store or change them: the values of the spline, `segments`, `segmentsPer100m`, `project`, `projectAll`, `lpf` (smoothing), `adjustLowPolyWidth`, `curveType` (0 Bézier, 1 Hermite, 2 low-poly), `subdivideEqually`, `hermiteTension`; and `startIntersectionStart`, `startIntersectionEnd`, `endIntersectionStart`, `endIntersectionEnd`, `intersectionMove`, `startConnectionHeight`, `endConnectionHeight`, `startConnectionHeightAuto`, `endConnectionHeightAuto`.

A road created in the editor takes the values of the spline from the last road selected (for the session, a loaded city starts over), keeping the curve type only if its type allows it. It also takes the instance-specific parameters of the core marked `reuseInNewRoads` (see [Parameters and UI](Parameters-and-UI)). Otherwise, and always for a road created with the API, they are the initial values in the `settings.json` of its road type, and the instance-specific parameters of the core start at their `defaultValue` (if they have one):

| Setting | Default | Sets |
|---|---|---|
| `defaultCurveType` | `0` | `curveType` |
| `segments`, `segmentsPer100m` | `10`, `false` | The same properties |
| `hermiteTension`, `subdivideEqually` | `0.5`, `false` | The same properties |
| `project`, `projectAll` | `true`, `false` | The same properties |
| `lpf` | `0` | The smoothing iterations |
| `adjustLowPolyWidth` | `false` | The same property |

### Per-end parameters

When two roads are merged into one (removing the intersection between them), the merged road keeps the parameters of one of them, except those of its end on the old intersection: these come from the far end of the other road. A parameter belongs to an end if the first word of its name that is `start` or `end` (in any case; words are separated by underscores or capital letters) says so, and the same name with that word swapped is the parameter of the other end. For example `endCrosswalkSize`, `startTrafficLight`, `rail_continueLeftOnEndIntersection` and `offL_end` are per-end parameters, `startIntersectionEnd` belongs to the start. Name the parameters of the ends this way so that they follow the merge. Nested states (the prop rule) are never per-end. If the other road is reversed by the merge, its `start` parameters go to the `end` of the merged road and vice versa, but left and right are not swapped.

## Post-processing

`postProcess` in `settings.json` names a function of the [Lua scripts](Core-Lua-Scripts) of the core (`<module>.<function>`) that can edit the sections of the road once they are computed, so that a core can apply its own geometric rules to the whole road (the MM2 core makes the sections coplanar with it, see below). The function is called once per rebuild, after the section vertices of every section and before the `common` late definitions, the meshes of the components, the anchors, the traffic lanes and the props lines, which are all made from its result. It gets the usual two arguments:

* `v`: the variables of the road (parameters, static definitions and built-in variables such as `hasStartIntersection`, `hasEndIntersection`, `throughIntersection`, `totalLength`, `segments`), as for the [script definitions](Core-Lua-Scripts#variables-v).
* `ctx`: a table with the sections and their sources:

| Field | Content |
|---|---|
| `sections` | One table per section, from the start of the road: `point` (the center), `direction`, `right` (the `localRight` of the section, with its width factor: the length of the unit of the offsets), `up`, `z` (the distance from the start), `t` (the curve parameter), `offsets` (the values of `sectionVertices`) and `vertices` (`v0`, `v1`, ... as `vec3`: `vertices[j]` is `point + right * offsets[j]`). |
| `controls` | `points`: the control points, from the start to the end; `rotations`: their yaw and roll (`vec2`, only if the road has rotations). |
| `rolled` | Whether some section is rolled. |
| `startTangent`, `endTangent`, `startIntersectionCenter`, `endIntersectionCenter` | The tangents imposed to the ends and the centers of the intersections, `nil` when there are none. |
| `road` | The road, as the `ctx` of the [script definitions](Core-Lua-Scripts#context-ctx) (`ctx.road:intersection("end")`, ...). `nil` for the pieces through the intersections. |
| `state`, `instanceState` | The values of the state and of the instance state of the road (built only if the script reads them). |

The function returns `nil` to leave the road as it is, or `{ sections = { [i] = { ... } } }` with the sections to change (by index, starting from 1), each with any of `point`, `right`, `up` (`vec3`) and `vertices` (one `vec3` per section vertex). The fields not given keep their value; `z`, `t` and `totalLength` are not computed again when a point moves. The result is checked before any of it is applied: an index out of range, an unknown field, a vector that is not finite, a zero `right` or a wrong number of vertices is reported once in the log (as an error of a script definition) and the road keeps all its sections. The same happens if the script fails.

The sections at an end on an intersection should be left as they are, or the intersection won't match the road (the program doesn't prevent it).

The same pass is available to the [spline custom elements](Core-Custom-Elements#spline-driven-elements).

### Example: make coplanar (MM2)

The colliders of the MM2 roads are quads, so the four corners of each section quad must be on one plane. The `psdl` road type has the parameter `makeCoplanar` (instance-specific, on by default with `defaultValue`, reused by new roads) and `"postProcess": "coplanar.postProcess"`. The script (`lua/coplanar.lua` of the core) rotates each section around its center so that its quad with the previous section is flat, where possible:

```lua
function M.postProcess(v, ctx)
    if not v.makeCoplanar or ctx.rolled then return nil end
    local result = {}
    for i = 2, #ctx.sections do
        -- ... dir: a direction across the section on the planes of the quads before and after it ...
        local cur = ctx.sections[i]
        local right = dir * cur.right:magnitude()
        local vertices = {}
        for j = 1, #cur.offsets do vertices[j] = cur.point + right * cur.offsets[j] end
        result[i] = { right = right, vertices = vertices }
    end
    return { sections = result }
end
```

## Built-in variables

Available in every expression of a road type, in addition to its parameters and definitions:

| Variable | Type | When | Meaning |
|---|---|---|---|
| `worldUp`, `worldRight`, `worldForward` | vec3 | always | `(0,1,0)`, `(1,0,0)`, `(0,0,1)`. |
| `totalLength` | float | always | Length of the road curve. |
| `segments` | float | always | Number of sections. |
| `startCrosswalkSize`, `endCrosswalkSize` | float | always | Built-in road parameters. |
| `hasStartIntersection`, `hasEndIntersection` | bool | always | Whether each end is connected to an intersection. |
| `throughIntersection` | bool | always | True for the road pieces generated across an intersection. |
| `startIntersectionNumberOfRoads`, `endIntersectionNumberOfRoads` | float | always | Number of roads of each intersection. |
| `startIntersectionPosition`, `endIntersectionPosition` | vec3 | always | Center of each intersection (zero if none). |
| `startDir`, `endDir` | vec3 | always | Direction of the curve at the start and at the end. |
| `z` | float | per section | Distance of the section from the start of the road. |
| `segment` | float | per section | Index of the section, from 1 to `segments`. |
| `localUp`, `localRight`, `localForward` | vec3 | per section | Section frame. `localUp` is `(0,1,0)` unless the section is rolled (see [Rotated sections](#rotated-sections)). |
| `v<n>` | vec3 | per section | Position of section vertex `n`. |
| `x<n>` | float | per section | Distance of `v<n>` from the section center. |
| `absX<n>`, `absY<n>`, `absZ<n>` | float | per section | World coordinates of `v<n>` (useful for world-aligned UVs). |
| `localUp0`, `localRight0`, `localForward0`, `localUp1`, `localRight1`, `localForward1` | vec3 | per road | Frame of the first (`0`) and last (`1`) section. |
| `v<n>_0`, `v<n>_1` | vec3 | per road | Section vertex `n` of the first and last section. |
| `x<n>_0`, `x<n>_1`, `absX<n>_0`, ..., `absZ<n>_1` | float | late definitions | As above, for the first and last section. |

The order of evaluation for each road is: parameters and global variables → static definitions → section vertices of every section → `common` late definitions → for each section: per-section variables, dynamic definitions, then for each active component its local definitions and mesh.

## Component files

```json
{
    "localDefinitions": [
        { "name": "divHeight", "type": "vec3", "value": "if(divider=1, -h, -h+localUp*dividerParam)" }
    ],
    "mainMesh": {
        "vertices": ["v1-h", "v2-h", "v4-h", "v5-h"],
        "uvs": ["vec2(zRd, 0)", "vec2(zRd, 1)", "vec2(zRd, 1)", "vec2(zRd, 0)"],
        "faces": [0, 2],
        "facesTextures": [0, 0]
    },
    "startMesh": { ... },
    "endMesh": { ... },
    "anchors": [ ... ],
    "propsLines": [ ... ],
    "trafficLanes": [ ... ]
}
```

All keys are optional.

| Key | Description |
|---|---|
| `localDefinitions` | Definitions evaluated for each section before this component's expressions, only if the component's condition is true. |
| `mainMesh` | The cross-section of the component, repeated at every section. |
| `startMesh`, `endMesh` | Caps, generated once with the variables of the first and last section respectively. |
| `anchors` | Additional anchor lines (vec3 array). |
| `propsLines`, `trafficLanes` | As in `settings.json`, active only when the component is. |

### Mesh description

| Key | Type | `mainMesh` | `startMesh`/`endMesh` |
|---|---|---|---|
| `vertices` | vec3 array | The cross-section vertices of this component at the current section. | The cap vertices. |
| `uvs` | vec2 array | One UV per vertex. | One UV per vertex. |
| `faces` | float array | One entry per quad: index `j` (0-based, within this component's vertices) creates the quad between vertices `j` and `j + 1` of the previous section and of the current section. | Triangles: three vertex indices per face. |
| `facesTextures` | float array | One entry per face: the index into `texturesMapping[component]`. | Same. |

All four keys accept the [expression array](Expression-Language#expression-arrays) forms, so the number of vertices and faces can depend on parameters (for example with conditional blocks). The number of `mainMesh` vertices must be the same at every section, otherwise the quads join the wrong vertices.

To get hard edges or texture seams, repeat a vertex: in MM2's `sidewalk_right`, the vertex list `["v0", "v1", "v1", "v1-h"]` with faces `[0, 2]` creates the sidewalk top (`v0`–`v1`) and the curb (`v1`–`v1-h`) as separate quads with their own UVs.

## Traffic lanes

```json
"trafficLanes": [
    {
        "type": "if(pedestrianStreet, 0, 1)",
        "condition": "not disableTraffic",
        "bounds": ["trafV0", "trafV1"],
        "lanes": { "for": "i; 0; forwardLanes", "value": "(i+0.5)/totLanes" }
    }
]
```

| Key | Description |
|---|---|
| `type` | Float expression: index into `trafficTypes`. |
| `condition` | Optional boolean expression (evaluated once per road). |
| `arrowDirection` | Optional float expression, evaluated once per lane group. Positive draws repeated arrows along the road's point order, negative reverses them, zero or omitted draws none. Available in both road settings and components. Arrows follow the existing lane visibility and do not change exported lane points. |
| `bounds` | Two vec3 expressions: the two edges of the lane group, evaluated at each section. |
| `lanes` | Float expression array: one lane per value, at that position between the two bounds (0 = first bound, 1 = second bound). |

Lane points follow the road's point order. Swapping the bounds changes the placement across the road; traffic types let the exporter distinguish their meaning. Set `arrowDirection` to show their travel direction in the editor, for example `"if(_GLOBAL_driveOnLeft, -1, 1)"` with an [injectable city property](Core-City-Properties#injectable-parameters). The lanes are drawn on the road while editing and exported as polylines named `traffic_<type>_<component>_<group>_<lane>` in the road's `fields.lanes` (see [Input and Output](Input-and-Output#export-format-ioexportedcity-ioexportedcitycs-and-cityencoderjson_export)), where the exporter turns them into the game's AI paths. Arrowheads are visual overlays; they never reverse the exported point order.

## Roads without geometry

A road type with `"geometryless": true` is for traffic laid over surfaces made by other elements (terrain patches, meshes, custom elements): its components have only `trafficLanes` (and props lines), no meshes, and its `textures` list is empty. The program then:

* gives the roads an empty mesh, and an invisible collider across their sections (from the first to the last section vertex), so that they can be clicked as any road. Their line is always shown, not only while they are selected;
* leaves them out of the geometry of their intersections: the junctions and the road surface are made from the other roads only, which are sized as if these roads weren't there. A road without geometry is still sized against all the others (and gets its intersection size increase, but no crosswalk), so its end stops at the edge of the intersection (see [Core Intersections](Core-Intersections#size-and-placement));
* gives an intersection whose roads all have no geometry no surface at all (no junctions, crosswalks or extra terrain pieces, and no error), only an invisible collider through the corners of its road ends.

They keep their sections, so they still need `sectionVertices` (the lanes are built from them) and the standard getters used by the intersections (`totalWidth`, `roadWidth`, `height`). Every road exports its section vertices (`fields.sectionVertices`, `sectionVertexCount` per section), which is what the exporter of a road without geometry has instead of a mesh; the export also tells which roads and intersections have no geometry (`fields.geometryless`). In the MM2 core this is the `bai` type (*BAI-only road*): its traffic goes in the BAI, in the rooms of the surfaces under it.

## Props lines

```json
"propsLines": [
    { "containerName": "right", "condition": "hasRealSidewalks", "bounds": ["v1", "v0"] }
]
```

A props line is a strip along the road, between two bounds, where props are placed. `containerName` must be one of the road type's `propsContainers`. The bounds are evaluated at each section; props are placed by distance along the middle of the strip, and by position across it (0 = first bound, 1 = second bound), according to the props types (see [Core Props and Objects](Core-Props-and-Objects)). The props line bounds are also exported as `props_<container>_start` and `props_<container>_end` lanes.

Users enable containers and fill them in the road's props tab (`propsGroup`). Each container needs the string `EDIT_PROP_CONTAINER_<NAME>` (container name in upper case).

## Example: a minimal road type

`elements/roads/simple/settings.json`:

```json
{
    "sectionVertices": ["-0.5*width", "0.5*width"],
    "anchors": ["v1", "v0"],
    "propsContainers": [],
    "textures": ["texture"],
    "texturesMapping": { "surface": [0] },
    "getters": {
        "totalWidth": "widthD",
        "roadWidth": "widthD",
        "height": "zeroHeight",
        "hasSidewalks": "noSidewalks",
        "canBeSimplified": "alwaysTrue"
    },
    "components": [ { "name": "surface", "condition": "true" } ]
}
```

`elements/roads/simple/parameters.json`:

```json
{
    "parameters": [
        { "name": "width", "label": "WIDTH", "placeholder": "WIDTH_PH", "type": "float" },
        { "name": "texture", "label": "TEXTURE", "placeholder": "TEXTURE_PH", "type": "texture" }
    ],
    "staticDefinitions": [
        { "name": "widthD", "type": "float", "value": "width" },
        { "name": "zeroHeight", "type": "float", "value": "0" },
        { "name": "noSidewalks", "type": "bool", "value": "false" },
        { "name": "alwaysTrue", "type": "bool", "value": "true" }
    ],
    "dynamicDefinitions": [
        { "name": "u", "type": "float", "value": "z/width" }
    ]
}
```

`elements/roads/simple/components/surface.json`:

```json
{
    "mainMesh": {
        "vertices": ["v0", "v1"],
        "uvs": ["vec2(u, 0)", "vec2(u, 1)"],
        "faces": [0],
        "facesTextures": [0]
    }
}
```

`elements/roads/simple/ui.json`:

```json
{
    "label": "SIMPLE_ROAD",
    "menuWidth": 1.5,
    "tabs": [
        {
            "label": "",
            "elements": [
                { "name": "mainGroup", "width": 1.5 },
                { "name": "intersectionGroup", "width": 1.5 },
                { "name": "width", "width": 1.5 },
                { "name": "texture", "width": 1.5 }
            ]
        }
    ]
}
```

Note that the getters point to definitions: numeric, boolean and vector getters need a definition of the right type (here `widthD` re-exposes the `width` parameter), while string getters point directly to a parameter.

To be usable, the road type also needs an intersection type with a junction for the pair `simple_simple` (see [Core Intersections](Core-Intersections)), the strings used as labels, and road presets in the templates (see [Core Templates and Presets](Core-Templates-and-Presets)).

## Custom spline curves

Road types can select their allowed `curveTypes` and `defaultCurveType`, including curves registered by the core. The shared evaluator covers geometry, editing, banking and custom split/merge operations. See [Core Spline Types](Core-Splines) for the registry and Lua callback contracts.
