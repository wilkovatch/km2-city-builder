using System.Collections.Generic;
using Godot;
using Lua;
using GO = GameEngine.GameObject;
using RC = RuntimeCalculator;
using CES = CustomElements.CustomElementScripting;

//The intersections whose type has a generation algorithm of the core (see CityElements.Types.IntersectionAlgorithms):
//the Lua function makes the whole geometry (meshes, anchor lines, sidewalks and the data for the exporters) from the
//road ends computed here as for the built-in algorithm
public partial class IntersectionGenerator {
    public object algorithmExport; //the "export" table of the last scripted rebuild (null with the built-in algorithm)
    List<Vector3> roadDirs = new List<Vector3>(); //of the mouths of the roads, toward the point (normalized and horizontal)
    static readonly HashSet<string> reportedThroughRoads = new HashSet<string>();

    //false if the script failed (the intersection is then built empty, see RebuildEmpty)
    public bool RebuildScripted(bool hasRoadsThrough) {
        Clear();
        algorithmExport = null;
        curType = GetIntersectionType();
        var algorithm = curType.algorithm;
        var typeName = parentIntersection.state.Str("type", "");
        if (hasRoadsThrough && reportedThroughRoads.Add(typeName)) {
            GameEngine.LogWarning("Intersection type '" + typeName + "' (algorithm '" + algorithm.name + "') doesn't support roads through the intersection: ignored");
        }
        CalculateVerticesAndCenters();
        var pointCenter = GO.GetPosition(parentIntersection.point);
        var roads = parentIntersection.roads;
        sortOrder = GeometryHelper.SortClockwise(sortCenters, pointCenter);
        geometrySortOrder = sortOrder.FindAll(i => !roads[i].IsGeometryless());

        var host = RC.Scripting.LuaScriptHost.Get();
        var name = GO.GetName(parentIntersection.geo);
        var definition = name + " (algorithm " + algorithm.name + ")";
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int[]>();
        var materials = new List<Material>();
        var colliderVertices = new List<Vector3>();
        var colliderIndices = new List<int>();
        try {
            curType.FillInitialVariables(curType.variableContainer, parentIntersection.state, parentIntersection.instanceState);
            var errors = host.ErrorCount;
            var result = host.Call(algorithm.generateFunction, RC.Scripting.LuaVariableView.Get(curType.variableContainer),
                CreateScriptContext(pointCenter), definition);
            if (host.ErrorCount != errors || !result.TryRead<LuaTable>(out var table)) {
                RebuildEmpty();
                return false;
            }
            var meshes = CES.ReadGeometry(result).meshes;
            //the part of each mesh (its entry in partsInfo), as ReadGeometry skips the entries that aren't tables
            var parts = new List<string>();
            if (table["meshes"].TryRead<LuaTable>(out var meshTables)) {
                for (int i = 1; i <= meshTables.ArrayLength; i++) {
                    if (!meshTables[i].TryRead<LuaTable>(out var meshTable)) continue;
                    parts.Add(meshTable["part"].TryRead<string>(out var partName) && !string.IsNullOrEmpty(partName) ? partName : "terrain");
                }
            }
            for (int i = 0; i < meshes.Count; i++) {
                var mesh = meshes[i];
                if (mesh.placeholder || mesh.triangles.Count == 0) continue;
                var colliderOffset = colliderVertices.Count;
                colliderVertices.AddRange(mesh.vertices);
                foreach (var index in mesh.triangles) colliderIndices.Add(index + colliderOffset);
                if (mesh.pickOnly) continue;
                var offset = vertices.Count;
                vertices.AddRange(mesh.vertices);
                uvs.AddRange(mesh.uvs);
                indices.Add(mesh.triangles.ConvertAll(index => index + offset).ToArray());
                materials.Add(MeshMaterial(mesh));
                partsInfo.Add(parts[i]);
            }
            ReadAnchors(table["anchors"]);
            ReadSidewalks(table["sidewalks"]);
            algorithmExport = ElementExtras.ToPlain(table["export"]);
        } catch (System.Exception e) {
            host.ReportError(definition, e.Message);
            RebuildEmpty();
            return false;
        }
        if (colliderIndices.Count == 0) {
            //nothing made (e.g. too few roads for the algorithm): only the road ends and a collider to pick it
            RebuildEmpty();
            return true;
        }
        AddRoadEndLines();
        var mats = materials.ToArray();
        GameEngine.Mesh.AssignMaterials(mr, mats);
        GameEngine.Mesh.AssignData(m, mats, indices, vertices, uvs, name);
        GameEngine.Mesh.RefreshCollider(mc, colliderVertices, colliderIndices);
        return true;
    }

    //the material of a mesh: its solid colour, or its texture: a texture parameter of the intersection, otherwise a
    //texture name (e.g. the texture of a crosswalk given in the context)
    Material MeshMaterial(CustomElements.GeometryMesh mesh) {
        if (mesh.color.HasValue) return MaterialManager.GetHandleMaterial(mesh.color.Value);
        var state = parentIntersection.state;
        var texture = mesh.texture == null ? "" : state.properties.ContainsKey(mesh.texture) ? state.Str(mesh.texture) : mesh.texture;
        return MaterialManager.GetMaterial(string.IsNullOrEmpty(texture) ? "_TRANSPARENT_" : texture, false, mesh.fileWrap);
    }

    // Context

    //whether the intersection is at the start of the road of the given index (a road with both ends here is listed twice:
    //its start first, then its end)
    bool IsAtStart(int index) {
        var roads = parentIntersection.roads;
        var road = roads[index];
        if (road.startIntersection != parentIntersection) return false;
        if (road.endIntersection != parentIntersection) return true;
        return roads.IndexOf(road) == index;
    }

    LuaTable CreateScriptContext(Vector3 pointCenter) {
        var intersection = parentIntersection;
        var roads = intersection.roads;
        var ctx = new LuaTable();
        ctx["typeName"] = intersection.state.Str("type", "");
        ctx["name"] = GO.GetName(intersection.geo);
        ctx["parameters"] = PropPlacerGeometry.StateTable(intersection.state);
        ctx["instanceParameters"] = PropPlacerGeometry.StateTable(intersection.instanceState);
        ctx["center"] = RC.Scripting.LuaVectors.ToLua(pointCenter);
        var roadsTable = new LuaTable();
        for (int k = 0; k < sortOrder.Count; k++) {
            var i = sortOrder[k];
            var road = roads[i];
            var atStart = IsAtStart(i);
            var entry = new LuaTable();
            entry["index"] = i + 1;
            entry["name"] = GO.GetName(road);
            entry["typeName"] = road.state.Str("type", "");
            entry["atStart"] = atStart;
            entry["geometryless"] = road.IsGeometryless();
            entry["parameters"] = PropPlacerGeometry.StateTable(road.state);
            entry["runtime"] = PropPlacerGeometry.StateTable(road.runtimeState);
            entry["size"] = intersection.sizes[i];
            entry["baseSize"] = i < intersection.baseSizes.Count ? intersection.baseSizes[i] : 0.0f;
            entry["crosswalkSize"] = road.IsGeometryless() ? 0.0f : road.GetCrosswalkSize(intersection);
            entry["totalWidth"] = road.GetStandardFloat("totalWidth");
            entry["roadWidth"] = road.GetStandardFloat("roadWidth");
            entry["roadHeight"] = road.GetStandardFloat("height"); //how far the road surface is below the mouth points
            var mouth = new LuaTable();
            mouth["outer"] = RC.Scripting.LuaVectors.ToLua(Bank(i, roadCenters[i]));
            mouth["inner"] = RC.Scripting.LuaVectors.ToLua(Bank(i, roadCenters2[i]));
            mouth["dir"] = RC.Scripting.LuaVectors.ToLua(roadDirs[i]);
            mouth["leftDir"] = RC.Scripting.LuaVectors.ToLua(roadLeftDirections[i]);
            mouth["left"] = RC.Scripting.LuaVectors.ToLua(roadLefts[i]);
            mouth["height"] = roadHeights[i];
            mouth["slope"] = roadBankSlopes[i];
            mouth["yaw"] = roadYaws[i];
            entry["mouth"] = mouth;
            foreach (var crosswalk in genState.crosswalks) {
                if (crosswalk.road != road || (crosswalk.atRoadStart != atStart && road.startIntersection != road.endIntersection)) continue;
                var cw = new LuaTable();
                cw["corners"] = CES.List(crosswalk.corners);
                cw["texture"] = crosswalk.texture;
                cw["usesRoadTexture"] = crosswalk.usesRoadTexture;
                entry["crosswalk"] = cw;
                break;
            }
            if (road.generator != null) {
                entry["vars"] = RoadScriptContext.GetVariables(road);
                entry["center"] = CES.List(road.generator.GetCurvePoints());
                entry["lanes"] = road.generator.LanesTable();
                var sections = road.generator.subGen.sectionVertices;
                if (sections.Count > 0) entry["endSection"] = CES.List(atStart ? sections[0] : sections[sections.Count - 1]);
                var anchorEnds = new LuaTable();
                int n = 0;
                foreach (var line in road.generator.sidePoints) {
                    if (line.Count > 0) anchorEnds[++n] = RC.Scripting.LuaVectors.ToLua(atStart ? line[0] : line[line.Count - 1]);
                }
                entry["anchorEnds"] = anchorEnds;
            }
            roadsTable[k + 1] = entry;
        }
        ctx["roads"] = roadsTable;
        var overrides = new LuaTable();
        var arr = intersection.instanceState.Array<ObjectState>("sidewalks");
        if (arr != null) {
            foreach (var s in arr) {
                if (s != null && s.Int("road", -1) >= 0) overrides[s.Int("road") + 1] = PropPlacerGeometry.StateTable(s);
            }
        }
        ctx["sidewalkOverrides"] = overrides;
        return ctx;
    }

    // Results

    Road RoadOfIndex(LuaValue value, string what) {
        if (value.Type == LuaValueType.Nil) return null;
        var roads = parentIntersection.roads;
        if (!value.TryRead<double>(out var d) || d < 1 || d > roads.Count || d != System.Math.Floor(d)) {
            throw new System.Exception(what + ": invalid road index " + value);
        }
        return roads[(int)d - 1];
    }

    //the anchor lines: {points, startRoad, endRoad} (indices of the roads, 1-based, whose anchors the line continues)
    void ReadAnchors(LuaValue value) {
        if (!value.TryRead<LuaTable>(out var anchors)) return;
        for (int i = 1; i <= anchors.ArrayLength; i++) {
            if (!anchors[i].TryRead<LuaTable>(out var a)) continue;
            var points = new List<Vector3>();
            if (a["points"].TryRead<LuaTable>(out var pts)) {
                for (int j = 1; j <= pts.ArrayLength; j++) {
                    if (!pts[j].TryRead<RC.Scripting.LuaVec3>(out var v)) throw new System.Exception("anchors[" + i + "].points[" + j + "] is not a vec3");
                    if (points.Count == 0 || GameEngine.Vector3.Distance(points[points.Count - 1], v.value) >= 0.01f) points.Add(v.value);
                }
            }
            if (points.Count == 0) continue;
            sidePoints.Add(points);
            sidePointStartRoads.Add(RoadOfIndex(a["startRoad"], "anchors[" + i + "].startRoad"));
            sidePointEndRoads.Add(RoadOfIndex(a["endRoad"], "anchors[" + i + "].endRoad"));
        }
    }

    //the sidewalks for the editor: {road, roadJ (indices of the roads, 1-based), outline, innerSegments, outerSegments,
    //outerSkipsCrosswalks, sidesMatch} (the actual segments; the sides match by default if they have the same ones)
    void ReadSidewalks(LuaValue value) {
        if (!value.TryRead<LuaTable>(out var list)) return;
        for (int i = 1; i <= list.ArrayLength; i++) {
            if (!list[i].TryRead<LuaTable>(out var s)) continue;
            var what = "sidewalks[" + i + "]";
            var roadI = RoadOfIndex(s["road"], what + ".road");
            if (roadI == null) throw new System.Exception(what + ": no road");
            var info = new SidewalkInfo {
                roadI = roadI,
                roadJ = RoadOfIndex(s["roadJ"], what + ".roadJ") ?? roadI,
                road = (int)s["road"].Read<double>() - 1,
                innerSegments = s["innerSegments"].TryRead<double>(out var inner) ? (int)inner : 1,
                outerSkipsCrosswalks = s["outerSkipsCrosswalks"].TryRead<bool>(out var skips) && skips,
                overridden = parentIntersection.GetSidewalkOverride((int)s["road"].Read<double>() - 1) != null
            };
            info.outerSegments = s["outerSegments"].TryRead<double>(out var outer) ? (int)outer : info.innerSegments;
            info.sidesMatch = s["sidesMatch"].TryRead<bool>(out var match) ? match : info.innerSegments == info.outerSegments && !info.outerSkipsCrosswalks;
            if (s["outline"].TryRead<LuaTable>(out var outline)) {
                for (int j = 1; j <= outline.ArrayLength; j++) {
                    if (outline[j].TryRead<RC.Scripting.LuaVec3>(out var v)) AddDistinct(info.outline, v.value);
                }
            }
            info.sections = info.outline.Count / 2;
            sidewalks.Add(info);
        }
    }
}
