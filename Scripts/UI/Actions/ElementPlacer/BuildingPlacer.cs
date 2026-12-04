using System.Collections;
using System.Collections.Generic;
using Godot;
using Input = GameEngine.Input;
using KeyCommand = GameEngine.Input.KeyCommand;
using GS = GameEngine.Scriptable;
using GO = GameEngine.GameObject;
using RaycastHit = GameEngine.Raycast.RaycastHit;

namespace ElementPlacer {
    public class BuildingPlacer : TerrainAction {
        public BuildingLine curBuilding = null;
        public int curRail = -1;
        ElementManager manager;

        public enum PlacementMode {
            None,
            Point,
            DividingPoint,
            AddAfterSelected, //points next to the selected one
            AddBeforeSelected
        }

        public PlacementMode placementMode = PlacementMode.Point;
        public readonly SelectedPointInsertion insertion = new SelectedPointInsertion();

        bool IsInsert => placementMode == PlacementMode.AddAfterSelected || placementMode == PlacementMode.AddBeforeSelected;

        public BuildingPlacer(ElementManager manager) {
            this.manager = manager;
        }

        public void SetBuildingLine(BuildingLine building) {
            insertion.Set(null);
            curBuilding = GO.IsNull(building) ? null : building;
        }

        void CreateBuilding() {
            curBuilding = Operations.BuildingLines.Create(manager);
        }

        public BuildingLine GetLine(bool createIfNull = true) {
            if (GO.IsNull(curBuilding) || curBuilding.IsDeleted()) curBuilding = null; //a deleted line stays valid until the end of the frame
            if (createIfNull && curBuilding == null) CreateBuilding();
            return curBuilding;
        }

        bool Guards(List<RaycastHit?> hits) {
            var points = IsInsert ? GetLine(false)?.GetPointsComponents() : null;
            insertion.Update(IsInsert, points);
            if (placementMode == PlacementMode.None) return false;
            if (!hits[0].HasValue && !hits[1].HasValue && !hits[2].HasValue) return false;
            //nothing selected to add the points next to (the click can select a point)
            if (IsInsert && !insertion.Handles(GetHit(hits), points)) return false;
            ShowOnMap(hits);
            if (!Input.GetInputStart(KeyCommand.Select)) return false;
            return true;
        }

        RaycastHit GetHit(List<RaycastHit?> hits) {
            return hits[0].HasValue ? hits[0].Value : hits[1].HasValue ? hits[1].Value : hits[2].Value;
        }

        public override void Apply(List<RaycastHit?> hits) {
            if (!Guards(hits)) return;
            manager.worldChanged = true;
            var hit = GetHit(hits);
            var pointOnly = !Input.GetInputPressed(KeyCommand.Modifier2);
            var line = GetLine();
            var firstPoint = line.GetPointCount() == 0;
            var dividing = placementMode == PlacementMode.DividingPoint;
            if (IsInsert) {
                insertion.Click(hit, line.GetPointsComponents(), placementMode == PlacementMode.AddAfterSelected,
                    (obj, position) => Operations.BuildingLines.InsertOnClickedSegment(line, obj, position, false),
                    (obj, position, index) => Operations.BuildingLines.AddPoint(line, obj, position, true, false, index));
            //a click on a segment of the line inserts a point in it, any other one adds a point at the end
            } else if (Operations.BuildingLines.InsertOnClickedSegment(line, (Node3D)hit.collider, hit.point, dividing) == null) {
                Operations.BuildingLines.AddPoint(line, (Node3D)hit.collider, hit.point, pointOnly, dividing);
            }
            //a raised point (on the ground hit), or a line started with the terrain hidden, would be put back on the ground
            if (PlacementHeight.TurnsOffProjection(firstPoint && line.GetPointCount() > 0, !hits[0].HasValue && !hits[1].HasValue) && line.IsProjectedToGround()) {
                History.UndoManager.Touch(line);
                line.instanceState.SetBool("projectToGround", false);
                manager.builder.RefreshActivePanelValues();
            }
        }

        public override void ShowOnMap(List<RaycastHit?> hits) {
            var hit = GetHit(hits);
            (Vector3 pos, float size, Color color) = Actions.Helpers.GetAnchorInfo((Node3D)hit.collider, hit.point);
            ActionHandlerManager.ShowHandle(pos, size, color);
        }

        public override List<int> GetLayerMasks() {
            return new List<int> { 1 << 10, 1 << 12, 1 << 3 };
        }

        public override int GroundHitIndex => 2;

        public override bool SupportsPlacementHeight => placementMode != PlacementMode.None;
    }
}
