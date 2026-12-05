using System.Collections.Generic;
using Godot;
using Input = GameEngine.Input;
using KeyCommand = GameEngine.Input.KeyCommand;
using RaycastHit = GameEngine.Raycast.RaycastHit;
using TB = Operations.TerrainBrush;

namespace TerrainModifier {
    //The terrain brushes of the terrain panel (Operations.TerrainBrush): a stroke while the button is held (one step per
    //click with singleStep), Shift inverts the tool (lower, erase), Ctrl+click picks the height (flatten) or the layer
    //(paint) under the cursor; the ramp tool is dragged from its start to its end
    public class Brush : TerrainModifier {
        public TB.Settings settings;
        public float? flattenHeight; //the target of the flatten tool, null: the height under the start of the stroke
        public System.Action<float> onPickHeight;
        public System.Action<int> onPickLayer;
        float strokeFlatten;
        bool picking, wasPressed;
        Vector3? rampStart;
        Vector3 lastPoint;
        string previewKey;

        public Brush(CityGroundHelper helper, TB.Settings settings, bool singleStep) : base(helper, settings.size, settings.strength, singleStep) {
            this.settings = settings;
        }

        public override void ShowOnMap(List<RaycastHit?> hits) {
            if (!hits[0].HasValue) {
                helper.SetCirclePosition(GameEngine.Vector3.zero, 0);
                return;
            }
            var key = settings.shape + "/" + settings.softness + "/" + settings.rotation;
            if (key != previewKey) {
                previewKey = key;
                helper.SetBrushImage(TB.DecalImage(settings, 128));
            }
            helper.SetCirclePosition(hits[0].Value.point, settings.size);
        }

        public override void Apply(List<RaycastHit?> hits) {
            ShowOnMap(hits);
            var hit = hits[0];
            if (hit.HasValue) lastPoint = hit.Value.point;
            var pressed = Input.GetInputPressed(KeyCommand.Select);
            //the first frame of a press (not GetInputStart: a press simulated by the tests isn't "just pressed" here)
            var start = pressed && !wasPressed;
            wasPressed = pressed;
            if (start && hit.HasValue && Input.GetInputPressed(KeyCommand.Modifier2)) {
                Pick(hit.Value.point);
                picking = true;
                return;
            }
            if (picking) {
                picking = pressed;
                return;
            }
            if (settings.tool == TB.Tool.Ramp) {
                if (start && hit.HasValue) rampStart = OnBase(hit.Value.point);
                if (!pressed && rampStart.HasValue) {
                    TB.Ramp(helper, rampStart.Value, OnBase(lastPoint), settings.size, settings.softness, settings.strength);
                    rampStart = null;
                }
                return;
            }
            if (!pressed || !hit.HasValue) return;
            if (start) strokeFlatten = flattenHeight ?? TB.PickHeight(hit.Value.point);
            if (singleStep && !start) return;
            var s = settings;
            if (Input.GetInputPressed(KeyCommand.Modifier1)) {
                s = settings.Clone();
                s.invert = !s.invert;
            }
            TB.Step(helper, s, hit.Value.point, singleStep ? null : (float)helper.GetProcessDeltaTime(), strokeFlatten);
        }

        static Vector3 OnBase(Vector3 point) {
            return new Vector3(point.X, TB.PickHeight(point), point.Z);
        }

        void Pick(Vector3 point) {
            if (TB.IsPaintTool(settings.tool)) {
                var layer = TB.PickLayer(helper, point);
                if (layer >= 0) onPickLayer?.Invoke(layer);
            } else {
                onPickHeight?.Invoke(TB.PickHeight(point));
            }
        }

        public override void Deform(Node3D terrain, Vector3 pos, float delta) {
        }
    }
}
