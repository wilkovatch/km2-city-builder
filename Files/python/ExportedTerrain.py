"""The heightmap terrain of the export JSON, for the exporters of the cores whose heightmap is the real ground.

The "terrain" object of the JSON (present only when the core's settings.json has a "terrain" object with "export")
describes the grid; the samples are in files next to the JSON:

    from ExportedTerrain import ExportedTerrain
    terrain = ExportedTerrain.load(json_path, data["terrain"])   # None if the city has no exported terrain
    h = terrain.height(x, z)                                      # meters, the conformed heights (with the elements)
    terrain.layer(x, z), terrain.hole(x, z)                       # index into terrain.layers (the stronger layer), bool
    terrain.overlay(x, z), terrain.blend(x, z)                    # the weaker layer and its weight (0-127, 0: none)
    terrain.layer_info[i]                                         # name, texture, texturePath, textureSize, color, fields

The layers are the city's (editable per city, the core supplies the defaults). Each sample has two layers at most: the
stronger one (layer) and the weaker one blended over it (overlay, with blend / 255 as its weight). Games keeping one
layer per sample use layer only.

The samples go row by row along +z from the origin corner, each row along +x: sample (x, z) is at
(origin + x * pixelSize, origin + z * pixelSize) in the city (left-handed, y up, as the rest of the JSON).
"""

import array
import os
import sys


class ExportedTerrain:
    def __init__(self, info, heights, layers, holes, overlays=None, blends=None):
        self.size = info["size"]
        self.resolution = info["resolution"]
        self.samples = info["samples"]
        self.pixel_size = info["pixelSize"]
        self.origin = info["origin"]
        self.max_height = info["maxHeight"]
        self.layers = info["layers"]
        self.default_layer = info.get("defaultLayer", 0)
        # the layers with their settings (None for the exports made before the cities had their own layers)
        self.layer_info = info.get("layerInfo")
        self.heights = heights  # array('f'), samples * samples, row-major [z][x]
        self.layer_indices = layers  # bytes
        self.holes = holes  # bytes
        n = self.samples * self.samples
        self.overlay_indices = overlays if overlays is not None else layers  # bytes
        self.blends = blends if blends is not None else bytes(n)  # bytes

    @staticmethod
    def load(json_path, info):
        if info is None:
            return None
        folder = os.path.dirname(os.path.abspath(json_path))

        def read(name):
            with open(os.path.join(folder, name), "rb") as f:
                return f.read()

        heights = array.array("f")
        heights.frombytes(read(info["heightsFile"]))
        if sys.byteorder != "little":
            heights.byteswap()
        n = info["samples"] * info["samples"]
        layers = read(info["layersFile"])
        holes = read(info["holesFile"])
        overlays = read(info["overlaysFile"]) if info.get("overlaysFile") else None
        blends = read(info["blendsFile"]) if info.get("blendsFile") else None
        if len(heights) != n or len(layers) != n or len(holes) != n:
            raise ValueError("the terrain files don't have %d samples" % n)
        if (overlays is not None and len(overlays) != n) or (blends is not None and len(blends) != n):
            raise ValueError("the terrain files don't have %d samples" % n)
        return ExportedTerrain(info, heights, layers, holes, overlays, blends)

    def index(self, x, z):
        return z * self.samples + x

    def height(self, x, z):
        return self.heights[z * self.samples + x]

    def layer(self, x, z):
        return self.layer_indices[z * self.samples + x]

    def overlay(self, x, z):
        return self.overlay_indices[z * self.samples + x]

    def blend(self, x, z):
        return self.blends[z * self.samples + x]

    def hole(self, x, z):
        return self.holes[z * self.samples + x] != 0

    def position(self, x, z):
        """The city position (x, y, z) of the sample."""
        return (self.origin + x * self.pixel_size, self.height(x, z), self.origin + z * self.pixel_size)

    def sample_height(self, px, pz):
        """The height (bilinear) at the city position px, pz, clamped to the terrain."""
        fx = min(max((px - self.origin) / self.pixel_size, 0), self.samples - 1)
        fz = min(max((pz - self.origin) / self.pixel_size, 0), self.samples - 1)
        x0, z0 = min(int(fx), self.samples - 2), min(int(fz), self.samples - 2)
        tx, tz = fx - x0, fz - z0
        h00, h10 = self.height(x0, z0), self.height(x0 + 1, z0)
        h01, h11 = self.height(x0, z0 + 1), self.height(x0 + 1, z0 + 1)
        return (h00 * (1 - tx) + h10 * tx) * (1 - tz) + (h01 * (1 - tx) + h11 * tx) * tz

    def numpy_blends(self):
        """The overlays (uint8, layer indices) and blends (uint8, 0-127) as numpy arrays indexed [z, x]."""
        import numpy as np
        n = self.samples
        return (np.frombuffer(self.overlay_indices, dtype=np.uint8).reshape(n, n),
                np.frombuffer(self.blends, dtype=np.uint8).reshape(n, n))

    def numpy_arrays(self):
        """The samples as numpy arrays indexed [z, x]: heights (float32), layers (uint8), holes (bool)."""
        import numpy as np
        n = self.samples
        heights = np.frombuffer(self.heights.tobytes(), dtype="<f4").reshape(n, n)
        layers = np.frombuffer(self.layer_indices, dtype=np.uint8).reshape(n, n)
        holes = np.frombuffer(self.holes, dtype=np.uint8).reshape(n, n) != 0
        return heights, layers, holes
