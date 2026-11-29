using System.Collections.Generic;
using Godot;
using Input = GameEngine.Input;
using KeyCommand = GameEngine.Input.KeyCommand;
using RaycastHit = GameEngine.Raycast.RaycastHit;
using GO = GameEngine.GameObject;
using LineRenderer = GameEngine.LineRenderer;

namespace ElementPlacer {
    //Edit->Paste: the footprint of the copied elements (Operations.Prefab) follows the mouse on the ground; a click
    //places them there, pressing and dragging turns them towards the mouse first (by 15 degrees with the grid snapping).
    //The elements placed are then given to onPlaced (the editor selects them with the multiple selection)
    public class PrefabPlacer : TerrainAction {
        const float DragThreshold = 6; //pixels: under it a press and release is a click
        static readonly Color FootprintColor = new Color(1.0f, 0.85f, 0.1f);
        readonly CityBuilderMenuBar builder;
        readonly ElementManager manager;
        public System.Action<List<object>> onPlaced;

        Operations.Prefab prefab;
        static float yaw = 0; //kept for the next paste
        bool pressed = false;
        bool rotating = false;
        Vector3 pressPoint;
        Vector2 pressMouse;

        Node3D footprint;
        readonly List<LineRenderer> lines = new List<LineRenderer>();

        public PrefabPlacer(CityBuilderMenuBar builder) {
            this.builder = builder;
            manager = builder.helper.elementManager;
        }

        public bool IsActive() {
            return prefab != null && builder.terrainClick.modifier == this;
        }

        public void Start(Operations.Prefab prefab) {
            this.prefab = prefab;
            pressed = rotating = false;
            builder.gizmo.ClearTargets();
            builder.terrainClick.modifier = this;
        }

        public void Stop() {
            var active = IsActive();
            prefab = null;
            pressed = false;
            ShowFootprint(false);
            if (active) builder.SetSelectObjectMode();
        }

        //every frame: the footprint is hidden when another click mode replaced this one
        public void Update() {
            if (prefab == null || builder.terrainClick.modifier == this) return;
            prefab = null;
            pressed = false;
            ShowFootprint(false);
        }

        public override void Apply(List<RaycastHit?> hits) {
            if (prefab == null) return;
            var hit = hits.Count > 0 ? hits[0] : null;
            var mouse = Input.MousePosition(builder.GetViewport());
            if (Input.GetInputStart(KeyCommand.Select)) {
                pressed = hit.HasValue && !UIDetection.OnUI();
                rotating = false;
                if (pressed) {
                    pressPoint = hit.Value.point;
                    pressMouse = mouse;
                }
            } else if (pressed && Input.GetInputPressed(KeyCommand.Select)) {
                rotating |= mouse.DistanceTo(pressMouse) >= DragThreshold;
                if (rotating && hit.HasValue) {
                    var facing = hit.Value.point - pressPoint;
                    if (new Vector2(facing.X, facing.Z).LengthSquared() > 1e-4f) {
                        var heading = Mathf.RadToDeg(Mathf.Atan2(facing.X, facing.Z));
                        yaw = Snapping.Enabled ? Mathf.Round(heading / 15f) * 15f : heading;
                    }
                }
            } else if (pressed) {
                //released
                pressed = false;
                Place(pressPoint);
                return;
            }
            if (pressed) UpdateFootprint(pressPoint);
            else if (hit.HasValue) UpdateFootprint(hit.Value.point);
            else ShowFootprint(false);
        }

        void Place(Vector3 position) {
            var placed = Operations.Prefabs.Place(manager, prefab, position, yaw);
            prefab = null;
            ShowFootprint(false);
            builder.NotifyChange(true);
            if (builder.terrainClick.modifier == this) builder.SetSelectObjectMode();
            onPlaced?.Invoke(placed);
        }

        // The footprint: the bounds of the elements, an arrow to their front (+Z before the rotation) and their shapes

        void ShowFootprint(bool show) {
            if (footprint != null && GodotObject.IsInstanceValid(footprint)) GO.SetEnabled(footprint, show);
        }

        void UpdateFootprint(Vector3 position) {
            if (footprint == null || !GodotObject.IsInstanceValid(footprint)) {
                footprint = GO.Create("PrefabFootprint");
                GO.SetParent(footprint, builder.gizmo);
                lines.Clear();
            }
            GO.SetEnabled(footprint, true);
            var half = prefab.size * 0.5f;
            var arrow = Mathf.Max(half.Z, 4.0f);
            var head = arrow * 0.25f;
            var shapes = new List<List<Vector3>> {
                new List<Vector3> { new Vector3(-half.X, 0, -half.Z), new Vector3(half.X, 0, -half.Z), new Vector3(half.X, 0, half.Z), new Vector3(-half.X, 0, half.Z), new Vector3(-half.X, 0, -half.Z) },
                new List<Vector3> { Vector3.Zero, new Vector3(0, 0, arrow) },
                new List<Vector3> { new Vector3(-head, 0, arrow - head), new Vector3(0, 0, arrow), new Vector3(head, 0, arrow - head) }
            };
            shapes.AddRange(prefab.outlines);
            var rotation = Operations.GroupTransform.Yaw(yaw);
            var camera = builder.GetViewport().GetCamera3D();
            var distance = camera == null ? 100 : camera.GlobalPosition.DistanceTo(GameEngine.Vector3.DecodePosition(position));
            var width = Mathf.Clamp(distance * 0.003f, 0.1f, 5.0f);
            for (int i = 0; i < shapes.Count; i++) {
                if (i == lines.Count) {
                    var line = GO.CreateLineRenderer(footprint, "Line");
                    line.material = MaterialManager.GetDrawnThroughLineMaterial(FootprintColor);
                    line.heightOffset = 0.2f;
                    lines.Add(line);
                }
                var points = new Vector3[shapes[i].Count];
                for (int j = 0; j < points.Length; j++) points[j] = position + rotation * shapes[i][j];
                lines[i].startWidth = width;
                lines[i].endWidth = width;
                lines[i].SetPositions(points);
                lines[i].enabled = true;
            }
            for (int i = shapes.Count; i < lines.Count; i++) lines[i].enabled = false;
        }

        public override void ShowOnMap(List<RaycastHit?> hits) {
        }

        //the terrain only (with the terrain hidden: the zero height plane): the prefab goes on the ground
        public override List<int> GetLayerMasks() {
            return new List<int> { 1 << 3 };
        }

        public override int GroundHitIndex => 0;
    }
}
