using System.Collections.Generic;
using Parameter = CityElements.Types.Parameter;

namespace Operations {
    //Editing of element states through the parameters defined by the core: array and custom city properties parameters,
    //types, and where each parameter is stored
    public static class States {
        //The value shown for a declared parameter in a list (null for unsupported types).
        public static string GetParameterLabel(ObjectState state, Parameter param) {
            if (state == null || param == null) return null;
            var key = param.fullName();
            switch (param.type) {
                case "bool": return state.Bool(key) ? "True" : "False";
                case "float": return state.Float(key).ToString();
                case "int": return state.Int(key).ToString();
                case "enum":
                    var index = state.Int(key);
                    return index >= 0 && index < (param.enumLabels?.Length ?? 0) ? param.enumLabels[index] : null;
                case "string":
                case "texture":
                case "mesh":
                case "terrainLayer":
                case "preset":
                case "file":
                case "folder": return state.Str(key);
                case "objectInstance":
                    //During initialization an object instance can still be a model path string.
                    return state.State(key)?.Str("meshPath") ?? state.Str(key);
                default: return null;
            }
        }

        //JSON numbers do not carry the float/int distinction used by ObjectState. Import against the schema,
        //including nested arrays and object transforms, before publishing the state to a live element.
        public static void Normalize(ObjectState state, Parameter[] parameters) {
            if (state == null) return;
            foreach (var p in parameters ?? new Parameter[0]) {
                var name = p.fullName();
                if (!state.properties.TryGetValue(name, out var value) || value == null) continue;
                if (p.type == "float") {
                    var number = System.Convert.ToSingle(value);
                    if (!float.IsFinite(number)) throw new System.ArgumentException("non-finite parameter " + name);
                    state.SetFloat(name, number);
                } else if (p.type == "int" || p.type == "enum") state.SetInt(name, System.Convert.ToInt32(value));
                else if (p.type == "array") {
                    foreach (var item in state.Array<ObjectState>(name) ?? new ObjectState[0]) Normalize(item, GetSubparams(p, item));
                } else if (p.type == "customCityProperties") Normalize(state.State(name), GetSubparams(p));
                else if (p.type == "objectInstance") {
                    var obj = state.State(name);
                    foreach (var key in new[] { "localPosition", "localRotation", "localScale" }) {
                        var vector = obj?.State(key);
                        if (vector == null) continue;
                        foreach (var axis in new[] { "x", "y", "z" }) {
                            if (vector.properties.TryGetValue(axis, out var component)) vector.SetFloat(axis, System.Convert.ToSingle(component));
                        }
                    }
                }
            }
        }
        //where a parameter of an element is stored: the instance specific ones are never part of presets
        public static string GetParameterPath(Parameter param, bool prependState = true) {
            return (prependState ? (param.instanceSpecific ? "instanceState." : "state.") : "") + "properties." + param.fullName();
        }

        //the parameters of the elements of an array parameter, or of a custom city properties parameter
        public static Parameter[] GetSubparams(Parameter param) {
            if (param.arrayProperties != null) {
                if (param.arrayProperties.customCityPropertiesType != null) {
                    return CityElements.Types.Parsers.TypeParser.GetCustomCityPropertiesTypes()[param.arrayProperties.customCityPropertiesType].parameters;
                }
                return param.arrayProperties.elementProperties;
            } else if (param.customCityPropertiesType != null) {
                return CityElements.Types.Parsers.TypeParser.GetCustomCityPropertiesTypes()[param.customCityPropertiesType].parameters;
            }
            GameEngine.LogWarning("invalid subparameters for parameter " + param.fullName());
            return null;
        }

        //the parameters of an element of an array parameter: an array of props has those of the type of each element
        public static Parameter[] GetSubparams(Parameter param, ObjectState element) {
            if (param.arrayProperties?.propsTypes == null) return GetSubparams(param);
            return Props.TypeOf(element)?.parameterContainer.parameters ?? new Parameter[0];
        }

        public static Parameter[] GetArrayProperties(CityElements.Types.ArrayProperties type) {
            if (type == null) return null;
            if (type.customCityPropertiesType != null) {
                return CityElements.Types.Parsers.TypeParser.GetCustomCityPropertiesTypes()[type.customCityPropertiesType].parameters;
            }
            return type.elementProperties;
        }

        //the name of the parameter used to label the elements of an array
        public static string GetArrayLabel(CityElements.Types.ArrayProperties type) {
            if (type == null) return null;
            if (type.customCityPropertiesType != null) {
                return CityElements.Types.Parsers.TypeParser.GetCustomCityPropertiesTypes()[type.customCityPropertiesType].label;
            }
            return type.elementLabel;
        }

        public static List<ObjectState> GetArray(ObjectState owner, Parameter param) {
            var arr = owner.Array<ObjectState>(param.fullName());
            return arr == null ? new List<ObjectState>() : new List<ObjectState>(arr);
        }

        static void SetArray(ObjectState owner, Parameter param, List<ObjectState> list) {
            owner.SetArray(param.fullName(), list.ToArray());
        }

        public static bool IsArrayFull(ObjectState owner, Parameter param) {
            var max = param.arrayProperties?.maxElements ?? 0;
            return max > 0 && GetArray(owner, param).Count >= max;
        }

        //adds an element with the default values of its parameters, returns its index
        public static int AddArrayElement(ObjectState owner, Parameter param) {
            var arr = GetArray(owner, param);
            var newObj = param.arrayProperties?.propsTypes?.Length > 0 ? Props.NewState(param.arrayProperties.propsTypes[0])
                : ObjectState.CreateFromDefaultProperties(GetArrayProperties(param.arrayProperties));
            var ctName = param.arrayProperties?.customCityPropertiesType;
            if (ctName != null && CityElements.Types.Parsers.TypeParser.GetCustomCityPropertiesTypes()[ctName].elementContainer != null) PropertyContainers.EnsureId(newObj);
            arr.Add(newObj);
            SetArray(owner, param, arr);
            return arr.Count - 1;
        }

        //the parametric object parameter of the elements of an array whose elements are only that (e.g. the points of a path), null otherwise
        public static Parameter GetSingleObjectInstanceSubparam(Parameter param) {
            if (param?.type != "array") return null;
            var subparams = GetSubparams(param);
            return subparams != null && subparams.Length == 1 && subparams[0].type == "objectInstance" ? subparams[0] : null;
        }

        //adds an element to an array of single parametric objects (see GetSingleObjectInstanceSubparam), with the object at
        //the position relative to its base (which is the origin for the objects of custom city properties), returns its index (-1 if not added)
        public static int AddArrayObjectAt(ObjectState owner, Parameter param, Godot.Vector3 localPosition) {
            var objParam = GetSingleObjectInstanceSubparam(param);
            if (objParam == null || IsArrayFull(owner, param)) return -1;
            var index = AddArrayElement(owner, param);
            var elem = GetArray(owner, param)[index];
            var objState = elem.State(objParam.fullName()) ?? new ObjectState();
            objState.SetVector3("localPosition", localPosition);
            elem.SetState(objParam.fullName(), objState);
            return index;
        }

        //adds a copy of the element at the end of the array
        public static bool CloneArrayElement(ObjectState owner, Parameter param, int i) {
            var arr = GetArray(owner, param);
            if (arr.Count == 0 || i < 0 || i >= arr.Count) {
                GameEngine.LogWarning("Unable to clone, array is empty");
                return false;
            }
            var copy = (ObjectState)arr[i].Clone();
            PropertyContainers.CloneContents(arr[i], copy);
            arr.Add(copy);
            SetArray(owner, param, arr);
            return true;
        }

        //swaps the element with the next one (positive) or the previous one
        public static bool ShiftArrayElement(ObjectState owner, Parameter param, int i, bool positive) {
            var arr = GetArray(owner, param);
            if (arr.Count == 0) {
                GameEngine.LogWarning("Unable to shift, array is empty");
                return false;
            }
            if (i < 0 || i >= arr.Count || (positive && i >= arr.Count - 1) || (!positive && i <= 0)) {
                GameEngine.LogWarning("Unable to shift");
                return false;
            }
            var shift = positive ? 1 : -1;
            var elem1 = arr[i];
            arr[i] = arr[i + shift];
            arr[i + shift] = elem1;
            SetArray(owner, param, arr);
            return true;
        }

        public static bool DeleteArrayElement(ObjectState owner, Parameter param, int i) {
            var arr = GetArray(owner, param);
            if (arr.Count == 0 || i < 0 || i >= arr.Count) {
                GameEngine.LogWarning("Unable to delete, array is empty");
                return false;
            }
            ArrayObject.PruneSelections(arr[i]);
            PropertyContainers.DeleteContents(arr[i]);
            arr.RemoveAt(i);
            SetArray(owner, param, arr);
            return true;
        }

        //the state of a custom city properties parameter, created empty if missing
        public static ObjectState EnsureCustomCityProperties(ObjectState owner, Parameter param) {
            var subObj = owner.State(param.fullName());
            if (subObj == null) {
                subObj = new ObjectState();
                owner.SetState(param.fullName(), subObj);
            }
            return subObj;
        }

        //changes the type, the other properties are kept (the missing ones read as defaults)
        public static void SetType(ObjectState state, string type) {
            state.SetStr("type", type);
        }

        //an element without a type gets the first one
        public static void EnsureType<T>(ObjectState state, Dictionary<string, T> types) {
            var cur = state.Str("type", null);
            if (!string.IsNullOrEmpty(cur)) return;
            foreach (var key in types.Keys) {
                state.SetStr("type", key);
                return;
            }
        }

        public static void FlagAsChanged(IObjectWithState obj) {
            obj?.GetState()?.FlagAsChanged();
        }

        //References: the value of a reference parameter is another element of the city, {"kind": ..., "id": ...} (the
        //registry id); referenceTypes lists the kinds it accepts (road, intersection, customElement, customElement/<type>...)

        //whether a reference parameter of the owner can reference the element (not itself, a ghost or a deleted element); the
        //owner of the controls of a custom element (see PointTargets) only if all the controls are on its targets
        public static bool AcceptsReference(Parameter param, object owner, object element) {
            if (!AcceptsReferenceKind(param, owner, element)) return false;
            if (owner is CustomElement custom && PointTargets.OwnerParameter(custom.GetCustomElementType())?.fullName() == param.fullName()) return PointTargets.AcceptsOwner(custom, element);
            return true;
        }

        //the element is of a kind the parameter accepts (not the owner itself, a ghost or a deleted element)
        public static bool AcceptsReferenceKind(Parameter param, object owner, object element) {
            var kind = History.ElementSnapshot.ReferenceKind(element);
            if (kind == null || element == owner || CustomElements.IsGhost(element) || IsDeleted(element)) return false;
            if (param.referenceTypes == null || param.referenceTypes.Length == 0) return true;
            var type = element is CustomElement customElement ? customElement.TypeName : null;
            foreach (var t in param.referenceTypes) {
                if (t == kind || (type != null && t == kind + "/" + type)) return true;
            }
            return false;
        }

        public static ObjectState MakeReference(object element) {
            var reference = new ObjectState();
            reference.SetStr("kind", History.ElementSnapshot.ReferenceKind(element));
            reference.SetInt("id", History.ElementRegistry.GetId(element));
            return reference;
        }

        //the element of a reference (null if none, or if it was deleted)
        public static object ResolveReference(ObjectState reference) {
            if (reference == null) return null;
            var element = History.UndoManager.GetAliveElement(reference.Int("id", -1));
            return element == null || IsDeleted(element) ? null : element;
        }

        static bool IsDeleted(object element) {
            switch (element) {
                case Road road: return road.deleted;
                case Intersection intersection: return intersection.IsDeleted();
                case TerrainPatch patch: return patch.IsDeleted();
                case BuildingLine line: return line.IsDeleted();
                case PolygonalBuilding building: return building.IsDeleted();
                case CustomElement customElement: return customElement.IsDeleted();
                default: return false;
            }
        }
    }
}
