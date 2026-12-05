using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameObject = Godot.Control;
using SM = StringManager;

namespace EditorPanels {
    public class TerrainEditorPanel : EditorPanel {
        EditorPanelElements.SliderWithInputField heightSlider;
        EditorPanelElements.Checkbox heightCheckbox;
        EditorPanelElements.Dropdown modifierDropdown, layerDropdown;
        EditorPanelElements.SliderWithInputField intensitySlider;
        List<string> layerNames = new List<string>();

        public override void Initialize(GameObject canvas) {
            Initialize(canvas, 1);
            var p0 = GetPage(0);
            modifierDropdown = p0.AddDropdown(SM.Get("TE_MODIFIER"), ModifierEntries(false), SetTerrainModifier, 1.5f);
            p0.IncreaseRow();
            //the layer the paint modifier paints (the cores with a heightmap terrain)
            layerDropdown = p0.AddDropdown(SM.Get("TE_LAYER"), new List<string> { SM.Get("TE_LAYER_ERASE") }, SetPaintLayer, 1.5f, SM.Get("TE_LAYER_TOOLTIP"));
            layerDropdown.SetInteractable(false);
            p0.IncreaseRow();
            intensitySlider = p0.AddSliderWithInputField(SM.Get("TE_INTENSITY"), 0, 10, SetTerrainIntensity, 1.5f);
            p0.IncreaseRow();
            p0.AddSliderWithInputField(SM.Get("TE_RANGE"), 0, 30, SetTerrainRange, 1.5f);
            p0.IncreaseRow();
            heightCheckbox = p0.AddCheckbox(SM.Get("TE_LEVEL_TO_HEIGHT"), false, SetTerrainHeightActive, 1.5f);
            heightCheckbox.SetInteractable(false);
            p0.IncreaseRow();
            heightSlider = p0.AddSliderWithInputField(SM.Get("TE_HEIGHT"), -50, 50, SetTerrainHeight, 1.5f);
            heightSlider.SetInteractable(false);
            p0.IncreaseRow();
            p0.AddCheckbox(SM.Get("TE_CONTINUOUS"), true, SetContinuous, 1.5f, SM.Get("TE_CONTINUOUS_TOOLTIP"));
            p0.IncreaseRow();
            p0.AddButton(SM.Get("CLOSE"), Terminate, 1.5f);
        }

        //the entries match Operations.Terrain.BrushMode
        static List<string> ModifierEntries(bool paint) {
            var res = new List<string> { SM.Get("TE_M_NONE"), SM.Get("TE_M_RAISE"), SM.Get("TE_M_LOWER"), SM.Get("TE_M_LEVEL") };
            if (paint) res.Add(SM.Get("TE_M_PAINT"));
            return res;
        }

        int lastTerrainModifier = 0;
        void SetTerrainModifier(int value) {
            lastTerrainModifier = value;
            heightSlider.SetInteractable(value == 3 && terrainHeightActive);
            heightCheckbox.SetInteractable(value == 3);
            layerDropdown.SetInteractable(value == (int)Operations.Terrain.BrushMode.Paint);
            intensitySlider.SetInteractable(value != (int)Operations.Terrain.BrushMode.Paint);
            if (!refreshing) ReloadTerrainModifier();
        }

        int paintLayer = 0;
        void SetPaintLayer(int value) {
            paintLayer = value < layerNames.Count ? value : -1; //the last entry erases the painting
            if (!refreshing) ReloadTerrainModifier();
        }

        bool refreshing = false;

        //the paint modifier and the layers follow the core of the city
        void RefreshLayers() {
            var paint = Operations.Terrain.CanPaint(builder.terrainClick.helper);
            var names = paint ? CoreTerrainSettings.Get().LayerNames() : new List<string>();
            if (names.SequenceEqual(layerNames) && lastTerrainModifier < ModifierEntries(paint).Count) return;
            refreshing = true;
            try {
                layerNames = names;
                var entries = new List<string>(names) { SM.Get("TE_LAYER_ERASE") };
                layerDropdown.SetOptions(entries);
                paintLayer = System.Math.Min(paintLayer, names.Count - 1);
                layerDropdown.SetValue(paintLayer < 0 ? entries.Count - 1 : paintLayer);
                modifierDropdown.SetOptions(ModifierEntries(paint));
                if (lastTerrainModifier >= ModifierEntries(paint).Count) lastTerrainModifier = 0;
                modifierDropdown.SetValue(lastTerrainModifier);
                SetTerrainModifier(lastTerrainModifier);
            } finally {
                refreshing = false;
            }
        }

        float terrainRange;
        void SetTerrainRange(float value) {
            if (value < 0) value = 0; //else it breaks
            terrainRange = value;
            ReloadTerrainModifier();
        }

        float terrainIntensity;
        void SetTerrainIntensity(float value) {
            terrainIntensity = value;
            ReloadTerrainModifier();
        }

        float terrainHeight;
        void SetTerrainHeight(float value) {
            terrainHeight = value;
            ReloadTerrainModifier();
        }

        bool terrainHeightActive;
        void SetTerrainHeightActive(bool value) {
            terrainHeightActive = value;
            heightSlider.SetInteractable(lastTerrainModifier == 3 && terrainHeightActive);
            ReloadTerrainModifier();
        }

        bool singleStep = false;
        void SetContinuous(bool value) {
            singleStep = !value;
            ReloadTerrainModifier();
        }

        public void ReloadTerrainModifier() {
            var modifier = Operations.Terrain.CreateBrush(builder.terrainClick.helper, (Operations.Terrain.BrushMode)lastTerrainModifier,
                terrainRange, terrainIntensity, singleStep, terrainHeightActive ? terrainHeight : (float?)null, paintLayer);
            if (modifier != null) {
                builder.terrainClick.modifier = modifier;
            } else {
                builder.SetSelectObjectMode();
            }
        }

        public override void SetActive(bool active) {
            if (!PrepareActivation(active)) return;
            if (active) RefreshLayers();
            base.SetActive(active);
        }
    }
}