# Core Templates and Presets

A new city is created from a **template**: a folder whose content is copied into the new city's folder. Templates provide the city's initial `preferences.json`, its `presets.json` (the default values of every element), possibly its initial city properties (`cityProperties.json`) and assets.

```
templates/
├── _common/                  copied into every new city, first
│   ├── preferences.json
│   └── ...                   shared assets (optional)
├── <Template1>/              copied after _common (its files replace the common ones of the same name)
│   ├── presets.json
│   └── cityProperties.json   initial city properties (optional)
└── <Template2>/
    └── presets.json
```

When creating a city, the user picks the core and one of its templates (displayed with the string `TEMPLATE_NAME_<folder>`, or the folder name). Users can add their own templates in `Files/custom/templates/<CoreName>/<name>/`; the core's `_common` folder is copied for them too. After copying, the program writes an empty `city.json.gz` (with the terrain settings chosen by the user and the city properties of `cityProperties.json`, see below) and loads the city.

## `preferences.json`

The template must provide the city's preferences, at least:

```json
{
    "core": "MidtownMadness2",
    "coreVersion": 2,
    "coreFeatureVersion": 4,
    "extraFolders": [".\\MidtownMadness2\\"]
}
```

| Key | Description |
|---|---|
| `core` | The core folder name. **Required**: a city without it is treated as a pre-core city and sent through the migrations. |
| `coreVersion`, `coreFeatureVersion` | The core's current versions (from its `settings.json`). Update them in the template whenever they change, otherwise new cities will require a migration. |
| `extraFolders` | Asset folders searched by this city. A path starting with `.` is relative to `Files/common`, so `.\<CoreName>\` points to the core's common folder (see [Core Structure](Core-Structure#basecommon)). |

Other preferences (overlay texture...) are set by the user later and do not need to be in the template.

## `presets.json`

```json
{
    "presets": {
        "road": [
            { "name": "Default", "type": "psdl", "segments": 10, "totalWidth": 15.0, ... },
            { "name": "1 lane road", "type": "psdl", ... }
        ],
        "intersection": [ { "name": "Default", "type": "psdl", "sidewalkSegments": 5, ... } ],
        ...
    }
}
```

Each category holds a list of element states (see `ObjectState` in [City Elements](City-Elements#objectstate-statesobjectstatecs)), each with a `name`. The **first preset of each category is the default**: it is used for new elements and cannot be deleted. Users add, overwrite and delete the other presets from the editor, and the changes are saved in the city's own `presets.json` (the template is not modified).

A preset contains the values of the core's parameters and of the program's built-in properties for that element, including `type` (the core type name). Parameters marked `instanceSpecific` are not part of presets.

### Categories

| Category | Used for | Notes |
|---|---|---|
| `road` | Roads | `type` must be a road type. Should set the built-in road properties (`startCrosswalkSize`, `endCrosswalkSize`, ...). The values of the spline (`segments`, `curveType`, `project`, ...) are not part of the presets: their initial values are in the settings of the road type (see [Core Roads](Core-Roads#built-in-parameters)). |
| `intersection` | Intersections | `type` must be an intersection type; `sidewalkSegments`, `sidewalkOuterSegments`, `sidewalkOuterSkipsCrosswalks`, `sizeIncrease`. New intersections copy the last intersection state used. |
| `<container>` | Container presets (`PRESET_<container>` UI element) | One category per container name, for example `rail` in MM2. The keys are the parameter names **without** the container prefix (`type`, `height`...). |
| `roadPropRule` | Road props rules | One state per props container name of the road type, plus `type` (a road type, to filter rules by road type). |
| `props/<type>` | A [props type](Core-Props-and-Objects) | One category per type, with matching `type`, and the parameters of the type. The first preset is the state of a new element of the type. |
| `buildingLine` | Building lines | `type` must be a building type; `loop`, `invertDirection`, ... |
| `polygonalBuilding` | Polygonal buildings | `type` must be a building type with the `polygon_*` files; `height`, `roofTex`, `individualSides`, `sideState` (the side of the walls). If missing, the program makes a default one with the type of the default building line preset (or the first such type), the default building side and the roof texture (`topTexture`) of the default building preset |
| `building` | Buildings | `type`, enabled sides, `height`, `depth`, and the side states (`frontState`, `leftState`, `rightState`, `backState`). |
| `buildingSide` | Building sides | `type`, floors and block dictionary (see [Core Buildings](Core-Buildings#side)). |
| `buildingBlock` | Blocks of the block dictionary | `type` (a block type) and its parameters. |
| `customElement/<type>` | A custom element type with `settings.json` `presets: true` | One category per enabled type, with matching `type`. Stores reusable properties and prop rules, excluding references and parameters marked `instanceSpecific`; point geometry and container/source relationships are kept on each element. Supports preset management, reset, unlink and sync. |

Terrain patches, mesh instances and city properties have no presets (the template can give the initial city properties, see below).

If a category is missing, the program creates it with an empty default state, which has no `type`: creating an element of that kind then fails. **Every template must provide at least a default preset with a valid `type` for each category the core uses** (`road`, `intersection`, `buildingLine`, `building`, `buildingSide`, `buildingBlock` and the container categories of its road types).

The easiest way to make the presets of a new core is to create a city with a minimal `presets.json`, create and save presets from the editor, and copy the city's `presets.json` back into the template.

An enabled custom element type also supplies `defaultPreset` in its settings for cities created before its preset category existed. The program initializes and saves only missing categories, combining these core-defined values with the type's built-in defaults. Template Default entries should match that result. The last selected or saved preset is remembered per custom element type during the current city session; reopening the city starts from Default again.

## `cityProperties.json`

Optional: the initial value of the city properties (see [Core City Properties](Core-City-Properties)) of the cities made from the template, for example the traffic settings of the game's city that the template represents. It is the state of the city properties as saved in `city.json.gz` (the parameter names and their values; arrays and custom city properties as nested objects):

```json
{
    "speedLimit": 15.0,
    "driveOnLeft": false,
    "trafficCars": [
        { "carModel": "geometry/va_taxi_f.pkg", "frequency": 10.0 }
    ],
    "trafficLight1": "geometry/sp_traflitsingle_f.pkg"
}
```

When the city is created the file is read into its `city.json.gz` and removed from the city folder. It can also be put in `_common` (a template's own file replaces it).
