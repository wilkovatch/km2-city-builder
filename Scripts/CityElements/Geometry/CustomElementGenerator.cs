using System.Collections.Generic;
using Godot;
using PhysicsScriptable = Godot.StaticBody3D;
using Mesh = Godot.ArrayMesh;
using MeshRenderer = Godot.MeshInstance3D;
using MeshCollider = Godot.CollisionShape3D;
using LineRenderer = GameEngine.LineRenderer;
using GO = GameEngine.GameObject;
using GameObject = Godot.Node3D;
using V3 = GameEngine.Vector3;

//The geometry of a custom element, as built by the geometry script of its type: the meshes (one submesh per mesh), the
//lines and a collider (the meshes and a strip along each line) to select the element by clicking on it. The placeholder
//meshes are kept apart (not exported), drawn only while the element is a container whose contents draw nothing
public partial class CustomElementGenerator : PhysicsScriptable {
    const float MinLineWidth = 0.1f;
    const float MinColliderLineWidth = 0.5f;
    const float WideColliderScale = 6;
    const float LineWidthTolerance = 0.03f;

    public MeshRenderer mr;
    public Mesh m;
    MeshCollider mc;
    readonly List<(LineRenderer lr, CustomElements.GeometryLine line)> lines = new List<(LineRenderer, CustomElements.GeometryLine)>();
    bool linesShown = false;
    bool containerShown = false; //the container of the element, or an element in it, is being edited (see ShowContainerLines)
    bool trafficShown = false; //all the traffic lanes are shown (see ShowTrafficLines)
    //the placeholder meshes, under a node of their own (so that the export, which takes the first renderer, ignores them)
    GameObject placeholderContainer;
    MeshRenderer placeholderMr;
    Mesh placeholderM;
    List<Vector3> placeholderVertices = new List<Vector3>();
    List<int> placeholderIndices = new List<int>();
    bool placeholderShown = false;
    //the collider as last built from the meshes (the line strips are added to it), to rebuild it when a view toggle changes
    List<Vector3> meshColliderVertices = new List<Vector3>();
    List<int[]> meshColliderIndices = new List<int[]>();

    //the meshes as built (for the export): their textures, by submesh
    public readonly List<string> textures = new List<string>();
    //the props of the prop rule (see PropPlacement), placed along the propLines of the geometry
    public GameObject propsContainer;
    public readonly List<(string container, string meshName, GameObject obj)> props = new List<(string, string, GameObject)>();
    public readonly List<Placement> placements = new List<Placement>(); //also those without a model

    public void Initialize() {
        GO.SetLayer(this, 7);
        (mr, m) = GameEngine.Mesh.CreateMesh(GO.GetObject(this), new Material[] { MaterialManager.GetMaterial("") });
        mc = GameEngine.Mesh.CreateShapeCollider(GO.GetObject(this), null);
    }

    //most elements have neither placeholders nor props; create those nodes only when the geometry uses them
    void EnsurePlaceholder() {
        if (placeholderContainer != null) return;
        placeholderContainer = GO.Create("Placeholder");
        GO.SetParent(placeholderContainer, this);
        (placeholderMr, placeholderM) = GameEngine.Mesh.CreateMesh(placeholderContainer, new Material[] { MaterialManager.GetMaterial("") });
        GO.SetLayer(placeholderMr, 7);
        placeholderMr.Visible = false;
    }

    //the props of the prop rule of the state, for the containers of the type
    void PlaceProps(List<CustomElements.GeometryPropLine> propLines, ObjectState state, string[] containers) {
        GO.Destroy(propsContainer);
        propsContainer = null;
        props.Clear();
        placements.Clear();
        if (state.State("propRule") == null) return;
        propsContainer = GO.Create("PropsContainer");
        GO.SetParent(propsContainer, this);
        if (GetParent() is CustomElement owner && owner.Settings?.propPlacer != null) {
            PropPlacement.PlaceLines(state.State("propRule"), propLines, propsContainer, props, placements, owner);
            return;
        }
        PropPlacement.Place(state.State("propRule"), containers, container => {
            var line = propLines.Find(l => l.container == container);
            return line == null ? null : (line.startBound.ToArray(), line.endBound.ToArray());
        }, propsContainer, props, placements, (GetParent() as CustomElement)?.cityPropertiesState);
    }

    public void Rebuild(CustomElements.GeometryResult geometry, ObjectState state, string[] propsContainers) {
        textures.Clear();
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int[]>();
        var materials = new List<Material>();
        var pickVertices = new List<Vector3>();
        var pickIndices = new List<int>();
        var phVertices = new List<Vector3>();
        var phUVs = new List<Vector2>();
        var phIndices = new List<int[]>();
        var phMaterials = new List<Material>();
        foreach (var mesh in geometry.meshes) {
            if (mesh.placeholder) {
                var phOffset = phVertices.Count;
                phVertices.AddRange(mesh.vertices);
                phUVs.AddRange(mesh.uvs);
                phIndices.Add(mesh.triangles.ConvertAll(i => i + phOffset).ToArray());
                var phTexture = mesh.texture == null ? "" : MaterialManager.GetTextureName(state, mesh.texture);
                phMaterials.Add(mesh.color.HasValue ? MaterialManager.GetHandleMaterial(mesh.color.Value)
                    : MaterialManager.GetMaterial(string.IsNullOrEmpty(phTexture) ? "_TRANSPARENT_" : phTexture, false, mesh.fileWrap));
                continue;
            }
            if (mesh.pickOnly) {
                var pickOffset = pickVertices.Count;
                pickVertices.AddRange(mesh.vertices);
                foreach (var i in mesh.triangles) pickIndices.Add(i + pickOffset);
                continue;
            }
            var offset = vertices.Count;
            vertices.AddRange(mesh.vertices);
            uvs.AddRange(mesh.uvs);
            var submesh = new int[mesh.triangles.Count];
            for (int i = 0; i < submesh.Length; i++) submesh[i] = mesh.triangles[i] + offset;
            indices.Add(submesh);
            var texture = mesh.color.HasValue ? "_HANDLE_" : mesh.texture == null ? "" : MaterialManager.GetTextureName(state, mesh.texture);
            textures.Add(texture);
            //a mesh without a texture or solid colour is not drawn
            materials.Add(mesh.color.HasValue ? MaterialManager.GetHandleMaterial(mesh.color.Value)
                : MaterialManager.GetMaterial(string.IsNullOrEmpty(texture) ? "_TRANSPARENT_" : texture, false, mesh.fileWrap));
        }
        if (indices.Count == 0) {
            GameEngine.Mesh.Clear(m);
        } else {
            GameEngine.Mesh.AssignMaterials(mr, materials.ToArray());
            GameEngine.Mesh.AssignData(m, materials.ToArray(), indices, vertices, uvs, GO.GetName(this));
        }
        RebuildLines(geometry.lines, state);
        var colliderIndices = new List<int[]>(indices);
        if (pickIndices.Count > 0) {
            var pickOffset = vertices.Count;
            vertices.AddRange(pickVertices);
            colliderIndices.Add(pickIndices.ConvertAll(i => i + pickOffset).ToArray());
        }
        meshColliderVertices = vertices;
        meshColliderIndices = colliderIndices;
        if (phIndices.Count == 0) {
            GameEngine.Mesh.Clear(placeholderM);
        } else {
            EnsurePlaceholder();
            GameEngine.Mesh.AssignMaterials(placeholderMr, phMaterials.ToArray());
            GameEngine.Mesh.AssignData(placeholderM, phMaterials.ToArray(), phIndices, phVertices, phUVs, GO.GetName(this) + " placeholder");
        }
        placeholderVertices = phVertices;
        placeholderIndices = new List<int>();
        foreach (var submesh in phIndices) placeholderIndices.AddRange(submesh);
        RebuildCollider(geometry.lines);
        PlaceProps(geometry.propLines, state, propsContainers);
        if (geometry.props.Count > 0 && GetParent() is CustomElement placer) {
            if (propsContainer == null) {
                propsContainer = GO.Create("PropsContainer");
                GO.SetParent(propsContainer, this);
            }
            var settings = placer.Settings.propPlacer; //null: the props of a geometry script, with their own settings
            foreach (var prop in geometry.props) {
                if (settings != null) {
                    prop.meshTransform = settings.meshTransform;
                    prop.autoYOffset = settings.autoYOffset;
                }
                PropPlacement.Add(prop, propsContainer, props, placements);
            }
        }
    }

    void RebuildLines(List<CustomElements.GeometryLine> newLines, ObjectState state) {
        while (lines.Count > newLines.Count) {
            GO.Destroy(lines[lines.Count - 1].lr);
            lines.RemoveAt(lines.Count - 1);
        }
        for (int i = 0; i < newLines.Count; i++) {
            var line = newLines[i];
            var lr = i < lines.Count ? lines[i].lr : GO.CreateLineRenderer(GO.GetObject(this), "Line " + i);
            if (i < lines.Count) lines[i] = (lr, line);
            else lines.Add((lr, line));
            var points = new List<Vector3>(line.points);
            if (line.closed) points.Add(points[0]);
            lr.SetPositions(points.ToArray());
            var texture = line.texture != null ? MaterialManager.GetTextureName(state, line.texture) : null;
            lr.material = !string.IsNullOrEmpty(texture) ? MaterialManager.GetMaterial(texture)
                : line.drawnThrough ? MaterialManager.GetDrawnThroughLineMaterial(line.color) : MaterialManager.GetHandleMaterial(line.color);
            lr.drawnThrough = line.drawnThrough;
            lr.colliderLayer = line.wideCollider ? GameEngine.Raycast.LinePickLayer : -1;
            lr.colliderScale = line.wideCollider ? WideColliderScale : 0;
            lr.heightOffset = line.heightOffset;
            lr.arrowDirection = line.arrowDirection;
            if (line.width.HasValue) {
                lr.startWidth = line.width.Value;
                lr.endWidth = line.width.Value;
                lr.frameUpdate = null;
            } else {
                lr.startWidth = MinLineWidth;
                lr.endWidth = MinLineWidth;
                lr.frameUpdate = () => UpdateLineWidth(lr);
            }
            lr.enabled = IsShown(line);
        }
    }

    //an always shown line is hidden by its view toggle while it's off, unless the element is edited
    static bool AlwaysShown(CustomElements.GeometryLine line) {
        return line.always && Rendering.ViewToggles.IsOn(line.toggle);
    }

    bool IsShown(CustomElements.GeometryLine line) {
        return AlwaysShown(line) || linesShown || (line.withContainer && containerShown) || (line.traffic && trafficShown);
    }

    //a thin line keeps about the same size on screen
    void UpdateLineWidth(LineRenderer lr) {
        if (!lr.IsVisibleInTree() || lr.positionCount < 2) return;
        var cam = GameEngine.Camera.Get(this);
        if (cam == null) return;
        var points = new List<Vector3>();
        for (int i = 0; i < lr.positionCount; i++) points.Add(lr.GetPosition(i));
        var camPos = GO.GetPosition(cam);
        var dist = V3.Distance(GeometryHelper.ClosestPointToCurve(camPos, points, out _), camPos);
        var width = Mathf.Max(MinLineWidth * (dist / 20.0f), MinLineWidth);
        //a small change isn't worth rebuilding the line at every frame the camera moves
        if (Mathf.Abs(width - lr.startWidth) <= lr.startWidth * LineWidthTolerance) return;
        lr.startWidth = width;
        lr.endWidth = width;
    }

    //the lines not shown always are shown while the element is edited
    public void ShowLines(bool show) {
        linesShown = show;
        foreach (var (lr, line) in lines) {
            if (lr != null) lr.enabled = IsShown(line);
        }
    }

    //the lines shown with the container (withContainer) are shown while it, or an element in it, is being edited
    public void ShowContainerLines(bool show) {
        if (containerShown == show) return;
        containerShown = show;
        ShowLines(linesShown);
    }

    //the traffic lines are shown by "Show all traffic lanes", until the roads are hidden again (see ElementManager)
    public void ShowTrafficLines(bool show) {
        if (trafficShown == show) return;
        trafficShown = show;
        ShowLines(linesShown);
    }

    //whether the element draws a mesh (not counting the placeholders)
    public bool DrawsMesh() {
        return textures.Exists(t => !string.IsNullOrEmpty(t));
    }

    public bool HasPlaceholder() {
        return placeholderIndices.Count > 0;
    }

    //the placeholder meshes are shown (and can be clicked) while the contents of the element draw nothing
    public void ShowPlaceholder(bool show) {
        if (placeholderShown == show) return;
        placeholderShown = show;
        if (placeholderMr != null) placeholderMr.Visible = show;
        RebuildCollider(lines.ConvertAll(l => l.line));
    }

    //after a view toggle changed
    public void RefreshVisibility() {
        ShowLines(linesShown);
        RebuildCollider(lines.ConvertAll(l => l.line));
    }

    void RebuildCollider(List<CustomElements.GeometryLine> newLines) {
        var cVertices = new List<Vector3>(meshColliderVertices);
        var cIndices = new List<int>();
        foreach (var submesh in meshColliderIndices) cIndices.AddRange(submesh);
        if (placeholderShown && placeholderIndices.Count > 0) {
            var offset = cVertices.Count;
            cVertices.AddRange(placeholderVertices);
            foreach (var i in placeholderIndices) cIndices.Add(i + offset);
        }
        foreach (var line in newLines) {
            if (!AlwaysShown(line)) continue; //the lines shown only while the element is edited (or hidden by a view toggle) can't be clicked
            if (line.wideCollider) continue; //it has its own, not a surface for what's projected on the element
            var width = Mathf.Max(line.width ?? 0, MinColliderLineWidth);
            var points = new List<Vector3>(line.points);
            if (line.closed) points.Add(points[0]);
            for (int i = 0; i < points.Count - 1; i++) {
                var a = points[i] + V3.up * line.heightOffset;
                var b = points[i + 1] + V3.up * line.heightOffset;
                var dir = b - a;
                if (dir.LengthSquared() < 1e-8f) continue;
                var cross = V3.Cross(V3.up, dir);
                var side = (cross.LengthSquared() > 1e-8f ? V3.Normalize(cross) : Vector3.Right) * (width * 0.5f);
                var n = cVertices.Count;
                cVertices.Add(a - side);
                cVertices.Add(a + side);
                cVertices.Add(b - side);
                cVertices.Add(b + side);
                cIndices.AddRange(new[] { n, n + 2, n + 1, n + 1, n + 2, n + 3 });
            }
        }
        GameEngine.Mesh.RefreshCollider(mc, cVertices, cIndices);
    }

    public void Clear() {
        GameEngine.Mesh.Clear(m);
        foreach (var (lr, _) in lines) GO.Destroy(lr);
        lines.Clear();
        textures.Clear();
        meshColliderVertices = new List<Vector3>();
        meshColliderIndices = new List<int[]>();
        GameEngine.Mesh.Clear(placeholderM);
        placeholderVertices = new List<Vector3>();
        placeholderIndices = new List<int>();
        GameEngine.Mesh.RefreshCollider(null, mc, false);
        PlaceProps(new List<CustomElements.GeometryPropLine>(), new ObjectState(), null);
    }
}
