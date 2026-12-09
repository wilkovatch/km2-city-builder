using System.Collections.Generic;
using Godot;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;

namespace Operations {
    //The anchors along the edges of the roads and intersections, where terrain patches and building lines attach.
    //Each anchor is linked to the previous and next one (also across elements), forming the loops around the blocks.
    public static class Anchors {
        //a terrain point attached to an anchor: directly, or on the segment from the anchor to the next one
        public struct User {
            public object element; //terrain patch or building line
            public TerrainPoint point;
            public bool segment;
        }

        //the road or intersection the anchor belongs to, and its index among their anchors (null, -1 if not found)
        public static (object owner, int index) GetOwner(TerrainAnchor anchor) {
            if (anchor == null || GO.IsNull(anchor) || anchor.IsDeleted()) return (null, -1);
            var parent = GO.GetParent(anchor.GetObject());
            if (parent == null) return (null, -1);
            var road = GS.Cast<Road>(parent);
            if (road != null) return (road, road.anchorManager.GetTerrainAnchors().IndexOf(anchor));
            var intersection = GS.FindRecursive<Intersection.IntersectionComponent>(parent);
            if (intersection != null) return (intersection.intersection, intersection.intersection.anchorManager.GetTerrainAnchors().IndexOf(anchor));
            return (null, -1);
        }

        //the road or intersection the anchor belongs to (null if none), without its index
        public static object OwnerElement(TerrainAnchor anchor) {
            if (anchor == null || GO.IsNull(anchor) || anchor.IsDeleted()) return null;
            var parent = GO.GetParent(anchor.GetObject());
            if (parent == null) return null;
            var road = GS.Cast<Road>(parent);
            if (road != null) return road;
            return GS.FindRecursive<Intersection.IntersectionComponent>(parent)?.intersection;
        }

        //every anchor of the city, in the order used by the city-wide generators
        public static List<TerrainAnchor> GetAll(ElementManager manager) {
            var res = new List<TerrainAnchor>();
            var container = manager.GetRoadContainer();
            for (int i = 0; i < GO.GetChildCount(container); i++) {
                var childI = GO.GetChildI(container, i);
                for (int j = 0; j < GO.GetChildCount(childI); j++) {
                    var anchor = GS.FindRecursive<TerrainAnchor>(GO.GetChildI(childI, j));
                    if (anchor != null) res.Add(anchor);
                }
            }
            return res;
        }

        static void AddUser(Dictionary<TerrainAnchor, List<User>> res, object element, TerrainPoint point) {
            if (point == null || point.IsDeleted() || GO.IsNull(point.anchor) || point.anchor.IsDeleted()) return;
            TerrainAnchor anchor = null;
            var segment = false;
            if (point.anchor is TerrainAnchor ta) {
                anchor = ta;
            } else if (point.anchor is LineAnchor la) {
                anchor = GS.FindRecursive<TerrainAnchor>(la.start);
                segment = true;
            }
            if (anchor == null) return;
            if (!res.TryGetValue(anchor, out var list)) {
                list = new List<User>();
                res[anchor] = list;
            }
            list.Add(new User { element = element, point = point, segment = segment });
        }

        //the terrain patch and building line points attached to each anchor
        public static Dictionary<TerrainAnchor, List<User>> GetUsers(ElementManager manager) {
            var res = new Dictionary<TerrainAnchor, List<User>>();
            foreach (var patch in manager.patches) {
                if (patch.IsDeleted()) continue;
                foreach (var p in patch.GetPerimeterPointsComponents()) AddUser(res, patch, p);
                foreach (var p in patch.GetInternalPointsComponents()) AddUser(res, patch, p);
            }
            foreach (var line in manager.buildings) {
                if (line.IsDeleted()) continue;
                foreach (var p in line.GetPointsComponents()) AddUser(res, line, p);
            }
            foreach (var building in manager.polygonalBuildings) {
                if (building.IsDeleted()) continue;
                foreach (var p in building.GetPointsComponents()) AddUser(res, building, p);
            }
            return res;
        }

        //true if a point of an element of the type is on the anchor itself (as checked by the city-wide generators)
        public static bool IsUsedBy<T>(List<User> users) {
            if (users == null) return false;
            foreach (var u in users) {
                if (u.element is T && !u.segment) return true;
            }
            return false;
        }

        //the anchors from one to the other along the shortest way (to: null or the same anchor for the loop around
        //the block, ending with the anchor itself), as followed when adding points between two anchors
        public static List<TerrainAnchor> GetLoop(TerrainAnchor from, TerrainAnchor to = null, bool invert = false) {
            return from.GetPointListTo(to ?? from, invert);
        }

        //Following replaced anchors

        //the points of an element in order, where two points next to each other on a line of anchors keep the anchors
        //between them (see FollowReplaced)
        struct Sequence {
            public IGroundable element;
            public List<TerrainPoint> points; //as they were before following
            public bool closed;
            public System.Func<List<TerrainPoint>> current;
            public System.Func<TerrainAnchor, int, TerrainPoint> insert; //adds a point on the anchor at the index
        }

        //where the anchor of a point was before the replacement (the anchor line of its road or intersection and its index in it)
        struct Place {
            public TerrainAnchorLineManager manager;
            public int line, slot;
            public bool replaced;
        }

        //The points on the anchors replaced by the last rebuilds of the roads and intersections (and by splits and merges)
        //follow the anchors they became (see TerrainAnchorLineManager.Replacement and HandOff). Two points next to each
        //other in a patch perimeter or in a building line or outline, on anchors next to each other on an anchor line,
        //stay so: the anchors between them along the chain get points too, and a point on the same anchor as the one
        //before it is removed. During an undo or redo the points only follow (the step restores the ones it changed),
        //and nothing changes while loading. Returns true if any point changed.
        public static bool FollowReplaced(ElementManager manager) {
            TerrainAnchorLineManager.ResolveHandOffs();
            var (replaced, nodes) = TerrainAnchorLineManager.GetReplaced();
            if (replaced == null) return false;
            var changed = false;
            try {
                if (!History.UndoManager.IsLoading) {
                    var refill = !History.UndoManager.IsApplying;
                    History.UndoManager.RecordDerived(() => changed = Follow(manager, replaced, nodes, refill));
                }
            } finally {
                TerrainAnchorLineManager.ClearReplaced();
            }
            return changed;
        }

        static bool Follow(ElementManager manager, Dictionary<TerrainAnchor, TerrainAnchorLineManager.Replacement> replaced,
            Dictionary<Node3D, TerrainAnchor> nodes, bool refill) {

            var sequences = new List<Sequence>();
            var places = new Dictionary<TerrainPoint, Place?>();
            if (refill) {
                foreach (var seq in GetSequences(manager)) {
                    var affected = false;
                    foreach (var p in seq.points) {
                        if (!places.TryGetValue(p, out var place)) places[p] = place = OldPlace(p, replaced);
                        affected |= place?.replaced == true;
                    }
                    if (affected) sequences.Add(seq);
                }
            }
            var changed = false;
            foreach (var point in manager.GetTerrainPoints()) changed |= Retarget(point, replaced, nodes);
            foreach (var seq in sequences) changed |= Refill(seq, places);
            return changed;
        }

        static List<Sequence> GetSequences(ElementManager manager) {
            var res = new List<Sequence>();
            foreach (var patch in manager.patches) {
                if (patch.IsDeleted()) continue;
                res.Add(new Sequence {
                    element = patch, points = patch.GetPerimeterPointsComponents(), closed = true, current = patch.GetPerimeterPointsComponents,
                    insert = (anchor, index) => patch.AddPerimeterPoint(anchor.GetObject(), anchor.GetPoint(), true, index)
                });
            }
            foreach (var line in manager.buildings) {
                if (line.IsDeleted()) continue;
                res.Add(new Sequence {
                    element = line, points = line.GetPointsComponents(), closed = line.IsLoop(), current = line.GetPointsComponents,
                    insert = (anchor, index) => line.AddPoint(anchor.GetObject(), anchor.GetPoint(), true, index)
                });
            }
            foreach (var building in manager.polygonalBuildings) {
                if (building.IsDeleted()) continue;
                res.Add(new Sequence {
                    element = building, points = building.GetPointsComponents(), closed = true, current = building.GetPointsComponents,
                    insert = (anchor, index) => building.AddPoint(anchor.GetObject(), anchor.GetPoint(), true, index)
                });
            }
            return res;
        }

        static Place? OldPlace(TerrainPoint point, Dictionary<TerrainAnchor, TerrainAnchorLineManager.Replacement> replaced) {
            if (point.IsDeleted() || point.anchor is not TerrainAnchor anchor) return null;
            if (replaced.TryGetValue(anchor, out var r)) return new Place { manager = r.manager, line = r.line, slot = r.slot, replaced = true };
            if (GO.IsNull(anchor) || anchor.IsDeleted() || anchor.manager == null || anchor.slot < 0) return null;
            return new Place { manager = anchor.manager, line = anchor.line, slot = anchor.slot };
        }

        //the anchor the replacements lead to (null if one of them has none)
        static TerrainAnchor Resolve(TerrainAnchor anchor, Dictionary<TerrainAnchor, TerrainAnchorLineManager.Replacement> replaced) {
            for (int i = 0; anchor != null && i < 64 && replaced.TryGetValue(anchor, out var r); i++) anchor = r.to;
            return anchor == null || GO.IsNull(anchor) || anchor.IsDeleted() ? null : anchor;
        }

        static bool Retarget(TerrainPoint point, Dictionary<TerrainAnchor, TerrainAnchorLineManager.Replacement> replaced,
            Dictionary<Node3D, TerrainAnchor> nodes) {

            if (point.IsDeleted()) return false;
            if (point.anchor is TerrainAnchor anchor) {
                if (!replaced.ContainsKey(anchor)) return false;
                History.UndoManager.Touch(point);
                point.SetAnchor(Resolve(anchor, replaced));
                return true;
            }
            if (point.anchor is LineAnchor line) {
                TerrainAnchor start = null, end = null;
                var startReplaced = line.start != null && nodes.TryGetValue(line.start, out start);
                var endReplaced = line.end != null && nodes.TryGetValue(line.end, out end);
                if (!startReplaced && !endReplaced) return false;
                History.UndoManager.Touch(point);
                start = startReplaced ? Resolve(start, replaced) : GS.FindRecursive<TerrainAnchor>(line.start);
                if (start == null && endReplaced) start = Resolve(end, replaced);
                point.SetAnchor(SegmentAnchor(start, point.GetPoint()));
                return true;
            }
            return false;
        }

        //the closest of the segments from the anchor to the next one and from the previous one to it
        static IAnchorable SegmentAnchor(TerrainAnchor anchor, Vector3 position) {
            if (anchor == null) return null;
            TerrainAnchor from = null, to = null;
            var best = float.MaxValue;
            void Try(TerrainAnchor a, TerrainAnchor b) {
                if (GO.IsNull(a) || GO.IsNull(b) || a.IsDeleted() || b.IsDeleted()) return;
                var d = GeometryHelper.ClosestPoint(position, a.GetPoint(), b.GetPoint()).DistanceSquaredTo(position);
                if (d < best) {
                    best = d;
                    from = a;
                    to = b;
                }
            }
            Try(anchor, anchor.next);
            Try(anchor.prev, anchor);
            return from == null ? null : new LineAnchor(from.GetObject(), to.GetObject(), position);
        }

        const int MaxFilledAnchors = 512;

        static bool Refill(Sequence seq, Dictionary<TerrainPoint, Place?> places) {
            var points = seq.points;
            var n = points.Count;
            if (n < 2) return false;
            var changed = false;
            //from the last pair, so that what was added to the pairs after a point is never between it and the next one
            var pairs = seq.closed && n > 2 ? n : n - 1;
            for (int i = pairs - 1; i >= 0; i--) {
                var a = points[i];
                var b = points[(i + 1) % n];
                if (a == b || a.IsDeleted() || b.IsDeleted()) continue;
                places.TryGetValue(a, out var placeA);
                places.TryGetValue(b, out var placeB);
                if (placeA == null || placeB == null || !(placeA.Value.replaced || placeB.Value.replaced)) continue;
                if (a.anchor is not TerrainAnchor anchorA || b.anchor is not TerrainAnchor anchorB) continue;
                if (anchorA == anchorB) {
                    //two points on the same anchor: the one shared with fewer elements goes
                    var removed = b.GetLinks().Count > a.GetLinks().Count ? a : b;
                    changed |= removed.DeleteManual(seq.element);
                    continue;
                }
                var wereNext = placeA.Value.manager == placeB.Value.manager && placeA.Value.line == placeB.Value.line
                    && System.Math.Abs(placeA.Value.slot - placeB.Value.slot) == 1;
                if (!wereNext) continue;
                //along the chain, also across elements (e.g. through the seamless intersection of a split road)
                var current = seq.current();
                var between = AddTerrainPointToSequence.ConnectedAnchors(current, anchorA, anchorB);
                if (between.Count < 2 || between[^1] != anchorB || between.Count > MaxFilledAnchors) continue;
                var index = current.IndexOf(a) + 1;
                if (index <= 0) continue;
                for (int s = 0; s < between.Count - 1; s++) {
                    var added = seq.insert(between[s], index);
                    if (added == null) continue;
                    added.CopyStateFrom(a);
                    index++;
                    changed = true;
                }
            }
            return changed;
        }

        //the link from the anchor to the next one (null at the end of a chain)
        public static PointLink GetLink(TerrainAnchor anchor) {
            if (anchor == null || GO.IsNull(anchor.next)) return null;
            var link = GS.FindRecursive<PointLink>(anchor.GetObject());
            return link != null && link.next == anchor.next.GetObject() ? link : null;
        }
    }
}
