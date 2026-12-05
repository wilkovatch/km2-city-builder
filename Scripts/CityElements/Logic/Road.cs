using System.Collections;
using System.Collections.Generic;
using Godot;
using Scriptable = Godot.Node3D;
using GameObject = Godot.Node3D;
using PhysicsGameObject = Godot.StaticBody3D;
using States;
using RC = RuntimeCalculator;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;
using TerrainModifier;

public partial class Road : ParametricObjectContainer<CityElements.Types.RoadType>, IObjectWithStateAndRuntimeType, RC.Scripting.IScriptContextProvider {
    public bool forceRemesh = false;
    public List<Vector3> curvePoints = new List<Vector3>();
    public RoadGenerator generator;
    public SplineCurves.Curve customCurve;
    public List<float> curveParameters = new();

    public List<PhysicsGameObject> points = new List<PhysicsGameObject>();
    public Intersection startIntersection = null, endIntersection = null;
    List<Vector3> cps = new List<Vector3>();
    public ObjectState state, instanceState, runtimeState;
    Vector3 start, end;
    RC.VariableContainer variableContainer;

    List<Vector2> rots = new List<Vector2>(); //of all the points (start, control points, end)
    (Vector3? startTangent, Vector3? endTangent, Vector2 startRotation, Vector2 endRotation) seamlessEnds, old_seamlessEnds;
    List<Vector3> old_cps = new List<Vector3>();
    List<Vector2> old_rots = new List<Vector2>();
    List<Vector3> old_intersections = new List<Vector3>();
    Vector3 old_start, old_end;
    CityElements.Types.Runtime.RoadType curType;

    public TerrainAnchorLineManager anchorManager;
    public RoadSplitLine splitLine;

    public bool deleted = false;
    //how the road shapes the heightmap terrain as last built (null: not at all), and a counter of its rebuilds
    public CityElements.Types.Runtime.TerrainStampType.Values terrainStamp { get; private set; }
    public int terrainStampVersion { get; private set; } //a property: the public fields are exported
    //replaced by custom elements: its geometry is hidden, can't be selected and is not exported, but it stays for the
    //elements connected to it (its intersections, the terrain points on its anchors)
    public bool ghost = false;
    public bool cityPropertiesInjected = false; //the parameters injected by the city properties are in runtimeState
    bool activeSelf = true;
    bool pointsShown = true;
    RoadScriptContext scriptContext;
    readonly Dictionary<PhysicsGameObject, Vector3> projectedPoints = new Dictionary<PhysicsGameObject, Vector3>();
    ulong projectedTerrainVersion = ulong.MaxValue;
    ObjectState splineSource; //where the spline values were taken from when the road was created (see ReuseSplineValues)

    public void Initialize() {
        state = PresetManager.GetPreset("road", 0);
        instanceState = new ObjectState();
        runtimeState = new ObjectState();
        ResetSplineState();
        var generatorObj = GS.Create<RoadGenerator>(null, this);
        generator = GS.Cast<RoadGenerator>(generatorObj);
        generator.Initialize(state);
        generator.subGen.owner = this; //the scripts of the definitions get the road as context
        anchorManager = new TerrainAnchorLineManager(this);
        splitLine = RoadSplitLine.Create(this);
    }

    public ObjectState GetState() {
        return state;
    }

    public void SetState(ObjectState newState) {
        History.UndoManager.Touch(this);
        var typeChanged = newState.Str("type", "") != state.Str("type", "");
        state = newState;
        //a road not placed yet starts with the values of its final type
        if (typeChanged && points.Count == 0) {
            ResetSplineState();
            ReuseSplineValues(splineSource);
        }
        EnforceCurveType();
        resetObjectsPositions = true;
    }

    //the values of the spline of a new road, as set by the core in the settings of its type (the first one if it has none yet)
    public void ResetSplineState() {
        var types = CityElements.Types.Parsers.TypeParser.GetRoadTypes();
        var roadType = types.TryGetValue(state.Str("type", ""), out var t) ? t : null;
        if (roadType == null) {
            foreach (var type in types.Values) {
                roadType = type;
                break;
            }
        }
        var settings = roadType?.typeData.settings ?? new CityElements.Types.RoadSettings();
        instanceState.SetInt("curveType", settings.defaultCurveType);
        instanceState.SetInt("segments", settings.segments);
        instanceState.SetBool("segmentsPer100m", settings.segmentsPer100m);
        instanceState.SetFloat("hermiteTension", settings.hermiteTension);
        instanceState.SetBool("subdivideEqually", settings.subdivideEqually);
        instanceState.SetBool("project", settings.project);
        instanceState.SetBool("projectAll", settings.projectAll);
        instanceState.SetInt("lpf", settings.lpf);
        instanceState.SetBool("adjustLowPolyWidth", settings.adjustLowPolyWidth);
        //the instance specific parameters of the core start at their default value, if they have one
        foreach (var parameter in roadType?.parameterContainer.parameters ?? new CityElements.Types.Parameter[0]) {
            if (!parameter.instanceSpecific || parameter.defaultValue == null) continue;
            var value = parameter.defaultValue switch {
                long l => parameter.type == "float" ? (object)(float)l : (int)l,
                double d => parameter.type == "int" || parameter.type == "enum" ? (object)(int)d : (float)d,
                _ => parameter.defaultValue
            };
            instanceState.SetProperty(parameter.fullName(), value);
        }
    }

    //a new road takes the values of the spline from another road (the last one selected), as far as its type allows
    public void ReuseSplineValues(ObjectState source) {
        splineSource = source;
        if (source == null) return;
        var types = CityElements.Types.Parsers.TypeParser.GetRoadTypes();
        var type = types.TryGetValue(state.Str("type", ""), out var t) ? t : null;
        void Copy(string name) {
            if (source.properties.TryGetValue(name, out var value)) instanceState.SetProperty(name, value);
        }
        foreach (var name in Operations.Builtins.RoadSplineProperties) Copy(name);
        foreach (var parameter in type?.parameterContainer.parameters ?? new CityElements.Types.Parameter[0]) {
            if (parameter.reuseInNewRoads) Copy(parameter.fullName());
        }
        EnforceCurveType();
    }

    //the curve type must be one of those allowed by the type of the road
    public void EnforceCurveType() {
        var settings = GetTypeSettings();
        if (settings != null && System.Array.IndexOf(SplineCurves.Allowed(settings), instanceState.Int("curveType")) < 0) {
            instanceState.SetInt("curveType", settings.defaultCurveType);
        }
    }

    public void SetRailState(ObjectState newState) {
        state.SetContainer(newState, "rail");
    }

    public void SetPointsMoveable(bool enabled) {
        foreach (var point in points) {
            GO.SetLayer(point, enabled ? 8 : 0);
        }
        if (startIntersection != null) GO.SetLayer(startIntersection.point, enabled ? 8 : 0);
        if (endIntersection != null) GO.SetLayer(endIntersection.point, enabled ? 8 : 0);
    }

    void ResetIntersectionPoint(PhysicsGameObject point) {
        GO.SetLayer(point, 8);
        GS.Cast<Handle>(point).SetScale(GameEngine.Vector3.one);
        GS.Cast<Handle>(point).SetColor(GameEngine.Color.green);
    }

    void ShowIntersectionPoint(PhysicsGameObject point) {
        GO.SetEnabled(point, true);
        GO.SetLayer(point, 9);
        GS.Cast<Handle>(point).SetScale(GameEngine.Vector3.one * 3);
        GS.Cast<Handle>(point).SetColor(GameEngine.Color.cyan);
    }

    //the end the new points are added to (the first point while the road is extended backwards)
    public bool markFirstPoint = false;

    void MarkEditedEnd() {
        ResetColors();
        if (points.Count > 0) {
            GS.Cast<Handle>(points[markFirstPoint ? 0 : points.Count - 1]).SetColor(GameEngine.Color.yellow);
        }
    }

    void ResetColors() {
        foreach (var point in points) {
            GS.Cast<Handle>(point).SetColor(GameEngine.Color.green);
        }
    }

    //showPoints: false to show only the lines of the road (see ElementManager.ShowAllTrafficLanes)
    public void SetActive(bool active, bool activeIntersection = false, bool showPoints = true) {
        activeSelf = active;
        pointsShown = active && showPoints;
        generator.lr.enabled = IsLineShown();
        generator.lanesShown = active;
        GO.SetEnabled(generator.lanesRenderersContainer, active);
        if (points.Count > 0) {
            ResetIntersectionPoint(points[0]);
            ResetIntersectionPoint(points[points.Count - 1]);
        }
        foreach (var point in points) {
            GO.SetEnabled(point, pointsShown);
        }
        if (points.Count > 0 && activeIntersection && !ghost) {
            if (startIntersection == null) ShowIntersectionPoint(points[0]);
            if (endIntersection == null) ShowIntersectionPoint(points[points.Count - 1]);
        }
        //the other roads can be connected to the middle of this one while their points are placed
        splitLine.SetActive(!ghost && !active && activeIntersection && points.Count >= 2);
        if (active) MarkEditedEnd();

        //while the road is edited, its ends on the intersections are selected and moved instead of the intersections
        //(which follow them): the handles of the intersections are hidden, the ones of the ends are as big
        if (startIntersection != null) startIntersection.SetActive(false, true);
        if (endIntersection != null) endIntersection.SetActive(false, true, true);
        EnlargeEndsOnIntersections();
    }

    //while the road is edited (also after an undo restored its points)
    void EnlargeEndsOnIntersections() {
        if (!activeSelf || points.Count == 0) return;
        if (startIntersection != null) GS.Cast<Handle>(points[0]).SetScale(GameEngine.Vector3.one * IntersectionHandleScale);
        if (endIntersection != null) GS.Cast<Handle>(points[points.Count - 1]).SetScale(GameEngine.Vector3.one * IntersectionHandleScale);
    }

    public const float IntersectionHandleScale = 3.0f; //of the handles of the intersections, and of the road ends on them

    public override void Delete() {
        History.UndoManager.Touch(this);
        deleted = true;
        DetachFromIntersection(true);
        DetachFromIntersection(false);
        DeleteObjects();
        base.Delete();
    }

    public void DetachFromIntersection(bool start) {
        History.UndoManager.Touch(this);
        if (start && startIntersection != null) {
            startIntersection.RemoveRoad(this);
            startIntersection = null;
            if (points.Count > 0) GS.Cast<Handle>(points[0]).SetScale(GameEngine.Vector3.one); //the end is a plain point again
        }
        else if (!start && endIntersection != null) {
            endIntersection.RemoveRoad(this);
            endIntersection = null;
            if (points.Count > 0) GS.Cast<Handle>(points[points.Count - 1]).SetScale(GameEngine.Vector3.one);
        }
    }

    public void DeleteObjects() {
        foreach (var obj in objectInstances) {
            GS.FindRecursive<MeshInstance>(obj.Value).Delete();
        }
    }

    //a point inserted in the middle without a rotation gets the one the curve has there, so that the road keeps its shape
    public void AddPoint(Vector3 point, int position = -1, Vector2? rotation = null) {
        //never past the ends on intersections
        if (endIntersection != null && (position == -1 || position >= points.Count)) return;
        if (startIntersection != null && position == 0 && points.Count > 0) return;
        History.UndoManager.Touch(this);
        var inserted = position >= 0 && position < points.Count;
        var newRotation = rotation ?? (inserted ? GetRotationNear(point) : GameEngine.Vector2.zero);
        var newObj = (PhysicsGameObject)GameEngine.Resources.InstantiateObject("Handle");
        GO.SetParent(newObj, GO.GetObject(this));
        GO.SetPosition(newObj, point);
        GO.SetLayer(newObj, 8);
        GetHandle(newObj).curveRotation = ClampRotation(newRotation);
        generator.lr.enabled = IsLineShown();
        if (!inserted) {
            points.Add(newObj);
        }
        else {
            points.Insert(position, newObj);
        }
        MarkEditedEnd();
    }

    // Rotation of the control points (yaw and roll of the sections, relative to the direction of the curve)

    static Handle GetHandle(Node3D point) {
        return GS.Cast<Handle>(point);
    }

    static Vector2 ClampRotation(Vector2 rotation) {
        return new Vector2(Mathf.Clamp(rotation.X, -GeometryHelper.MaxSectionYaw, GeometryHelper.MaxSectionYaw),
            Mathf.Clamp(rotation.Y, -GeometryHelper.MaxSectionRoll, GeometryHelper.MaxSectionRoll));
    }

    //the rotations of the points as set (start, control points, end)
    public List<Vector2> GetPointRotations() {
        var res = new List<Vector2>();
        foreach (var point in points) res.Add(GetHandle(point)?.curveRotation ?? GameEngine.Vector2.zero);
        return res;
    }

    public void SetPointRotation(int index, Vector2 rotation) {
        History.UndoManager.Touch(this);
        GetHandle(points[index]).curveRotation = ClampRotation(rotation);
        SyncSeamlessRoll(index);
    }

    //the intersection the point (by index) is the end on, if seamless
    Intersection GetSeamlessIntersection(int index) {
        Intersection intersection = null;
        if (index == 0) intersection = startIntersection;
        else if (index == points.Count - 1) intersection = endIntersection;
        return intersection != null && intersection.IsSeamless() ? intersection : null;
    }

    //the roll set on an end on a seamless intersection is given to the end of the other road too, so that the roll they
    //share (see Intersection.GetSeamlessRoll) is the one set
    void SyncSeamlessRoll(int index) {
        var intersection = GetSeamlessIntersection(index);
        if (intersection == null || !IsRollAllowed()) return;
        intersection.SetSeamlessRoll(this, ClampRotation(GetHandle(points[index]).curveRotation).Y);
    }

    //the roll (degrees) of the end of the road on its start or end, as set on its point
    public float GetOwnEndRoll(bool atStart) {
        if (points.Count == 0 || !IsRollAllowed()) return 0.0f;
        return ClampRotation(GetHandle(points[atStart ? 0 : points.Count - 1]).curveRotation).Y;
    }

    public void SetOwnEndRoll(bool atStart, float roll) {
        if (points.Count == 0) return;
        History.UndoManager.Touch(this);
        var handle = GetHandle(points[atStart ? 0 : points.Count - 1]);
        handle.curveRotation = ClampRotation(new Vector2(handle.curveRotation.X, roll));
    }

    //the tangents (along the curve) imposed to its ends by the seamless intersections they are on
    public (Vector3? start, Vector3? end) GetEndTangents() {
        var start = startIntersection?.GetSeamlessTangent(this);
        var end = endIntersection?.GetSeamlessTangent(this);
        return (start, end.HasValue ? -end.Value : null);
    }

    //the control points between the ends and the rotations of all the points the curve is evaluated with: a quadratic
    //Bézier road between two intersections is evaluated as the same cubic one (the generator needs two intermediate
    //control points), for the line too (the hidden control points of the seamless ends would make them differ)
    (List<Vector3> cps, List<Vector2> rotations) GetEvaluatedControlPoints(Vector3 start, List<Vector3> cps, Vector3 end, List<Vector2> rotations) {
        var isBezier = GetCurveType() == GeometryHelper.CurveType.Bezier;
        if (!isBezier || startIntersection == null || endIntersection == null || cps.Count != 1) return (cps, rotations);
        var newCps = new List<Vector3> {
            start + 2.0f / 3.0f * (cps[0] - start),
            end + 2.0f / 3.0f * (cps[0] - end)
        };
        if (rotations == null || rotations.Count != 3) return (newCps, rotations);
        var r = rotations;
        return (newCps, new List<Vector2> { r[0], r[0] + 2.0f / 3.0f * (r[1] - r[0]), r[2] + 2.0f / 3.0f * (r[1] - r[2]), r[2] });
    }

    CityElements.Types.RoadSettings GetTypeSettings() {
        var types = CityElements.Types.Parsers.TypeParser.GetRoadTypes();
        var typeName = state.Str("type", null);
        return typeName != null && types.TryGetValue(typeName, out var type) ? type.typeData.settings : null;
    }

    //whether the type of the road defines only traffic, no geometry (see RoadSettings.geometryless)
    public bool IsGeometryless() {
        var settings = GetTypeSettings();
        return settings != null && settings.geometryless;
    }

    public bool IsYawAllowed(int index) {
        var settings = GetTypeSettings();
        return settings != null && settings.allowYaw;
    }

    public bool IsRollAllowed() {
        var settings = GetTypeSettings();
        return settings != null && settings.allowRoll;
    }

    //whether the editor can change the rotations: without the yawRequires or rollRequires property a value already set still applies
    public bool IsYawEditable(int index) {
        return IsYawAllowed(index) && RequirementMet(GetTypeSettings().yawRequires);
    }

    public bool IsRollEditable() {
        return IsRollAllowed() && RequirementMet(GetTypeSettings().rollRequires);
    }

    bool RequirementMet(string required) {
        return required == null || runtimeState.Bool("_GLOBAL_" + required);
    }

    //an end on an intersection has a lower yaw limit (the corners of its mouth move by tan(yaw) times half its width)
    static float ClampIntersectionYaw(float yaw) {
        return Mathf.Clamp(yaw, -GeometryHelper.MaxIntersectionYaw, GeometryHelper.MaxIntersectionYaw);
    }

    //the rotations used by the geometry: the ones the road type doesn't allow are 0
    public List<Vector2> GetEffectiveRotations() {
        var res = GetPointRotations();
        var settings = GetTypeSettings();
        var allowYaw = settings != null && settings.allowYaw;
        var allowRoll = settings != null && settings.allowRoll;
        for (int i = 0; i < res.Count; i++) {
            //the ends on a seamless intersection share their roll, without yaw (the joint has the direction of both roads)
            var seamless = GetSeamlessIntersection(i);
            if (seamless != null) {
                res[i] = new Vector2(0.0f, seamless.GetSeamlessRoll(this));
                continue;
            }
            var onIntersection = (i == 0 && startIntersection != null) || (i == res.Count - 1 && endIntersection != null);
            var r = ClampRotation(res[i]);
            var yaw = onIntersection ? ClampIntersectionYaw(r.X) : r.X;
            res[i] = new Vector2(allowYaw ? yaw : 0.0f, allowRoll ? r.Y : 0.0f);
        }
        return res;
    }

    int GetEndIndex(Intersection intersection) {
        return startIntersection == intersection ? 0 : points.Count - 1;
    }

    //the roll of the end of the road on an intersection (degrees)
    public float GetEndRoll(Intersection intersection) {
        if (points.Count == 0 || !IsRollAllowed()) return 0.0f;
        return ClampRotation(GetHandle(points[GetEndIndex(intersection)]).curveRotation).Y;
    }

    //the yaw of the end of the road on an intersection (degrees)
    public float GetEndYaw(Intersection intersection) {
        if (points.Count == 0 || !IsYawAllowed(GetEndIndex(intersection))) return 0.0f;
        return ClampIntersectionYaw(GetHandle(points[GetEndIndex(intersection)]).curveRotation.X);
    }

    //the rotation of the curve at the point closest to the given one (from the rotations of the points)
    Vector2 GetRotationNear(Vector3 point) {
        if (points.Count < 2 || curvePoints.Count < 2) return GameEngine.Vector2.zero;
        GeometryHelper.ClosestPointToCurve(point, curvePoints, out var minI);
        if (minI < 0) return GameEngine.Vector2.zero;
        var f = GeometryHelper.ClosestPointFactor(point, curvePoints[minI], curvePoints[minI + 1]);
        var t = CurveParameter(minI, f);
        if (customCurve != null) return customCurve.Interpolate(GetPointRotations(), t);
        var positions = new List<Vector3>();
        foreach (var p in points) positions.Add(GO.GetPosition(p));
        var hermiteTension = instanceState.Float("hermiteTension", 0.5f);
        var subEq = instanceState.Bool("subdivideEqually");
        var first = positions[0];
        var last = positions[positions.Count - 1];
        var (evalCps, evalRotations) = GetEvaluatedControlPoints(first, positions.GetRange(1, positions.Count - 2), last, GetPointRotations());
        var (startTangent, endTangent) = GetEndTangents();
        return GeometryHelper.GetValueOnCurve(first, evalCps, last, evalRotations, t, Mathf.RoundToInt(minI + f), GetCurveType(), hermiteTension, subEq, startTangent, endTangent);
    }

    //the direction of the curve at a curve parameter (where it passes through a sample, around it)
    Vector3 GetCurveDirection(float t) {
        if (customCurve != null) return customCurve.Tangent(t);
        var n = curvePoints.Count;
        var f = Mathf.Clamp(t, 0.0f, 1.0f) * (n - 1);
        var k = Mathf.RoundToInt(f);
        if (Mathf.Abs(f - k) < 0.001f) return curvePoints[Mathf.Min(k + 1, n - 1)] - curvePoints[Mathf.Max(k - 1, 0)];
        var a = Mathf.Clamp(Mathf.FloorToInt(f), 0, n - 2);
        return curvePoints[a + 1] - curvePoints[a];
    }

    //the handles show the rotation of the sections at the points, in the frame of the curve there
    void OrientHandles() {
        if (points.Count < 2 || curvePoints.Count < 2) return;
        var positions = new List<Vector3>();
        foreach (var p in points) positions.Add(GO.GetPosition(p));
        var parameters = customCurve?.controlParameters ?? GeometryHelper.GetPointParameters(positions, GetCurveType(), instanceState.Bool("subdivideEqually"));
        var rotations = GetEffectiveRotations();
        for (int i = 0; i < points.Count; i++) {
            var handle = GetHandle(points[i]);
            if (handle == null) continue;
            handle.curveFrame = GeometryHelper.GetSectionFrame(GetCurveDirection(parameters[i]));
            OrientHandle(handle, rotations[i]);
        }
    }

    static void OrientHandle(Handle handle, Vector2 rotation) {
        var orientation = (handle.curveFrame * GameEngine.Quaternion.Euler(0, rotation.X, rotation.Y)).Normalized();
        handle.curveOrientation = orientation;
        GO.SetRotation(handle, orientation);
    }

    //a handle rotated by the gizmo (in the frame of the curve) gives its yaw and roll to the point, without the pitch
    public void ReadRotatedHandles() {
        var target = GameEngine.Gizmo.GetMainTargetRoot();
        if (target == null || !GodotObject.IsInstanceValid(target) || target.GetParent() != this) return;
        for (int i = 0; i < points.Count; i++) {
            var handle = GetHandle(points[i]);
            if (handle == null || !handle.curveOrientation.HasValue) continue;
            var rotation = GO.GetRotationQuaternion(handle);
            if (rotation.AngleTo(handle.curveOrientation.Value) < 0.001f) continue; //the conversions make tiny differences
            var euler = (handle.curveFrame.Inverse() * rotation).Normalized().GetEuler();
            var cur = handle.curveRotation;
            handle.curveRotation = ClampRotation(new Vector2(IsYawEditable(i) ? Mathf.RadToDeg(euler.Y) : cur.X,
                IsRollEditable() ? Mathf.RadToDeg(euler.Z) : cur.Y));
            if (handle.curveRotation.Y != cur.Y) SyncSeamlessRoll(i);
            var effective = GetEffectiveRotations()[i];
            OrientHandle(handle, effective);
        }
    }

    public void RemovePoint(bool force = false) {
        if (points.Count < 3 && !force) {
            return;
        }
        else {
            History.UndoManager.Touch(this);
            var obj = points[points.Count - 1];
            points.RemoveAt(points.Count - 1);
            GO.Destroy(obj);
            DetachFromIntersection(false);
            MarkEditedEnd();
        }
    }

    public void RemoveFirstPoint(bool force = false) {
        if (points.Count < 3 && !force) return;
        History.UndoManager.Touch(this);
        var obj = points[0];
        points.RemoveAt(0);
        GO.Destroy(obj);
        DetachFromIntersection(true);
        MarkEditedEnd();
    }

    //sets the control points to the given positions and rotations (none: no rotation), used by undo/redo and when
    //splitting the road
    public void RestorePoints(List<Vector3> positions, List<Vector2> rotations = null) {
        //the old end points may end up in the middle, without the look and layer of the free road ends
        if (points.Count > 0) {
            ResetIntersectionPoint(points[0]);
            ResetIntersectionPoint(points[points.Count - 1]);
        }
        while (points.Count > positions.Count) {
            var obj = points[points.Count - 1];
            points.RemoveAt(points.Count - 1);
            GO.Destroy(obj);
        }
        while (points.Count < positions.Count) {
            var newObj = (PhysicsGameObject)GameEngine.Resources.InstantiateObject("Handle");
            GO.SetParent(newObj, GO.GetObject(this));
            GO.SetLayer(newObj, 8);
            GO.SetEnabled(newObj, pointsShown);
            points.Add(newObj);
        }
        for (int i = 0; i < positions.Count; i++) {
            GO.SetPosition(points[i], positions[i]);
            var rotation = rotations != null && i < rotations.Count ? rotations[i] : GameEngine.Vector2.zero;
            GetHandle(points[i]).curveRotation = ClampRotation(rotation);
        }
        generator.lr.enabled = IsLineShown();
        MarkEditedEnd();
    }

    public void RemoveControlPoints(List<PhysicsGameObject> toRemove) {
        History.UndoManager.Touch(this);
        foreach (var point in toRemove) {
            if (points.Count <= 2 || !points.Remove(point)) continue;
            GO.Destroy(point);
        }
        MarkEditedEnd();
    }

    void UpdateCurve() {
        if (points.Count == 0) return;
        if (instanceState.Bool("project") || instanceState.Bool("projectAll")) {
            if (projectedTerrainVersion != GameEngine.Terrain.HeightmapVersion || projectedPoints.Count != points.Count) {
                projectedPoints.Clear();
                projectedTerrainVersion = GameEngine.Terrain.HeightmapVersion;
            }
            foreach (var point in points) {
                var position = GO.GetPosition(point);
                if (projectedPoints.TryGetValue(point, out var projected) && position == projected) continue;
                projected = GeometryHelper.ProjectPoint(position);
                if (position != projected) GO.SetPosition(point, projected);
                projectedPoints[point] = projected;
            }
        } else {
            projectedPoints.Clear();
        }
        cps.Clear();
        start = GO.GetPosition(points[0]);
        for (int i = 1; i < points.Count - 1; i++) {
            cps.Add(GO.GetPosition(points[i]));
        }
        end = GO.GetPosition(points[points.Count - 1]);
        ReadRotatedHandles();
        rots = GetPointRotations();
        seamlessEnds = GetSeamlessEnds();
    }

    //what the seamless intersections at the ends impose to them (from the other roads too)
    (Vector3? startTangent, Vector3? endTangent, Vector2 startRotation, Vector2 endRotation) GetSeamlessEnds() {
        var (startTangent, endTangent) = GetEndTangents();
        var rotations = GetEffectiveRotations();
        if (rotations.Count == 0) return (startTangent, endTangent, GameEngine.Vector2.zero, GameEngine.Vector2.zero);
        return (startTangent, endTangent, rotations[0], rotations[rotations.Count - 1]);
    }

    float GetLineLength() {
        var curPoint = points[0];
        var dist = 0.0f;
        foreach (var point in points) {
            dist += GameEngine.Vector3.Distance(GO.GetPosition(point), GO.GetPosition(curPoint));
            curPoint = point;
        }
        return dist;
    }

    public GeometryHelper.CurveType GetCurveType() {
        return (GeometryHelper.CurveType)instanceState.Int("curveType");
    }

    public int GetStateSegments() {
        return instanceState.Int("segments", 2);
    }

    public Vector3 GetStandardVec3(string name) {
        return curType.GetStandardVec3(name, variableContainer);
    }

    public Vector2 GetStandardVec2(string name) {
        return curType.GetStandardVec2(name, variableContainer);
    }

    public float GetStandardFloat(string name) {
        return curType.GetStandardFloat(name, variableContainer);
    }

    public bool GetStandardBool(string name) {
        return curType.GetStandardBool(name, variableContainer);
    }

    public string GetStandardString(string name) {
        return curType.GetStandardString(name, state);
    }

    public int GetSegments() {
        //the generator needs at least two segments, even while the road has not been placed yet
        if (points.Count < 2) return 2;
        if (GetCurveType() == GeometryHelper.CurveType.LowPoly) return points.Count;
        var canBeSimplified = GetStandardBool("canBeSimplified");
        if ((int)GetCurveType() < 3 && !instanceState.Bool("projectAll") && points.Count <= 2 && canBeSimplified) return 2;
        if (instanceState.Bool("segmentsPer100m")) {
            var length = GetLineLength();
            return Mathf.Max(2, (int)(GetStateSegments() * length / 100));
        }
        else return GetStateSegments() + 1;
    }

    public float CurveParameter(int segment, float fraction) {
        if (curveParameters.Count == curvePoints.Count && segment >= 0 && segment + 1 < curveParameters.Count)
            return Mathf.Lerp(curveParameters[segment], curveParameters[segment+1], fraction);
        return (segment + fraction) / System.Math.Max(1, curvePoints.Count-1);
    }

    public void RebuildLine() {
        ReloadType();
        curvePoints.Clear();
        var segments = GetSegments();
        var (evalCps, _) = GetEvaluatedControlPoints(start, cps, end, null);
        var (startTangent, endTangent) = GetEndTangents();
        var controls = new List<Vector3> { start }; controls.AddRange(evalCps); controls.Add(end);
        customCurve = SplineCurves.ForRoad(curType.typeData.settings, state, instanceState, controls, startTangent, endTangent);
        curveParameters.Clear();
        if (customCurve != null) {
            var samples = customCurve.Sample(segments-1);
            curvePoints.AddRange(samples.points); curveParameters.AddRange(samples.parameters);
            if (instanceState.Bool("project") || instanceState.Bool("projectAll")) for (int i = 0; i < curvePoints.Count; i++) curvePoints[i] = GeometryHelper.ProjectPoint(curvePoints[i]);
        }
        for (int i = 0; customCurve == null && i < segments; i++) {
            curveParameters.Add(i / (segments-1.0f));
            var hermiteTension = instanceState.Float("hermiteTension", 0.5f);
            var subEq = instanceState.Bool("subdivideEqually");
            var pos = GeometryHelper.GetPointOnCurve(start, evalCps, end, i / (segments - 1.0f), i, GetCurveType(), hermiteTension, subEq, startTangent, endTangent);
            if (instanceState.Bool("project") || instanceState.Bool("projectAll")) pos = GeometryHelper.ProjectPoint(pos);
            curvePoints.Add(pos);
        }
        if (instanceState.Int("lpf") > 0) curvePoints = GeometryHelper.LowPassFilter(curvePoints, instanceState.Int("lpf"), segments);
        forceRemesh = true;
        RebuildIntersections();
    }

    public CityElements.Types.Runtime.RoadType GetRoadType() {
        var dict = CityElements.Types.Parsers.TypeParser.GetRoadTypes();
        return dict[state.Str("type", null)];
    }

    void ReloadType() {
        var type = GetRoadType();
        if (!instanceState.properties.ContainsKey("curveType")) instanceState.SetInt("curveType", type.typeData.settings.defaultCurveType);
        if (type != curType) {
            if (curType != null) EnforceCurveType();
            variableContainer = GetRoadType().variableContainer.GetClone();
            curType = type;
        }
        curType.FillInitialVariables(variableContainer, state, instanceState, runtimeState, 0.0f, 0);
    }

    public void RebuildMesh() {
        //extra info in runtimeState
        runtimeState.SetBool("hasStartIntersection", startIntersection != null);
        runtimeState.SetBool("hasEndIntersection", endIntersection != null);
        runtimeState.SetVector3("startIntersectionPosition", startIntersection != null ? GO.GetPosition(startIntersection.point) : GameEngine.Vector3.zero);
        runtimeState.SetVector3("endIntersectionPosition", endIntersection != null ? GO.GetPosition(endIntersection.point) : GameEngine.Vector3.zero);
        runtimeState.SetFloat("startIntersectionNumberOfRoads", startIntersection != null ? startIntersection.roads.Count : 0);
        runtimeState.SetFloat("endIntersectionNumberOfRoads", endIntersection != null ? endIntersection.roads.Count : 0);
        runtimeState.SetVector3("startDir", curvePoints.Count > 1 ? GameEngine.Vector3.Normalize(curvePoints[1] - curvePoints[0]) : GameEngine.Vector3.zero);
        runtimeState.SetVector3("endDir", curvePoints.Count > 1 ? GameEngine.Vector3.Normalize(curvePoints[curvePoints.Count - 1] - curvePoints[curvePoints.Count - 2]) : GameEngine.Vector3.zero);

        generator.state = state;
        generator.instanceState = instanceState;
        generator.runtimeState = runtimeState;
        generator.curType = GetRoadType();
        generator.hasStartIntersection = startIntersection != null;
        generator.hasEndIntersection = endIntersection != null;
        generator.segments = GetSegments();
        generator.cps = new List<Vector3>(cps);
        generator.cpRotations = GetEffectiveRotations();
        generator.start = start;
        generator.end = end;
        generator.valid = points.Count > 1;
        generator.startIntersectionCenter = null;
        generator.endIntersectionCenter = null;
        (generator.startTangent, generator.endTangent) = GetEndTangents();
        (generator.cps, generator.cpRotations) = GetEvaluatedControlPoints(start, generator.cps, end, generator.cpRotations);

        //the ends on a seamless intersection are on its point, their sections along the direction of the joint
        if (startIntersection != null && !startIntersection.IsSeamless()) {
            var dir = curvePoints[1] - curvePoints[0];
            dir = new Vector3(dir[0], 0, dir[2]);
            var index = startIntersection.roads.IndexOf(this);
            generator.start += GameEngine.Vector3.Normalize(dir) * startIntersection.sizes[index];
            var height = startIntersection.GetConnectionHeight(index);
            if (height != 0) generator.start += GameEngine.Vector3.up * height;
            generator.startIntersectionCenter = GO.GetPosition(startIntersection.point);
        }
        if (endIntersection != null && !endIntersection.IsSeamless()) {
            var dir = curvePoints[curvePoints.Count - 2] - curvePoints[curvePoints.Count - 1];
            dir = new Vector3(dir[0], 0, dir[2]);
            var index = endIntersection.roads.IndexOf(this);
            generator.end += GameEngine.Vector3.Normalize(dir) * endIntersection.sizes[index];
            var height = endIntersection.GetConnectionHeight(index);
            if (height != 0) generator.end += GameEngine.Vector3.up * height;
            generator.endIntersectionCenter = GO.GetPosition(endIntersection.point);
        }

        generator.Rebuild();
        RebuildExtras();

        //for terrain
        var startConns = new List<object>();
        var endConns = new List<object>();
        for (int i = 0; i < generator.sidePoints.Count; i++) {
            startConns.Add(startIntersection);
            endConns.Add(endIntersection);
        }
        var centerLines = new List<List<Vector3>>();
        for (int i = 0; i < generator.sidePoints.Count; i++) {
            centerLines.Add(generator.GetCurvePoints());
        }
        anchorManager.Update(GO.GetObject(this), generator.sidePoints, startConns, endConns, centerLines);
        if (curvePoints.Count > 1) anchorManager.UpdateRoadEnds(GO.GetObject(this), generator.start, curvePoints[1], generator.end, curvePoints[curvePoints.Count - 2]);
        splitLine.MarkDirty();
        OrientHandles();
        EnlargeEndsOnIntersections();

        UpdateOlds();
    }

    //the extras of the type (see ElementExtras), made after the mesh: their functions can read the lanes and the sections,
    //and the intersections with their roads (as they were last built: a change of an intersection rebuilds its roads)
    void RebuildExtras() {
        //the terrain stamp too (see TerrainConformer), with the variables as the mesh was built
        terrainStamp = ghost ? null : generator.curType?.terrainStamp?.Evaluate(generator.subGen.variableContainer);
        terrainStampVersion++;
        generator.extras.Rebuild(generator.curType?.extras, generator.subGen.variableContainer, state, () => {
            var ctx = new Lua.LuaTable();
            ctx["typeName"] = state.Str("type", "");
            ctx["name"] = GO.GetName(this);
            ctx["parameters"] = PropPlacerGeometry.StateTable(state);
            ctx["instanceParameters"] = PropPlacerGeometry.StateTable(instanceState);
            ctx["road"] = GetScriptContext();
            ctx["center"] = CustomElements.CustomElementScripting.List(generator.GetCurvePoints());
            ctx["sections"] = generator.SectionsTable();
            ctx["lanes"] = generator.LanesTable();
            return ctx;
        }, GO.GetName(this));
    }

    void RebuildIntersections() {
        if (startIntersection != null) startIntersection.forceRemesh = true;
        if (endIntersection != null) endIntersection.forceRemesh = true;
    }

    bool DidRoadChange() {
        var intersections = new List<Vector3>();
        if (startIntersection != null) intersections.Add(GO.GetPosition(startIntersection.point));
        if (endIntersection != null) intersections.Add(GO.GetPosition(endIntersection.point));
        if (old_intersections.Count != intersections.Count) return true;
        if (cps.Count != old_cps.Count) return true;
        for (int i = 0; i < cps.Count; i++) {
            if (!GeometryHelper.AreVectorsEqual(cps[i], old_cps[i])) return true;
        }
        if (rots.Count != old_rots.Count) return true;
        for (int i = 0; i < rots.Count; i++) {
            if (rots[i] != old_rots[i]) return true;
        }
        if (seamlessEnds != old_seamlessEnds) return true;
        if (!GeometryHelper.AreVectorsEqual(start, old_start)) return true;
        if (!GeometryHelper.AreVectorsEqual(end, old_end)) return true;
        if (state.HasChanged()) return true;
        if (instanceState.HasChanged()) return true;
        return false;
    }

    void UpdateOlds() {
        old_cps = new List<Vector3>(cps);
        old_rots = new List<Vector2>(rots);
        old_seamlessEnds = seamlessEnds;
        old_intersections = new List<Vector3>();
        if (startIntersection != null) old_intersections.Add(GO.GetPosition(startIntersection.point));
        if (endIntersection != null) old_intersections.Add(GO.GetPosition(endIntersection.point));
        old_start = start;
        old_end = end;
        state.FlagAsUnchanged();
        instanceState.FlagAsUnchanged();
    }

    public float GetCrosswalkSize(Intersection intersection) {
        return intersection == startIntersection ? state.Float("startCrosswalkSize", 1.0f) : state.Float("endCrosswalkSize", 1.0f);
    }

    public string GetIntersectionTexture(Intersection intersection) {
        return intersection == startIntersection ? state.Str("startIntersectionTexture", "") : state.Str("endIntersectionTexture", "");
    }

    public float GetIntersectionAdd(Intersection intersection) {
        return intersection == startIntersection ? state.Float("startIntersectionAdd") : state.Float("endIntersectionAdd");
    }

    //the height of the end on an intersection relative to the intersection point (added to the automatic one if set)
    public float GetConnectionHeight(Intersection intersection) {
        return intersection == startIntersection ? instanceState.Float("startConnectionHeight") : instanceState.Float("endConnectionHeight");
    }

    //whether the end on an intersection takes the height of the other roads there
    public bool IsConnectionHeightAuto(Intersection intersection) {
        return intersection == startIntersection ? instanceState.Bool("startConnectionHeightAuto") : instanceState.Bool("endConnectionHeightAuto");
    }

    public void UpdateLine() {
        if (generator == null) return;
        UpdateCurve();
        if (DidRoadChange()) RebuildLine();
    }

    public void SetGhost(bool value) {
        History.UndoManager.Touch(this);
        ghost = value;
        ApplyGhost();
    }

    //the line of the road: while it's active, and always for a road without geometry (the line is all that shows it)
    bool IsLineShown() {
        return points.Count > 0 && (activeSelf || (!ghost && IsGeometryless()));
    }

    public void ApplyGhost() {
        if (generator == null || GO.IsNull(generator)) return;
        if (generator.mr != null) generator.mr.Visible = !ghost;
        if (generator.lr != null) generator.lr.enabled = IsLineShown();
        generator.CollisionLayer = ghost ? 0u : 1u << 7;
        if (generator.propsContainer != null) GO.SetEnabled(generator.propsContainer, !ghost);
        generator.extras?.SetVisible(!ghost);
    }

    public int UpdateMesh() {
        if (forceRemesh) {
            RebuildMesh();
            ApplyGhost();
            forceRemesh = false;
            repositionObjects = true;
            return 1;
        }
        return 0;
    }

    private bool hasRuntimeTypeActive() {
        return generator != null && generator.curType != null;
    }

    public Vector3 GetRuntimeVec3(string variable) {
        if (hasRuntimeTypeActive() && generator.curType.vector3Definitions.ContainsKey(variable)) {
            return generator.curType.vector3Definitions[variable].GetValue(generator.subGen.variableContainer);
        }
        else {
            return GameEngine.Vector3.zero;
        }
    }

    public Vector2 GetRuntimeVec2(string variable) {
        if (hasRuntimeTypeActive() && generator.curType.vector2Definitions.ContainsKey(variable)) {
            return generator.curType.vector2Definitions[variable].GetValue(generator.subGen.variableContainer);
        }
        else {
            return GameEngine.Vector2.zero;
        }
    }

    public float GetRuntimeFloat(string variable) {
        if (hasRuntimeTypeActive() && generator.curType.numberDefinitions.ContainsKey(variable)) {
            return generator.curType.numberDefinitions[variable].GetValue(generator.subGen.variableContainer);
        }
        else {
            return 0f;
        }
    }

    public bool GetRuntimeBool(string variable) {
        if (hasRuntimeTypeActive() && generator != null && generator.curType.boolDefinitions.ContainsKey(variable)) {
            return generator.curType.boolDefinitions[variable].GetValue(generator.subGen.variableContainer);
        }
        else {
            return false;
        }
    }

    // Parametric objects

    public override RC.VariableContainer GetParametricObjectVariableContainer() {
        return generator.subGen.variableContainer;
    }

    public override ObjectState GetContainerStateForParametricObjects() {
        return state;
    }

    public override ObjectState[] GetContainerStateArrayForParametricObjects() {
        return new ObjectState[] { state, instanceState, runtimeState };
    }

    public override CityElements.Types.Runtime.RuntimeType<CityElements.Types.RoadType> GetRuntimeType() {
        return generator.curType;
    }

    public Lua.LuaValue GetScriptContext() {
        scriptContext ??= new RoadScriptContext(this);
        return scriptContext;
    }
}
