using System.Collections.Generic;
using System.IO;
using Godot;

public static class TextureImporter {
    static readonly List<string> baseSupportedFormats = new List<string>() { "tga", "dds", "bmp", "jpg", "jpeg", "png" };
    static List<string> fullSupportedFormats, customFormats;

    public static void ReloadTextureFormats() {
        fullSupportedFormats = new List<string>(baseSupportedFormats);
        customFormats = CoreManager.GetList("customTextureFormats", new List<string>());
        fullSupportedFormats.AddRange(customFormats);
    }

    public static List<string> GetSupportedFormats() {
        if (fullSupportedFormats == null) ReloadTextureFormats();
        return fullSupportedFormats;
    }

    //the flags of the format of a texture response of the Python server (above the format itself, see Core Python Integration)
    const int ClampUFlag = 0x10000, ClampVFlag = 0x20000;

    public static Texture2D LoadTexture(string name) {
        return LoadTexture(name, out _);
    }

    //clamp: the axes (x = u, y = v, 1 or 0) where the texture file asks to clamp instead of repeating
    public static Texture2D LoadTexture(string name, out Vector2 clamp) {
        Texture2D tex = null;
        clamp = Vector2.Zero;
        name = PathHelper.ResolveFile(name);
        if (File.Exists(name)) {
            var ext = PathHelper.GetExtension(name);
            if (customFormats == null) ReloadTextureFormats();
            if (customFormats.Contains(ext)) {
                var bytes = PythonManager.SendRequest("texture|" + name);
                if (bytes == null || bytes.Length < 16) {
                    GameEngine.LogError("Python server returned no valid texture data for: " + name);
                    return null;
                }
                var width = System.BitConverter.ToInt32(bytes, 0);
                var height = System.BitConverter.ToInt32(bytes, 4);
                var fmt = System.BitConverter.ToInt32(bytes, 8);
                var mips = System.BitConverter.ToInt32(bytes, 12);
                clamp = new Vector2((fmt & ClampUFlag) != 0 ? 1 : 0, (fmt & ClampVFlag) != 0 ? 1 : 0);
                fmt &= 0xFFFF;
                if (width <= 0 || height <= 0 || mips < 0) {
                    GameEngine.LogError("Python server returned invalid texture dimensions for: " + name);
                    return null;
                }
                tex = GameEngine.Texture.CreateFromPtrData(width, height, fmt, mips, bytes);
            } else {
                switch (ext) {
                    case "tga":
                        tex = ReadTexture(new TextureDecoder.Formats.TGA(), name);
                        break;
                    case "dds": //only dxt1, dxt3 and dxt5, loaded flipped (top row at v = 0, like the textures of the cores)
                        tex = ReadTexture(new TextureDecoder.Formats.DDS(), name, 16384);
                        break;
                    case "bmp": //uncompressed or bitfields bmp
                        tex = ReadTexture(new TextureDecoder.Formats.BMP(), name);
                        break;
                    default: //jpg, png
                        tex = GameEngine.Texture.CreateFromFile(name, ext);
                        break;
                }
            }
        }
        return tex;
    }

    /*public static Sprite GetSprite(string name) { //TODO: in GameEngine
        Sprite res = null;
        var tex = LoadTexture(name);
        if (tex != null) {
            res = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), GameEngine.Vector2.zero);
        }
        return res;
    }*/

    public static string FindTexture(string nameWithoutExtension, bool absolute = false) {
        if (fullSupportedFormats == null) ReloadTextureFormats();
        if (!absolute) {
            foreach (var folder in PathHelper.GetSearchFolders()) {
                var candidate = FindTexture(Path.Combine(folder, nameWithoutExtension), true);
                if (File.Exists(candidate)) return candidate;
            }
            return Path.Combine(PathHelper.LocalFilesPath(), nameWithoutExtension);
        }
        foreach (var format in fullSupportedFormats) {
            var name = PathHelper.ResolveFile(nameWithoutExtension + "." + format);
            if (File.Exists(name)) {
                return name;
            }
        }
        return nameWithoutExtension;
    }

    //Mesh readers give a folder beside the mesh, sometimes absolute. Keep that first, then use the same
    //relative asset path in the city/global/local roots; no game-specific folder names are needed here.
    public static string FindMeshTexture(string folder, string filename, bool withoutExtension = false) {
        folder = folder.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        filename = filename.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        string Find(string path) {
            var candidate = withoutExtension ? FindTexture(path, true) : PathHelper.ResolveFile(path);
            return File.Exists(candidate) ? candidate : null;
        }
        var path = Path.GetFullPath(Path.Combine(folder, filename));
        var result = Find(path);
        if (result != null) return result;
        var folders = new List<string>(PathHelper.GetSearchFolders());
        var insideRoot = false;
        foreach (var root in folders) {
            var relative = Path.GetRelativePath(Path.GetFullPath(root), path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) continue;
            insideRoot = true;
            foreach (var searchFolder in folders) {
                result = Find(Path.Combine(searchFolder, relative));
                if (result != null) return result;
            }
            break;
        }
        //a mesh outside the roots (e.g. made by a generator in its cache folder): the folder of the same name in the roots
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        if (!insideRoot && !string.IsNullOrEmpty(folderName) && !Path.IsPathRooted(filename)) {
            foreach (var searchFolder in folders) {
                result = Find(Path.Combine(searchFolder, folderName, filename));
                if (result != null) return result;
            }
        }
        if (!Path.IsPathRooted(filename)) {
            foreach (var searchFolder in folders) {
                result = Find(Path.Combine(searchFolder, filename));
                if (result != null) return result;
            }
        }
        return null;
    }

    static Texture2D ReadTexture(TextureDecoder.TextureDecoder decoder, string filename, int buffer = 4096) {
        try {
            //read only access, so that read only files can be loaded too
            using var r = new BufferedBinaryReader(File.Open(filename, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read), buffer);
            var res = decoder.DecodeTexture(r);
            if (res == null) GameEngine.LogError("Unable to load texture: " + filename);
            return res;
        } catch (System.Exception e) {
            GameEngine.LogError("Unable to load texture " + filename + ": " + e.Message);
            return null;
        }
    }
}
