using SVector3 = States.SerializableVector3;
using SQuaternion = States.SerializableQuaternion;
using SVector2 = States.SerializableVector2;

namespace IO.SavedCity {
    [System.Serializable]
    public struct MeshInstance {
        public int id;
        public string name;
        public string mesh;
        public ObjectState settings;
        public SVector3 position;
        public SVector3 scale;
        public SQuaternion rotation;
    }

    [System.Serializable]
    public struct Road {
        public int id;
        public string name;
        public ObjectState state;
        public ObjectState instanceState;
        public SVector3[] points;
        //yaw and roll of each point (degrees), missing when the road has none
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public SVector2[] pointRotations;
        public int startIntersectionId; //reference to an intersection
        public int endIntersectionId; //reference to an intersection
        //replaced by custom elements: hidden and not exported, kept for the elements connected to it
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public bool ghost;
    }

    [System.Serializable]
    public struct Intersection {
        public int id;
        public string name;
        public int[] roads; //references to roads
        public SVector3 center;
        public ObjectState state;
        public ObjectState instanceState;
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public bool ghost; //as for roads
    }

    [System.Serializable]
    public enum LinkType {
        None, Point, Line,
        Column, //on the vertical line of a terrain point (elementId), see ColumnAnchor
        Centre //on the center of an intersection (elementId, element type Intersection), see IntersectionAnchor
    }

    [System.Serializable]
    public enum LinkElementType {
        None, Road, Intersection, TerrainPoint
    }

    [System.Serializable]
    public struct TerrainPoint {
        public int id;
        public SVector3 position;
        public bool dividing;
        public LinkType linkType;
        public LinkElementType elementType; //type of the entity the anchor is in (if the point is on an anchor)
        public int elementId; //reference to a road, intersection or previous terrain point (Point: fixed, Column: vertical)
        public int anchorIndex; //index of the anchor (or link start point) in the road/intersection (or link end point id if element type is terrain point)
        public float percent; //used if linktype is line
        //the rotation of the rotatable points of the custom elements (euler angles in degrees), missing for the others
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public SVector3? rotation;
        //the scale of the scalable points of the custom elements, missing for the others
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public SVector3? scale;
    }

    [System.Serializable]
    public struct TerrainPatch {
        public int id;
        public string name;
        public ObjectState state;
        public int[] perimeterPointsIds; //references to terrain points
        public int[] internalPointsIds; //references to terrain points
        //only read: the border meshes of the cities saved before they were removed (the core migrations convert them)
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public Newtonsoft.Json.Linq.JArray borderMeshes;
    }

    [System.Serializable]
    public struct BuildingLine {
        public int id;
        public string name;
        public ObjectState state;
        public ObjectState instanceState;
        public int[] linePoints; //references to terrain points
        public ObjectState[] buildings;
        public ObjectState[] sides;
    }

    [System.Serializable]
    public struct PolygonalBuilding {
        public int id;
        public string name;
        public ObjectState state; //with the shared side state of the walls (sideState)
        public ObjectState instanceState;
        public int[] points; //references to terrain points
        public ObjectState[] wallStates; //the side states of the walls starting at the points (null for none)
    }

    //a reference to an element of the city (a parameter of a custom element, or the element it replaces)
    [System.Serializable]
    public struct ElementReference {
        public string kind; //road, intersection, terrainPatch, buildingLine, polygonalBuilding, customElement
        public int id;
    }

    [System.Serializable]
    public struct CustomElement {
        public int id;
        public string name;
        public ObjectState state; //the type and the parameters
        public Newtonsoft.Json.Linq.JToken points; //the tree: anchorable leaves are terrain point ids, independent leaves are transform values
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int[] meshVertices; //terrain point ids
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int[] triangles;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public SVector2[] uvs;
        public int containerId; //reference to another custom element, -1 if none
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public ElementReference? source; //the procedural element it replaces (a ghost)
    }

    [System.Serializable]
    public struct SavedCity {
        public int heightmapResolution;
        public float maxHeight;
        public int terrainSize;
        public string heightMap;
        //the terrain layers of the city (for the cores with a heightmap terrain; the core's defaults if missing)
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public TerrainLayerSet terrain;
        //the layers painted by hand, compressed like heightMap: three planes of one byte per heightmap sample, the base
        //layer ids, the overlay layer ids (255: what is under the painting) and the blends (the weight of the overlay,
        //0-255); omitted if nothing was painted
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string terrainPainting;
        //only read: the painting of the cities saved before the blends (one plane of base layers, by index of the core's layers)
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string terrainLayers;
        public ObjectState cityProperties;
        public MeshInstance[] meshes;
        public Road[] roads;
        public Intersection[] intersections;
        public TerrainPoint[] terrainPoints;
        public TerrainPatch[] terrainPatches;
        public BuildingLine[] buildingLines;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public PolygonalBuilding[] polygonalBuildings;
        public CustomElement[] customElements;

        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public CustomElement[] lowLevelElements; //only read: the custom elements of the cities saved before their rename
    }
}
