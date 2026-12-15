using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    [CustomEditor(typeof(LevelSO))]
    public class LevelSOEditor : UnityEditor.Editor {

        const float CellSize = 30f;
        static readonly string[] TileBrushNames = Enum.GetNames(typeof(TileTypeId));

        SerializedProperty levelNumberProp;
        SerializedProperty maxRowsProp;
        SerializedProperty maxColsProp;
        SerializedProperty tilesProp;
        SerializedProperty blockMapProp;
        SerializedProperty blocksProp;
        SerializedProperty doorsProp;

        int tileBrush = (int)TileTypeId.Floor;
        int blockBrush = 1; // 0 = erase
        List<string> validationErrors; // null until Validate is pressed

        void OnEnable() {
            levelNumberProp = serializedObject.FindProperty("levelNumber");
            maxRowsProp = serializedObject.FindProperty("maxRows");
            maxColsProp = serializedObject.FindProperty("maxCols");
            tilesProp = serializedObject.FindProperty("tiles");
            blockMapProp = serializedObject.FindProperty("blockMap");
            blocksProp = serializedObject.FindProperty("blocks");
            doorsProp = serializedObject.FindProperty("doors");
        }

        public override void OnInspectorGUI() {
            serializedObject.Update();

            EditorGUILayout.PropertyField(levelNumberProp);

            int oldRows = maxRowsProp.intValue;
            int oldCols = maxColsProp.intValue;
            EditorGUILayout.PropertyField(maxRowsProp);
            EditorGUILayout.PropertyField(maxColsProp);
            int rows = Mathf.Max(0, maxRowsProp.intValue);
            int cols = Mathf.Max(0, maxColsProp.intValue);
            maxRowsProp.intValue = rows;
            maxColsProp.intValue = cols;

            // Keep painted cells in place when the grid is resized, instead of letting them shift rows.
            ResizeGrid(tilesProp, oldRows, oldCols, rows, cols, (int)TileTypeId.Floor);
            ResizeGrid(blockMapProp, oldRows, oldCols, rows, cols, 0);

            if (rows > 0 && cols > 0) {
                DrawTileGrid(rows, cols);
                DrawBlockGrid(rows, cols);
            } else {
                EditorGUILayout.HelpBox("Set Max Rows and Max Cols > 0 to edit the board.", MessageType.Info);
            }

            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(blocksProp, true);
            EditorGUILayout.PropertyField(doorsProp, true);

            DrawPropertiesExcluding(serializedObject, "m_Script", "levelNumber", "maxRows", "maxCols",
                                    "tiles", "blockMap", "blocks", "doors");

            serializedObject.ApplyModifiedProperties();

            DrawValidation();
        }

        static void ResizeGrid(SerializedProperty prop, int oldRows, int oldCols, int rows, int cols, int fill) {
            int targetSize = rows * cols;
            bool sameShape = oldRows == rows && oldCols == cols;
            if (sameShape && prop.arraySize == targetSize) return;

            var old = new int[prop.arraySize];
            for (int i = 0; i < old.Length; i++) old[i] = prop.GetArrayElementAtIndex(i).intValue;

            // A fresh asset or a mismatched array has no reliable old shape: just fill it.
            bool oldShapeValid = oldRows * oldCols == old.Length;
            prop.arraySize = targetSize;
            for (int r = 0; r < rows; r++) {
                for (int c = 0; c < cols; c++) {
                    int value = fill;
                    if (oldShapeValid && r < oldRows && c < oldCols) value = old[r * oldCols + c];
                    prop.GetArrayElementAtIndex(r * cols + c).intValue = value;
                }
            }
        }

        void DrawTileGrid(int rows, int cols) {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Tiles", EditorStyles.boldLabel);
            tileBrush = GUILayout.Toolbar(tileBrush, TileBrushNames);

            if (GUILayout.Button("Fill all with brush", GUILayout.Width(140))) {
                for (int i = 0; i < tilesProp.arraySize; i++) tilesProp.GetArrayElementAtIndex(i).intValue = tileBrush;
            }

            Color oldBg = GUI.backgroundColor;
            for (int r = 0; r < rows; r++) {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < cols; c++) {
                    SerializedProperty cell = tilesProp.GetArrayElementAtIndex(r * cols + c);
                    var type = (TileTypeId)cell.intValue;
                    GUI.backgroundColor = TileColor(type);
                    if (GUILayout.Button(TileLabel(type), GUILayout.Width(CellSize), GUILayout.Height(CellSize))) {
                        cell.intValue = tileBrush;
                        if (tileBrush != (int)TileTypeId.Floor) {
                            blockMapProp.GetArrayElementAtIndex(r * cols + c).intValue = 0;
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            GUI.backgroundColor = oldBg;
        }

        void DrawBlockGrid(int rows, int cols) {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Blocks", EditorStyles.boldLabel);

            var level = (LevelSO)target;
            var ids = new List<int> { 0 };
            var names = new List<string> { "Erase" };
            foreach (var block in level.blocks) {
                if (block.id <= 0 || ids.Contains(block.id)) continue;
                ids.Add(block.id);
                names.Add($"{block.id} {block.color}");
            }

            int brushIndex = Mathf.Max(0, ids.IndexOf(blockBrush));
            EditorGUILayout.BeginHorizontal();
            brushIndex = EditorGUILayout.Popup("Brush", brushIndex, names.ToArray());
            if (GUILayout.Button("+ New block", GUILayout.Width(90))) {
                brushIndex = AddBlock(ids, names);
            }
            EditorGUILayout.EndHorizontal();
            blockBrush = ids[Mathf.Clamp(brushIndex, 0, ids.Count - 1)];

            if (ids.Count == 1) {
                EditorGUILayout.HelpBox("Add a block, then click floor cells to paint it.", MessageType.Info);
            }

            Color oldBg = GUI.backgroundColor;
            for (int r = 0; r < rows; r++) {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < cols; c++) {
                    int index = r * cols + c;
                    bool isFloor = tilesProp.GetArrayElementAtIndex(index).intValue == (int)TileTypeId.Floor;
                    SerializedProperty cell = blockMapProp.GetArrayElementAtIndex(index);

                    if (!isFloor) {
                        GUI.backgroundColor = oldBg;
                        using (new EditorGUI.DisabledScope(true)) {
                            GUILayout.Button("", GUILayout.Width(CellSize), GUILayout.Height(CellSize));
                        }
                        continue;
                    }

                    int id = cell.intValue;
                    BlockData data = id > 0 ? FindBlock(level, id) : null;
                    GUI.backgroundColor = data != null ? BlockColorPalette.ToColor(data.color) : Color.white;
                    string label = id > 0 ? id.ToString() : "";
                    if (GUILayout.Button(label, GUILayout.Width(CellSize), GUILayout.Height(CellSize))) {
                        cell.intValue = id == blockBrush ? 0 : blockBrush; // clicking a cell with the same block clears it
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            GUI.backgroundColor = oldBg;
        }

        int AddBlock(List<int> ids, List<string> names) {
            int nextId = 1;
            foreach (int id in ids) nextId = Mathf.Max(nextId, id + 1);

            var colors = (BlockColor[])Enum.GetValues(typeof(BlockColor));
            BlockColor color = colors[1 + (nextId - 1) % (colors.Length - 1)]; // skip None

            int i = blocksProp.arraySize;
            blocksProp.InsertArrayElementAtIndex(i);
            SerializedProperty entry = blocksProp.GetArrayElementAtIndex(i);
            entry.FindPropertyRelative("id").intValue = nextId;
            entry.FindPropertyRelative("color").intValue = (int)color;
            entry.FindPropertyRelative("draggable").boolValue = true;

            ids.Add(nextId);
            names.Add($"{nextId} {color}");
            return ids.Count - 1;
        }

        void DrawValidation() {
            EditorGUILayout.Space();
            if (GUILayout.Button("Validate", GUILayout.Height(24))) {
                validationErrors = Validate((LevelSO)target);
            }

            if (validationErrors == null) return;
            if (validationErrors.Count == 0) {
                EditorGUILayout.HelpBox("Level is valid.", MessageType.Info);
            } else {
                EditorGUILayout.HelpBox(string.Join("\n", validationErrors), MessageType.Warning);
            }
        }

        // Problems that would make the level unbuildable or unplayable. Empty list = OK.
        static List<string> Validate(LevelSO level) {
            var errors = new List<string>();
            int rows = level.maxRows;
            int cols = level.maxCols;
            int size = rows * cols;
            if (level.tiles == null || level.tiles.Length != size) errors.Add("Tile array size doesn't match rows x cols.");
            if (level.blockMap == null || level.blockMap.Length != size) errors.Add("Block map size doesn't match rows x cols.");
            if (errors.Count > 0) return errors;

            var seenIds = new HashSet<int>();
            foreach (var block in level.blocks) {
                if (block.id <= 0) errors.Add($"Block id {block.id} must be > 0.");
                else if (!seenIds.Add(block.id)) errors.Add($"Duplicate block id {block.id}.");
            }

            // Cells (x = col, y = row) per painted block id.
            var cellsById = new Dictionary<int, List<Vector2Int>>();
            for (int r = 0; r < rows; r++) {
                for (int c = 0; c < cols; c++) {
                    int id = level.blockMap[r * cols + c];
                    if (id <= 0) continue;
                    if (!cellsById.TryGetValue(id, out var cells)) {
                        cells = new List<Vector2Int>();
                        cellsById[id] = cells;
                    }
                    cells.Add(new Vector2Int(c, r));
                }
            }

            foreach (var pair in cellsById) {
                if (FindBlock(level, pair.Key) == null) errors.Add($"Block {pair.Key} is painted but has no entry in Blocks.");
                foreach (var cell in pair.Value) {
                    if (level.tiles[cell.y * cols + cell.x] != (int)TileTypeId.Floor) {
                        errors.Add($"Block {pair.Key} covers ({cell.y}, {cell.x}), which isn't a floor tile.");
                    }
                }
                if (!IsConnected(pair.Value)) errors.Add($"Block {pair.Key} is split into separate pieces.");
            }
            foreach (var block in level.blocks) {
                if (block.id > 0 && !cellsById.ContainsKey(block.id)) errors.Add($"Block {block.id} has no painted cells.");
            }

            for (int i = 0; i < level.doors.Count; i++) {
                var door = level.doors[i];
                int edgeLength = door.side == BoardSide.Top || door.side == BoardSide.Bottom ? cols : rows;
                if (door.length < 1 || door.start < 0 || door.start + door.length > edgeLength) {
                    errors.Add($"Door {i} ({door.side}) runs off the board edge.");
                }
            }
            return errors;
        }

        static bool IsConnected(List<Vector2Int> cells) {
            if (cells.Count <= 1) return true;
            var remaining = new HashSet<Vector2Int>(cells);
            var stack = new Stack<Vector2Int>();
            stack.Push(cells[0]);
            remaining.Remove(cells[0]);
            while (stack.Count > 0) {
                var cell = stack.Pop();
                foreach (var dir in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right }) {
                    if (remaining.Remove(cell + dir)) stack.Push(cell + dir);
                }
            }
            return remaining.Count == 0;
        }

        static BlockData FindBlock(LevelSO level, int id) {
            foreach (var block in level.blocks) {
                if (block.id == id) return block;
            }
            return null;
        }

        static Color TileColor(TileTypeId type) {
            switch (type) {
                case TileTypeId.Floor: return new Color(0.85f, 0.85f, 0.85f);
                case TileTypeId.Wall: return new Color(0.3f, 0.3f, 0.3f);
                default: return new Color(0.55f, 0.55f, 0.55f, 0.4f);
            }
        }

        static string TileLabel(TileTypeId type) {
            switch (type) {
                case TileTypeId.Floor: return "";
                case TileTypeId.Wall: return "W";
                default: return "·";
            }
        }
    }
}
