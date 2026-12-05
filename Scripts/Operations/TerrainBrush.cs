using System.Collections.Generic;
using Godot;

namespace Operations {
    //The terrain brushes: sculpting the base heights and painting the layers by hand, on the samples of the heightmap grid
    //under a brush of a size, a strength, a softness (the share of the radius over which it fades out) and a shape. A
    //step is either one click (dt null) or a part of a continuous stroke lasting dt seconds. The undo areas are touched
    //here: the caller records the step (UndoManager.Record or the API's ApplyChange).
    public static class TerrainBrush {
        public enum Tool {
            Raise, //adds height (invert: lowers)
            Smooth, //towards the average of the neighbours
            Flatten, //towards a target height
            Noise, //adds fractal noise (invert: subtracts it)
            Paint, //paints a layer, solid where the brush is full (invert: erases the painting)
            Spray, //paints a layer with the strength, blending with what is there (invert: erases softly)
            Ramp //a slope between two points (Ramp), not a brush step
        }

        public class Settings {
            public Tool tool = Tool.Raise;
            public float size = 5; //radius in meters
            public float strength = 0.5f; //0-1
            public float softness = 0.5f; //0-1
            public string shape = "round"; //round, square or one of Shapes()
            public float rotation; //degrees, of the shape
            public bool invert;
            public float noiseScale = 20; //meters, the size of the largest noise features
            public int noiseSeed;
            public int layer = -1; //layer id painted (TerrainLayerSet), -1: erase

            public Settings Clone() => (Settings)MemberwiseClone();
        }

        public const float RaiseRate = 10; //meters per second at strength 1
        public const float RaiseStep = 1; //meters per click at strength 1
        const float BlendRate = 10; //the blending tools apply their strength about this many times per second

        public static bool IsPaintTool(Tool tool) => tool == Tool.Paint || tool == Tool.Spray;

        // Shapes

        const string ShapeFolder = "res://Textures/TerrainBrushes/";
        static List<string> shapeNames;
        static readonly Dictionary<string, (float[] values, int size)> shapeImages = new Dictionary<string, (float[], int)>();

        //the shapes: round and square (made with the softness), then the images of Textures/TerrainBrushes
        public static List<string> Shapes() {
            if (shapeNames != null) return shapeNames;
            shapeNames = new List<string> { "round", "square" };
            var files = new List<string>();
            foreach (var file in DirAccess.GetFilesAt(ShapeFolder)) {
                var name = file.EndsWith(".import") ? file.Substring(0, file.Length - 7) : file;
                if (name.EndsWith(".png") && !files.Contains(name)) files.Add(name);
            }
            files.Sort(System.StringComparer.Ordinal);
            foreach (var file in files) shapeNames.Add(file.Substring(0, file.Length - 4));
            return shapeNames;
        }

        public static string ShapePath(string shape) => ShapeFolder + shape + ".png";

        static (float[] values, int size) ShapeImage(string shape) {
            if (shapeImages.TryGetValue(shape, out var res)) return res;
            res = (null, 0);
            try {
                var image = ResourceLoader.Load<Texture2D>(ShapePath(shape))?.GetImage();
                if (image != null) {
                    if (image.IsCompressed()) image.Decompress();
                    image.Convert(Image.Format.L8);
                    int size = image.GetWidth();
                    var values = new float[size * size];
                    var data = image.GetData();
                    for (int i = 0; i < values.Length && i < data.Length; i++) values[i] = data[i] / 255f;
                    res = (values, size);
                }
            } catch (System.Exception e) {
                GameEngine.LogWarning("The terrain brush shape " + shape + " could not be loaded: " + e.Message);
            }
            shapeImages[shape] = res;
            return res;
        }

        static float Smoothstep(float t) => t * t * (3 - 2 * t);

        //the fade from 1 (at distance 1 - softness) to 0 (at 1) of a distance in brush radii
        static float Falloff(float distance, float softness) {
            if (distance >= 1) return 0;
            if (softness <= 0) return 1;
            var start = 1 - softness;
            if (distance <= start) return 1;
            return Smoothstep(1 - (distance - start) / softness);
        }

        //the weight (0-1) of the brush at an offset in brush radii (u along x, v along z, -1 to 1), before the rotation
        public static float Weight(Settings s, float u, float v) {
            if (s.rotation != 0) {
                var a = Mathf.DegToRad(s.rotation);
                float c = Mathf.Cos(a), si = Mathf.Sin(a);
                (u, v) = (u * c + v * si, -u * si + v * c);
            }
            switch (s.shape) {
                case null:
                case "round":
                    return Falloff(Mathf.Sqrt(u * u + v * v), s.softness);
                case "square":
                    return Falloff(Mathf.Max(Mathf.Abs(u), Mathf.Abs(v)), s.softness);
            }
            var (values, size) = ShapeImage(s.shape);
            if (values == null) return Falloff(Mathf.Sqrt(u * u + v * v), s.softness);
            //bilinear, the image covering -1 to 1 (rows along z)
            float fx = (u + 1) * 0.5f * size - 0.5f, fy = (v + 1) * 0.5f * size - 0.5f;
            if (fx < -0.5f || fy < -0.5f || fx > size - 0.5f || fy > size - 0.5f) return 0;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, size - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, size - 1);
            int x1 = System.Math.Min(x0 + 1, size - 1), y1 = System.Math.Min(y0 + 1, size - 1);
            float tx = Mathf.Clamp(fx - x0, 0, 1), ty = Mathf.Clamp(fy - y0, 0, 1);
            var top = Mathf.Lerp(values[y0 * size + x0], values[y0 * size + x1], tx);
            var bottom = Mathf.Lerp(values[y1 * size + x0], values[y1 * size + x1], tx);
            return Mathf.Lerp(top, bottom, ty);
        }

        //the brush as a grayscale image (size pixels, rows along z), for its preview
        public static Image PreviewImage(Settings s, int size) {
            var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    var w = Weight(s, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1);
                    image.SetPixel(x, y, new Color(1, 1, 1, w));
                }
            }
            return image;
        }

        //the brush as drawn on the terrain (GameEngine.Terrain.SetBrushImage): its weight as a red tint, its radius as a white ring
        public static Image DecalImage(Settings s, int size) {
            var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    float dx = (x + 0.5f) / size * 2 - 1, dz = (y + 0.5f) / size * 2 - 1;
                    var d = Mathf.Sqrt(dx * dx + dz * dz);
                    var w = Weight(s, dx, dz);
                    image.SetPixel(x, y, d > 1 ? new Color(1, 1, 1, 0) : d > 0.96f ? new Color(1, 1, 1, 0.9f) : new Color(1, 0, 0, 0.05f + 0.35f * w));
                }
            }
            return image;
        }

        // Steps

        //the grid area under a brush (clamped to the grid), with the center in grid coordinates; empty if off the terrain
        static Rect2I Area(CityGroundHelper helper, Vector3 center, float radius, out Vector2 gridCenter, int grow = 0) {
            var terrain = helper.terrainObj;
            var samples = GameEngine.Terrain.GetHeightmapResolution(terrain);
            var pixelSize = GameEngine.Terrain.GetPixelSize(terrain);
            var origin = -GameEngine.Terrain.GetSize(terrain) * 0.5f;
            gridCenter = new Vector2((center.X - origin) / pixelSize, (center.Z - origin) / pixelSize);
            var r = radius / pixelSize;
            int x0 = Mathf.FloorToInt(gridCenter.X - r) - grow, z0 = Mathf.FloorToInt(gridCenter.Y - r) - grow;
            int x1 = Mathf.CeilToInt(gridCenter.X + r) + grow, z1 = Mathf.CeilToInt(gridCenter.Y + r) + grow;
            var rect = new Rect2I(x0, z0, x1 - x0 + 1, z1 - z0 + 1).Intersection(new Rect2I(0, 0, samples, samples));
            return rect.Size.X > 0 && rect.Size.Y > 0 ? rect : new Rect2I();
        }

        //the strength of a blending step (smooth, flatten, spray): the strength per click, or about BlendRate times a second
        static float BlendAmount(Settings s, float? dt) {
            var strength = Mathf.Clamp(s.strength, 0, 1);
            if (!dt.HasValue) return strength;
            return strength >= 1 ? 1 : 1 - Mathf.Pow(1 - strength, dt.Value * BlendRate);
        }

        //one step of the brush at the center (program coordinates). flattenHeight: the target of the flatten tool (meters);
        //returns false if the brush is off the terrain or the tool isn't a brush
        public static bool Step(CityGroundHelper helper, Settings s, Vector3 center, float? dt, float flattenHeight = 0) {
            if (s.tool == Tool.Ramp || s.size <= 0 || helper.terrainObj == null) return false;
            var paint = IsPaintTool(s.tool);
            var area = Area(helper, center, s.size, out var gridCenter);
            if (area.Size.X == 0) return false;
            var terrain = helper.terrainObj;
            var pixelSize = GameEngine.Terrain.GetPixelSize(terrain);
            int w = area.Size.X, h = area.Size.Y;
            var weights = new float[h, w];
            var any = false;
            for (int z = 0; z < h; z++) {
                for (int x = 0; x < w; x++) {
                    var u = (area.Position.X + x - gridCenter.X) * pixelSize / s.size;
                    var v = (area.Position.Y + z - gridCenter.Y) * pixelSize / s.size;
                    weights[z, x] = Weight(s, u, v);
                    any |= weights[z, x] > 0;
                }
            }
            if (!any) return true;

            if (paint) {
                History.UndoManager.TouchLayers(area.Position.X, area.Position.Y, w, h);
                var values = GameEngine.Terrain.GetPainted(terrain, area.Position.X, area.Position.Y, w, h);
                var layer = s.invert || s.layer < 0 ? TerrainLayerSet.None : (byte)s.layer;
                var amount = s.tool == Tool.Paint ? 1 : BlendAmount(s, dt);
                for (int z = 0; z < h; z++) {
                    for (int x = 0; x < w; x++) {
                        if (weights[z, x] > 0) values[z, x] = values[z, x].Mix(layer, weights[z, x] * amount);
                    }
                }
                GameEngine.Terrain.SetPainted(terrain, area.Position.X, area.Position.Y, values);
                return true;
            }

            //the heights, with one sample around for the smoothing
            var maxHeight = CityGroundHelper.maxHeight;
            var grown = s.tool == Tool.Smooth ? area.Grow(1).Intersection(new Rect2I(0, 0, GameEngine.Terrain.GetHeightmapResolution(terrain), GameEngine.Terrain.GetHeightmapResolution(terrain))) : area;
            var source = GameEngine.Terrain.GetHeights(terrain, grown.Position.X, grown.Position.Y, grown.Size.X, grown.Size.Y);
            float Source(int gx, int gz) {
                gx = System.Math.Clamp(gx, grown.Position.X, grown.End.X - 1) - grown.Position.X;
                gz = System.Math.Clamp(gz, grown.Position.Y, grown.End.Y - 1) - grown.Position.Y;
                return source[gz, gx];
            }
            var heights = new float[h, w];
            var sign = s.invert ? -1 : 1;
            var raise = Mathf.Max(s.strength, 0) * (dt.HasValue ? RaiseRate * dt.Value : RaiseStep) / (maxHeight * 2); //normalized (raise and noise take strengths over 1, e.g. from the API)
            var blend = BlendAmount(s, dt);
            var target = 0.5f + flattenHeight / (maxHeight * 2);
            var noise = s.tool == Tool.Noise ? new FastNoiseLite {
                NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin, Seed = s.noiseSeed, Frequency = 1f / Mathf.Max(0.1f, s.noiseScale),
                FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 4
            } : null;
            var origin = -GameEngine.Terrain.GetSize(terrain) * 0.5f;
            for (int z = 0; z < h; z++) {
                for (int x = 0; x < w; x++) {
                    int gx = area.Position.X + x, gz = area.Position.Y + z;
                    var value = Source(gx, gz);
                    var weight = weights[z, x];
                    if (weight > 0) {
                        switch (s.tool) {
                            case Tool.Raise:
                                value += sign * raise * weight;
                                break;
                            case Tool.Smooth: {
                                float sum = 0;
                                for (int dz = -1; dz <= 1; dz++) {
                                    for (int dx = -1; dx <= 1; dx++) sum += Source(gx + dx, gz + dz);
                                }
                                value = Mathf.Lerp(value, sum / 9, blend * weight);
                                break;
                            }
                            case Tool.Flatten:
                                value = Mathf.Lerp(value, target, blend * weight);
                                break;
                            case Tool.Noise:
                                value += sign * raise * weight * noise.GetNoise2D(origin + gx * pixelSize, origin + gz * pixelSize);
                                break;
                        }
                    }
                    heights[z, x] = Mathf.Clamp(value, 0, 1);
                }
            }
            History.UndoManager.TouchHeights(area.Position.X, area.Position.Y, w, h);
            helper.elementManager.worldChanged = true;
            GameEngine.Terrain.SetHeightsDelayLOD(terrain, area.Position.X, area.Position.Y, heights);
            return true;
        }

        //an even slope from a to b (program coordinates, their y the heights at the two ends), radius meters wide on each
        //side, fading over the softness; strength: how much of the way to the slope (1: all of it)
        public static bool Ramp(CityGroundHelper helper, Vector3 a, Vector3 b, float radius, float softness, float strength = 1) {
            if (radius <= 0 || helper.terrainObj == null) return false;
            var terrain = helper.terrainObj;
            var pixelSize = GameEngine.Terrain.GetPixelSize(terrain);
            var origin = -GameEngine.Terrain.GetSize(terrain) * 0.5f;
            var samples = GameEngine.Terrain.GetHeightmapResolution(terrain);
            var pa = new Vector2((a.X - origin) / pixelSize, (a.Z - origin) / pixelSize);
            var pb = new Vector2((b.X - origin) / pixelSize, (b.Z - origin) / pixelSize);
            var r = radius / pixelSize;
            int x0 = Mathf.FloorToInt(Mathf.Min(pa.X, pb.X) - r), z0 = Mathf.FloorToInt(Mathf.Min(pa.Y, pb.Y) - r);
            int x1 = Mathf.CeilToInt(Mathf.Max(pa.X, pb.X) + r), z1 = Mathf.CeilToInt(Mathf.Max(pa.Y, pb.Y) + r);
            var area = new Rect2I(x0, z0, x1 - x0 + 1, z1 - z0 + 1).Intersection(new Rect2I(0, 0, samples, samples));
            if (area.Size.X <= 0 || area.Size.Y <= 0) return false;
            int w = area.Size.X, h = area.Size.Y;
            var maxHeight = CityGroundHelper.maxHeight;
            var heights = GameEngine.Terrain.GetHeights(terrain, area.Position.X, area.Position.Y, w, h);
            var ab = pb - pa;
            var length2 = ab.LengthSquared();
            strength = Mathf.Clamp(strength, 0, 1);
            for (int z = 0; z < h; z++) {
                for (int x = 0; x < w; x++) {
                    var p = new Vector2(area.Position.X + x, area.Position.Y + z);
                    var t = length2 > 0 ? Mathf.Clamp((p - pa).Dot(ab) / length2, 0, 1) : 0;
                    var distance = p.DistanceTo(pa + ab * t) / r;
                    var weight = Falloff(distance, softness) * strength;
                    if (weight <= 0) continue;
                    var meters = Mathf.Lerp(a.Y, b.Y, t);
                    heights[z, x] = Mathf.Clamp(Mathf.Lerp(heights[z, x], 0.5f + meters / (maxHeight * 2), weight), 0, 1);
                }
            }
            History.UndoManager.TouchHeights(area.Position.X, area.Position.Y, w, h);
            helper.elementManager.worldChanged = true;
            GameEngine.Terrain.SetHeightsDelayLOD(terrain, area.Position.X, area.Position.Y, heights);
            return true;
        }

        // Pickers

        //the base height (meters) at a point
        public static float PickHeight(Vector3 point) {
            return Terrain.GetHeight(point, baseHeights: true);
        }

        //the layer id drawn at a point (the stronger layer of the nearest sample), -1 if none
        public static int PickLayer(CityGroundHelper helper, Vector3 point) {
            var set = helper.elementManager.TerrainLayers;
            if (set == null || !helper.elementManager.terrainConformer.Active) return -1;
            var area = Area(helper, point, 0, out var gridCenter);
            if (area.Size.X == 0) return -1;
            int x = Mathf.Clamp(Mathf.RoundToInt(gridCenter.X), area.Position.X, area.End.X - 1);
            int z = Mathf.Clamp(Mathf.RoundToInt(gridCenter.Y), area.Position.Y, area.End.Y - 1);
            var position = GameEngine.Terrain.ControlDominant(GameEngine.Terrain.GetControl(helper.terrainObj, x, z, 1, 1)[0, 0]);
            return position < set.layers.Count ? set.layers[position].id : -1;
        }
    }
}
