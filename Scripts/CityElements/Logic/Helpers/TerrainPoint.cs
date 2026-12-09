using System.Collections;
using System.Collections.Generic;
using Godot;
using Scriptable = Godot.Node3D;
using PhysicsScriptable = Godot.Node3D;
using GameObject = Godot.Node3D;
using PhysicsGameObject = Godot.StaticBody3D;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;
using Input = GameEngine.Input;
using KeyCommand = GameEngine.Input.KeyCommand;

public partial class TerrainPoint : PhysicsScriptable {
    public bool anchorable { get; private set; } = true;
    public IAnchorable anchor = null;
    Vector3 oldPoint;
    Vector3 oldRotation; //the rotation of the handle at the last update (rotatable points of the custom elements)
    Vector3 oldScale = Vector3.One; //the scale of the handle at the last update (scalable points of the custom elements)
    bool isMoveable = false;
    bool detachable = false; //moved anyway when on a fixed anchor, which it then leaves (the points of the custom elements)
    bool moveableSet, detachableSet; //as last given to SetMoveable
    bool big = false;
    public bool dividing = false;
    List<IGroundable> links = new List<IGroundable>();
    bool deleted = false;
    bool selected = true;
    bool applyingCustomElementState = false;
    bool handleHidden = false; //see ApplyCustomElementState
    bool placementHighlighted;
    int updatedCount;
    bool updating = false; //in UpdatePosition (the points it depends on are updated first, see UpdateDependencies)
    PhysicsGameObject handle; //the parent, looked up once: the positions are read at every update of the city
    //the last projection on the ground: it is the same until the point or the terrain changes
    Vector3 projectedPoint;
    ulong projectedTerrainVersion = ulong.MaxValue;

    public static TerrainPoint Create(Vector3 point, IGroundable patch, GameObject parent, IAnchorable anchor = null, int registryId = -1, bool active = true, bool anchorable = true) {
        var obj = GameEngine.Resources.CreatePointHandle(GO.GetObject(parent), active);
        var comp = GS.Create<TerrainPoint>("TerrainPoint", obj);
        comp.anchorable = anchorable;
        comp.Setup(point, patch, anchor);
        //the points of the elements excluded from undo (the preset dummies) are excluded too
        if (anchorable && (patch == null || History.ElementRegistry.IsRegistered(patch))) History.ElementRegistry.Register(comp, registryId);
        return comp;
    }

    void Setup(Vector3 point, IGroundable patch) {
        GO.SetPosition(GetObject(), point);
        GS.Cast<Handle>(GetObject()).SetScale(GameEngine.Vector3.one * 1.25f);
        GO.SetLayer(GetObject(), 10);
        oldPoint = point;
        if (patch != null) links.Add(patch);
        SetupAnchorMode();
    }

    void Setup(Vector3 point, IGroundable patch, IAnchorable anchor = null) {
        this.anchor = anchor;
        Setup(point, patch);
    }

    public void AddLink(IGroundable patch) {
        if (deleted) return;
        if (!anchorable && links.Count > 0 && !links.Contains(patch)) throw new System.InvalidOperationException("An independent point cannot be shared");
        links.Add(patch);
        updatedCount = links.Count;
    }

    public void RemoveLink(IGroundable patch) {
        if (deleted) return;
        links.Remove(patch);
        updatedCount = links.Count;
        if (updatedCount <= 0) Delete();
    }

    //used by undo/redo, which deletes the points explicitly
    public void RemoveLinkSilently(IGroundable patch) {
        if (deleted) return;
        links.Remove(patch);
        updatedCount = links.Count;
    }

    bool IsAnchorNull() {
        return GO.IsNull(anchor);
    }

    void SetupAnchorMode() {
        var curScale = 1.0f;
        if (!selected) {
            curScale *= 1.1f;
            GS.Cast<Handle>(GetObject()).SetColor(GameEngine.Color.green);
        } else {
            curScale *= 1.25f;
            if (IsAnchorNull() || anchor.IsDeleted()) {
                anchor = null;
            }
            if (IsAnchorNull() || anchor.IsMoveable()) {
                var lightColor = (anchor is LineAnchor || anchor is ColumnAnchor) ? ((GameEngine.Color.yellow + GameEngine.Color.red) * 0.5f) : GameEngine.Color.yellow;
                GS.Cast<Handle>(GetObject()).SetColor(((big ? GameEngine.Color.magenta : GameEngine.Color.red) + lightColor) * 0.5f);
                isMoveable = true;
            } else {
                GS.Cast<Handle>(GetObject()).SetColor(big ? GameEngine.Color.magenta : GameEngine.Color.red);
                isMoveable = false;
            }
        }
        //on the center of an intersection: over its handle (as the road ends on it), which would hide the point
        if (anchor is IntersectionAnchor && !anchor.IsDeleted()) curScale *= Road.IntersectionHandleScale;
        if (placementHighlighted) {
            GS.Cast<Handle>(GetObject()).SetColor(GameEngine.Color.yellow);
            //over the handle of the anchor it is on (e.g. a road end), which is larger
            if (anchor is TerrainAnchor onAnchor && !GO.IsNull(onAnchor) && !onAnchor.IsDeleted()) curScale = Mathf.Max(curScale, 2.5f);
        }
        if (dividing) curScale *= 2.0f;
        GS.Cast<Handle>(GetObject()).SetScale(GameEngine.Vector3.one * curScale);
    }

    public void Select(bool selected) {
        if (deleted) return;
        InvalidateCustomElementState();
        this.selected = selected;
        SetupAnchorMode();
    }

    internal void SetPlacementHighlighted(bool highlighted) {
        if (deleted || placementHighlighted == highlighted) return;
        placementHighlighted = highlighted;
        SetupAnchorMode();
    }

    //Direct changes by other users of a shared point must invalidate the custom elements' cached handle state.
    void InvalidateCustomElementState() {
        if (applyingCustomElementState) return;
        foreach (var link in links) {
            if (link is CustomElement element) element.InvalidatePointState();
        }
    }

    //hidden: the point of an element edited with the gizmo on the element itself (no handle shown or clicked)
    //detachable: moved with the gizmo it can leave its anchor (not for the elements accepting only some targets, see PointTargets)
    internal void ApplyCustomElementState(bool active, bool selected, bool moveable, bool hidden = false, bool detachable = true) {
        applyingCustomElementState = true;
        try {
            SetActive(active);
            Select(selected);
            SetMoveable(moveable, detachable);
            if (hidden != handleHidden) {
                handleHidden = hidden;
                GS.Cast<Handle>(GetObject()).SetHandleActive(!hidden);
            }
        } finally {
            applyingCustomElementState = false;
        }
    }

    public void UpdateOlds() {
        updatedCount--;
        if (updatedCount <= 0) {
            updatedCount = links.Count;
            oldPoint = GetPoint();
            oldRotation = GetRotation();
            oldScale = GetScale();
        }
        SetupAnchorMode();
    }

    public void SetBig(bool big) {
        this.big = big;
    }

    public Vector3 GetPoint() {
        return GO.GetPosition(GetObject());
    }

    //the last position of a deleted point (its node is freed)
    public Vector3 GetPointSafe() {
        return deleted ? oldPoint : GetPoint();
    }

    //the rotation of the handle (euler angles in degrees), only used by the rotatable points of the custom elements
    public Vector3 GetRotation() {
        return deleted ? oldRotation : GO.GetRotation(GetObject());
    }

    public void SetRotation(Vector3 rotation) {
        if (!deleted) GO.SetRotation(GetObject(), rotation);
    }

    public bool RotationChanged() {
        return !deleted && !GeometryHelper.AreVectorsEqual(GetRotation(), oldRotation);
    }

    //the scale of the handle, only used by the scalable points of the custom elements (the size of the handle is
    //compensated, see Handle.UpdateSize)
    public new Vector3 GetScale() {
        return deleted ? oldScale : GO.GetLocalScale(GetObject());
    }

    public new void SetScale(Vector3 scale) {
        if (!deleted) GO.SetLocalScale(GetObject(), scale);
    }

    public bool ScaleChanged() {
        return !deleted && !GeometryHelper.AreVectorsEqual(GetScale(), oldScale);
    }

    public bool IsLinkedTo(IGroundable element) {
        return links.Contains(element);
    }

    public List<IGroundable> GetLinks() {
        return new List<IGroundable>(links);
    }

    //The nodes whose movement can move this point, shared by undo capture and incremental editing.
    internal IEnumerable<Node3D> GetAnchorOwners() {
        if (deleted || GO.IsNull(anchor) || anchor.IsDeleted()) yield break;
        if (anchor is PointAnchor fixedPoint) {
            yield return fixedPoint.master.GetObject();
        } else if (anchor is ColumnAnchor column) {
            yield return column.master.GetObject();
        } else if (anchor is IntersectionAnchor centre) {
            yield return centre.intersection.geo; //as the anchors of the intersection (see UndoManager.TouchAnchoredPoints)
        } else if (anchor is TerrainAnchor terrainAnchor) {
            yield return GO.GetParent(terrainAnchor.GetObject());
        } else if (anchor is LineAnchor line) {
            foreach (var node in new[] { line.start, line.end }) {
                if (GO.IsNull(node)) continue;
                yield return GS.FindRecursive<TerrainPoint>(node) != null ? node : GO.GetParent(node);
            }
        }
    }

    public bool OnSegment() {
        return anchor is LineAnchor;
    }

    public bool IsDeleted() {
        return deleted;
    }

    //the points the anchor follows are updated first (e.g. a point on the vertical line of a point on a segment follows it
    //in the same frame)
    void UpdateDependencies() {
        if (anchor is PointAnchor fixedPoint) {
            if (!fixedPoint.IsDeleted()) fixedPoint.master.UpdatePosition();
        } else if (anchor is ColumnAnchor column) {
            if (!column.IsDeleted()) column.master.UpdatePosition();
        } else if (anchor is LineAnchor line) {
            line.StartPoint?.UpdatePosition();
            line.EndPoint?.UpdatePosition();
        }
    }

    public bool UpdatePosition() {
        if (updating || deleted) return false;
        updating = true;
        try {
            UpdateDependencies();
            return UpdatePositionOnAnchor();
        } finally {
            updating = false;
        }
    }

    //Every point of the city gets here at every update, and most of them didn't move: the position is read once, and
    //what only matters for a moved point (the keys, the gizmo) or a changed terrain (the projection) is left for then.
    bool UpdatePositionOnAnchor() {
        if (anchor is ColumnAnchor column && !column.IsDeleted()) {
            //the height is the one of the point (also when changed by the constraints of an element), only x and z follow
            //the master; moved horizontally with the gizmo, the master follows (see ColumnAnchor)
            column.height = GetPoint().Y;
            if (GameEngine.Gizmo.GetMainTargetRoot() == GetObject() && !GeometryHelper.AreVectorsEqual(GetPoint(), column.GetPoint())) {
                History.UndoManager.Touch(this);
                column.MoveTo(GetPoint());
            }
            if (GeometryHelper.AreVectorsEqual(GetPoint(), column.GetPoint())) return !GeometryHelper.AreVectorsEqual(GetPoint(), oldPoint);
            GO.SetPosition(GetObject(), column.GetPoint());
            return true;
        }
        if (!IsAnchorNull()) {
            if (anchor.IsDeleted()) return true;
            var point = GetPoint();
            var anchorPoint = anchor.GetPoint();
            var moved = !GeometryHelper.AreVectorsEqual(point, oldPoint);
            var onAnchor = GeometryHelper.AreVectorsEqual(point, anchorPoint);
            if (moved && detachable && !anchor.IsMoveable() && GeometryHelper.AreVectorsEqual(anchorPoint, oldPoint) && IsMovedByUser()) {
                //moved with the gizmo: the point leaves the anchor
                History.UndoManager.Touch(this);
                anchor = null;
                SetupAnchorMode();
                return true;
            }
            //Only an actual move of the point slides it along a segment. Moving the source anchors keeps the
            //percentage, also while the point is selected. Fixed anchors always restore the point's position.
            if (moved && !onAnchor && anchor is LineAnchor lineAnchor && IsMovedByUser()) {
                lineAnchor.UpdatePercent(point);
                anchorPoint = anchor.GetPoint();
                onAnchor = GeometryHelper.AreVectorsEqual(point, anchorPoint);
            }
            if (onAnchor) return moved;
            GO.SetPosition(GetObject(), anchorPoint);
            return !GeometryHelper.AreVectorsEqual(GetPoint(), oldPoint);
        } else {
            var point = GetPoint();
            if (IsProjectedToGround() && (projectedTerrainVersion != GameEngine.Terrain.HeightmapVersion || point != projectedPoint)) {
                GO.SetPosition(GetObject(), GeometryHelper.ProjectPoint(point));
                point = projectedPoint = GetPoint(); //as read back, to compare it at the next update
                projectedTerrainVersion = GameEngine.Terrain.HeightmapVersion;
            }
            return !GeometryHelper.AreVectorsEqual(point, oldPoint);
        }
    }

    //the point is the one moved with the gizmo, or the modifier key is held
    bool IsMovedByUser() {
        return GameEngine.Gizmo.GetMainTargetRoot() == GetObject() || Input.GetInputPressed(KeyCommand.Modifier2);
    }

    //detachable: a point on a fixed anchor can be moved too, leaving the anchor
    public void SetMoveable(bool moveable, bool detachable = false) {
        InvalidateCustomElementState();
        moveableSet = moveable;
        detachableSet = detachable;
        this.detachable = moveable && detachable;
        GO.SetLayer(GetObject(), moveable && (isMoveable || this.detachable) ? 8 : 10);
    }

    //attaches the point to another anchor (null: none), which it moves to at the next update
    internal void SetAnchor(IAnchorable newAnchor) {
        if (deleted) return;
        anchor = newAnchor;
        SetupAnchorMode();
        SetMoveable(moveableSet, detachableSet); //the layer depends on the anchor
    }

    //shown, selected and moveable as the other point (a point added to an element next to it)
    internal void CopyStateFrom(TerrainPoint other) {
        if (deleted || other == null || other.deleted) return;
        SetActive(GO.GetEnabled(other.GetObject()));
        Select(other.selected);
        SetMoveable(other.moveableSet, other.detachableSet);
    }

    public bool IsProjectedToGround() {
        var project = false;
        foreach (var patch in links) {
            if (patch.IsProjectedToGround()) {
                project = true;
                break;
            }
        }
        return project;
    }

    public void SetActive(bool active) {
        InvalidateCustomElementState();
        GO.SetEnabled(GetObject(), active);
    }

    public void Delete() {
        if (deleted) return;
        History.UndoManager.Touch(this);
        oldPoint = GetPoint();
        GO.Destroy(GetObject());
        deleted = true;
    }

    public bool DeleteManual(IGroundable link) {
        if (deleted || link == null || !links.Contains(link)) return false;
        History.UndoManager.Touch(this);
        History.UndoManager.Touch(link);
        var res = link.RemovePoint(this);
        if (res) {
            links.Remove(link);
            if (links.Count == 0) Delete();
        }
        return res;
    }

    public PhysicsGameObject GetObject() {
        return handle ??= (PhysicsGameObject)GO.GetParent(this);
    }
}
