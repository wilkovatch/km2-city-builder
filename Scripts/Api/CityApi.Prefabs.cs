using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;

namespace Api {
    //Prefabs: groups of elements captured with the links between them and placed again as new elements (see
    //Operations.Prefabs), as the copy and paste of the editor
    public partial class CityApi {
        [ApiMethod("prefab.capture", "Captures the elements (of any kind, as elements.transform) as a prefab, as Edit->Copy: with them come the contents of the custom elements and the ghosts they replace, the intersections whose roads are all among them, and their terrain points. An intersection without roads among them is left out. The links to the other elements are cut (a road end on an intersection becomes free, a point on an anchor, a segment or another point becomes free where it is, a reference or a container becomes empty). Returns the prefab (core, coreFeatureVersion, pivot: the center of its bounds on the ground, size, cutLinks: the number of links cut, outlines: its footprint around the pivot, city: the elements, in the format of the city files) for prefab.place")]
        public JObject CapturePrefab(List<ElementRef> elements) {
            RequireCity();
            return Operations.Prefabs.Capture(M, ResolveGroup(elements)).ToJson();
        }

        [ApiMethod("prefab.place", "Places a prefab of prefab.capture (made for the core and the version of the core of the city) as new elements, as Edit->Paste: its pivot goes to the position (projected on the ground with onGround), rotated by rotation (degrees around the vertical axis, positive to the right). The numbered names (\"Road 3\") continue the numbers of the city. Returns the ids of the elements created (without their terrain points), in the order of the arrays of the prefab")]
        public List<int> PlacePrefab(JObject prefab, Vector3 position, float rotation = 0, bool onGround = false) {
            if (prefab == null) throw ApiException.InvalidParam("missing prefab");
            Operations.Prefab p;
            try {
                p = Operations.Prefab.FromJson(prefab);
            } catch (System.Exception e) {
                throw ApiException.InvalidValue("invalid prefab: " + e.Message);
            }
            RequireCity();
            switch (Operations.Prefabs.GetPlaceError(p)) {
                case Operations.Prefabs.PlaceError.Empty: throw ApiException.InvalidOperation("the prefab is empty");
                case Operations.Prefabs.PlaceError.OtherCore: throw ApiException.InvalidOperation("the prefab is for the core " + p.core);
                case Operations.Prefabs.PlaceError.NewerCore: throw ApiException.InvalidOperation("the prefab was made with a newer version of the core");
                case Operations.Prefabs.PlaceError.OlderCore: throw ApiException.InvalidOperation("the prefab was made with an older version of the core");
            }
            return ApplyChange("place prefab", () => {
                var target = onGround ? GeometryHelper.ProjectPoint(position) : position;
                return Operations.Prefabs.Place(M, p, target, rotation).ConvertAll(IdOf);
            });
        }

        [ApiMethod("elements.duplicate", "Copies the elements as prefab.capture and places the copy at once, moved by the offset and rotated by rotation (degrees around the vertical axis, positive to the right) around the center of the elements on the ground. Returns the ids of the elements created (without their terrain points)")]
        public List<int> DuplicateElements(List<ElementRef> elements, Vector3? offset = null, float rotation = 0) {
            return ApplyChange("duplicate", () => {
                var group = ResolveGroup(elements);
                return Operations.Prefabs.Duplicate(M, group, offset ?? Vector3.Zero, rotation).ConvertAll(IdOf);
            });
        }
    }
}
