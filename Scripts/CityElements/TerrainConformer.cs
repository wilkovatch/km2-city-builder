using System.Collections.Generic;
using Godot;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;
using StampValues = CityElements.Types.Runtime.TerrainStampType.Values;

//Conforms the heightmap terrain to the elements, for the cores whose terrain is the real ground (CoreTerrainSettings):
//the base heights (sculpted, saved, projected onto) stay as they are, and the terrain drawn, collided with and exported is
//the base with the stamps of the elements (GameEngine.Terrain.SetConformedHeights). A stamp is made from the up-facing
//triangles of the element's mesh: the samples under them go to the lowest such surface minus the depth of the type, and
//a shoulder blends back to the base. The elements follow the base, so the stamps don't feed back into them, and moving or
//deleting an element gives the original ground back. Only the areas of the changed elements and of the base edits are
//recomputed.
public class TerrainConformer {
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
        public string paintLayer; //painted under the footprint (and blended over the shoulder with paintFalloff), null for none
        public bool paintFalloff;
    }

    //the samples a terrain patch paints
    class Paint {
        public int version;
        public int order; //the patches painted later win
        public Rect2I rect;
        public int[] cells = new int[0];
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
            UpdateStamp(road, values, road.terrainStampVersion, seen, () => new List<Node3D> { GO.GetObject(road.generator) });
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
                return res;
            });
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

    //the samples inside the outline (even-odd rule)
    Paint BuildPaint(List<Vector3> perimeter, string layer) {
        var paint = new Paint { layer = layer };
        if (perimeter.Count < 3) return paint;
        var polygon = perimeter.ConvertAll(ToGrid);
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var p in polygon) {
            minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
        }
        int x0 = System.Math.Max(0, Mathf.CeilToInt(minX)), x1 = System.Math.Min(columns - 1, Mathf.FloorToInt(maxX));
        int z0 = System.Math.Max(0, Mathf.CeilToInt(minZ)), z1 = System.Math.Min(rows - 1, Mathf.FloorToInt(maxZ));
        var cells = new List<int>();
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
                for (int x = from; x <= to; x++) cells.Add(z * columns + x);
            }
        }
        paint.cells = cells.ToArray();
        if (cells.Count > 0) paint.rect = new Rect2I(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
        return paint;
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

    void UpdateStamp(object element, StampValues values, int version, HashSet<object> seen, System.Func<List<Node3D>> meshes) {
        var enabled = values != null && values.enabled;
        stamps.TryGetValue(element, out var stamp);
        if (enabled) seen.Add(element);
        if (stamp != null && stamp.version == version && enabled) return;
        if (stamp != null) AddDirty(stamp.rect);
        if (!enabled) return;
        stamp = Build(meshes(), values);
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

    Stamp Build(List<Node3D> objects, StampValues values) {
        var stamp = new Stamp {
            maxRaise = values.maxRaise, maxLower = values.maxLower, priority = values.priority, hole = values.hole,
            paintLayer = values.paintLayer, paintFalloff = values.paintFalloff
        };
        //the up-facing triangles of the meshes, in grid coordinates (x, row) with their height
        var triangles = new List<(Vector2 a, Vector2 b, Vector2 c, float ya, float yb, float yc)>();
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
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
                    var a = ToGrid(vertices[i0]);
                    var b = ToGrid(vertices[i1]);
                    var c = ToGrid(vertices[i2]);
                    triangles.Add((a, b, c, vertices[i0].Y, vertices[i1].Y, vertices[i2].Y));
                    minX = Mathf.Min(minX, Mathf.Min(a.X, Mathf.Min(b.X, c.X)));
                    maxX = Mathf.Max(maxX, Mathf.Max(a.X, Mathf.Max(b.X, c.X)));
                    minZ = Mathf.Min(minZ, Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y)));
                    maxZ = Mathf.Max(maxZ, Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)));
                }
            }
        }
        if (triangles.Count == 0) return stamp;

        //the local area: the footprint and its shoulder, within the grid
        var reach = values.margin + values.falloff;
        int border = Mathf.CeilToInt(reach / pixelSize) + 1;
        int x0 = System.Math.Max(0, Mathf.FloorToInt(minX) - border), z0 = System.Math.Max(0, Mathf.FloorToInt(minZ) - border);
        int x1 = System.Math.Min(columns - 1, Mathf.CeilToInt(maxX) + border), z1 = System.Math.Min(rows - 1, Mathf.CeilToInt(maxZ) + border);
        if (x1 < x0 || z1 < z0) return stamp;
        int w = x1 - x0 + 1, h = z1 - z0 + 1;
        var surface = new float[w * h];
        System.Array.Fill(surface, float.PositiveInfinity);

        //the lowest up-facing surface over each sample
        const float epsilon = 1e-4f;
        foreach (var t in triangles) {
            var area = Cross(t.b - t.a, t.c - t.a);
            if (Mathf.Abs(area) < 1e-9f) continue;
            int tx0 = System.Math.Max(x0, Mathf.CeilToInt(Mathf.Min(t.a.X, Mathf.Min(t.b.X, t.c.X)) - epsilon));
            int tx1 = System.Math.Min(x1, Mathf.FloorToInt(Mathf.Max(t.a.X, Mathf.Max(t.b.X, t.c.X)) + epsilon));
            int tz0 = System.Math.Max(z0, Mathf.CeilToInt(Mathf.Min(t.a.Y, Mathf.Min(t.b.Y, t.c.Y)) - epsilon));
            int tz1 = System.Math.Min(z1, Mathf.FloorToInt(Mathf.Max(t.a.Y, Mathf.Max(t.b.Y, t.c.Y)) + epsilon));
            for (int z = tz0; z <= tz1; z++) {
                for (int x = tx0; x <= tx1; x++) {
                    var p = new Vector2(x, z);
                    var wa = Cross(t.b - p, t.c - p) / area;
                    var wb = Cross(t.c - p, t.a - p) / area;
                    var wc = 1 - wa - wb;
                    if (wa < -epsilon || wb < -epsilon || wc < -epsilon) continue;
                    var y = wa * t.ya + wb * t.yb + wc * t.yc;
                    var index = (z - z0) * w + (x - x0);
                    if (y < surface[index]) surface[index] = y;
                }
            }
        }

        //the nearest footprint sample of every sample (propagated in two passes), for the margin and the shoulder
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

        var cells = new List<int>();
        var targets = new List<float>();
        var weights = new List<float>();
        int rx0 = int.MaxValue, rz0 = int.MaxValue, rx1 = int.MinValue, rz1 = int.MinValue;
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var cell = z * w + x;
                var site = nearest[cell];
                if (site < 0) continue;
                float weight = 1;
                if (site != cell) {
                    int dx = x - site % w, dz = z - site / w;
                    var distance = Mathf.Sqrt(dx * dx + dz * dz) * pixelSize;
                    if (distance > values.margin) {
                        if (values.falloff <= 0) continue;
                        var t = (distance - values.margin) / values.falloff;
                        if (t >= 1) continue;
                        weight = values.linearFalloff ? 1 - t : 1 - t * t * (3 - 2 * t);
                    }
                }
                cells.Add((z + z0) * columns + x + x0);
                targets.Add(surface[site] - values.depth);
                weights.Add(weight);
                rx0 = System.Math.Min(rx0, x + x0); rx1 = System.Math.Max(rx1, x + x0);
                rz0 = System.Math.Min(rz0, z + z0); rz1 = System.Math.Max(rz1, z + z0);
            }
        }
        if (cells.Count == 0) return stamp;
        stamp.cells = cells.ToArray();
        stamp.targets = targets.ToArray();
        stamp.weights = weights.ToArray();
        stamp.rect = new Rect2I(rx0, rz0, rx1 - rx0 + 1, rz1 - rz0 + 1);
        return stamp;
    }

    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Recomputing an area

    //the stamp of each sample of the area (null for none) with its target and weight: footprints win over shoulders, then
    //the higher priority, then the lower target; between shoulders the nearer footprint (the higher weight)
    (Stamp[] best, float[] targets, float[] weights) SelectStamps(Rect2I area) {
        int w = area.Size.X, h = area.Size.Y;
        var best = new Stamp[w * h];
        var bestTarget = new float[w * h];
        var bestWeight = new float[w * h];
        foreach (var stamp in stamps.Values) {
            if (!stamp.rect.Intersects(area)) continue;
            for (int i = 0; i < stamp.cells.Length; i++) {
                int x = stamp.cells[i] % columns - area.Position.X, z = stamp.cells[i] / columns - area.Position.Y;
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                var index = z * w + x;
                var target = stamp.targets[i];
                var weight = stamp.weights[i];
                var current = best[index];
                if (current != null) {
                    var footprint = weight >= 1;
                    var currentFootprint = bestWeight[index] >= 1;
                    bool better;
                    if (footprint != currentFootprint) better = footprint;
                    else if (footprint) better = stamp.priority != current.priority ? stamp.priority > current.priority : target < bestTarget[index];
                    else better = weight != bestWeight[index] ? weight > bestWeight[index] : stamp.priority > current.priority;
                    if (!better) continue;
                }
                best[index] = stamp;
                bestTarget[index] = target;
                bestWeight[index] = weight;
            }
        }
        return (best, bestTarget, bestWeight);
    }

    //the base with the stamps over it
    void RecomputeHeights(Rect2I area) {
        int w = area.Size.X, h = area.Size.Y;
        var heights = GameEngine.Terrain.GetHeights(terrain, area.Position.X, area.Position.Y, w, h);
        var (best, bestTarget, bestWeight) = SelectStamps(area);
        var maxHeight = CityGroundHelper.maxHeight;
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var index = z * w + x;
                var stamp = best[index];
                if (stamp == null) continue;
                var baseMeters = (Mathf.Clamp(heights[z, x], 0, 1) - 0.5f) * 2 * maxHeight;
                var delta = Mathf.Clamp(bestTarget[index] - baseMeters, -stamp.maxLower, stamp.maxRaise) * bestWeight[index];
                heights[z, x] = 0.5f + (baseMeters + delta) / (maxHeight * 2);
            }
        }
        GameEngine.Terrain.SetConformedHeights(terrain, area.Position.X, area.Position.Y, heights);
    }

    //the layers of each sample, in order: the default layer, the auto-paint rules (on the conformed terrain), the painting
    //by hand, the paint patches in their order, the stamps of the elements (as for the heights; the shoulders blend)
    void RecomputeLayers(Rect2I area) {
        int w = area.Size.X, h = area.Size.Y;
        var (best, _, bestWeight) = SelectStamps(area);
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
            foreach (var cell in paint.cells) {
                int x = cell % columns - area.Position.X, z = cell / columns - area.Position.Y;
                if (x >= 0 && z >= 0 && x < w && z < h) samples[z * w + x] = TerrainLayerSet.Sample.Solid(id);
            }
        }
        var holes = new bool[w * h];
        foreach (var stamp in stamps.Values) {
            if (!stamp.hole || !stamp.rect.Intersects(area)) continue;
            for (int i = 0; i < stamp.cells.Length; i++) {
                if (stamp.weights[i] < 1) continue;
                int x = stamp.cells[i] % columns - area.Position.X, z = stamp.cells[i] / columns - area.Position.Y;
                if (x >= 0 && z >= 0 && x < w && z < h) holes[z * w + x] = true;
            }
        }
        var control = new uint[h, w];
        var defaultIndex = System.Math.Max(0, layerSet.IndexOf(layerSet.defaultLayer));
        for (int z = 0; z < h; z++) {
            for (int x = 0; x < w; x++) {
                var index = z * w + x;
                var stamp = best[index];
                if (stamp != null && stamp.paintLayer != null) {
                    var id = LayerId(stamp.paintLayer);
                    if (id >= 0) {
                        if (bestWeight[index] >= 1) samples[index] = TerrainLayerSet.Sample.Solid(id);
                        else if (stamp.paintFalloff) samples[index] = samples[index].Mix(id, bestWeight[index]);
                    }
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
