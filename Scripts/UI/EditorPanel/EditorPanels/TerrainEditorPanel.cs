using System.Collections.Generic;
using System.Linq;
using GameObject = Godot.Control;
using SM = StringManager;
using TB = Operations.TerrainBrush;

namespace EditorPanels {
    //The terrain panel: the brushes (a toolbar of icons with the settings of the tool), the terrain layers of the city and
    //their auto-paint rules (cores with a heightmap terrain). The brush settings are preferences, the layers are city data.
    public class TerrainEditorPanel : EditorPanel {
        //the tools of the toolbar, in order
        static readonly TB.Tool[] tools = { TB.Tool.Raise, TB.Tool.Smooth, TB.Tool.Flatten, TB.Tool.Ramp, TB.Tool.Noise, TB.Tool.Paint, TB.Tool.Spray };
        static readonly string[] toolNames = { "RAISE", "SMOOTH", "FLATTEN", "RAMP", "NOISE", "PAINT", "SPRAY" };

        TB.Settings settings = new TB.Settings();
        bool singleStep;
        bool fixedHeight;
        float fixedHeightValue;
        TerrainModifier.Brush brush;

        //tools page
        EditorPanelElements.IconToggleRow toolRow;
        EditorPanelElements.Label toolLabel, hintLabel;
        EditorPanelElements.SliderWithInputField sizeSlider, strengthSlider, softnessSlider, rotationSlider, heightSlider, noiseScaleSlider;
        EditorPanelElements.Checkbox fixedHeightCheckbox, continuousCheckbox;
        EditorPanelElements.InputField seedField;
        EditorPanelElements.ScrollList shapeList, paintLayerList;

        //layers page
        EditorPanelElements.ScrollList layerList;
        EditorPanelElements.Button removeLayerButton, upButton, downButton, defaultButton;
        EditorPanelElements.InputField nameField, textureSizeField, redField, greenField, blueField;
        EditorPanelElements.TextureField textureField;
        readonly List<(CoreTerrainSettings.LayerField field, EditorPanelElement element)> fieldElements = new List<(CoreTerrainSettings.LayerField, EditorPanelElement)>();
        EditorPanelElements.Label noLayersLabel;
        int selectedLayer = -1; //id

        //auto-paint page
        EditorPanelElements.ScrollList ruleList;
        EditorPanelElements.Dropdown ruleLayerDropdown;
        EditorPanelElements.InputField minSlopeField, maxSlopeField, fadeSlopeField, minHeightField, maxHeightField, fadeHeightField, ruleStrengthField;
        EditorPanelElements.Button removeRuleButton;
        int selectedRule = -1;

        int shownRevision = -1;
        object shownCore;
        //the core has a layered terrain (terrain settings): without it the terrain is only the reference grid, and the
        //panel has the tools page only, without the tab buttons
        bool layered;

        CityGroundHelper Helper => builder.terrainClick.helper;
        TerrainLayerSet Layers => Helper?.elementManager.TerrainLayers;
        bool CanPaint => Helper != null && Operations.Terrain.CanPaint(Helper);

        public override void Initialize(GameObject canvas) {
            LoadPreferences();
            shownCore = null;
            shownRevision = -1;
            fieldElements.Clear();
            brush = null;
            layered = CoreTerrainSettings.Get() != null;
            if (!layered) {
                Initialize(canvas, 1, 2);
                InitializeTools(GetPage(0));
                return;
            }
            pageButtonNames.AddRange(new[] { SM.Get("TE_TAB_TOOLS"), SM.Get("TE_TAB_LAYERS"), SM.Get("TE_TAB_AUTOPAINT") });
            Initialize(canvas, 3, 2);
            InitializeTools(GetPage(0));
            InitializeLayers(GetPage(1));
            InitializeAutoPaint(GetPage(2));
        }

        // Tools

        void InitializeTools(EditorPanelPage p) {
            var icons = new List<string>();
            var tooltips = new List<string>();
            foreach (var name in toolNames) {
                icons.Add("res://Textures/TerrainTools/" + name.ToLowerInvariant() + ".svg");
                tooltips.Add(SM.Get("TE_TOOL_" + name) + "\n" + SM.Get("TE_HINT_" + name));
            }
            toolRow = p.AddIconToggleRow(SM.Get("TE_TOOL"), icons, tooltips, SetTool, 2);
            p.IncreaseRow(0.9f);
            toolLabel = p.AddLabel("", 2, null, null, 0.5f);
            p.IncreaseRow(0.5f);
            hintLabel = p.AddLabel("", 2, null, null, 0.8f);
            p.IncreaseRow(0.8f);
            sizeSlider = p.AddSliderWithInputField(SM.Get("TE_SIZE"), 0.5f, 100, v => { settings.size = System.Math.Max(0.1f, v); Changed(); }, 1, SM.Get("TE_SIZE_TOOLTIP"));
            strengthSlider = p.AddSliderWithInputField(SM.Get("TE_STRENGTH"), 0, 1, v => { settings.strength = System.Math.Clamp(v, 0, 1); Changed(); }, 1, SM.Get("TE_STRENGTH_TOOLTIP"));
            p.IncreaseRow();
            softnessSlider = p.AddSliderWithInputField(SM.Get("TE_SOFTNESS"), 0, 1, v => { settings.softness = System.Math.Clamp(v, 0, 1); Changed(); }, 1, SM.Get("TE_SOFTNESS_TOOLTIP"));
            rotationSlider = p.AddSliderWithInputField(SM.Get("TE_ROTATION"), -180, 180, v => { settings.rotation = v; Changed(); }, 1, SM.Get("TE_ROTATION_TOOLTIP"));
            p.IncreaseRow();
            heightSlider = p.AddSliderWithInputField(SM.Get("TE_HEIGHT"), -100, 100, v => { fixedHeightValue = v; Changed(); }, 1);
            fixedHeightCheckbox = p.AddCheckbox(SM.Get("TE_FIXED_HEIGHT"), false, v => { fixedHeight = v; Changed(); }, 1, SM.Get("TE_FIXED_HEIGHT_TOOLTIP"));
            p.IncreaseRow();
            noiseScaleSlider = p.AddSliderWithInputField(SM.Get("TE_NOISE_SCALE"), 1, 200, v => { settings.noiseScale = System.Math.Max(0.1f, v); Changed(); }, 1, SM.Get("TE_NOISE_SCALE_TOOLTIP"));
            seedField = p.AddInputField(SM.Get("TE_NOISE_SEED"), "0", "0", GameEngine.InputContentType.Integer, v => { int.TryParse(v, out settings.noiseSeed); Changed(); }, 1);
            p.IncreaseRow();
            shapeList = p.AddScrollList(SM.Get("TE_SHAPE"), new List<string>(), new List<string>(), SetShape, 1, SM.Get("TE_SHAPE_TOOLTIP"));
            shapeList.SetThumbnailProvider(path => System.Threading.Tasks.Task.FromResult(ShapeThumbnail(path)));
            paintLayerList = p.AddScrollList(SM.Get("TE_LAYER"), new List<string>(), new List<string>(), SetPaintLayer, 1, SM.Get("TE_LAYER_TOOLTIP"));
            paintLayerList.SetThumbnailProvider(path => System.Threading.Tasks.Task.FromResult(LayerThumbnail(path)));
            p.IncreaseRow(5);
            continuousCheckbox = p.AddCheckbox(SM.Get("TE_CONTINUOUS"), true, v => { singleStep = !v; Changed(); }, 1, SM.Get("TE_CONTINUOUS_TOOLTIP"));
            p.AddButton(SM.Get("CLOSE"), Terminate, 1);
            p.IncreaseRow();

            var shapes = TB.Shapes();
            shapeList.SetItems(shapes.Select(s => SM.Get("TE_SHAPE_" + s.ToUpperInvariant())).ToList(), shapes);
        }

        void SetTool(int index) {
            settings.tool = tools[index];
            Changed();
        }

        void SetShape(int index) {
            var shapes = TB.Shapes();
            if (index >= 0 && index < shapes.Count) settings.shape = shapes[index];
            Changed();
        }

        void SetPaintLayer(int index) {
            var set = Layers;
            if (set != null && index >= 0 && index < set.layers.Count) settings.layer = set.layers[index].id;
            Changed();
        }

        //a setting changed: the brush follows, the settings are saved, the fields of the tool are shown
        void Changed() {
            if (reading) return;
            SavePreferences();
            ShowToolFields();
            ReloadTerrainModifier();
        }

        void ShowToolFields() {
            var tool = settings.tool;
            var index = System.Array.IndexOf(tools, tool);
            toolLabel.SetValue(SM.Get("TE_TOOL_" + toolNames[index]));
            hintLabel.SetValue(SM.Get("TE_HINT_" + toolNames[index]));
            var paint = TB.IsPaintTool(tool);
            strengthSlider.SetActive(tool != TB.Tool.Paint);
            rotationSlider.SetActive(tool != TB.Tool.Ramp && settings.shape != "round");
            fixedHeightCheckbox.SetActive(tool == TB.Tool.Flatten);
            heightSlider.SetActive(tool == TB.Tool.Flatten);
            heightSlider.SetInteractable(fixedHeight);
            noiseScaleSlider.SetActive(tool == TB.Tool.Noise);
            seedField.SetActive(tool == TB.Tool.Noise);
            shapeList.SetActive(tool != TB.Tool.Ramp);
            paintLayerList.SetActive(paint);
            continuousCheckbox.SetActive(tool != TB.Tool.Ramp);
            var canPaint = CanPaint;
            toolRow.SetButtonVisible(System.Array.IndexOf(tools, TB.Tool.Paint), canPaint);
            toolRow.SetButtonVisible(System.Array.IndexOf(tools, TB.Tool.Spray), canPaint);
        }

        public void ReloadTerrainModifier() {
            if (Helper == null) return;
            if (TB.IsPaintTool(settings.tool) && !CanPaint) settings.tool = TB.Tool.Raise;
            if (brush == null || brush.settings != settings) {
                brush = new TerrainModifier.Brush(Helper, settings, singleStep) { onPickHeight = PickHeight, onPickLayer = PickLayer };
            }
            brush.singleStep = singleStep;
            brush.flattenHeight = fixedHeight ? fixedHeightValue : null;
            brush.range = settings.size;
            builder.terrainClick.modifier = brush;
        }

        void PickHeight(float height) {
            fixedHeight = true;
            fixedHeightValue = height;
            ReadToolValues();
            Changed();
        }

        void PickLayer(int id) {
            settings.layer = id;
            ReadToolValues();
            Changed();
        }

        // Preferences

        void LoadPreferences() {
            try {
                var json = PreferencesManager.Get("terrainBrush", "");
                if (json != "") settings = Newtonsoft.Json.JsonConvert.DeserializeObject<TB.Settings>(json) ?? new TB.Settings();
            } catch (Newtonsoft.Json.JsonException) {
                settings = new TB.Settings();
            }
            if (!TB.Shapes().Contains(settings.shape)) settings.shape = "round";
            settings.invert = false;
            singleStep = PreferencesManager.Get("terrainBrushSingleStep", false);
            fixedHeight = PreferencesManager.Get("terrainBrushFixedHeight", false);
            fixedHeightValue = PreferencesManager.Get("terrainBrushHeight", 0f);
        }

        void SavePreferences() {
            PreferencesManager.Set("terrainBrush", Newtonsoft.Json.JsonConvert.SerializeObject(settings));
            PreferencesManager.Set("terrainBrushSingleStep", singleStep);
            PreferencesManager.Set("terrainBrushFixedHeight", fixedHeight);
            PreferencesManager.Set("terrainBrushHeight", fixedHeightValue);
        }

        bool reading;

        static void Quiet(EditorPanelElement element, object value) {
            var enabled = element.actionEnabled;
            element.actionEnabled = false;
            try {
                element.SetValue(value);
            } finally {
                element.actionEnabled = enabled;
            }
        }

        void ReadToolValues() {
            reading = true;
            try {
                Quiet(toolRow, System.Array.IndexOf(tools, settings.tool));
                Quiet(sizeSlider, settings.size);
                Quiet(strengthSlider, settings.strength);
                Quiet(softnessSlider, settings.softness);
                Quiet(rotationSlider, settings.rotation);
                Quiet(fixedHeightCheckbox, fixedHeight);
                Quiet(heightSlider, fixedHeightValue);
                Quiet(noiseScaleSlider, settings.noiseScale);
                Quiet(seedField, settings.noiseSeed.ToString());
                Quiet(continuousCheckbox, !singleStep);
                var shape = TB.Shapes().IndexOf(settings.shape);
                Quiet(shapeList, shape);
                shapeList.Reveal(shape);
                var set = Layers;
                var layer = set == null ? -1 : set.IndexOf(settings.layer);
                if (layer < 0 && set != null && set.layers.Count > 0) {
                    layer = 0;
                    settings.layer = set.layers[0].id;
                }
                if (layer >= 0) {
                    Quiet(paintLayerList, layer);
                    paintLayerList.Reveal(layer);
                } else {
                    paintLayerList.Deselect();
                }
            } finally {
                reading = false;
            }
            ShowToolFields();
        }

        // Thumbnails: the brush shapes and the layers (their texture, or "color:r,g,b")

        readonly Dictionary<string, Godot.Texture2D> thumbnails = new Dictionary<string, Godot.Texture2D>();

        Godot.Texture2D ShapeThumbnail(string shape) {
            if (thumbnails.TryGetValue("shape:" + shape, out var res)) return res;
            var image = TB.PreviewImage(new TB.Settings { shape = shape, softness = 0.5f }, 40);
            //white on the dark list: the weight as brightness
            for (int y = 0; y < 40; y++) {
                for (int x = 0; x < 40; x++) {
                    var a = image.GetPixel(x, y).A;
                    image.SetPixel(x, y, new Godot.Color(a, a, a, 1));
                }
            }
            res = Godot.ImageTexture.CreateFromImage(image);
            thumbnails["shape:" + shape] = res;
            return res;
        }

        Godot.Texture2D LayerThumbnail(string key) {
            if (key == null) return null;
            if (thumbnails.TryGetValue(key, out var res)) return res;
            if (key.StartsWith("color:")) {
                var parts = key.Substring(6).Split(',');
                var image = Godot.Image.CreateEmpty(8, 8, false, Godot.Image.Format.Rgba8);
                float Part(int i) => i < parts.Length && float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v / 255f : 1;
                image.Fill(new Godot.Color(Part(0), Part(1), Part(2)));
                res = Godot.ImageTexture.CreateFromImage(image);
            } else {
                res = UILayout.LoadPreview(key);
            }
            thumbnails[key] = res;
            return res;
        }

        static string ThumbnailKey(TerrainLayerSet set, TerrainLayerSet.Layer layer) {
            var path = Operations.TerrainLayers.FindTexture(layer.texture);
            if (path != null) return path;
            var c = set.ColorOf(layer);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "color:{0},{1},{2}", c.R * 255, c.G * 255, c.B * 255);
        }

        // Layers

        void InitializeLayers(EditorPanelPage p) {
            noLayersLabel = p.AddLabel(SM.Get("TE_NO_LAYERS"), 2);
            p.IncreaseRow();
            layerList = p.AddScrollList(SM.Get("TE_LAYERS"), new List<string>(), new List<string>(), SelectLayer, 2, SM.Get("TE_LAYERS_TOOLTIP"));
            layerList.SetThumbnailProvider(path => System.Threading.Tasks.Task.FromResult(LayerThumbnail(path)));
            p.IncreaseRow(5);
            downButton = p.AddButton(SM.Get("TE_MOVE_DOWN"), () => MoveLayer(1), 0.5f);
            upButton = p.AddButton(SM.Get("TE_MOVE_UP"), () => MoveLayer(-1), 0.5f);
            removeLayerButton = p.AddButton(SM.Get("TE_LAYER_REMOVE"), RemoveLayer, 0.5f, SM.Get("TE_LAYER_REMOVE_TOOLTIP"));
            p.AddButton(SM.Get("TE_LAYER_ADD"), AddLayer, 0.5f);
            p.IncreaseRow(0.8f);
            defaultButton = p.AddButton(SM.Get("TE_LAYER_DEFAULT"), SetDefaultLayer, 1, SM.Get("TE_LAYER_DEFAULT_TOOLTIP"));
            nameField = p.AddInputField(SM.Get("TE_LAYER_NAME"), "", "", GameEngine.InputContentType.Standard, v => UpdateLayer(new Operations.TerrainLayers.LayerValues { name = v }), 1, SM.Get("TE_LAYER_NAME_TOOLTIP"));
            p.IncreaseRow();
            textureField = p.AddTextureField(builder, SM.Get("TE_LAYER_TEXTURE"), SM.Get("TEXTURE_PH"), "", v => UpdateLayer(new Operations.TerrainLayers.LayerValues { texture = v ?? "" }),
                () => Layers?.ById(selectedLayer)?.texture ?? "", null, 1.5f, SM.Get("TE_LAYER_TEXTURE_TOOLTIP"));
            textureSizeField = p.AddInputField(SM.Get("TE_LAYER_TEXTURE_SIZE"), "4", "4", GameEngine.InputContentType.Decimal, v => {
                if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size) || float.TryParse(v, out size)) UpdateLayer(new Operations.TerrainLayers.LayerValues { textureSize = size });
            }, 0.5f, SM.Get("TE_LAYER_TEXTURE_SIZE_TOOLTIP"));
            p.IncreaseRow();
            blueField = p.AddInputField(SM.Get("TE_LAYER_BLUE"), "0", "0", GameEngine.InputContentType.Integer, v => SetColor(2, v), 2f / 3, SM.Get("TE_LAYER_COLOR_TOOLTIP"));
            greenField = p.AddInputField(SM.Get("TE_LAYER_GREEN"), "0", "0", GameEngine.InputContentType.Integer, v => SetColor(1, v), 2f / 3, SM.Get("TE_LAYER_COLOR_TOOLTIP"));
            redField = p.AddInputField(SM.Get("TE_LAYER_RED"), "0", "0", GameEngine.InputContentType.Integer, v => SetColor(0, v), 2f / 3, SM.Get("TE_LAYER_COLOR_TOOLTIP"));
            p.IncreaseRow();
            //the core's layer fields, made when the layers are first shown (see ShowLayers)
            layersPage = p;
        }

        EditorPanelPage layersPage;

        //the fields of the core's layer fields (built once per core)
        void BuildCoreFields() {
            var core = CoreTerrainSettings.Get();
            if (core == shownCore) return;
            shownCore = core;
            foreach (var (_, element) in fieldElements) element.SetActive(false);
            fieldElements.Clear();
            if (core == null) return;
            var p = layersPage;
            p.EnsureNewRow();
            foreach (var field in core.layerFields) {
                if (field?.name == null) continue;
                var f = field;
                var title = f.label != null ? SM.Get(f.label) : f.name;
                var tooltip = f.tooltip != null ? SM.Get(f.tooltip) : null;
                EditorPanelElement element;
                if (f.type == "enum" && f.values != null) {
                    var labels = new List<string>();
                    for (int i = 0; i < f.values.Length; i++) labels.Add(f.valueLabels != null && i < f.valueLabels.Length ? SM.Get(f.valueLabels[i]) : f.values[i]);
                    element = p.AddDropdown(title, labels, i => UpdateLayer(new Operations.TerrainLayers.LayerValues { fields = new Dictionary<string, string> { [f.name] = f.values[i] } }), 2, tooltip);
                } else {
                    element = p.AddInputField(title, "", "", GameEngine.InputContentType.Standard, v => UpdateLayer(new Operations.TerrainLayers.LayerValues { fields = new Dictionary<string, string> { [f.name] = v } }), 2, tooltip);
                }
                p.IncreaseRow();
                fieldElements.Add((f, element));
            }
            p.AddButton(SM.Get("TE_LAYERS_RESET"), ResetLayers, 2, SM.Get("TE_LAYERS_RESET_TOOLTIP"));
            p.IncreaseRow();
        }

        void SelectLayer(int index) {
            var set = Layers;
            if (set == null || index < 0 || index >= set.layers.Count) return;
            selectedLayer = set.layers[index].id;
            ShowLayerValues();
        }

        //runs a change of the layers, showing the error of an invalid value
        void LayerChange(System.Action action) {
            if (Layers == null) return;
            try {
                action();
            } catch (System.ArgumentException e) {
                GameEngine.LogWarning(e.Message);
                ShowLayers(true);
            }
        }

        void AddLayer() {
            var set = Layers;
            if (set == null) return;
            var n = set.layers.Count + 1;
            var name = SM.Get("TE_NEW_LAYER") + " " + n;
            while (set.IdOf(name) >= 0) name = SM.Get("TE_NEW_LAYER") + " " + ++n;
            LayerChange(() => {
                var index = set.IndexOf(selectedLayer);
                selectedLayer = Operations.TerrainLayers.Add(Helper.elementManager, new Operations.TerrainLayers.LayerValues { name = name }, index < 0 ? -1 : index + 1);
            });
        }

        void RemoveLayer() {
            if (Layers?.ById(selectedLayer) == null) return;
            var index = Layers.IndexOf(selectedLayer);
            LayerChange(() => Operations.TerrainLayers.Remove(Helper.elementManager, selectedLayer));
            var set = Layers;
            if (set.layers.Count > 0) selectedLayer = set.layers[System.Math.Min(index, set.layers.Count - 1)].id;
        }

        void MoveLayer(int delta) {
            var set = Layers;
            if (set?.ById(selectedLayer) == null) return;
            var position = set.IndexOf(selectedLayer) + delta;
            if (position < 0 || position >= set.layers.Count) return;
            LayerChange(() => Operations.TerrainLayers.Move(Helper.elementManager, selectedLayer, position));
        }

        void SetDefaultLayer() {
            if (Layers?.ById(selectedLayer) == null) return;
            LayerChange(() => Operations.TerrainLayers.SetDefault(Helper.elementManager, selectedLayer));
        }

        void UpdateLayer(Operations.TerrainLayers.LayerValues values) {
            if (reading || Layers?.ById(selectedLayer) == null) return;
            LayerChange(() => Operations.TerrainLayers.Update(Helper.elementManager, selectedLayer, values));
        }

        void SetColor(int channel, string value) {
            var layer = Layers?.ById(selectedLayer);
            if (reading || layer == null || !int.TryParse(value, out var v)) return;
            var color = layer.color != null && layer.color.Length >= 3 ? (float[])layer.color.Clone() : new float[] { 128, 128, 128 };
            color[channel] = System.Math.Clamp(v, 0, 255);
            UpdateLayer(new Operations.TerrainLayers.LayerValues { color = color });
        }

        void ResetLayers() {
            LayerChange(() => Operations.TerrainLayers.ResetToCore(Helper.elementManager));
        }

        //the layers in the lists (after a change of the city's layers, or when shown)
        void ShowLayers(bool force = false) {
            var set = Layers;
            var revision = set?.Revision ?? -1;
            if (!force && revision == shownRevision && CoreTerrainSettings.Get() == shownCore) return;
            shownRevision = revision;
            if (!layered) {
                ReadToolValues();
                return;
            }
            BuildCoreFields();
            var names = new List<string>();
            var images = new List<string>();
            var labels = new List<string>();
            if (set != null) {
                foreach (var layer in set.layers) {
                    names.Add(layer.name);
                    labels.Add(layer.id == set.defaultLayer ? layer.name + " " + SM.Get("TE_LAYER_IS_DEFAULT") : layer.name);
                    images.Add(ThumbnailKey(set, layer));
                }
                if (set.ById(selectedLayer) == null) selectedLayer = set.layers.Count > 0 ? set.layers[0].id : -1;
            }
            layerList.SetItems(labels, images);
            paintLayerList.SetItems(names, images);
            var hasLayers = set != null;
            noLayersLabel.SetActive(!hasLayers);
            foreach (var element in new EditorPanelElement[] { layerList, removeLayerButton, upButton, downButton, nameField, defaultButton, textureField, textureSizeField, redField, greenField, blueField }) {
                element.SetActive(hasLayers);
            }
            ReadToolValues();
            ShowLayerValues();
            ShowRules();
        }

        void ShowLayerValues() {
            var set = Layers;
            var layer = set?.ById(selectedLayer);
            reading = true;
            try {
                var index = set == null ? -1 : set.IndexOf(selectedLayer);
                if (index >= 0) {
                    Quiet(layerList, index);
                    layerList.Reveal(index);
                }
                foreach (var element in new EditorPanelElement[] { removeLayerButton, upButton, downButton, nameField, defaultButton, textureField, textureSizeField, redField, greenField, blueField }) {
                    element.SetInteractable(layer != null);
                }
                foreach (var (_, element) in fieldElements) element.SetInteractable(layer != null);
                if (layer == null) return;
                removeLayerButton.SetInteractable(set.layers.Count > 1);
                upButton.SetInteractable(index > 0);
                downButton.SetInteractable(index < set.layers.Count - 1);
                defaultButton.SetInteractable(layer.id != set.defaultLayer);
                Quiet(nameField, layer.name);
                Quiet(textureField, layer.texture ?? "");
                Quiet(textureSizeField, layer.textureSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var c = layer.color ?? new float[] { 255, 0, 255 };
                Quiet(redField, ((int)c[0]).ToString());
                Quiet(greenField, ((int)c[1]).ToString());
                Quiet(blueField, ((int)c[2]).ToString());
                foreach (var (field, element) in fieldElements) {
                    string value = null;
                    layer.fields?.TryGetValue(field.name, out value);
                    if (element is EditorPanelElements.Dropdown dropdown) Quiet(dropdown, System.Math.Max(0, System.Array.IndexOf(field.values, value)));
                    else Quiet(element, value ?? "");
                }
            } finally {
                reading = false;
            }
        }

        // Auto-paint

        void InitializeAutoPaint(EditorPanelPage p) {
            p.AddLabel(SM.Get("TE_AUTOPAINT_INFO"), 2, null, null, 1.2f);
            p.IncreaseRow(1.2f);
            ruleList = p.AddScrollList(SM.Get("TE_RULES"), new List<string>(), SelectRule, 2, SM.Get("TE_RULES_TOOLTIP"));
            p.IncreaseRow(5);
            p.AddButton(SM.Get("TE_MOVE_DOWN"), () => MoveRule(1), 0.5f);
            p.AddButton(SM.Get("TE_MOVE_UP"), () => MoveRule(-1), 0.5f);
            removeRuleButton = p.AddButton(SM.Get("TE_RULE_REMOVE"), RemoveRule, 0.5f);
            p.AddButton(SM.Get("TE_RULE_ADD"), AddRule, 0.5f);
            p.IncreaseRow(0.8f);
            ruleLayerDropdown = p.AddDropdown(SM.Get("TE_LAYER"), new List<string>(), i => EditRule(r => r.layer = Layers.layers[i].id), 2);
            p.IncreaseRow();
            fadeSlopeField = RuleField(p, "TE_FADE_SLOPE", (r, v) => r.fadeSlope = v ?? 0);
            maxSlopeField = RuleField(p, "TE_MAX_SLOPE", (r, v) => r.maxSlope = v ?? 90);
            minSlopeField = RuleField(p, "TE_MIN_SLOPE", (r, v) => r.minSlope = v ?? 0);
            p.IncreaseRow();
            fadeHeightField = RuleField(p, "TE_FADE_HEIGHT", (r, v) => r.fadeHeight = v ?? 0);
            maxHeightField = RuleField(p, "TE_MAX_HEIGHT", (r, v) => r.maxHeight = v);
            minHeightField = RuleField(p, "TE_MIN_HEIGHT", (r, v) => r.minHeight = v);
            p.IncreaseRow();
            ruleStrengthField = RuleField(p, "TE_RULE_STRENGTH", (r, v) => r.strength = v ?? 1);
            p.IncreaseRow();
        }

        EditorPanelElements.InputField RuleField(EditorPanelPage p, string key, System.Action<TerrainLayerSet.AutoPaintRule, float?> set) {
            return p.AddInputField(SM.Get(key), "", "", GameEngine.InputContentType.Decimal, v => {
                float? value = null;
                if (!string.IsNullOrWhiteSpace(v)) {
                    if (!float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && !float.TryParse(v, out parsed)) return;
                    value = parsed;
                }
                EditRule(r => set(r, value));
            }, 2f / 3, SM.Get(key + "_TOOLTIP"));
        }

        void SelectRule(int index) {
            selectedRule = index;
            ShowRuleValues();
        }

        List<TerrainLayerSet.AutoPaintRule> CopyRules() {
            return Layers.Clone().autoPaint;
        }

        void SetRules(List<TerrainLayerSet.AutoPaintRule> rules) {
            LayerChange(() => Operations.TerrainLayers.SetAutoPaint(Helper.elementManager, rules));
        }

        void AddRule() {
            var set = Layers;
            if (set == null || set.layers.Count == 0) return;
            var rules = CopyRules();
            rules.Add(new TerrainLayerSet.AutoPaintRule { layer = set.layers[0].id, minSlope = 30, fadeSlope = 5 });
            selectedRule = rules.Count - 1;
            SetRules(rules);
        }

        void RemoveRule() {
            if (Layers == null || selectedRule < 0 || selectedRule >= Layers.autoPaint.Count) return;
            var rules = CopyRules();
            rules.RemoveAt(selectedRule);
            selectedRule = System.Math.Min(selectedRule, rules.Count - 1);
            SetRules(rules);
        }

        void MoveRule(int delta) {
            if (Layers == null || selectedRule < 0 || selectedRule >= Layers.autoPaint.Count) return;
            var target = selectedRule + delta;
            if (target < 0 || target >= Layers.autoPaint.Count) return;
            var rules = CopyRules();
            (rules[selectedRule], rules[target]) = (rules[target], rules[selectedRule]);
            selectedRule = target;
            SetRules(rules);
        }

        void EditRule(System.Action<TerrainLayerSet.AutoPaintRule> edit) {
            if (reading || Layers == null || selectedRule < 0 || selectedRule >= Layers.autoPaint.Count) return;
            var rules = CopyRules();
            edit(rules[selectedRule]);
            SetRules(rules);
        }

        static string Number(float? value) => value.HasValue ? value.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";

        void ShowRules() {
            var set = Layers;
            var items = new List<string>();
            if (set != null) {
                foreach (var r in set.autoPaint) {
                    var text = (set.ById(r.layer)?.name ?? "?") + ": " + Number(r.minSlope) + "-" + Number(r.maxSlope) + "°";
                    if (r.minHeight.HasValue || r.maxHeight.HasValue) text += ", " + (r.minHeight.HasValue ? Number(r.minHeight) : "") + ".." + (r.maxHeight.HasValue ? Number(r.maxHeight) : "") + " m";
                    items.Add(text);
                }
                ruleLayerDropdown.SetOptions(set.Names());
            }
            ruleList.SetItems(items);
            if (selectedRule >= items.Count) selectedRule = items.Count - 1;
            ShowRuleValues();
        }

        void ShowRuleValues() {
            var set = Layers;
            var rule = set != null && selectedRule >= 0 && selectedRule < set.autoPaint.Count ? set.autoPaint[selectedRule] : null;
            reading = true;
            try {
                if (rule != null) Quiet(ruleList, selectedRule);
                foreach (var element in new EditorPanelElement[] { removeRuleButton, ruleLayerDropdown, minSlopeField, maxSlopeField, fadeSlopeField, minHeightField, maxHeightField, fadeHeightField, ruleStrengthField }) {
                    element.SetInteractable(rule != null);
                }
                if (rule == null) return;
                Quiet(ruleLayerDropdown, System.Math.Max(0, set.IndexOf(rule.layer)));
                Quiet(minSlopeField, Number(rule.minSlope));
                Quiet(maxSlopeField, Number(rule.maxSlope));
                Quiet(fadeSlopeField, Number(rule.fadeSlope));
                Quiet(minHeightField, Number(rule.minHeight));
                Quiet(maxHeightField, Number(rule.maxHeight));
                Quiet(fadeHeightField, Number(rule.fadeHeight));
                Quiet(ruleStrengthField, Number(rule.strength));
            } finally {
                reading = false;
            }
        }

        // Activation

        public override void SetActive(bool active) {
            if (!PrepareActivation(active)) return;
            //the core changed between a layered terrain and a grid only one since the panel was made: the tabs follow
            if (active && layered != (CoreTerrainSettings.Get() != null)) Initialize(lastCanvas);
            base.SetActive(active);
            if (active) {
                ShowLayers(true);
                ReloadTerrainModifier();
            }
        }

        //after an update of the city (an undo, a load, a change from the API): the layers shown follow
        public override void Update() {
            if (!ActiveSelf()) return;
            ShowLayers();
            HandleShortcuts();
        }

        //[ and ] resize the brush, the digits pick the tools of the toolbar
        void HandleShortcuts() {
            if (builder.TextInputFocused()) return;
            float? size = null;
            if (GameEngine.Input.GetInputStart(GameEngine.Input.KeyCommand.BrushSmaller)) size = settings.size / 1.2f;
            if (GameEngine.Input.GetInputStart(GameEngine.Input.KeyCommand.BrushBigger)) size = settings.size * 1.2f;
            if (size.HasValue) {
                settings.size = System.Math.Clamp((float)System.Math.Round(size.Value, 1), 0.5f, 100);
                Quiet(sizeSlider, settings.size);
                Changed();
            }
            for (int i = 0; i < tools.Length; i++) {
                if (!GameEngine.Input.GetInputStart(GameEngine.Input.KeyCommand.BrushTool1 + i)) continue;
                if (TB.IsPaintTool(tools[i]) && !CanPaint) continue;
                if (ActivePage() != 0) ShowPage(0);
                toolRow.SetValue(i);
            }
        }
    }
}
