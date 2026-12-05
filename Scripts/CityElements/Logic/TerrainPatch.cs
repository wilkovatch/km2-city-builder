using System.Collections;
using System.Collections.Generic;
using Godot;
using Scriptable = Godot.Node3D;
using GameObject = Godot.Node3D;
using Bounds = Godot.Aabb;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;
using States;
using RC = RuntimeCalculator;

public partial class TerrainPatch : Scriptable, IGroundable, IObjectWithState {
    List<TerrainPoint> perimeterPoints = new List<TerrainPoint>();
    List<TerrainPoint> internalPoints = new List<TerrainPoint>();
    public TerrainPatchGenerator generator;
    bool deleted = false;

    Bounds bounds = GameEngine.Bounds.Create(GameEngine.Vector3.zero, GameEngine.Vector3.zero);
    TerrainAnchor curAnchor = null;
    CityElements.Types.Runtime.TerrainPatchType curType;
    RC.VariableContainer variableContainer;

    public ObjectState state;
    //the layer of the heightmap the patch paints (a name of the city's TerrainLayerSet, see TerrainConformer), null for
    //none, and a counter of its rebuilds
    public string terrainPaintLayer { get; private set; } //properties: the public fields are exported
    public int terrainPaintVersion { get; private set; }
    List<Vector3> oldPerimeterPoints = new List<Vector3>();
    List<Vector3> oldInternalPoints = new List<Vector3>();
    int oldPointCount, oldInternalPointCount;

    GameObject container;

    public void Initialize(GameObject container, GameObject parent) {
        this.container = container;
        GO.SetParent(this, parent);
        state = new ObjectState();
        state.SetStr("texture", PreferencesManager.Get("curTerrainTexture", ""));
        state.SetBool("projectToGround", true);
        state.SetInt("smooth", 0);
        var typeDict = CityElements.Types.Parsers.TypeParser.GetTerrainPatchTypes();
        var type = "";
        foreach (var t in typeDict.Keys) { //get the first key
            type = t;
            break;
        }
        state.SetStr("type", type);
        var generatorObj = GS.Create<TerrainPatchGenerator>(null, this);
        generator = GS.Cast<TerrainPatchGenerator>(generatorObj);
        generator.Initialize();
    }

    public ObjectState GetState() {
        return state;
    }

    void HighlightCurPerimeterPoint() {
        if (perimeterPoints.Count == 0) return;
        foreach (var point in perimeterPoints) {
            point.SetBig(false);
        }
        var lastP = perimeterPoints[perimeterPoints.Count - 1];
        lastP.SetBig(true);
        if (lastP.anchor is TerrainAnchor ta && !GO.IsNull(ta)) {
            curAnchor = ta;
        } else {
            curAnchor = null;
        }
        for (int i = 0; i < perimeterPoints.Count; i++) {
            var j = (i < perimeterPoints.Count - 1) ? (i + 1) : 0;
            PointLink.Create(perimeterPoints[i].GetObject(), perimeterPoints[j].GetObject(), 0.9f, this);
        }
    }

    void RecalculateBounds() {
        var minX = float.MaxValue;
        var minZ = float.MaxValue;
        var maxX = float.MinValue;
        var maxZ = float.MinValue;
        foreach (var point in perimeterPoints) {
            var p = point.GetPoint();
            if (p[0] < minX) minX = p[0];
            if (p[0] > maxX) maxX = p[0];
            if (p[2] < minZ) minZ = p[2];
            if (p[2] > maxZ) maxZ = p[2];
        }
        var midX = (minX + maxX) * 0.5f;
        var midY = (minZ + maxZ) * 0.5f;
        var sizX = Mathf.Abs(minX - maxX);
        var sizZ = Mathf.Abs(minZ - maxZ);
        bounds = GameEngine.Bounds.Create(new Vector3(midX, 0, midY), new Vector3(sizX, 1, sizZ));
    }

    public (int resultCode, List<TerrainAnchor> points) AutoClose() {
        if (perimeterPoints.Count != 1 || GO.IsNull(curAnchor)) return (-1, null);
        var lastI = perimeterPoints.Count - 1;
        var list = curAnchor.GetPointListTo(curAnchor);
        if (list.Count > 0) list.RemoveAt(list.Count - 1);
        if (list.Count <= 1) return (0, null);
        History.UndoManager.Touch(this);
        foreach (var item in list) {
            perimeterPoints.Add(TerrainPoint.Create( item.GetPoint(), this, container, item));
        }
        HighlightCurPerimeterPoint();
        RecalculateBounds();
        return (1, list);
    }

    //index: where the point goes in the perimeter (-1: at the end)
    public TerrainPoint AddPerimeterPoint(GameObject obj, Vector3 point, bool pointOnly = false, int index = -1) {
        History.UndoManager.Touch(this);
        return AddTerrainPointToSequence.AddPoint(perimeterPoints, ref curAnchor, container, this,
            null,
            delegate {
                generator.lr.enabled = perimeterPoints.Count > 2;
                HighlightCurPerimeterPoint();
                RecalculateBounds();
            },
            delegate {
                state.SetBool("projectToGround", false);
            }, obj, point, pointOnly, index);
    }

    public void AddInternalPoint(GameObject obj, Vector3 point, bool force = false) {
        History.UndoManager.Touch(this);
        var anchor = obj == null ? null : GS.FindRecursive<TerrainAnchor>(obj);
        if (anchor == null) {
            var oldPoint = obj == null ? null : GS.FindRecursive<TerrainPoint>(obj);
            if (perimeterPoints.Contains(oldPoint)) return;
            if (oldPoint == null) {
                var p = TerrainPoint.Create(point, this, container);
                internalPoints.Add(p);
            } else if (force) {
                internalPoints.Add(oldPoint);
                oldPoint.AddLink(this);
            }
        }
    }

    //inserts a free point in the perimeter before the point at the index (at the end with the number of points)
    public TerrainPoint InsertPerimeterPoint(int index, Vector3 position) {
        if (deleted || index < 0 || index > perimeterPoints.Count) return null;
        History.UndoManager.Touch(this);
        var point = TerrainPoint.Create(position, this, container);
        perimeterPoints.Insert(index, point);
        generator.lr.enabled = perimeterPoints.Count > 2;
        HighlightCurPerimeterPoint();
        RecalculateBounds();
        return point;
    }

    //the index to insert a point at to put it in the segment of the perimeter closest to the position (-1 with less
    //than two points)
    public int ClosestPerimeterInsertIndex(Vector3 position) {
        return AddTerrainPointToSequence.ClosestSegmentInsertIndex(perimeterPoints, position, true);
    }

    //replaces the points (used to split and merge patches): the points given to another patch are kept, the ones left
    //without any element are deleted
    public void SetPoints(List<TerrainPoint> perimeter, List<TerrainPoint> internals) {
        History.UndoManager.Touch(this);
        var old = new List<TerrainPoint>(perimeterPoints);
        old.AddRange(internalPoints);
        RestoreFromSnapshot(perimeter, internals, state);
        generator.lr.enabled = false; //shown again when the patch is selected
        foreach (var point in old) {
            if (!point.IsDeleted() && point.GetLinks().Count == 0) point.Delete();
        }
    }

    public void RemovePerimeterPoint() {
        if (perimeterPoints.Count < 1) return;
        History.UndoManager.Touch(this);
        var lastI = perimeterPoints.Count - 1;
        perimeterPoints[lastI].DeleteManual(this);
        generator.lr.enabled = perimeterPoints.Count > 2;
        HighlightCurPerimeterPoint();
    }

    public bool RemovePerimeterPoint(TerrainPoint point) {
        History.UndoManager.Touch(this);
        var res = perimeterPoints.Remove(point);
        HighlightCurPerimeterPoint();
        return res;
    }

    public bool RemoveInternalPoint(TerrainPoint point) {
        History.UndoManager.Touch(this);
        return internalPoints.Remove(point);
    }

    void UpdateMesh() {
        if (deleted) return;
        terrainPaintVersion++;
        terrainPaintLayer = null;
        if (perimeterPoints.Count <= 2) {
            generator.Clear();
        } else {
            ReloadType();
            var vc = variableContainer;
            var uMult = vc.floats[vc.floatIndex["uMult"]];
            var vMult = vc.floats[vc.floatIndex["vMult"]];
            var perimeter = GetPerimeterPoints();
            var internalPoints = GetInternalPoints();
            var type = curType;
            generator.RebuildMesh(perimeter, internalPoints, state.Str("texture"), state.Int("smooth"), uMult, vMult,
                type.geometryFunction == null ? null : (v, uv, idx) => ScriptMeshes(type, perimeter, internalPoints, v, uv, idx));
            var mode = TerrainMode();
            if (mode != "mesh") terrainPaintLayer = PaintLayer();
        }
        //a patch that only paints the heightmap isn't drawn (its outline still shows it, and it can still be picked)
        if (generator.mr != null) generator.mr.Visible = !(TerrainMode() == "paint" && terrainPaintLayer != null);
    }

    //"mesh", "paint" or "both" (see TerrainPatchSettings.terrainMode); always "mesh" if the core has no heightmap terrain
    public string TerrainMode() {
        var mode = curType?.typeData.settings?.terrainMode;
        if (mode != "paint" && mode != "both") return "mesh";
        var terrain = CoreTerrainSettings.Get();
        return terrain != null && terrain.conform ? mode : "mesh";
    }

    //the name of the layer painted (from the setting, or a terrainLayer parameter; "#n" for the n-th layer of the city from an
    //enum parameter, or a terrainLayer parameter not set yet), null for none
    string PaintLayer() {
        var setting = curType?.typeData.settings?.paintLayer;
        if (CoreTerrainSettings.Get() == null || setting == null) return null;
        var parameters = curType.typeData.parameters?.parameters;
        var isParameter = parameters != null && System.Array.Exists(parameters, p => p.name == setting);
        if (!isParameter) return setting;
        var name = state.Str(setting, null);
        if (name != null) return name == "" ? null : name;
        var index = state.Int(setting, 0);
        return index >= 0 ? "#" + index : null;
    }

    //the meshes of the geometry script of the type, made from the surface (see the Core Terrain Patches page of the wiki)
    List<TerrainPatchGenerator.ExtraMesh> ScriptMeshes(CityElements.Types.Runtime.TerrainPatchType type, List<Vector3> perimeter,
        List<Vector3> internalPoints, List<Vector3> vertices, List<Vector2> uvs, List<int[]> submeshes) {
        var name = GO.GetName(this) + " (geometry)";
        var res = new List<TerrainPatchGenerator.ExtraMesh>();
        try {
            var triangles = new List<int>();
            foreach (var submesh in submeshes) triangles.AddRange(submesh);
            var surface = new Lua.LuaTable();
            surface["vertices"] = CustomElements.CustomElementScripting.List(vertices);
            surface["uvs"] = CustomElements.CustomElementScripting.List(uvs);
            surface["triangles"] = CustomElements.CustomElementScripting.List(triangles);
            var ctx = new Lua.LuaTable();
            ctx["typeName"] = state.Str("type", "");
            ctx["name"] = GO.GetName(this);
            ctx["parameters"] = PropPlacerGeometry.StateTable(state).Read<Lua.LuaTable>();
            ctx["surface"] = surface;
            ctx["perimeter"] = CustomElements.CustomElementScripting.List(perimeter);
            ctx["internalPoints"] = CustomElements.CustomElementScripting.List(internalPoints);
            var result = type.scriptHost.Call(type.geometryFunction, RC.Scripting.LuaVariableView.Get(variableContainer), ctx, name);
            foreach (var mesh in CustomElements.CustomElementScripting.ReadGeometry(result).meshes) {
                if (mesh.pickOnly || mesh.placeholder) continue;
                res.Add(new TerrainPatchGenerator.ExtraMesh {
                    vertices = mesh.vertices, uvs = mesh.uvs, triangles = mesh.triangles, material = ElementExtras.MeshMaterial(mesh, state)
                });
            }
        } catch (System.Exception e) {
            type.scriptHost.ReportError(name, e.Message);
            res.Clear();
        }
        return res;
    }

    public void SetActive(bool active, bool moveable) {
        if (deleted) return;
        moveable = active && moveable;
        foreach (var point in perimeterPoints) {
            point.SetActive(active);
            point.SetMoveable(moveable);
        }
        foreach (var point in internalPoints) {
            point.SetActive(active);
            point.SetMoveable(moveable);
        }
    }

    public void Select(bool selected) {
        if (deleted) return;
        foreach (var point in perimeterPoints) {
            point.Select(selected);
        }
        foreach (var point in internalPoints) {
            point.Select(selected);
        }
        generator.lr.enabled = selected;
    }

    public void Clear() {
        if (deleted) return;
        History.UndoManager.Touch(this);
        foreach (var point in perimeterPoints) {
            point.RemoveLink(this);
        }
        perimeterPoints.Clear();

        foreach (var point in internalPoints) {
            point.RemoveLink(this);
        }
        internalPoints.Clear();
    }

    public void Delete() {
        History.UndoManager.Touch(this);
        Clear();
        GO.Destroy(this);
        deleted = true;
    }

    //removes the patch without deleting its points (used by undo/redo, which deletes them explicitly)
    public void RemoveForUndo() {
        foreach (var point in perimeterPoints) point.RemoveLinkSilently(this);
        foreach (var point in internalPoints) point.RemoveLinkSilently(this);
        perimeterPoints.Clear();
        internalPoints.Clear();
        GO.Destroy(this);
        deleted = true;
    }

    //sets the points and state (used by undo/redo)
    public void RestoreFromSnapshot(List<TerrainPoint> perimeter, List<TerrainPoint> internals, ObjectState newState) {

        var oldPoints = new HashSet<TerrainPoint>(perimeterPoints);
        oldPoints.UnionWith(internalPoints);
        var newPoints = new HashSet<TerrainPoint>(perimeter);
        newPoints.UnionWith(internals);
        foreach (var point in newPoints) {
            if (!oldPoints.Contains(point)) point.AddLink(this);
        }
        foreach (var point in oldPoints) {
            if (!newPoints.Contains(point)) point.RemoveLinkSilently(this);
        }
        perimeterPoints = new List<TerrainPoint>(perimeter);
        internalPoints = new List<TerrainPoint>(internals);
        state = newState;
        generator.lr.enabled = perimeterPoints.Count > 2;
        HighlightCurPerimeterPoint();
        RecalculateBounds();
        oldPointCount = -1; //forces the rebuild
    }

    public bool IsDeleted() {
        return deleted;
    }

    public List<Vector3> GetPerimeterPoints() {
        var res = new List<Vector3>();
        for (int i = 0; i < perimeterPoints.Count; i++) {
            res.Add(perimeterPoints[i].GetPoint());
        }
        return res;
    }

    public List<Vector3> GetInternalPoints() {
        var res = new List<Vector3>();
        for (int i = 0; i < internalPoints.Count; i++) {
            res.Add(internalPoints[i].GetPoint());
        }
        return res;
    }

    public List<TerrainPoint> GetPerimeterPointsComponents() {
        var res = new List<TerrainPoint>();
        res.AddRange(perimeterPoints);
        return res;
    }

    public List<TerrainPoint> GetInternalPointsComponents() {
        var res = new List<TerrainPoint>();
        res.AddRange(internalPoints);
        return res;
    }

    bool DidChange() {
        //every patch gets here at every update of the city: nothing is allocated when nothing changed
        var anyDeleted = false;
        foreach (var point in perimeterPoints) {
            if (point.IsDeleted()) {
                anyDeleted = true;
            } else {
                point.UpdatePosition();
            }
        }
        foreach (var point in internalPoints) {
            if (point.IsDeleted()) {
                anyDeleted = true;
            } else {
                point.UpdatePosition();
            }
        }
        if (anyDeleted) {
            perimeterPoints.RemoveAll(point => point.IsDeleted());
            internalPoints.RemoveAll(point => point.IsDeleted());
        }
        if (state.HasChanged()) return true;
        if (oldInternalPointCount != internalPoints.Count) return true;
        if (oldPointCount != perimeterPoints.Count) return true;
        for (int i = 0; i < perimeterPoints.Count; i++) {
            if (!GeometryHelper.AreVectorsEqual(perimeterPoints[i].GetPoint(), oldPerimeterPoints[i])) return true;
        }
        for (int i = 0; i < internalPoints.Count; i++) {
            if (!GeometryHelper.AreVectorsEqual(internalPoints[i].GetPoint(), oldInternalPoints[i])) return true;
        }
        return false;
    }

    public CityElements.Types.Runtime.TerrainPatchType GetTerrainPatchType() {
        var dict = CityElements.Types.Parsers.TypeParser.GetTerrainPatchTypes();
        return dict[state.Str("type", null)];
    }

    void ReloadType() {
        var type = GetTerrainPatchType();
        if (type != curType) {
            variableContainer = GetTerrainPatchType().variableContainer.GetClone();
            curType = type;
        }
        curType.FillInitialVariables(variableContainer, state);
        curType.FillStaticVariables(variableContainer);
    }

    public int UpdatePatch() {
        if (DidChange()) {
            UpdateMesh();
            UpdateOlds();
            return 1;
        } else {
            return 0;
        }
    }

    void UpdateOlds() {
        oldInternalPoints.Clear();
        oldPerimeterPoints.Clear();
        foreach (var point in perimeterPoints) {
            point.UpdateOlds();
            oldPerimeterPoints.Add(point.GetPoint());
        }
        foreach (var point in internalPoints) {
            point.UpdateOlds();
            oldInternalPoints.Add(point.GetPoint());
        }
        state.FlagAsUnchanged();
        oldPointCount = perimeterPoints.Count;
        oldInternalPointCount = internalPoints.Count;
    }

    public int GetPerimeterPointCount() {
        return perimeterPoints.Count;
    }

    public bool IsPointInside(TerrainAnchor point) {
        var pos = point.GetPoint();
        if (!GameEngine.Bounds.Contains(bounds, new Vector3(pos[0], 0, pos[2]))) return false;
        var list = new List<Vector3>();
        foreach (var p in perimeterPoints) {
            if (AddTerrainPointToSequence.AnchorEquals(p.anchor, point)) return false;
            list.Add(p.GetPoint());
        }
        return GeometryHelper.IsPointInsidePolygon(pos, list);
    }

    public int AutoGenerateInternalPoints(float distance) {
        if (deleted) return -2;
        if (internalPoints.Count > 0) return -1;
        var pPoints = GetPerimeterPoints();
        var squaredDistance = distance * distance;
        var min = GameEngine.Bounds.GetMin(bounds);
        var sampler = new PoissonDiscSampler(GameEngine.Bounds.GetSize(bounds)[0], GameEngine.Bounds.GetSize(bounds)[2], distance);
        var samples = sampler.Samples();
        foreach (var sample in samples) {
            var sample2 = sample + new Vector2(min[0], min[2]);
            var p = new Vector3(sample2[0], 0, sample2[1]);
            if (GeometryHelper.IsPointInsidePolygon(p, pPoints) && GeometryHelper.PointPolygonSquaredDistance(p, pPoints) > squaredDistance) {
                AddInternalPoint(null, p);
            }
        }
        return 1;
    }

    public bool IsProjectedToGround() {
        return state.Bool("projectToGround");
    }

    public bool RemovePoint(object point) {
        if (point is TerrainPoint tpPoint) {
            return RemoveInternalPoint(tpPoint) || RemovePerimeterPoint(tpPoint);
        } else {
            return false;
        }
    }
}