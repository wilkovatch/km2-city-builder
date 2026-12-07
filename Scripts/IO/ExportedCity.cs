using System.Collections.Generic;

namespace IO.ExportedCity {
    [System.Serializable]
    public class SubmeshData {
        public int materialId;
        public string b64ia_indices; //int[]
    }

    [System.Serializable]
    public class MeshData {
        public string b64v3a_vertices; //Vector3[]
        public string b64v3a_normals; //Vector3[]
        public string b64v2a_uvs; //Vector2[]
        public SubmeshData[] submeshes;
    }

    [System.Serializable]
    public class DictMesh {
        public string name;
        public string b64v3_boundsMin; //Vector3
        public string b64v3_boundsMax; //Vector3
    }

    [System.Serializable]
    public class MeshReference {
        public int meshId;
        public string b64v3_position; //Vector3
        public string b64v3_scale; //Vector3
        public string b64q_rotation; //Quaternion
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public object data; //optional values given by the script of a props type
    }

    [System.Serializable]
    public class MeshInstance {
        public int id;
        public string name;
        public string type; //the mesh instance type (null for the parametric objects)
        public ObjectState settings;
        public MeshReference reference;
    }

    [System.Serializable]
    public class PropLine {
        public string name;
        public MeshReference[] props; //all the placements in order: meshId -1 if without a model
    }

    [System.Serializable]
    public class BaseData {
        public string name;
        public ObjectState fields;
        public MeshData mesh;
        public MeshData collider;
        public PropLine[] propLines;
    }

    [System.Serializable]
    public class Road {
        public int id;
        public BaseData data;
        public string b64v3a_points; //Vector3[]
        public int startIntersectionId;
        public int endIntersectionId;
        public bool ghost; //replaced by custom elements: only kept for the elements connected to it, not to be exported as it is
    }

    [System.Serializable]
    public class Intersection {
        public int id;
        public BaseData data;
        public string b64v3_center; //Vector3
        public Road[] roadsThrough;
        public int[] roads;
        public bool ghost; //as for roads
    }

    [System.Serializable]
    public class TerrainPatch {
        public int id;
        public BaseData data;
        public string b64v3a_perimeterPoints; //Vector3[]
        public string b64v3a_internalPoints; //Vector3[]
        //for the cores with a heightmap terrain (CoreTerrainSettings): "paint" or "both" when the patch paints a layer of
        //the terrain (in Terrain.layersFile), the patch has no mesh to export with "paint"; omitted for "mesh"
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string terrainMode;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string paintLayer; //the name of the layer painted
    }

    [System.Serializable]
    public class Facade {
        public Dictionary<int, string[][]> b64f_instances; //int, List<List<Matrix4x4>> /*float[][][]*/ 
        //the grid of the facade, only for the side types with exportCells (omitted otherwise): the cells are placed from
        //origin (the low end of the facade's start) along right (unit vector, horizontal) and up; normal faces outwards
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public FacadeCell[] cells;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string b64v3_origin; //Vector3
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string b64v3_right; //Vector3
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string b64v3_normal; //Vector3
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public float? length; //horizontal, along right
    }

    //a block of a facade (BuildingSideGenerator.Cell): x, y, width, height in the facade's frame
    [System.Serializable]
    public class FacadeCell {
        public int floor; //from the bottom: the ground floor is 0 when the side has one, the upper floors follow
        public string part; //"upper" or, for the ground floor, "bottom" (the base on sloped ground), "middle" or "top"
        public int slice; //the index of the first slice of the block along the floor
        public int count; //identical slices merged into the block
        public int block; //the index of the block in the side's blockDict (data.fields.blockDict)
        public float x, y, width, height;
    }

    [System.Serializable]
    public class BuildingSide {
        public BaseData data;
        public Facade[] facades;
        public MeshData[] meshDict;
        public MeshData[] paramMeshes;
    }

    [System.Serializable]
    public class Building {
        public BaseData data;
        public BuildingSide front;
        public BuildingSide left;
        public BuildingSide right;
        public BuildingSide back;
        public MeshData roof;
        public string b64v3a_spline; //Vector3[]
        public string b64v3a_splineNormals; //Vector3[]
        public string b64v3a_splineActualNormals; //Vector3[]
    }

    [System.Serializable]
    public class BuildingLine {
        public int id;
        public BaseData data;
        public BuildingSide[] sides;
        public string b64v3a_linePoints; //Vector3[]
        public Building[] buildings;
    }

    //a polygonal building: its walls are buildings with only the front side, one for each edge of its closed outline
    [System.Serializable]
    public class PolygonalBuilding {
        public int id;
        public BaseData data;
        public string b64v3a_points; //Vector3[], the points of the outline, in its order
        public int[] wallPoints; //for each wall, the index of the point its edge starts at (the edge goes to the next point)
        public bool selfIntersecting; //the outline crosses itself
        public MeshData roof;
        public Building[] walls;
    }

    //a reference to another element of the city (kind: road, intersection, terrainPatch, buildingLine, polygonalBuilding, customElement)
    [System.Serializable]
    public class ElementReference {
        public string kind;
        public int id;
    }

    //a custom element: data.fields.state has its type and parameters (the references as ElementReference objects),
    //data.mesh the geometry built by its script; the control points have the structure defined by its type, each point
    //being {"id": <terrain point id>, "position": [x, y, z]} (plus "rotation" for the rotatable ones, "scale" for the scalable ones, and "anchor" for the ones
    //attached to a road or intersection: kind, id, index, roadEnd, insideDirection), the same id for a point shared with other elements
    [System.Serializable]
    public class CustomElement {
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string validationError;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public CustomElementSplineGeometry.Data spline;
        public int id;
        public string type;
        public BaseData data;
        public Newtonsoft.Json.Linq.JToken points;
        public Newtonsoft.Json.Linq.JArray vertices; //the vertices of the mesh, as the points
        public int[] triangles;
        public float[][] uvs; //of the vertices (editable or given by the script), null if the type has none
        public int containerId; //-1 if none
        public ElementReference source; //the procedural element it replaces (a ghost), null if none
    }

    [System.Serializable]
    public class Material {
        public int id;
        public ObjectState data;
    }

    //a type of the core and the types it extends (category: the folder of the type in the elements folder of the core)
    [System.Serializable]
    public class TypeAncestry {
        public string category;
        public string name;
        public string[] ancestry; //the type itself, then its ancestors, nearest first
    }

    //A terrain layer of the city (TerrainLayerSet), for the exporters
    [System.Serializable]
    public class TerrainLayer {
        public string name;
        public string texture; //as set in the city (a file of the city folders)
        public string texturePath; //the absolute path of the texture found, null if missing
        public float textureSize; //meters per repetition of the texture
        public float[] color; //RGB 0-255
        public System.Collections.Generic.Dictionary<string, string> fields; //the core's layer fields (CoreTerrainSettings.layerFields)
    }

    //The heightmap terrain, for the cores where it's the real ground (CoreTerrainSettings with export): the conformed
    //heights (the base with the stamps of the elements), the painted layers and the holes. The samples are in files next
    //to the JSON (file names relative to its folder), row by row along +z from the origin corner, each row along +x:
    //sample (x, z) is at (origin + x * pixelSize, origin + z * pixelSize). See Files/python/ExportedTerrain.py.
    [System.Serializable]
    public class Terrain {
        public float size; //the side of the terrain, in meters
        public int resolution; //the heightmap resolution (samples = resolution + 1 per side)
        public int samples;
        public float pixelSize;
        public float origin; //x and z of the first sample (-size / 2)
        public float maxHeight; //the heights are between -maxHeight and maxHeight
        public string heightsFile; //float32 little endian, meters
        public string layersFile; //uint8, the index (in layers) of the stronger layer of the sample
        public string overlaysFile; //uint8, the index of the weaker layer (blended over the stronger one)
        public string blendsFile; //uint8, the weight of the weaker layer, 0-127 (0: the stronger layer only)
        public string holesFile; //uint8, 1 for a hole
        public string[] layers; //the names of the layers of the city
        public TerrainLayer[] layerInfo; //the layers of the city, in the same order
        public int defaultLayer;
    }

    [System.Serializable]
    public class ExportReportInfo {
        public string file; //where the exporter writes its warnings and errors, one JSON object per line (see Files/python/ExportReport.py)
        public bool validation; //a dry export validating the city, to a temporary folder deleted afterwards
    }

    [System.Serializable]
    public class ExportedCity {
        public DictMesh[] meshDict;
        public Material[] materialDict;
        public Road[] roads;
        public Intersection[] intersections;
        public TerrainPatch[] terrainPatches;
        public BuildingLine[] buildingLines;
        public PolygonalBuilding[] polygonalBuildings;
        public MeshInstance[] meshInstances;
        public CustomElement[] customElements;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public Terrain terrain; //null (omitted) unless the core exports its heightmap terrain

        public ObjectState cityProperties;
        public TypeAncestry[] typeAncestry;
        public string cityFolder; //the folder of the city project (with its own geometry and texture folders)
        public string[] searchFolders; //where the files of the city are looked for: the city folder, then the extra folders
        public ExportReportInfo report; //null when the JSON isn't written for an exporter
        //the check of the core run on the JSON (see Operations.Checks): {"name": ..., "targets": [{"kind", "id", "name"}]}
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public Newtonsoft.Json.Linq.JObject check;
    }
}
