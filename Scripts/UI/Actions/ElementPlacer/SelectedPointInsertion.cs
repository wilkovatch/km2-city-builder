using System.Collections.Generic;
using Godot;
using GS = GameEngine.Scriptable;
using RaycastHit = GameEngine.Raycast.RaycastHit;

namespace ElementPlacer {
    //The "add before/after selected" modes of the placers of elements made of an ordered list of terrain points (perimeters,
    //building lines and outlines): the points of the element aren't moveable in a placement mode, so the gizmo can't select
    //them, and the placer keeps the selected point itself. It is the point selected with the gizmo when the mode starts, then
    //the point of the element clicked, then each new point (the clicks add a chain of points in order); it is highlighted
    public class SelectedPointInsertion {
        TerrainPoint point;

        public TerrainPoint Point => point;

        //every frame: active: the mode is on, points: the ordered points of the edited element (null if none)
        public void Update(bool active, List<TerrainPoint> points) {
            if (!active || points == null) {
                Set(null);
                return;
            }
            if (point != null && (point.IsDeleted() || !points.Contains(point))) Set(null);
            if (point == null) {
                var target = GameEngine.Gizmo.GetMainTargetRoot();
                var selected = target == null || !GodotObject.IsInstanceValid(target) ? null : GS.FindRecursive<TerrainPoint>(target);
                if (selected != null && !selected.IsDeleted() && points.Contains(selected)) Set(selected);
            }
        }

        public void Set(TerrainPoint newPoint) {
            if (newPoint == point) return;
            if (point != null && !point.IsDeleted()) point.SetPlacementHighlighted(false);
            point = newPoint;
            if (point != null) point.SetPlacementHighlighted(true);
        }

        //the index a new point goes at in the points: after or before the selected one (-1 without one)
        public int Index(List<TerrainPoint> points, bool after) {
            var index = point == null ? -1 : points.IndexOf(point);
            return index < 0 ? -1 : after ? index + 1 : index;
        }

        //a click on what was hit does something: there is a selected point, or it selects one
        public bool Handles(RaycastHit hit, List<TerrainPoint> points) {
            if (point != null) return true;
            var obj = (Node3D)hit.collider;
            var clicked = obj == null ? null : GS.FindRecursive<TerrainPoint>(obj);
            return clicked != null && points != null && points.Contains(clicked);
        }

        //a click in the mode: on a point of the element it selects it, anywhere else it adds a point next to the selected one
        //(on a segment between two points of the element, there, as in the other modes), which is then selected.
        //insertOnSegment(clicked object, position): the point inserted on a segment of the element, null if not on one.
        //add(clicked object, position, index): the point added at the index. Returns the new point (null if none)
        public TerrainPoint Click(RaycastHit hit, List<TerrainPoint> points, bool after, System.Func<Node3D, Vector3, TerrainPoint> insertOnSegment,
            System.Func<Node3D, Vector3, int, TerrainPoint> add) {
            var obj = (Node3D)hit.collider;
            var clicked = obj == null ? null : GS.FindRecursive<TerrainPoint>(obj);
            if (clicked != null && points.Contains(clicked)) {
                Set(clicked);
                return null;
            }
            var index = Index(points, after);
            if (index < 0) return null;
            var res = insertOnSegment(obj, hit.point) ?? add(obj, hit.point, index);
            if (res != null) Set(res);
            return res;
        }
    }
}
