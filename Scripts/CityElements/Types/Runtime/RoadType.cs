using System.Collections;
using System.Collections.Generic;
using RC = RuntimeCalculator;
using CityElements.Types.Runtime.RoadLikeType;
using Godot;

namespace CityElements.Types.Runtime {
    public class RoadType: RoadLikeType<Types.RoadType> {
        public List<string> widths;
        public Vector3Array endAnchorsCalculators;
        public readonly Lua.LuaFunction postProcessFunction; //the post-process pass of the sections (null if the type has none)
        public readonly RC.Scripting.LuaScriptHost postProcessHost; //the host of that function
        public readonly ExtrasType extras; //null if the type has none
        public readonly TerrainStampType terrainStamp; //null if the type doesn't stamp the terrain

        internal static (List<string> floatVars, List<string> vec2Vars, List<string> vec3Vars) GetVarLists(Types.RoadType type) {
            var floatVars = new List<string>() {
                "z", "totalLength", "segment", "segments",
                "throughIntersection", "startCrosswalkSize", "endCrosswalkSize",
                "hasStartIntersection", "hasEndIntersection",
                "startIntersectionNumberOfRoads", "endIntersectionNumberOfRoads"
            };
            var vec2Vars = new List<string>();
            var vec3Vars = new List<string>() {
                "localUp", "localRight", "localForward",
                "worldUp", "worldRight", "worldForward",
                "localUp0", "localRight0", "localForward0",
                "localUp1", "localRight1", "localForward1",
                "startIntersectionPosition", "endIntersectionPosition",
                "startDir", "endDir"
            };
            for (int i = 0; i < (type.settings.sectionVertices?.Length ?? 0); i++) {
                //for use in the spline
                floatVars.Add("x" + i);
                floatVars.Add("absX" + i);
                floatVars.Add("absY" + i);
                floatVars.Add("absZ" + i);
                vec3Vars.Add("v" + i);

                //for use in late definitions
                floatVars.Add("x" + i + "_0");
                floatVars.Add("x" + i + "_1");
                floatVars.Add("absX" + i + "_0");
                floatVars.Add("absX" + i + "_1");
                floatVars.Add("absY" + i + "_0");
                floatVars.Add("absY" + i + "_1");
                floatVars.Add("absZ" + i + "_0");
                floatVars.Add("absZ" + i + "_1");
                vec3Vars.Add("v" + i + "_0");
                vec3Vars.Add("v" + i + "_1");
            }
            return (floatVars, vec2Vars, vec3Vars);
        }

        static (SubObjectWithLocalDefinitions obj, string condition)[] GetComponents(RoadComponent[] components, ComponentInfo[] infos) {
            var res = new (SubObjectWithLocalDefinitions obj, string condition)[components.Length];
            for (int i= 0; i < components.Length; i++) {
                res[i] = (components[i], infos[i].condition);
            }
            return res;
        }

        //scriptHost: the host of the post-process script (by default the one of the core; the tests use their own)
        public RoadType(Types.RoadType type, string name, bool customElement = false, RC.Scripting.LuaScriptHost scriptHost = null) : base(type, type.parameters, GetComponents(type.components, type.settings.components), GetVarLists(type), name, customElement ? "customElements" : "roads") {
            SplineCurves.ValidateSettings(type.settings);
            type.settings.sectionVertices ??= new object[0];
            AddBuiltInBools("throughIntersection", "hasStartIntersection", "hasEndIntersection");
            anchorsCalculators = new Vector3Array(type.settings.anchors ?? new object[0]);
            endAnchorsCalculators = new Vector3Array(type.settings.endAnchors ?? new object[0]);
            if (type.settings.trafficTypes != null) trafficTypes = RoadLikeType.TrafficType.GetArray(type.settings.trafficTypes);
            if (type.settings.trafficLanes != null) trafficLanes = TrafficLaneContainer.GetArray(type.settings.trafficLanes);
            if (type.settings.propsLines != null) propLines = RoadLikeType.PropLine.GetArray(type.settings.propsLines);

            for (int i = 0; i < type.components.Length; i++) {
                var component = type.components[i];
                var info = type.settings.components[i];
                componentMeshes.Add(new ComponentMeshCalculatorContainer(info.name, component));
            }
            segmentVerticesCalculators = new NumberArray(type.settings.sectionVertices);
            if (type.settings.widths != null) widths = new List<string>(type.settings.widths);
            if (type.settings.postProcess != null) {
                postProcessHost = scriptHost ?? RC.Scripting.LuaScriptHost.Get();
                postProcessFunction = postProcessHost.Resolve(type.settings.postProcess);
            }
            SetIndices();
            extras = ExtrasType.Create(type.settings.extras, variableContainer, scriptHost);
            terrainStamp = TerrainStampType.Create(type.settings.terrainStamp, variableContainer);
        }

        float GetLowpolyCurveMult(int i, List<Vector3> curvePoints) {
            if (curvePoints.Count < 3 || i <= 0 || i >= curvePoints.Count - 1) return 1.0f;
            var pos = curvePoints[i];
            var pos0 = curvePoints[i - 1];
            var pos1 = curvePoints[i + 1];
            var ang = 180.0f - GameEngine.Vector3.Angle(pos0 - pos, pos1 - pos);
            return 1.0f / Mathf.Cos(ang * 0.5f * GameEngine.Math.deg2rad);
        }

        protected void SetIndices() {
            SetBaseIndices();
            var vc = variableContainer;
            segmentVerticesCalculators.SetIndices(vc);
            anchorsCalculators.SetIndices(vc);
            endAnchorsCalculators.SetIndices(vc);
            if (trafficLanes != null) foreach (var tl in trafficLanes) tl.SetIndices(vc);
            if (propLines != null) foreach (var pl in propLines) pl.SetIndices(vc);
            for (int c = 0; c < typeData.components.Length; c++) {
                var compMesh = componentMeshes[c];
                var vars = variableContainer; //was c
                compMesh.SetIndices(vars);
            }
        }

        public void FillInitialVariables(RC.VariableContainer variableContainer, ObjectState state, ObjectState instanceState, ObjectState runtimeState, float totalLength, int segments) {
            FillVector3(variableContainer, "worldUp", GameEngine.Vector3.up);
            FillVector3(variableContainer, "worldRight", GameEngine.Vector3.right);
            FillVector3(variableContainer, "worldForward", GameEngine.Vector3.forward);
            FillFloat(variableContainer, "totalLength", totalLength);
            FillFloat(variableContainer, "segments", segments);
            var floatVars = new List<string>() {
                "startCrosswalkSize", "endCrosswalkSize"
            };
            foreach (var variable in floatVars) {
                FillFloat(variableContainer, variable, state.Float(variable));
            }

            if (runtimeState != null) {
                //runtime variables (not saved)
                var runtimeBoolVars = new List<string>() {
                    "throughIntersection", "hasStartIntersection", "hasEndIntersection"
                };
                foreach (var variable in runtimeBoolVars) {
                    FillFloat(variableContainer, variable, runtimeState.Bool(variable) ? 1.0f : 0.0f);
                }
                var runtimeFloatVars = new List<string>() {
                    "startIntersectionNumberOfRoads", "endIntersectionNumberOfRoads"
                };
                foreach (var variable in runtimeFloatVars) {
                    FillFloat(variableContainer, variable, runtimeState.Float(variable));
                }
                var runtimeVec3Vars = new List<string>() {
                    "startIntersectionPosition", "endIntersectionPosition", "startDir", "endDir",
                };
                foreach (var variable in runtimeVec3Vars) {
                    FillVector3(variableContainer, variable, runtimeState.Vector3(variable));
                }
            }
            FillBaseInitialVariables(variableContainer, state, instanceState, runtimeState);
        }

        public GeometryHelper.CurveType GetCurveType(ObjectState instanceState) {
            return (GeometryHelper.CurveType)instanceState.Int("curveType");
        }

        public virtual bool NeedsLowPolyFix(ObjectState instanceState, int segments) {
            return segments > 2 && (GetCurveType(instanceState) == GeometryHelper.CurveType.LowPoly || instanceState.Bool("adjustLowPolyWidth"));
        }

        public override void FillInitialSegmentVariables(RC.VariableContainer variableContainer, Vector3 right0, Vector3 right1, Vector3 up0, Vector3 up1,
            Vector3[] section0, Vector3[] section1) {
            var fwd0 = GameEngine.Vector3.Normalize(GameEngine.Vector3.Cross(up0, right0)); //check if actually reversed
            FillVector3(variableContainer, "localUp0", up0);
            FillVector3(variableContainer, "localRight0", right0);
            FillVector3(variableContainer, "localForward0", fwd0);
            var fwd1 = GameEngine.Vector3.Normalize(GameEngine.Vector3.Cross(up1, right1)); //check if actually reversed
            FillVector3(variableContainer, "localUp1", up1);
            FillVector3(variableContainer, "localRight1", right1);
            FillVector3(variableContainer, "localForward1", fwd1);
            for (int i = 0; i < section0.Length; i++) {
                FillVector3(variableContainer, "v" + i + "_0", section0[i]);
                FillVector3(variableContainer, "v" + i + "_1", section1[i]);
            }
        }

        public override void FillSegmentVariables(RC.VariableContainer variableContainer, ObjectState state, ObjectState instanceState, Vector3 pos,
            Vector3 curSectionRight, Vector3 curSectionUp, float z, float ground, int section, Vector3[] sectionVertices, List<Vector3> curvePoints, int segments) {

            //the up vector is not vertical where the control points roll the sections
            var fwd = GameEngine.Vector3.Normalize(GameEngine.Vector3.Cross(curSectionUp, curSectionRight)); //check if actually reversed
            FillVector3(variableContainer, "localUp", curSectionUp);
            FillVector3(variableContainer, "localRight", curSectionRight);
            FillVector3(variableContainer, "localForward", fwd);
            FillFloat(variableContainer, "z", z);
            FillFloat(variableContainer, "segment", section);
            for (int i = 0; i < sectionVertices.Length; i++) {
                FillFloat(variableContainer, "x" + i, GameEngine.Vector3.Magnitude(sectionVertices[i] - pos));
                FillVector3(variableContainer, "v" + i, sectionVertices[i]);
                FillFloat(variableContainer, "absX" + i, sectionVertices[i][0]);
                FillFloat(variableContainer, "absY" + i, sectionVertices[i][1]);
                FillFloat(variableContainer, "absZ" + i, sectionVertices[i][2]);
            }
            if (NeedsLowPolyFix(instanceState, segments)) {
                var loyPolyAdjust = GetLowpolyCurveMult(section - 1, curvePoints);
                foreach (var param in typeData.parameters.parameters) {
                    if ((param.type == "float") && widths.Contains(param.fullName())) {
                        var realState = param.instanceSpecific ? instanceState : state;
                        FillFloat(variableContainer, param.fullName(), realState.Float(param.fullName()) * loyPolyAdjust);
                    }
                }
                FillStaticDefinitionVariables(variableContainer); //adjusted widths can alter the result
            }
            FillBaseIterationVariables(variableContainer);
        }

        public void FillCommonLateVariables(RC.VariableContainer variableContainer, Vector3 startPos, Vector3 endPos, Vector3[] startSectionVertices, Vector3[] endSectionVertices) {
            var sides = new List<(Vector3 pos, Vector3[] sectionVertices, string idx)>() {
                (startPos, startSectionVertices, "0"),
                (endPos, endSectionVertices, "1"),
            };
            foreach (var side in sides) {
                for (int i = 0; i < side.sectionVertices.Length; i++) {
                    FillFloat(variableContainer, "x" + i + "_" + side.idx, GameEngine.Vector3.Magnitude(side.sectionVertices[i] - side.pos));
                    FillVector3(variableContainer, "v" + i + "_" + side.idx, side.sectionVertices[i]);
                    FillFloat(variableContainer, "absX" + i + "_" + side.idx, side.sectionVertices[i][0]);
                    FillFloat(variableContainer, "absY" + i + "_" + side.idx, side.sectionVertices[i][1]);
                    FillFloat(variableContainer, "absZ" + i + "_" + side.idx, side.sectionVertices[i][2]);
                }
            }
            FillBaseLateVariables(variableContainer, "common");
        }

        public override RoadComponent[] GetComponents() {
            return typeData.components;
        }

        public override Dictionary<string, int[]> GetTexturesMapping() {
            return typeData.settings.texturesMapping;
        }

        // Types can differ in their parameters: a standard getter (or the definition it points to) missing from this
        // type is ignored and yields the default value, like a missing state property. Reported once per getter.
        HashSet<string> reportedMissingGetters = new HashSet<string>();

        bool TryGetRealName(string name, out string realName) {
            realName = null;
            var getters = typeData.settings.getters;
            if (getters != null && getters.TryGetValue(name, out realName)) return true;
            ReportMissingGetter(name, "getter not defined");
            return false;
        }

        bool TryGetDefinition<D>(string name, Dictionary<string, D> definitions, out D definition) {
            definition = default;
            if (!TryGetRealName(name, out var realName)) return false;
            if (definitions.TryGetValue(realName, out definition)) return true;
            ReportMissingGetter(name, "variable '" + realName + "' not defined");
            return false;
        }

        void ReportMissingGetter(string name, string reason) {
            if (reportedMissingGetters.Add(name)) GameEngine.LogWarning("Road type '" + this.name + "': standard getter '" + name + "' ignored (" + reason + ")");
        }

        public Vector3 GetStandardVec3(string name, RC.VariableContainer variableContainer) {
            return TryGetDefinition(name, vector3Definitions, out var definition) ? definition.GetValue(variableContainer) : default;
        }

        public Vector2 GetStandardVec2(string name, RC.VariableContainer variableContainer) {
            return TryGetDefinition(name, vector2Definitions, out var definition) ? definition.GetValue(variableContainer) : default;
        }

        public float GetStandardFloat(string name, RC.VariableContainer variableContainer) {
            return TryGetDefinition(name, numberDefinitions, out var definition) ? definition.GetValue(variableContainer) : 0;
        }

        public bool GetStandardBool(string name, RC.VariableContainer variableContainer) {
            return TryGetDefinition(name, boolDefinitions, out var definition) && definition.GetValue(variableContainer);
        }

        public string GetStandardString(string name, ObjectState state) {
            return TryGetRealName(name, out var realName) ? state.Str(realName) : "";
        }
    }
}
