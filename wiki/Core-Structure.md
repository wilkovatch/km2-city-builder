# Core Structure

A core is a folder in `Files/cores/`. The folder name is the core's identifier: it is stored in the `core` key of every city made with it, so it must not change once cities exist. Cores are usually git repositories, so that the program can install and update them.

This page lists every file and folder a core can contain. The [Midtown Madness 2 core](https://github.com/wilkovatch/km2cb-mm2-core) is the complete reference implementation.

## Layout

```
<CoreName>/
├── settings.json                core settings and versions (required)
├── strings/
│   └── en-US.json               core strings (required: at least CORE_NAME)
├── elements/                    element type definitions (required)
│   ├── roads/<type>/             (type.json: optional parent type, see Core Type Inheritance)
│   ├── intersections/<type>/
│   ├── sharedComponents/
│   ├── terrainPatches/
│   │   ├── terrainPatches/<type>/
│   ├── buildings/<type>/
│   ├── buildingBlocks/<type>/
│   ├── props/
│   │   ├── types/<type>.json
│   │   └── parametric/<type>.json
│   ├── cityProperties/
│   ├── customCityPropertiesTypes/<type>.json
│   └── customElements/<type>/          optional: custom element types, also the mesh instance types (see Core Custom Elements)
├── templates/                   city templates (at least one)
│   ├── _common/                 copied into every new city
│   └── <TemplateName>/          one folder per template (presets.json, cityProperties.json...)
├── baseCommon/                  initial content of Files/common/<CoreName>/
├── server/                      Python modules for custom mesh/texture formats and mesh transforms
│   ├── mesh_formats.py
│   ├── mesh_transforms.py       optional
│   └── texture_formats.py
├── exporters/<exporter>/        one folder per export format
│   ├── settings.json
│   └── export.py
├── migrations/<N>.py            city migration scripts
├── lua/                         optional: Lua scripts of the definitions (see Core Lua Scripts)
├── intersectionAlgorithms.json  optional: intersection generation algorithms (see Core Intersections)
├── converters/<name>/           optional: converters to custom elements (see Core Custom Elements)
├── generators/<name>/           optional: files made from the elements while they're edited (see Core Generators)
├── scripts/                     optional: Python scripts of the Scripts menu (see Python Scripts)
├── guides/<language>/<guide>/   optional: guides shown in Help→Guides (see Core Guides)
└── pythonInfo/
    ├── imports.txt              modules checked before loading a city
    ├── requirements.txt         pip requirements installed on demand
    └── licenses.txt             licenses of the Python dependencies
```

The program reads every type folder with `Directory.GetDirectories`/`GetFiles`, so **all the folders under `elements` must exist** (except `customElement`), even when empty. A type is identified by its folder (or file) name; avoid underscores in road type names, because junction files are named `<roadTypeA>_<roadTypeB>.json`. A type can extend another type of its folder and give only what differs from it (see [Core Type Inheritance](Core-Type-Inheritance)).

## `settings.json`

```json
{
    "program": "km2CityBuilder",
    "version": "0.1.3",
    "coreVersion": 2,
    "coreFeatureVersion": 4,
    "programVersion": 2,
    "featureVersion": 1,
    "customTextureFormats": ["tex"],
    "customMeshFormats": ["pkg"]
}
```

| Key | Meaning |
|---|---|
| `version` | Human-readable version, also used in the names of the release tags (see [Distributing and installing a core](#distributing-and-installing-a-core)). The core manager shows the release tag, or this version with the git commit for a core without release tags. |
| `coreVersion` | Increase it when a change in the core breaks existing cities; provide a migration script for each increase. |
| `coreFeatureVersion` | Increase it when the core gains features without breaking existing cities. |
| `programVersion`, `featureVersion` | The program version the core was made for (see below). |
| `customTextureFormats`, `customMeshFormats` | File extensions (without the dot) read by the core's Python server. Leave both empty (or omit them) if the core only uses the built-in formats; the server is then not started. |
| `surfaceProjectionTerrainFallbackOnly` | Optional boolean, default `false`. Only for the automatic projection of derived geometry (the projected sections of the custom element splines, `projectSections`) onto mixed surfaces: `true` searches the supported city geometry first and uses the heightmap (layer 3) only if that search misses. A city surface can be any distance below the heightmap. With `false`, the highest supported surface wins, including the heightmap. Heightmap-only queries are unchanged, and a mask excluding the heightmap never falls back to it. Mesh types can opt into surface projection with `meshInstance.projectionSurface` (see [Core Custom Elements](Core-Custom-Elements#mesh-instance-elements)). The points of these elements are placed with the same rule (the clicks and `projectPoints`), so they go where their sections go. It doesn't change the rest of what the user places: the clicks hit the visible surface, and the snaps of placed or moved points and objects use the placement rule (see `snapToSurface` in [Core Props and Objects](Core-Props-and-Objects#placement-rules)). |
| `terrain` | Optional: the heightmap is the real ground of the city (conformed to the roads and intersections, painted with layers, with holes, exported), as in BeamNG.drive. See [Core Heightmap Terrain](Core-Heightmap-Terrain). |
| `developerPaths` | Optional list of paths, relative to the core folder, left out of the installs made by the core manager (files or folders only needed to develop the core, such as its tests and agent notes). Default `["tests"]`. Paths with `..` or `.git` are ignored. |
| `viewToggles` | Optional visibility switches added at the end of the View menu (after a separator): a list of `{"name", "label", "default", "submenu"}` (`label` is a string key, `default` whether it starts on, true if omitted, `submenu` an optional string key: the toggles with the same one are listed in a View submenu with that name instead of directly). Each city saves their values in its `preferences.json` (`viewToggle.<name>`). The lines of the custom elements with that `toggle` are hidden while it's off (see [Core Custom Elements](Core-Custom-Elements)). |

### Versions

The program has a `programVersion` (increased on breaking changes) and a `featureVersion` (increased with new features), see `GlobalVariables` in [Engine Abstraction](Engine-Abstraction#globalvariables-scriptsglobalvariablescs). Loading and the migration helper refuse to work with a core whose `programVersion` differs from the program's, or whose `featureVersion` is higher than the program's. Program version 5, feature version 1 stores non-anchorable custom-element points as direct transform values; cores migrate their earlier references before the builder decodes the city.

Each city stores the `coreVersion` and `coreFeatureVersion` it was last saved with in its `preferences.json`. When a city is loaded:

* same `coreVersion`, city `coreFeatureVersion` ≤ core's: loaded directly (and the city's feature version is updated on the next save);
* city `coreFeatureVersion` > core's: error, the city needs a newer core;
* city `coreVersion` lower than the core's: the user is asked to run the migrations (see [Core Python Integration](Core-Python-Integration#migrations));
* city `coreVersion` higher than the core's: error, the city needs a newer core.

Cores using [type inheritance](Core-Type-Inheritance) need `featureVersion` 2 or higher. Cores with [custom elements](Core-Custom-Elements) or converters need `programVersion` 3 and `featureVersion` 2 or higher. Cores with [generators](Core-Generators) need `programVersion` 5 and `featureVersion` 3 or higher.

Cities with no `core` in their preferences predate cores; they are treated as Midtown Madness 2 cities and migrated.

## `strings/`

One JSON object per language (`en-US.json` is the default and fallback), mapping keys to text. Core strings are looked up before the program's base strings (`Files/strings/en-US.json`), so a core can also override base strings. Keys the program expects from the core:

| Key | Used for |
|---|---|
| `CORE_NAME` | Name of the core in the core manager and in the new city dialog. |
| `TEMPLATE_NAME_<folder>` | Display name of each template (the folder name is used if missing). |
| Every `label`, `placeholder`, `tooltip`, `enumLabels` entry and every `ui.json` tab label | Parameter fields and panels. |
| `<CONTAINER>_PRESET` | Label of a `PRESET_<container>` UI element (container name in upper case). |
| `EDIT_PROP_CONTAINER_<NAME>` | Button of each props container of a road type (name in upper case). |
| `PROP_ELEM_NAME_<PARAM>`, `PROP_CONTAINER_EDIT_PROPERTY_<PARAM>`, `PROP_ELEM_LIST_<PARAM>` | Fields of the props container types (parameter name in upper case). |
| Exporter `label`s and flag `label`/`tooltip`s | Export dialog. |
| Migration error keys | Messages raised by migration scripts. |

A missing key is shown as the key itself and logged, which makes missing strings easy to spot.

## `templates/`

A new city is created by copying `templates/_common/` and then the chosen template folder into the city folder (a file of the template replaces the common file of the same name), and writing an empty `city.json.gz` (with the initial city properties of the template's `cityProperties.json`, if any). Users can add their own templates in `Files/custom/templates/<CoreName>/<name>/`. See [Core Templates and Presets](Core-Templates-and-Presets).

## `baseCommon/`

When a city of the core is loaded for the first time on a computer, `Files/common/<CoreName>/` is created with a copy of `baseCommon`. It is the place for assets shared by all cities of that core (for example the MM2 core asks the user to copy the game's geometry and texture files into `geometry/` and `texture/`). Cities reach it through an extra folder starting with a dot (`.\<CoreName>\`) in their preferences, typically set by the template's `preferences.json`.

## `lua/`

Lua modules whose functions compute definitions (`"script": "<module>.<function>"` instead of `"value"`). They run inside the program and need no Python. See [Core Lua Scripts](Core-Lua-Scripts).

## `server/`, `exporters/`, `migrations/`, `pythonInfo/`

The Python side of the core. See [Core Python Integration](Core-Python-Integration).

`pythonInfo/imports.txt` lists one module name per line; before a city is loaded the program runs `import <module>` for each one and, if one fails, offers to install `pythonInfo/requirements.txt` with pip into the program's Python.

## Distributing and installing a core

* **Manually**: copy or clone the core into `Files/cores/<CoreName>/` (clone with `--recurse-submodules` if it uses submodules).
* **From the core manager** (Settings → Cores): the cores listed in `coreRepos.json` (`core` = folder name, `name`, `repository` = git URL), or any git URL given to *Add from repository*, can be installed, updated and uninstalled from the program.

The core manager works with any git host, it only uses git itself:

* **Releases** are tags on the default branch named `v<version>-<short commit hash>` (the same scheme as the program's releases, `version` from `settings.json`), for example `v0.3.1-f73f730`. Installs and updates go to the latest release tag of the branch (in commit order, so several releases with the same `version` are fine), never to the commits between two releases, whose migrations may not be complete yet. A commit ahead of the latest release (a developer's clone) is not moved back. A core without release tags is installed and updated to the tip of its branch instead.
* **The changelog** under *Show info* lists the releases, newest first, marking the installed one and the ones fetched by *Check updates* but not installed yet. The changes of a release are the message of its tag if it is an annotated tag, or else the subjects of its commits since the previous release. The tags can be made by hand or by a workflow, such as the MM2 core's `.github/workflows/release.yml`, which tags each push to `main` with the changelog as the message.
* **Installs are sparse**: the `developerPaths` of the installed commit's `settings.json` are not checked out. libgit2 has no sparse checkout, so the program writes git's own settings (`core.sparseCheckout` in `.git/config.worktree`, the patterns in `.git/info/sparse-checkout`) and removes these paths after each checkout. Its local changes check ignores them. The git command line agrees with these settings after `git sparse-checkout reapply`, and `git sparse-checkout disable` turns the install into a full checkout, which the program then keeps. Cores cloned by hand are full checkouts and are never made sparse.
* A core with local changes or local commits is not updated.

The program only reads the core from `Files/cores`, so during development it is convenient to work directly in that folder, inside a git clone.

## Developer tests

The optional `tests/` folder contains `SelfTests.csproj`, a `.gdignore` and the core's C# scenarios and fixtures. Installs from the core manager leave it out (see `developerPaths`). Normal builder compilation explicitly excludes all core C# sources. The test command builds the selected project under `.godot/selftests/<core>`; generated binaries and intermediate files stay out of the core repository. See [Core Testing](Core-Testing).
