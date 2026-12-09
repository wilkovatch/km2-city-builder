using System.Collections;
using System.Collections.Generic;
using Godot;
using Scriptable = Godot.Node3D;
using GameObject = Godot.Node3D;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;

public class TerrainAnchorLineManager {
    List<TerrainAnchor> terrainAnchors = new List<TerrainAnchor>();
    List<List<TerrainAnchor>> lines = new List<List<TerrainAnchor>>(); //the same anchors, by anchor line (also the empty lines)
    List<List<Vector3>> oldAnchors = new List<List<Vector3>>();
    bool recycleAnchors = false;
    int customElementLinesStart = int.MaxValue, oldCustomElementLinesStart = int.MaxValue; //the lines from this one on have custom element only anchors
    public List<TerrainAnchor> startAnchors = new List<TerrainAnchor>();
    public List<TerrainAnchor> endAnchors = new List<TerrainAnchor>();
    public List<object> startConnections = new List<object>();
    public List<object> endConnections = new List<object>();
    public object parentObj;
    const float RoadEndAnchorScale = 2.0f;
    //the anchors of the two ends of a road, after the others so that the indices of those don't change. They aren't recreated
    //with the others (when the number of the sections or the connections change), so a point stays on an end while the road changes
    TerrainAnchor startRoadEnd, endRoadEnd;
    //the anchors of the previous layout, kept until the new ones exist to know what each one becomes (see ReplaceRetired)
    List<List<TerrainAnchor>> retiredLines;
    List<object> retiredStarts, retiredEnds;
    bool spatialOnly = false; //after Invalidate (a split or merge): the old anchors only go to new ones very close to them
    const float MaxReplacementDistance = 5.0f, MaxSpatialReplacementDistance = 0.5f;

    //An anchor deleted by a change of the layout and the anchor it became, kept until the points on it follow it
    //(see Operations.Anchors.FollowReplaced)
    public struct Replacement {
        public TerrainAnchor to; //null if no new anchor was close enough (the points on it are detached)
        public TerrainAnchorLineManager manager;
        public int line, slot; //where the old anchor was
        public int index; //its index among the anchors of its road or intersection, as saved (see ElementSnapshot)
        public Vector3 position;
    }
    static Dictionary<TerrainAnchor, Replacement> replaced = new Dictionary<TerrainAnchor, Replacement>();
    static Dictionary<GameObject, TerrainAnchor> replacedNodes = new Dictionary<GameObject, TerrainAnchor>(); //the nodes of the line anchors

    //An anchor of an element split or merged into others (see HandOff)
    struct HandedOff {
        public TerrainAnchor anchor;
        public GameObject node;
        public Replacement place; //where it was (to: found by ResolveHandOffs)
        public bool customElementsOnly, roadEnd, ofRoad;
    }
    static List<(List<HandedOff> anchors, object[] targets)> handOffs = new List<(List<HandedOff>, object[])>();

    public TerrainAnchorLineManager(object parent) {
        parentObj = parent;
    }

    //the custom element only anchors are shown only with forCustomElements, the ends of a road only with roadEnds, while they're free
    public void ShowTerrainAnchors(bool active, bool forCustomElements = false, bool roadEnds = false) {
        foreach (var anchor in terrainAnchors) {
            anchor.SetActive(active && (forCustomElements || !anchor.customElementsOnly));
        }
        if (parentObj is not Road road) return;
        var showEnds = active && forCustomElements && roadEnds && !road.ghost;
        if (!GO.IsNull(startRoadEnd)) startRoadEnd.SetActive(showEnds && road.startIntersection == null);
        if (!GO.IsNull(endRoadEnd)) endRoadEnd.SetActive(showEnds && road.endIntersection == null);
    }

    //the next update recreates the anchors instead of moving the existing ones (and the terrain points anchored to them)
    public void Invalidate() {
        oldAnchors = new List<List<Vector3>>();
        spatialOnly = true;
        if (!GO.IsNull(startRoadEnd)) startRoadEnd.Delete();
        if (!GO.IsNull(endRoadEnd)) endRoadEnd.Delete();
        startRoadEnd = endRoadEnd = null;
    }

    public List<TerrainAnchor> GetTerrainAnchors() {
        var res = new List<TerrainAnchor>();
        res.AddRange(terrainAnchors);
        if (!GO.IsNull(startRoadEnd)) res.Add(startRoadEnd);
        if (!GO.IsNull(endRoadEnd)) res.Add(endRoadEnd);
        return res;
    }

    //inside: a point along the road from that end
    public void UpdateRoadEnds(GameObject geo, Vector3 start, Vector3 startInside, Vector3 end, Vector3 endInside) {
        startRoadEnd = UpdateRoadEnd(startRoadEnd, geo, start, startInside);
        endRoadEnd = UpdateRoadEnd(endRoadEnd, geo, end, endInside);
    }

    static TerrainAnchor UpdateRoadEnd(TerrainAnchor anchor, GameObject geo, Vector3 position, Vector3 inside) {
        if (GO.IsNull(anchor)) {
            anchor = TerrainAnchor.Create(geo, position, RoadEndAnchorScale);
            anchor.Initialize(null, null, false);
            anchor.customElementsOnly = true;
            anchor.roadEnd = true;
            GS.Cast<Handle>(anchor.GetObject()).SetColor(GameEngine.Color.cyan);
        } else {
            GO.SetPosition(anchor.GetObject(), position);
        }
        anchor.insideDirection = GameEngine.Vector3.Normalize(inside - position);
        return anchor;
    }

    public void Update(GameObject geo, List<List<Vector3>> generatedAnchorLines, List<object> startConns, List<object> endConns, List<List<Vector3>> centerLines,
        int customElementLinesStart = int.MaxValue) {
        this.customElementLinesStart = customElementLinesStart;
        CleanTerrainAnchors(generatedAnchorLines, startConns, endConns);
        if (recycleAnchors) {
            var allPoints = new List<Vector3>();
            var allCenters = new List<Vector3>();
            int i = 0;
            foreach (var line in generatedAnchorLines) {
                allPoints.AddRange(line);
                allCenters.AddRange(centerLines[i++]);
            }
            UpdateTerrainAnchors(terrainAnchors, allPoints, allCenters);
        } else {
            for (int i = 0; i < generatedAnchorLines.Count; i++) {
                CreateTerrainAnchorLine(geo, terrainAnchors, generatedAnchorLines[i], centerLines[i], i >= customElementLinesStart);
                startConnections.Add(startConns[i]);
                endConnections.Add(endConns[i]);
            }
            ReplaceRetired();
        }
    }

    public List<TerrainAnchor> GetLine(int line) {
        return line >= 0 && line < lines.Count ? lines[line] : null;
    }

    public static bool TryGetReplaced(TerrainAnchor anchor, out Replacement replacement) {
        replacement = default;
        return anchor != null && replaced.TryGetValue(anchor, out replacement);
    }

    //the anchors replaced since the last ClearReplaced (null if none), and the old anchors by node
    public static (Dictionary<TerrainAnchor, Replacement> anchors, Dictionary<GameObject, TerrainAnchor> nodes) GetReplaced() {
        return replaced.Count == 0 ? (null, null) : (replaced, replacedNodes);
    }

    public static void ClearReplaced() {
        if (handOffs.Count > 0) handOffs = new List<(List<HandedOff>, object[])>();
        if (replaced.Count == 0) return;
        replaced = new Dictionary<TerrainAnchor, Replacement>();
        replacedNodes = new Dictionary<GameObject, TerrainAnchor>();
    }

    //A split or merge (the roads and intersections to: the elements made in place of the ones of the managers): each
    //anchor of the managers becomes the closest anchor of those elements, found once the next update has made their
    //anchors (see ResolveHandOffs). This replaces what the managers find among their own anchors only.
    public static void HandOff(IEnumerable<TerrainAnchorLineManager> from, params object[] to) {
        var list = new List<HandedOff>();
        foreach (var manager in from) {
            if (manager == null) continue;
            var index = 0;
            foreach (var anchor in manager.GetTerrainAnchors()) {
                var i = index++;
                if (GO.IsNull(anchor) || anchor.IsDeleted()) continue;
                list.Add(new HandedOff {
                    anchor = anchor, node = anchor.GetObject(), customElementsOnly = anchor.customElementsOnly, roadEnd = anchor.roadEnd,
                    ofRoad = manager.parentObj is Road,
                    place = new Replacement { manager = manager, line = anchor.line, slot = anchor.slot, index = i, position = anchor.GetPoint() }
                });
            }
        }
        if (list.Count > 0) handOffs.Add((list, to));
    }

    public static void ResolveHandOffs() {
        if (handOffs.Count == 0) return;
        var pending = handOffs;
        handOffs = new List<(List<HandedOff>, object[])>();
        foreach (var (anchors, targets) in pending) {
            var managers = new List<TerrainAnchorLineManager>();
            foreach (var target in targets) {
                if (target is Road road && !GO.IsNull(road) && !road.deleted) managers.Add(road.anchorManager);
                else if (target is Intersection intersection && !GO.IsNull(intersection.geo)) managers.Add(intersection.anchorManager);
            }
            foreach (var h in anchors) {
                var r = h.place;
                r.to = ClosestIn(managers, h);
                replaced[h.anchor] = r;
                replacedNodes[h.node] = h.anchor;
            }
        }
    }

    //the closest anchor of the elements: on the same line of a road first (a split road keeps the lines of its type, a
    //road merged in reverse has them on the other side, too far), else on the closest line of any of them
    static TerrainAnchor ClosestIn(List<TerrainAnchorLineManager> managers, HandedOff h) {
        var point = h.place.position;
        var maxDistance = MaxReplacementDistance * MaxReplacementDistance;
        if (h.roadEnd) {
            TerrainAnchor res = null;
            var bestEnd = maxDistance;
            foreach (var m in managers) {
                foreach (var end in new[] { m.startRoadEnd, m.endRoadEnd }) {
                    if (GO.IsNull(end) || end.IsDeleted()) continue;
                    var d = end.GetPoint().DistanceSquaredTo(point);
                    if (d <= bestEnd) {
                        bestEnd = d;
                        res = end;
                    }
                }
            }
            return res;
        }
        var best = maxDistance;
        List<TerrainAnchor> bestLine = null;
        if (h.ofRoad && h.place.line >= 0) {
            foreach (var m in managers) {
                if (m.parentObj is Road) ConsiderLine(m.GetLine(h.place.line), h, ref best, ref bestLine);
            }
        }
        if (bestLine == null) {
            foreach (var m in managers) {
                foreach (var line in m.lines) ConsiderLine(line, h, ref best, ref bestLine);
            }
        }
        return bestLine == null ? null : bestLine[ClosestSlot(bestLine, point, 0, bestLine.Count - 1)];
    }

    static void ConsiderLine(List<TerrainAnchor> line, HandedOff h, ref float best, ref List<TerrainAnchor> bestLine) {
        if (line == null || line.Count == 0 || line[0].customElementsOnly != h.customElementsOnly) return;
        var point = h.place.position;
        for (int i = 0; i < line.Count; i++) {
            var a = line[i].GetPoint();
            var closest = i + 1 < line.Count ? GeometryHelper.ClosestPoint(point, a, line[i + 1].GetPoint()) : a;
            var d = closest.DistanceSquaredTo(point);
            if (d <= best) {
                best = d;
                bestLine = line;
            }
        }
    }

    //Each anchor of the old layout becomes one of the new layout, for the points on it to follow. On the same line (the
    //same index for a road, whose lines come from its type, the same roads at the ends for an intersection), the ends go
    //to the ends and the other anchors to the closest ones, in the same order. Without such a line (or during an undo or
    //redo), to the closest anchor of the closest line, if close enough.
    void ReplaceRetired() {
        if (retiredLines == null) return;
        var oldLines = retiredLines;
        retiredLines = null;
        var oldKeys = LineKeys(oldLines.Count, retiredStarts, retiredEnds);
        var keys = LineKeys(lines.Count, startConnections, endConnections);
        var index = 0;
        //during an undo or redo the points not restored by the step kept their saved position across it: the anchor at
        //the same position is the one they had (the ends of a line are not the ends of the other, e.g. merged roads)
        var byPosition = History.UndoManager.IsApplying;
        for (int l = 0; l < oldLines.Count; l++) {
            var oldLine = oldLines[l];
            if (oldLine.Count == 0) continue;
            var match = byPosition ? null : MatchingLine(l, oldLines, oldKeys, keys);
            var targets = match != null ? MapAlongLine(oldLine, match) : null;
            for (int s = 0; s < oldLine.Count; s++) {
                var old = oldLine[s];
                if (GO.IsNull(old)) {
                    index++;
                    continue;
                }
                var to = targets != null ? targets[s] : Closest(old);
                replaced[old] = new Replacement { to = to, manager = this, line = l, slot = s, index = index++, position = old.GetPoint() };
                replacedNodes[old.GetObject()] = old;
            }
        }
        foreach (var line in oldLines) {
            foreach (var anchor in line) {
                if (!GO.IsNull(anchor)) anchor.Delete();
            }
        }
        spatialOnly = false;
    }

    //the key of each line: the elements at its ends, and how many lines with the same ones come before it
    static List<(object, object, int)> LineKeys(int count, List<object> starts, List<object> ends) {
        var res = new List<(object, object, int)>();
        var seen = new Dictionary<(object, object), int>();
        for (int i = 0; i < count; i++) {
            var key = (i < starts.Count ? starts[i] : null, i < ends.Count ? ends[i] : null);
            seen.TryGetValue(key, out var n);
            seen[key] = n + 1;
            res.Add((key.Item1, key.Item2, n));
        }
        return res;
    }

    List<TerrainAnchor> MatchingLine(int l, List<List<TerrainAnchor>> oldLines, List<(object, object, int)> oldKeys, List<(object, object, int)> keys) {
        if (spatialOnly) return null;
        List<TerrainAnchor> res = null;
        if (parentObj is Road) {
            if (oldLines.Count == lines.Count) res = lines[l];
        } else {
            var i = keys.IndexOf(oldKeys[l]);
            if (i >= 0) res = lines[i];
        }
        if (res == null || res.Count == 0 || res[0].customElementsOnly != oldLines[l][0].customElementsOnly) return null;
        return res;
    }

    //the ends to the ends, the others to the closest anchors (also an end, e.g. an anchor where a shorter line now ends:
    //undoing a merge must give it back to the end it came from), never before the one the previous went to
    static TerrainAnchor[] MapAlongLine(List<TerrainAnchor> oldLine, List<TerrainAnchor> newLine) {
        var res = new TerrainAnchor[oldLine.Count];
        var last = newLine.Count - 1;
        var min = 0;
        for (int s = 0; s < oldLine.Count; s++) {
            int slot;
            if (oldLine.Count > 1 && s == 0) {
                slot = 0;
            } else if (oldLine.Count > 1 && s == oldLine.Count - 1) {
                slot = last;
            } else {
                slot = ClosestSlot(newLine, oldLine[s].GetPoint(), min, last);
            }
            res[s] = newLine[slot];
            min = slot;
        }
        return res;
    }

    static int ClosestSlot(List<TerrainAnchor> line, Vector3 point, int from, int to) {
        var res = from;
        var best = float.MaxValue;
        for (int i = from; i <= to; i++) {
            var d = line[i].GetPoint().DistanceSquaredTo(point);
            if (d < best) {
                best = d;
                res = i;
            }
        }
        return res;
    }

    //the closest anchor of the line closest to the old anchor (the line, not only its anchors, which can be far apart)
    TerrainAnchor Closest(TerrainAnchor old) {
        var point = old.GetPoint();
        var maxDistance = spatialOnly ? MaxSpatialReplacementDistance : MaxReplacementDistance;
        var best = maxDistance * maxDistance;
        List<TerrainAnchor> bestLine = null;
        foreach (var line in lines) {
            if (line.Count == 0 || line[0].customElementsOnly != old.customElementsOnly) continue;
            for (int i = 0; i < line.Count; i++) {
                var a = line[i].GetPoint();
                var closest = i + 1 < line.Count ? GeometryHelper.ClosestPoint(point, a, line[i + 1].GetPoint()) : a;
                var d = closest.DistanceSquaredTo(point);
                if (d <= best) {
                    best = d;
                    bestLine = line;
                }
            }
        }
        return bestLine == null ? null : bestLine[ClosestSlot(bestLine, point, 0, bestLine.Count - 1)];
    }

    public static TerrainAnchor FindMatching(Vector3 point, List<TerrainAnchor> list) {
        for (int j = 0; j < list.Count; j++) {
            var otherAnchor = list[j];
            var match = GameEngine.Vector3.Distance(point, otherAnchor.GetPoint()) < 0.01f;
            if (match) {
                return otherAnchor;
            }
        }
        return null;
    }

    TerrainAnchor FindMatching(TerrainAnchor thisAnchor, List<TerrainAnchor> list) {
        for (int j = 0; j < list.Count; j++) {
            var otherAnchor = list[j];
            if (!otherAnchor.customElementsOnly && thisAnchor.IsTheSameAs(otherAnchor)) {
                return otherAnchor;
            }
        }
        return null;
    }

    public void ConnectTo(TerrainAnchorLineManager other) {
        if (parentObj is Intersection intersection && other.parentObj is Road road) { //sanity check
            if (other.startAnchors.Count < 2 || other.endAnchors.Count < 2) return;
            var intersectionIsStart = road.startIntersection == intersection;
            for (int i = 0; i < startAnchors.Count; i++) {
                var intersectionAnchor = startAnchors[i];
                if (startConnections[i] != other.parentObj) continue;
                TerrainAnchor roadAnchor;
                if (intersectionIsStart) {
                    roadAnchor = FindMatching(intersectionAnchor, other.startAnchors);
                    if (roadAnchor != null) roadAnchor.prev = intersectionAnchor;
                } else {
                    roadAnchor = FindMatching(intersectionAnchor, other.endAnchors);
                    if (roadAnchor != null) roadAnchor.next = intersectionAnchor;
                }
                intersectionAnchor.prev = roadAnchor;
            }
            for (int i = 0; i < endAnchors.Count; i++) {
                var intersectionAnchor = endAnchors[i];
                if (endConnections[i] != other.parentObj) continue;
                TerrainAnchor roadAnchor;
                if (intersectionIsStart) {
                    roadAnchor = FindMatching(intersectionAnchor, other.startAnchors);
                    if (roadAnchor != null) roadAnchor.prev = intersectionAnchor;
                } else {
                    roadAnchor = FindMatching(intersectionAnchor, other.endAnchors);
                    if (roadAnchor != null) roadAnchor.next = intersectionAnchor;
                }
                intersectionAnchor.next = roadAnchor;
            }
        }
    }

    void UpdateTerrainAnchors(List<TerrainAnchor> terrainAnchors, List<Vector3> points, List<Vector3> centers) {
        if (points.Count == 0) return;
        for (int i = 0; i < points.Count; i++) {
            GO.SetPosition(terrainAnchors[i].GetObject(), points[i]);
            terrainAnchors[i].insideDirection = GameEngine.Vector3.Normalize(centers[i] - points[i]);
        }
    }

    void CreateTerrainAnchorLine(GameObject gameObject, List<TerrainAnchor> terrainAnchors, List<Vector3> points, List<Vector3> centers, bool customElementsOnly) {
        var newList = new List<TerrainAnchor>();
        var lineIndex = lines.Count;
        lines.Add(newList);
        if (points.Count == 0) return;
        for (int i = 0; i < points.Count; i++) {
            var newAnchor = TerrainAnchor.Create(gameObject, points[i], 1);
            newList.Add(newAnchor);
        }
        for (int i = 0; i < points.Count; i++) {
            var anchor = newList[i];
            var prev = i == 0 ? null : newList[i - 1];
            var next = (i == points.Count - 1) ? null : newList[i + 1];
            anchor.Initialize(prev, next, false);
            if (prev != null && next != null) {
                GS.Cast<Handle>(anchor.GetObject()).SetScale(GameEngine.Vector3.one);
            }
            anchor.insideDirection = GameEngine.Vector3.Normalize(centers[i] - points[i]);
            anchor.customElementsOnly = customElementsOnly;
            anchor.manager = this;
            anchor.line = lineIndex;
            anchor.slot = i;
        }
        terrainAnchors.AddRange(newList);
        startAnchors.Add(newList[0]);
        endAnchors.Add(newList[newList.Count - 1]);
    }

    bool CompareAnchors(List<List<Vector3>> anchors, List<object> startConns, List<object> endConns) {
        if (anchors.Count != oldAnchors.Count || customElementLinesStart != oldCustomElementLinesStart) return true;
        for (int i = 0; i < anchors.Count; i++) {
            if (anchors[i].Count != oldAnchors[i].Count) {
                return true;
            }
        }
        if (startConnections.Count != startConns.Count) return true;
        for (int i = 0; i < startConns.Count; i++) {
            if (startConnections[i] != startConns[i]) return true;
        }
        if (endConnections.Count != endConns.Count) return true;
        for (int i = 0; i < endConns.Count; i++) {
            if (endConnections[i] != endConns[i]) return true;
        }
        return false;
    }

    List<List<Vector3>> CloneList(List<List<Vector3>> list) {
        var res = new List<List<Vector3>>();
        for (int i = 0; i < list.Count; i++) {
            var item = new List<Vector3>();
            item.AddRange(list[i]);
            res.Add(item);
        }
        return res;
    }

    void CleanTerrainAnchors(List<List<Vector3>> anchors, List<object> startConns, List<object> endConns) {
        var changed = CompareAnchors(anchors, startConns, endConns);
        if (!changed) {
            recycleAnchors = true;
            return;
        }
        recycleAnchors = false;
        //deleted once the new ones exist (see ReplaceRetired)
        if (retiredLines != null) {
            foreach (var line in retiredLines) {
                foreach (var anchor in line) anchor.Delete();
            }
        }
        retiredLines = lines;
        retiredStarts = new List<object>(startConnections);
        retiredEnds = new List<object>(endConnections);
        lines = new List<List<TerrainAnchor>>();
        terrainAnchors.Clear();
        startAnchors.Clear();
        endAnchors.Clear();
        startConnections.Clear();
        endConnections.Clear();

        oldAnchors = CloneList(anchors);
        oldCustomElementLinesStart = customElementLinesStart;
    }
}
