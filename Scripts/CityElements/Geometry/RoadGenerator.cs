using System.Collections;
using System.Collections.Generic;
using Godot;
using Scriptable = Godot.Node3D;
using PhysicsScriptable = Godot.StaticBody3D;
using GameObject = Godot.Node3D;
using Mesh = Godot.ArrayMesh;
using MeshRenderer = Godot.MeshInstance3D;
using MeshCollider = Godot.CollisionShape3D;
using LineRenderer = GameEngine.LineRenderer;
using GO = GameEngine.GameObject;
using States;
using RC = RuntimeCalculator;
using GH = GeometryHelper;

public partial class RoadGenerator : PhysicsScriptable {
    class LaneInfo {
        public float pos;
        public RC.Vector3s.Vector startBound, endBound;
        public Color color;
        public string name;
        public RC.VariableContainer vars;
        public int component;
        public float arrowDirection;

        public LaneInfo(float pos, RC.Vector3s.Vector startBound, RC.Vector3s.Vector endBound, Color color, string name, RC.VariableContainer vars, int component) {
            this.pos = pos;
            this.startBound = startBound;
            this.endBound = endBound;
            this.color = color;
            this.name = name;
            this.vars = vars;
            this.component = component;
        }
    }

    public ObjectState state, instanceState, runtimeState;
    public CityElements.Types.Runtime.RoadType curType;
    public bool hasStartIntersection = false;
    public bool hasEndIntersection = false;

    public int segments;
    public SplineCurves.Curve customCurve;
    public List<float> curveParameters = new();
    public MeshRenderer mr;
    public Mesh m;
    MeshCollider mc;
    public LineRenderer lr;
    public GameObject lanesRenderersContainer;
    public GameObject propsContainer;
    //Godot sanitizes and deduplicates node names, so the export can't recover these from the prop object name
    public List<(string container, string meshName, GameObject obj)> props = new List<(string, string, GameObject)>();
    public readonly List<Placement> placements = new List<Placement>(); //also those without a model
    List<LineRenderer> lineRenderers = new List<LineRenderer>();

    List<List<Vector3>> lanes = new List<List<Vector3>>();
    List<LaneInfo> lanesInfo;
    Dictionary<string, (int startBoundIndex, int endBoundIndex)> propsLanesDict;

    int numMeshes;
    public List<Vector3> cps = new List<Vector3>();
    public List<Vector2> cpRotations = null; //yaw and roll of start, cps and end (none: no rotation)
    public Vector3 start, end;
    public Vector3? startIntersectionCenter, endIntersectionCenter;
    public Vector3? startTangent, endTangent; //imposed to the ends of the curve, their directions to their sections (seamless intersections)

    public List<List<Vector3>> sidePoints = new List<List<Vector3>>();
    public List<Vector3> startEndAnchors = new List<Vector3>(), endEndAnchors = new List<Vector3>(); //the endAnchors of the type at the first and last section

    public ElementPlacer.RoadPlacer placer = null;
    public bool valid = false;

    float totalLength;
    bool rolled; //some sections are rolled (told to the post-process pass: e.g. a twisted road has no planar faces)
    float curLineSize = 0.1f;
    public int vertsPerSection;
    public bool geometryless; //of the type: no meshes, only the traffic lanes (see RoadSettings.geometryless)
    public bool? lanesShown { get; set; } //set by the road (whether it's active), null: with the road line

    CityElements.Types.Runtime.RoadType oldType;

    public RoadLikeGenerator<CityElements.Types.RoadType> subGen;

    public void Initialize(ObjectState state) {
        lr = GO.CreateLineRenderer(this);
        lr.material = GameEngine.Resources.LoadMaterial("Materials/Line");
        lr.startWidth = 0.1f;
        lr.endWidth = 0.1f;
        lr.frameUpdate = Update; //the lanes are shown only with the road line (when the road is active)

        GO.SetLayer(this, 7);
        this.state = state;

        var mats = GetMaterialSet();
        (mr, m) = GameEngine.Mesh.CreateMesh(GO.GetObject(this), mats);
        numMeshes = mats.Length;
        subGen = new RoadLikeGenerator<CityElements.Types.RoadType>(state, instanceState, segments, numMeshes);

        mc = GameEngine.Mesh.CreateCollider(this, m);

        lanesRenderersContainer = GO.Create("LanesRenderers");
        GO.SetParent(lanesRenderersContainer, this);
        propsContainer = GO.Create("PropsContainer");
        GO.SetParent(propsContainer, this);
        extras = new ElementExtras(this);
    }

    public ElementExtras extras; //made by the road (see Road.RebuildExtras), not by the pieces through the intersections

    //the traffic lanes and the bounds of the prop lines, for the Lua scripts: {name, type (of a traffic lane), points}
    public Lua.LuaTable LanesTable() {
        var res = new Lua.LuaTable();
        for (int i = 0; i < lanes.Count && i < lanesInfo.Count; i++) {
            var lane = new Lua.LuaTable();
            var name = lanesInfo[i].name;
            lane["name"] = name;
            var parts = name.Split('_');
            if (parts[0] == "traffic" && parts.Length > 1 && int.TryParse(parts[1], out var type)) lane["type"] = type;
            lane["points"] = CustomElements.CustomElementScripting.List(lanes[i]);
            res[i + 1] = lane;
        }
        return res;
    }

    //the vertices of the sections, section by section
    public Lua.LuaTable SectionsTable() {
        var res = new Lua.LuaTable();
        for (int i = 0; i < subGen.sectionVertices.Count; i++) res[i + 1] = CustomElements.CustomElementScripting.List(subGen.sectionVertices[i]);
        return res;
    }

    public void ResetSubGen() {
        ResetType();
        subGen.Reset(curType, state, instanceState, segments, numMeshes);
    }

    public void ResetType() {
        var newMats = GetMaterialSet();
        GameEngine.Mesh.AssignMaterials(mr, newMats);
        numMeshes = newMats.Length;
    }

    Material[] GetMaterialSet() {
        var list = new List<Material>();
        if (curType != null) {
            foreach (var tex in curType.typeData.settings.textures ?? new string[0]) {
                var mat = MaterialManager.GetMaterial(MaterialManager.GetTextureName(state, tex), false, curType.typeData.settings.textureFileWrap);
                list.Add(mat);
            }
        }
        return list.ToArray();
    }

    public Vector3 GetStandardVec3(string name) {
        return curType.GetStandardVec3(name, subGen.variableContainer);
    }

    public Vector2 GetStandardVec2(string name) {
        return curType.GetStandardVec2(name, subGen.variableContainer);
    }

    public float GetStandardFloat(string name) {
        return curType.GetStandardFloat(name, subGen.variableContainer);
    }

    public bool GetStandardBool(string name) {
        return curType.GetStandardBool(name, subGen.variableContainer);
    }

    public string GetStandardString(string name) {
        return curType.GetStandardString(name, state);
    }

    public Vector3 GetVec3(string name) {
        var vc = subGen.variableContainer;
        if (vc.vec3Index.ContainsKey(name)) return vc.vector3s[vc.vec3Index[name]];
        return curType.vector3Definitions[name].GetValue(subGen.variableContainer);
    }

    public Vector2 GetVec2(string name) {
        var vc = subGen.variableContainer;
        if (vc.vec2Index.ContainsKey(name)) return vc.vector2s[vc.vec2Index[name]];
        return curType.vector2Definitions[name].GetValue(subGen.variableContainer);
    }

    public float GetFloat(string name) {
        var vc = subGen.variableContainer;
        if (vc.floatIndex.ContainsKey(name)) return vc.floats[vc.floatIndex[name]];
        return curType.numberDefinitions[name].GetValue(subGen.variableContainer);
    }

    public bool GetBool(string name) {
        var vc = subGen.variableContainer;
        if (vc.floatIndex.ContainsKey(name)) return vc.floats[vc.floatIndex[name]] > 0;
        return curType.boolDefinitions[name].GetValue(subGen.variableContainer);
    }

    // A junction can import parameters that the road's type does not define (e.g. when falling back to the junction
    // of another road type), these tell whether the getters above can provide them.
    public bool HasVec3(string name) {
        return subGen.variableContainer.vec3Index.ContainsKey(name) || curType.vector3Definitions.ContainsKey(name);
    }

    public bool HasVec2(string name) {
        return subGen.variableContainer.vec2Index.ContainsKey(name) || curType.vector2Definitions.ContainsKey(name);
    }

    public bool HasFloat(string name) {
        return subGen.variableContainer.floatIndex.ContainsKey(name) || curType.numberDefinitions.ContainsKey(name);
    }

    public bool HasBool(string name) {
        return subGen.variableContainer.floatIndex.ContainsKey(name) || curType.boolDefinitions.ContainsKey(name);
    }

    //the forced directions (and rotations, yaw and roll) are of each section, see IntersectionGenerator
    public void Rebuild(List<Vector3> forcedDirections = null, List<Vector2> forcedRotations = null) {
        if (curType != oldType) ResetType();
        RebuildLine(forcedDirections, forcedRotations);
        RebuildMesh();
    }

    public void PrecalculateVariables() {
        curType.FillInitialVariables(subGen.variableContainer, state, instanceState, runtimeState, totalLength, segments);
    }

    //of the width of a section whose direction differs from the one of the segment next to it, so that the road keeps
    //its width across the segment (as the sections between the segments of a low-poly road)
    static float GetMiterFactor(Vector3 sectionDir, Vector3 segmentDir) {
        var a = new Vector3(sectionDir[0], 0, sectionDir[2]);
        var b = new Vector3(segmentDir[0], 0, segmentDir[2]);
        if (GameEngine.Vector3.Magnitude(a) <= GH.epsilon || GameEngine.Vector3.Magnitude(b) <= GH.epsilon) return 1.0f;
        var angle = Mathf.Min(GameEngine.Vector3.Angle(a, b), GH.MaxSectionYaw);
        return 1.0f / Mathf.Cos(angle * GameEngine.Math.deg2rad);
    }

    void RebuildLine(List<Vector3> forcedDirections = null, List<Vector2> forcedRotations = null) {
        float epsilon = 0.01f;
        var curveLength = 0.0f;
        subGen.Reset(curType, state, instanceState, segments, numMeshes);

        var curveType = (GH.CurveType)instanceState.Int("curveType");
        var hermiteTension = instanceState.Float("hermiteTension", 0.5f);
        var subdivideEqually = instanceState.Bool("subdivideEqually");
        var projectAll = instanceState.Bool("projectAll");
        var adjustLowPolyWidth = instanceState.Bool("adjustLowPolyWidth");
        var lpf = instanceState.Int("lpf");

        var controls = new List<Vector3> { start }; controls.AddRange(cps); controls.Add(end);
        //Intersection through strips have their own forced Hermite construction, independent of the source road's allowlist.
        customCurve = runtimeState?.Bool("throughIntersection") == true ? null : SplineCurves.ForRoad(curType.typeData.settings, state, instanceState, controls, startTangent, endTangent);
        var customSamples = customCurve?.Sample(segments-1);
        if (customSamples.HasValue) segments = customSamples.Value.points.Count;
        curveParameters = customSamples?.parameters ?? new List<float>();
        if (customSamples.HasValue) subGen.Reset(curType, state, instanceState, segments, numMeshes);
        lr.positionCount = segments;
        totalLength = 0.0f;
        var curvePoints = subGen.curvePoints;

        for (int i = 0; i < segments; i++) {
            var pos = customSamples?.points[i] ?? GH.GetPointOnCurve(start, cps, end, i / (segments - 1.0f), i, curveType, hermiteTension, subdivideEqually, startTangent, endTangent);
            if (!customSamples.HasValue) curveParameters.Add(i / (segments-1.0f));
            var dontProject = (i == 0 && hasStartIntersection) || (i == segments - 1 && hasEndIntersection);
            if (!dontProject && projectAll) pos = GH.ProjectPoint(pos);
            curvePoints.Add(pos);
            if (i > 0) {
                totalLength += GameEngine.Vector3.Magnitude(curvePoints[i] - curvePoints[i - 1]);
            }
        }
        if (lpf > 0) {
            curvePoints = GH.LowPassFilter(curvePoints, lpf, segments);
            subGen.curvePoints = curvePoints;
        }
        var hasRotations = cpRotations != null && cpRotations.Count == cps.Count + 2 && cpRotations.Exists(r => r != GameEngine.Vector2.zero);
        rolled = false;
        for (int i = 0; i < segments; i++) {
            lr.SetPosition(i, curvePoints[i]);
            Vector3 dir, right;
            var widthFactor = 1.0f;
            var rotation = GameEngine.Vector2.zero;
            if (forcedDirections != null && forcedDirections.Count >= segments) {
                dir = forcedDirections[i];
                right = GameEngine.Vector3.Normalize(GameEngine.Vector3.Cross(dir, GameEngine.Vector3.up)) * GameEngine.Vector3.Magnitude(dir);
                if (forcedRotations != null && i < forcedRotations.Count) rotation = forcedRotations[i];
            } else {
                var t = curveParameters[i];
                var lowPolyWidth = adjustLowPolyWidth || curveType == GH.CurveType.LowPoly;
                if (customCurve != null && lpf == 0) {
                    dir = customCurve.Tangent(t);
                } else if (i == 0 && startTangent.HasValue) {
                    dir = GameEngine.Vector3.Normalize(startTangent.Value);
                    widthFactor = lowPolyWidth ? GetMiterFactor(dir, curvePoints[i + 1] - curvePoints[i]) : 1.0f;
                } else if (i == segments - 1 && endTangent.HasValue) {
                    dir = GameEngine.Vector3.Normalize(endTangent.Value);
                    widthFactor = lowPolyWidth ? GetMiterFactor(dir, curvePoints[i] - curvePoints[i - 1]) : 1.0f;
                } else if (i == 0) {
                    var p1 = curvePoints[i];
                    if (startIntersectionCenter.HasValue) {
                        dir = p1 - startIntersectionCenter.Value;
                    } else {
                        var p2 = curvePoints[i + 1];
                        dir = p2 - p1;
                    }
                } else if (i == segments - 1) {
                    var p2 = curvePoints[i];
                    if (endIntersectionCenter.HasValue) {
                        dir = endIntersectionCenter.Value - p2;
                    } else {
                        var p1 = curvePoints[i - 1];
                        dir = p2 - p1;
                    }
                } else {
                    Vector3 p1, p2;
                    if (lpf > 0) {
                        //cannot sample the real curve, get an approximate direction
                        p1 = curvePoints[i - 1];
                        p2 = curvePoints[i + 1];
                    } else {
                        //get the accurate direction
                        p1 = GH.GetPointOnCurve(start, cps, end, t - epsilon * 0.5f, i - 1, curveType, hermiteTension, subdivideEqually, startTangent, endTangent);
                        p2 = GH.GetPointOnCurve(start, cps, end, t + epsilon * 0.5f, i + 1, curveType, hermiteTension, subdivideEqually, startTangent, endTangent);
                    }
                    if (lowPolyWidth) {
                        var p1a = GameEngine.Vector3.Normalize(curvePoints[i] - p1);
                        var p2a = GameEngine.Vector3.Normalize(p2 - curvePoints[i]);
                        dir = GameEngine.Vector3.Normalize(p1a + p2a);
                    } else {
                        dir = p2 - p1;
                    }
                }
                right = GameEngine.Vector3.Normalize(GameEngine.Vector3.Cross(dir, GameEngine.Vector3.up)) * widthFactor;
                if (hasRotations) rotation = customCurve != null ? customCurve.Interpolate(cpRotations, t) : GH.GetValueOnCurve(start, cps, end, cpRotations, t, i, curveType, hermiteTension, subdivideEqually, startTangent, endTangent);
            }
            var up = GameEngine.Vector3.up;
            if (rotation != GameEngine.Vector2.zero) {
                if (rotation[1] != 0) rolled = true;
                (right, up) = GH.RotateSection(right, rotation[0], rotation[1]);
                //the intersections move their vertices only vertically: the sections joining them (and the roads through
                //them) keep the vertical up direction, only the right vector is rolled
                var atIntersection = (i == 0 && hasStartIntersection) || (i == segments - 1 && hasEndIntersection);
                if (atIntersection || forcedRotations != null) up = GameEngine.Vector3.up;
            }
            subGen.curveDirections.Add(dir);
            subGen.curveUpVectors.Add(up);
            if (i > 0) {
                curveLength += GameEngine.Vector3.Magnitude(curvePoints[i] - curvePoints[i - 1]);
            }
            subGen.sectionMarkers.Add(curveLength);
            subGen.curveRightVectors.Add(right);
        }
        curType.FillInitialVariables(subGen.variableContainer, state, instanceState, runtimeState, totalLength, segments);
        subGen.sectionRights.Clear();
        subGen.sectionUps.Clear();
        subGen.sectionVertices.Clear();
        subGen.InitBaseSectionsInfo();
        var offsets = curType.postProcessFunction != null ? new List<float[]>() : null;
        for (int i = 0; i < segments; i++) {
            if (curType.typeData.settings.variableSections || curType.NeedsLowPolyFix(instanceState, segments))
                curType.FillSegmentVariables(subGen.variableContainer, state, instanceState, curvePoints[i], GameEngine.Vector3.zero, subGen.curveUpVectors[i],
                    subGen.sectionMarkers[i], 0, i + 1, new Vector3[0], curvePoints, segments);
            var v = subGen.GetRawSectionVertices(i, out var sectionOffsets);
            subGen.sectionVertices.Add(v.Item1);
            subGen.sectionRights.Add(v.Item2);
            subGen.sectionUps.Add(subGen.curveUpVectors[i]);
            offsets?.Add(sectionOffsets);
        }
        if (offsets != null) PostProcessSections(offsets);
        curType.FillCommonLateVariables(subGen.variableContainer, curvePoints[0], curvePoints[segments - 1], subGen.sectionVertices[0], subGen.sectionVertices[segments - 1]);
        GenerateLanesPre();
    }

    void ProcessTrafficLanes(CityElements.Types.Runtime.RoadLikeType.TrafficLaneContainer[] lanesList, RC.VariableContainer vars, int component) {
        if (lanesList == null) return;
        for (int li = 0; li < lanesList.Length; li++) {
            var lane = lanesList[li];
            if (lane.condition == null || lane.condition.GetValue(vars)) {
                var trafficLanes = lane.lanes.GetValues(vars);
                var type = (int)lane.type.GetValue(vars);
                var color = curType.trafficTypes[type].color;
                for (int ti = 0; ti < trafficLanes.Length; ti++) {
                    var trafficLane = trafficLanes[ti];
                    lanes.Add(new List<Vector3>());
                    var laneName = "traffic_" + type + "_" + component + "_" + li + "_" + ti;
                    lanesInfo.Add(new LaneInfo(trafficLane, lane.startBound, lane.endBound, color, laneName, vars, component) {
                        arrowDirection = lane.arrowDirection?.GetValue(vars) ?? 0
                    });
                }
            }
        }
    }

    void ProcessPropLinesRenderers(CityElements.Types.Runtime.RoadLikeType.PropLine[] propLines, RC.VariableContainer vars, int component) {
        if (propLines == null) return;
        foreach (var line in propLines) {
            if (line.condition == null || line.condition.GetValue(vars)) {
                lanes.Add(new List<Vector3>());
                lanes.Add(new List<Vector3>());
                var startBound = new LaneInfo(0, line.startBound, line.endBound, new Color(1.0f, 1.0f, 1.0f), "props_" + line.containerName + "_start", vars, component);
                var endBound = new LaneInfo(1, line.startBound, line.endBound, new Color(0.8f, 0.8f, 0.8f), "props_" + line.containerName + "_end", vars, component);
                lanesInfo.Add(startBound);
                lanesInfo.Add(endBound);
                propsLanesDict.Add(line.containerName, (lanesInfo.IndexOf(startBound), lanesInfo.IndexOf(endBound)));
            }
        }
    }

    void GenerateLanesPre() {
        GO.Destroy(lanesRenderersContainer);
        lineRenderers.Clear();
        lanesRenderersContainer = new GameObject();
        GO.SetParent(lanesRenderersContainer, this);
        GO.SetName(lanesRenderersContainer, "LanesRenderers");
        lanes.Clear();

        //determine the lanes and create the lists
        lanesInfo = new List<LaneInfo>();
        propsLanesDict = new Dictionary<string, (int, int)>();
        ProcessTrafficLanes(curType.trafficLanes, subGen.variableContainer, -1);
        ProcessPropLinesRenderers(curType.propLines, subGen.variableContainer, -1);
        for (int c = 0; c < curType.componentMeshes.Count; c++) {
            var compMesh = curType.componentMeshes[c];
            if (curType.subConditions[c] == null || curType.subConditions[c].GetValue(subGen.variableContainer)) {
                curType.FillComponentVariables(subGen.variableContainer, c);
                ProcessTrafficLanes(compMesh.trafficLanes, subGen.variableContainer, c);
                ProcessPropLinesRenderers(compMesh.propLines, subGen.variableContainer, c);
            }
        }
    }

    void GenerateLanesPost() {
        //create the renderers
        for (int i = 0; i < lanes.Count; i++) {
            CreateLineRenderer(lanes[i], lanesInfo[i].color, lanesInfo[i].name).arrowDirection = lanesInfo[i].arrowDirection;
        }
        GO.SetEnabled(lanesRenderersContainer, lanesShown ?? lr.enabled);
    }

    LineRenderer CreateLineRenderer(List<Vector3> lane, Color color, string name) {
        var laneRenderer = GO.CreateLineRenderer(lanesRenderersContainer, name);
        laneRenderer.startWidth = curLineSize;
        laneRenderer.endWidth = curLineSize;
        laneRenderer.material = MaterialManager.GetHandleMaterial(color);
        laneRenderer.positionCount = lane.Count;
        var laneOffset = new List<Vector3>();
        foreach (var pos in lane) {
            laneOffset.Add(pos + GameEngine.Vector3.up * 0.01f);
        }
        laneRenderer.SetPositions(laneOffset.ToArray());
        lineRenderers.Add(laneRenderer);
        return laneRenderer;
    }

    void PlaceProps() {
        GO.Destroy(propsContainer);
        props.Clear();
        placements.Clear();
        RandomManager.rnds.Clear();
        propsContainer =  GO.Create("PropsContainer");
        GO.SetParent(propsContainer, this);
        PropPlacement.Place(state.State("propRule"), curType.typeData.settings.propsContainers, containerType => {
            if (!propsLanesDict.ContainsKey(containerType)) return null;
            var indices = propsLanesDict[containerType];
            return (lanes[indices.startBoundIndex].ToArray(), lanes[indices.endBoundIndex].ToArray());
        }, propsContainer, props, placements, runtimeState);
    }

    public List<Vector3> GetCurvePoints() {
        return subGen.curvePoints;
    }

    void ReinitializeAnchorPoints() {
        foreach (var points in sidePoints) {
            points.Clear();
        }
        sidePoints.Clear();
        startEndAnchors.Clear();
        endEndAnchors.Clear();
        var anchors = curType.anchorsCalculators.GetValues(subGen.variableContainer);
        foreach (var a in anchors) {
            sidePoints.Add(new List<Vector3>());
        }
        for (int c = 0; c < curType.typeData.components.Length; c++) {
            var compMesh = curType.componentMeshes[c];
            if ((curType.subConditions[c] == null || curType.subConditions[c].GetValue(subGen.variableContainer)) && compMesh.anchorsCalculators != null) {
                curType.FillComponentVariables(subGen.variableContainer, c);
                var subAnchors = compMesh.anchorsCalculators.GetValues(subGen.variableContainer);
                foreach (var a in subAnchors) {
                    sidePoints.Add(new List<Vector3>());
                }
            }
        }
    }

    void RebuildMesh() {
        geometryless = curType.typeData.settings.geometryless;
        ReinitializeAnchorPoints();
        for (int i = 0; i < segments; i++) {
            AddSection(i);
        }
        GenerateLanesPost();
        var realNumMeshes = 0;
        for (int i = 0; i < numMeshes; i++) if (subGen.tempIndices[i].Count > 0) realNumMeshes++;
        vertsPerSection = subGen.GetVerticesPerSection();

        int realI = 0;
        var realMats = new Material[realNumMeshes];
        var materialSet = GetMaterialSet();
        var indices = new List<int[]>();
        for (int i = 0; i < numMeshes; i++) {
            if (subGen.tempIndices[i].Count > 0) {
                indices.Add(subGen.tempIndices[i].ToArray());
                realMats[realI] = materialSet[i];
                realI += 1;
            }
        }

        GameEngine.Mesh.AssignMaterials(mr, realMats);
        GameEngine.Mesh.AssignData(m, realMats, indices, subGen.tempVertices, subGen.tempUVs, GO.GetName(this));
        if (geometryless) RefreshPickStrip();
        else GameEngine.Mesh.RefreshCollider(m, mc, segments > 1 && valid);

        oldType = curType;

        PlaceProps();
    }

    //the collider of a road without geometry, to pick it: a strip from the first to the last vertex of its sections
    void RefreshPickStrip() {
        var sections = subGen.sectionVertices;
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        if (segments > 1 && valid) {
            foreach (var section in sections) {
                if (section == null || section.Length < 2) {
                    vertices.Clear();
                    break;
                }
                vertices.Add(section[0]);
                vertices.Add(section[section.Length - 1]);
            }
        }
        for (int i = 2; i + 1 < vertices.Count; i += 2) {
            indices.AddRange(new[] { i - 2, i, i - 1, i - 1, i, i + 1 });
        }
        if (indices.Count == 0) GameEngine.Mesh.RefreshCollider(m, mc, false);
        else GameEngine.Mesh.RefreshCollider(mc, vertices, indices);
    }

    void AddSection(int i) {
        subGen.InitSection(i);

        //fill the lanes
        for (int j = 0; j < lanes.Count; j++) {
            var p = lanesInfo[j];
            if (p.component >= 0) curType.FillComponentVariables(subGen.variableContainer, p.component);
            lanes[j].Add(GameEngine.Vector3.Lerp(p.startBound.GetValue(p.vars), p.endBound.GetValue(p.vars), p.pos));
        }

        if (i == 0) startEndAnchors.AddRange(curType.endAnchorsCalculators.GetValues(subGen.variableContainer));
        if (i == segments - 1) endEndAnchors.AddRange(curType.endAnchorsCalculators.GetValues(subGen.variableContainer));

        subGen.AddSection(i, sidePoints);
    }

    //the post-process pass of the type (see SectionPostProcess): a script of the core can edit the sections just computed
    void PostProcessSections(List<float[]> offsets) {
        var curvePoints = subGen.curvePoints;
        var sections = new List<SectionPostProcess.Section>();
        for (int i = 0; i < segments; i++) {
            sections.Add(new SectionPostProcess.Section {
                point = curvePoints[i], direction = subGen.curveDirections[i], right = subGen.sectionRights[i], up = subGen.sectionUps[i],
                z = subGen.sectionMarkers[i], t = i < curveParameters.Count ? curveParameters[i] : i / Mathf.Max(1.0f, segments - 1.0f),
                offsets = offsets[i], vertices = subGen.sectionVertices[i]
            });
        }
        var ctx = new Lua.LuaTable();
        var controls = new Lua.LuaTable();
        var controlPoints = new List<Vector3> { start }; controlPoints.AddRange(cps); controlPoints.Add(end);
        controls["points"] = SectionPostProcess.VectorList(controlPoints);
        if (cpRotations != null) controls["rotations"] = SectionPostProcess.VectorList(cpRotations);
        ctx["controls"] = controls;
        ctx["rolled"] = rolled;
        if (startTangent.HasValue) ctx["startTangent"] = RC.Scripting.LuaVectors.ToLua(startTangent.Value);
        if (endTangent.HasValue) ctx["endTangent"] = RC.Scripting.LuaVectors.ToLua(endTangent.Value);
        if (startIntersectionCenter.HasValue) ctx["startIntersectionCenter"] = RC.Scripting.LuaVectors.ToLua(startIntersectionCenter.Value);
        if (endIntersectionCenter.HasValue) ctx["endIntersectionCenter"] = RC.Scripting.LuaVectors.ToLua(endIntersectionCenter.Value);
        //the road (not for the pieces through the intersections), as the context of the scripts of the definitions
        if (subGen.owner is RC.Scripting.IScriptContextProvider provider) ctx["road"] = provider.GetScriptContext();
        SectionPostProcess.AddStates(ctx, state, instanceState);
        var changed = SectionPostProcess.Apply(curType.postProcessHost, curType.postProcessFunction, curType.name + ".postProcess",
            subGen.variableContainer, sections, ctx);
        foreach (var i in changed) {
            var s = sections[i];
            if (curvePoints[i] != s.point) lr.SetPosition(i, s.point);
            curvePoints[i] = s.point;
            subGen.sectionRights[i] = s.right;
            subGen.sectionUps[i] = s.up;
            subGen.sectionVertices[i] = s.vertices;
        }
    }

    private void Update() {
        var cam = GameEngine.Camera.Get(this);
        var lanesVisible = lanesRenderersContainer != null && GO.GetEnabled(lanesRenderersContainer);
        //the line of a road without geometry, always shown (see Road.IsLineShown), is as wide as the lanes, to be seen from
        //afar, and it and the lanes are drawn above the ground under them (they have no road surface to be drawn on)
        if ((lanesVisible || geometryless) && cam != null) {
            var camPos = GO.GetPosition(cam);
            var pos = GH.ClosestPointToCurve(camPos, subGen.curvePoints, out _);
            var dist = GameEngine.Vector3.Distance(pos, camPos);
            curLineSize = Mathf.Max(0.1f * (dist / 20.0f), 0.1f);
            foreach (var lr in lineRenderers) {
                lr.startWidth = curLineSize;
                lr.endWidth = curLineSize;
                lr.heightOffset = geometryless ? curLineSize : 0;
            }
        }
        var lineSize = geometryless ? curLineSize : 0.1f;
        if (lr.startWidth != lineSize) {
            lr.startWidth = lineSize;
            lr.endWidth = lineSize;
        }
        lr.heightOffset = geometryless ? curLineSize : 0;
    }
}
