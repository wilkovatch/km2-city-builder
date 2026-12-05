using System.Collections.Generic;
using System.IO;
using GameObject = Godot.Control;
using SM = StringManager;

namespace EditorPanels {
    //Edit > Import/export heightmap: the heights from and to grayscale images (16-bit PNG, R16/RAW, other images when
    //importing) and the terrain layers as one mask per layer (see Operations.TerrainFiles)
    public class HeightmapEditorPanel : EditorPanel {
        static readonly string[] importExtensions = { ".png", ".r16", ".raw", ".jpg", ".tga", ".bmp", ".webp" };

        string importFile = "";
        float importMin = 0, importMax;
        bool exportConformed;
        int exportSize;

        EditorPanelElements.InputField fileField, minField, maxField;
        EditorPanelElements.Label masksLabel;
        EditorPanelElements.Button exportMasksButton, importMasksButton;

        CityGroundHelper Helper => builder.helper;

        public override void Initialize(GameObject canvas) {
            Initialize(canvas, 1);
            var p = GetPage(0);
            p.AddLabel(SM.Get("HM_IMPORT_HEIGHTS"), 2, null, null, 0.6f);
            p.IncreaseRow(0.6f);
            p.AddButton("...", BrowseImport, 0.4f);
            fileField = p.AddInputField(SM.Get("HM_FILE"), SM.Get("HM_FILE_PH"), "", GameEngine.InputContentType.Standard, v => importFile = v, 1.6f, SM.Get("HM_FILE_TOOLTIP"));
            p.IncreaseRow();
            maxField = p.AddInputField(SM.Get("HM_MAX"), "", "", GameEngine.InputContentType.Decimal, v => importMax = Parse(v, importMax), 1, SM.Get("HM_MAX_TOOLTIP"));
            minField = p.AddInputField(SM.Get("HM_MIN"), "", "0", GameEngine.InputContentType.Decimal, v => importMin = Parse(v, importMin), 1, SM.Get("HM_MIN_TOOLTIP"));
            p.IncreaseRow();
            p.AddButton(SM.Get("HM_IMPORT"), ImportHeights, 2);
            p.IncreaseRow(1.2f);

            p.AddLabel(SM.Get("HM_EXPORT_HEIGHTS"), 2, null, null, 0.6f);
            p.IncreaseRow(0.6f);
            p.AddInputField(SM.Get("HM_SIZE"), "0", "0", GameEngine.InputContentType.Integer, v => exportSize = (int)Parse(v, 0), 1, SM.Get("HM_SIZE_TOOLTIP"));
            p.AddCheckbox(SM.Get("HM_CONFORMED"), false, v => exportConformed = v, 1, SM.Get("HM_CONFORMED_TOOLTIP"));
            p.IncreaseRow();
            p.AddButton(SM.Get("HM_EXPORT"), ExportHeights, 2, SM.Get("HM_EXPORT_TOOLTIP"));
            p.IncreaseRow(1.2f);

            masksLabel = p.AddLabel(SM.Get("HM_LAYER_MASKS"), 2, null, null, 0.6f);
            p.IncreaseRow(0.6f);
            exportMasksButton = p.AddButton(SM.Get("HM_EXPORT_MASKS"), ExportMasks, 1, SM.Get("HM_EXPORT_MASKS_TOOLTIP"));
            importMasksButton = p.AddButton(SM.Get("HM_IMPORT_MASKS"), ImportMasks, 1, SM.Get("HM_IMPORT_MASKS_TOOLTIP"));
            p.IncreaseRow(1.2f);
            p.AddButton(SM.Get("CLOSE"), delegate () { SetActive(false); }, 2);
        }

        static float Parse(string value, float fallback) {
            if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var res)) return res;
            return float.TryParse(value, out res) ? res : fallback;
        }

        void BrowseImport() {
            builder.fileBrowser.LoadFile(SM.Get("HM_FILE"), importExtensions, ".png", path => {
                importFile = path;
                fileField.SetValue(path);
            });
        }

        void Error(string message) {
            builder.CreateAlert(SM.Get("ERROR"), message, SM.Get("OK"));
        }

        void ImportHeights() {
            var filename = File.Exists(importFile) ? importFile : PathHelper.FindInFolders(importFile);
            if (string.IsNullOrEmpty(importFile) || !File.Exists(filename)) {
                Error(SM.Get("HEIGHTMAP_NOT_FOUND_ERROR"));
                return;
            }
            if (importMax <= importMin) {
                Error(SM.Get("HM_RANGE_ERROR"));
                return;
            }
            var clamped = 0;
            try {
                History.UndoManager.Record(SM.Get("HM_IMPORT_HEIGHTS"), () => clamped = Operations.TerrainFiles.ImportHeights(Helper, filename, importMin, importMax));
                Helper.elementManager.FlagAsChanged(true);
            } catch (IOException e) {
                Error(e.Message);
                return;
            }
            if (clamped > 0) Error(SM.Get("HM_CLAMPED").Replace("$COUNT", clamped.ToString()));
        }

        void ExportHeights() {
            var filters = new List<string> { "*.png;" + SM.Get("HM_FORMAT_PNG16"), "*.r16;" + SM.Get("HM_FORMAT_R16"), "*.raw;" + SM.Get("HM_FORMAT_R16") };
            builder.fileBrowser.SaveFileAs(filters, "heightmap.png", path => {
                if (System.Array.IndexOf(Operations.TerrainFiles.HeightExtensions, Path.GetExtension(path).ToLowerInvariant()) < 0) path += ".png";
                try {
                    var (min, max) = Operations.TerrainFiles.ExportHeights(Helper, path, exportConformed, System.Math.Clamp(exportSize, 0, 16384));
                    builder.CreateAlert(SM.Get("HM_EXPORTED"), SM.Get("HM_EXPORTED_RANGE").Replace("$MIN", min.ToString("0.###")).Replace("$MAX", max.ToString("0.###")), SM.Get("OK"));
                } catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException || e is System.ArgumentException) {
                    Error(e.Message);
                }
            });
        }

        void ExportMasks() {
            builder.fileBrowser.LoadFolder(folder => {
                try {
                    var files = Operations.TerrainFiles.ExportLayerMasks(Helper, folder, "");
                    builder.CreateAlert(SM.Get("HM_EXPORTED"), SM.Get("HM_MASKS_EXPORTED").Replace("$COUNT", files.Count.ToString()).Replace("$FOLDER", folder), SM.Get("OK"));
                } catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException) {
                    Error(e.Message);
                }
            });
        }

        //the masks of a folder: <layer name>.png for the layers that have one
        void ImportMasks() {
            builder.fileBrowser.LoadFolder(folder => {
                var set = Helper.elementManager.TerrainLayers;
                var masks = new Dictionary<int, string>();
                foreach (var layer in set.layers) {
                    var path = Path.Combine(folder, layer.name + ".png");
                    if (File.Exists(path)) masks[layer.id] = path;
                }
                if (masks.Count == 0) {
                    Error(SM.Get("HM_NO_MASKS").Replace("$FOLDER", folder));
                    return;
                }
                try {
                    History.UndoManager.Record(SM.Get("HM_IMPORT_MASKS"), () => Operations.TerrainFiles.ImportLayerMasks(Helper, masks));
                    Helper.elementManager.FlagAsChanged(true);
                } catch (IOException e) {
                    Error(e.Message);
                }
            });
        }

        public override void SetActive(bool active) {
            if (!PrepareActivation(active)) return;
            if (active) {
                importMax = CityGroundHelper.maxHeight;
                maxField.SetValue(importMax.ToString(System.Globalization.CultureInfo.InvariantCulture));
                minField.SetValue(importMin.ToString(System.Globalization.CultureInfo.InvariantCulture));
                fileField.SetValue(importFile);
                var canPaint = Operations.Terrain.CanPaint(Helper);
                masksLabel.SetActive(canPaint);
                importMasksButton.SetActive(canPaint);
                exportMasksButton.SetActive(canPaint);
            }
            base.SetActive(active);
        }
    }
}
