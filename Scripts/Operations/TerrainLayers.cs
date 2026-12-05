using System.Collections.Generic;

namespace Operations {
    //Editing of the terrain layers of the city (TerrainLayerSet): each change replaces the set as one undoable change,
    //and the terrain is painted again at the next update. Invalid values throw System.ArgumentException.
    public static class TerrainLayers {
        static TerrainLayerSet Current(ElementManager manager) {
            return manager.TerrainLayers ?? throw new System.ArgumentException("the core of the city has no heightmap terrain");
        }

        //applies a change to a copy of the set and records it
        static void Change(ElementManager manager, System.Action<TerrainLayerSet> change) {
            var before = Current(manager);
            var after = before.Clone();
            change(after);
            after.Validate();
            History.UndoManager.RecordTerrainLayers(before, after);
            manager.SetTerrainLayers(after);
        }

        //the absolute path of the texture of a layer: from the city folders, else from the core's common template files (a
        //city made before the core had it); null if missing
        public static string FindTexture(string texture) {
            if (string.IsNullOrEmpty(texture)) return null;
            var path = PathHelper.FindInFolders(texture);
            if (path == null || !System.IO.File.Exists(path)) path = PathHelper.FilesPath() + "templates/_common/" + texture;
            return System.IO.File.Exists(path) ? System.IO.Path.GetFullPath(path) : null;
        }

        static void CheckName(TerrainLayerSet set, string name, int exceptId) {
            if (string.IsNullOrWhiteSpace(name)) throw new System.ArgumentException("the name of a layer can't be empty");
            if (name.StartsWith('#')) throw new System.ArgumentException("the name of a layer can't start with #");
            foreach (var layer in set.layers) {
                if (layer.id != exceptId && layer.name == name) throw new System.ArgumentException("there is already a layer named " + name);
            }
        }

        //the values of a layer: null leaves the value as it is
        public class LayerValues {
            public string name;
            public string texture; //"" for none (the colour)
            public float? textureSize;
            public float[] color;
            public Dictionary<string, string> fields; //merged into the layer's
        }

        static void Apply(TerrainLayerSet set, TerrainLayerSet.Layer layer, LayerValues values) {
            if (values == null) return;
            if (values.name != null) {
                CheckName(set, values.name, layer.id);
                layer.name = values.name;
            }
            if (values.texture != null) layer.texture = values.texture == "" ? null : values.texture;
            if (values.textureSize.HasValue) {
                if (!(values.textureSize.Value > 0) || !float.IsFinite(values.textureSize.Value)) throw new System.ArgumentException("textureSize must be positive");
                layer.textureSize = values.textureSize.Value;
            }
            if (values.color != null) {
                if (values.color.Length != 3) throw new System.ArgumentException("color must be [r, g, b] (0-255)");
                layer.color = new float[] { System.Math.Clamp(values.color[0], 0, 255), System.Math.Clamp(values.color[1], 0, 255), System.Math.Clamp(values.color[2], 0, 255) };
            }
            if (values.fields != null) {
                layer.fields ??= new Dictionary<string, string>();
                var core = CoreTerrainSettings.Get();
                foreach (var entry in values.fields) {
                    var field = core == null ? null : System.Array.Find(core.layerFields, f => f.name == entry.Key);
                    if (field == null) throw new System.ArgumentException("the core has no layer field " + entry.Key);
                    if (field.type == "enum" && field.values != null && System.Array.IndexOf(field.values, entry.Value) < 0) {
                        throw new System.ArgumentException("the layer field " + entry.Key + " must be one of " + string.Join(", ", field.values));
                    }
                    layer.fields[entry.Key] = entry.Value ?? "";
                }
            }
        }

        //adds a layer at a position (-1: the end), returns its id
        public static int Add(ElementManager manager, LayerValues values, int position = -1) {
            var set = Current(manager);
            if (set.layers.Count >= TerrainLayerSet.MaxLayers) throw new System.ArgumentException("a city can have " + TerrainLayerSet.MaxLayers + " terrain layers at most");
            if (values?.name == null) throw new System.ArgumentException("a new layer needs a name");
            var id = set.NextId();
            Change(manager, s => {
                var layer = new TerrainLayerSet.Layer {
                    id = id, name = values.name, textureSize = 4, color = new float[] { 128, 128, 128 },
                    fields = CoreTerrainSettings.Get()?.LayerFieldDefaults(null)
                };
                Apply(s, layer, values);
                if (position < 0 || position > s.layers.Count) position = s.layers.Count;
                s.layers.Insert(position, layer);
            });
            return id;
        }

        public static void Update(ElementManager manager, int id, LayerValues values) {
            Change(manager, s => Apply(s, Require(s, id), values));
        }

        //removes a layer: its painting by hand shows what is under it, its auto-paint rules go, the elements naming it
        //paint nothing
        public static void Remove(ElementManager manager, int id) {
            Change(manager, s => {
                var layer = Require(s, id);
                if (s.layers.Count == 1) throw new System.ArgumentException("the city needs a terrain layer at least");
                s.layers.Remove(layer);
                if (s.defaultLayer == id) s.defaultLayer = s.layers[0].id;
                s.autoPaint.RemoveAll(r => r.layer == id);
            });
        }

        //moves a layer to a position of the list (the order of the export and of the textures)
        public static void Move(ElementManager manager, int id, int position) {
            Change(manager, s => {
                var layer = Require(s, id);
                if (position < 0 || position >= s.layers.Count) throw new System.ArgumentException("position must be 0-" + (s.layers.Count - 1));
                s.layers.Remove(layer);
                s.layers.Insert(position, layer);
            });
        }

        public static void SetDefault(ElementManager manager, int id) {
            Change(manager, s => {
                Require(s, id);
                s.defaultLayer = id;
            });
        }

        public static void SetAutoPaint(ElementManager manager, List<TerrainLayerSet.AutoPaintRule> rules) {
            Change(manager, s => {
                foreach (var rule in rules) {
                    Require(s, rule.layer);
                    if (rule.minSlope > rule.maxSlope) throw new System.ArgumentException("minSlope is over maxSlope");
                    if (rule.minHeight.HasValue && rule.maxHeight.HasValue && rule.minHeight > rule.maxHeight) throw new System.ArgumentException("minHeight is over maxHeight");
                    if (rule.fadeSlope < 0 || rule.fadeHeight < 0) throw new System.ArgumentException("the fades can't be negative");
                }
                s.autoPaint = new List<TerrainLayerSet.AutoPaintRule>(rules);
            });
        }

        //the core's default layers and rules again (the painting by hand stays, by id)
        public static void ResetToCore(ElementManager manager) {
            var before = Current(manager);
            var after = TerrainLayerSet.FromCore(CoreTerrainSettings.Get());
            History.UndoManager.RecordTerrainLayers(before, after);
            manager.SetTerrainLayers(after);
        }

        static TerrainLayerSet.Layer Require(TerrainLayerSet set, int id) {
            return set.ById(id) ?? throw new System.ArgumentException("the city has no terrain layer " + id);
        }
    }
}
