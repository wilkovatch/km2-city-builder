# Core Custom Elements

Core-defined [PropPlacers](Core-Prop-Placers) add spline strips or polygon distributions using this same element lifecycle. Their `settings.propPlacer` configuration defines the shape, permitted props types or model fields, and placement logic.

The procedural elements (roads, intersections, terrain patches, building lines) are built into the program: they generate their geometry from a few parameters, which keeps them easy to edit but limits them to what those parameters can describe. A core can also define **custom elements**: element types of its own, made of control points, an optional mesh and parameters, whose geometry is built by a Lua script of the core. What they represent is up to the core: they can map directly to the primitives of the game (for Midtown Madness 2, the attributes of the rooms of the PSDL file), or be higher-level objects that have no procedural equivalent (the MM2 decals and trains, built along a spline).

A type is one of five kinds, given by its settings: **control point-based** (a tree of control points, `controlPoints`), **mesh-based** (an editable mesh, `mesh`), **spline-based** (`spline`, see [Spline-driven elements](#spline-driven-elements)), **point-based** (a single point, `point`, see [Point elements](#point-elements)) and **mesh instance-based** (a single mesh placed with a transform, `meshInstance`, see [Mesh instance elements](#mesh-instance-elements)).

A procedural element can be turned into custom elements by a **converter**: a Python script of the core that receives the element as it would be exported and returns the custom elements that replace it. The roads and intersections converted stay in the city as hidden **ghosts**, so that the elements connected to them keep their geometry. Files that follow an element as it is edited (e.g. a model fitted to the roads it joins) are made by a [generator](Core-Generators) instead.

```
<CoreName>/
├── elements/customElements/<type>/   one folder per type (optional folder)
│   ├── settings.json
│   ├── parameters.json
│   └── ui.json
├── lua/                               the geometry and constraint functions of the types
└── converters/<name>/                 one folder per converter (optional folder)
    ├── converter.json
    └── convert.py
```

The types can extend each other as the other folder types (see [Core Type Inheritance](Core-Type-Inheritance)); the category is `customElements`.

## Types

### `settings.json`

```json
{
    "controlPoints": [
        { "name": "sections", "label": "CE_SECTIONS",
          "array": { "min": 2, "defaultCount": 2, "defaultStep": [0, 0, 10] },
          "children": [
              { "name": "left", "label": "CE_LEFT_EDGE", "defaultPosition": [-4, 0, 0] },
              { "name": "right", "label": "CE_RIGHT_EDGE", "defaultPosition": [4, 0, 0] }
          ] }
    ],
    "mesh": null,
    "container": null,
    "geometry": "psdl.roadWithoutSidewalks",
    "constraints": null,
    "creatable": true,
    "propsContainers": ["right", "left"],
    "propsPresetType": "psdl"
}
```

| Key | Description |
|---|---|
| `controlPoints` | The control points (see below); omitted for spline-driven types. |
| `spline` | Optional road-style spline settings (see [Spline-driven elements](#spline-driven-elements)); cannot be combined with `controlPoints`, `mesh` or a Lua `geometry` function. |
| `point` | Optional single point settings (see [Point elements](#point-elements)); cannot be combined with `controlPoints`, `spline`, `mesh`, `derivedPoints` or `container`, and needs a Lua `geometry` function. |
| `createMenu` | `{ "direct": true }` lists the type directly using its `ui.json` label (`label`, a string key, optional: the text of the direct entry in the Create menu, e.g. a short one under a `submenu`; the `ui.json` label stays the full name used everywhere else, such as the panel and the default name of the elements). Otherwise `{ "group": "STRING_KEY" }` groups it with types using the same localized group key. Missing: the generic Custom element group. The creation panel lists only types in the selected group. `submenu` (a string key, optional, in both forms) lists the entry (the direct one, or the group's) in a Create submenu with that name instead of directly in Create; types of one group should use the same `submenu`, as the first one found is used. |
| `geometryLayer` | Collision layer index for generated geometry (default `7`). A projected overlay can use another layer and omit that layer from its projection mask, so overlays do not project onto each other. |
| `castShadows` | The meshes of the geometry cast shadows (default `true`). Turn it off for what is only an aid in the editor. |
| `propertyContainerCategory` | Optional category of an eligible selected city-property container to own newly created elements; see [Core City Properties](Core-City-Properties#owned-elements-and-contextual-creation). Also supported on mesh-instance types. |
| `roadEndAnchors` | The points of the elements can also be attached to the free ends of the roads (see [Control points](#control-points)), default `false`. |
| `placementPoints` | Optional list of paths of `controlPoints` (`"start"`, `"group.left"`, outside the arrays) placed with one click each when an element is created, in this order: each click attaches the point to the anchor, road end, point or segment clicked, or puts it free on the ground. The first click creates the element; the other points of the list wait on the first one until they are clicked (the geometry script gets them at the same position), and the points not in the list keep their `defaultPosition`. While the next point is placed, the last one placed is yellow (larger than the handle of the anchor it is on) and a yellow line goes from it to where the next one would go. An element whose listed points are all still on the first one is incomplete, like a road with one point: closing its editor deletes it, and undo and redo skip that state. The editor's click mode **Place the points one by one** places them again. A click on another point of the same element is ignored, and a point shared with other elements leaves them first. Not with `spline`, `point`, `mesh`, `propPlacer` or `derivedPoints`. |
| `requiresPropertyContainer` | Hide the Create entry unless an accepting property container is selected (default `false`). |
| `replacesReference` | Optional name of a `reference` parameter of the type. While an element owned by a property container is shown (its container is selected), the custom element or mesh instance it references is hidden in the editor, with its handles and colliders, for example a race bridge replacing a city bridge in that race. It is shown again when the container is deselected, the reference is cleared or changed, or the element is deleted. An element owned by no container hides nothing, and its panel doesn't show the field of that parameter (a new element shows it when it is created inside a selected container). Only the editor view changes: the exporters decide what a replacement means. |
| `placementObject` | For a spline with an `objectInstance` parameter: its name. The first creation click positions this object; later clicks append spline controls. The object and controls remain independently editable. |
| `mesh` | Set if the element has a mesh: `uvs` (`"none"`, `"editable"`: stored with the element and edited in its panel, `"script"`: given by the geometry script), `defaultVertices` (offsets from where a new element is created) and `defaultTriangles`. |
| `container` | Set if the elements of the type can contain other custom elements: `contains`, the types they can contain. |
| `geometry` | `<module>.<function>` of the `lua` folder: builds the geometry shown in the editor (see [Scripts](#scripts)). |
| `constraints` | `<module>.<function>`: moves points after others were moved (see [Scripts](#scripts)). |
| `derivedPoints` | `{flag, function}`: while the bool parameter `flag` is on, the control points are computed by `function` (`<module>.<function>`) from the other custom elements converted from the same element, and can't be edited (see [Derived points](#derived-points)). |
| `creatable` | Listed in Create (default `true`); `createMenu` selects a direct entry or a group. |
| `presets` | Enable property presets for this type (default `false`), stored in the city's `presets.json` under `customElement/<type>`. The standard load/save/reset/unlink/sync controls appear in `mainGroup`, and the type is listed in preset management. |
| `defaultPreset` | Optional initial property values for new elements, combined with the type's built-in defaults. For types with presets enabled, these also seed Default when a city has no preset category yet. Existing categories are preserved. New-city templates should provide the same Default explicitly. |
| `labelParameter` | Optional full parameter name (including its container prefix, e.g. `sign_text`) whose current value labels the element in city-property contents lists, custom-element contents and pickers, and the object list. Strings and path parameters are displayed directly; bool, float, int and enum follow array-list formatting; `objectInstance` displays its `meshPath`. Missing, blank, unknown or unsupported values fall back to the stored object name. Zero and false are valid labels. This selects a declared parameter, not an expression or nested path. Labels refresh after edits and undo/redo without changing selection or scroll. Stored names, list ordering, editor titles, reference fields, API names and exports are unchanged. Applies to custom elements, not standalone mesh-instance types. |
| `propsContainers` | The props containers of the prop rule of the elements (`propRule` in their state, as the prop rules of the roads, see [Core Props and Objects](Core-Props-and-Objects)): the props are placed along the `propLines` of the geometry (see [Geometry](#geometry)) and exported with the element. |
| `propsPresetType` | The prop rule presets listed in the panel: the ones of this type (e.g. a road type with the same containers); all if not set. |
| `terrainStamp` | How the elements shape the heightmap terrain (cores with a heightmap terrain): the up-facing triangles of their meshes, or the `terrainFootprints` of the geometry script, with the same keys as the stamps of the roads (see [Core Heightmap Terrain](Core-Heightmap-Terrain#custom-elements)). |

#### Control points

Custom elements can host `objectInstance` parameters using the ordinary parametric-object machinery. Their panel buttons and clickable models open the transform editor and return to the custom-element panel. The object state is saved with the element; preview objects are not automatically exported as city mesh instances. Core exporters read their parameter state explicitly when needed.

Each node of `controlPoints` is a point, or a group of points if it has `children`. A node with `array` is repeated (a list of points, or of groups):

| Key | Description |
|---|---|
| `name` | Unique among its siblings, without dots. |
| `label` | String key shown in the editor. |
| `children` | The nodes of a group. |
| `array` | `min`, `max` (0: no limit), `editable` (default `true`: the user can add and remove elements; otherwise only the converters and the API can), `uniform` (an array in an element of another array: every element of that array has as many elements in it, adding one adds one everywhere), `closed` (a loop, e.g. a perimeter: the element after the last one is the first one, so an element added at an end goes between the last and the first one), `defaultCount` and `defaultStep` (a new element: how many elements, and the offset between them). |
| `rotatable` | The rotation of the point is given to the scripts, exported and saved (the types with `point` can edit it, the others set it through the API and the converters). |
| `scalable` | The same for the scale of the point. |
| `anchorable` | The point can be shared and attached to other points, anchors or segments (default `true`). With `false`, it owns a direct transform value and cannot be an attachment target. |
| `defaultScale` | The scale of the point of a new element (default `[1, 1, 1]`). |
| `defaultPosition` | The offset of the point from where a new element is created. |

The points are **terrain points**: like the points of the terrain patches and building lines they can be attached to the anchors of roads and intersections, to the segment between two points, or shared with other elements (the same point used by a terrain patch and by two custom elements moves all of them). Unlike the points of the patches, a point on an anchor can still be moved with the gizmo: it then leaves the anchor (and stays shared). The vertices of the mesh are terrain points too.

Non-anchorable leaves own their values. In the saved point tree and undo snapshots, an anchorable leaf is a terrain-point id, while a non-anchorable leaf is `{"position":{"x":0,"y":0,"z":0}}`, with `rotation` and `scale` when enabled. Independent leaves have no shared terrain-point record or registry id. The reader uses the definition of each leaf; cores must migrate earlier references to values before loading them in program version 5.

Besides the anchors along their edges, the intersections have an anchor line across the end of each road whose type has `endAnchors` (see [Core Roads](Core-Roads#settingsjson)), only for the points of the custom elements: a road custom element converted from a road keeps all the points of its end section on the intersection, and they follow it when it moves or changes. These anchors are shown only by the click modes of the custom element editor and while a point is attached, and come after the other anchors of the intersection, so the indices of those don't change.

The types with `roadEndAnchors` can also use the two ends of each road, the anchors with `roadEnd`, which are shown in cyan while that end is free (not on an intersection). A point attached to an end follows it when the road changes, and stays there if an intersection is connected later: it's then where the road meets the intersection. They come after the other anchors of the road, so the indices of those don't change, and they are never used to weld the points of a converted element.

Three more anchors keep points of different elements in place with each other (e.g. the parts of a building):
- **on a point**: the point follows another terrain point (`PointAnchor`), keeping its identity (it isn't shared with the elements of that point); moved with the gizmo, it leaves it.
- **on a line**: the point follows the line between two other terrain points (at the same fraction of it); moved, it slides along it.
- **on a vertical line**: the point follows the x and z of another terrain point (its master) and keeps its own height (also when the constraints of an element change it). Moved horizontally, it moves the master, and so every point on the same vertical line; moved vertically, only its height changes.

As for the points of the terrain patches and building lines, an existing point is attached from its transform panel: select it and press M. *Attach to point/anchor/segment* attaches it to the point, anchor or segment clicked next, *On line* to the line between the next two points clicked, *On vertical line* to the vertical line of the point clicked; *Detach* stops following the anchor (the point stays shared). Meanwhile the anchors (also the ones only for the custom elements) and the points of the other elements are shown, the status says what to click, and Escape (or the same button) cancels. *End editing* goes back to the editor of the element, with the point selected.

A point can't follow itself through these anchors (directly or through others).

A point is named by its **path**: the names of the nodes joined by dots, with the index (from 0) of the element in each array, e.g. `sections.2.left`.

### `parameters.json` and `ui.json`

As for the other types (see [Parameters and UI](Parameters-and-UI)). Custom elements have a single saved state: parameters marked `instanceSpecific` stay in that state, but are excluded from presets and preserved when a preset is applied or synced. Reference parameters are always treated as instance-specific. The **reference** parameter type is meant for these elements: its value is another element of the city (`referenceTypes`: the kinds it can reference, `road`, `intersection`, `customElement` or `customElement/<type>`), stored as `{"kind": ..., "id": ...}`. In the panel it is a reference field (the element is picked with a click, see [Parameters and UI](Parameters-and-UI)), shown where `ui.json` lists it. A reference to a ghost is kept as is: the exporter resolves it to the elements replacing the ghost.

Creation shows the selected type's properties immediately, before the first click. The panel edits a draft: cancelling it adds no element or undo entry. The first click creates the default point/mesh layout at that position using the edited properties; spline types start with one point and continue drawing. Point and container operations become available after placement. Grouped creation keeps its type dropdown above the properties.

For types with presets, new interactive creation loads the last selected or saved preset for that type in the current city session, or Default initially (and if the remembered preset was deleted). Unsaved property edits are not carried to the next creation. Presets contain properties and prop rules, plus the opted-in rotation and scale of point elements (see below), never point positions, attachments, container membership or conversion sources. Applying or syncing one keeps those relationships. Imports, converters and API creation do not use the editor's remembered preset.

The panel has these built-in groups, used by name in `ui.json`:

| Group | Content |
|---|---|
| `mainGroup` | End editing, delete, the type, optional property presets (`presets: true`), and (for an element replacing a ghost) restoring the original element. During grouped creation the type is a dropdown; the properties are editable before placement. |
| `pointsGroup` | The path of the selected point (and whether it is shared or anchored), the click mode, inserting an element before or after the one of the selected point in its array, removing it (the buttons name the array, and are disabled without a selected point in an editable array; for a point in arrays inside arrays they act on the outermost one, e.g. a lane point inserts or removes a whole section, as the Delete key does), adding an element after the one of the selected point to the innermost array containing it or removing it from there (e.g. a lane, in every section of a uniform array; these buttons are there only for the types with arrays inside arrays, and enabled only when the selected point is in an inner array), detaching the selected point (it stops being shared, or anchored; it is attached from its transform panel, see [Control points](#control-points)). The click modes: place the `placementPoints` of the type again, one per click (the label names the next one; see [settings.json](#settingsjson)); add points at the end of an editable array of points (clicking a point already in it adds nothing, clicking the first point of a closed array ends the mode; in a uniform array, every instance gets a point: the clicked one in the instance whose element, e.g. the section, is the nearest to the click, a new one at the same offset from the center of the other elements, turned as their direction across, from their first to their last point, is; so the first lane of an empty uniform array can be added too); add an element at the end or at the start of an editable array of groups (e.g. a section of a road: a copy of the element at that end, centered where clicked and turned around the vertical axis as the direction of the array changes); add points after or before the selected point, in its array of points (the new point becomes the selected one, so the clicks add a chain of points in order; the spline types have the same modes, with add after last and add before first). |
| `meshGroup` | The texture coordinates of the selected vertex (`uvs: "editable"`). |
| `containerGroup` | The container of the element, with a button to edit it and a *Change* button listing the other containers it can be in (and none) to move it to one with *Change to*; for a container, the list of its contents (the one picked is highlighted: outlined in cyan, with its points selected, and edited with *Edit*) and a *Merge into...* button listing the containers that can hold all its contents, to merge it into one with *Merge* (its contents move there and it is deleted). The lists are shown in place of the editor, which comes back after the action or *Cancel*. |
| `propsGroup` | The prop rule (types with `propsContainers`): its preset, and for each container a checkbox enabling it and a button editing it, as in the road editor. A [prop placer](Core-Prop-Placers) strip with `inline` has its type and its fields here instead. |

While a container is edited (in the None click mode) a cyan handle at the center of its points and of the points of its contents (and theirs) moves them all together, with the gizmo or the transform panel, as a single undo step. The points shared with other elements move too (the other elements follow), the points on the anchors of roads and intersections stay there (but not the ones on the anchors of a ghost, e.g. the sides of a room converted from a road: they leave them and move; the anchors across the end of a road that isn't a ghost still count), the points on a line follow its ends, the points on a point follow it and the points on a vertical line keep following it (their height changes with the move). The scripting API does the same with `customElement.move`.

`convert:<converter>` adds a button converting the element with a converter of the core (shown only if the converter accepts it). It can be used in the `ui.json` of any type, procedural or custom. `check:<check>` likewise adds the button of a [check](Core-Checks), which only reports problems.

## Scripts

The functions are called as the [script definitions](Core-Lua-Scripts), with `v` (the parameters and static definitions of the type) and `ctx`:

| `ctx` | Content |
|---|---|
| `typeName`, `name` | The type and the name of the element. |
| `points` | The control points: a table with the structure of `controlPoints` (groups are tables of named nodes, arrays are lists starting from 1, points are `vec3`). |
| `rotations` | The rotations of the rotatable points (`vec3`, euler angles in degrees: applied around Z, then X, then Y, as in the editor), with the same structure. |
| `scales` | The scales of the scalable points (`vec3`), with the same structure. |
| `vertices`, `triangles`, `uvs` | The mesh: a list of `vec3`, a flat list of indices (from 0) of the vertices, three per triangle, and the editable texture coordinates (`vec2`). |
| `parameters` | A detached snapshot of the element's parameter state, including strings, nested states and arrays, plus runtime `_GLOBAL_` injections. Useful for geometry based on names or other nonnumeric parameters. Changing this table does not change the city. Use `points` and the vector variables in `v` for geometry coordinates. |
| `meshSizes` | The sizes (`vec3`) of the meshes chosen by the parameters of type `mesh`, by parameter name; missing when the parameter is empty or the mesh has no bounds. A mesh file that isn't there gives the size of the fallback model. |
| `generated` | The values of the [generators](Core-Generators) of the core enabled for the element (e.g. the path of a model made for it), with `error` when one failed; empty until they have run. The element is rebuilt when they change. |
| `references` | The custom elements referenced by the parameters, by parameter name: `typeName`, `name`, `points`, `vertices`, `triangles`. The element is rebuilt when their points move. |
| `moved` | Constraints only: what moved since they last ran, `points` (a table with the structure of `controlPoints`, `true` for the points that moved) and `vertices` (`[index] = true`). |
| `siblings` | Derived points only: the other custom elements converted from the same procedural element (the same `source`), in the order of their ids: `typeName`, `name`, `points`, `vertices`, `triangles`. |

### Geometry

The geometry function returns `{meshes, lines, propLines, props, uvs, terrainFootprints}`:

| Key | Content |
|---|---|
| `meshes` | A list of meshes: `texture` (a texture parameter of the element, or a built-in material such as `_TRANSPARENT_`), or `color` (a `vec3` RGB or the same colour names as the lines: an opaque, unshaded, two-sided material); `vertices`, `uvs`, `triangles` (indices from 0). A mesh with neither texture nor color is not drawn. `pickOnly = true`: not drawn, only to select the element by clicking on it; `placeholder = true`: drawn (and clickable) only while none of the contents of the element draws a mesh, e.g. a transparent surface so that a container that would otherwise be invisible can be clicked (not exported). `fileWrap = true`: the texture repeats or clamps as its file says, as the game does for some uses of its textures (e.g. the MM2 decals); the texture reader of the core tells it (see [Core Python Integration](Core-Python-Integration#texture-response)), the other textures repeat. Without it, the texture always repeats. Triangles are clockwise when seen from their visible side. The core decides how coloured preview geometry is represented on export. |
| `lines` | A list of lines: `points`, `color` (`vec3` or a name: yellow, red, green, blue, cyan, magenta, white, black, orange), `width` (meters; without it the line keeps about the same width on screen), `texture`, `heightOffset`, `arrowDirection` (number: positive follows point order, negative reverses, zero or omitted disables repeated arrows), `closed`, `always` (shown also when the element isn't edited; only these lines can be clicked to select it), `toggle` (the name of a `viewToggles` entry of the core settings: while it's off an `always` line is shown only when the element is edited, and can't be clicked), `withContainer` (also shown while the container of the element, or another element in it, is edited, e.g. the traffic lanes of a room), `traffic` (also shown by **View > Show all traffic lanes**, with the lanes of the roads, until they are hidden again). |
| `propLines` | The lines along which the props of the prop rule are placed (types with `propsContainers`): `container` (its name), `startBound` and `endBound` (two lines with as many points, as the `bounds` of the `propsLines` of the roads: the props are placed between them). |
| `props` | Models placed directly by the script, without a prop rule (e.g. a model chosen with a `mesh` parameter): `model` (a mesh path), `position`, `rotation` (euler angles in degrees) or `forward`, `scale`, `data`, `meshTransform` and `autoYOffset` (as in the [placement rules](Core-Props-and-Objects#mesh-transforms), default `false`). They are shown in the editor and listed in the `propLines` of the export under the container `geometry`. |
| `uvs` | The texture coordinates of the vertices of the mesh of the element, exported with it (`uvs: "script"`). |
| `terrainFootprints` | The shapes stamped on the heightmap terrain instead of the meshes (types with a `terrainStamp`, not drawn): each `{outline = {vec3...}}` (a closed outline) or `{vertices, triangles}` (indices from 0), with `hole = true` for a shape that only cuts the terrain (see [Core Heightmap Terrain](Core-Heightmap-Terrain#custom-elements)). |

The geometry is shown in the editor only; what the exporter writes is up to the core.

### Constraints

The constraints function runs after points of the element moved (by the user, a script, an anchor, or the constraints of another element sharing them), and returns the new positions of other points: `{points = <the structure of controlPoints with only the points to move>, vertices = {[index] = vec3}}`. Points attached to an anchor are not moved. Since moving a shared point can trigger the constraints of the other elements using it, the constraints run a few times per update, until no point moves.

```lua
-- the vertices of a roof are all at the height of the vertex moved
function M.flatMesh(v, ctx)
    for i = 1, #ctx.vertices do
        if ctx.moved.vertices[i] then
            local y = ctx.vertices[i].y
            local res = {}
            for j, p in ipairs(ctx.vertices) do res[j] = vec3(p.x, y, p.z) end
            return { vertices = res }
        end
    end
    return {}
end
```

### Derived points

The `derivedPoints` function computes all the control points of an element from its siblings (e.g. a traffic path from the parts of the road it was converted with), and returns `{points = <the whole structure of controlPoints>}` (the arrays can have a different number of elements, within their `min` and `max`, and the uniform ones the same number everywhere), or `nil` to leave the points as they are (e.g. no sibling to compute from). It runs:

- when the flag is turned on;
- when a point of the element or of a sibling moves, or a sibling gets or loses points, after the constraints (which run again if the derived points changed);
- not when the element is loaded, converted or restored by undo/redo: the points stay as they were saved until something changes (so the export is the same until then).

The change is part of the undo step of the edit that caused it. Each point of the result is a point of a sibling within 1 cm (shared with it, as after the conversion), or else the point of the element at the same path if no other element uses it (moved there, detached from its anchor), or else a new point. While the flag is on the points can't be moved, added or removed in the editor.

```lua
-- the line of the first sibling, 1 m higher (its first point shared)
function M.copy(v, ctx)
    local s = ctx.siblings[1]
    if s == nil then return nil end
    local line = {}
    for i, p in ipairs(s.points.line) do
        line[i] = i == 1 and p or p + vec3(0, 1, 0)
    end
    return { points = { line = line } }
end
```

## Spline-driven elements

Spline-driven types also support [core-defined custom curves](Core-Splines), shared with roads, with per-type allowlists and optional lines without surface geometry.

A type can define `spline` instead of a point tree or an editable mesh. The user places individual points, as for roads: the first click creates one point and drawing continues. The editor supports adding at either end, inserting before or after a selected point, moving and removing points. Splines have no road intersections, splitting or merging.

While placing points, the placement reference is yellow: the last point when appending, the first when prepending, or the selected point when inserting before or after it. With no insertion reference, or when placement is disabled, points keep their normal colors. This editor highlight is not saved in the city.

```json
{
    "createMenu": { "direct": true },
    "spline": {
        "curveTypes": [0, 1, 2],
        "defaultCurveType": 2,
        "segments": 20,
        "projectPoints": false,
        "projectSections": false,
        "sectionVertices": ["-width/2", "width/2"],
        "components": [{ "name": "strip" }],
        "textures": ["texture"],
        "texturesMapping": { "strip": [0] }
    }
}
```

Geometry uses the [road component format](Core-Roads), including local definitions, conditions, UV expressions, shared/inherited components and end caps. It does not need road getters, junctions or traffic settings. Put `splineGroup` and `pointsGroup` in the type's UI for the curve controls and point placement.

| Setting | Meaning |
|---|---|
| `curveTypes`, `defaultCurveType` | Allowed curve IDs and the initial mode: `0` Bézier, `1` Hermite, `2` low-poly, or a registered [custom curve ID](Core-Splines). The list must be nonempty and contain the default. |
| `segments`, `segmentsPer100m` | Initial smooth-curve resolution, fixed or per 100 m. Low-poly uses the control points directly. |
| `hermiteTension`, `subdivideEqually` | Initial values for the Hermite curve, default `0.5` and `false`. |
| `closed` | A loop (default `false`): the last control point connects back to the first. It needs at least three points (with fewer the spline stays an open line), and allows Hermite, low-poly and [custom curves](Core-Splines) (not Bézier). The built-in Hermite loop is a cardinal spline with the same tension, in equal spans per control (`subdivideEqually` does not apply); a custom curve receives `ctx.closed`. The displayed line and the derived sections end at the first point again, the last piece closes the loop, and the generated strip has no end caps. `line.trimStart`/`line.trimEnd` do not apply. Clicking the first point while adding points ends the placement. |
| `closable` | Each element chooses whether it is a loop: an instance-specific `closed` value, the **Loop** checkbox of `splineGroup` (default `false`; not with `closed`, nor with the Bézier curve). Clicking the first point while adding points closes the loop too. |
| `acceptTarget` | Optional `<module>.<function>` deciding where the control points can go (see [Accepted targets](#accepted-targets)). |
| `intersectionTargets` | Default `false`. The control points can also go on the centers of the intersections, which they then follow (moved with the intersection; left free where they are if it is deleted). The click modes show the intersections and the API takes `{"intersection": <ref>}` as a target. A point on a center is drawn a little larger than the handle of its intersection, so the handle doesn't hide it; clicking it is the same as clicking the intersection: while points are added, a click on a point of the element itself on a center adds another point on that intersection (e.g. a route passing there again, or closing a loop) instead of selecting it. A new point on the same center as the point next to it (a span of length zero, e.g. a double click) is refused. The other types never go on them. |
| `targetsHint` | Optional string key: where the control points go, in words (e.g. the rule of `acceptTarget`). The click modes and the panel show it instead of their generic errors when a click or a change is refused, and so does the API in its error message. To show it in the panel too, add a `label:` element with the same key to the layout. |
| `pointsList` | Optional: a list of the control points in the `pointsGroup` of the panel, each with what it is on (the name of its intersection or of the element of its anchor, `free`, ...). A click on a point of the list selects it, and the point selected in the city is highlighted in the list. `label` is the string key of its title (`Points` without it); `firstItemLabel` and `lastItemLabel` are string keys added to the first and last point (e.g. the finish of a route). |
| `ownerReference` | Optional name of a `reference` parameter of the type: the control points go only on the points and anchors of one element, their owner, kept in that parameter (see [The owner of the points](#the-owner-of-the-points)). |
| `followConnections` | `"place"` or `"dynamic"`: the spline follows the anchor chains and perimeters between its points (see [Following the connections](#following-the-connections)). Only with `curveTypes: [2]`. |
| `line`, `controlLine` | Optional line styles with `color` (default `"yellow"`) and `always` (default `false`, shown only while editing). `line` styles the evaluated spline; omitting it keeps the default editing line. `controlLine` adds a straight control polygon only when configured. |
| `line.heightOffset`, `controlLine.heightOffset` | Vertical offset in world units along +Y, default `0`, applied to the displayed line and its picking collider. Use a small positive value to lift the line above uneven ground. Control points, derived sections, meshes and export data keep their original heights. |
| `line.arrowDirection`, `controlLine.arrowDirection` | Optional float expression over the element's variables: positive draws repeated arrows in spline/control-point order, negative reverses them, zero or omitted draws none. Works even without mesh components. The arrows follow line visibility, color, height offset and width; they do not change picking or export geometry. |
| `line.trimStart`, `line.trimEnd` | Counts of control-point spans to omit from the beginning/end of the displayed spline, default `0`; negative values act as `0`. Boundaries use the curve's control-point parameters (Bernstein weight peaks for Bezier). If no span remains, the line is hidden. Picking follows the displayed line. All controls still shape the curve, and derived sections, meshes and export data are unaffected. |
| `line.drawWhenCovered`, `controlLine.drawWhenCovered` | Default `false`. The parts of the line under a surface of `projectionMask` (the highest one, also when the terrain is hidden) are drawn faintly through whatever covers them, and can be clicked through it, as the guides of the [prop placers](Core-Prop-Placers). The line follows the surfaces as they change. Its collider is only for the clicks (wider, and not a surface to project on). Derived sections, meshes and export data are unaffected. |
| `projectPoints`, `projectSections` | Project placed/moved control points and/or evaluated sections onto surfaces. Point projection preserves recorded heights during undo and redo. |
| `projectionMask` | Surface collision mask, default terrain and generated geometry (`136`). The element's own collider is excluded. For `projectSections`, the queries also include mesh instances whose type enables `projectionSurface`, and the core's `surfaceProjectionTerrainFallbackOnly` setting decides whether terrain competes with city geometry or is only a fallback (an explicitly terrain-only mask stays terrain-only). With `projectSections`, the clicks placing the points (preview and Ctrl snapping included) and `projectPoints` follow the same rule, so the points go where the sections go (e.g. an MM2 decal on a road covered by the terrain); anchors and point links keep their hit priority. Without it, the clicks hit the visible surface and `projectPoints` uses the placement rule of the clicked points: the highest surface, except a surface less than 0.5 m under the terrain. A hidden terrain (*View→Hide terrain grid*) can't be clicked and isn't used by `projectPoints`. |
| `maxMiter` | Corner width multiplier limit, default `2`. |
| `maxSectionLength` | Split evaluated spans longer than this distance; `0` disables the limit. |
| `independentSegments` | Evaluate components separately for each span. `z` starts at zero and `totalLength` is that span's length; caps remain at the whole spline's ends. Default `false`: continuous component geometry. |
| `splitCondition`, `maxSplits` | Optional boolean expression evaluated on each span with its `totalLength` and endpoint vertices (`v<n>_0`, `v<n>_1`). True halves the span, up to `maxSplits` (default `3`, at most `8`). Useful for quantized texture mapping. |
| `postProcess` | Optional `<module>.<function>`: edits the derived sections before the pieces and the meshes are made from them, as the [post-processing of the roads](Core-Roads#post-processing). Here `ctx` has `sections`, `controls.points` (the points the spline goes through, with those of the connections it follows), `closed` and `state` (the element's state); `v` has the parameters and the built-in variables of the spline. The changes are in the exported `spline.sections` and `spline.pieces` too. |

Control points use the existing point tree as `points.spline`; curve parameters (`curveType`, `segments`, `segmentsPer100m`, `hermiteTension`, `subdivideEqually`) use element state and are instance-specific, so presets don't store or change them (a `defaultPreset` can't set them either: use the settings above). The API kind remains `customElement`, so existing creation, point-editing, attachment, import and history commands apply. Empty, one-point and coincident-point splines are editable and produce no invalid mesh.

Exported spline elements additionally have `spline.sections` and `spline.pieces` (and `spline.closed`, when the spline is a loop: the last section is at the position of the first one). Sections contain `center`, `right`, `up`, `vertices` (all in builder coordinates) and cumulative `distance`. Pieces are pairs of evaluated sections, including subdivision, so exporters can use the same edges as the editor. This derived geometry is rebuilt on load rather than saved in the city. Projected splines rebuild after generated surfaces; API replies and export snapshots wait for the physics synchronization needed by newly replaced colliders.

`splineGroup` also has **Reverse** (`customElement.reverse` in the API): the points in the opposite order, so that the spline goes the other way. The side of the strip of the components (`localRight`) changes with it.

### Accepted targets

With `acceptTarget`, a Lua function of the core decides where the control points can go. It is called as `function(v, ctx)` (`v`: the parameters of the element, nil while it is created) with `ctx.target`, what was clicked or given to the API:

| Field | Content |
|---|---|
| `kind` | `"point"` (an existing terrain point), `"anchor"` (of a road or intersection), `"segment"` (between two points or anchors, a new point on it), `"intersection"` (its center, only with `intersectionTargets`) or `"ground"` (a free point). |
| `owners` | The elements using the point or anchor: `{kind, id, type, role}`, the role being `"perimeter"` or `"internal"` (terrain patches), `"control"` (building lines and custom elements), `"edge"` (the anchors along roads and intersections), `"end"` (the anchors across the road ends, only for the custom elements) or `"roadEnd"` (the free ends of the roads). |
| `anchor` | For a point on an anchor of a road or intersection: the owner of the anchor, as in `owners`. |
| `intersection` | For an intersection, or a point on its center: the intersection, as in `owners` (role `"center"`), with `roads` (how many) and `seamless` (two roads joined without a surface between them). |
| `ends` | For a segment: the descriptions of its two ends. |

For a control point in an array of points (e.g. the points of a spline), `ctx.index` (from 1) and `ctx.count` are its place in the array and the number of points: as they are, or as they will be for a point being added. They are nil when the type is asked in general. So a rule can depend on the place of the point, e.g. a last point that can go anywhere. A change moving the other points (adding a point, **Reverse**) is refused when a point accepted where it is wouldn't be at its new place: e.g. a point can't be added after a free last point that only the last point can be. The click modes then show an error, and the API fails with `invalid_operation`.

A target refused is ignored by the click modes, which also show no handle under the mouse on it (e.g. on a segment between two points) and hide the anchors, points and intersections the function refuses for the next point. They are shown as for a point followed by another one, so the targets only a last point can have (e.g. a finish that can go anywhere) aren't offered as targets: such a point goes on the ground. The first click of a type with a `placementObject` places the object and shows no targets. The attach tools (M) and the API refuse it as well (`invalid_operation`; `customElement.insert` needs its `to` target). If the function refuses `"ground"` for a point (at its place), the point can't be detached or moved off its target with the gizmo.

### The owner of the points

With `ownerReference`, all the control points of an element go on the targets of one element, their owner (e.g. along the perimeter of a single terrain patch or road), kept in the reference parameter it names (its `referenceTypes` limit the kinds of owners). The function of `acceptTarget` is then called for an owner: `ctx.owner` is that element, as in `owners`, with the role the target has in it.

- The first point sets the owner: the element of the target the reference and the function accept. When the target has several (e.g. a point of a terrain patch on an anchor of a road, on the perimeter of both), the click opens a menu to choose it, and the API needs the reference in the `state` of `customElement.create` (`invalid_param` otherwise).
- The next points go only on the targets of the owner: the click modes show only those, and the API refuses the others.
- `followConnections` follows only the edges of the owner (its anchor chains, or its perimeter).
- The reference field can be changed only to an element all the points are on.

The points never go on the ground with an owner.

### Following the connections

The anchors of the roads and intersections are chained along their edges (the chains that close around the blocks), and the points of the terrain patches along their perimeters. With `followConnections`, the spline follows these connections between its points, on the shortest way (by length):

- `"place"`: a click fills in the points connected between the last point and the clicked one, as Ctrl+click does for the [prop placers](Core-Prop-Placers): they become control points.
- `"dynamic"`: only the clicked points are kept. Each span between two consecutive points goes through the connected anchors and points at every update, so the spline follows a perimeter point added, moved or removed between them. A span goes around the other way if a third point is put on that side. The spans don't go through the other points of the spline, so a closed spline of two points goes back the other way around. A span with no connection is straight. The sections (and the export) have a point for each anchor or point followed.

The controls of a `"dynamic"` spline are not connections for the others (they are far apart). With `followConnections`, the curve type must be the low-poly one only.

For example, the Midtown Madness 2 core makes its rails (the railings and walls along the perimeters of the rooms) a `"dynamic"`, `closable` spline type whose owner is its room (`ownerReference`), and whose `acceptTarget` takes only the perimeter points of the terrain patches and the edge anchors of the roads and intersections. Its opponents (`intersectionTargets`) take only the centers of the intersections for their waypoints, except the last one (the finish, `ctx.index == ctx.count`), which can go anywhere.

## Point elements

A type with `point` is a **single point** element: one control point, named `center`, placed with one click and edited as a mesh instance is: the gizmo is on the element itself (the point has no handle to click) and the `transformGroup` of its `ui.json` has the Scale, Rotate and Move buttons, snap to grid, project to ground, the space and the position, rotation and scale fields (the built-in groups are `mainGroup` and `transformGroup`, with the parameters). The axes that can't change are disabled in both. Its geometry comes from the `geometry` script (see [Scripts](#scripts)), which reads the position (`ctx.points.center`), the rotation (`ctx.rotations.center`) and the scale (`ctx.scales.center`) of the point.

```json
"point": {
	"rotatable": true,
	"rotationAxes": [false, true, false],
	"scalable": true,
	"scaleAxes": [true, false, true],
	"defaultScale": [2, 1, 10],
	"project": true,
	"projectionMask": 136
},
"geometry": "decals.single"
```

| Key | Description |
|---|---|
| `rotatable` | The point can be rotated (default `true`). |
| `anchorable` | The center can follow other points, anchors and segments, and can be an attachment target (default `false`). Attachment controls appear directly in the element's transform group when enabled. |
| `scalable` | The point can be scaled (default `false`). |
| `positionAxes`, `rotationAxes`, `scaleAxes` | The axes (X, Y, Z, as three bools) the gizmo and the fields can change (default: all, none for a rotation or scale that isn't enabled). With `project`, the height can't be changed. |
| `defaultScale` | The scale of a new element (default `[1, 1, 1]`). |
| `defaultPosition` | The offset of the point from where the element is created. |
| `project` | The point is put on the city surfaces (roads, intersections, terrain patches, ... as the points of the projected splines) when it is created or moved, when the city is loaded and when those surfaces change (also for a saved height, so what's on a surface follows it), and its height is not editable. Only the point is projected: the geometry stays flat around it. |
| `projectionMask` | The collision layers `project` searches (default: the terrain and the generated geometry). |
| `freePlacement` | Optional name of a bool parameter of the type: while it's on in an element, its point is placed freely: it isn't projected (as without `project`, with the *Project to ground* button) and the gizmo and the fields move and rotate it on every axis, whatever `positionAxes` and `rotationAxes` say (the scale keeps `scaleAxes`). The panel is built again when it changes. Turned off by an edit (not by undo or redo), the point goes back on the surface (with `project`) and its rotation on the axes `rotationAxes` doesn't allow is reset to 0. E.g. the MM2 single decals, which can then be put on a wall. |

Point transforms are excluded from presets by default. Set `point.presetScale: true` to include the scale of a scalable point, or `point.presetRotation: true` to include the Euler rotation of a rotatable point. The settings are independent; a transform left out of presets keeps its current value on load, reset and sync. Enabled transforms have editable fields before placement and in preset management, respecting `scaleAxes` and `rotationAxes`. They are stored as `pointScale` and `pointRotation` vectors (`{"x": ..., "y": ..., "z": ...}`) in the preset, and are captured from the actual point when saving. Missing values in older presets use `defaultScale` (or 1, 1, 1) and zero rotation. Position is always instance-specific. The *Project to ground* button is hidden when `point.project` is true, since the point already follows the surface automatically.

The API creates and edits the transforms as `rotation` and `scale` in the point target of `customElement.create` (a new scalable point without it gets `defaultScale`) and the arguments of `customElement.movePoint`. The point is exported as the other rotatable points, with `scale` as well (see [Export](#export)).

Single-point elements stay in their element panel when M is pressed; their position, rotation and scale are already edited there. Non-anchorable centers accept direct position values only and cannot be shared or attached through the API. With `anchorable: true`, the element panel offers the same point/anchor/segment, line and vertical-line attachment controls as the control-point transform panel, with Escape to cancel. Creation and line/polygon point-placement modes show eligible anchor targets from the first click; targets are hidden while placement is suspended and restored when it resumes.

## Mesh instance elements

A type with `meshInstance` is a type of the **mesh instances**: the meshes placed by hand from the mesh list, with a position, rotation and scale (the gizmo). Each mesh instance has one of these types, in `settings.type`. They replace the single `props/meshInstance.json` of the older cores (it is ignored, with a warning). The instances stay mesh instances: the save key is still `meshes` and the API kind `meshInstance`, and the types are not listed with the other custom element types (`customElement.*`, the converters and the references don't see them). Their `parameters.json` and `ui.json` are as for the other types, and they can extend each other.

```json
{
    "createMenu": { "direct": true },
    "meshInstance": {
        "placementRules": { "layer": "13", "placerLayerMask": "-1-2^13", "autoYOffset": "true", "meshTransform": "true" },
        "massPlacement": true,
        "randomRotation": true,
        "namePrefix": "Prop",
        "compatibleTypes": []
    }
}
```

| Setting | Meaning |
|---|---|
| `placementRules` | Required: the layer, placer mask, automatic Y offset, mesh transform and snap to surface of the instances, as for the parametric objects (see [Core Props and Objects](Core-Props-and-Objects#placement-rules)). The expressions can use the parameters of the type. |
| `projectionSurface` | Default `false`. All instances of this type are additional targets for the projected spline sections (`projectSections`), using their transformed mesh colliders. This also works while an instance is selected. It adds physics-only bit 20 without changing the normal selection/render layer; reserve that bit for projection targets. It does not make the instance itself snap to a surface. |
| `massPlacement` | Default `false`. The placement panel can place several instances at once in a radius and erase them in a radius (only the instances of the same type); `meshes.scatter` and `meshes.eraseInRadius` need it too. |
| `randomRotation` | Default `true`. The placement panel can give the new instances a random yaw. |
| `namePrefix` | Default `"Mesh"`. The names of the new instances are `<prefix> N (<mesh>)`. |
| `compatibleTypes` | Default none. The types an existing instance can be switched to (from the type dropdown of its panel, or `meshes.setType`): the parameters both types have are kept, the others removed. A name that is not another mesh instance type is ignored with a warning. |

A mesh instance type can't also have `spline`, `controlPoints`, `mesh`, `geometry`, `constraints`, `derivedPoints`, `container`, `propsContainers` or `presets`. `creatable` and `createMenu` work as for the other types: each creatable type is an entry of the Create menu (`direct`), or the types of a group share one entry and the placement panel has a dropdown to choose among them. The entry opens the mesh list; the chosen mesh is then placed as an instance of the type.

The `ui.json` has these built-in groups:

* `mainGroup`: in the placement panel, back, close and the type; in the panel of an instance, end editing, delete and the type (a dropdown of the type and its `compatibleTypes`, if it has any).
* `placementGroup`: the placement options the type allows (multiple placement with its intensity, radius and delete mode, random rotation). Only in the placement panel.
* `transformGroup`: the mesh, the gizmo modes, snap to grid, project to ground, the space and the position, rotation and scale fields. Only in the panel of an instance.

The types have no presets, so a parameter that doesn't start empty gives its starting value with `defaultValue` (for example `"defaultValue": true` on a checkbox). New instances get it, placed from the panel or with the API, and so do the parameters an instance gains when it is switched to another type; saved instances are not changed.

The placement panel keeps the parameters of the next instances, one set for each type. A city whose instances have no type, or a type the core doesn't have, gets the first type (by name) with a warning; a core migration should set the type instead (as the MM2 one does from its former `prop` flag).

In the export JSON, `meshInstances` have `type` (null for the parametric objects).

Projected spline sections refresh after a target mesh is created, moved, rotated, scaled, replaced, deleted or switched to another type, including undo/redo and reload. API replies and exports wait for physics synchronization before returning the derived geometry. Authored control points keep their existing placement/move projection rules.

## Converters

```json
{
    "label": "CONVERT_TO_PSDL",
    "tooltip": "CONVERT_TO_PSDL_TOOLTIP",
    "sources": ["road", "intersection", "terrainPatch", "buildingLine"],
    "types": ["psdl"],
    "script": "convert.py",
    "replace": true
}
```

| Key | Description |
|---|---|
| `label`, `tooltip` | String keys of the conversion button. |
| `sources` | What it converts: `road`, `intersection`, `terrainPatch`, `buildingLine`, `polygonalBuilding`, `customElement` or `customElement/<type>`. |
| `types` | Only the procedural elements of these types (all if missing). |
| `script` | The Python script, in the folder of the converter (default `convert.py`). |
| `enabledWhen` | Optional `<module>.<function>` Lua predicate. Called as `function(_, ctx)`: `ctx.element` and `ctx.neighbors` contain detached `{kind, id, state}` snapshots (roads of an intersection, intersections of a road, roads and intersections the points of a custom element are attached to). Returning false disables an accepted button; availability is rechecked before and after running the converter. |
| `replace` | The converted elements are replaced (default `true`): the roads and intersections become ghosts, the other elements are deleted. |

The script runs with the Python of the program and gets three arguments: the `Files/python` folder (to import `DecodeExportedJson`), the input file and the output file. It fails with a non-zero exit code; the last line of its error output is shown to the user (a string key is translated, e.g. `sys.exit("MY_CONVERSION_ERROR")`).

**Input**: the format of the export JSON (see [Input and Output](Input-and-Output)), with the ids of the [scripting API](Scripting-API): `convert` lists the elements to convert (`{kind, id}`), `searchFolders` the folders the relative asset paths are looked for in (the city first, as the editor does), and the lists have them with the elements around them (the intersections of a road and their roads, the roads of an intersection and their intersections, the container and contents of a custom element, the roads and intersections the points of a converted custom element are attached to, and the custom elements replacing any of them).

**Output**: the custom elements, in the format of the city save:

```json
{
    "points": [
        { "id": "p0", "position": [10, 0, 5], "weld": true },
        { "id": "p1", "position": [10, 0, 9] },
        { "id": "p4", "position": [10, 3, 9], "anchor": { "column": "p1" } }
    ],
    "elements": [
        { "id": "e0", "type": "room", "name": "Road 3 room", "state": { "echo": false } },
        { "id": "e1", "type": "roadWithoutSidewalks", "name": "Road 3", "container": "e0",
          "state": { "texture": "texture/r2_f.tex" },
          "points": { "sections": [ { "left": "p0", "right": "p1" }, { "left": "p2", "right": "p3" } ] } },
        { "id": "e2", "type": "baiRoad", "container": "e0",
          "state": { "startIntersection": { "kind": "intersection", "id": 15 } }, "points": { } }
    ],
    "updates": [
        { "element": { "kind": "customElement", "id": 42 }, "points": { "perimeter": ["p0", "p1", 1207] }, "state": { "simplifyPerimeter": true } }
    ],
    "replace": true
}
```

| Key | Description |
|---|---|
| `points` | The points of the elements, each with a local `id`. With `weld` (default `true`) a point takes the place of an existing point at the same position (within 1 cm), shared from then on, or else is attached to an anchor there (not of a ghost, except the anchors across the end of a road that isn't a ghost, which follow it: e.g. the dividers of a road converted after its intersection; not for a point with `anchor`). `rotation`: of a rotatable point. `scale`: of a scalable point. `anchor`: the point follows other points of the output, `{"line": [id, id]}` (on the line between them) or `{"column": id}` (on the vertical line of that point), see [Control points](#control-points); a point welded to an existing one keeps its own anchor. |
| `elements` | `id` (local), `type`, `name`, `state` (the parameters), `points` (the structure of the control points of the type with point ids; the missing points get their default position), `mesh` (`vertices`: point ids, `triangles`, `uvs`), `container` and `source` (a local element id, or a reference `{"kind", "id"}` to an existing element). A reference parameter is a local element id or a reference to an existing element. |
| `updates` | Changes of existing elements (`elements` can then be missing): `element` (a reference `{"kind", "id"}` to a road, intersection, terrain patch, building line or custom element, or a local element id), `state` (merged into the state of the element) and, for the custom elements only, `points` (top-level nodes of the control points, replacing the ones of the element with the same names; a point is a local point id, or the id of an existing terrain point). So a converter with `replace: false` can also just change the element it was started from, e.g. to set a parameter to a file it generates. The elements changed are reopened in the editor after a conversion started from it. |
| `replace` | Overrides the `replace` of `converter.json`. |

By default the elements replace the converted element: their `source` is the converted element (when a single one is converted) and, when a custom element is converted, they take its container and its source. The whole conversion is a single undo step. With `replace: false`, generated elements have no implicit source or container; the converter can still give explicit references.

## Ghosts

A road or intersection converted becomes a ghost: its geometry is hidden and it can't be selected, but it stays in the city with its anchors, so the elements connected to it keep their geometry (an intersection keeps the size it needs for a converted road, a road keeps its end on a converted intersection) and the terrain points on its anchors stay where they are. In the export JSON it has `"ghost": true`: the exporter should not export its geometry, and should use the custom elements whose `source` it is instead. The panel of such a custom element can restore the original element (the elements replacing it are deleted). Deleting the last element replacing a ghost deletes the ghost too. The scripting API lists, sets and restores ghosts (`ghosts.*`).

## Export

The export JSON has `customElements`: `id`, `type`, `data` (`name`, `fields.state` with the references as `{kind, id}` with the ids of the export, `mesh`: the geometry built by the script), `points` (the structure of the control points, each point `{"id": <terrain point id>, "position": [x, y, z]}`, plus `rotation` for the rotatable ones, `scale` for the scalable ones and `anchor` for the ones attached to a road or intersection: `kind`, `id`, `index`, `roadEnd` and `insideDirection`, the direction from the anchor into the element; the same id for a point shared with other elements), `vertices` (the same for the vertices of the mesh), `triangles`, `uvs`, `containerId` (-1 if none) and `source` (`{kind, id}` of the ghost it replaces, null if none).

## Midtown Madness 2

The custom element types and converters of the Midtown Madness 2 core (the attributes of the rooms of the PSDL, the BAI roads and intersections) are described in the README of the core.

## Importing a payload without conversion

Scripts can call `customElement.import(data)` with the converter output's `points` and `elements`. Local point IDs preserve shared topology, element IDs resolve containers/references, and the return value maps both sets of IDs to API IDs. Import does not create ghosts or replace procedural geometry. The endpoint rejects updates, replacement directives, procedural sources, invalid references/meshes, and cyclic attachment graphs. Changes participate in the script's transaction. See [Scripting API](Scripting-API#proppaths).
