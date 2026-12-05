using System.Collections.Generic;
using Godot;
using RaycastHit = GameEngine.Raycast.RaycastHit;

namespace TerrainModifier {
    //Paints a layer of the heightmap terrain by hand (the base layer map under the paints of the elements, see
    //GameEngine.Terrain.SetPainted); GameEngine.Terrain.Unpainted erases the painting
    public class Paint : TerrainModifier {
        readonly byte layer;

        public Paint(CityGroundHelper helper, float range, int layer, bool singleStep) : base(helper, range, 1, singleStep) {
            this.layer = layer < 0 ? GameEngine.Terrain.Unpainted : (byte)layer;
        }

        public override void ShowOnMap(List<RaycastHit?> hits) {
            if (!hits[0].HasValue) {
                helper.SetCirclePosition(GameEngine.Vector3.zero, 0);
                return;
            }
            helper.SetCirclePosition(hits[0].Value.point, range);
        }

        protected override void TouchUndo() {
            History.UndoManager.TouchLayers(xBase, yBase, size, size);
        }

        public override void Deform(Node3D terrain, Vector3 pos, float delta) {
            var values = GameEngine.Terrain.GetPainted(terrain, xBase, yBase, size, size);
            for (int x = 0; x < size; x++) {
                for (int y = 0; y < size; y++) {
                    if (GameEngine.Vector3.Distance(new Vector3(x, 0, y), loopPos) < scaledRange) values[y, x] = layer;
                }
            }
            GameEngine.Terrain.SetPainted(terrain, xBase, yBase, values);
        }
    }
}
