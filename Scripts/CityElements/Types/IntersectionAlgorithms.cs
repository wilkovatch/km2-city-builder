using System;
using System.Collections.Generic;
using System.IO;
using Lua;
using Newtonsoft.Json;
using RuntimeCalculator.Scripting;

namespace CityElements.Types {
    //The intersection generation algorithms of the core (its intersectionAlgorithms.json): Lua functions that size the road
    //ends and generate the whole intersection, chosen by name in the settings of an intersection type ("algorithm").
    //"default" (or no algorithm) is the built-in one (IntersectionGenerator.RebuildMesh).
    public static class IntersectionAlgorithms {
        public const string DefaultName = "default";

        public class Definition {
            public string name;
            public string size; //optional: the base sizes of the road ends (see Intersection.RecalculateSize)
            public string generate; //the geometry (see ScriptedIntersection)
            //false: the size increase of the intersection is not added to the road ends (the algorithm applies it itself,
            //e.g. to the size of its shape)
            public bool addSizeIncrease = true;
            [JsonIgnore] public LuaFunction sizeFunction, generateFunction;
        }

        static Dictionary<string, Definition> definitions;
        public static void Reset() { definitions = null; }

        public static Dictionary<string, Definition> Definitions {
            get {
                if (definitions != null) return definitions;
                var result = new Dictionary<string, Definition>(StringComparer.Ordinal);
                var core = PreferencesManager.Get("core", "");
                var file = Path.Combine(PathHelper.BasePath(), "Files", "cores", core, "intersectionAlgorithms.json");
                if (core != "" && File.Exists(file)) {
                    var host = LuaScriptHost.Get();
                    foreach (var d in JsonConvert.DeserializeObject<Definition[]>(File.ReadAllText(file)) ?? Array.Empty<Definition>()) {
                        if (d == null || string.IsNullOrWhiteSpace(d.name) || d.name == DefaultName || result.ContainsKey(d.name)
                            || string.IsNullOrWhiteSpace(d.generate)) {
                            throw new ArgumentException("Invalid intersection algorithm definition: " + d?.name);
                        }
                        d.generateFunction = host.Resolve(d.generate);
                        if (!string.IsNullOrWhiteSpace(d.size)) d.sizeFunction = host.Resolve(d.size);
                        result.Add(d.name, d);
                    }
                }
                return definitions = result;
            }
        }

        //the algorithm of an intersection type, null for the built-in one (also when the name is unknown, reported)
        public static Definition Get(string name, string typeName) {
            if (string.IsNullOrEmpty(name) || name == DefaultName) return null;
            if (Definitions.TryGetValue(name, out var res)) return res;
            GameEngine.LogError("Intersection type '" + typeName + "': unknown algorithm '" + name + "', using the default one");
            return null;
        }
    }
}
