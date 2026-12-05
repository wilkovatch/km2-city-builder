using System.Collections.Generic;
using Godot;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;
using StampValues = CityElements.Types.Runtime.TerrainStampType.Values;

//Conforms the heightmap terrain to the elements, for the cores whose terrain is the real ground (CoreTerrainSettings):
//the base heights (sculpted, saved, projected onto) stay as they are, and the terrain drawn, collided with and exported is
//the base with the stamps of the elements (GameEngine.Terrain.SetConformedHeights). A stamp is made from the up-facing
//triangles of the element's mesh (or from its footprints, TerrainFootprint: the outlines of the buildings, the shapes
//given by the geometry scripts of the custom elements): the samples under them go to the lowest such surface minus the
//depth of the type, and a shoulder blends back to the base. The elements follow the base, so the stamps don't feed back
//into them, and moving or deleting an element gives the original ground back. Only the areas of the changed elements
//and of the base edits are recomputed.
public class TerrainConformer {
    //a triangle of a stamp in grid coordinates (x, row), with the heights of its corners
    struct Triangle {
        public Vector2 a, b, c;
        public float ya, yb, yc;
    }

    //the triangles of a stamp, and those only cutting holes
    struct Shape {
        public List<Triangle> triangles, holes;
    }

    //the samples of a stamp: footprint (weight 1) and shoulder (weight < 1), with the target height in meters
    class Stamp {
        public int version;
        public Rect2I rect; //grid area of the samples (x, row), empty if none
        public int[] cells = new int[0]; //row * columns + x
        public float[] targets = new float[0];
        public float[] weights = new float[0];
        public float maxRaise, maxLower;
        public int priority;
        public bool hole; //the footprint is a hole
        public int[] holeCells = new int[0]; //the samples cut by the hole footprints (TerrainFootprint.hole)
        public string paintLayer; //painted under the footprint (and blended over the shoulder with paintFalloff), null for none
        public bool paintFalloff;
        public float[] paintWeights; //the strength of the paint of each cell (anti-aliased edge), null without paintLayer
    }

    //the samples a terrain patch paints, with the strength of each (anti-aliased edge)
    class Paint {
        public int version;
        public int order; //the patches painted later win
        public Rect2I rect;
        public int[] cells = new int[0];
        public float[] weights = new float[0];
        public string layer; //by name (see TerrainLayerSet)
    }

    readonly Dictionary<object, Stamp> stamps = new Dictionary<object, Stamp>();
    readonly Dictionary<TerrainPatch, Paint> paints = new Dictionary<TerrainPatch, Paint>();
    CoreTerrainSettings settings;
    TerrainLayerSet layerSet;
    int layerRevision = -1;
    readonly List<Rect2I> dirty = new List<Rect2I>();
    Node3D terrain;
    int columns, rows;
    float pixelSize, origin;
    const int TileSize = 512; //the recomputed areas are split in tiles of at most this size

    public bool Active { get; private set; }

    public void Reset() {
        stamps.Clear();
        paints.Clear();
        dirty.Clear();
        terrain = null;
        texturesKey = null;
        layerRevision = -1;
    }

    //called by ElementManager after the elements were rebuilt; elementsChanged: false if only the base may have changed
    public void Update(ElementManager manager, bool elementsChanged) {
        var terrainObj = manager.builder?.helper?.terrainObj;
        if (terrainObj == null || !GodotObject.IsInstanceValid(terrainObj)) return;
        settings = CoreTerrainSettings.Get();
        layerSet = manager.TerrainLayers;
        var active = settings != null && settings.conform && layerSet != null;
        if (!active) {
            if (Active) {
                GameEngine.Terrain.SetConformEnabled(terrainObj, false);
                GameEngine.Terrain.SetTextureLayers(terrainObj, null);
                Reset();
            }
            Active = false;
            return;
        }
        if (terrainObj != terrain) {
            //a new terrain (new city, rotation, ...): every stamp is made again
            Reset();
            terrain = terrainObj;
            elementsChanged = true;
        }
        Active = true;
        GameEngine.Terrain.SetConformEnabled(terrainObj, true);
        columns = GameEngine.Terrain.GetHeightmapResolution(terrainObj);
        rows = columns;
        pixelSize = GameEngine.Terrain.GetPixelSize(terrainObj);
        origin = -GameEngine.Terrain.GetSize(terrainObj) * 0.5f;
        if (layerSet.Revision != layerRevision) {
            //the layers of the city changed: all painted again
            layerRevision = layerSet.Revision;
            GameEngine.Terrain.SetLayerColors(terrainObj, LayerColors(layerSet), 1);
            UpdateTextures(terrainObj);
            if (columns >= 2) dirty.Add(new Rect2I(0, 0, columns, rows));
        }
        if (columns < 2) return;

        var edits = GameEngine.Terrain.TakeBaseEdits(terrainObj, out var replaced);
        if (replaced) dirty.Add(new Rect2I(0, 0, columns, rows));
        else dirty.AddRange(edits);
        if (elementsChanged) UpdateStamps(manager);
        if (dirty.Count == 0) return;
        //the heights first: the auto-paint rules read the slopes of the conformed terrain, one sample around the area too
        var tiles = new List<Rect2I>();
        foreach (var rect in MergeRects(dirty)) {
            for (int z = rect.Position.Y; z < rect.End.Y; z += TileSize) {
                for (int x = rect.Position.X; x < rect.End.X; x += TileSize) {
                    tiles.Add(new Rect2I(x, z, System.Math.Min(TileSize, rect.End.X - x), System.Math.Min(TileSize, rect.End.Y - z)));
                }
            }
        }
        foreach (var tile in tiles) RecomputeHeights(tile);
        var grid = new Rect2I(0, 0, columns, rows);
        var layerRects = new List<Rect2I>();
        foreach (var tile in tiles) layerRects.Add(layerSet.autoPaint.Count > 0 ? tile.Grow(1).Intersection(grid) : tile);
        foreach (var rect in layerSet.autoPaint.Count > 0 ? MergeRects(layerRects) : layerRects) {
            for (int z = rect.Position.Y; z < rect.End.Y; z += TileSize) {
                for (int x = rect.Position.X; x < rect.End.X; x += TileSize) {
                    RecomputeLayers(new Rect2I(x, z, System.Math.Min(TileSize, rect.End.X - x), System.Math.Min(TileSize, rect.End.Y - z)));
                }
            }
        }
        dirty.Clear();
        GameEngine.Terrain.SyncHeightmap(terrainObj);
    }

    //every stamp is made again (after a change of the core, or for the API)
    public void RefreshAll(ElementManager manager) {
        Reset();
        Update(manager, true);
    }

    void UpdateStamps(ElementManager manager) {
        var seen = new HashSet<object>();
        foreach (var road in manager.roads) {
            if (road == null || road.deleted) continue;
            var values = road.ghost ? null : road.terrainStamp;
            UpdateStamp(road, values, road.terrainStampVersion, seen, () => MeshShape(new List<Node3D> { GO.GetObject(road.generator) }));
        }
        foreach (var intersection in manager.intersections) {
            if (intersection == null || intersection.IsDeleted()) continue;
            var values = intersection.ghost ? null : intersection.terrainStamp;
            UpdateStamp(intersection, values, intersection.terrainStampVersion, seen, () => {
                var res = new List<Node3D> { GO.GetObject(intersection.generator) };
                foreach (var roadThrough in intersection.GetRoadsThrough()) {
                    var generator = GS.FindRecursive<RoadGenerator>(roadThrough);
                    if (generator != null) res.Add(GO.GetObject(generator));
                }
                return MeshShape(res);
            });
        }
        //the buildings by their footprints (TerrainStampInfo.level)
        foreach (var line in manager.buildings) {
            if (line == null || line.IsDeleted()) continue;
            var values = line.terrainStamp;
            UpdateStamp(line, values, line.terrainStampVersion, seen, () => FootprintShape(line.terrainFootprints, values.level));
        }
        foreach (var building in manager.polygonalBuildings) {
            if (building == null || building.IsDeleted()) continue;
            var values = building.terrainStamp;
            UpdateStamp(building, values, building.terrainStampVersion, seen, () => FootprintShape(building.terrainFootprints, values.level));
        }
        //the custom elements by the footprints of their geometry script, else by their mesh
        foreach (var element in manager.customElements) {
            if (element == null || element.IsDeleted()) continue;
            var values = element.terrainStamp;
            UpdateStamp(element, values, element.terrainStampVersion, seen, () => element.terrainFootprints != null
                ? FootprintShape(element.terrainFootprints, values.level) : MeshShape(new List<Node3D> { element.generator?.mr }));
        }
        var removed = new List<object>();
        foreach (var entry in stamps) {
            if (!seen.Contains(entry.Key)) removed.Add(entry.Key);
        }
        foreach (var element in removed) {
            AddDirty(stamps[element].rect);
            stamps.Remove(element);
        }
        UpdatePaints(manager);
    }

    void UpdatePaints(ElementManager manager) {
        var seen = new HashSet<TerrainPatch>();
        for (int i = 0; i < manager.patches.Count; i++) {
            var patch = manager.patches[i];
            if (patch == null || patch.IsDeleted() || patch.terrainPaintLayer == null) continue;
            seen.Add(patch);
            paints.TryGetValue(patch, out var paint);
            if (paint != null && paint.version == patch.terrainPaintVersion) {
                if (paint.order != i) {
                    paint.order = i;
                    AddDirty(paint.rect);
                }
                continue;
            }
            if (paint != null) AddDirty(paint.rect);
            paint = BuildPaint(patch.GetPerimeterPoints(), patch.terrainPaintLayer);
            paint.version = patch.terrainPaintVersion;
            paint.order = i;
            paints[patch] = paint;
            AddDirty(paint.rect);
        }
        var removed = new List<TerrainPatch>();
        foreach (var entry in paints) {
            if (!seen.Contains(entry.Key)) removed.Add(entry.Key);
        }
        foreach (var patch in removed) {
            AddDirty(paints[patch].rect);
            paints.Remove(patch);
        }
    }

    //the strength of a paint at a signed distance (grid units, > 0 inside) from its edge: a ramp one sample wide centred on
    //the edge, so the blend interpolated between the samples puts the edge where it is instead of on a staircase of samples
    static float EdgeWeight(float signedDistance) => Mathf.Clamp(0.5f + signedDistance, 0, 1);

    //the samples inside the outline (even-odd rule) and those within half a sample of it, weighted by EdgeWeight
    Paint BuildPaint(List<Vector3> perimeter, string layer) {
        var paint = new Paint { layer = layer };
        if (perimeter.Count < 3) return paint;
        var polygon = perimeter.ConvertAll(ToGrid);
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var p in polygon) {
            minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
        }
        int x0 = System.Math.Max(0, Mathf.CeilToInt(minX - 0.5f)), x1 = System.Math.Min(columns - 1, Mathf.FloorToInt(maxX + 0.5f));
        int z0 = System.Math.Max(0, Mathf.CeilToInt(minZ - 0.5f)), z1 = System.Math.Min(rows - 1, Mathf.FloorToInt(maxZ + 0.5f));
        if (x1 < x0 || z1 < z0) return paint;
        int w = x1 - x0 + 1, h = z1 - z0 + 1;
        var inside = new bool[w * h];
        var crossings = new List<float>();
        for (int z = z0; z <= z1; z++) {
            crossings.Clear();
            for (int i = 0; i < polygon.Count; i++) {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if ((a.Y <= z) == (b.Y <= z)) continue;
                crossings.Add(a.X + (z - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            crossings.Sort();
            for (int i = 0; i + 1 < crossings.Count; i += 2) {
                int from = System.Math.Max(x0, Mathf.CeilToInt(crossings[i])), to = System.Math.Min(x1, Mathf.FloorToInt(crossings[i + 1]));
                for (int x = from; x <= to; x++) inside[(z - z0) * w + x - x0] = true;
            }
        }
        //the distance to the outline of the samples near it (within 1 sample of an edge)
        var distance = new float[w * h];
        System.Array.Fill(distance, float.MaxValue);
        for (int i = 0; i < polygon.Count; i++) {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            ForSamplesNear(a, b, 1, x0, z0, x1, z1, (x, z) => {
                var index = (z - z0) * w + x - x0;
                distance[index] = Mathf.Min(distance[index], SegmentDistance(new Vector2(x, z), a, b));
            });
        }
        var cells = new List<int>();
        var weights = new List<float>();
        for (int i = 0; i < inside.Length; i++) {
            var d = distance[i] == float.MaxValue ? 1 : distance[i];
            var weight = EdgeWeight(inside[i] ? d : -d);
            if (weight <= 0) continue;
            cells.Add((i / w + z0) * columns + i % w + x0);
            weights.Add(weight);
        }
        paint.cells = cells.ToArray();
        paint.weights = weights.ToArray();
        if (cells.Count > 0) paint.rect = new Rect2I(x0, z0, w, h);
        return paint;
    }

    //the distance of a point from a segment
    static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b) {
        var ab = b - a;
        var length2 = ab.LengthSquared();
        var t = length2 > 0 ? Mathf.Clamp((p - a).Dot(ab) / length2, 0, 1) : 0;
        return p.DistanceTo(a + ab * t);
    }

    //the grid samples (within x0-x1, z0-z1) that can be within range of a segment: row by row, the part of the segment
    //in the rows around it, so a long diagonal edge doesn't visit its whole bounding box
    static void ForSamplesNear(Vector2 a, Vector2 b, float range, int x0, int z0, int x1, int z1, System.Action<int, int> action) {
        int fromZ = System.Math.Max(z0, Mathf.CeilToInt(Mathf.Min(a.Y, b.Y) - range));
        int toZ = System.Math.Min(z1, Mathf.FloorToInt(Mathf.Max(a.Y, b.Y) + range));
        for (int z = fromZ; z <= toZ; z++) {
            //the x extent of the segment between the rows z - range and z + range
            float lo = z - range, hi = z + range;
            float sx0, sx1;
            if (Mathf.Abs(b.Y - a.Y) < 1e-6f) {
                sx0 = Mathf.Min(a.X, b.X); sx1 = Mathf.Max(a.X, b.X);
            } else {
                var t0 = Mathf.Clamp((lo - a.Y) / (b.Y - a.Y), 0, 1);
                var t1 = Mathf.Clamp((hi - a.Y) / (b.Y - a.Y), 0, 1);
                var xa = a.X + (b.X - a.X) * t0;
                var xb = a.X + (b.X - a.X) * t1;
                sx0 = Mathf.Min(xa, xb); sx1 = Mathf.Max(xa, xb);
            }
            int fromX = System.Math.Max(x0, Mathf.CeilToInt(sx0 - range)), toX = System.Math.Min(x1, Mathf.FloorToInt(sx1 + range));
            for (int x = fromX; x <= toX; x++) action(x, z);
        }
    }

    //the tint of the layers in the editor: none for the default layer
    //the textured display (core terrain display "textures"): the textures of the layers, from the city folders, else from
    //the core's common template files (the layer colour where missing), loaded again when the terrain, the city or the core settings change
    object texturesKey;

    void UpdateTextures(Node3D terrainObj) {
        var key = (terrainObj, layerSet.Revision, settings.Textured, PreferencesManager.workingDirectory);
        if (key.Equals(texturesKey)) return;
        texturesKey = key;
        if (!settings.Textured || layerSet.layers.Count == 0) {
            GameEngine.Terrain.SetTextureLayers(terrainObj, null);
            return;
        }
        var res = new GameEngine.Terrain.TextureLayer[layerSet.layers.Count];
        for (int i = 0; i < res.Length; i++) {
            var layer = layerSet.layers[i];
            res[i] = new GameEngine.Terrain.TextureLayer {
                Color = layerSet.ColorOf(layer),
                Size = layer.textureSize
            };
            if (string.IsNullOrEmpty(layer.texture)) continue;
            try {
                var path = Operations.TerrainLayers.FindTexture(layer.texture);
                if (path != null) res[i].Albedo = GameEngine.Texture.GetSampleableImage(TextureImporter.LoadTexture(path));
                else GameEngine.LogWarning("The texture " + layer.texture + " of the terrain layer " + layer.name + " was not found, its colour is used.");
            } catch (System.Exception e) {
                GameEngine.LogWarning("Could not load the texture " + layer.texture + " of the terrain layer " + layer.name + ": " + e.Message);
            }
        }
        GameEngine.Terrain.SetTextureLayers(terrainObj, res);
    }

    static Color[] LayerColors(TerrainLayerSet set) {
        var res = new Color[set.layers.Count];
        for (int i = 0; i < res.Length; i++) {
            var layer = set.layers[i];
            var c = set.ColorOf(layer);
            res[i] = new Color(c.R, c.G, c.B, layer.id == set.defaultLayer ? 0 : 0.75f);
        }
        return res;
    }

    void UpdateStamp(object element, StampValues values, int version, HashSet<object> seen, System.Func<Shape> shape) {
        var enabled = values != null && values.enabled;
        stamps.TryGetValue(element, out var stamp);
        if (enabled) seen.Add(element);
        if (stamp != null && stamp.version == version && enabled) return;
        if (stamp != null) AddDirty(stamp.rect);
        if (!enabled) return;
        stamp = Build(shape(), values);
        stamp.version = version;
        stamps[element] = stamp;
        AddDirty(stamp.rect);
    }

    void AddDirty(Rect2I rect) {
        if (rect.Size.X > 0 && rect.Size.Y > 0) dirty.Add(rect);
    }

    static List<Rect2I> MergeRects(List<Rect2I> rects) {
        var res = new List<Rect2I>();
        foreach (var rect in rects) {
            var merged = rect;
            bool again = true;
            while (again) {
                again = false;
                for (int i = 0; i < res.Count; i++) {
                    if (!res[i].Intersects(merged)) continue;
                    merged = merged.Merge(res[i]);
                    res.RemoveAt(i);
                    again = true;
                    break;
                }
            }
            res.Add(merged);
        }
        return res;
    }

    // Stamps

    //the grid position (fractional) of a point of the program
    Vector2 ToGrid(Vector3 p) => new Vector2((p.X - origin) / pixelSize, (p.Z - origin) / pixelSize);

    //the up-facing triangles of the meshes of the objects
    Shape MeshShape(List<Node3D> objects) {
        var res = new Shape { triangles = new List<Triangle>(), holes = new List<Triangle>() };
        foreach (var obj in objects) {
            var mr = GameEngine.Mesh.RetrieveMeshRenderer(obj);
            if (mr == null || GameEngine.Mesh.RetrieveMesh(mr) is not ArrayMesh m || m.GetSurfaceCount() == 0) continue;
            var vertices = GameEngine.Mesh.GetVertices(m);
            var normals = GameEngine.Mesh.GetNormals(m);
            for (int s = 0; s < m.GetSurfaceCount(); s++) {
                var indices = GameEngine.Mesh.GetIndices(m, s);
                for (int i = 0; i + 2 < indices.Length; i += 3) {
                    int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                    if (normals.Length == vertices.Length && (normals[i0].Y + normals[i1].Y + normals[i2].Y) / 3 < 0.5f) continue;
                    res.triangles.Add(GridTriangle(vertices[i0], vertices[i1], vertices[i2]));
                }
            }
        }
        return res;
    }

    Triangle GridTriangle(Vector3 a, Vector3 b, Vector3 c) {
        return new Triangle { a = ToGrid(a), b = ToGrid(b), c = ToGrid(c), ya = a.Y, yb = b.Y, yc = c.Y };
    }

    //the triangles of the footprints: the outlines triangulated (an outline crossing itself is skipped), levelled
    //(TerrainStampInfo.level: null keeps the heights of the points)
    Shape FootprintShape(List<TerrainFootprint> footprints, string level) {
        var res = new Shape { triangles = new List<Triangle>(), holes = new List<Triangle>() };
        if (footprints == null) return res;
        foreach (var footprint in footprints) {
            List<Vector3> vertices;
            List<int> indices;
            if (footprint.outline != null) {
                vertices = new List<Vector3>();
                foreach (var p in footprint.outline) {
                    if (vertices.Count > 0 && new Vector2(p.X - vertices[^1].X, p.Z - vertices[^1].Z).LengthSquared() < 1e-8f) continue;
                    vertices.Add(p);
                }
                while (vertices.Count > 1 && new Vector2(vertices[0].X - vertices[^1].X, vertices[0].Z - vertices[^1].Z).LengthSquared() < 1e-8f) vertices.RemoveAt(vertices.Count - 1);
                if (vertices.Count < 3) continue;
                var polygon = new Vector2[vertices.Count];
                for (int i = 0; i < polygon.Length; i++) polygon[i] = new Vector2(vertices[i].X, vertices[i].Z);
                indices = new List<int>(Geometry2D.TriangulatePolygon(polygon));
            } else {
                vertices = footprint.vertices;
                indices = footprint.triangles;
            }
            if (vertices == null || indices == null || indices.Count < 3) continue;
            if (level != null && !footprint.hole) {
                float low = float.MaxValue, high = float.MinValue, sum = 0;
                foreach (var v in vertices) {
                    low = Mathf.Min(low, v.Y);
                    high = Mathf.Max(high, v.Y);
                    sum += v.Y;
                }
                var y = level == "lowest" ? low : level == "highest" ? high : sum / vertices.Count;
                vertices = vertices.ConvertAll(v => new Vector3(v.X, y, v.Z));
            }
            var target = footprint.hole ? res.holes : res.triangles;
            for (int i = 0; i + 2 < indices.Count; i += 3) {
                int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= vertices.Count || i1 >= vertices.Count || i2 >= vertices.Count) continue;
                target.Add(GridTriangle(vertices[i0], vertices[i1], vertices[i2]));
            }
        }
        return res;
    }

    //the samples inside the triangles (within the grid)
    List<int> TriangleCells(List<Triangle> triangles) {
        const float epsilon = 1e-4f;
        var res = new HashSet<int>();
        foreach (var t in triangles) {
            var area = Cross(t.b - t.a, t.c - t.a);
            if (Mathf.Abs(area) < 1e-9f) continue;
            int tx0 = System.Math.Max(0, Mathf.CeilToInt(Mathf.Min(t.a.X, Mathf.Min(t.b.X, t.c.X)) - epsilon));
            int tx1 = System.Math.Min(columns - 1, Mathf.FloorToInt(Mathf.Max(t.a.X, Mathf.Max(t.b.X, t.c.X)) + epsilon));
            int tz0 = System.Math.Max(0, Mathf.CeilToInt(Mathf.Min(t.a.Y, Mathf.Min(t.b.Y, t.c.Y)) - epsilon));
            int tz1 = System.Math.Min(rows - 1, Mathf.FloorToInt(Mathf.Max(t.a.Y, Mathf.Max(t.b.Y, t.c.Y)) + epsilon));
            for (int z = tz0; z <= tz1; z++) {
                for (int x = tx0; x <= tx1; x++) {
                    var p = new Vector2(x, z);
                    var wa = Cross(t.b - p, t.c - p) / area;
                    var wb = Cross(t.c - p, t.a - p) / area;
                    if (wa >= -epsilon && wb >= -epsilon && 1 - wa - wb >= -epsilon) res.Add(z * columns + x);
                }
            }
        }
        var list = new List<int>(res);
        list.Sort();
        return list;
    }

    static Rect2I CellsRect(IEnumerable<int> cells, int columns) {
        int rx0 = int.MaxValue, rz0 = int.MaxValue, rx1 = int.MinValue, rz1 = int.MinValue;
        foreach (var cell in cells) {
            int x = cell % columns, z = cell / columns;
            rx0 = System.Math.Min(rx0, x); rx1 = System.Math.Max(rx1, x);
            rz0 = System.Math.Min(rz0, z); rz1 = System.Math.Max(rz1, z);
        }
        return rx0 > rx1 ? new Rect2I() : new Rect2I(rx0, rz0, rx1 - rx0 + 1, rz1 - rz0 + 1);
    }

    Stamp Build(Shape shape, StampValues values) {
        var stamp = BuildSurface(shape.triangles, values);
        if (shape.holes.Count > 0) {
            stamp.holeCells = TriangleCells(shape.holes).ToArray();
            var holeRect = CellsRect(stamp.holeCells, columns);
            if (holeRect.Size.X > 0) stamp.rect = stamp.rect.Size.X > 0 ? stamp.rect.Merge(holeRect) : holeRect;
        }
        return stamp;
    }

    Stamp BuildSurface(List<Triangle> triangles, StampValues values) {
        var stamp = new Stamp {
            maxRaise = values.maxRaise, maxLower = values.maxLower, priority = values.priority, hole = values.hole,
            paintLayer = values.paintLayer, paintFalloff = values.paintFalloff
        };
        if (triangles.Count == 0) return stamp;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var t in triangles) {
            minX = Mathf.Min(minX, Mathf.Min(t.a.X, Mathf.Min(t.b.X, t.c.X)));
            maxX = Mathf.Max(maxX, Mathf.Max(t.a.X, Mathf.Max(t.b.X, t.c.X)));
            minZ = Mathf.Min(minZ, Mathf.Min(t.a.Y, Mathf.Min(t.b.Y, t.c.Y)));
            maxZ = Mathf.Max(maxZ, Mathf.Max(t.a.Y, Mathf.Max(t.b.Y, t.c.Y)));
        }

        //the local area: the footprint and its shoulder (and the anti-aliased edge of the paint), within the grid
        var paintMargin = values.paintMargin / pixelSize; //in samples
        var paints = stamp.paintLayer != null;
        var reach = Mathf.Max(values.margin + values.falloff, paints ? values.paintMargin + pixelSize : 0);
        int border = Mathf.CeilToInt(reach / pixelSize) + 1;
        int x0 = System.Math.Max(0, Mathf.FloorToInt(minX) - border), z0 = System.Math.Max(0, Mathf.FloorToInt(minZ) - border);
        int x1 = System.Math.Min(columns - 1, Mathf.CeilToInt(maxX) + border), z1 = System.Math.Min(rows - 1, Mathf.CeilToInt(maxZ) + border);
        if (x1 < x0 || z1 < z0) return stamp;
        int w = x1 - x0 + 1, h = z1 - z0 + 1;
        var surface = new float[w * h];
        System.Array.Fill(surface, float.PositiveInfinity);

        //the lowest up-facing surface over each sample, and the lowest within one sample of it: the terrain between two
        //samples is interpolated, so a sample under a raised part (a sidewalk) next to a lower one (the road) would lift
        //the terrain through the lower surface in a staircase along the step. The samples under the footprint go down to
        //the surfaces near them (the plane of the triangle at the sample, within the heights of the triangle, so a steep
        //face doesn't pull them down further), and the terrain rises under the raised part instead
        const float epsilon = 1e-4f;
        var near = new float[w * h];
        System.Array.Fill(near, float.PositiveInfinity);
        foreach (var t in triangles) {
            var area = Cross(t.b - t.a, t.c - t.a);
            if (Mathf.Abs(area) < 1e-9f) continue;
            float minY = Mathf.Min(t.ya, Mathf.Min(t.yb, t.yc)), maxY = Mathf.Max(t.ya, Mathf.Max(t.yb, t.yc));
            int tx0 = System.Math.Max(x0, Mathf.CeilToInt(Mathf.Min(t.a.X, Mathf.Min(t.b.X, t.c.X)) - 1 - epsilon));
            int tx1 = System.Math.Min(x1, Mathf.FloorToInt(Mathf.Max(t.a.X, Mathf.Max(t.b.X, t.c.X)) + 1 + epsilon));
            int tz0 = System.Math.Max(z0, Mathf.CeilToInt(Mathf.Min(t.a.Y, Mathf.Min(t.b.Y, t.c.Y)) - 1 - epsilon));
            int tz1 = System.Math.Min(z1, Mathf.FloorToInt(Mathf.Max(t.a.Y, Mathf.Max(t.b.Y, t.c.Y)) + 1 + epsilon));
            for (int z = tz0; z <= tz1; z++) {
                for (int x = tx0; x <= tx1; x++) {
                    var p = new Vector2(x, z);
                    var wa = Cross(t.b - p, t.c - p) / area;
                    var wb = Cross(t.c - p, t.a - p) / area;
                    var wc = 1 - wa - wb;
                    var y = wa * t.ya + wb * t.yb + wc * t.yc;
                    var index = (z - z0) * w + (x - x0);
                    if (wa >= -epsilon && wb >= -epsilon && wc >= -epsilon) {
                        if (y < surface[index]) surface[index] = y;
                    } else if (Mathf.Min(SegmentDistance(p, t.a, t.b), Mathf.Min(SegmentDistance(p, t.b, t.c), SegmentDistance(p, t.c, t.a))) <= 1) {
                        y = Mathf.Clamp(y, minY, maxY);
                        if (y < near[index]) near[index] = y;
                    }
                }
            }
        }
        for (int i = 0; i < surface.Length; i++) {
            if (!float.IsPositiveInfinity(surface[i]) && near[i] < surface[i]) surface[i] = near[i];
        }

        //the nearest footprint sample of every sample (propagated in two passes): its surface is the target of the
        //margin and the shoulder
        var nearest = new int[w * h];
        for (int i = 0; i < nearest.Length; i++) nearest[i] = float.IsPositiveInfinity(surface[i]) ? -1 : i;
        if (reach > 0) {
            float Distance2(int cell, int site) {
                if (site < 0) return float.MaxValue;
                int dx = cell % w - site % w, dz = cell / w - site / w;
                return dx * dx + dz * dz;
            }
            void Relax(int cell, int x, int z, int dx, int dz) {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= w || nz >= h) return;
                var site = nearest[nz * w + nx];
                if (site >= 0 && Distance2(cell, site) < Distance2(cell, nearest[cell])) nearest[cell] = site;
            }
            for (int z = 0; z < h; z++) {
                for (int x = 0; x < w; x++) {
                    var cell = z * w + x;
                    Relax(cell, x, z, -1, 0); Relax(cell, x, z, -1, -1); Relax(cell, x, z, 0, -1); Relax(cell, x, z, 1, -1);
                }
                for (int x = w - 1; x >= 0; x--) Relax(z * w + x, x, z, 1, 0);
            }
            for (int z = h - 1; z >= 0; z--) {
                for (int x = w - 1; x >= 0; x--) {
                    var cell = z * w + x;
                    Relax(cell, x, z, 1, 0); Relax(cell, x, z, 1, 1); Relax(cell, x, z, 0, 1); Relax(cell, x, z, -1, 1);
                }
                for (int x = 0; x < w; x++) Relax(z * w + x, x, z, -1, 0);
            }
        }

        //the exact distance (in samples) from the footprint of the samples outside it, for the weights of the shoulder and
        //the anti-aliased edge of the paint (EdgeWeight): the distance between samples would give them a staircase edge
        var footprintDistance = new float[w * h];
        for (int i = 0; i < footprintDistance.Length; i++) footprintDistance[i] = float.IsPositiveInfinity(surface[i]) ? float.MaxValue : 0;
        if (reach > 0) {
            var range = reach / pixelSize + 1;
            foreach (var t in triangles) {
                foreach (var (a, b) in new[] { (t.a, t.b), (t.b, t.c), (t.c, t.a) }) {
                    ForSamplesNear(a, b, range, x0, z0, x1, z1, (x, z) => {
                        var index = (z - z0) * w + (x - x0);
                        if (footprintDistance[index] > 0) footprintDistance[index] = Mathf.Min(footprintDistance[index], SegmentDistance(new Vector2(x, z), a, b));
                    });
                }
            }
        }

        var cells = new List<int>();
        var targets = new List<float>();
        var weights = new List<float>();
        var paintWeights = new List<float>();
        int rx0 = int.MaxValue, rz0 = int.MaxValue, rx1 = int.MinValue, rz1 = int.MinValue;
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var cell = z * w + x;
                var site = nearest[cell];
                if (site < 0) continue;
                float weight = 1;
                if (site != cell) {
                    int dx = x - site % w, dz = z - site / w;
                    var exact = footprintDistance[cell];
                    var distance = (exact < float.MaxValue ? exact : Mathf.Sqrt(dx * dx + dz * dz)) * pixelSize;
                    if (distance > values.margin) {
                        var t = values.falloff > 0 ? (distance - values.margin) / values.falloff : 1;
                        weight = t >= 1 ? 0 : values.linearFalloff ? 1 - t : 1 - t * t * (3 - 2 * t);
                    }
                }
                float paintWeight = 0;
                if (paints) {
                    paintWeight = footprintDistance[cell] == 0 ? 1 : EdgeWeight(paintMargin - footprintDistance[cell]);
                    if (values.paintFalloff && weight < 1) paintWeight = Mathf.Max(paintWeight, weight);
                }
                if (weight <= 0 && paintWeight <= 0) continue;
                cells.Add((z + z0) * columns + x + x0);
                targets.Add(surface[site] - values.depth);
                weights.Add(weight);
                paintWeights.Add(paintWeight);
                rx0 = System.Math.Min(rx0, x + x0); rx1 = System.Math.Max(rx1, x + x0);
                rz0 = System.Math.Min(rz0, z + z0); rz1 = System.Math.Max(rz1, z + z0);
            }
        }
        if (cells.Count == 0) return stamp;
        stamp.cells = cells.ToArray();
        stamp.targets = targets.ToArray();
        stamp.weights = weights.ToArray();
        if (paints) stamp.paintWeights = paintWeights.ToArray();
        stamp.rect = new Rect2I(rx0, rz0, rx1 - rx0 + 1, rz1 - rz0 + 1);
        return stamp;
    }

    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Recomputing an area

    //the base with the stamps over it. A footprint sample (weight 1) wins over the shoulders: between footprints the higher
    //priority, then the lower target. The shoulders are blended: each moves the sample towards its target (within its
    //maxRaise/maxLower) with a share growing to all of it at its footprint (weight / (1 - weight)), by the strongest weight
    //among them, so the shoulders of two footprints at different heights meet without a step and each still reaches its
    //own footprint exactly
    void RecomputeHeights(Rect2I area) {
        int w = area.Size.X, h = area.Size.Y;
        var heights = GameEngine.Terrain.GetHeights(terrain, area.Position.X, area.Position.Y, w, h);
        var maxHeight = CityGroundHelper.maxHeight;
        float BaseMeters(int index) => (Mathf.Clamp(heights[index / w, index % w], 0, 1) - 0.5f) * 2 * maxHeight;
        var footprint = new Stamp[w * h];
        var footprintTarget = new float[w * h];
        var shoulderSum = new float[w * h];
        var shoulderShares = new float[w * h];
        var shoulderWeight = new float[w * h];
        foreach (var stamp in stamps.Values) {
            if (!stamp.rect.Intersects(area)) continue;
            for (int i = 0; i < stamp.cells.Length; i++) {
                int x = stamp.cells[i] % columns - area.Position.X, z = stamp.cells[i] / columns - area.Position.Y;
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                var index = z * w + x;
                var target = stamp.targets[i];
                var weight = stamp.weights[i];
                if (weight <= 0) continue; //only the edge of its paint
                if (weight >= 1) {
                    var current = footprint[index];
                    if (current != null && (stamp.priority != current.priority ? stamp.priority < current.priority : target >= footprintTarget[index])) continue;
                    footprint[index] = stamp;
                    footprintTarget[index] = target;
                } else {
                    var share = weight / (1 - weight);
                    shoulderSum[index] += share * Mathf.Clamp(target - BaseMeters(index), -stamp.maxLower, stamp.maxRaise);
                    shoulderShares[index] += share;
                    shoulderWeight[index] = Mathf.Max(shoulderWeight[index], weight);
                }
            }
        }
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var index = z * w + x;
                float delta;
                if (footprint[index] != null) {
                    var stamp = footprint[index];
                    delta = Mathf.Clamp(footprintTarget[index] - BaseMeters(index), -stamp.maxLower, stamp.maxRaise);
                } else if (shoulderShares[index] > 0) {
                    delta = shoulderSum[index] / shoulderShares[index] * shoulderWeight[index];
                } else {
                    continue;
                }
                heights[z, x] = 0.5f + (BaseMeters(index) + delta) / (maxHeight * 2);
            }
        }
        GameEngine.Terrain.SetConformedHeights(terrain, area.Position.X, area.Position.Y, heights);
    }

    //the layers of each sample, in order: the default layer, the auto-paint rules (on the conformed terrain), the painting
    //by hand, the paint patches in their order, the stamps of the elements (the strongest paint of each sample); the edges
    //of the patches and stamps are anti-aliased (EdgeWeight)
    void RecomputeLayers(Rect2I area) {
        int w = area.Size.X, h = area.Size.Y;
        var painted = GameEngine.Terrain.GetPainted(terrain, area.Position.X, area.Position.Y, w, h);
        var samples = new TerrainLayerSet.Sample[w * h];
        var defaultSample = TerrainLayerSet.Sample.Solid(layerSet.defaultLayer);
        System.Array.Fill(samples, defaultSample);

        if (layerSet.autoPaint.Count > 0) {
            //the conformed heights with one sample around the area, for the slopes
            var around = area.Grow(1).Intersection(new Rect2I(0, 0, columns, rows));
            var conformed = GameEngine.Terrain.GetConformedHeights(terrain, around.Position.X, around.Position.Y, around.Size.X, around.Size.Y);
            var maxHeight = CityGroundHelper.maxHeight;
            float Meters(int gx, int gz) {
                gx = System.Math.Clamp(gx, around.Position.X, around.End.X - 1) - around.Position.X;
                gz = System.Math.Clamp(gz, around.Position.Y, around.End.Y - 1) - around.Position.Y;
                return (Mathf.Clamp(conformed[gz, gx], 0, 1) - 0.5f) * 2 * maxHeight;
            }
            for (int z = 0; z < h; z++) {
                for (int x = 0; x < w; x++) {
                    int gx = x + area.Position.X, gz = z + area.Position.Y;
                    var dx = (Meters(gx + 1, gz) - Meters(gx - 1, gz)) / (2 * pixelSize);
                    var dz = (Meters(gx, gz + 1) - Meters(gx, gz - 1)) / (2 * pixelSize);
                    var slope = Mathf.RadToDeg(Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)));
                    var height = Meters(gx, gz);
                    var sample = defaultSample;
                    foreach (var rule in layerSet.autoPaint) sample = sample.Mix(rule.layer, TerrainLayerSet.RuleWeight(rule, slope, height));
                    samples[z * w + x] = sample;
                }
            }
        }

        //the painting by hand (layers removed from the city: what is under it)
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var p = painted[z, x];
                if (p.Equals(TerrainLayerSet.Sample.Unpainted)) continue;
                if (p.baseLayer != TerrainLayerSet.None && layerSet.IndexOf(p.baseLayer) < 0) p.baseLayer = TerrainLayerSet.None;
                if (p.overlay != TerrainLayerSet.None && layerSet.IndexOf(p.overlay) < 0) p.overlay = TerrainLayerSet.None;
                samples[z * w + x] = p.Over(samples[z * w + x]);
            }
        }

        var orderedPaints = new List<Paint>();
        foreach (var paint in paints.Values) {
            if (paint.rect.Intersects(area)) orderedPaints.Add(paint);
        }
        orderedPaints.Sort((a, b) => a.order.CompareTo(b.order));
        foreach (var paint in orderedPaints) {
            var id = LayerId(paint.layer);
            if (id < 0) continue;
            for (int i = 0; i < paint.cells.Length; i++) {
                int x = paint.cells[i] % columns - area.Position.X, z = paint.cells[i] / columns - area.Position.Y;
                if (x >= 0 && z >= 0 && x < w && z < h) samples[z * w + x] = samples[z * w + x].Mix(id, paint.weights[i]);
            }
        }
        //the paint of the stamps: of each sample the strongest (between full ones the higher priority)
        var paintStamp = new Stamp[w * h];
        var paintWeight = new float[w * h];
        foreach (var stamp in stamps.Values) {
            if (stamp.paintWeights == null || !stamp.rect.Intersects(area)) continue;
            for (int i = 0; i < stamp.cells.Length; i++) {
                var weight = stamp.paintWeights[i];
                if (weight <= 0) continue;
                int x = stamp.cells[i] % columns - area.Position.X, z = stamp.cells[i] / columns - area.Position.Y;
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                var index = z * w + x;
                var current = paintStamp[index];
                if (current != null && (weight != paintWeight[index] ? weight < paintWeight[index] : stamp.priority <= current.priority)) continue;
                paintStamp[index] = stamp;
                paintWeight[index] = weight;
            }
        }
        var holes = new bool[w * h];
        foreach (var stamp in stamps.Values) {
            if (!stamp.rect.Intersects(area)) continue;
            if (stamp.hole) {
                for (int i = 0; i < stamp.cells.Length; i++) {
                    if (stamp.weights[i] < 1) continue;
                    int x = stamp.cells[i] % columns - area.Position.X, z = stamp.cells[i] / columns - area.Position.Y;
                    if (x >= 0 && z >= 0 && x < w && z < h) holes[z * w + x] = true;
                }
            }
            foreach (var cell in stamp.holeCells) {
                int x = cell % columns - area.Position.X, z = cell / columns - area.Position.Y;
                if (x >= 0 && z >= 0 && x < w && z < h) holes[z * w + x] = true;
            }
        }
        var control = new uint[h, w];
        var defaultIndex = System.Math.Max(0, layerSet.IndexOf(layerSet.defaultLayer));
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var index = z * w + x;
                var stamp = paintStamp[index];
                if (stamp != null) {
                    var id = LayerId(stamp.paintLayer);
                    if (id >= 0) samples[index] = samples[index].Mix(id, paintWeight[index]);
                }
                var sample = samples[index];
                var baseIndex = layerSet.IndexOf(sample.baseLayer);
                var overlayIndex = layerSet.IndexOf(sample.overlay);
                if (baseIndex < 0) baseIndex = defaultIndex;
                var blend = overlayIndex < 0 ? 0 : sample.blend;
                control[z, x] = GameEngine.Terrain.EncodeControl(baseIndex, overlayIndex < 0 ? baseIndex : overlayIndex, blend, holes[index]);
            }
        }
        GameEngine.Terrain.SetControl(terrain, area.Position.X, area.Position.Y, control);
    }

    //the id of a layer named by an element, -1 (with a warning, once) if the city has no such layer
    readonly HashSet<string> missingLayers = new HashSet<string>();

    int LayerId(string name) {
        var id = layerSet.IdOf(name);
        if (id < 0 && missingLayers.Add(name)) GameEngine.LogWarning("The terrain layer " + name + " painted by an element isn't a layer of the city.");
        return id;
    }
}

//a shape stamped on the terrain instead of the up-facing triangles of an element's mesh (see TerrainConformer): a closed
//outline (triangulated) or triangles (vertices with 0-based indices), at the heights of their points or levelled
//(TerrainStampInfo.level); hole: it only cuts the terrain, without heights or paint
public class TerrainFootprint {
    public List<Vector3> outline;
    public List<Vector3> vertices;
    public List<int> triangles;
    public bool hole;
}
