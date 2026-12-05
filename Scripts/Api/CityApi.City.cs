using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Newtonsoft.Json.Linq;
using SM = StringManager;

namespace Api {
    //The city as a whole: files, terrain, city-wide generation and editing
    public partial class CityApi {
        // Files

        [ApiMethod("city.new", "Creates a city in a folder from a template of a core (see cores.templates) and loads it")]
        public Task<object> NewCity(string folder, string core, string template, int terrainSize = 4096, int heightmapResolution = 4096, float maxHeight = 1000,
            bool installPythonModules = false) {

            RequireNoTransaction("creating a city");
            return RunLong(async () => {
                if (string.IsNullOrEmpty(folder)) throw ApiException.InvalidParam("missing folder");
                RequireCore(core);
                if (System.Array.IndexOf(Operations.CityFiles.HeightmapResolutions, heightmapResolution) < 0) {
                    throw ApiException.InvalidValue("heightmapResolution must be one of " + string.Join(", ", Operations.CityFiles.HeightmapResolutions));
                }
                if (terrainSize <= 0 || maxHeight <= 0) throw ApiException.InvalidValue("terrainSize and maxHeight must be positive");
                if (File.Exists(Path.Combine(folder, "city.json.gz"))) throw new ApiException("already_exists", "the folder already contains a city");
                string templateFolder = null;
                foreach (var t in Operations.CityFiles.GetTemplates(core).folders) {
                    if (Path.GetFileName(t) == template) templateFolder = t;
                }
                if (templateFolder == null) throw ApiException.NotFound("template '" + template + "' of " + core);
                builder.BeginExternalChange();
                try {
                    Operations.CityFiles.CreateCityFolder(folder, core, templateFolder, terrainSize, heightmapResolution, maxHeight);
                } catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException) {
                    throw new ApiException("io_error", e.Message);
                }
                return await LoadCity(folder, "never", installPythonModules);
            });
        }

        async Task<object> LoadCity(string folder, string migrate, bool installPythonModules, bool rememberAsLastCity = false) {
            if (migrate != "never" && migrate != "always") throw ApiException.InvalidValue("migrate must be 'never' or 'always'");
            builder.CloseAllPanels();
            drawings.Clear();
            var interaction = new Operations.FixedInteraction { allowMigration = migrate == "always", installPythonModules = installPythonModules };
            var options = new CityDecoder.LoadOptions { interaction = interaction, progress = progress, rememberAsLastCity = rememberAsLastCity };
            var res = await Operations.CityFiles.Load(M, folder, options);
            if (!res.success) {
                var code = res.error == "migration_required" ? "migration_required" : res.error;
                throw new ApiException(code, interaction.lastError ?? res.message);
            }
            //the city is complete after its first update
            M.worldChanged = true;
            M.ProcessUpdate();
            History.UndoManager.Clear();
            return CityInfo();
        }

        [ApiMethod("city.load", "Loads the city of a folder. migrate: 'always' to migrate a city made with another version of its core (the city files are changed), 'never' to fail instead. remember: load it again when the program starts")]
        public Task<object> Load(string folder, string migrate = "never", bool installPythonModules = false, bool remember = false) {
            RequireNoTransaction("loading a city");
            return RunLong(() => {
                if (string.IsNullOrEmpty(folder)) throw ApiException.InvalidParam("missing folder");
                if (!File.Exists(Path.Combine(folder, "city.json.gz"))) throw ApiException.NotFound("city in '" + folder + "'");
                return LoadCity(folder, migrate, installPythonModules, remember);
            });
        }

        [ApiMethod("city.reload", "Loads the current city again from its saved file (the unsaved changes are lost)")]
        public Task<object> Reload() {
            RequireCity();
            RequireNoTransaction("reloading the city");
            var folder = PreferencesManager.workingDirectory;
            return RunLong(() => LoadCity(folder, "never", false));
        }

        [ApiMethod("city.save", "Saves the city in its folder")]
        public Task<object> Save() {
            RequireCity();
            return RunLong(async () => {
                Flush();
                var error = await Operations.CityFiles.Save(M, progress);
                if (error != null) throw new ApiException("io_error", error);
                return (object)new { folder = PreferencesManager.workingDirectory };
            });
        }

        [ApiMethod("city.close", "Closes the city (the unsaved changes are lost)")]
        public void Close() {
            RequireNoTransaction("closing the city");
            if (busy > 0 || IsLongOperationRunning()) throw new ApiException("busy", "another operation is running");
            builder.CloseAllPanels();
            drawings.Clear();
            Operations.CityFiles.Close(M);
            builder.Reload();
        }

        [ApiMethod("city.exportJson", "Writes the export JSON of the city (with the generated geometry, as read by the exporters of the cores)")]
        public Task<object> ExportJson(string path) {
            RequireCity();
            if (string.IsNullOrEmpty(path)) throw ApiException.InvalidParam("missing path");
            return RunLong(async () => {
                Flush();
                CreateParentFolder(path);
                var error = await Operations.CityFiles.ExportJson(M, path, progress);
                if (error != null) throw new ApiException("export_failed", error);
                return (object)new { path };
            });
        }

        [ApiMethod("city.export", "Exports the city with an exporter of the core (by one of its formats, see exporters.list), with the given flags (the others keep their default, the ones with a format are set by it)")]
        public Task<object> Export(string path, string exporter, Dictionary<string, bool> flags = null, bool showConsole = false) {
            RequireCity();
            if (string.IsNullOrEmpty(path)) throw ApiException.InvalidParam("missing path");
            var exp = CityExporter.FindExporter(exporter);
            if (exp == null) throw ApiException.NotFound("exporter '" + exporter + "'");
            var known = new HashSet<string>();
            foreach (var f in exp.settings.flags ?? new FileBrowserHelper.CustomExporterFlags[0]) known.Add(f.id);
            if (flags != null) {
                foreach (var key in flags.Keys) if (!known.Contains(key)) throw ApiException.InvalidValue("unknown flag '" + key + "' (" + string.Join(", ", known) + ")");
            }
            var format = CityExporter.GetFormats(exp).Find(f => string.Equals(f, exporter, System.StringComparison.OrdinalIgnoreCase));
            var forced = CityExporter.GetFormatFlags(exp, format);
            var values = CityExporter.GetExporterFlags(exp, flags, format);
            var locked = CityExporter.GetLockedFlags(exp, values);
            if (flags != null) {
                foreach (var key in flags.Keys) {
                    if (forced.ContainsKey(key)) throw ApiException.InvalidValue("the flag '" + key + "' is set by the format (" + string.Join(", ", CityExporter.GetFormats(exp)) + ")");
                    if (locked.Contains(key)) throw ApiException.InvalidValue("the flag '" + key + "' can't be set with the values of the others");
                }
            }
            path = CityExporter.WithFormat(path, format, CityExporter.GetFormats(exp));
            return RunLong(async () => {
                Flush();
                CreateParentFolder(path);
                var res = await CityExporter.ExportWithExporterAsync(exp, values, M, path, showConsole, progress);
                if (!res.success) throw new ApiException("export_failed", res.error, new { exitCode = res.exitCode, output = res.output, items = res.items });
                return (object)new { path, exitCode = res.exitCode, output = res.output, items = res.items };
            });
        }

        [ApiMethod("city.validate", "Validates the city with the exporters of the core that can (or the one of the format): a dry export to a temporary folder, " +
            "returning the warnings and errors the exporters reported (level, message, element {name, kind}, code, position, details, exporter); ok: no errors")]
        public Task<object> Validate(string exporter = null) {
            RequireCity();
            var validators = CityValidator.GetValidators(exporter);
            if (validators.Count == 0) {
                throw ApiException.NotFound(exporter == null ? "exporter of the core that can validate a city" : "exporter '" + exporter + "' that can validate a city");
            }
            return RunLong(async () => {
                Flush();
                return (object)await CityValidator.ValidateAsync(M, validators, progress);
            });
        }

        //the folder of an exported file is created if missing
        static void CreateParentFolder(string path) {
            try {
                var folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            } catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException || e is System.ArgumentException || e is System.NotSupportedException) {
                throw new ApiException("io_error", "could not create the folder of " + path + ": " + e.Message);
            }
        }

        // Terrain

        [ApiMethod("terrain.brush", "One step of a terrain brush at the position, range meters wide (radius): mode raise or lower (by intensity meters), smooth (towards the average of the neighbours), " +
            "flatten (towards height, or the height under the center), level (flatten with intensity squared), noise (adds fractal noise up to intensity meters, noiseScale meters wide, seed), " +
            "paint (layer solid where the brush is full), spray (layer blended with what is there by intensity) or erase (the painting by hand, by intensity). " +
            "The blending modes take intensity as a strength (0-1). softness: the share of the radius over which the brush fades (0-1); shape: round, square or one of terrain.brush.shapes; " +
            "rotation: degrees. layer: a layer name or id of terrain.layers.list (cores with a heightmap terrain)")]
        public void TerrainBrush(string mode, Vector3 position, float range = 3, float intensity = 1, float? height = null, Newtonsoft.Json.Linq.JToken layer = null,
            float softness = 0, string shape = "round", float rotation = 0, float noiseScale = 20, int seed = 0) {
            var s = new Operations.TerrainBrush.Settings { size = range, strength = intensity, softness = softness, shape = shape, rotation = rotation, noiseScale = noiseScale, noiseSeed = seed };
            switch (mode) {
                case "raise": s.tool = Operations.TerrainBrush.Tool.Raise; break;
                case "lower": s.tool = Operations.TerrainBrush.Tool.Raise; s.invert = true; break;
                case "smooth": s.tool = Operations.TerrainBrush.Tool.Smooth; break;
                case "flatten": s.tool = Operations.TerrainBrush.Tool.Flatten; break;
                case "level": s.tool = Operations.TerrainBrush.Tool.Flatten; s.strength = intensity * intensity; break;
                case "noise": s.tool = Operations.TerrainBrush.Tool.Noise; break;
                case "paint": s.tool = Operations.TerrainBrush.Tool.Paint; break;
                case "spray": s.tool = Operations.TerrainBrush.Tool.Spray; break;
                case "erase": s.tool = Operations.TerrainBrush.Tool.Spray; s.invert = true; break;
                default: throw ApiException.InvalidValue("mode must be raise, lower, smooth, flatten, level, noise, paint, spray or erase");
            }
            var flatten = s.tool == Operations.TerrainBrush.Tool.Flatten;
            var paint = Operations.TerrainBrush.IsPaintTool(s.tool);
            if (height.HasValue && !flatten) throw ApiException.InvalidParam("height is only for the flatten and level modes");
            if (layer != null && (!paint || s.invert)) throw ApiException.InvalidParam("layer is only for the paint and spray modes");
            if (softness < 0 || softness > 1) throw ApiException.InvalidValue("softness must be 0-1");
            if (!Operations.TerrainBrush.Shapes().Contains(shape)) throw ApiException.InvalidValue("unknown shape " + shape + " (see terrain.brush.shapes)");
            if (range < 0) range = s.size = 0;
            if (paint) {
                RequirePaint();
                if (!s.invert) {
                    if (layer == null) throw ApiException.InvalidParam("the " + mode + " mode needs a layer");
                    s.layer = ParseLayer(layer);
                }
            }
            ApplyChange("terrain", () => Operations.TerrainBrush.Step(builder.helper, s, position, null, height ?? Operations.TerrainBrush.PickHeight(position)));
        }

        [ApiMethod("terrain.brush.shapes", "The shapes of the terrain brushes: round and square (shaped by the softness), then images")]
        public List<string> TerrainBrushShapes() {
            return Operations.TerrainBrush.Shapes();
        }

        [ApiMethod("terrain.ramp", "Makes an even slope of the base heights from start to end, range meters wide on each side, fading over softness (0-1); " +
            "onGround: from the terrain heights at the two points (else the y of start and end); strength: how much of the way to the slope (0-1)")]
        public void TerrainRamp(Vector3 start, Vector3 end, float range = 5, float softness = 0.3f, bool onGround = true, float strength = 1) {
            RequireCity();
            if (range <= 0) throw ApiException.InvalidValue("range must be positive");
            if (softness < 0 || softness > 1) throw ApiException.InvalidValue("softness must be 0-1");
            if (onGround) {
                start.Y = Operations.TerrainBrush.PickHeight(start);
                end.Y = Operations.TerrainBrush.PickHeight(end);
            }
            ApplyChange("terrain.ramp", () => {
                if (!Operations.TerrainBrush.Ramp(builder.helper, start, end, range, softness, strength)) throw ApiException.InvalidValue("the ramp is off the terrain");
            });
        }

        void RequirePaint() {
            RequireCity();
            if (!Operations.Terrain.CanPaint(builder.helper)) throw new ApiException("not_supported", "the core of the city has no heightmap terrain with layers");
        }

        TerrainLayerSet RequireLayers() {
            RequireCity();
            return M.TerrainLayers ?? throw new ApiException("not_supported", "the core of the city has no heightmap terrain");
        }

        //a layer of the city: its name or id, or none (-1)
        int ParseLayer(Newtonsoft.Json.Linq.JToken token, bool allowNone = true) {
            var set = RequireLayers();
            if (token == null || token.Type == Newtonsoft.Json.Linq.JTokenType.Null || (token.Type == Newtonsoft.Json.Linq.JTokenType.String && token.Value<string>() == "none")
                || (token.Type == Newtonsoft.Json.Linq.JTokenType.Integer && token.Value<int>() == -1)) {
                if (!allowNone) throw ApiException.InvalidValue("a layer is needed");
                return -1;
            }
            if (token.Type == Newtonsoft.Json.Linq.JTokenType.Integer) {
                var id = token.Value<int>();
                if (set.IndexOf(id) < 0) throw ApiException.InvalidValue("the city has no terrain layer with id " + id);
                return id;
            }
            var name = token.Type == Newtonsoft.Json.Linq.JTokenType.String ? token.Value<string>() : null;
            var res = name == null || name.StartsWith('#') ? -1 : set.IdOf(name);
            if (res < 0) throw ApiException.InvalidValue("unknown layer " + token + " (the layers: " + string.Join(", ", set.Names()) + (allowNone ? ", or none)" : ")"));
            return res;
        }

        void CheckGridArea(int x, int z, int width, int depth) {
            var grid = Operations.Terrain.GetGridSize(builder.helper);
            if (width <= 0 || depth <= 0) throw ApiException.InvalidValue("width and depth must be positive");
            if (x < 0 || z < 0 || x + width > grid || z + depth > grid) throw ApiException.InvalidValue("the area is out of the grid (0-" + grid + ")");
        }

        [ApiMethod("terrain.heights.get", "The heights (in meters) of an area of the heightmap grid (see terrain.info), row by row along z; encoding: base64 (little endian float32) or array (a list of rows); " +
            "layer: base (edited, saved and followed by the elements, what terrain.heights.set writes) or conformed (the base with the stamps of the elements, drawn and exported, see terrain.info conform)")]
        public object GetTerrainHeights(int x, int z, int width, int depth, string encoding = "base64", string layer = "base") {
            RequireCity();
            if (encoding != "base64" && encoding != "array") throw ApiException.InvalidValue("encoding must be base64 or array");
            if (layer != "base" && layer != "conformed") throw ApiException.InvalidValue("layer must be base or conformed");
            CheckGridArea(x, z, width, depth);
            var heights = Operations.Terrain.GetHeights(builder.helper, x, z, width, depth, layer == "conformed");
            object data;
            if (encoding == "base64") {
                var bytes = new byte[width * depth * sizeof(float)];
                System.Buffer.BlockCopy(heights, 0, bytes, 0, bytes.Length);
                data = System.Convert.ToBase64String(bytes);
            } else {
                var rows = new List<float[]>();
                for (int i = 0; i < depth; i++) {
                    var row = new float[width];
                    for (int j = 0; j < width; j++) row[j] = heights[i, j];
                    rows.Add(row);
                }
                data = rows;
            }
            return new { x, z, width, depth, encoding, layer, heights = data };
        }

        static List<T[]> Rows<T>(int width, int depth, System.Func<int, int, T> value) {
            var res = new List<T[]>();
            for (int i = 0; i < depth; i++) {
                var row = new T[width];
                for (int j = 0; j < width; j++) row[j] = value(i, j);
                res.Add(row);
            }
            return res;
        }

        [ApiMethod("terrain.layers.get", "The layers of an area of the heightmap grid, row by row along z, as arrays of rows of layer ids (see terrain.layers.list): each sample has a base layer, " +
            "an overlay layer and the weight of the overlay (blends, 0-255); empty if the core has no heightmap terrain. layer: visible (what is drawn and exported: the auto-paint rules, " +
            "the painting by hand and the paints of the elements over it, with the holes) or painted (only the painting by hand, -1 for what is under it)")]
        public object GetTerrainLayers(int x, int z, int width, int depth, string layer = "visible") {
            RequireCity();
            if (layer != "visible" && layer != "painted") throw ApiException.InvalidValue("layer must be visible or painted");
            CheckGridArea(x, z, width, depth);
            if (layer == "painted") {
                var painted = Operations.Terrain.GetPainting(builder.helper, x, z, width, depth);
                int Id(byte value) => value == TerrainLayerSet.None ? -1 : value;
                return new {
                    x, z, width, depth, layer,
                    layers = Rows(width, depth, (i, j) => Id(painted[i, j].baseLayer)),
                    overlays = Rows(width, depth, (i, j) => Id(painted[i, j].overlay)),
                    blends = Rows(width, depth, (i, j) => (int)painted[i, j].blend)
                };
            }
            var set = M.TerrainLayers;
            if (set == null || !M.terrainConformer.Active) return new { x, z, width, depth, layer, layers = new List<int[]>(), overlays = new List<int[]>(), blends = new List<int[]>(), holes = new List<bool[]>() };
            var visible = Operations.Terrain.GetVisibleLayers(builder.helper, x, z, width, depth);
            int IdAt(int position) => position < set.layers.Count ? set.layers[position].id : -1;
            return new {
                x, z, width, depth, layer,
                layers = Rows(width, depth, (i, j) => IdAt(visible[i, j].baseLayer)),
                overlays = Rows(width, depth, (i, j) => IdAt(visible[i, j].overlay)),
                blends = Rows(width, depth, (i, j) => visible[i, j].blend),
                holes = Rows(width, depth, (i, j) => visible[i, j].hole)
            };
        }

        [ApiMethod("terrain.layers.set", "Paints layers by hand on an area of the heightmap grid: layers is a list of rows along z of layer names or ids (see terrain.layers.list), " +
            "-1 or none for what is under the painting (erasing it); overlays and blends (optional, the same shape): a second layer per sample and its weight (0-255). " +
            "The paints of the elements (roads, intersections, painted patches) stay over it")]
        public void SetTerrainLayers(int x, int z, int width, int depth, Newtonsoft.Json.Linq.JToken layers, Newtonsoft.Json.Linq.JToken overlays = null, Newtonsoft.Json.Linq.JToken blends = null) {
            RequirePaint();
            CheckGridArea(x, z, width, depth);
            if ((overlays == null) != (blends == null)) throw ApiException.InvalidParam("overlays and blends go together");
            Newtonsoft.Json.Linq.JArray Row(Newtonsoft.Json.Linq.JToken rows, string name, int i) {
                if (!(rows is Newtonsoft.Json.Linq.JArray list) || list.Count != depth) throw ApiException.InvalidValue(name + " must be a list of " + depth + " rows");
                if (!(list[i] is Newtonsoft.Json.Linq.JArray row) || row.Count != width) throw ApiException.InvalidValue("row " + i + " of " + name + " must have " + width + " values");
                return row;
            }
            byte Id(Newtonsoft.Json.Linq.JToken token) {
                var id = ParseLayer(token);
                return id < 0 ? TerrainLayerSet.None : (byte)id;
            }
            var values = new TerrainLayerSet.Sample[depth, width];
            for (int i = 0; i < depth; i++) {
                var layerRow = Row(layers, "layers", i);
                var overlayRow = overlays == null ? null : Row(overlays, "overlays", i);
                var blendRow = blends == null ? null : Row(blends, "blends", i);
                for (int j = 0; j < width; j++) {
                    var sample = new TerrainLayerSet.Sample(Id(layerRow[j]), TerrainLayerSet.None, 0);
                    if (overlayRow != null) {
                        if (blendRow[j].Type != Newtonsoft.Json.Linq.JTokenType.Integer && blendRow[j].Type != Newtonsoft.Json.Linq.JTokenType.Float) throw ApiException.InvalidValue("the blends must be numbers (0-255)");
                        var blend = (int)System.Math.Round(blendRow[j].Value<double>());
                        if (blend < 0 || blend > 255) throw ApiException.InvalidValue("the blends must be 0-255");
                        sample.overlay = Id(overlayRow[j]);
                        sample.blend = (byte)blend;
                    }
                    values[i, j] = sample;
                }
            }
            ApplyChange("terrain.layers", () => Operations.Terrain.SetPainting(builder.helper, x, z, values));
        }

        //the layers of the city as the API gives them
        object LayersInfo(TerrainLayerSet set) {
            var core = CoreTerrainSettings.Get();
            var layers = new List<object>();
            foreach (var l in set.layers) {
                layers.Add(new {
                    l.id, l.name, l.texture, texturePath = Operations.TerrainLayers.FindTexture(l.texture), l.textureSize,
                    color = l.color ?? new float[] { 255, 0, 255 }, fields = l.fields ?? new Dictionary<string, string>()
                });
            }
            var rules = new List<object>();
            foreach (var r in set.autoPaint) rules.Add(AutoPaintRuleInfo(set, r));
            return new {
                layers,
                defaultLayer = set.defaultLayer,
                autoPaint = rules,
                maxLayers = TerrainLayerSet.MaxLayers,
                layerFields = core?.layerFields ?? new CoreTerrainSettings.LayerField[0]
            };
        }

        static object AutoPaintRuleInfo(TerrainLayerSet set, TerrainLayerSet.AutoPaintRule r) {
            return new { layer = r.layer, layerName = set.ById(r.layer)?.name, r.minSlope, r.maxSlope, r.minHeight, r.maxHeight, r.fadeSlope, r.fadeHeight, r.strength };
        }

        [ApiMethod("terrain.layers.list", "The terrain layers of the city (cores with a heightmap terrain): id (stable, what the painting refers to), name (what the elements paint), texture " +
            "(a file of the city folders, and texturePath where it was found), textureSize (meters per repetition), color (RGB 0-255) and the core's layer fields; in their order " +
            "(the order of the export); the default layer, the auto-paint rules and the core's layerFields")]
        public object ListTerrainLayers() {
            return LayersInfo(RequireLayers());
        }

        Operations.TerrainLayers.LayerValues LayerValues(string name, string texture, float? textureSize, Newtonsoft.Json.Linq.JToken color, Newtonsoft.Json.Linq.JToken fields) {
            try {
                return new Operations.TerrainLayers.LayerValues {
                    name = name, texture = texture, textureSize = textureSize,
                    color = color == null || color.Type == Newtonsoft.Json.Linq.JTokenType.Null ? null : color.ToObject<float[]>(),
                    fields = fields == null || fields.Type == Newtonsoft.Json.Linq.JTokenType.Null ? null : fields.ToObject<Dictionary<string, string>>()
                };
            } catch (Newtonsoft.Json.JsonException e) {
                throw ApiException.InvalidValue(e.Message);
            }
        }

        T LayerChange<T>(string label, System.Func<T> action) {
            RequireLayers();
            return ApplyChange(label, () => {
                try {
                    return action();
                } catch (System.ArgumentException e) {
                    throw ApiException.InvalidValue(e.Message);
                }
            });
        }

        [ApiMethod("terrain.layers.add", "Adds a terrain layer to the city (at position, the end if not given); returns its id. texture: a file of the city folders (e.g. texture/rock.png), " +
            "textureSize: meters per repetition, color: [r, g, b] 0-255, fields: values of the core's layer fields")]
        public object AddTerrainLayer(string name, string texture = null, float? textureSize = null, Newtonsoft.Json.Linq.JToken color = null, Newtonsoft.Json.Linq.JToken fields = null, int position = -1) {
            var values = LayerValues(name, texture, textureSize, color, fields);
            return LayerChange<object>("terrain.layers.add", () => new { id = Operations.TerrainLayers.Add(M, values, position) });
        }

        [ApiMethod("terrain.layers.update", "Changes a terrain layer of the city (a name or id): the values given (texture \"\" for none). Renaming a layer doesn't rename it in the " +
            "elements: the types of the core and the patches paint the layers by name")]
        public void UpdateTerrainLayer(Newtonsoft.Json.Linq.JToken layer, string name = null, string texture = null, float? textureSize = null, Newtonsoft.Json.Linq.JToken color = null, Newtonsoft.Json.Linq.JToken fields = null) {
            var id = ParseLayer(layer, false);
            var values = LayerValues(name, texture, textureSize, color, fields);
            LayerChange<object>("terrain.layers.update", () => { Operations.TerrainLayers.Update(M, id, values); return null; });
        }

        [ApiMethod("terrain.layers.remove", "Removes a terrain layer of the city (a name or id): its painting by hand shows what is under it, its auto-paint rules are removed, " +
            "the elements painting it paint nothing")]
        public void RemoveTerrainLayer(Newtonsoft.Json.Linq.JToken layer) {
            var id = ParseLayer(layer, false);
            LayerChange<object>("terrain.layers.remove", () => { Operations.TerrainLayers.Remove(M, id); return null; });
        }

        [ApiMethod("terrain.layers.move", "Moves a terrain layer of the city (a name or id) to a position of the list (the order of the export)")]
        public void MoveTerrainLayer(Newtonsoft.Json.Linq.JToken layer, int position) {
            var id = ParseLayer(layer, false);
            LayerChange<object>("terrain.layers.move", () => { Operations.TerrainLayers.Move(M, id, position); return null; });
        }

        [ApiMethod("terrain.layers.setDefault", "Sets the layer (a name or id) of the samples nothing paints")]
        public void SetDefaultTerrainLayer(Newtonsoft.Json.Linq.JToken layer) {
            var id = ParseLayer(layer, false);
            LayerChange<object>("terrain.layers.setDefault", () => { Operations.TerrainLayers.SetDefault(M, id); return null; });
        }

        [ApiMethod("terrain.layers.reset", "Replaces the terrain layers and the auto-paint rules of the city with the core's defaults (the painting by hand stays, by layer id)")]
        public void ResetTerrainLayers() {
            LayerChange<object>("terrain.layers.reset", () => { Operations.TerrainLayers.ResetToCore(M); return null; });
        }

        [ApiMethod("terrain.autoPaint.get", "The auto-paint rules of the city: each paints a layer where the terrain (as drawn) is within the slope (degrees) and height (meters) ranges, " +
            "fading in over fadeSlope degrees and fadeHeight meters, with a strength (0-1); in order, under the painting by hand")]
        public object GetAutoPaint() {
            var set = RequireLayers();
            var rules = new List<object>();
            foreach (var r in set.autoPaint) rules.Add(AutoPaintRuleInfo(set, r));
            return rules;
        }

        [ApiMethod("terrain.autoPaint.set", "Replaces the auto-paint rules of the city: a list of {layer (name or id), minSlope, maxSlope, minHeight, maxHeight, fadeSlope, fadeHeight, strength}, " +
            "all but layer optional (slopes 0-90 degrees, heights null for no limit)")]
        public void SetAutoPaint(Newtonsoft.Json.Linq.JToken rules) {
            RequireLayers();
            if (!(rules is Newtonsoft.Json.Linq.JArray list)) throw ApiException.InvalidValue("rules must be a list");
            var res = new List<TerrainLayerSet.AutoPaintRule>();
            foreach (var item in list) {
                if (!(item is Newtonsoft.Json.Linq.JObject obj)) throw ApiException.InvalidValue("each rule must be an object");
                var rule = new TerrainLayerSet.AutoPaintRule { layer = ParseLayer(obj["layer"], false) };
                float? Number(string name) {
                    var token = obj[name];
                    if (token == null || token.Type == Newtonsoft.Json.Linq.JTokenType.Null) return null;
                    if (token.Type != Newtonsoft.Json.Linq.JTokenType.Integer && token.Type != Newtonsoft.Json.Linq.JTokenType.Float) throw ApiException.InvalidValue(name + " must be a number");
                    return token.Value<float>();
                }
                foreach (var property in obj.Properties()) {
                    if (System.Array.IndexOf(new[] { "layer", "layerName", "minSlope", "maxSlope", "minHeight", "maxHeight", "fadeSlope", "fadeHeight", "strength" }, property.Name) < 0) {
                        throw ApiException.InvalidValue("unknown rule value " + property.Name);
                    }
                }
                rule.minSlope = Number("minSlope") ?? 0;
                rule.maxSlope = Number("maxSlope") ?? 90;
                rule.minHeight = Number("minHeight");
                rule.maxHeight = Number("maxHeight");
                rule.fadeSlope = Number("fadeSlope") ?? 0;
                rule.fadeHeight = Number("fadeHeight") ?? 0;
                rule.strength = Number("strength") ?? 1;
                res.Add(rule);
            }
            LayerChange<object>("terrain.autoPaint.set", () => { Operations.TerrainLayers.SetAutoPaint(M, res); return null; });
        }

        [ApiMethod("terrain.conform.bake", "Copies the conformed terrain (the base with the stamps of the elements) into the base heights, as one terrain edit")]
        public void BakeConformedTerrain() {
            RequireCity();
            if (!M.terrainConformer.Active) throw new ApiException("not_supported", "the core of the city doesn't conform the terrain to the elements");
            ApplyChange("terrain.conform.bake", () => Operations.Terrain.BakeConformed(builder.helper));
        }

        [ApiMethod("terrain.conform.refresh", "Makes the stamps of all the elements on the terrain again (they normally follow the changes of the elements)")]
        public void RefreshConformedTerrain() {
            RequireCity();
            M.terrainConformer.RefreshAll(M);
        }

        [ApiMethod("terrain.heights.set", "Sets the heights (in meters) of an area of the heightmap grid, as terrain.heights.get gives them; returns how many were out of the range of the terrain and clamped")]
        public object SetTerrainHeights(int x, int z, int width, int depth, Newtonsoft.Json.Linq.JToken heights, string encoding = "base64") {
            RequireCity();
            if (encoding != "base64" && encoding != "array") throw ApiException.InvalidValue("encoding must be base64 or array");
            CheckGridArea(x, z, width, depth);
            var values = new float[depth, width];
            try {
                if (encoding == "base64") {
                    var bytes = System.Convert.FromBase64String(heights.Value<string>());
                    if (bytes.Length != width * depth * sizeof(float)) throw ApiException.InvalidValue("the data has " + bytes.Length / sizeof(float) + " heights instead of " + width * depth);
                    System.Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
                } else {
                    if (!(heights is Newtonsoft.Json.Linq.JArray rows) || rows.Count != depth) throw ApiException.InvalidValue("heights must be a list of " + depth + " rows");
                    for (int i = 0; i < depth; i++) {
                        if (!(rows[i] is Newtonsoft.Json.Linq.JArray row) || row.Count != width) throw ApiException.InvalidValue("row " + i + " must have " + width + " heights");
                        for (int j = 0; j < width; j++) values[i, j] = row[j].Value<float>();
                    }
                }
            } catch (System.FormatException e) {
                throw ApiException.InvalidValue("invalid heights: " + e.Message);
            } catch (System.Exception e) when (e is System.InvalidCastException || e is System.ArgumentException) {
                throw ApiException.InvalidValue("invalid heights: " + e.Message);
            }
            var clamped = ApplyChange("terrain", () => Operations.Terrain.SetHeights(builder.helper, x, z, values));
            return new { clamped };
        }

        [ApiMethod("terrain.rescale", "Changes the heightmap range to -maxHeight..+maxHeight, preserving elevations (within float precision) or scaling them around zero with rescaleHeights; rejects range-only changes that would clip terrain")]
        public object RescaleTerrain(float maxHeight, bool rescaleHeights = false) {
            RequireCity();
            var previousMaxHeight = CityGroundHelper.maxHeight;
            ApplyChange("terrain.rescale", () => {
                try {
                    Operations.Terrain.RescaleHeightmap(builder.helper, maxHeight, rescaleHeights);
                } catch (System.ArgumentException e) {
                    throw ApiException.InvalidValue(e.Message);
                }
            });
            return new { previousMaxHeight, maxHeight, heightScale = rescaleHeights ? maxHeight / previousMaxHeight : 1, heightStep = Operations.Terrain.GetHeightStep(maxHeight) };
        }

        [ApiMethod("terrain.importHeightmap", "Sets the terrain heights from a grayscale image (in the city or extra folders), scale: the height of white " +
            "(terrain.heights.import with min 0 and max scale)")]
        public object ImportHeightmap(string file, float scale = 1) {
            return ImportHeights(file, 0, scale);
        }

        [ApiMethod("terrain.heights.import", "Sets the base heights from a grayscale image, north up (the first row is the +z edge): a 16-bit PNG, raw 16-bit (.r16/.raw, " +
            "little endian, square) or an image of another format (8-bit); file: in the city or extra folders, or a full path. Black is min, white max meters " +
            "(default 0 and the maxHeight of the terrain). The image is resampled to the grid, its corners on the corners of the terrain. Returns how many samples were clamped")]
        public object ImportHeights(string file, float min = 0, float? max = null) {
            RequireCity();
            var filename = File.Exists(file) ? file : PathHelper.FindInFolders(file);
            if (!File.Exists(filename)) throw ApiException.NotFound("image '" + file + "'");
            return ApplyChange("terrain.heights.import", () => {
                try {
                    return (object)new { clamped = Operations.TerrainFiles.ImportHeights(builder.helper, filename, min, max ?? CityGroundHelper.maxHeight) };
                } catch (IOException e) {
                    throw new ApiException("io_error", e.Message);
                }
            });
        }

        [ApiMethod("terrain.heights.export", "Writes the heights as a 16-bit grayscale image, north up: PNG or raw (.r16/.raw) by the extension of path; conformed: as conformed to the elements " +
            "(else the base heights); size: the pixels of a side (default the grid, see terrain.info); black is min and white max meters (default the lowest and highest height). " +
            "Returns the range written")]
        public object ExportHeights(string path, bool conformed = false, int size = 0, float? min = null, float? max = null) {
            RequireCity();
            if (System.Array.IndexOf(Operations.TerrainFiles.HeightExtensions, Path.GetExtension(path).ToLowerInvariant()) < 0) {
                throw ApiException.InvalidValue("the file must be .png, .r16 or .raw");
            }
            if (size < 0 || size > 16384) throw ApiException.InvalidValue("size must be 0-16384");
            if (min.HasValue && max.HasValue && max.Value <= min.Value) throw ApiException.InvalidValue("max must be higher than min");
            CreateParentFolder(path);
            Flush();
            try {
                var (from, to) = Operations.TerrainFiles.ExportHeights(builder.helper, path, conformed, size, min, max);
                return new { path = Path.GetFullPath(path), min = from, max = to, size = size > 0 ? size : Operations.Terrain.GetGridSize(builder.helper) };
            } catch (IOException e) {
                throw new ApiException("io_error", e.Message);
            }
        }

        [ApiMethod("terrain.layers.exportMasks", "Writes the weight of every terrain layer, as drawn and exported (with the paints of the elements), as an 8-bit grayscale PNG " +
            "<prefix><layer name>.png in the folder, north up, one pixel per grid sample; returns the files by layer name")]
        public object ExportLayerMasks(string folder, string prefix = "") {
            RequirePaint();
            Flush();
            try {
                return Operations.TerrainFiles.ExportLayerMasks(builder.helper, folder, prefix);
            } catch (IOException e) {
                throw new ApiException("io_error", e.Message);
            }
        }

        [ApiMethod("terrain.layers.importMasks", "Replaces the painting by hand with grayscale masks, north up, resampled to the grid: masks maps layers (names or ids) to images " +
            "(in the city or extra folders, or full paths). Each sample keeps its two strongest layers; where the masks add up to less than white, what is under the painting " +
            "(the default layer, the auto-paint rules) takes the rest")]
        public object ImportLayerMasks(Dictionary<string, string> masks) {
            RequirePaint();
            if (masks == null || masks.Count == 0) throw ApiException.InvalidParam("masks needs at least one layer");
            var files = new Dictionary<int, string>();
            foreach (var entry in masks) {
                var id = ParseLayer(int.TryParse(entry.Key, out var n) ? new Newtonsoft.Json.Linq.JValue(n) : new Newtonsoft.Json.Linq.JValue(entry.Key), false);
                var filename = File.Exists(entry.Value) ? entry.Value : PathHelper.FindInFolders(entry.Value);
                if (!File.Exists(filename)) throw ApiException.NotFound("image '" + entry.Value + "'");
                files[id] = filename;
            }
            return ApplyChange("terrain.layers.importMasks", () => {
                try {
                    Operations.TerrainFiles.ImportLayerMasks(builder.helper, files);
                } catch (IOException e) {
                    throw new ApiException("io_error", e.Message);
                }
                return (object)null;
            });
        }

        // Whole city

        [ApiMethod("city.generateTerrain", "Creates terrain patches between the roads (like Create > Whole city terrain)")]
        public Task<object> GenerateTerrain(float distance = 5, float segmentLength = 100, float fusionDistance = 0, int smoothing = 0, float internalDistance = 0, string texture = null) {
            RequireCity();
            return RunLong(async () => {
                builder.BeginExternalChange();
                if (texture != null) PreferencesManager.Set("curTerrainTexture", texture);
                await M.CreateCityTerrain(distance, segmentLength, fusionDistance, smoothing, internalDistance, progress);
                Flush();
                builder.EndExternalChange();
                return (object)new { terrainPatches = CountAlive(M.patches) };
            });
        }

        [ApiMethod("city.generateBuildings", "Creates building lines around the blocks between the roads (like Create > Whole city buildings), split into buildings with the presets")]
        public Task<object> GenerateBuildings(string linePreset, List<string> buildingPresets, float minLength = 15, float maxLength = 15, bool subdivide = true, bool nullOnly = false) {
            RequireCity();
            var lineState = Operations.Presets.Get("buildingLine", linePreset);
            if (lineState == null) throw ApiException.NotFound("building line preset '" + linePreset + "'");
            var presets = GetBuildingPresets(buildingPresets);
            if (presets.Count == 0) throw ApiException.InvalidParam("at least one building preset is needed");
            return RunLong(async () => {
                builder.BeginExternalChange();
                await M.CreateCityBuildings(minLength, maxLength, presets, subdivide, lineState, nullOnly ? new List<string>() { "" } : null, progress);
                Flush();
                builder.EndExternalChange();
                return (object)new { buildingLines = CountAlive(M.buildings) };
            });
        }

        [ApiMethod("city.eraseTerrain", "Deletes every terrain patch")]
        public void EraseTerrain() {
            ApplyChange(SM.Get("CT_ERASE"), () => Operations.City.EraseTerrain(M));
        }

        [ApiMethod("city.eraseBuildings", "Deletes every building line")]
        public void EraseBuildings() {
            ApplyChange(SM.Get("CB_ERASE"), () => Operations.City.EraseBuildings(M));
        }

        [ApiMethod("city.rotate", "Rotates the whole city (elements and terrain): 90ccw, 90cw or 180")]
        public Task<object> Rotate(string angle) {
            RequireCity();
            int rotation;
            switch (angle) {
                case "90ccw": rotation = 1; break;
                case "90cw": rotation = 2; break;
                case "180": rotation = 3; break;
                default: throw ApiException.InvalidValue("angle must be 90ccw, 90cw or 180");
            }
            RequireNoTransaction("rotating the city");
            return RunLong(async () => {
                builder.BeginExternalChange();
                await Operations.City.Rotate(M, rotation, progress);
                Flush();
                builder.EndExternalChange();
                return (object)null;
            });
        }

        static Operations.City.BatchKind ParseBatchKind(string kind) {
            switch (kind) {
                case "road": return Operations.City.BatchKind.Road;
                case "intersection": return Operations.City.BatchKind.Intersection;
                case "terrainPatch": return Operations.City.BatchKind.TerrainPatch;
                case "buildingLine": return Operations.City.BatchKind.BuildingLine;
                case "building": return Operations.City.BatchKind.Building;
                case "buildingSide": return Operations.City.BatchKind.BuildingSide;
                case "meshInstance": return Operations.City.BatchKind.MeshInstance;
                case "polygonalBuilding": return Operations.City.BatchKind.PolygonalBuilding;
                default: throw ApiException.InvalidValue("kind must be road, intersection, terrainPatch, buildingLine, building, buildingSide, meshInstance or polygonalBuilding");
            }
        }

        [ApiMethod("city.batchUpdate", "Sets fields of every element of a kind satisfying the where expression (like Edit > Batch update), returns how many were updated")]
        public int BatchUpdate(string kind, string update, string where = "") {
            var k = ParseBatchKind(kind);
            return ApplyChange(SM.Get("BATCH_UPDATE"), () => {
                try {
                    return Operations.City.BatchUpdate(M, k, update, where);
                } catch (Operations.City.BatchException e) {
                    switch (e.part) {
                        case Operations.City.BatchException.Part.Update: throw ApiException.InvalidValue("syntax error in the update expression: " + e.Message);
                        case Operations.City.BatchException.Part.Where: throw ApiException.InvalidValue("syntax error in the where expression: " + e.Message);
                        default: throw new ApiException("batch_failed", e.Message);
                    }
                }
            });
        }

        [ApiMethod("city.batchParameters", "The fields the batch update can use for a kind, by type of element")]
        public object BatchParameters(string kind) {
            RequireCity();
            var res = new Dictionary<string, List<object>>();
            foreach (var t in Operations.City.GetBatchParameters(ParseBatchKind(kind))) {
                var list = new List<object>();
                foreach (var p in t.Value) list.Add(new { name = p.name, type = p.type });
                res[t.Key] = list;
            }
            return res;
        }

        // Project settings

        [ApiMethod("project.settings.get", "The settings of the city: extra asset folders (of the city, and global) and ground overlay texture")]
        public object GetProjectSettings() {
            RequireCity();
            return new {
                extraFolders = PreferencesManager.GetList<string>("extraFolders", new List<string>()),
                globalExtraFolders = SettingsManager.GetList<string>("extraFolders", new List<string>()),
                overlayTexture = PreferencesManager.Get("overlayTex", "")
            };
        }

        [ApiMethod("project.settings.set", "Changes the settings of the city: extra asset folders of the city and ground overlay texture")]
        public object SetProjectSettings(List<string> extraFolders = null, string overlayTexture = null) {
            RequireCity();
            if (extraFolders != null) PreferencesManager.SetList("extraFolders", extraFolders);
            if (overlayTexture != null) {
                PreferencesManager.Set("overlayTex", overlayTexture);
                builder.helper.LoadOverlayTexture(overlayTexture);
            }
            return GetProjectSettings();
        }
    }
}
