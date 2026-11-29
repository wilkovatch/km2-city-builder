using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using GO = GameEngine.GameObject;
using SVector3 = States.SerializableVector3;
using ElementKind = History.ElementKind;
using Snapshot = History.ElementSnapshot;

namespace Operations {
    //A group of elements with the links between them, placed again as new elements (Edit->Copy and Paste, the prefab.*
    //commands of the API). The elements are in the format of the city files (the element arrays of IO.SavedCity), and
    //reference each other by their index in those arrays, as in a city file.
    public class Prefab {
        //the arrays of IO.SavedCity.SavedCity, in the order the elements are created when the prefab is placed
        public static readonly (string key, ElementKind kind)[] Arrays = {
            ("meshes", ElementKind.Mesh), ("roads", ElementKind.Road), ("intersections", ElementKind.Intersection),
            ("terrainPoints", ElementKind.TerrainPoint), ("terrainPatches", ElementKind.TerrainPatch), ("buildingLines", ElementKind.BuildingLine),
            ("polygonalBuildings", ElementKind.PolygonalBuilding), ("customElements", ElementKind.CustomElement)
        };

        public string core;
        public int coreFeatureVersion;
        public JObject city = new JObject();
        public Vector3 pivot; //the point placed where the prefab goes: the center of its bounds, on the ground
        public Vector3 size; //of its bounds
        public List<List<Vector3>> outlines = new List<List<Vector3>>(); //the shapes of its footprint, around the pivot
        public int cutLinks; //the links to elements left out when it was captured (removed from it)

        public JArray Array(string key) {
            return city[key] as JArray ?? new JArray();
        }

        //the elements, without the terrain points
        public int ElementCount {
            get {
                var res = 0;
                foreach (var (key, kind) in Arrays) {
                    if (kind != ElementKind.TerrainPoint) res += Array(key).Count;
                }
                return res;
            }
        }

        static JToken Vector(Vector3 v) {
            return JToken.FromObject(new SVector3(v));
        }

        static Vector3 Vector(JToken token) {
            return token == null ? Vector3.Zero : token.ToObject<SVector3>().GetVector();
        }

        public JObject ToJson() {
            var outlinesJson = new JArray();
            foreach (var outline in outlines) {
                var line = new JArray();
                foreach (var p in outline) line.Add(Vector(p));
                outlinesJson.Add(line);
            }
            return new JObject {
                ["core"] = core, ["coreFeatureVersion"] = coreFeatureVersion, ["pivot"] = Vector(pivot), ["size"] = Vector(size),
                ["cutLinks"] = cutLinks, ["outlines"] = outlinesJson, ["city"] = city.DeepClone()
            };
        }

        public static Prefab FromJson(JObject json) {
            var res = new Prefab {
                core = json.Value<string>("core"),
                coreFeatureVersion = json.Value<int?>("coreFeatureVersion") ?? 0,
                pivot = Vector(json["pivot"]),
                size = Vector(json["size"]),
                cutLinks = json.Value<int?>("cutLinks") ?? 0,
                city = json["city"] as JObject ?? new JObject()
            };
            if (json["outlines"] is JArray outlinesJson) {
                foreach (var line in outlinesJson) {
                    if (!(line is JArray points)) continue;
                    var outline = new List<Vector3>();
                    foreach (var p in points) outline.Add(Vector(p));
                    res.outlines.Add(outline);
                }
            }
            return res;
        }
    }

    //Captures and places prefabs. What is captured with the elements given:
    //- the contents of the custom elements, and the ghost each one replaces;
    //- the intersections at the ends of the roads whose roads are all in the prefab;
    //- the terrain points of the elements.
    //An intersection without roads in the prefab is left out. The links to the elements left out are cut: a road end on
    //an intersection becomes free, a point on an anchor, a segment or another point becomes free (where it is), and a
    //reference, or the container of a custom element, becomes empty.
    //Placing a prefab creates its elements as undo recreates them (History.ElementSnapshot), then moves and rotates them
    //from the pivot of the prefab to the position with Operations.GroupTransform.
    public static class Prefabs {
        static JObject ToJson(object captured) {
            return JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(captured, Newtonsoft.Json.Formatting.None));
        }

        static bool IsAlive(object element) {
            return element != null && Snapshot.IsAlive(element);
        }

        public static Prefab Capture(ElementManager manager, IEnumerable<object> elements) {
            var meshes = new List<MeshInstance>();
            var roads = new List<Road>();
            var intersections = new List<Intersection>();
            var patches = new List<TerrainPatch>();
            var lines = new List<BuildingLine>();
            var polygonals = new List<PolygonalBuilding>();
            var customs = new List<CustomElement>();
            var added = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var sources = new HashSet<object>(ReferenceEqualityComparer.Instance);

            void Add(object element) {
                if (!IsAlive(element) || !added.Add(element)) return;
                switch (element) {
                    case MeshInstance m: meshes.Add(m); break;
                    case Road r: roads.Add(r); break;
                    case Intersection i: intersections.Add(i); break;
                    case TerrainPatch p: patches.Add(p); break;
                    case BuildingLine l: lines.Add(l); break;
                    case PolygonalBuilding b: polygonals.Add(b); break;
                    case CustomElement c:
                        customs.Add(c);
                        foreach (var child in CustomElements.WithContents(manager, c)) Add(child);
                        if (IsAlive(c.source)) {
                            sources.Add(c.source);
                            Add(c.source);
                        }
                        break;
                    default: added.Remove(element); break;
                }
            }
            foreach (var element in elements) {
                if (GroupTransform.Accepts(element)) Add(element);
            }
            //the intersections whose roads are all in the prefab come with them
            foreach (var road in roads.ToArray()) {
                foreach (var end in new[] { road.startIntersection, road.endIntersection }) {
                    if (end == null || added.Contains(end) || !IsAlive(end)) continue;
                    if (end.roads.TrueForAll(r => added.Contains(r) || !IsAlive(r))) Add(end);
                }
            }
            intersections.RemoveAll(i => !sources.Contains(i) && !i.roads.Exists(r => added.Contains(r)));

            var prefab = new Prefab {
                core = PreferencesManager.Get("core", ""),
                coreFeatureVersion = PreferencesManager.Get("coreFeatureVersion", 0)
            };
            //the index of each element in its array
            var index = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            void Index<T>(List<T> list) {
                for (int i = 0; i < list.Count; i++) index[list[i]] = i;
            }
            Index(meshes); Index(roads); Index(intersections); Index(patches); Index(lines); Index(polygonals); Index(customs);
            int IndexOf(object element) {
                if (element == null) return -1;
                if (index.TryGetValue(element, out var i)) return i;
                prefab.cutLinks++;
                return -1;
            }
            int RoadOfIntersection(Road road) {
                return index.TryGetValue(road, out var i) ? i : -1; //counted from the road end
            }

            //the terrain points of the elements; the ones a point depends on come first, as in the city files
            var owned = new HashSet<TerrainPoint>();
            foreach (var p in patches) {
                owned.UnionWith(p.GetPerimeterPointsComponents());
                owned.UnionWith(p.GetInternalPointsComponents());
            }
            foreach (var l in lines) owned.UnionWith(l.GetPointsComponents());
            foreach (var b in polygonals) owned.UnionWith(b.GetPointsComponents());
            foreach (var c in customs) owned.UnionWith(c.GetAllPoints());
            owned.RemoveWhere(p => p == null || p.IsDeleted() || !p.anchorable);
            var pointIndex = new Dictionary<TerrainPoint, int>();
            var inProgress = new HashSet<TerrainPoint>();
            var points = new JArray();
            int PointId(TerrainPoint p) {
                if (p == null) return -1;
                if (pointIndex.TryGetValue(p, out var i)) return i;
                if (!owned.Contains(p)) {
                    prefab.cutLinks++;
                    return -1;
                }
                if (!inProgress.Add(p)) return -1;
                var captured = Snapshot.CaptureTerrainPoint(p, IndexOf, IndexOf, PointId);
                inProgress.Remove(p);
                captured.id = points.Count;
                pointIndex[p] = captured.id;
                points.Add(ToJson(captured));
                return captured.id;
            }
            int Reference(string kind, int id) {
                return id < 0 ? -1 : IndexOf(History.ElementRegistry.Get(id));
            }

            JArray Captured<T>(List<T> list, System.Func<T, int, object> capture) {
                var res = new JArray();
                for (int i = 0; i < list.Count; i++) res.Add(ToJson(capture(list[i], i)));
                return res;
            }
            var city = prefab.city;
            city["meshes"] = Captured(meshes, (m, i) => Snapshot.CaptureMesh(m, i));
            city["roads"] = Captured(roads, (r, i) => Snapshot.CaptureRoad(r, i, IndexOf));
            city["intersections"] = Captured(intersections, (x, i) => Snapshot.CaptureIntersection(x, i, RoadOfIntersection));
            city["terrainPatches"] = Captured(patches, (p, i) => Snapshot.CaptureTerrainPatch(p, i, PointId));
            city["buildingLines"] = Captured(lines, (l, i) => Snapshot.CaptureBuildingLine(l, i, PointId));
            city["polygonalBuildings"] = Captured(polygonals, (b, i) => Snapshot.CapturePolygonalBuilding(b, i, PointId));
            city["customElements"] = Captured(customs, (c, i) => Snapshot.CaptureCustomElement(c, i, PointId, IndexOf, Reference));
            city["terrainPoints"] = points;

            // Bounds and footprint
            var positions = new List<Vector3>();
            var outlines = new List<List<Vector3>>();
            List<Vector3> Outline(IEnumerable<TerrainPoint> outlinePoints, bool closed) {
                var res = new List<Vector3>();
                foreach (var p in outlinePoints) if (p != null && !p.IsDeleted()) res.Add(p.GetPoint());
                if (closed && res.Count > 2) res.Add(res[0]);
                return res;
            }
            foreach (var m in meshes) positions.Add(GO.GetPosition(m));
            foreach (var r in roads) {
                var line = new List<Vector3>();
                foreach (var p in r.points) line.Add(GO.GetPosition(p));
                positions.AddRange(line);
                positions.AddRange(r.curvePoints);
                if (!r.ghost) outlines.Add(r.curvePoints.Count >= 2 ? new List<Vector3>(r.curvePoints) : line);
            }
            foreach (var i in intersections) positions.Add(GO.GetPosition(i.point));
            foreach (var p in owned) positions.Add(p.GetPoint());
            foreach (var c in customs) {
                foreach (var p in c.GetAllPoints()) if (p != null && !p.IsDeleted()) positions.Add(p.GetPoint());
            }
            foreach (var p in patches) outlines.Add(Outline(p.GetPerimeterPointsComponents(), true));
            foreach (var l in lines) outlines.Add(Outline(l.GetPointsComponents(), false));
            foreach (var b in polygonals) outlines.Add(Outline(b.GetPointsComponents(), true));
            if (positions.Count > 0) {
                var min = positions[0];
                var max = min;
                foreach (var p in positions) {
                    min = min.Min(p);
                    max = max.Max(p);
                }
                var center = (min + max) * 0.5f;
                var y = GameEngine.Raycast.TryProjectPoint(new Vector3(center.X, max.Y, center.Z), out var ground) ? ground.Y : min.Y;
                prefab.pivot = new Vector3(center.X, y, center.Z);
                prefab.size = max - min;
            }
            foreach (var outline in outlines) {
                if (outline.Count < 2) continue;
                prefab.outlines.Add(outline.ConvertAll(p => p - prefab.pivot));
            }
            return prefab;
        }

        public enum PlaceError { None, Empty, OtherCore, NewerCore, OlderCore }

        //why the prefab can't be placed in the loaded city (the prefabs of an older version of the core need a migration)
        public static PlaceError GetPlaceError(Prefab prefab) {
            if (prefab == null || prefab.ElementCount == 0) return PlaceError.Empty;
            if (prefab.core != PreferencesManager.Get("core", "")) return PlaceError.OtherCore;
            var version = PreferencesManager.Get("coreFeatureVersion", 0);
            if (prefab.coreFeatureVersion > version) return PlaceError.NewerCore;
            if (prefab.coreFeatureVersion < version) return PlaceError.OlderCore;
            return PlaceError.None;
        }

        //the containers of the kinds of elements, where their names are numbered
        static Node3D ContainerOf(ElementManager manager, ElementKind kind) {
            switch (kind) {
                case ElementKind.Mesh: return manager.GetMeshContainer();
                case ElementKind.Road: case ElementKind.Intersection: return manager.GetRoadContainer();
                case ElementKind.TerrainPatch: return manager.GetTerrainContainer();
                case ElementKind.BuildingLine: case ElementKind.PolygonalBuilding: return manager.GetBuildingContainer();
                case ElementKind.CustomElement: return manager.GetCustomElementContainer();
                default: return null;
            }
        }

        static readonly System.Text.RegularExpressions.Regex NumberedName = new System.Text.RegularExpressions.Regex(@"^(.*\S) (\d+)$");

        //places the prefab with its pivot at the position, rotated by the yaw (degrees around the vertical axis, positive to
        //the right); the caller records the undo step. Returns the elements created (without the terrain points)
        public static List<object> Place(ElementManager manager, Prefab prefab, Vector3 position, float yaw) {
            var created = new Dictionary<ElementKind, List<object>>();
            var jsons = new Dictionary<ElementKind, List<string>>();
            object Resolve(ElementKind kind, int id) {
                return id >= 0 && created.TryGetValue(kind, out var list) && id < list.Count ? list[id] : null;
            }

            //the numbered names ("Road 3") continue the numbers of the city, the others are kept
            var numbers = new Dictionary<(Node3D, string), int>();
            string Rename(ElementKind kind, string name) {
                var container = ContainerOf(manager, kind);
                var match = name == null || container == null ? null : NumberedName.Match(name);
                if (match == null || !match.Success) return name;
                var baseName = match.Groups[1].Value + " ";
                if (!numbers.TryGetValue((container, baseName), out var number)) number = Actions.Helpers.GetLatestObjectNumber(container, baseName);
                numbers[(container, baseName)] = number + 1;
                return baseName + number;
            }

            void Create(params ElementKind[] kinds) {
                foreach (var (key, kind) in Prefab.Arrays) {
                    if (System.Array.IndexOf(kinds, kind) < 0) continue;
                    var list = new List<object>();
                    var texts = new List<string>();
                    foreach (var token in prefab.Array(key)) {
                        var element = (JObject)token.DeepClone();
                        if (element["name"] != null) element["name"] = Rename(kind, element.Value<string>("name"));
                        var json = element.ToString(Newtonsoft.Json.Formatting.None);
                        object res = null;
                        try {
                            res = Snapshot.CreateSkeleton(kind, -1, json, manager);
                        } catch (System.Exception e) {
                            GameEngine.LogError("Prefab: could not create a " + kind + ": " + e.Message);
                        }
                        list.Add(res);
                        texts.Add(json);
                    }
                    created[kind] = list;
                    jsons[kind] = texts;
                }
            }

            void Fill(params ElementKind[] kinds) {
                foreach (var kind in kinds) {
                    if (!created.TryGetValue(kind, out var list)) continue;
                    for (int i = 0; i < list.Count; i++) {
                        if (list[i] == null) continue;
                        var json = jsons[kind][i];
                        if (kind == ElementKind.CustomElement) json = MapReferences(json, Resolve);
                        try {
                            Snapshot.Apply(list[i], kind, json, manager, Resolve);
                        } catch (System.Exception e) {
                            GameEngine.LogError("Prefab: could not create a " + kind + ": " + e.Message);
                        }
                    }
                }
            }

            //same order as undo: the terrain points need the anchors generated with the roads
            Create(ElementKind.Mesh, ElementKind.Road, ElementKind.Intersection);
            Fill(ElementKind.Mesh, ElementKind.Road, ElementKind.Intersection);
            manager.worldChanged = true;
            manager.ProcessUpdate();
            Create(ElementKind.TerrainPoint);
            Fill(ElementKind.TerrainPoint);
            var rest = new[] { ElementKind.TerrainPatch, ElementKind.BuildingLine, ElementKind.PolygonalBuilding, ElementKind.CustomElement };
            Create(rest);
            Fill(rest);

            var res = new List<object>();
            foreach (var (_, kind) in Prefab.Arrays) {
                if (kind == ElementKind.TerrainPoint || !created.TryGetValue(kind, out var list)) continue;
                foreach (var element in list) if (IsAlive(element)) res.Add(element);
            }
            var session = GroupTransform.Begin(manager, res, prefab.pivot, true, true);
            GroupTransform.Apply(session, position - prefab.pivot, GroupTransform.Yaw(yaw), Vector3.One);
            manager.FlagAsChanged(true);
            return res;
        }

        //the references of a custom element of a prefab (indices in its arrays) as registry ids of the elements created
        static string MapReferences(string json, Snapshot.Resolver resolve) {
            var element = Newtonsoft.Json.JsonConvert.DeserializeObject<IO.SavedCity.CustomElement>(json);
            var mapped = Snapshot.MapReferences(element.state, (kind, id) => {
                var k = Snapshot.KindOfReference(kind);
                var target = k.HasValue ? resolve(k.Value, id) : null;
                return target == null ? -1 : History.ElementRegistry.GetId(target);
            });
            if (mapped == element.state) return json;
            element.state = mapped;
            return Newtonsoft.Json.JsonConvert.SerializeObject(element, Newtonsoft.Json.Formatting.None);
        }

        //copies of the elements, moved by the offset and rotated around their pivot (Edit->Duplicate, elements.duplicate)
        public static List<object> Duplicate(ElementManager manager, IEnumerable<object> elements, Vector3 offset, float yaw) {
            var prefab = Capture(manager, elements);
            if (prefab.ElementCount == 0) return new List<object>();
            return Place(manager, prefab, prefab.pivot + offset, yaw);
        }
    }
}
