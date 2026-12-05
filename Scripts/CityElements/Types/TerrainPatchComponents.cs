using System.Collections;
using System.Collections.Generic;
using System.IO;

namespace CityElements.Types {
    public class TerrainPatchSettings {
        public string geometry; //optional <module>.<function> of the lua folder: meshes added to the surface of the patch
        //for the cores whose heightmap is the real ground (CoreTerrainSettings): "mesh" (default), "paint" (the patch paints
        //a layer of the heightmap and has no visible mesh) or "both"
        public string terrainMode;
        //the layer painted: a parameter of the patch (an enum: the index of the layer, or a string: its name), or a layer name
        public string paintLayer;
    }

    public class TerrainPatchType: ITypeWithUI {
        public Panel ui;
        public ParameterContainer parameters;
        public TerrainPatchSettings settings;

        public TerrainPatchType(string folder) {
            ui = Parsers.TypeInheritance.Load<Panel>(folder, "ui.json");
            parameters = Parsers.TypeInheritance.Load<ParameterContainer>(folder, "parameters.json");
            settings = Parsers.TypeInheritance.Load<TerrainPatchSettings>(folder, "settings.json");
        }

        public ParameterContainer GetParameters() {
            return parameters;
        }

        public Panel GetUI() {
            return ui;
        }
    }
}
