using System.Collections.Generic;
using System.IO;

//The "terrain" object of the core's settings.json: whether the heightmap is the real ground of the city (conformed to the
//elements, see TerrainConformer, and exported), and its painted layers. Cores without it keep the heightmap as a
//reference surface only.
public class CoreTerrainSettings {
    public class Layer {
        public string name;
        public float[] color; //RGB 0-255, the colour of the layer in the editor (the grid tint, or the texture if missing)
        public string texture; //the texture of the layer with the textured display (a file of the city folders, e.g. texture/grass.png)
        public float textureSize = 4; //the size in meters of one repetition of the texture
    }

    public bool conform = true; //the elements whose types have a terrainStamp shape the terrain
    public bool export = true; //the heightmap, holes and layers are exported (see IO.ExportedCity.Terrain)
    public Layer[] layers = new Layer[0];
    public string defaultLayer; //the layer of the samples nothing paints (the first one if not set)
    public string display = "grid"; //how the editor draws the terrain: grid (the reference grid, tinted by the layers) or textures

    //the terrain is drawn with the textures of its layers instead of the grid
    public bool Textured => display == "textures" && layers.Length > 0;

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
        if (cached != null) cached.layers ??= new Layer[0];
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

    public List<string> LayerNames() {
        var res = new List<string>();
        foreach (var layer in layers) res.Add(layer.name);
        return res;
    }
}
