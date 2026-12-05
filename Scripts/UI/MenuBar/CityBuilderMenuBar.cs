using System.Collections;
using System.Collections.Generic;
using System.IO;
using Godot;
using GameObject = Godot.Node3D;
using SM = StringManager;
using EditorPanels;
using System.Globalization;
using Input = GameEngine.Input;
using KeyCommand = GameEngine.Input.KeyCommand;
using GO = GameEngine.GameObject;
using GS = GameEngine.Scriptable;

public partial class CityBuilderMenuBar : Control {
    public CityGroundHelper helper;
    TerrainEditorPanel terrainEditorPanel = new TerrainEditorPanel();
    RoadEditorPanel roadEditorPanel = new RoadEditorPanel();
    IntersectionEditorPanel intersectionEditorPanel = new IntersectionEditorPanel();
    NewCityEditorPanel newCityEditorPanel = new NewCityEditorPanel();
    HeightmapEditorPanel heightmapEditorPanel = new HeightmapEditorPanel();
    PresetEditorPanel presetEditorPanel = new PresetEditorPanel();
    TerrainPatchEditorPanel terrainPatchEditorPanel = new TerrainPatchEditorPanel();
    EditorPanels.Buildings.LineEditorPanel buildingLineEditorPanel = new EditorPanels.Buildings.LineEditorPanel();
    EditorPanels.Buildings.PolygonalBuildingEditorPanel polygonalBuildingEditorPanel = new EditorPanels.Buildings.PolygonalBuildingEditorPanel();
    public EditorPanels.CustomElementEditorPanel customElementEditorPanel = new EditorPanels.CustomElementEditorPanel();
    WholeCityTerrainEditorPanel cityTerrainEditorPanel = new WholeCityTerrainEditorPanel();
    WholeCityBuildingsEditorPanel cityBuildingsEditorPanel = new WholeCityBuildingsEditorPanel();
    ObjectListEditorPanel objectListEditorPanel = new ObjectListEditorPanel();
    TextureListEditorPanel textureListEditorPanel = new TextureListEditorPanel();
    MeshListEditorPanel meshListEditorPanel = new MeshListEditorPanel();
    TransformPropertiesEditorPanel transformPropertiesEditorPanel = new TransformPropertiesEditorPanel();
    SettingsEditorPanel settingsEditorPanel = new SettingsEditorPanel();
    public CityPropertiesEditorPanel cityPropertiesEditorPanel = new CityPropertiesEditorPanel();
    public EditorPanels.Props.PropsEditorPanel propsEditorPanel = new EditorPanels.Props.PropsEditorPanel();
    BatchUpdateEditorPanel batchUpdateEditorPanel = new BatchUpdateEditorPanel();
    WholeCityRotationEditorPanel rotateCityPanel = new WholeCityRotationEditorPanel();
    CustomExporterEditorPanel customExporterPanel = new CustomExporterEditorPanel();
    ScriptInputEditorPanel scriptInputEditorPanel = new ScriptInputEditorPanel();
    internal ValidationEditorPanel validationEditorPanel = new ValidationEditorPanel();
    MultiSelectionEditorPanel multiSelectionEditorPanel = new MultiSelectionEditorPanel();

    ElementPlacer.RoadPlacer roadPlacer;
    ElementPlacer.TerrainPlacer terrainPlacer;
    ElementPlacer.BuildingPlacer buildingPlacer;
    ElementPlacer.PolygonalBuildingPlacer polygonalBuildingPlacer;
    public ElementPlacer.CustomElementPlacer customElementPlacer;
    public ElementPlacer.MeshPlacer meshPlacer;
    public ElementPlacer.ArrayPointPlacer arrayPointPlacer;
    public ElementPlacer.ReferencePicker referencePicker;
    public ElementPlacer.ElementPicker elementPicker;
    public ElementPlacer.OutlinePicker outlinePicker;
    public ElementPlacer.SidewalkPicker sidewalkPicker; //the click mode while an intersection is edited
    public ElementPlacer.MultiSelector multiSelector;
    public ElementPlacer.PrefabPlacer prefabPlacer;
    //the elements copied with Edit->Copy (kept until the next copy, for the cities of the same core)
    public Operations.Prefab clipboard;

    public TerrainClick terrainClick;
    public FileBrowserHelper fileBrowser;
    List<EditorPanel> panels;
    private bool quitEnabled = false;
    Alert alert;
    InputFieldPopup inputFieldPopup;
    public RuntimeGizmos.TransformGizmo gizmo;
    public readonly ListHighlight listHighlight = new ListHighlight();
    public static RuntimeGizmos.TransformGizmo staticGizmo;
    public static int panelsActive = 0;
    TerrainModifier.Null nullModifier;
    int selectedEntityMenuItemIndex = -1;
    int scriptsMenuIndex = -1;
    int viewMenuIndex = -1;
    int createMenuIndex = -1;
    int helpMenuIndex = -1;
    public EditorPanels.ContainerPlacementPanel containerPlacementPanel = new();
    List<ScriptCatalog.ScriptInfo> menuScripts = new List<ScriptCatalog.ScriptInfo>();

    Node3D selectedObject = null;
    bool noCity = false;
    Label snappingIndicator;

    //state of the editor panel hidden while the transform panel edits one of its control points
    TerrainAction controlPointOwnerModifier = null;
    RuntimeGizmos.TransformType controlPointOwnerTransformType;

    public void ManualStart() {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Engine.MaxFps = 60;
        GetTree().AutoAcceptQuit = false; //quitting is handled in _Notification
        ActionHandlerManager.manager = helper.elementManager;
        History.UndoManager.manager = helper.elementManager;
        GameEngine.Input.ReloadKeys();
        terrainClick = GS.FindRecursive<TerrainClick>(this);
        if (terrainClick == null) {
            terrainClick = new TerrainClick { Name = "TerrainClick", MouseFilter = Control.MouseFilterEnum.Ignore };
            AddChild(terrainClick);
        }
        terrainClick.helper = helper;

        if (fileBrowser == null) {
            fileBrowser = new FileBrowserHelper { Name = "FileBrowser" };
            AddChild(fileBrowser);
        }
        fileBrowser.builder = this;
        fileBrowser.enableMenuUI = EnableUI;

        if (gizmo == null) {
            //TransformGizmo component on the main camera, configured in the scene
            gizmo = new RuntimeGizmos.TransformGizmo { Name = "TransformGizmo" };
            GetViewport().GetCamera3D().AddChild(gizmo);
        }
        gizmo.onAnyChange += NotifyChange;
        gizmo.onAnyChange += transformPropertiesEditorPanel.Refresh;
        gizmo.onAnyChange += customElementEditorPanel.RefreshTransform;
        gizmo.onTransformFinished += SnapTransformedObjects;
        gizmo.onTransformStarted += helper.elementManager.BeginInteractiveRoadEdit;
        gizmo.onTransformFinished += _ => helper.elementManager.EndInteractiveRoadEdit();
        staticGizmo = gizmo;
        nullModifier = new TerrainModifier.Null(helper, hit => {
            if (HasActivePanels()) return; //otherwise clicks on the transform gizmo reselect the object behind it
            var hitNode = hit.collider as Node3D;
            if (hitNode != null && !SelectCityPropertiesObject(hitNode)) SelectObject(hitNode, true, hit.shape);
        });
        helper.elementManager.builder = this;

        roadPlacer = new ElementPlacer.RoadPlacer(helper.elementManager);
        terrainPlacer = new ElementPlacer.TerrainPlacer(helper.elementManager);
        buildingPlacer = new ElementPlacer.BuildingPlacer(helper.elementManager);
        polygonalBuildingPlacer = new ElementPlacer.PolygonalBuildingPlacer(helper.elementManager);
        customElementPlacer = new ElementPlacer.CustomElementPlacer(helper.elementManager);
        meshPlacer = new ElementPlacer.MeshPlacer(helper.elementManager);
        arrayPointPlacer = new ElementPlacer.ArrayPointPlacer(this);
        referencePicker = new ElementPlacer.ReferencePicker(this);
        elementPicker = new ElementPlacer.ElementPicker(this);
        outlinePicker = new ElementPlacer.OutlinePicker(this);
        sidewalkPicker = new ElementPlacer.SidewalkPicker(() => intersectionEditorPanel.intersection, intersectionEditorPanel.PickSidewalk);
        multiSelector = new ElementPlacer.MultiSelector(this);
        prefabPlacer = new ElementPlacer.PrefabPlacer(this) { onPlaced = SelectPasted };

        /*fileBrowser = gameObject.AddComponent<FileBrowserHelper>();
        fileBrowser.builder = this;
        fileBrowser.enableMenuUI = EnableUI;*/ //TODO: file browser

        //Menu bar
        var menuBar = GetMenuBar();
        menuBar.Initialize();
        BuildSnappingIndicator();

        //File
        var entries = new List<string> {
            SM.Get("NEW_CITY"),
            SM.Get("LOAD_CITY"),
            SM.Get("RELOAD_CITY"),
            SM.Get("SAVE_CITY"),
            SM.Get("EXPORT_CITY"),
            SM.Get("VALIDATE_CITY"),
            SM.Get("CLOSE_CITY"),
            SM.Get("EXIT")
        };
        var actions = new List<System.Action> {
            NewCity,
            LoadCity,
            ReloadCity,
            SaveCity,
            ExportCity,
            ValidateCity,
            CloseCity,
            Quit
        };
        menuBar.AddElement(SM.Get("FILE"), entries, Recorded(entries, actions), GameEngine.Color.black);

        //Edit
        entries = new List<string> {
            SM.Get("CITY_PROPERTIES"),
            SM.Get("TOGGLE_TERRAIN_EDIT_MENU"),
            SM.Get("LOAD_HEIGHTMAP"),
            SM.Get("MANAGE_PRESETS"),
            SM.Get("VIEW_OBJ_LST"),
            SM.Get("BATCH_UPDATE"),
            SM.Get("ROTATE_CITY"),
            SM.Get("SELECT_MULTIPLE")
        };
        actions = new List<System.Action> {
            ToggleCityProperties,
            ToggleTerrainEdit,
            LoadHeightmap,
            OpenPresetList,
            OpenObjectList,
            OpenBatchUpdate,
            RotateCity,
            OpenMultiSelection
        };
        actions = Recorded(entries, actions);
        //undo and redo must not run inside a transaction; a copy changes nothing, a paste starts a placement
        entries.InsertRange(0, new List<string> { SM.Get("UNDO"), SM.Get("REDO"), MenuBar.Divider, SM.Get("COPY"), SM.Get("PASTE"), MenuBar.Divider });
        actions.InsertRange(0, new List<System.Action> { Undo, Redo, null, CopySelection, RecordedAction(SM.Get("PASTE"), Paste), null });
        const int copyEntry = 3, pasteEntry = 4;
        //starts a pick over the open editor (the copy is the undo step), and an editing setting
        entries.AddRange(new List<string> { SM.Get("COPY_PROPERTIES_FROM"), MenuBar.Divider, SM.Get("SNAP_TO_GRID") });
        actions.AddRange(new List<System.Action> { StartPropertyCopy, null, ToggleSnapping });
        var snapEntry = entries.Count - 1;
        menuBar.AddElement(SM.Get("EDIT"), entries, actions, GameEngine.Color.black);
        var editMenuIndex = menuBar.GetElementCount() - 1;
        menuBar.SetEntryChecked(editMenuIndex, snapEntry, Snapping.Enabled);
        menuBar.SetOnOpen(editMenuIndex, () => {
            menuBar.EnableEntry(editMenuIndex, 0, !noCity && History.UndoManager.CanUndo);
            menuBar.EnableEntry(editMenuIndex, 1, !noCity && History.UndoManager.CanRedo);
            menuBar.EnableEntry(editMenuIndex, copyEntry, !noCity && GetCopyTargets().Count > 0);
            menuBar.EnableEntry(editMenuIndex, pasteEntry, !noCity && clipboard != null);
            menuBar.SetEntryChecked(editMenuIndex, snapEntry, Snapping.Enabled);
        });

        //View (the entries are listed when it opens: the toggles of the core follow the program ones)
        menuBar.AddElement(SM.Get("VIEW"), new List<string>(), new List<System.Action>(), GameEngine.Color.black);
        viewMenuIndex = menuBar.GetElementCount() - 1;
        ReloadViewMenu();
        menuBar.SetOnOpen(viewMenuIndex, ReloadViewMenu);

        //Create (core entries are resolved only after a city has been loaded)
        menuBar.AddElement(SM.Get("CREATE"), new List<string>(), new List<System.Action>(), GameEngine.Color.black);
        createMenuIndex = menuBar.GetElementCount() - 1;
        menuBar.SetOnOpen(createMenuIndex, ReloadCreateMenu);

        //Scripts (the entries are listed when it opens, the runs are undo steps of their own)
        menuBar.AddElement(SM.Get("SCRIPTS"), new List<string>(), new List<System.Action>(), GameEngine.Color.black);
        scriptsMenuIndex = menuBar.GetElementCount() - 1;
        menuBar.SetOnOpen(scriptsMenuIndex, ReloadScriptsMenu);

        //Settings
        entries = new List<string> {
            SM.Get("SETTINGS"),
        };
        actions = new List<System.Action> {
            ToggleSettings
        };
        menuBar.AddElement(SM.Get("SETTINGS_MENU"), entries, actions, GameEngine.Color.black);

        //Help (the guides are listed when it opens, a core can be installed at any time)
        menuBar.AddElement(SM.Get("HELP"), new List<string>(), new List<System.Action>(), GameEngine.Color.black);
        helpMenuIndex = menuBar.GetElementCount() - 1;
        menuBar.SetOnOpen(helpMenuIndex, ReloadHelpMenu);

        //Currently selected instances
        entries = new List<string> { };
        actions = new List<System.Action> { };
        menuBar.AddElement(SM.Get("CONTAINERS_SELECTED_PLUR").Replace("$NUMBER", "9"), entries, actions, GameEngine.Color.blue);
        selectedEntityMenuItemIndex = menuBar.GetElementCount() - 1;
        menuBar.ShowElement(selectedEntityMenuItemIndex, false);
        //listed again when it opens: a container selected for the first time gets its identity at the next update
        menuBar.SetOnOpen(selectedEntityMenuItemIndex, SyncSelectedEntityMenuItemVisibility);

        panels = new List<EditorPanel> {
            containerPlacementPanel,
            terrainEditorPanel,
            roadEditorPanel,
            intersectionEditorPanel,
            newCityEditorPanel,
            heightmapEditorPanel,
            presetEditorPanel,
            terrainPatchEditorPanel,
            cityTerrainEditorPanel,
            cityBuildingsEditorPanel,
            objectListEditorPanel,
            textureListEditorPanel,
            meshListEditorPanel,
            transformPropertiesEditorPanel,
            buildingLineEditorPanel,
            polygonalBuildingEditorPanel,
            settingsEditorPanel,
            propsEditorPanel,
            batchUpdateEditorPanel,
            rotateCityPanel,
            customExporterPanel,
            cityPropertiesEditorPanel,
            scriptInputEditorPanel,
            validationEditorPanel,
            customElementEditorPanel,
            multiSelectionEditorPanel
        };

        menuBar.SetAsLastSibling();

        Reload();
        SetSelectObjectMode();
        Api.ApiHost.Create(this);
        Cli.CliRunner.Start(this); //only when started with a command on the command line
        if (!Cli.CommandLine.IsCliSession) Mcp.McpHttp.ApplySettings(); //if enabled in the settings
    }

    //the menu actions can change the city (e.g. closing an editor deletes the element left incomplete), so they are undo steps
    static List<System.Action> Recorded(List<string> labels, List<System.Action> actions) {
        var res = new List<System.Action>();
        for (int i = 0; i < actions.Count; i++) {
            res.Add(actions[i] == null ? null : RecordedAction(labels[i], actions[i]));
        }
        return res;
    }

    static System.Action RecordedAction(string label, System.Action action) {
        return () => History.UndoManager.Record(label, action);
    }

    void PrepareForUndo() {
        DeselectAndCloseCurrentPanel();
        gizmo.ClearTargets();
        Operations.PropertyContainers.DeselectAllButContainers();
    }

    void AfterUndo(OpenEditorState editorState) {
        helper.elementManager.ShowAnchors(false);
        helper.elementManager.ShowIntersections(false);
        NotifyVisibilityChange();
        SetSelectObjectMode();
        RestoreEditorState(editorState);
    }

    public void PerformUndo() {
        Undo();
    }

    public void PerformRedo() {
        Redo();
    }

    //before a change made by a script: the editors are closed like before an undo (closing them can change the city,
    //e.g. deleting an element left incomplete: that is a separate undo step)
    public void BeginExternalChange() {
        if (!HasActivePanels() && gizmo.mainTargetRoot == null) return;
        History.UndoManager.Record(SM.Get("CLOSE"), PrepareForUndo);
    }

    //after a change made by a script: the elements are shown as when nothing is selected
    public void EndExternalChange() {
        helper.elementManager.ShowAnchors(false);
        helper.elementManager.ShowIntersections(false);
        NotifyVisibilityChange();
        SetSelectObjectMode();
    }

    void Undo() {
        if (noCity || History.UndoManager.IsBusy || History.UndoManager.IsGroupOpen) return; //a script transaction is open
        var editorState = CaptureEditorState();
        //closing the editor can delete the element it left incomplete: that is recorded into the last step
        //(and if it was the whole last step, closing the editor is the undo)
        var consumed = History.UndoManager.AmendLast(PrepareForUndo);
        if (!consumed) History.UndoManager.Undo();
        while (History.UndoManager.LastAppliedLeftIncompleteElements() && History.UndoManager.CanUndo) History.UndoManager.Undo();
        AfterUndo(editorState);
    }

    void Redo() {
        if (noCity || History.UndoManager.IsBusy || History.UndoManager.IsGroupOpen) return; //a script transaction is open
        var editorState = CaptureEditorState();
        //any change made by closing the editor is a new step, which discards the steps to redo
        History.UndoManager.Record(SM.Get("CLOSE"), PrepareForUndo);
        History.UndoManager.Redo();
        while (History.UndoManager.LastAppliedLeftIncompleteElements() && History.UndoManager.CanRedo) History.UndoManager.Redo();
        AfterUndo(editorState);
    }

    // Reopening the editors closed by undo/redo

    //the editor panels open, from the main one to the one shown, and how to reopen each of them
    OpenEditorState CaptureEditorState() {
        try {
            var shown = FindShownPanel();
            if (shown == null) return null;
            var chain = new List<EditorPanel> { shown };
            var cur = shown;
            while (true) {
                //the child panels created by their parent always have it, the parent of the others (transform panel,
                //props container, border mesh...) is set when they are opened from it, and only counts while it's open
                var parent = cur.parentPanel;
                if (parent == null || chain.Contains(parent) || !(parent.childPanels.Contains(cur) || parent.IsOpen())) break;
                chain.Insert(0, parent);
                cur = parent;
            }
            var state = new OpenEditorState();
            for (int i = 0; i < chain.Count; i++) {
                var panel = chain[i];
                System.Func<EditorPanel, EditorPanel> reopen;
                if (i == 0) reopen = CaptureRootReopen(panel);
                else if (panel == transformPropertiesEditorPanel) reopen = CaptureTransformChildReopen();
                else reopen = panel.CaptureReopen();
                if (reopen == null) break;
                state.steps.Add((reopen, panel.GetShownPage()));
            }
            if (state.steps.Count == 0) return null;
            var selected = gizmo.mainTargetRoot;
            if (chain.Count == 1 && IsElementEditor(shown) && selected != null && GodotObject.IsInstanceValid(selected) && GS.Cast<Handle>(selected) != null) {
                state.selectedPoint = CapturePointLocator(selected);
                state.transformType = gizmo.transformType;
            }
            return state;
        } catch (System.Exception e) {
            GameEngine.LogError("Undo: could not record the open editor: " + e);
            return null;
        }
    }

    void RestoreEditorState(OpenEditorState state) {
        if (state == null) return;
        History.UndoManager.Suppress(true); //reopening the editors is not a change
        try {
            //the parametric objects and the buildings of the restored elements are regenerated by the update
            try {
                helper.elementManager.ProcessUpdate();
            } catch (System.Exception e) {
                GameEngine.LogError("Undo: error when updating the city: " + e);
            }
            EditorPanel parent = null;
            var restored = 0;
            foreach (var (reopen, page) in state.steps) {
                var panel = reopen(parent);
                if (panel == null || !panel.IsOpen()) break;
                panel.ShowPage(page);
                parent = panel;
                restored++;
            }
            if (restored == state.steps.Count && state.selectedPoint != null) {
                var point = state.selectedPoint();
                if (point != null) {
                    gizmo.ClearTargets();
                    gizmo.AddTarget(point);
                    gizmo.transformType = state.transformType;
                }
            }
        } catch (System.Exception e) {
            GameEngine.LogError("Undo: could not reopen the editor: " + e);
            DeselectAndCloseCurrentPanel();
        } finally {
            History.UndoManager.Suppress(false);
        }
    }

    EditorPanel FindShownPanel() {
        foreach (var panel in panels) {
            var shown = FindShownPanel(panel);
            if (shown != null) return shown;
        }
        //picking a mesh for a field of a panel, hidden meanwhile
        return meshListEditorPanel.IsSelector() ? meshListEditorPanel.GetOpener() : null;
    }

    EditorPanel FindShownPanel(EditorPanel panel) {
        //the texture and mesh selectors are not reopened (their actions belong to the field they were opened from)
        if (panel == textureListEditorPanel || (panel == meshListEditorPanel && meshListEditorPanel.IsSelector())) return null;
        foreach (var childPanel in panel.childPanels) {
            var shown = FindShownPanel(childPanel);
            if (shown != null) return shown;
        }
        return panel.ActiveSelf() ? panel : null;
    }

    bool IsElementEditor(EditorPanel panel) {
        return panel == roadEditorPanel || panel == intersectionEditorPanel || panel == terrainPatchEditorPanel || panel == buildingLineEditorPanel
            || panel == polygonalBuildingEditorPanel || panel == customElementEditorPanel;
    }

    System.Func<EditorPanel, EditorPanel> CaptureRootReopen(EditorPanel root) {
        //while the transform panel edits a control point, the click modifier of the editor of its element is put aside
        var modifier = transformPropertiesEditorPanel.ActiveSelf() && root != transformPropertiesEditorPanel ? controlPointOwnerModifier : terrainClick.modifier;
        var editingPresets = modifier is TerrainModifier.Null;
        if (root == roadEditorPanel) {
            if (editingPresets) return _ => { EditRoadPresets(); return roadEditorPanel; };
            var mode = (int)roadPlacer.placementMode;
            return CaptureElementReopen((modifier as ElementPlacer.RoadPlacer)?.GetRoad(false), roadEditorPanel, () => roadEditorPanel.SetPointPlacementMode(mode));
        }
        if (root == intersectionEditorPanel) {
            if (editingPresets) return _ => { EditIntersectionPresets(); return intersectionEditorPanel; };
            return CaptureElementReopen(intersectionEditorPanel.intersection, intersectionEditorPanel, null);
        }
        if (root == terrainPatchEditorPanel) {
            var mode = (int)terrainPlacer.placementMode;
            return CaptureElementReopen((modifier as ElementPlacer.TerrainPlacer)?.GetPatch(false), terrainPatchEditorPanel, () => terrainPatchEditorPanel.SetPointPlacementMode(mode));
        }
        if (root == buildingLineEditorPanel) {
            if (editingPresets) return _ => { EditBuildingLinePresets(); return buildingLineEditorPanel; };
            var mode = (int)buildingPlacer.placementMode;
            return CaptureElementReopen((modifier as ElementPlacer.BuildingPlacer)?.GetLine(false), buildingLineEditorPanel, () => buildingLineEditorPanel.SetPointPlacementMode(mode));
        }
        if (root == polygonalBuildingEditorPanel) {
            if (editingPresets) return _ => { EditPolygonalBuildingPresets(); return polygonalBuildingEditorPanel; };
            var mode = (int)polygonalBuildingPlacer.placementMode;
            return CaptureElementReopen((modifier as ElementPlacer.PolygonalBuildingPlacer)?.GetBuilding(false), polygonalBuildingEditorPanel, () => polygonalBuildingEditorPanel.SetPointPlacementMode(mode));
        }
        if (root == customElementEditorPanel) {
            var element = (modifier as ElementPlacer.CustomElementPlacer)?.GetElement();
            if (element == null) {
                var type = customElementEditorPanel.creationType;
                var group = customElementEditorPanel.creationGroup;
                var draft = customElementEditorPanel.CaptureCreationState();
                return _ => {
                    if (editingPresets) EditCustomElementPresets(type);
                    else StartCustomElementCreation(type, group);
                    customElementEditorPanel.RestoreCreationState(draft);
                    return customElementEditorPanel;
                };
            }
            var mode = customElementEditorPanel.GetPointPlacementMode();
            return CaptureElementReopen(element, customElementEditorPanel, () => customElementEditorPanel.SetPointPlacementMode(mode));
        }
        if (root == transformPropertiesEditorPanel) {
            var mesh = CaptureMeshLocator(transformPropertiesEditorPanel.instance);
            if (mesh == null) return null;
            return _ => {
                var node = mesh();
                if (node == null) return null;
                SelectObject(node);
                return transformPropertiesEditorPanel;
            };
        }
        if (root == terrainEditorPanel) {
            return _ => {
                DisableAllPanels(terrainEditorPanel);
                terrainEditorPanel.SetActive(true);
                helper.elementManager.ShowIntersections(false);
                terrainEditorPanel.ReloadTerrainModifier();
                return terrainEditorPanel;
            };
        }
        var standalonePanels = new List<EditorPanel> {
            cityPropertiesEditorPanel, newCityEditorPanel, heightmapEditorPanel, presetEditorPanel, cityTerrainEditorPanel,
            cityBuildingsEditorPanel, objectListEditorPanel, meshListEditorPanel, settingsEditorPanel,
            batchUpdateEditorPanel, rotateCityPanel, customExporterPanel, scriptInputEditorPanel, multiSelectionEditorPanel
        };
        if (standalonePanels.Contains(root)) {
            return _ => {
                ShowPanel(root);
                return root;
            };
        }
        return null;
    }

    //the editor of a city element, reopened by selecting the element again
    System.Func<EditorPanel, EditorPanel> CaptureElementReopen(object element, EditorPanel panel, System.Action restoreMode) {
        var id = History.ElementRegistry.GetId(element);
        if (id < 0) return null;
        return _ => {
            var current = History.UndoManager.GetAliveElement(id);
            //opening the editor of an element left incomplete would delete it
            if (current == null || History.UndoManager.IsIncomplete(current)) return null;
            var node = current is Intersection intersection ? intersection.geo : current as Node3D;
            if (node == null) return null;
            SelectObject(node, true, null);
            restoreMode?.Invoke();
            return panel;
        };
    }

    //the transform panel opened from another panel: on a control point of the element it edits, or on a parametric object
    System.Func<EditorPanel, EditorPanel> CaptureTransformChildReopen() {
        var instance = transformPropertiesEditorPanel.instance;
        if (instance == null || !GodotObject.IsInstanceValid(instance)) return null;
        if (GS.Cast<Handle>(instance) != null) {
            var point = CapturePointLocator(instance);
            if (point == null) return null;
            var ownerTransformType = controlPointOwnerTransformType;
            return parent => {
                var node = point();
                if (node == null) return null;
                gizmo.ClearTargets();
                gizmo.AddTarget(node);
                gizmo.transformType = ownerTransformType;
                EditCurSelectedObjectTransform();
                return transformPropertiesEditorPanel;
            };
        }
        var mesh = CaptureMeshLocator(instance);
        if (mesh == null) return null;
        var closeOnDelete = transformPropertiesEditorPanel.closeOnDelete;
        return parent => {
            var node = mesh();
            if (node == null) return null;
            //as when opened from the parent panel (EditorPanel.EditObjectInstanceParameter)
            SetTransformPanelParent(parent);
            parent.Hide(true);
            SelectObject(node);
            if (!parent.IsOpen()) parent.Hide(true);
            transformPropertiesEditorPanel.closeOnDelete = closeOnDelete;
            return transformPropertiesEditorPanel;
        };
    }

    //a mesh instance, or a parametric object found again by its path from the element generating it
    System.Func<Node3D> CaptureMeshLocator(Node3D node) {
        var mesh = node != null && GodotObject.IsInstanceValid(node) ? GS.Cast<MeshInstance>(node) : null;
        if (mesh == null) return null;
        if (mesh.objectParameter != null) return CaptureParametricLocator(mesh);
        var id = History.ElementRegistry.GetId(mesh);
        if (id < 0) return null;
        return () => History.UndoManager.GetAliveElement(id) as MeshInstance;
    }

    System.Func<Node3D> CaptureParametricLocator(MeshInstance mesh) {
        //the mesh is in a node kept by its container (a road, the city properties, or an array element of one of them)
        var holder = mesh.GetParent() as Node3D;
        var container = holder?.GetParent() as IParametricObjectContainer;
        var key = container?.FindObjectKey(holder);
        if (key == null) return null;
        var parentParams = new List<string>(); //from the innermost array element, as in GetParametricObject
        while (container is ArrayObject arrayObject) {
            var parentContainer = arrayObject.GetParent() as IParametricObjectContainer;
            var index = parentContainer?.IndexOfArrayObject(arrayObject) ?? -1;
            if (index < 0) return null;
            parentParams.Add(arrayObject.paramInParent + "." + index);
            container = parentContainer;
        }
        var id = History.ElementRegistry.GetId(container);
        if (id < 0) return null;
        return () => {
            var owner = History.UndoManager.GetAliveElement(id) as IParametricObjectContainer;
            return owner?.FindParametricObject(key, new List<string>(parentParams));
        };
    }

    //a control point (of a road, an intersection or a terrain point), found again by its element and index
    System.Func<Node3D> CapturePointLocator(Node3D node) {
        var owner = History.UndoManager.ResolveOwner(node);
        var id = History.ElementRegistry.GetId(owner);
        if (id < 0) return null;
        if (owner is TerrainPoint) {
            return () => (History.UndoManager.GetAliveElement(id) as TerrainPoint)?.GetObject();
        }
        if (owner is Intersection intersection && intersection.point == node) {
            return () => (History.UndoManager.GetAliveElement(id) as Intersection)?.point;
        }
        if (owner is Road road) {
            var index = road.points.IndexOf(node as StaticBody3D);
            if (index < 0) return null;
            return () => {
                var current = History.UndoManager.GetAliveElement(id) as Road;
                return current != null && index < current.points.Count ? current.points[index] : null;
            };
        }
        if (owner is CustomElement element && element.GetMoveHandle() == node) {
            return () => (History.UndoManager.GetAliveElement(id) as CustomElement)?.GetMoveHandle();
        }
        if (owner is CustomElement pointOwner) {
            var point = GS.FindRecursive<TerrainPoint>(node);
            var path = CustomElements.PointTree.PathOf(pointOwner.points, point);
            if (path != null) return () => (CustomElements.PointTree.Find((History.UndoManager.GetAliveElement(id) as CustomElement)?.points, path) as CustomElements.PointLeaf)?.point?.GetObject();
        }
        return null;
    }

    MenuBar GetMenuBar() {
        return GS.FindRecursive<MenuBar>(this);
    }

    CameraController GetCameraController() {
        var cam = GameEngine.Camera.Get(this);
        return GS.Cast<CameraController>(cam);
    }

    void EnableUI(bool enabled) {
        terrainClick.uiEnabled = enabled;
        var cam = GetCameraController();
        if (cam != null) cam.controlsEnabled = enabled;
        var menuBar = GetMenuBar();
        for (int i = 1; i < menuBar.GetElementCount() - 3; i++) {
            menuBar.EnableElement(i, enabled);
        }
    }

    //while a script runs the editor is locked: no clicks on the city, no menus (except Help), no shortcuts
    public void SetScriptRunning(bool running) {
        terrainClick.uiEnabled = !running;
        var menuBar = GetMenuBar();
        var count = menuBar.GetElementCount();
        menuBar.EnableElement(0, !running);
        for (int i = 1; i < count - 3; i++) menuBar.EnableElement(i, !running && !noCity);
        menuBar.EnableElement(count - 3, !running);
    }

    // View

    void ReloadViewMenu() {
        var entries = new List<string> {
            SM.Get("VIEW_GROUND_OVERLAY"),
            SM.Get("CHANGE_OVERLAY_TRANSPARENCY"),
            SM.Get("SHOW_ALL_TRAFFIC_LANES"),
            SM.Get("VIEW_GROUND_ONLY"),
            SM.Get("HIDE_TERRAIN_GRID"),
            SM.Get("VIEW_WIREFRAME"),
            SM.Get("RESET_WINDOW")
        };
        var actions = Recorded(entries, new List<System.Action> {
            SwitchGrid,
            ChangeOverlayTransparency,
            ShowAllTrafficLanes,
            ToggleGroundOnly,
            HideTerrainGrid,
            ToggleWireframe,
            ResetWindow
        });
        //camera moves are not undo steps
        entries.Add(SM.Get("ZOOM_TO_SELECTION"));
        actions.Add(ZoomToSelection);
        //the visibility toggles of the core (not undo steps: they're view settings)
        var toggles = noCity ? new List<Rendering.ViewToggles.Toggle>() : Rendering.ViewToggles.List();
        if (toggles.Count > 0) {
            entries.Add(MenuBar.Divider);
            actions.Add(null);
        }
        //the toggles with a submenu (a string key) are grouped in the submenu of that name
        var submenus = new Dictionary<int, MenuSubmenu>();
        var submenuIndices = new Dictionary<string, int>();
        var topLevelToggles = new Dictionary<int, string>(); //entry -> name, of the toggles outside the submenus
        foreach (var toggle in toggles) {
            var name = toggle.name;
            var label = SM.Get(toggle.label ?? name);
            System.Action action = () => helper.elementManager.SetViewToggle(name, !Rendering.ViewToggles.IsOn(name));
            if (string.IsNullOrEmpty(toggle.submenu)) {
                entries.Add(label);
                actions.Add(action);
                topLevelToggles[entries.Count - 1] = name;
                continue;
            }
            if (!submenuIndices.TryGetValue(toggle.submenu, out var index)) {
                entries.Add(SM.Get(toggle.submenu));
                actions.Add(null);
                index = entries.Count - 1;
                submenuIndices[toggle.submenu] = index;
                submenus[index] = new MenuSubmenu();
            }
            submenus[index].AddCheck(label, action, Rendering.ViewToggles.IsOn(name));
        }
        var menuBar = GetMenuBar();
        menuBar.SetEntries(viewMenuIndex, entries, actions, submenus);
        var cam = GetCameraController();
        menuBar.SetEntryChecked(viewMenuIndex, entries.IndexOf(SM.Get("VIEW_GROUND_OVERLAY")), !noCity && helper != null && helper.OverlayActive);
        menuBar.SetEntryChecked(viewMenuIndex, entries.IndexOf(SM.Get("VIEW_GROUND_ONLY")), cam != null && cam.GroundOnly);
        menuBar.SetEntryChecked(viewMenuIndex, entries.IndexOf(SM.Get("HIDE_TERRAIN_GRID")), CityGroundHelper.TerrainHidden);
        menuBar.SetEntryChecked(viewMenuIndex, entries.IndexOf(SM.Get("VIEW_WIREFRAME")), cam != null && cam.Wireframe);
        foreach (var pair in topLevelToggles) menuBar.SetEntryChecked(viewMenuIndex, pair.Key, Rendering.ViewToggles.IsOn(pair.Value));
    }

    public void ReloadCreateMenu() {
        var entries = new List<string> { SM.Get("CREATE_ROAD"), SM.Get("CREATE_TERRAIN_PATCH") };
        var actions = new List<System.Action> { CreateRoad, CreateTerrain };
        var groups = new HashSet<string>();
        //the entries of the types with a createMenu submenu (a string key) are grouped in the submenu of that name
        var submenus = new Dictionary<int, MenuSubmenu>();
        var submenuIndices = new Dictionary<string, int>();
        var colors = new Dictionary<int, Color>();
        //historyLabel: the name of the undo step if it is not the text of the entry (the text is short under a submenu)
        void AddEntry(string label, System.Action action, string submenuKey, string historyLabel = null, bool owned = false) {
            if (string.IsNullOrEmpty(submenuKey)) {
                entries.Add(label);
                actions.Add(action);
                if (owned) colors[entries.Count - 1] = GameEngine.Color.blue;
                return;
            }
            if (!submenuIndices.TryGetValue(submenuKey, out var index)) {
                entries.Add(SM.Get(submenuKey));
                actions.Add(null);
                index = entries.Count - 1;
                submenuIndices[submenuKey] = index;
                submenus[index] = new MenuSubmenu();
            }
            submenus[index].Add(label, action, historyLabel);
            if (owned) {
                colors[index] = GameEngine.Color.blue;
                submenus[index].colors[submenus[index].entries.Count - 1] = GameEngine.Color.blue;
            }
        }
        //the building lines and the polygonal buildings (if a building type of the core has them)
        AddEntry(SM.Get("CREATE_BUILDING_LINE"), CreateBuildingLine, "CREATE_BUILDINGS_SUBMENU");
        if (!noCity && PathHelper.CoreAvailable() && Operations.PolygonalBuildings.IsAvailable()) {
            AddEntry(SM.Get("CREATE_POLYGONAL_BUILDING"), CreatePolygonalBuilding, "CREATE_BUILDINGS_SUBMENU");
        }
        if (!noCity && PathHelper.CoreAvailable()) {
            //the mesh instance types: their entries (or groups) open the mesh list to place a mesh as one of them
            var meshGroups = new HashSet<string>();
            foreach (var pair in CityElements.Types.Parsers.TypeParser.GetMeshInstanceTypes()) {
                var settings = pair.Value.typeData.settings;
                if (!settings.creatable) continue;
                var type = pair.Key;
                var group = settings.createMenu?.group ?? "CREATE_CUSTOM_ELEMENT";
                var owner = Operations.PropertyContainers.Capture(settings.propertyContainerCategory, type);
                if (settings.requiresPropertyContainer && owner == "") continue;
                if (settings.createMenu?.direct == true) {
                    AddEntry(SM.GetOrKey(settings.createMenu.label ?? pair.Value.Label()), () => CreateMeshInstance(type, null), settings.createMenu.submenu, SM.GetOrKey(pair.Value.Label()), owner != "");
                } else if (meshGroups.Add(group)) {
                    AddEntry(SM.Get(group), () => CreateMeshInstance(null, group), settings.createMenu?.submenu);
                }
            }
            foreach (var pair in CityElements.Types.Parsers.TypeParser.GetCustomElementTypes()) {
                var settings = pair.Value.typeData.settings;
                if (!settings.creatable) continue;
                var type = pair.Key;
                var group = settings.createMenu?.group ?? "CREATE_CUSTOM_ELEMENT";
                var owner = Operations.PropertyContainers.Capture(settings.propertyContainerCategory, type);
                if (settings.requiresPropertyContainer && owner == "") continue;
                if (settings.createMenu?.direct == true) {
                    var typeLabel = Operations.CustomElements.GetTypeLabel(type);
                    AddEntry(settings.createMenu.label != null ? SM.Get(settings.createMenu.label) : typeLabel, () => StartCustomElementCreation(type), settings.createMenu.submenu, typeLabel, owner != "");
                } else if (groups.Add(group)) {
                    AddEntry(SM.Get(group), () => StartCustomElementCreation(null, group), settings.createMenu?.submenu);
                }
            }
            foreach (var category in ArrayObject.activeElements.Keys) {
                var active = Operations.PropertyContainers.Active(category);
                if (active == null) continue;
                foreach (var command in active.settings.commands ?? System.Array.Empty<CityElements.Types.PropertyContainerCommand>()) {
                    var targetId = Operations.PropertyContainers.EnsureId(active.state);
                    AddEntry(SM.Get(command.label), () => {
                        if (!Operations.PropertyContainers.IsCurrent(targetId)) return;
                        containerPlacementPanel.containerId = targetId;
                        containerPlacementPanel.command = command;
                        ShowPanel(containerPlacementPanel);
                    }, null, null, true);
                }
            }
        }
        entries.AddRange(new[] { MenuBar.Divider, SM.Get("CREATE_WHOLE_CITY_TERRAIN"), SM.Get("CREATE_WHOLE_CITY_BUILDINGS") });
        actions.AddRange(new System.Action[] { null, CreateCityTerrain, CreateCityBuildings });
        var recordedSubmenus = new Dictionary<int, MenuSubmenu>();
        foreach (var pair in submenus) recordedSubmenus[pair.Key] = pair.Value.Wrapped(RecordedAction);
        GetMenuBar().SetEntries(createMenuIndex, entries, Recorded(entries, actions), recordedSubmenus, colors);
    }

    // Scripts

    void ReloadScriptsMenu() {
        menuScripts = ScriptCatalog.List();
        var entries = new List<string>();
        var actions = new List<System.Action>();
        var lastSource = menuScripts.Count > 0 ? menuScripts[0].source : null;
        foreach (var script in menuScripts) {
            if (script.source != lastSource) {
                entries.Add(MenuBar.Divider);
                actions.Add(null);
                lastSource = script.source;
            }
            var s = script;
            entries.Add(script.label + (script.HasInputs ? "..." : ""));
            actions.Add(() => StartScript(s));
        }
        if (entries.Count > 0) {
            entries.Add(MenuBar.Divider);
            actions.Add(null);
        }
        entries.Add(SM.Get("SCRIPTS_OPEN_FOLDER"));
        actions.Add(OpenScriptsFolder);
        GetMenuBar().SetEntries(scriptsMenuIndex, entries, actions);
    }

    void StartScript(ScriptCatalog.ScriptInfo script) {
        if (noCity) {
            NoCityAlert();
            return;
        }
        var selection = GetSelectedElementIds();
        if (script.HasInputs) {
            DisableAllPanels(scriptInputEditorPanel);
            scriptInputEditorPanel.Open(script, selection);
        } else {
            _ = Api.ScriptRunner.Run(this, script, null, selection);
        }
    }

    void OpenScriptsFolder() {
        var folder = ScriptCatalog.ProgramFolder();
        Directory.CreateDirectory(folder);
        OS.ShellShowInFileManager(folder, true);
    }

    //the ids of the element edited and of the element of the selected control point, for the scripts acting on them
    public List<int> GetSelectedElementIds() {
        var res = new List<int>();
        void Add(object element) {
            if (element == null) return;
            var id = Api.CityApi.IdOf(element);
            if (id >= 0 && !res.Contains(id)) res.Add(id);
        }
        Add(GetActivePanel()?.GetUndoTarget());
        if (gizmo.mainTargetRoot != null && GodotObject.IsInstanceValid(gizmo.mainTargetRoot)) {
            Add(History.UndoManager.ResolveOwner(gizmo.mainTargetRoot));
        }
        if (multiSelector.IsActive()) foreach (var element in multiSelector.Selection) Add(element);
        return res;
    }

    public void Reload() {
        SM.Reload();
        snappingIndicator.Text = SM.Get("SNAP_TO_GRID_ACTIVE");
        DisableAllPanels(null);
        foreach (var panel in panels) {
            panel.DeferInitialize(this);
        }
        var menuBar = GetMenuBar();
        if (PreferencesManager.workingDirectory == "") {
            for (int i = 1; i < menuBar.GetElementCount() - 3; i++) {
                menuBar.EnableElement(i, false);
            }
            noCity = true;
        }
        else {
            for (int i = 1; i < menuBar.GetElementCount() - 3; i++) {
                menuBar.EnableElement(i, true);
            }
            noCity = false;
        }
        roadPlacer.placementMode = ElementPlacer.RoadPlacer.PlacementMode.None;
        terrainPlacer.placementMode = ElementPlacer.TerrainPlacer.PlacementMode.None;
        buildingPlacer.placementMode = ElementPlacer.BuildingPlacer.PlacementMode.None;
        polygonalBuildingPlacer.placementMode = ElementPlacer.PolygonalBuildingPlacer.PlacementMode.None;
        customElementPlacer.placementMode = ElementPlacer.CustomElementPlacer.PlacementMode.None;
        meshPlacer.placeEnabled = false;
        arrayPointPlacer.Stop();
        meshListEditorPanel.ResetEntries(); //otherwise when opened for the first time it would have broken paths due to prefs not being loaded at first load
        SetCameraRenderingMode(SettingsManager.Get("renderingMode", 0), false);
        SetShadows(SettingsManager.Get("shadowsEnabled", true), false);
    }

    public void SetCameraRenderingMode(int mode) {
        SetCameraRenderingMode(mode, true);
    }

    void SetCameraRenderingMode(int mode, bool save) {
        var cam = GameEngine.Camera.Get(this);
        if (cam != null) {
            // Godot has no vertex lit path: the mode is full white ambient with the sun off,
            // which leaves the textures unshaded.
            switch (mode) {
                case 1:
                    GameEngine.Lighting.SetAmbientLight(this, GameEngine.Color.white);
                    EnableLight(false);
                    break;
                default:
                    GameEngine.Lighting.SetAmbientLight(this, new Color(0.23f, 0.23f, 0.23f));
                    EnableLight(true);
                    break;
            }
        }
        if (save) SettingsManager.Set("renderingMode", mode);
    }

    public void SetShadows(bool enabled) {
        SetShadows(enabled, true);
    }

    void EnableLight(bool enabled) {
        GameEngine.Lighting.SetSunEnabled(this, enabled);
    }

    void SetShadows(bool enabled, bool save) {
        GameEngine.Lighting.SetSunShadows(this, enabled);
        if (save) SettingsManager.Set("shadowsEnabled", enabled);
    }

    public void SetPropsCullingDistance(string distance) {
        if (!float.TryParse(distance, out var v)) return;
        SettingsManager.Set("propsCullingDistance", v);
        var cam = GetCameraController();
        if (cam != null) cam.SetPropsCullingDistance(v);
    }

    public void ReloadCameraControls() {
        var cam = GetCameraController();
        if (cam != null) cam.LoadControls();
    }

    public void SetSelectObjectMode() {
        terrainClick.modifier = nullModifier;
        PlacementHeight.EndSession();
    }

    void ToggleSnapping() {
        Snapping.Toggle();
    }

    public void NotifyChange() {
        NotifyChange(false);
    }

    public void NotifyChange(bool propsChanged) {
        if (helper != null) {
            if (helper.elementManager != null) {
                helper.elementManager.FlagAsChanged(propsChanged);
            }
        }
        if (transformPropertiesEditorPanel != null && transformPropertiesEditorPanel.instance != null && GodotObject.IsInstanceValid(transformPropertiesEditorPanel.instance)) {
            var inst = GS.Cast<MeshInstance>(transformPropertiesEditorPanel.instance);
            if (inst != null) {
                inst.SyncParametricObjectState();
            }
        }
    }

    //the objects moved with the gizmo whose placement rules ask for it go back on the surface (e.g. the points of a decal)
    void SnapTransformedObjects(IReadOnlyList<Node3D> targets) {
        var snapped = false;
        foreach (var target in targets) {
            var inst = GS.Cast<MeshInstance>(target);
            if (inst != null && GodotObject.IsInstanceValid(inst)) snapped |= inst.SnapToSurface();
        }
        if (snapped) {
            NotifyChange();
            transformPropertiesEditorPanel.Refresh();
        }
    }

    public void NotifyVisibilityChange() {
        Operations.PropertyContainers.SyncTabSelections();
        Operations.PropertyContainers.PruneSelections();
        CancelInvalidContainerPlacement();
        if (helper != null) {
            if (helper.elementManager != null) {
                helper.elementManager.visibilityChanged = true;
                SyncSelectedEntityMenuItemVisibility();
            }
        }
    }

    //A tab-bound singleton gets selected while its tab, one of its contents (or a captured creation draft) is edited.
    //Closing a container closes these panels: what they edit gets hidden with it.
    public bool IsEditingPropertyContainer(string id, string tab) {
        if (cityPropertiesEditorPanel.ShowsTab(tab)) return true;
        var panel = GetActivePanel();
        if (panel is EditorPanels.ContainerContentsPanel contents && Operations.PropertyContainers.IsWithin(contents.containerId, id)) return true;
        var onTransformPanel = panel == transformPropertiesEditorPanel;
        //on a control point the undo target is the point, not its element
        var target = (onTransformPanel ? ControlPointOwnerCustomElement : null) ?? panel?.GetUndoTarget();
        var state = target is CustomElement element ? element.state : (target as MeshInstance)?.settings;
        if (Operations.PropertyContainers.IsWithin(Operations.PropertyContainers.Scope(state), id)) return true;
        //an object of an array of the container (the state of a root container is the whole city: they aren't part of it)
        var entry = Operations.PropertyContainers.Find(id);
        if (onTransformPanel && entry?.path.Count > 0 && transformPropertiesEditorPanel.instance != null
            && Operations.Meshes.GetArrayObject(transformPropertiesEditorPanel.instance)?.state.IsContainedIn(entry.state) == true) return true;
        return Operations.PropertyContainers.IsWithin(customElementPlacer.propertyContainerId, id) && (customElementEditorPanel.IsOpen()
            || (terrainClick.modifier == customElementPlacer && customElementPlacer.placementMode == ElementPlacer.CustomElementPlacer.PlacementMode.Create));
    }

    public void CancelInvalidContainerPlacement() {
        if (customElementPlacer != null && !Operations.PropertyContainers.IsCurrent(customElementPlacer.propertyContainerId)) {
            customElementPlacer.placementMode = ElementPlacer.CustomElementPlacer.PlacementMode.None;
        }
        if (meshPlacer != null && !Operations.PropertyContainers.IsCurrent(meshPlacer.propertyContainerId)) meshPlacer.placeEnabled = false;
        if (arrayPointPlacer != null && containerPlacementPanel.IsOpen() && !Operations.PropertyContainers.IsCurrent(containerPlacementPanel.containerId)) arrayPointPlacer.Stop();
        if (gizmo?.mainTargetRoot != null) {
            var target = History.UndoManager.ResolveOwner(gizmo.mainTargetRoot);
            var state = target is MeshInstance mesh ? mesh.settings : (target as CustomElement)?.state;
            var owner = Operations.PropertyContainers.Scope(state);
            if (owner != "" && !Operations.PropertyContainers.IsCurrent(owner)) transformPropertiesEditorPanel.SetActive(false);
        }
    }

    void SyncSelectedEntityMenuItemVisibility() {
        var idx = selectedEntityMenuItemIndex;
        var menuBar = GetMenuBar();
        var entitiesSelected = new List<string>();
        var entries = new List<string>();
        var actions = new List<System.Action>();
        foreach (var entry in ArrayObject.activeElements) {
            if (entry.Value != null) {
                entitiesSelected.Add(entry.Key);
                var category = entry.Key;
                var settings = Operations.PropertyContainers.Active(category)?.settings;
                var name = SM.Get("CUSTOM_ELEMENT_CATEGORY_" + category.ToUpper());
                if (settings != null) {
                    var editLabel = settings.editLabel != null ? SM.Get(settings.editLabel) : SM.Get("EDIT_CONTAINER").Replace("$CONTAINER", name);
                    entries.Add(editLabel);
                    actions.Add(RecordedAction(editLabel, () => EditEntity(category)));
                }
                entries.Add(settings?.deselectLabel != null ? SM.Get(settings.deselectLabel) : SM.Get("DESELECT_CONTAINER").Replace("$CONTAINER", name));
                actions.Add(delegate { DeselectEntity(category); });
            }
        }
        menuBar.SetEntries(idx, entries, actions);
        var suffix = entitiesSelected.Count > 1 ? "PLUR" : "SING";
        menuBar.SetText(idx, SM.Get("CONTAINERS_SELECTED_" + suffix).Replace("$NUMBER", entitiesSelected.Count.ToString()));
        menuBar.ShowElement(idx, entitiesSelected.Count > 0);
    }

    void EditEntity(string type) {
        var container = Operations.PropertyContainers.Active(type);
        if (container != null) Operations.PropertyContainers.Open(this, container);
    }

    void DeselectEntity(string type) {
        var active = Operations.PropertyContainers.Active(type);
        //the open panels can be editing another container
        if (active != null && IsEditingPropertyContainer(Operations.PropertyContainers.EnsureId(active.state), active.settings.tab)) CloseAllPanels();
        //the state of a root container is the whole city: the other containers are in it, but they aren't part of it
        //(NotifyVisibilityChange deselects its subcontainers)
        if (active?.path.Count != 0) ArrayObject.PruneSelections(ArrayObject.activeElements[type]);
        ArrayObject.activeElements[type] = null;
        NotifyVisibilityChange();
    }

    public void NotifyUpdateCompleted() {
        foreach (var panel in panels) {
            if (panel.ActiveSelf()) {
                panel.UpdateConversionButtons();
                panel.Update();
            }
        }
        if (GetActivePanel() is EditorPanels.ContainerContentsPanel contents) contents.Update(); //a child panel, not in the list
        if (GetActivePanel() is EditorPanels.CustomElementPickerPanel picker) picker.Update();
        if (GetActivePanel() is EditorPanels.Buildings.BuildingEditorPanel buildingEditor) buildingEditor.Update();
    }

    void ToggleWireframe() {
        var cam = GetCameraController();
        if (cam != null) cam.ToggleWireframe();
    }

    void ShowAllTrafficLanes() {
        helper.elementManager.ShowAllTrafficLanes();
    }

    void ToggleGroundOnly() {
        var cam = GetCameraController();
        if (cam != null) {
            var res = cam.ToggleGroundOnly();
            nullModifier.groundOnly = res;
        }
    }

    void HideTerrainGrid() {
        helper.SetTerrainHidden(!CityGroundHelper.TerrainHidden);
    }

    void ShowControls() {
        ControlsHelpDialog.Show(this, gizmo);
    }

    void ReloadHelpMenu() {
        var entries = new List<string> { SM.Get("HELP_CONTROLS"), SM.Get("HELP_GUIDES"), SM.Get("HELP_QUICKSTART"), SM.Get("HELP_ABOUT") };
        var actions = new List<System.Action> { ShowControls, null, ShowQuickstart, ShowAbout };
        var submenus = new Dictionary<int, MenuSubmenu> { [1] = GuidesMenu() };
        GetMenuBar().SetEntries(helpMenuIndex, entries, actions, submenus);
    }

    //the guides of the program, then a divider and the guides of each core in its own submenu
    public MenuSubmenu GuidesMenu() {
        var menu = new MenuSubmenu();
        var divided = false;
        foreach (var group in GuideLibrary.Load()) {
            var target = menu;
            if (group.folder != null) {
                if (!divided && menu.entries.Count > 0) menu.Add(MenuBar.Divider, null);
                divided = true;
                target = new MenuSubmenu();
                menu.AddSubmenu(group.name, target);
            }
            foreach (var guide in group.guides) target.Add(guide.title, () => GuidePanel.Open(this, guide));
        }
        return menu;
    }

    void ShowQuickstart() {
        var path = PathHelper.BasePath() + "/Quickstart guide.pdf";
        if (File.Exists(path)) OS.ShellOpen(path);
        else CreateAlert(SM.Get("HELP_QUICKSTART"), SM.Get("HELP_QUICKSTART_NOT_FOUND"), SM.Get("OK"));
    }

    void ShowAbout() {
        var text = SM.Get("HELP_ABOUT_TEXT");
        text = text.Replace("$VERSION", GameEngine.Version.GetVersion()).Replace("$ENGINEVERSION", GameEngine.Version.GetEngineVersion());
        CreateAlert(SM.Get("HELP_ABOUT"), text, SM.Get("OK"), SM.Get("HELP_ABOUT_OPEN_LICENSE"), null, OpenLicense, 220, true);
    }


    void OpenLicense() {
        OS.ShellOpen(PathHelper.BasePath() + "/License.txt");
    }

    void ToggleSettings() {
        ShowPanel(settingsEditorPanel);
    }

    void ToggleCityProperties() {
        ShowPanel(cityPropertiesEditorPanel);
    }

    void ChangeOverlayTransparency() {
        helper.SwitchTransparency();
    }

    void DisablePanelIfNeeded(EditorPanel panel, EditorPanel excluded) {
        foreach (var childPanel in panel.childPanels) {
            DisablePanelIfNeeded(childPanel, excluded);
        }
        if (excluded != panel) {
            for (var parent = excluded?.parentPanel; parent != null; parent = parent.parentPanel) {
                if (parent == panel) {
                    panel.Hide(true);
                    return;
                }
            }
            if (panel.parentPanel != null) {
                //closed child panels are terminated too, and their parent with them (e.g. after editing a road's
                //props, every selection terminated the road editor, deleting the preset dummy road and rebuilding the city)
                if (panel.IsOpen()) panel.Terminate();
            }
            else {
                panel.SetActive(false);
            }
        }
    }

    public void CloseAllPanels() {
        DisableAllPanels(null);
    }

    void DisableAllPanels(EditorPanel excluded) {
        foreach (var panel in panels) {
            DisablePanelIfNeeded(panel, excluded);
        }
        helper.SetCirclePosition(Vector3.Zero, 0);
    }

    void ShowPanel(EditorPanel panel, Stack<Node3D> stack = null) {
        DisableAllPanels(panel);
        panel.ShowWithStack(stack);
    }

    //Menu elements

    void LoadCity() {
        DeselectAndCloseCurrentPanel();
        fileBrowser.LoadFolder(LoadCityDirectory);
    }

    void LoadCityDirectory(string dir) {
        PreferencesManager.workingDirectory = dir;
        CoreManager.Reset();
        CityImporter.LoadCity(helper.elementManager, dir + "/city.json.gz");
    }

    void NoCityAlert() {
        CreateAlert(SM.Get("ERROR"), SM.Get("NO_CITY_ERROR"), SM.Get("OK"));
    }

    void SaveCity() {
        if (noCity) {
            NoCityAlert();
            return;
        }
        try {
            helper.SaveCity();
        }
        catch (System.Exception e) {
            GameEngine.Print(e.Message);
            GameEngine.Print(e.StackTrace);
            CreateAlert(SM.Get("ERROR"), SM.Get("CITY_SAVE_ERROR_TEXT") + e.Message, SM.Get("OK"));
        }
    }

    void NewCity() {
        ShowPanel(newCityEditorPanel);
    }

    void ExportCity() {
        if (noCity) {
            NoCityAlert();
            return;
        }
        DeselectAndCloseCurrentPanel();
        fileBrowser.SaveFile(ExportCityToFile);
    }

    void CloseCity() {
        DeselectAndCloseCurrentPanel();
        helper.elementManager.CloseCity();
        Reload();
    }

    //a dry export with the exporters of the core, listing the warnings and errors they report
    public async void ValidateCity() {
        if (noCity) {
            NoCityAlert();
            return;
        }
        DeselectAndCloseCurrentPanel();
        //the menu entry and the panel buttons run in an undo step, which keeps the history busy: the validation
        //(a long operation of the API) starts once it is closed
        await ToSignal(GetTree(), "process_frame");
        if (noCity) return;
        CityValidator.Result res;
        try {
            res = (CityValidator.Result)await Api.ApiHost.Instance.Api.Validate();
        } catch (Api.ApiException e) {
            CreateAlert(SM.Get("ERROR"), e.code == "not_found" ? SM.Get("VALIDATION_NOT_AVAILABLE") : e.Message, SM.Get("OK"));
            return;
        }
        DisableAllPanels(validationEditorPanel);
        validationEditorPanel.Show(res.items, SM.Get("VALIDATION_TITLE"));
    }

    //checks elements (or property containers, e.g. a race) with a check of the core (see Operations.Checks): the editor
    //is locked while it runs, then its results are listed like a validation, with the lines they draw over the city
    public async void StartCheck(string check, List<object> targets, string title) {
        if (noCity || targets == null || targets.Count == 0 || checkRunning) return;
        checkRunning = true;
        DeselectAndCloseCurrentPanel();
        //the panel buttons run in an undo step, which keeps the history busy: the check starts once it is closed
        await ToSignal(GetTree(), "process_frame");
        SetScriptRunning(true);
        Operations.Checks.Result res;
        try {
            res = await Operations.Checks.Run(helper.elementManager, check, targets);
        } catch (System.Exception e) {
            GameEngine.LogError(e.ToString());
            res = Operations.Checks.Result.Fail("check_failed", e.Message);
        } finally {
            SetScriptRunning(false);
            checkRunning = false;
        }
        if (!res.success) {
            CreateAlert(SM.Get("ERROR"), SM.Get("CHECK_ERROR_TEXT") + res.message, SM.Get("OK"));
            return;
        }
        DisableAllPanels(validationEditorPanel);
        validationEditorPanel.Show(res.items, title, () => StartCheck(check, targets, title));
    }

    bool checkRunning = false;

    //the warnings and errors reported by an export
    public void ShowExportReport(List<Newtonsoft.Json.Linq.JObject> items) {
        DisableAllPanels(validationEditorPanel);
        validationEditorPanel.Show(items, SM.Get("EXPORT_REPORT_TITLE"));
    }

    void ExportCityToFile(string filename) {
        try {
            CityExporter.SaveCity(helper.elementManager, filename);
        }
        catch (System.Exception e) {
            GameEngine.Print(e.Message);
            GameEngine.Print(e.StackTrace);
            CreateAlert(SM.Get("ERROR"), SM.Get("CITY_SAVE_ERROR_TEXT") + e.Message, SM.Get("OK"));
        }
    }

    void ToggleTerrainEdit() {
        DisableAllPanels(terrainEditorPanel);
        terrainEditorPanel.Toggle();
        var editEnabled = terrainEditorPanel.ActiveSelf();
        helper.elementManager.ShowIntersections(false);
        if (editEnabled) {
            terrainEditorPanel.ReloadTerrainModifier();
        }
        else {
            SetSelectObjectMode();
        }
    }

    void OpenPresetList() {
        ShowPanel(presetEditorPanel);
    }

    void LoadHeightmap() {
        ShowPanel(heightmapEditorPanel);
    }

    void OpenObjectList() {
        ShowPanel(objectListEditorPanel);
    }

    void OpenBatchUpdate() {
        ShowPanel(batchUpdateEditorPanel);
    }

    void RotateCity() {
        ShowPanel(rotateCityPanel);
    }

    void OpenMultiSelection() {
        if (noCity) return;
        DeselectAndCloseCurrentPanel();
        ShowPanel(multiSelectionEditorPanel);
    }

    // Copy and paste (see Operations.Prefabs)

    //what Edit->Copy copies: the multiple selection, otherwise the element of the open editor
    List<object> GetCopyTargets() {
        var res = new List<object>();
        if (multiSelector.IsActive()) {
            res.AddRange(multiSelector.Selection);
        } else {
            var target = GetActivePanel()?.GetUndoTarget();
            if (Operations.GroupTransform.Accepts(target)) res.Add(target);
        }
        return res;
    }

    public void CopySelection() {
        if (noCity) return;
        var targets = GetCopyTargets();
        var prefab = targets.Count > 0 ? Operations.Prefabs.Capture(helper.elementManager, targets) : null;
        if (prefab == null || prefab.ElementCount == 0) {
            CreateAlert(SM.Get("WARNING"), SM.Get("PREFAB_NOTHING_TO_COPY"), SM.Get("OK"));
            return;
        }
        clipboard = prefab;
        var message = SM.Get(prefab.cutLinks > 0 ? "PREFAB_COPIED_CUT" : "PREFAB_COPIED")
            .Replace("$NUMBER", prefab.ElementCount.ToString()).Replace("$LINKS", prefab.cutLinks.ToString());
        GameEngine.Print(message);
    }

    //starts placing the copied elements (ElementPlacer.PrefabPlacer)
    public void Paste() {
        if (noCity || clipboard == null) return;
        var error = Operations.Prefabs.GetPlaceError(clipboard);
        if (error != Operations.Prefabs.PlaceError.None) {
            CreateAlert(SM.Get("WARNING"), SM.Get("PREFAB_ERROR_" + error.ToString().ToUpperInvariant()).Replace("$CORE", clipboard.core), SM.Get("OK"));
            return;
        }
        DeselectAndCloseCurrentPanel();
        prefabPlacer.Start(clipboard);
    }

    //the pasted elements become the multiple selection, to be moved further
    void SelectPasted(List<object> placed) {
        OpenMultiSelection();
        multiSelector.SetSelection(placed);
    }

    //the element of the open editor whose properties can be replaced with those of another one (see
    //Operations.Properties): the element edited, or the building of the building editor
    object GetPropertyCopyTarget() {
        var buildingEditor = buildingLineEditorPanel.buildingEditor;
        if (buildingEditor != null && buildingEditor.ActiveSelf() && buildingEditor.curBuilding != null) return buildingEditor.curBuilding;
        var target = GetActivePanel()?.GetUndoTarget();
        return target != null && !(target is Building) && Operations.Properties.Supports(target) && History.ElementSnapshot.IsAlive(target) ? target : null;
    }

    //the property eyedropper: the next click on an element of the same kind gives its properties to the element of
    //the open editor (or to the selected elements of its kind, with the multiple selection)
    void StartPropertyCopy() {
        if (noCity) return;
        if (elementPicker.IsActive()) {
            elementPicker.Stop();
            return;
        }
        if (multiSelectionEditorPanel.ActiveSelf()) {
            multiSelectionEditorPanel.CopyProperties();
            return;
        }
        var target = GetPropertyCopyTarget();
        if (target == null) {
            CreateAlert(SM.Get("COPY_PROPERTIES"), SM.Get("COPY_PROPERTIES_NO_ELEMENT"), SM.Get("OK"), null, 200);
            return;
        }
        elementPicker.Start(
            element => Operations.Properties.Check(element, target) == Operations.Properties.CopyResult.Copied,
            element => History.UndoManager.Record(SM.Get("COPY_PROPERTIES"), () => {
                if (Operations.Properties.Copy(element, target) != Operations.Properties.CopyResult.Copied) return;
                NotifyChange(true);
                RefreshActivePanelValues();
            }),
            null, target is Building);
    }

    public void OpenTextureSelector(Control panel, System.Func<object> valueGetter, System.Action<string> valueSetter, System.Action afterSetAction) {
        textureListEditorPanel.SetActive(true);
        textureListEditorPanel.SetSelection((string)valueGetter.Invoke());
        textureListEditorPanel.Open(panel, valueSetter, afterSetAction);
    }

    public void OpenMeshSelector(EditorPanel panel, Control panelObj, System.Action<string> valueSetter, System.Action afterSetAction, bool disablePlacer = false, string currentMesh = null) {
        if (disablePlacer) meshListEditorPanel.disablePlacer = true;
        if (panel != null) meshListEditorPanel.Open(panel, valueSetter, afterSetAction);
        else if (panelObj != null) meshListEditorPanel.Open(panelObj, valueSetter, afterSetAction);
        else return;
        meshListEditorPanel.SetSelection(currentMesh);
    }

    //type: the mesh instance type of the new instances, or null for the types of the group (chosen in the placement panel)
    public void CreateMeshInstance(string type, string group) {
        var settings = type == null ? null : Operations.Meshes.GetMeshType(type)?.typeData.settings;
        meshPlacer.propertyContainerId = Operations.PropertyContainers.Capture(settings?.propertyContainerCategory, type);
        meshListEditorPanel.placementType = type;
        meshListEditorPanel.placementGroup = group;
        ShowPanel(meshListEditorPanel);
    }

    void SwitchGrid() {
        helper.SwitchMaterial();
    }

    void ResetWindow() {
        DisplayServer.WindowSetSize(new Vector2I(1280, 720));
    }

    void ReloadCity() {
        CreateAlert(SM.Get("WARNING"), SM.Get("RELOAD_WARNING"), SM.Get("YES"), SM.Get("NO"), ReloadCityAction);
    }

    void ReloadCityAction() {
        CityImporter.LoadCity(helper.elementManager, PreferencesManager.workingDirectory + "/city.json.gz");
    }

    void CreateRoad() {
        roadEditorPanel.Terminate();
        DisableAllPanels(roadEditorPanel);
        roadPlacer.SetRoad(null);
        roadPlacer.placementMode = ElementPlacer.RoadPlacer.PlacementMode.Add;
        terrainClick.modifier = roadPlacer;
        roadEditorPanel.SetActive(true, true);
    }

    void CreateTerrain() {
        DisableAllPanels(terrainPatchEditorPanel);
        terrainPlacer.SetTerrainPatch(null);
        terrainPlacer.placementMode = ElementPlacer.TerrainPlacer.PlacementMode.Perimeter;
        terrainClick.modifier = terrainPlacer;
        terrainPatchEditorPanel.SetActive(true);
        helper.elementManager.ShowAnchors(true);
    }

    void CreateBuildingLine() {
        DisableAllPanels(buildingLineEditorPanel);
        buildingPlacer.SetBuildingLine(null);
        buildingPlacer.placementMode = ElementPlacer.BuildingPlacer.PlacementMode.Point;
        terrainClick.modifier = buildingPlacer;
        buildingLineEditorPanel.SetActive(true);
        helper.elementManager.ShowAnchors(true);
    }

    void CreatePolygonalBuilding() {
        DisableAllPanels(polygonalBuildingEditorPanel);
        polygonalBuildingPlacer.SetBuilding(null);
        polygonalBuildingPlacer.placementMode = ElementPlacer.PolygonalBuildingPlacer.PlacementMode.Point;
        terrainClick.modifier = polygonalBuildingPlacer;
        polygonalBuildingEditorPanel.SetActive(true);
        helper.elementManager.ShowAnchors(true);
    }

    void CreateCustomElement() {
        StartCustomElementCreation(null);
    }

    void StartCustomElementCreation(string type, string group = "CREATE_CUSTOM_ELEMENT") {
        var category = type != null ? CityElements.Types.Parsers.TypeParser.GetCustomElementTypes()[type].typeData.settings.propertyContainerCategory : null;
        var ownerId = Operations.PropertyContainers.Capture(category, type);
        customElementEditorPanel.Terminate();
        DisableAllPanels(customElementEditorPanel);
        customElementEditorPanel.creationType = type;
        customElementEditorPanel.creationGroup = group;
        customElementPlacer.createType = type;
        customElementPlacer.SetElement(null);
        customElementPlacer.propertyContainerId = ownerId;
        customElementPlacer.placementMode = ElementPlacer.CustomElementPlacer.PlacementMode.Create;
        terrainClick.modifier = customElementPlacer;
        customElementEditorPanel.SetActive(true);
    }

    //converts the element with a converter of the core (see Operations.Conversion): the editor is locked while the
    //converter runs, then the first element created is edited
    public async void StartConversion(object element, string converter) {
        if (element == null || conversionRunning) return;
        conversionRunning = true;
        History.UndoManager.Record(SM.Get("CLOSE"), DeselectAndCloseCurrentPanel);
        SetScriptRunning(true);
        helper.curProgressBar.SetActive(true);
        helper.curProgressBar.SetText(SM.Get("CONVERTING"));
        Operations.Conversion.Result res;
        try {
            res = await Operations.Conversion.Run(helper.elementManager, converter, new List<object> { element });
        } catch (System.Exception e) {
            GameEngine.LogError(e.ToString());
            res = Operations.Conversion.Result.Fail("converter_failed", e.Message);
        } finally {
            helper.curProgressBar.SetActive(false);
            SetScriptRunning(false);
            conversionRunning = false;
        }
        if (!res.success) {
            CreateAlert(SM.Get("ERROR"), SM.Get("CONVERSION_ERROR_TEXT") + res.message, SM.Get("OK"));
            return;
        }
        NotifyChange();
        if (res.created.Count > 0) {
            var first = res.created.Find(e => e.container == null) ?? res.created[0];
            History.UndoManager.Record(SM.Get("EDIT"), () => SelectObject(first, true, null));
        } else if (res.updated.Count > 0) {
            //the converter changed existing elements (e.g. the one being edited): it is edited again
            var updated = res.updated[0] is Intersection intersection ? intersection.geo : res.updated[0] as Node3D;
            History.UndoManager.Record(SM.Get("EDIT"), () => SelectObject(updated, true, null));
        }
    }

    bool conversionRunning = false;

    void CreateCityTerrain() {
        ShowPanel(cityTerrainEditorPanel);
    }

    void CreateCityBuildings() {
        ShowPanel(cityBuildingsEditorPanel);
    }

    void Quit() {
        if (WantsToQuit()) GetTree().Quit();
    }

    void ForceQuit() {
        Api.ScriptRunner.Current?.Cancel();
        quitEnabled = true;
        GetTree().Quit();
    }

    public bool AlertActive() {
        return alert != null && !alert.IsClosed();
    }

    bool InputActive() {
        return inputFieldPopup != null && !inputFieldPopup.IsClosed();
    }

    public void CreateAlert(string title, string message, string buttonText,
        System.Action genericAction = null, float height = 180.0f, bool leftAlign = false, float width = 400.0f) {

        if (!AlertActive()) alert = new Alert(this, title, message, buttonText, genericAction, height, leftAlign, width);
    }

    public void CreateAlert(string title, string message, string okText, string cancelText,
        System.Action okAction = null, System.Action cancelAction = null, float height = 180.0f, bool leftAlign = false, float width = 400.0f) {

        if (!AlertActive()) alert = new Alert(this, title, message, okText, cancelText, okAction, cancelAction, height, leftAlign, width);
    }

    public void CreateAlert(string title, string message, (string text, System.Action action)[] buttons,
        float height = 180.0f, bool leftAlign = false, float width = 400.0f) {

        if (!AlertActive()) alert = new Alert(this, title, message, buttons, height, leftAlign, width);
    }

    public void CreateInput(string title, string placeholder, string buttonText, System.Action<string> genericAction = null) {
        if (!InputActive()) inputFieldPopup = new InputFieldPopup(this, title, placeholder, buttonText, genericAction);
    }

    public void CreateInput(string title, string placeholder, string okText, string cancelText, System.Action<string> okAction = null, System.Action cancelAction = null, string initialText = null) {
        if (!InputActive()) inputFieldPopup = new InputFieldPopup(this, title, placeholder, okText, cancelText, okAction, cancelAction, initialText);
    }

    public bool WantsToQuit() {
        if (quitEnabled || noCity) {
            return true;
        } else {
            CreateAlert(SM.Get("WARNING"), SM.Get("QUIT_WARNING"), SM.Get("YES"), SM.Get("NO"), ForceQuit);
            return false;
        }
    }

    public override void _Notification(int what) {
        if (what == NotificationWMCloseRequest) {
            if (WantsToQuit()) GetTree().Quit();
        }
    }

    public override void _ExitTree() {
        // Free the nodes kept outside the scene tree, otherwise they (and their meshes, materials and textures) leak at exit
        MeshManager.Shutdown();
    }

    public void DoDelayed(System.Action action) {
        DoDelayedCoroutine(action, helper);
    }

    public async void DoDelayedCoroutine(System.Action action, Node caller) {
        await caller.ToSignal(caller.GetTree(), "process_frame");
        action.Invoke();
    }

    /*public void SelectObject(RaycastHit hit) { //TODO: UI
        if (HasActivePanels()) return;
        SelectObject(hit.transform.gameObject, true, hit.collider);
    }*/

    public void SelectObject(Node3D obj) {
        SelectObject(obj, true, null);
    }

    //a parametric object of the city properties (e.g. a checkpoint) is edited from the panels of the elements it belongs to,
    //opened as if it was chosen from the city properties panel (as when the transform panel is reopened by CaptureTransformChildReopen);
    //returns false if the node is not one
    bool SelectCityPropertiesObject(Node3D node) {
        MeshInstance mesh = null;
        var stack = new Stack<Node3D>(); //the array elements containing it, the outermost on top (as in SelectObject)
        for (; node != null; node = node.GetParent() as Node3D) {
            if (GS.Cast<CityProperties>(node) != null || GS.Cast<CustomElement>(node) != null) break;
            if (mesh != null) stack.Push(node);
            else mesh = GS.Cast<MeshInstance>(node);
        }
        if (node == null || mesh?.objectParameter == null) return false;
        SelectObject(node, true, null, stack);
        var parent = GetActivePanel();
        if (parent == null || parent == transformPropertiesEditorPanel) return true;
        SetTransformPanelParent(parent);
        parent.Hide(true);
        SelectObject(mesh);
        if (!parent.IsOpen()) parent.Hide(true);
        transformPropertiesEditorPanel.closeOnDelete = true;
        return true;
    }

    public void DeselectObject() {
        SetSelectObjectMode();
        if (selectedObject != null && !GodotObject.IsInstanceValid(selectedObject)) selectedObject = null;
        if (selectedObject == null) return;
        var road = GS.Cast<Road>(selectedObject);
        var intersection = GS.FindRecursive<Intersection.IntersectionComponent>(selectedObject);
        var patch = GS.Cast<TerrainPatch>(selectedObject);
        var building = GS.Cast<BuildingLine>(selectedObject);
        var polygon = GS.Cast<PolygonalBuilding>(selectedObject);
        if (road != null) {
            road.SetActive(false);
        }
        else if (intersection != null) {
            intersection.intersection.SetActive(false);
        }
        else if (patch != null) {
            patch.SetActive(false, false);
        }
        else if (building != null) {
            building.SetActive(false, false);
        }
        else if (polygon != null) {
            polygon.SetActive(false, false);
            polygon.Select(false);
        }
        selectedObject = null;
        helper.elementManager.ShowAnchors(false);
        helper.elementManager.ShowIntersections(false);
        helper.elementManager.DeselectMeshes();
    }

    public void EditRoadPresets() {
        roadEditorPanel.Terminate();
        DisableAllPanels(roadEditorPanel);
        roadPlacer.SetRoad(null);
        roadEditorPanel.SetActive(true, false);
    }

    public void EditCustomElementPresets(string type) {
        customElementEditorPanel.Terminate();
        DisableAllPanels(customElementEditorPanel);
        customElementPlacer.SetElement(null);
        terrainClick.modifier = nullModifier;
        customElementEditorPanel.creationType = type;
        customElementEditorPanel.SetActive(true);
    }

    public void EditIntersectionPresets() {
        intersectionEditorPanel.Terminate();
        DisableAllPanels(intersectionEditorPanel);
        intersectionEditorPanel.intersection = null;
        intersectionEditorPanel.SetActive(true);
    }

    public void EditBuildingLinePresets() {
        buildingLineEditorPanel.Terminate();
        DisableAllPanels(buildingLineEditorPanel);
        buildingPlacer.SetBuildingLine(null);
        buildingLineEditorPanel.SetActive(true);
    }

    public void EditPolygonalBuildingPresets() {
        polygonalBuildingEditorPanel.Terminate();
        DisableAllPanels(polygonalBuildingEditorPanel);
        polygonalBuildingPlacer.SetBuilding(null);
        polygonalBuildingEditorPanel.SetActive(true);
    }

    public void ShowCustomExportDialog(FileBrowserHelper.CustomExporter exporter, string name) {
        DisableAllPanels(customExporterPanel);
        customExporterPanel.exporter = exporter;
        customExporterPanel.name = name;
        customExporterPanel.SetActive(true);
    }

    void ReselectObjectPanelAndModifier(Node3D obj, bool withEditor, EditorPanel panel, TerrainAction modifier) {
        DeselectObject();
        selectedObject = obj;
        if (withEditor) {
            DisableAllPanels(panel);
            terrainClick.modifier = modifier;
        }
    }

    public void SelectObject(Node3D obj, bool withEditor, CollisionShape3D c, Stack<Node3D> stack = null) {
        if (obj == null || !GodotObject.IsInstanceValid(obj)) return;
        transformPropertiesEditorPanel.Select(false);
        var cityProperties = GS.Cast<CityProperties>(obj);
        var road = GS.Cast<Road>(obj);
        var intersection = GS.FindRecursive<Intersection.IntersectionComponent>(obj);
        var patch = GS.Cast<TerrainPatch>(obj);
        var mesh = GS.Cast<MeshInstance>(obj);
        var buildingLine = GS.Cast<BuildingLine>(obj);
        var buildingSide = (buildingLine != null && c != null) ? buildingLine.GetColliderSide(c) : null;
        var building = (buildingLine != null && c != null) ? buildingLine.GetColliderBuilding(c) : null;
        var polygon = GS.Cast<PolygonalBuilding>(obj);
        if (polygon != null && polygon.IsDeleted()) polygon = null;
        var polygonSide = (polygon != null && c != null) ? polygon.GetColliderSide(c) : null;
        var selector = GS.Cast<GenericSelector>(obj);
        var customElement = GS.Cast<CustomElement>(obj);
        if (customElement != null && customElement.IsDeleted()) customElement = null;
        if (road != null && road.ghost) road = null;
        if (intersection != null && intersection.intersection.ghost) intersection = null;
        if (customElement != null) {
            ReselectObjectPanelAndModifier(obj, withEditor, customElementEditorPanel, customElementPlacer);
            if (withEditor) {
                customElementPlacer.SetElement(customElement);
                customElementPlacer.placementMode = ElementPlacer.CustomElementPlacer.PlacementMode.None;
                customElementEditorPanel.ShowWithStack(stack);
            } else {
                customElement.SetActive(true, true);
                customElement.Select(true);
            }
        }
        else if (cityProperties != null) {
            DeselectAndCloseCurrentPanel();
            ShowPanel(cityPropertiesEditorPanel, stack);
            //todo: go to the correct tab if there is more than one
        }
        else if (road != null) {
            ReselectObjectPanelAndModifier(obj, withEditor, roadEditorPanel, roadPlacer);
            if (withEditor) roadPlacer.SetRoad(road);
            helper.elementManager.ShowIntersections(false);
            road.SetActive(true);
            if (withEditor) roadEditorPanel.ShowWithStack(stack);
        }
        else if (intersection != null && GO.GetParent(GO.GetParent(intersection)) == obj) {
            ReselectObjectPanelAndModifier(obj, withEditor, intersectionEditorPanel, sidewalkPicker); //clicking a sidewalk selects it in the panel
            helper.elementManager.ShowIntersections(false);
            intersectionEditorPanel.intersection = intersection.intersection;
            intersection.intersection.SetActive(true, true, true);
            if (withEditor) intersectionEditorPanel.ShowWithStack(stack);
        }
        else if (patch != null) {
            ReselectObjectPanelAndModifier(obj, withEditor, terrainPatchEditorPanel, terrainPlacer);
            if (withEditor) terrainPlacer.SetTerrainPatch(patch);
            helper.elementManager.ShowAnchors(true);
            patch.SetActive(true, true);
            patch.Select(true);
            if (withEditor) terrainPatchEditorPanel.ShowWithStack(stack);
        }
        else if (mesh != null) {
            ReselectObjectPanelAndModifier(obj, withEditor, transformPropertiesEditorPanel, nullModifier);
            if (withEditor) {
                transformPropertiesEditorPanel.instance = mesh;
                transformPropertiesEditorPanel.SetActive(true);
            }
            else {
                transformPropertiesEditorPanel.Select(false);
                transformPropertiesEditorPanel.instance = mesh;
                transformPropertiesEditorPanel.Select(true);
            }
        }
        else if (buildingSide != null) {
            buildingLine = buildingSide.building.line;
            ReselectObjectPanelAndModifier(obj, withEditor, buildingLineEditorPanel, buildingPlacer);
            if (withEditor) buildingPlacer.SetBuildingLine(buildingLine);
            helper.elementManager.ShowAnchors(true);
            buildingLine.SetActive(true, true);
            buildingLine.Select(true);
            if (withEditor) {
                buildingLineEditorPanel.SetActive(true);
                if (Input.GetInputPressed(KeyCommand.Modifier1)) {
                    //do nothing => edit the line
                }
                else if (Input.GetInputPressed(KeyCommand.Modifier2)) {
                    buildingLineEditorPanel.EditBuilding(buildingSide.building);
                }
                else {
                    buildingLineEditorPanel.EditSide(buildingSide);
                }
            }
        }
        else if (building != null) {
            buildingLine = building.line;
            ReselectObjectPanelAndModifier(obj, withEditor, buildingLineEditorPanel, buildingPlacer);
            if (withEditor) buildingPlacer.SetBuildingLine(buildingLine);
            helper.elementManager.ShowAnchors(true);
            buildingLine.SetActive(true, true);
            buildingLine.Select(true);
            if (withEditor) {
                if (Input.GetInputPressed(KeyCommand.Modifier1)) {
                    //edit the line
                    buildingLineEditorPanel.ShowWithStack(stack);
                }
                else {
                    buildingLineEditorPanel.SetActive(true);
                    buildingLineEditorPanel.EditBuilding(building);
                }
            }
        }
        else if (buildingLine != null) {
            ReselectObjectPanelAndModifier(obj, withEditor, buildingLineEditorPanel, buildingPlacer);
            if (withEditor) buildingPlacer.SetBuildingLine(buildingLine);
            helper.elementManager.ShowAnchors(true);
            buildingLine.SetActive(true, true);
            buildingLine.Select(true);
            if (withEditor) buildingLineEditorPanel.ShowWithStack(stack);
        }
        else if (polygon != null) {
            //a wall opens its side (the shared one or its own), the roof or a wall with the first modifier the building
            ReselectObjectPanelAndModifier(obj, withEditor, polygonalBuildingEditorPanel, polygonalBuildingPlacer);
            if (withEditor) polygonalBuildingPlacer.SetBuilding(polygon);
            helper.elementManager.ShowAnchors(true);
            polygon.SetActive(true, true);
            polygon.Select(true);
            if (withEditor) {
                polygonalBuildingEditorPanel.ShowWithStack(stack);
                if (polygonSide != null && !Input.GetInputPressed(KeyCommand.Modifier1)) polygonalBuildingEditorPanel.EditSide(polygonSide);
            }
        }
        else if (selector != null) {
            switch (selector.type) {
                case "Building":
                    buildingLine = ((Building)selector.parent).line;
                    ReselectObjectPanelAndModifier(obj, withEditor, buildingLineEditorPanel, buildingPlacer);
                    if (withEditor) buildingPlacer.SetBuildingLine(buildingLine);
                    helper.elementManager.ShowAnchors(true);
                    buildingLine.SetActive(true, true);
                    buildingLine.Select(true);
                    if (withEditor) {
                        if (Input.GetInputPressed(KeyCommand.Modifier1)) {
                            //edit the line
                            buildingLineEditorPanel.ShowWithStack(stack);
                        }
                        else {
                            buildingLineEditorPanel.SetActive(true);
                            buildingLineEditorPanel.EditBuilding(((Building)selector.parent));
                        }
                    }
                    break;
                case "BuildingLine":
                    buildingLine = (BuildingLine)selector.parent;
                    ReselectObjectPanelAndModifier(obj, withEditor, buildingLineEditorPanel, buildingPlacer);
                    if (withEditor) buildingPlacer.SetBuildingLine(buildingLine);
                    helper.elementManager.ShowAnchors(true);
                    buildingLine.SetActive(true, true);
                    buildingLine.Select(true);
                    if (withEditor) buildingLineEditorPanel.ShowWithStack(stack);
                    break;
                default:
                    break;
            }
        }
        else if (obj.GetParent() != null) {
            if (stack == null) {
                stack = new Stack<GameObject>();
            }
            stack.Push(obj);
            SelectObject(obj.GetParent() as Node3D, withEditor, c, stack); //not GetParentNode3D, null for a top level node (e.g. a line)
        }
    }

    void DeleteCurObj() {
        History.UndoManager.Begin(SM.Get("DELETE"));
        try {
            History.UndoManager.Touch(GetActivePanel()?.GetUndoTarget());
            DeleteCurObjUnrecorded();
        } finally {
            History.UndoManager.Commit();
        }
    }

    void DeleteCurObjUnrecorded() {
        var setSelectMode = true; //set to false if no objects deleted (i.e. nothing or control points only)
        if (roadEditorPanel.ActiveSelf()) {
            setSelectMode = roadEditorPanel.Delete(true);
        }
        else if (terrainPatchEditorPanel.ActiveSelf()) {
            if (gizmo.mainTargetRoot != null) {
                var point = GS.FindRecursive<TerrainPoint>(gizmo.mainTargetRoot);
                if (point != null) {
                    if (Operations.TerrainPatches.RemovePoint(terrainPatchEditorPanel.GetPatch(), point)) {
                        gizmo.RemoveTarget(gizmo.mainTargetRoot);
                        point.Select(false);
                        NotifyChange();
                    }
                }
                setSelectMode = false;
            }
            else {
                terrainPatchEditorPanel.Delete();
            }
        }
        else if (transformPropertiesEditorPanel.ActiveSelf()) {
            //control points and generated parametric objects (e.g. traffic lights) are not deleted from here,
            //array elements are but the panel goes back to the parent element, whose modifier must be kept
            var instance = GS.Cast<MeshInstance>(transformPropertiesEditorPanel.instance);
            var canDelete = transformPropertiesEditorPanel.CanDelete();
            setSelectMode = canDelete && instance.objectParameter == null;
            if (canDelete) transformPropertiesEditorPanel.Delete();
        }
        else if (intersectionEditorPanel.ActiveSelf()) {
            setSelectMode = intersectionEditorPanel.CanDelete();
            if (setSelectMode) intersectionEditorPanel.Delete();
        }
        else if (customElementEditorPanel.ActiveSelf()) {
            var element = customElementEditorPanel.GetElement();
            if (element == null) {
                setSelectMode = false;
            } else if (gizmo.mainTargetRoot != null && element.Settings?.point == null) {
                var point = GS.FindRecursive<TerrainPoint>(gizmo.mainTargetRoot);
                if (point != null && Operations.CustomElements.RemovePoint(element, point)) {
                    gizmo.RemoveTarget(gizmo.mainTargetRoot);
                    point.Select(false);
                    NotifyChange();
                }
                setSelectMode = false;
            } else {
                customElementEditorPanel.Delete();
            }
        }
        else if (multiSelectionEditorPanel.ActiveSelf()) {
            multiSelectionEditorPanel.Delete(); //asks first
            setSelectMode = false;
        }
        else if (polygonalBuildingEditorPanel.ActiveSelf()) {
            if (gizmo.mainTargetRoot != null) {
                var point = GS.FindRecursive<TerrainPoint>(gizmo.mainTargetRoot);
                if (point != null) {
                    var building = polygonalBuildingEditorPanel.GetBuilding();
                    if (building != null && Operations.PolygonalBuildings.RemovePoint(building, point)) {
                        gizmo.RemoveTarget(gizmo.mainTargetRoot);
                        point.Select(false);
                        NotifyChange();
                    }
                }
                setSelectMode = false;
            }
            else {
                polygonalBuildingEditorPanel.Delete();
            }
        }
        else if (buildingLineEditorPanel.ActiveSelf()) {
            if (gizmo.mainTargetRoot != null) {
                var point = GS.FindRecursive<TerrainPoint>(gizmo.mainTargetRoot);
                if (point != null) {
                    if (Operations.BuildingLines.RemovePoint(buildingLineEditorPanel.GetLine(), point)) {
                        gizmo.RemoveTarget(gizmo.mainTargetRoot);
                        point.Select(false);
                        NotifyChange();
                    }
                }
                setSelectMode = false;
            }
            else {
                buildingLineEditorPanel.Delete();
            }
        }
        else {
            setSelectMode = false;
        }
        if (setSelectMode) SetSelectObjectMode();
    }

    //marks the handles moved with the gizmo that are not points of an element
    public const string ToolHandleMeta = "toolHandle";

    public Node3D GetCurSelectedObject() {
        return gizmo.mainTargetRoot;
    }

    //moves the camera to show the selection: the selected control point or mesh, else the edited element, else the highlighted object
    public void ZoomToSelection() {
        if (noCity) return;
        object target = null;
        if (gizmo.mainTargetRoot != null && GodotObject.IsInstanceValid(gizmo.mainTargetRoot)) target = gizmo.mainTargetRoot;
        if (target == null) {
            target = GetActivePanel()?.GetUndoTarget();
            if (target != null && !History.ElementSnapshot.IsAlive(target)) target = null;
        }
        if (target == null && selectedObject != null && GodotObject.IsInstanceValid(selectedObject)) target = selectedObject;
        var bounds = target != null ? Api.CityApi.BoundsOf(target) : null;
        if (bounds == null) return;
        GetCameraController()?.ZoomIn(bounds.Value.GetCenter(), Mathf.Max(bounds.Value.Size.Length(), 10));
    }

    void EditCurSelectedObjectTransform() {
        var obj = GetCurSelectedObject();
        if (obj == null || transformPropertiesEditorPanel.ActiveSelf()) return;
        if (obj.HasMeta(ToolHandleMeta)) return; //a handle of a tool (the multiple selection, the size of a building), not a point
        if (gizmo.transformPanel == customElementEditorPanel) return;
        var roadEnd = GetEditedRoadEnd(obj);
        if (roadEnd != null) {
            gizmo.ClearTargets();
            gizmo.AddTarget(roadEnd);
            obj = roadEnd;
        }
        var ownerPanel = GS.Cast<Handle>(obj) != null ? GetActivePanel() : null;
        if (ownerPanel != null) {
            //control point: hide the editor of its element instead of closing it,
            //closing it deactivated the element and made the point invisible while being edited
            ownerPanel.Hide(true);
            SetTransformPanelParent(ownerPanel);
            controlPointOwnerModifier = terrainClick.modifier;
            controlPointOwnerTransformType = gizmo.transformType;
            terrainClick.modifier = null; //no point placement or object selection while the transform panel is open
        }
        else {
            DisableAllPanels(transformPropertiesEditorPanel);
        }
        transformPropertiesEditorPanel.instance = obj;
        transformPropertiesEditorPanel.SetActive(true);
    }

    //the end of the road being edited on the intersection whose point is given (null if it isn't one): it is edited
    //instead of the intersection point, and the intersection follows it
    Node3D GetEditedRoadEnd(Node3D obj) {
        var component = GS.FindRecursive<Intersection.IntersectionComponent>(obj);
        if (component == null || GO.GetParent(component) != obj) return null;
        var road = (GetActivePanel() as EditorPanels.RoadEditorPanel)?.GetUndoTarget() as Road;
        if (road == null || road.points.Count == 0) return null;
        if (road.startIntersection == component.intersection) return road.points[0];
        if (road.endIntersection == component.intersection) return road.points[road.points.Count - 1];
        return null;
    }

    //the custom element whose editor the transform panel was opened from (on one of its points), null otherwise
    public CustomElement ControlPointOwnerCustomElement => (controlPointOwnerModifier as ElementPlacer.CustomElementPlacer)?.GetElement();

    //called by the transform panel before returning to (or terminating) the editor owning the control point
    public void RestoreControlPointOwner() {
        terrainClick.modifier = controlPointOwnerModifier;
        controlPointOwnerModifier = null;
    }

    public void ReselectControlPoint(Node3D point) {
        gizmo.ClearTargets();
        gizmo.AddTarget(point);
        //an attachment edited in the transform panel may have changed whether the point can move
        var terrainPoint = GS.FindRecursive<TerrainPoint>(point);
        gizmo.transformType = terrainPoint == null ? controlPointOwnerTransformType
            : GO.GetLayer(terrainPoint.GetObject()) == 10 ? RuntimeGizmos.TransformType.None : RuntimeGizmos.TransformType.Move;
    }

    //the values of the open editor read again, after a change of its element made outside of it
    public void RefreshActivePanelValues() {
        GetActivePanel()?.RefreshValues();
    }

    EditorPanel GetActivePanel() {
        foreach (var panel in panels) {
            var activePanel = GetActivePanel(panel);
            if (activePanel != null) return activePanel;
        }
        return null;
    }

    static EditorPanel GetActivePanel(EditorPanel panel) {
        foreach (var childPanel in panel.childPanels) {
            var activePanel = GetActivePanel(childPanel);
            if (activePanel != null) return activePanel;
        }
        return panel.ActiveSelf() ? panel : null;
    }

    public void DeselectAndCloseCurrentPanel() {
        DisableAllPanels(null);
        DeselectObject();
    }

    public void SetTransformPanelParent(EditorPanel newParent) {
        transformPropertiesEditorPanel.parentPanel = newParent;
    }

    bool HasActivePanels() {
        //counts the active children of the canvas besides the menu bar, i.e. the open editor panels
        foreach (var panel in panels) {
            if (IsPanelActive(panel)) return true;
        }
        return false;
    }

    static bool IsPanelActive(EditorPanel panel) {
        if (panel.ActiveSelf()) return true;
        foreach (var childPanel in panel.childPanels) {
            if (IsPanelActive(childPanel)) return true;
        }
        return false;
    }

    void BuildSnappingIndicator() {
        snappingIndicator = UILayout.MakeLabel(SM.Get("SNAP_TO_GRID_ACTIVE"), HorizontalAlignment.Left);
        snappingIndicator.Name = "SnappingIndicator";
        snappingIndicator.MouseFilter = MouseFilterEnum.Ignore;
        snappingIndicator.Visible = Snapping.Enabled;
        snappingIndicator.GrowVertical = GrowDirection.Begin;
        snappingIndicator.AddThemeColorOverride("font_color", Colors.White);
        snappingIndicator.AddThemeStyleboxOverride("normal", UILayout.Box(new Color(0.12f, 0.18f, 0.24f, 0.9f), 10, 10, 5, 5, false));
        AddChild(snappingIndicator);
        //Above the 72px log counters in the bottom-left corner; grows with the translated text.
        UILayout.SetRect(snappingIndicator, 0, 0, 0, 0, 12, 84, 0, 0, 0, 0);
    }

    public override void _Process(double delta) {
        if (snappingIndicator != null) snappingIndicator.Visible = Snapping.Enabled;
        listHighlight.Update(gizmo);
        prefabPlacer?.Update();
        if (Api.ScriptRunner.IsRunning) return; //the editor is locked while a script runs
        if (Input.GetInputStart(KeyCommand.Close)) {
            //Escape ends a picker first, keeping its panel open
            if (prefabPlacer.IsActive()) prefabPlacer.Stop();
            else if (elementPicker.IsActive()) elementPicker.Stop();
            else if (outlinePicker.IsActive()) outlinePicker.Stop();
            else if (referencePicker.IsActive()) referencePicker.Stop();
            else if (!transformPropertiesEditorPanel.CancelAttachment() && !customElementEditorPanel.CancelPointAttachment()) History.UndoManager.Record(SM.Get("CLOSE"), DeselectAndCloseCurrentPanel);
        }
        else if (Input.GetInputStart(KeyCommand.CreateRoad)) {
            History.UndoManager.Record(SM.Get("CREATE_ROAD"), CreateRoad);
        }
        else if (Input.GetInputStart(KeyCommand.CreateTerrainPatch)) {
            History.UndoManager.Record(SM.Get("CREATE_TERRAIN_PATCH"), CreateTerrain);
        }
        else if (Input.GetInputStart(KeyCommand.CreateBuildingLine)) {
            History.UndoManager.Record(SM.Get("CREATE_BUILDING_LINE"), CreateBuildingLine);
        }
        else if (Input.GetInputStart(KeyCommand.SaveCity)) {
            SaveCity();
        }
        else if (!TextInputFocused()) {
            if (Input.GetInputStart(KeyCommand.Undo)) {
                //while a line is drawn with the outline picker, its last place is removed instead
                if (!outlinePicker.RemoveLast()) Undo();
            }
            else if (Input.GetInputStart(KeyCommand.Redo)) {
                Redo();
            }
            else if (Input.GetInputStart(KeyCommand.Delete)) {
                DeleteCurObj();
            }
            else if (Input.GetInputStart(KeyCommand.Edit)) {
                EditCurSelectedObjectTransform();
            }
            else if (Input.GetInputStart(KeyCommand.ZoomToSelection)) {
                ZoomToSelection();
            }
            else if (Input.GetInputStart(KeyCommand.ToggleSnapping)) {
                ToggleSnapping();
            }
            else if (Input.GetInputStart(KeyCommand.Copy)) {
                CopySelection();
            }
            else if (Input.GetInputStart(KeyCommand.Paste)) {
                History.UndoManager.Record(SM.Get("PASTE"), Paste);
            }
        }
    }

    //Godot keeps buttons focused after clicking them, so only text fields should block the shortcuts
    public bool TextInputFocused() {
        var focused = GetViewport().GuiGetFocusOwner();
        return focused is LineEdit || focused is TextEdit;
    }
}
