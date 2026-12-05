using System.Collections.Generic;
using Newtonsoft.Json;

//The terrain layers of a city, for the cores with a heightmap terrain (CoreTerrainSettings): the layers with their
//textures, the default layer and the auto-paint rules. A new city (and one saved before the city had its own layers)
//starts from the core's. The painting by hand refers to the layers by id, so renaming or reordering them changes no
//painting; the elements (stamps, paint patches) name them. The order is the order of the exported layers.
//Changed through Operations.TerrainLayers (undoable), saved in the city file (IO.SavedCity.SavedCity.terrain).
public class TerrainLayerSet {
    public const int MaxLayers = 32; //Terrain3D's texture array
    public const byte None = 255; //no layer (for the painting: what is under it)

    public class Layer {
        public int id; //0-254, stable
        public string name;
        public string texture; //a file of the city folders (e.g. texture/grass.png), null for the colour
        public float textureSize = 4; //meters per repetition of the texture
        public float[] color; //RGB 0-255: the grid tint, or the texture where missing
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> fields; //the values of the core's layer fields (CoreTerrainSettings.layerFields), for its exporters
    }

    //paints a layer where the terrain (as drawn) is within the slope and height ranges, fading in over fadeSlope degrees
    //and fadeHeight meters inside them; the rules are applied in order, the painting by hand goes over them
    public class AutoPaintRule {
        public int layer; //layer id
        public float minSlope = 0, maxSlope = 90; //degrees
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float? minHeight, maxHeight; //meters, null for no limit
        public float fadeSlope = 0, fadeHeight = 0;
        public float strength = 1; //the weight of the layer inside the ranges
    }

    public List<Layer> layers = new List<Layer>();
    public int defaultLayer; //layer id of the samples nothing paints
    public List<AutoPaintRule> autoPaint = new List<AutoPaintRule>();

    //changes at every edit (and new set), for the caches of the conformer
    [JsonIgnore] public int Revision { get; private set; } = ++revisions;
    static int revisions;

    public void Changed() {
        Revision = ++revisions;
        idIndices = null;
    }

    //the city's layers from the core's defaults (ids by position), null if the core has no terrain layers
    public static TerrainLayerSet FromCore(CoreTerrainSettings settings) {
        if (settings == null) return null;
        var res = new TerrainLayerSet();
        for (int i = 0; i < settings.layers.Length && i < MaxLayers; i++) {
            var layer = settings.layers[i];
            res.layers.Add(new Layer {
                id = i, name = layer.name, texture = layer.texture, textureSize = layer.textureSize,
                color = layer.color == null ? null : (float[])layer.color.Clone(),
                fields = settings.LayerFieldDefaults(layer)
            });
        }
        res.defaultLayer = settings.DefaultLayerIndex();
        if (settings.autoPaint != null) {
            foreach (var rule in settings.autoPaint) {
                var id = res.IdOf(rule.layer);
                if (id < 0) {
                    GameEngine.LogWarning("The auto-paint rule of the core names the unknown terrain layer " + rule.layer);
                    continue;
                }
                res.autoPaint.Add(new AutoPaintRule {
                    layer = id, minSlope = rule.minSlope, maxSlope = rule.maxSlope, minHeight = rule.minHeight, maxHeight = rule.maxHeight,
                    fadeSlope = rule.fadeSlope, fadeHeight = rule.fadeHeight, strength = rule.strength
                });
            }
        }
        return res;
    }

    public TerrainLayerSet Clone() {
        var res = JsonConvert.DeserializeObject<TerrainLayerSet>(JsonConvert.SerializeObject(this));
        res.Validate();
        return res;
    }

    //fixes a set read from a file: ids unique and in range, at most MaxLayers, a valid default layer
    public void Validate() {
        layers ??= new List<Layer>();
        autoPaint ??= new List<AutoPaintRule>();
        layers.RemoveAll(l => l == null);
        if (layers.Count > MaxLayers) layers.RemoveRange(MaxLayers, layers.Count - MaxLayers);
        var used = new HashSet<int>();
        foreach (var layer in layers) {
            if (layer.id < 0 || layer.id >= None || used.Contains(layer.id)) layer.id = NextId(used);
            used.Add(layer.id);
            layer.name ??= "layer" + layer.id;
            if (!(layer.textureSize > 0)) layer.textureSize = 4;
        }
        if (IndexOf(defaultLayer) < 0) defaultLayer = layers.Count > 0 ? layers[0].id : 0;
        autoPaint.RemoveAll(r => r == null || IndexOf(r.layer) < 0);
        Changed();
    }

    //gives the layers the core's layer fields they miss (from the core's layer of the same name, else the default)
    public void FillFields(CoreTerrainSettings core) {
        if (core == null || core.layerFields.Length == 0) return;
        foreach (var layer in layers) {
            var defaults = core.LayerFieldDefaults(System.Array.Find(core.layers, l => l.name == layer.name));
            layer.fields ??= new Dictionary<string, string>();
            foreach (var entry in defaults) {
                if (!layer.fields.ContainsKey(entry.Key)) layer.fields[entry.Key] = entry.Value;
            }
        }
    }

    static int NextId(HashSet<int> used) {
        for (int i = 0; i < None; i++) {
            if (!used.Contains(i)) return i;
        }
        return 0;
    }

    //a free id for a new layer
    public int NextId() {
        var used = new HashSet<int>();
        foreach (var layer in layers) used.Add(layer.id);
        return NextId(used);
    }

    // Lookups

    [JsonIgnore] int[] idIndices; //id -> position, -1 if none

    //the position of a layer in the list (its exported index) by id, -1 if none
    public int IndexOf(int id) {
        if (id < 0 || id >= None) return -1;
        if (idIndices == null) {
            idIndices = new int[None];
            System.Array.Fill(idIndices, -1);
            for (int i = 0; i < layers.Count; i++) {
                if (layers[i].id >= 0 && layers[i].id < None) idIndices[layers[i].id] = i;
            }
        }
        return idIndices[id];
    }

    public Layer ById(int id) {
        var index = IndexOf(id);
        return index < 0 ? null : layers[index];
    }

    //the id of a layer by name ("#n": the n-th layer), -1 if none
    public int IdOf(string name) {
        if (name == null) return -1;
        if (name.StartsWith('#') && int.TryParse(name.Substring(1), out var position)) return position >= 0 && position < layers.Count ? layers[position].id : -1;
        foreach (var layer in layers) {
            if (layer.name == name) return layer.id;
        }
        return -1;
    }

    public List<string> Names() {
        var res = new List<string>();
        foreach (var layer in layers) res.Add(layer.name);
        return res;
    }

    public Godot.Color ColorOf(Layer layer) {
        var c = layer.color;
        return c != null && c.Length >= 3 ? new Godot.Color(c[0] / 255f, c[1] / 255f, c[2] / 255f) : new Godot.Color(1, 0, 1);
    }

    // Soft painting: a sample is a base layer, an overlay layer and the weight of the overlay (as Terrain3D's control map)

    public struct Sample : System.IEquatable<Sample> {
        public byte baseLayer, overlay, blend; //layer ids (None: none, or what is under it for the painting by hand), blend 0-255

        public Sample(byte baseLayer, byte overlay, byte blend) {
            this.baseLayer = baseLayer;
            this.overlay = overlay;
            this.blend = blend;
        }

        public static readonly Sample Unpainted = new Sample(None, None, 0);

        public static Sample Solid(int layer) => new Sample((byte)layer, None, 0);

        //the stronger layer (the exported one when a game keeps one layer per sample)
        public byte Dominant => blend >= 128 ? overlay : baseLayer;

        public bool Equals(Sample other) => baseLayer == other.baseLayer && overlay == other.overlay && blend == other.blend;
        public override bool Equals(object obj) => obj is Sample other && Equals(other);
        public override int GetHashCode() => baseLayer | overlay << 8 | blend << 16;

        //paints a layer with a strength (0-1) over the sample: the layer grows towards the strength, and of the layers
        //already there the weaker gives way to it (the samples keep two layers at most)
        public Sample Mix(int layer, float strength) {
            if (strength <= 0) return this;
            var l = (byte)layer;
            if (strength >= 1) return Solid(l);
            float t = blend / 255f;
            if (blend == 0) {
                if (l == baseLayer) return this;
                return Normalized(baseLayer, l, strength);
            }
            if (l == overlay) return Normalized(baseLayer, overlay, t + strength * (1 - t));
            if (l == baseLayer) return Normalized(baseLayer, overlay, t * (1 - strength));
            //three layers: keep the new one and the stronger of the others
            var keepBase = 1 - t >= t;
            var kept = keepBase ? (1 - t) * (1 - strength) : t * (1 - strength);
            return Normalized(keepBase ? baseLayer : overlay, l, strength / (strength + kept));
        }

        static Sample Normalized(byte baseLayer, byte overlay, float weight) {
            var b = (int)System.Math.Round(System.Math.Clamp(weight, 0, 1) * 255);
            if (b <= 0) return Solid(baseLayer);
            if (b >= 255) return Solid(overlay);
            return new Sample(baseLayer, overlay, (byte)b);
        }

        //the painting by hand (None: the layer under it) over the sample under it
        public Sample Over(Sample under) {
            if (baseLayer != None && overlay != None) return blend == 0 ? Solid(baseLayer) : this;
            var res = under;
            if (baseLayer != None) res = res.Mix(baseLayer, 1 - blend / 255f);
            if (overlay != None) res = res.Mix(overlay, blend / 255f);
            return res;
        }
    }

    //the weight (0-1) of an auto-paint rule for a slope (degrees) and a height (meters)
    public static float RuleWeight(AutoPaintRule rule, float slope, float height) {
        //fading in from the limits that are set (not from 0 and 90 degrees, or a missing height)
        float Range(float v, float? min, float? max, float fade) {
            if ((min.HasValue && v < min.Value) || (max.HasValue && v > max.Value)) return 0;
            if (fade <= 0) return 1;
            var d = float.MaxValue;
            if (min.HasValue) d = v - min.Value;
            if (max.HasValue) d = System.Math.Min(d, max.Value - v);
            return System.Math.Min(1, d / fade);
        }
        var w = Range(slope, rule.minSlope > 0 ? rule.minSlope : null, rule.maxSlope < 90 ? rule.maxSlope : null, rule.fadeSlope);
        if (w <= 0) return 0;
        w *= Range(height, rule.minHeight, rule.maxHeight, rule.fadeHeight);
        return w * System.Math.Clamp(rule.strength, 0, 1);
    }
}
