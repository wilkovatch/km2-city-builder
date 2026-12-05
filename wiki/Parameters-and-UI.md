# Parameters and UI

Most element types of a core are described by three files:

| File | Content |
|---|---|
| `parameters.json` | The user-editable parameters and the definitions (expressions computed from them). |
| `ui.json` | How the parameters are laid out in the editor panel. |
| `settings.json` | Element-specific settings (geometry, components, textures...), described on each element page. |

Building types use `line_*`, `building_*` and `side_*` prefixes for the three parts of a building; props, parametric object and custom city properties type files embed the same information in a single file (see their pages).

## `parameters.json`

```json
{
    "parameters": [ ... ],
    "loopVariables": [ "i" ],
    "staticDefinitions": [ ... ],
    "dynamicDefinitions": [ ... ],
    "lateDefinitions": [ { "category": "common", "definitions": [ ... ] } ]
}
```

Definitions and loop variables are described in [Expression Language](Expression-Language#definitions).

### Parameter fields

| Field | Description |
|---|---|
| `name` | Identifier, used as variable name in expressions and as key in the saved state. |
| `type` | See below. |
| `label` | String key of the field label. |
| `placeholder` | String key of the placeholder text of input fields. |
| `tooltip` | String key of the tooltip (optional). |
| `container` | Optional group name. The parameter's full name becomes `<container>_<name>`, which is the name to use in expressions and in `ui.json`. All parameters of a container can be saved and loaded as one preset with a `PRESET_<container>` UI element (MM2 uses it for railings: `rail_type`, `rail_height`, ...). Do not use underscores in container names or in the names of parameters inside a container. |
| `instanceSpecific` | If true, the value belongs to this element only and presets never overwrite it (for example a block number or a per-road traffic rule). Roads, intersections, building lines and polygonal buildings store it in a separate *instance state*. Custom elements keep it in their single state and exclude it from presets; reference parameters of custom element types are always instance-specific. |
| `reuseInNewRoads` | For an `instanceSpecific` parameter of a road type: a road created in the editor takes its value from the last road selected, with the values of its spline (see [Core Roads](Core-Roads#built-in-parameters)). The other instance-specific parameters start at their `defaultValue`, or empty. |
| `enumLabels` | For `enum`: string keys of the options. |
| `arrayProperties` | For `array`, see below. |
| `customCityPropertiesType` | For `customCityProperties`: name of a file in `customCityPropertiesTypes/`. |
| `objectInstanceSettings` | For `objectInstance`, see [Core Props and Objects](Core-Props-and-Objects#parametric-objects). |
| `range` | For `float` and `int` in a props type: the inclusive `[minimum, maximum]` and optionally the step, checked by the [prop placers](Core-Prop-Placers). |
| `defaultValueInArray` | Default value of the parameter when it is part of an array element or custom city properties and a new element is added. For `float`, `int` and `enum` write it with a decimal point (`5.0`), otherwise it is rejected with a warning. |
| `defaultValue` | For a parameter of a [mesh instance type](Core-Custom-Elements#mesh-instance-elements) (and for the inputs of the Python scripts): the value of a new instance. For an `instanceSpecific` parameter of a road type: its value in a new road (unless `reuseInNewRoads` takes it from the last road selected), e.g. `makeCoplanar` in the MM2 core. |

### Parameter types

| Type | Editor field | Value in state | In expressions |
|---|---|---|---|
| `bool` | Checkbox | `true`/`false` | float variable, 0 or 1 |
| `float` | Decimal input (empty is 0) | number | float variable |
| `int` | Integer input (empty is 0) | integer | float variable |
| `enum` | Dropdown (`enumLabels`) | index of the option | float variable |
| `string` | Text input | string | — |
| `terrainLayer` | Dropdown of the terrain layers of the city (cores with a heightmap terrain, see [Core Heightmap Terrain](Core-Heightmap-Terrain)) | the layer's name (unset: the first layer) | — |
| `texture` | Texture field + selector | relative texture path | — (referenced by name in `textures` lists) |
| `mesh` | Mesh field + selector | relative mesh path | — |
| `vec2`, `vec3` | none | vector | vector variable |
| `array` | Editable list | array of states | — |
| `customCityProperties` | Button opening a sub-panel | nested state | — |
| `meshList` | List of meshes with thumbnails, with Add, Change, Delete and Add empty buttons | list of strings | — |
| `objectInstance` | Button selecting the placed object | nested state | — |
| `reference` | Reference field: the name of the element, **Pick** (then click the element in the city: the handle under the mouse is green on the elements it accepts, red on the others; Pick again or Escape cancels) and **X** (no element). Also set by the converters and the API (`state.setParam` with the id of the element) | `{"kind": ..., "id": ...}`: another element of the city (`referenceTypes`: the kinds it accepts, `road`, `intersection`, `terrainPatch`, `buildingLine`, `customElement` or `customElement/<type>`; any element if missing). Not the element itself, a ghost or a deleted element | — (given to the Lua scripts of the [custom elements](Core-Custom-Elements)) |

Values not set yet read as 0, false, an empty string or a zero vector. Default values for new elements come from the presets (see [Core Templates and Presets](Core-Templates-and-Presets)).

#### `array`

```json
{
    "name": "trafficCars",
    "label": "TRAFFIC_CARS",
    "type": "array",
    "arrayProperties": {
        "maxElements": -1,
        "elementLabel": "carModel",
        "elementProperties": [
            { "name": "carModel", "label": "TRAFFIC_CAR_MODEL", "type": "mesh" },
            { "name": "frequency", "label": "TRAFFIC_CAR_FREQUENCY", "type": "float" }
        ]
    }
}
```

The element selected in the list is outlined in the city while the list is shown, if it has parametric objects (for example, the checkpoints of a race).

| Field | Description |
|---|---|
| `maxElements` | Maximum number of elements; 0 or negative for no limit. |
| `hint` | Optional string key of a text shown under the list, for example to say where the elements are created. |
| `subPanel` | The panel shows a button (with the label of the parameter) that opens the list in a sub-panel, instead of the list itself (default `false`). The state is the same either way. |
| `hideAddButton` | Remove the Add button of the list, for elements added some other way, such as a [property container command](Core-City-Properties#owned-elements-and-contextual-creation) (default `false`). |
| `elementProperties` | Parameters of each element (any type, including nested arrays, custom city properties and object instances). |
| `customCityPropertiesType` | Alternative to `elementProperties`: use the parameters of a custom city properties type. |
| `propsTypes` | Alternative to `elementProperties`, in a props type: the elements are props of these [types](Core-Props-and-Objects#groups), each with the parameters of its own type. |
| `elementLabel` | Name of the element parameter whose value is shown in the list (with `customCityPropertiesType`, the custom city properties type's `label` is used instead). Elements without a label are shown as "Element N". |
| `drawLine` | Draws a line through the parametric objects of the elements, in order (for example the points of a path). By default it is a thin yellow line whose width grows with the camera distance. Clicking the line selects the element that owns the array. Its collider is on the layer of the objects, so the placers that skip the objects (their `placerLayerMask`) skip the line too. |
| `lineSettings` | With `drawLine`, optional: how the line is drawn, see below. |

Array rows show mesh thumbnails when their label parameter is a `mesh` or `objectInstance`, or when the element has exactly one parameter of either type. This also works with parameters supplied by `customCityPropertiesType`. Display labels stay unchanged. If an element has several mesh parameters, choose one as `elementLabel` to show its thumbnail; otherwise the list stays text-only. Empty mesh paths have no thumbnail. Opening a mesh selector to change a value preselects that value and starts its rotating preview.

`lineSettings` turns the line into a strip lying on the points, facing up (e.g. something exported as a textured strip). The expressions can use the parameters of the element owning the array:

| Field | Description |
|---|---|
| `width` | Float expression: the width in metres. If not set, the line is thin and its width grows with the camera distance. |
| `texture` | The parameter (of type `texture`) of the element holding the texture of the line. If not set or empty, the line has the color of the handles. |
| `heightOffset` | Float expression: the height of the line above the points (0 if not set). |
| `arrowDirection` | Float expression: positive draws repeated arrows in point order, negative reverses them, zero or omitted draws none. Also works on the default thin handle line, without `width` or `texture`. Arrows follow the line's visibility and camera-dependent width. |
| `miterCorners` | If true, the sides keep the width at the corners (otherwise the line gets narrower there). |
| `uvs` | The texture coordinates (none if not set): `uScale` (float expression, u goes from 0 on the left side to this on the right one, 1 if not set), `vLength` (float expression, the length of the line for each unit of v; if not set or 0, v goes from 0 to 1 along the whole line) and `vRoundPerSegment` (with `vLength`, each segment between two points gets the whole number of units of v closest to its length, at least 1). |

For example, the decals of the MM2 core tile the texture in squares as wide as the decal, as the game does:

```json
"drawLine": true,
"lineSettings": {
    "width": "if(width > 0, width, 1)",
    "texture": "texture",
    "heightOffset": "0.02",
    "miterCorners": true,
    "uvs": { "uScale": "1", "vLength": "if(width > 0, width, 1)", "vRoundPerSegment": true }
}
```

The editor shows the list with Add, Edit, Delete, Clone, Move up and Move down buttons. Each element is edited in its own panel, with all its parameters stacked vertically (there is no `ui.json` for array elements, but a `customCityPropertiesType` can have a [layout](Core-City-Properties#panel-layout)). When an element has a single parameter of type `objectInstance` (for example a checkpoint), editing it selects the placed object directly.

#### `customCityProperties`

A button that opens a panel with the parameters of a custom city properties type (`customCityPropertiesTypes/<customCityPropertiesType>.json`), stored as a nested state. See [Core City Properties](Core-City-Properties#custom-city-properties-types).

## `ui.json`

```json
{
    "label": "PSDL_COMPATIBLE",
    "menuWidth": 1.5,
    "tabs": [
        {
            "label": "RD_TAB_MAIN",
            "elements": [
                { "name": "mainGroup", "width": 1.5 },
                { "name": "totalWidth", "width": 0.75 },
                { "name": "roadWidth", "width": 0.75 }
            ]
        }
    ]
}
```

| Field | Description |
|---|---|
| `label` | String key of the type's name, shown in the type dropdown. |
| `menuWidth` | Width of the panel, in units of 160 pixels (1.5 is the usual width). |
| `tabs` | One page per tab, with a button for each tab at the top of the panel (in two rows with four tabs or more). A tab `label` is a string key; an empty label is allowed for single-tab panels. |
| `elements` | Fields of the tab, in order. `name` is a parameter full name, a built-in group, a `PRESET_<container>` element, a `convert:<converter>` button (converting the element with a converter of the core, see [Core Custom Elements](Core-Custom-Elements#converters)), a `check:<check>` button (checking it with a check of the core, see [Core Checks](Core-Checks)) or a `label:<string key>` text (see below); `width` is in the same units as `menuWidth`. Elements are placed side by side, starting from the right (the first element of a row is the rightmost), and wrap to a new row when the sum of their widths exceeds `menuWidth`. A parameter field can also have `enabledWhen` (see below). |

Parameters that are not listed in any tab are still variables and still saved, but cannot be edited. `array` parameters always take a full row.

### Labels

A `label:<string key>` element shows a text, for example a title above fields side by side:

```json
{ "name": "label:TIME_OF_DAY", "width": 1.5 },
{ "name": "timeOfDay_professional", "width": 0.75 },
{ "name": "timeOfDay", "width": 0.75 }
```

`height` (optional, only for labels) is the height of its row, in units of 50 pixels (the height of a row of fields):

| `height` | Use |
|---|---|
| 0.4 (default) | One line of text above a row of fields, right above their titles. |
| 0.2 | One line of text above a row of buttons: the text stays one line tall and goes over the empty margin at the top of the buttons. |
| More | Text on more lines. |

Labels work in the `ui.json` of the elements and of the scripts and in the [layout](Core-City-Properties#panel-layout) of the custom city properties types, not in the `uiInfo` of props types and parametric objects.

### Disabled fields

`enabledWhen` (optional, on the parameter fields of the city elements) names a predicate of the [Lua scripts](Core-Lua-Scripts) of the core (`<module>.<function>`), with the same context as the `enabledWhen` of the [converters](Core-Custom-Elements#converters): `ctx.element` and `ctx.neighbors` (the roads of an intersection, the intersections of a road, the owners of a custom element), detached snapshots `{kind, id, state}`. The field is disabled (still shown, so the panel keeps its layout) while the predicate is false. It is checked again after every update of the city, and a preset field is always enabled. For example, the MM2 intersections enable their cable car rails only with 2 or 4 cable car roads:

```json
{ "name": "cableCarRails", "width": 0.75, "enabledWhen": "cableCars.intersectionAvailable" }
```

```lua
function M.intersectionAvailable(_, ctx)
    local count = 0
    for _, n in ipairs(ctx.neighbors) do
        if n.kind == "road" and n.state.cableCarLine then count = count + 1 end
    end
    return count == 2 or count == 4
end
```

It only disables the field: a value set before stays in the state, and whatever uses it (e.g. the condition of an [extra](Core-Extras)) must check what it needs.

### Built-in groups

Built-in groups insert the program's own controls (type and preset selectors, placement modes, built-in parameters). Each panel supports specific groups; the main group should normally be the first element of the first tab, since it contains the type selector and the end-editing button.

| Element type | Groups |
|---|---|
| Road | `mainGroup` (type, preset, point placement, projection, segments, smoothing, low-poly width, curve type), `intersectionGroup` (crosswalk sizes, intersection size increase and textures, road through intersection flags), `propsGroup` (props rule preset and one enable checkbox + edit button per props container) |
| Intersection | `mainGroup` (type, preset, size increase, seamless, merge buttons), `sidewalksGroup` (inner and outer segments of the sidewalks, the outer side skipping the crosswalks), `sidewalkListGroup` (list of the sidewalks, the overridden segments of the selected one) |
| Terrain patch | `mainGroup` (type, point placement, smoothing, projection, auto-close, texture) |
| Building line | `mainGroup` (type, preset, building list), `propertiesGroup` (loop, inverted direction, projection), `loopGroup` (automatic closing with presets) |
| Polygonal building | `mainGroup` (point placement, individual sides, the side of the walls or the list of the walls), `propertiesGroup` (type, preset, projection, height, roof texture) |
| Building | `mainGroup` (enabled sides, height, depth, roof texture, acute angle fix, side selection) |
| Building side | `mainGroup` (floors), `blocksGroup` (block dictionary) |
| Building block | `mainGroup` (block type) |
| Custom element | `mainGroup` (end editing, delete, type, optional property presets, restoring the ghost it replaces), `pointsGroup` (selected point, click mode, array elements), `splineGroup` (curve mode, resolution and Hermite controls for spline-driven types), `meshGroup` (texture coordinates of the selected vertex), `containerGroup` (container, contents, merge); see [Core Custom Elements](Core-Custom-Elements#parametersjson-and-uijson) |

Spline-driven custom element types use `splineGroup` for curve mode, resolution and Hermite controls, and `pointsGroup` for road-style point placement. Custom element type `createMenu` settings choose direct Create entries or a localized group; see [Core Custom Elements](Core-Custom-Elements#spline-driven-elements).

Props types and parametric objects have no groups: their `uiInfo` is a flat list of elements (see [Core Props and Objects](Core-Props-and-Objects)).

## Strings

All labels are string keys, resolved in the core's `strings/<language>.json` first and then in the program's base strings. A key that is not found anywhere is displayed as is (and logged), which makes missing strings easy to find. Set a string to `""` to show nothing (for example an unused tooltip). Some keys are built by the program from names in the core; they are listed in [Core Structure](Core-Structure#strings).
