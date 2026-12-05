using Godot;

namespace Operations {
    //Editing of the terrain heights
    public static class Terrain {
        //the values match the modifiers of the terrain editor
        public enum BrushMode {
            None = 0,
            Raise = 1,
            Lower = 2,
            Level = 3,
            Paint = 4
        }

        //the brush of the terrain editor. levelHeight: the height to level to, null for the height under the brush center;
        //layer: the layer the paint mode paints (an index of the core's terrain layers, -1 to erase the painting)
        public static TerrainModifier.TerrainModifier CreateBrush(CityGroundHelper helper, BrushMode mode, float range, float intensity, bool singleStep, float? levelHeight, int layer = -1) {
            switch (mode) {
                case BrushMode.Paint:
                    return new TerrainModifier.Paint(helper, range, layer, singleStep);
                case BrushMode.Raise:
                    return new TerrainModifier.RaiseFlat(helper, range, intensity, singleStep);
                case BrushMode.Lower:
                    return new TerrainModifier.RaiseFlat(helper, range, -intensity, singleStep);
                case BrushMode.Level:
                    return new TerrainModifier.Level(helper, range, intensity * intensity, singleStep, levelHeight.HasValue, levelHeight ?? 0);
                default:
                    return null;
            }
        }

        //one step of the brush (the same as a click with the continuous mode off)
        public static bool ApplyBrush(CityGroundHelper helper, BrushMode mode, Vector3 position, float range, float intensity, float? levelHeight, int layer = -1) {
            if (range < 0) range = 0;
            var brush = CreateBrush(helper, mode, range, intensity, true, levelHeight, layer);
            if (brush == null) return false;
            brush.ApplyAt(position, brush.intensity);
            return true;
        }

        //the terrain height under the point (program coordinates), from above: as drawn (the conformed terrain, see
        //TerrainConformer), or the base heights the elements follow
        public static float GetHeight(Vector3 position, bool baseHeights = false) {
            return GeometryHelper.ProjectPoint(position, visibleTerrain: !baseHeights).Y;
        }

        // The heightmap grid: the sample (x, z) is at (x * pixelSize - size / 2, z * pixelSize - size / 2) in the city

        public static int GetGridSize(CityGroundHelper helper) {
            return GameEngine.Terrain.GetHeightmapResolution(helper.terrainObj);
        }

        public static float GetPixelSize(CityGroundHelper helper) {
            return GameEngine.Terrain.GetPixelSize(helper.terrainObj);
        }

        //the heightmap stores 0-1 values, 0.5 being the height 0
        static float ToMeters(float value) {
            return (value - 0.5f) * 2 * CityGroundHelper.maxHeight;
        }

        static float ToValue(float meters) {
            return 0.5f + meters / (CityGroundHelper.maxHeight * 2);
        }

        //Float32 normalized samples between 0.5 and 1 are 2^-24 apart. Below zero the spacing is finer.
        public static float GetHeightStep(float maxHeight) {
            return maxHeight / 8388608f;
        }

        //Changes the vertical range. Keeping the normalized samples scales elevations around zero; otherwise
        //re-encode them in the new range, rejecting a range that would clip the terrain before changing anything.
        public static void RescaleHeightmap(CityGroundHelper helper, float maxHeight, bool rescaleHeights) {
            if (!float.IsFinite(maxHeight * 2) || maxHeight <= 0) throw new System.ArgumentException("maxHeight must be positive and its full range finite");
            var previousMaxHeight = CityGroundHelper.maxHeight;
            if (maxHeight == previousMaxHeight) return;
            var size = GetGridSize(helper);
            var heights = GameEngine.Terrain.GetHeights(helper.terrainObj, 0, 0, size, size);
            for (int z = 0; z < size; z++) {
                for (int x = 0; x < size; x++) {
                    var value = heights[z, x];
                    if (!float.IsFinite(value)) throw new System.ArgumentException("the heightmap contains non-finite samples");
                    //Imported maps can contain values outside 0-1; use the same clamping as the terrain renderer.
                    value = Mathf.Clamp(value, 0, 1);
                    if (!rescaleHeights) {
                        var meters = (value - 0.5) * 2 * previousMaxHeight;
                        if (System.Math.Abs(meters) > maxHeight) {
                            throw new System.ArgumentException("the new range would clip existing terrain; choose a larger maximum height or rescale the heights");
                        }
                        value = (float)(0.5 + meters / (2.0 * maxHeight));
                    }
                    heights[z, x] = value;
                }
            }
            History.UndoManager.TouchWholeHeightmap();
            CityGroundHelper.maxHeight = maxHeight;
            GameEngine.Terrain.SetHeightmap(helper.terrainObj, maxHeight, heights);
            helper.elementManager.worldChanged = true;
        }

        //the heights (in meters) of an area of the grid, indexed [z, x]: the base heights (edited and saved), or the
        //conformed ones (the base with the stamps of the elements, drawn and exported; the base if the core has none)
        public static float[,] GetHeights(CityGroundHelper helper, int x, int z, int width, int depth, bool conformed = false) {
            var res = conformed ? GameEngine.Terrain.GetConformedHeights(helper.terrainObj, x, z, width, depth)
                : GameEngine.Terrain.GetHeights(helper.terrainObj, x, z, width, depth);
            for (int i = 0; i < depth; i++) {
                for (int j = 0; j < width; j++) res[i, j] = ToMeters(res[i, j]);
            }
            return res;
        }

        //the heightmap terrain of the export JSON (see IO.ExportedCity.Terrain), its samples written to files next to
        //jsonFile (added to files); null if the core doesn't export it
        public static IO.ExportedCity.Terrain Export(CityGroundHelper helper, string jsonFile, System.Collections.Generic.List<string> files) {
            var settings = CoreTerrainSettings.Get();
            if (settings == null || !settings.export || helper.terrainObj == null) return null;
            var size = GetGridSize(helper);
            var heights = GameEngine.Terrain.GetConformedHeights(helper.terrainObj, 0, 0, size, size);
            var painted = helper.elementManager.terrainConformer.Active;
            var control = painted ? GameEngine.Terrain.GetControl(helper.terrainObj, 0, 0, size, size) : null;
            var defaultLayer = settings.DefaultLayerIndex();
            var heightBytes = new byte[size * size * 4];
            var layerBytes = new byte[size * size];
            var holeBytes = new byte[size * size];
            for (int z = 0; z < size; z++) {
                for (int x = 0; x < size; x++) {
                    int i = z * size + x;
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(heightBytes, i * 4, 4), ToMeters(heights[z, x]));
                    layerBytes[i] = (byte)(painted ? GameEngine.Terrain.ControlLayer(control[z, x]) : defaultLayer);
                    holeBytes[i] = (byte)(painted && GameEngine.Terrain.ControlHole(control[z, x]) ? 1 : 0);
                }
            }
            var stem = System.IO.Path.GetFileNameWithoutExtension(jsonFile);
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(jsonFile));
            string Write(string suffix, byte[] data) {
                var name = stem + suffix;
                var path = System.IO.Path.Combine(folder, name);
                System.IO.File.WriteAllBytes(path, data);
                files?.Add(path);
                return name;
            }
            return new IO.ExportedCity.Terrain {
                size = CityGroundHelper.terrainSize,
                resolution = CityGroundHelper.heightmapResolution,
                samples = size,
                pixelSize = GetPixelSize(helper),
                origin = -CityGroundHelper.terrainSize * 0.5f,
                maxHeight = CityGroundHelper.maxHeight,
                heightsFile = Write(".heights.f32", heightBytes),
                layersFile = Write(".layers.u8", layerBytes),
                holesFile = Write(".holes.u8", holeBytes),
                layers = settings.LayerNames().ToArray(),
                defaultLayer = defaultLayer
            };
        }

        //copies the conformed terrain into the base (a single terrain edit): the stamps then start from it, so their
        //shoulders blend a second time towards the elements
        public static void BakeConformed(CityGroundHelper helper) {
            var size = GetGridSize(helper);
            var heights = GameEngine.Terrain.GetConformedHeights(helper.terrainObj, 0, 0, size, size);
            History.UndoManager.TouchWholeHeightmap();
            GameEngine.Terrain.SetHeightmap(helper.terrainObj, CityGroundHelper.maxHeight, heights);
            helper.elementManager.worldChanged = true;
        }

        //whether the layers of the terrain can be painted by hand (the core has a heightmap terrain with layers)
        public static bool CanPaint(CityGroundHelper helper) {
            var settings = CoreTerrainSettings.Get();
            return settings != null && settings.layers.Length > 0 && helper.elementManager.terrainConformer.Active;
        }

        //the layers painted by hand in an area of the grid, indexed [z, x]: indices of the core's layers, -1 where nothing
        //was painted (the default layer, unless an element paints there)
        public static int[,] GetPaintedLayers(CityGroundHelper helper, int x, int z, int width, int depth) {
            var values = GameEngine.Terrain.GetPainted(helper.terrainObj, x, z, width, depth);
            var res = new int[depth, width];
            for (int i = 0; i < depth; i++) {
                for (int j = 0; j < width; j++) res[i, j] = values[i, j] == GameEngine.Terrain.Unpainted ? -1 : values[i, j];
            }
            return res;
        }

        //paints layers by hand in an area of the grid, indexed [z, x] (-1 erases the painting), as a terrain edit
        public static void SetPaintedLayers(CityGroundHelper helper, int x, int z, int[,] layers) {
            var depth = layers.GetLength(0);
            var width = layers.GetLength(1);
            var values = new byte[depth, width];
            for (int i = 0; i < depth; i++) {
                for (int j = 0; j < width; j++) values[i, j] = layers[i, j] < 0 ? GameEngine.Terrain.Unpainted : (byte)layers[i, j];
            }
            History.UndoManager.TouchLayers(x, z, width, depth);
            GameEngine.Terrain.SetPainted(helper.terrainObj, x, z, values);
        }

        //sets the heights (in meters) of an area of the grid, indexed [z, x], as a terrain edit; returns how many were
        //out of the range of the terrain (-maxHeight to maxHeight) and clamped
        public static int SetHeights(CityGroundHelper helper, int x, int z, float[,] heights) {
            var depth = heights.GetLength(0);
            var width = heights.GetLength(1);
            var values = new float[depth, width];
            var clamped = 0;
            for (int i = 0; i < depth; i++) {
                for (int j = 0; j < width; j++) {
                    var v = ToValue(heights[i, j]);
                    if (v < 0 || v > 1) clamped++;
                    values[i, j] = Mathf.Clamp(v, 0, 1);
                }
            }
            History.UndoManager.TouchHeights(x, z, width, depth);
            helper.elementManager.worldChanged = true;
            GameEngine.Terrain.SetHeightsDelayLOD(helper.terrainObj, x, z, values);
            return clamped;
        }
    }
}
