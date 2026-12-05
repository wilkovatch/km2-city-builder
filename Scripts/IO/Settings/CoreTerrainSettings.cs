using System.Collections.Generic;
using System.IO;

//The "terrain" object of the core's settings.json: whether the heightmap is the real ground of the city (conformed to the
//elements, see TerrainConformer, and exported), and the default layers of a new city (each city then has its own,
//TerrainLayerSet). Cores without it keep the heightmap as a reference surface only.
public class CoreTerrainSettings {
    public class Layer {
        public string name;
        public float[] color; //RGB 0-255, the colour of the layer in the editor (the grid tint, or the texture if missing)
        public string texture; //the texture of the layer with the textured display (a file of the city folders, e.g. texture/grass.png)
        public float textureSize = 4; //the size in meters of one repetition of the texture
        public Dictionary<string, string> fields; //values of the layerFields (their default if missing)
    }

    //a value of every layer for the core's exporters (e.g. the physics surface), edited with the layers
    public class LayerField {
        public string name;
        public string label; //a string key of the core
        public string tooltip; //a string key of the core, optional
        public string type = "string"; //string or enum
        public string[] values; //the values of an enum
        public string[] valueLabels; //string keys of the values (the values themselves if missing)
        [Newtonsoft.Json.JsonProperty("default")]
        public string defaultValue;
    }

    //the auto-paint rules of a new city (see TerrainLayerSet.AutoPaintRule), the layer by name
    public class AutoPaintRule {
        public string layer;
        public float minSlope = 0, maxSlope = 90;
        public float? minHeight, maxHeight;
        public float fadeSlope = 0, fadeHeight = 0;
        public float strength = 1;
    }

    public bool conform = true; //the elements whose types have a terrainStamp shape the terrain
    public bool export = true; //the heightmap, holes and layers are exported (see IO.ExportedCity.Terrain)
    public Layer[] layers = new Layer[0];
    public string defaultLayer; //the layer of the samples nothing paints (the first one if not set)
    public LayerField[] layerFields = new LayerField[0];
    public AutoPaintRule[] autoPaint;
    public string display = "grid"; //how the editor draws the terrain: grid (the reference grid, tinted by the layers) or textures

    //the terrain is painted with layers
    public bool HasLayers => layers.Length > 0;

    //the terrain is drawn with the textures of its layers instead of the grid
    public bool Textured => display == "textures";

    static CoreTerrainSettings cached;
    static string cachedPath;
    static System.DateTime cachedTime;

    //null if the core has no terrain settings (or no city is loaded)
    public static CoreTerrainSettings Get() {
        if (PreferencesManager.Get("core", "") == "") return null;
        var path = PathHelper.FilesPath() + "settings.json";
        var time = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        if (path == cachedPath && time == cachedTime) return cached;
        cachedPath = path;
        cachedTime = time;
        cached = null;
        try {
            if (File.Exists(path)) {
                var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
                cached = json["terrain"]?.ToObject<CoreTerrainSettings>();
            }
        } catch (System.Exception e) {
            GameEngine.LogWarning("Invalid terrain settings in " + path + ": " + e.Message);
        }
        if (cached != null) {
            cached.layers ??= new Layer[0];
            cached.layerFields ??= new LayerField[0];
        }
        return cached;
    }

    //the index of a layer by name, -1 if the core has no such layer
    public int LayerIndex(string name) {
        if (name == null) return -1;
        for (int i = 0; i < layers.Length; i++) {
            if (layers[i].name == name) return i;
        }
        return -1;
    }

    public int DefaultLayerIndex() {
        return System.Math.Max(0, LayerIndex(defaultLayer));
    }

    //the values of the layer fields of a core layer (null if the core has none)
    public Dictionary<string, string> LayerFieldDefaults(Layer layer) {
        if (layerFields.Length == 0) return null;
        var res = new Dictionary<string, string>();
        foreach (var field in layerFields) {
            if (field?.name == null) continue;
            string value = null;
            if (layer?.fields != null) layer.fields.TryGetValue(field.name, out value);
            res[field.name] = value ?? field.defaultValue ?? (field.values != null && field.values.Length > 0 ? field.values[0] : "");
        }
        return res;
    }
}
