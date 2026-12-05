using Godot;

namespace Operations {
    //Editing of the terrain heights
    public static class Terrain {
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
        internal static float ToMeters(float value) {
            return (value - 0.5f) * 2 * CityGroundHelper.maxHeight;
        }

        internal static float ToValue(float meters) {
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
            var set = helper.elementManager.TerrainLayers;
            if (settings == null || !settings.export || helper.terrainObj == null || set == null) return null;
            var size = GetGridSize(helper);
            var heights = GameEngine.Terrain.GetConformedHeights(helper.terrainObj, 0, 0, size, size);
            var painted = helper.elementManager.terrainConformer.Active;
            var control = painted ? GameEngine.Terrain.GetControl(helper.terrainObj, 0, 0, size, size) : null;
            var defaultLayer = System.Math.Max(0, set.IndexOf(set.defaultLayer));
            var heightBytes = new byte[size * size * 4];
            var layerBytes = new byte[size * size];
            var overlayBytes = new byte[size * size];
            var blendBytes = new byte[size * size];
            var holeBytes = new byte[size * size];
            for (int z = 0; z < size; z++) {
                for (int x = 0; x < size; x++) {
                    int i = z * size + x;
                    System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(heightBytes, i * 4, 4), ToMeters(heights[z, x]));
                    if (painted) {
                        var c = control[z, x];
                        layerBytes[i] = (byte)GameEngine.Terrain.ControlDominant(c);
                        var blend = GameEngine.Terrain.ControlBlend(c);
                        //the weaker layer as overlay, with its weight
                        overlayBytes[i] = (byte)(blend >= 128 ? GameEngine.Terrain.ControlLayer(c) : GameEngine.Terrain.ControlOverlay(c));
                        blendBytes[i] = (byte)(blend >= 128 ? 255 - blend : blend);
                        holeBytes[i] = (byte)(GameEngine.Terrain.ControlHole(c) ? 1 : 0);
                    } else {
                        layerBytes[i] = overlayBytes[i] = (byte)defaultLayer;
                    }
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
            var layerInfo = new IO.ExportedCity.TerrainLayer[set.layers.Count];
            for (int i = 0; i < layerInfo.Length; i++) {
                var layer = set.layers[i];
                layerInfo[i] = new IO.ExportedCity.TerrainLayer {
                    name = layer.name, texture = layer.texture, texturePath = TerrainLayers.FindTexture(layer.texture), textureSize = layer.textureSize,
                    color = layer.color ?? new float[] { 255, 0, 255 }, fields = layer.fields ?? new System.Collections.Generic.Dictionary<string, string>()
                };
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
                overlaysFile = Write(".overlays.u8", overlayBytes),
                blendsFile = Write(".blends.u8", blendBytes),
                holesFile = Write(".holes.u8", holeBytes),
                layers = set.Names().ToArray(),
                layerInfo = layerInfo,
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

        //whether the layers of the terrain can be painted by hand (the core has a heightmap terrain, the city has layers)
        public static bool CanPaint(CityGroundHelper helper) {
            var set = helper.elementManager.TerrainLayers;
            return set != null && set.layers.Count > 0 && helper.elementManager.terrainConformer.Active;
        }

        //the layers painted by hand in an area of the grid, indexed [z, x] (TerrainLayerSet.None: what is under the painting)
        public static TerrainLayerSet.Sample[,] GetPainting(CityGroundHelper helper, int x, int z, int width, int depth) {
            return GameEngine.Terrain.GetPainted(helper.terrainObj, x, z, width, depth);
        }

        //paints layers by hand in an area of the grid, indexed [z, x], as a terrain edit
        public static void SetPainting(CityGroundHelper helper, int x, int z, TerrainLayerSet.Sample[,] values) {
            History.UndoManager.TouchLayers(x, z, values.GetLength(1), values.GetLength(0));
            GameEngine.Terrain.SetPainted(helper.terrainObj, x, z, values);
        }

        //the layers of an area of the grid as drawn and exported (the painting with the paints of the elements), indexed
        //[z, x]: positions in the city's layers and the blend of the overlay, and the holes
        public static (int baseLayer, int overlay, int blend, bool hole)[,] GetVisibleLayers(CityGroundHelper helper, int x, int z, int width, int depth) {
            var control = GameEngine.Terrain.GetControl(helper.terrainObj, x, z, width, depth);
            var res = new (int, int, int, bool)[depth, width];
            for (int i = 0; i < depth; i++) {
                for (int j = 0; j < width; j++) {
                    var c = control[i, j];
                    res[i, j] = (GameEngine.Terrain.ControlLayer(c), GameEngine.Terrain.ControlOverlay(c), GameEngine.Terrain.ControlBlend(c), GameEngine.Terrain.ControlHole(c));
                }
            }
            return res;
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
