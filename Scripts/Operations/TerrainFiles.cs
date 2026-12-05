using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;

namespace Operations {
    //Import and export of the heightmap and of the terrain layers as images, for other terrain tools and games: the
    //heights as 16-bit grayscale PNG or raw 16-bit (R16/RAW, little endian, square), or any image Godot reads (8-bit);
    //the layers as one 8-bit grayscale mask per layer (its weight). The images are north up, as seen from above: the
    //first row is the +z edge of the terrain. The grid samples map to the corners of the image pixels, so an export
    //imported again at the same size gives the same samples.
    public static class TerrainFiles {
        public static readonly string[] HeightExtensions = { ".png", ".r16", ".raw" };

        // Heights

        //the values (0-1) of a grayscale image, indexed [row, column], the first row the top of the image
        public static float[,] ReadImage(string path) {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".r16" || ext == ".raw") return ReadR16(path);
            if (ext == ".png") {
                var png = ReadPng16(File.ReadAllBytes(path));
                if (png != null) return png;
            }
            var image = Image.LoadFromFile(path);
            if (image == null || image.IsEmpty()) throw new IOException("can't read the image " + path);
            if (image.IsCompressed()) image.Decompress();
            var res = new float[image.GetHeight(), image.GetWidth()];
            for (int y = 0; y < res.GetLength(0); y++) {
                for (int x = 0; x < res.GetLength(1); x++) {
                    var c = image.GetPixel(x, y);
                    res[y, x] = (c.R + c.G + c.B) / 3;
                }
            }
            return res;
        }

        static float[,] ReadR16(string path) {
            var bytes = File.ReadAllBytes(path);
            var side = (int)System.Math.Round(System.Math.Sqrt(bytes.Length / 2));
            if (side < 2 || side * side * 2 != bytes.Length) throw new IOException("a raw heightmap must be square, 16 bits per sample: " + path);
            var res = new float[side, side];
            for (int i = 0; i < side * side; i++) res[i / side, i % side] = (bytes[i * 2] | bytes[i * 2 + 1] << 8) / 65535f;
            return res;
        }

        //the first channel of a 16-bit PNG (not interlaced), null for other PNGs (read by Godot, which reads them as 8-bit)
        static float[,] ReadPng16(byte[] bytes) {
            if (bytes.Length < 33 || bytes[0] != 0x89 || bytes[1] != 'P' || bytes[2] != 'N' || bytes[3] != 'G') return null;
            int width = 0, height = 0, channels = 0;
            var data = new MemoryStream();
            for (int pos = 8; pos + 8 <= bytes.Length;) {
                var length = BigEndian(bytes, pos);
                var type = System.Text.Encoding.ASCII.GetString(bytes, pos + 4, 4);
                var start = pos + 8;
                if (start + length > bytes.Length) throw new IOException("truncated PNG");
                if (type == "IHDR") {
                    width = BigEndian(bytes, start);
                    height = BigEndian(bytes, start + 4);
                    int depth = bytes[start + 8], color = bytes[start + 9], interlace = bytes[start + 12];
                    if (depth != 16 || interlace != 0) return null;
                    channels = color switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
                    if (channels == 0) return null;
                } else if (type == "IDAT") {
                    data.Write(bytes, start, length);
                } else if (type == "IEND") {
                    break;
                }
                pos = start + length + 4;
            }
            if (channels == 0 || width <= 0 || height <= 0) return null;
            data.Position = 0;
            var raw = new MemoryStream();
            using (var z = new ZLibStream(data, CompressionMode.Decompress)) z.CopyTo(raw);
            var pixels = raw.GetBuffer();
            int bpp = channels * 2, stride = width * bpp;
            if (raw.Length < (long)(stride + 1) * height) throw new IOException("truncated PNG data");
            var res = new float[height, width];
            var prev = new byte[stride];
            var row = new byte[stride];
            for (int y = 0; y < height; y++) {
                var offset = y * (stride + 1);
                var filter = pixels[offset];
                System.Array.Copy(pixels, offset + 1, row, 0, stride);
                for (int i = 0; i < stride; i++) {
                    int a = i >= bpp ? row[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    row[i] = (byte)(row[i] + filter switch {
                        1 => a,
                        2 => b,
                        3 => (a + b) / 2,
                        4 => Paeth(a, b, c),
                        _ => 0
                    });
                }
                for (int x = 0; x < width; x++) res[y, x] = (row[x * bpp] << 8 | row[x * bpp + 1]) / 65535f;
                (prev, row) = (row, prev);
            }
            return res;
        }

        static int Paeth(int a, int b, int c) {
            int p = a + b - c, pa = System.Math.Abs(p - a), pb = System.Math.Abs(p - b), pc = System.Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        static int BigEndian(byte[] b, int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];

        //writes values (0-1, indexed [row, column]) as a 16-bit grayscale PNG or raw 16-bit file (by the extension)
        public static void Write16(string path, float[,] values) {
            int height = values.GetLength(0), width = values.GetLength(1);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".r16" || ext == ".raw") {
                if (width != height) throw new System.ArgumentException("a raw heightmap must be square");
                var bytes = new byte[width * height * 2];
                for (int y = 0; y < height; y++) {
                    for (int x = 0; x < width; x++) {
                        var v = To16(values[y, x]);
                        bytes[(y * width + x) * 2] = (byte)v;
                        bytes[(y * width + x) * 2 + 1] = (byte)(v >> 8);
                    }
                }
                File.WriteAllBytes(path, bytes);
                return;
            }
            //PNG: grayscale 16-bit, each row with the Sub filter
            var raw = new MemoryStream();
            var line = new byte[width * 2 + 1];
            for (int y = 0; y < height; y++) {
                line[0] = 1;
                //Sub works on each byte: the byte minus the same byte of the previous pixel, modulo 256
                for (int x = 0; x < width; x++) {
                    int cur = To16(values[y, x]), before = x > 0 ? To16(values[y, x - 1]) : 0;
                    line[1 + x * 2] = (byte)((cur >> 8) - (before >> 8));
                    line[2 + x * 2] = (byte)((cur & 0xff) - (before & 0xff));
                }
                raw.Write(line, 0, line.Length);
            }
            var compressed = new MemoryStream();
            using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true)) {
                raw.Position = 0;
                raw.CopyTo(z);
            }
            using var file = File.Create(path);
            file.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
            var header = new byte[13];
            WriteBigEndian(header, 0, width);
            WriteBigEndian(header, 4, height);
            header[8] = 16; //bit depth
            header[9] = 0; //grayscale
            WriteChunk(file, "IHDR", header);
            WriteChunk(file, "IDAT", compressed.ToArray());
            WriteChunk(file, "IEND", new byte[0]);
        }

        static int To16(float v) => (int)System.Math.Round(System.Math.Clamp(v, 0, 1) * 65535);

        static void WriteBigEndian(byte[] b, int i, int v) {
            b[i] = (byte)(v >> 24);
            b[i + 1] = (byte)(v >> 16);
            b[i + 2] = (byte)(v >> 8);
            b[i + 3] = (byte)v;
        }

        static void WriteChunk(Stream stream, string type, byte[] data) {
            var length = new byte[4];
            WriteBigEndian(length, 0, data.Length);
            stream.Write(length);
            var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            stream.Write(typeBytes);
            stream.Write(data);
            var crc = Crc32(Crc32(0xffffffff, typeBytes), data) ^ 0xffffffff;
            var crcBytes = new byte[4];
            WriteBigEndian(crcBytes, 0, (int)crc);
            stream.Write(crcBytes);
        }

        static uint[] crcTable;

        static uint Crc32(uint crc, byte[] data) {
            if (crcTable == null) {
                var table = new uint[256];
                for (uint n = 0; n < 256; n++) {
                    var c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }
                crcTable = table;
            }
            foreach (var b in data) crc = crcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
            return crc;
        }

        //bilinear resampling of values [row, column] to a size, the corners on the corners
        public static float[,] Resample(float[,] values, int width, int height) {
            int h = values.GetLength(0), w = values.GetLength(1);
            if (w == width && h == height) return values;
            var res = new float[height, width];
            for (int y = 0; y < height; y++) {
                var fy = height > 1 ? (float)y / (height - 1) * (h - 1) : 0;
                int y0 = System.Math.Min((int)fy, h - 1), y1 = System.Math.Min(y0 + 1, h - 1);
                var ty = fy - y0;
                for (int x = 0; x < width; x++) {
                    var fx = width > 1 ? (float)x / (width - 1) * (w - 1) : 0;
                    int x0 = System.Math.Min((int)fx, w - 1), x1 = System.Math.Min(x0 + 1, w - 1);
                    var tx = fx - x0;
                    var top = Mathf.Lerp(values[y0, x0], values[y0, x1], tx);
                    var bottom = Mathf.Lerp(values[y1, x0], values[y1, x1], tx);
                    res[y, x] = Mathf.Lerp(top, bottom, ty);
                }
            }
            return res;
        }

        //sets the base heights from an image (black: min meters, white: max meters) as a terrain edit; returns how many
        //samples were out of the range of the terrain and clamped
        public static int ImportHeights(CityGroundHelper helper, string path, float min, float max) {
            var grid = Terrain.GetGridSize(helper);
            var image = Resample(ReadImage(path), grid, grid);
            var heights = new float[grid, grid];
            var clamped = 0;
            for (int z = 0; z < grid; z++) {
                for (int x = 0; x < grid; x++) {
                    var v = Terrain.ToValue(min + image[grid - 1 - z, x] * (max - min));
                    if (v < 0 || v > 1) clamped++;
                    heights[z, x] = Mathf.Clamp(v, 0, 1);
                }
            }
            History.UndoManager.TouchWholeHeightmap();
            GameEngine.Terrain.SetHeightmap(helper.terrainObj, CityGroundHelper.maxHeight, heights);
            helper.elementManager.worldChanged = true;
            return clamped;
        }

        //writes the heights (the base, or as conformed to the elements) as a 16-bit image of size pixels (the grid if 0),
        //black at min and white at max meters (the lowest and highest height if null); returns the range written
        public static (float min, float max) ExportHeights(CityGroundHelper helper, string path, bool conformed, int size = 0, float? min = null, float? max = null) {
            var grid = Terrain.GetGridSize(helper);
            var heights = Terrain.GetHeights(helper, 0, 0, grid, grid, conformed);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var h in heights) {
                lo = System.Math.Min(lo, h);
                hi = System.Math.Max(hi, h);
            }
            var from = min ?? lo;
            var to = max ?? hi;
            if (to <= from) to = from + 1;
            var values = new float[grid, grid];
            for (int z = 0; z < grid; z++) {
                for (int x = 0; x < grid; x++) values[grid - 1 - z, x] = (heights[z, x] - from) / (to - from);
            }
            if (size > 0) values = Resample(values, size, size);
            Write16(path, values);
            return (from, to);
        }

        // Layers

        //writes the weight of every layer of the city (as drawn and exported: the painting with the paints of the elements)
        //as an 8-bit grayscale PNG <prefix><layer name>.png in the folder; returns the files by layer name
        public static Dictionary<string, string> ExportLayerMasks(CityGroundHelper helper, string folder, string prefix) {
            var set = helper.elementManager.TerrainLayers;
            var grid = Terrain.GetGridSize(helper);
            var visible = Terrain.GetVisibleLayers(helper, 0, 0, grid, grid);
            var res = new Dictionary<string, string>();
            Directory.CreateDirectory(folder);
            for (int i = 0; i < set.layers.Count; i++) {
                var image = Image.CreateEmpty(grid, grid, false, Image.Format.L8);
                for (int z = 0; z < grid; z++) {
                    for (int x = 0; x < grid; x++) {
                        var (baseLayer, overlay, blend, _) = visible[z, x];
                        var w = (baseLayer == i ? 255 - blend : 0) + (overlay == i && blend > 0 ? blend : 0);
                        image.SetPixel(x, grid - 1 - z, new Color(w / 255f, w / 255f, w / 255f));
                    }
                }
                var path = Path.Combine(folder, prefix + SafeName(set.layers[i].name) + ".png");
                var error = image.SavePng(path);
                if (error != Error.Ok) throw new IOException("can't write " + path + ": " + error);
                res[set.layers[i].name] = path;
            }
            return res;
        }

        static string SafeName(string name) {
            var chars = name.ToCharArray();
            for (int i = 0; i < chars.Length; i++) {
                if (System.Array.IndexOf(Path.GetInvalidFileNameChars(), chars[i]) >= 0) chars[i] = '_';
            }
            return new string(chars);
        }

        //replaces the painting by hand with masks (images of the weights of layers, by layer id) as a terrain edit: each
        //sample keeps its two strongest layers, where the masks add up to less than 1 the rest is what is under the
        //painting (the default layer, the auto-paint rules)
        public static void ImportLayerMasks(CityGroundHelper helper, Dictionary<int, string> masks) {
            var grid = Terrain.GetGridSize(helper);
            var weights = new List<(byte id, float[,] values)>();
            foreach (var entry in masks) weights.Add(((byte)entry.Key, Resample(ReadImage(entry.Value), grid, grid)));
            var painting = new TerrainLayerSet.Sample[grid, grid];
            for (int z = 0; z < grid; z++) {
                for (int x = 0; x < grid; x++) {
                    float sum = 0;
                    byte first = TerrainLayerSet.None, second = TerrainLayerSet.None;
                    float w1 = 0, w2 = 0;
                    foreach (var (id, values) in weights) {
                        var w = Mathf.Clamp(values[grid - 1 - z, x], 0, 1);
                        sum += w;
                        if (w > w1) {
                            (second, w2) = (first, w1);
                            (first, w1) = (id, w);
                        } else if (w > w2) {
                            (second, w2) = (id, w);
                        }
                    }
                    //what is under the painting takes what the masks leave
                    var under = 1 - sum;
                    if (under > w1) {
                        (second, w2) = (first, w1);
                        (first, w1) = (TerrainLayerSet.None, under);
                    } else if (under > w2) {
                        (second, w2) = (TerrainLayerSet.None, under);
                    }
                    var blend = w1 + w2 > 0 ? (int)System.Math.Round(w2 / (w1 + w2) * 255) : 0;
                    painting[z, x] = blend <= 0 || second == first ? new TerrainLayerSet.Sample(first, TerrainLayerSet.None, 0)
                        : new TerrainLayerSet.Sample(first, second, (byte)blend);
                }
            }
            Terrain.SetPainting(helper, 0, 0, painting);
        }
    }
}
