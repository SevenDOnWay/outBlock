using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Script.Features;
using Assets.Script.Helper;
using UnityEditor;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    [CustomEditor(typeof(LevelSO))]
    public class LevelSOEditor : UnityEditor.Editor {

        const float CellSize = 34f;
        static readonly string[] TileBrushNames = Enum.GetNames(typeof(TileTypeId));

        // Every concrete feature class in the project. New ones show up in "Add Feature" without editing this file.
        static readonly List<Type> FeatureTypes = TypeCache.GetTypesDerivedFrom<BlockFeatureData>()
            .Where(t => !t.IsAbstract && !t.IsGenericType && t.IsDefined(typeof(SerializableAttribute), false)
                        && t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.Name)
            .ToList();

        GUIStyle cellStyle;

        SerializedProperty levelNumberProp;
        SerializedProperty maxRowsProp;
        SerializedProperty maxColsProp;
        SerializedProperty tilesProp;
        SerializedProperty blockMapProp;
        SerializedProperty blocksProp;
        SerializedProperty doorsProp;

        int tileBrush = (int)TileTypeId.Floor;
        int blockBrush = 1; // 0 = erase
        // Positions the solver may visit before giving up. Levels with many loose 1x1 blocks need a lot.
        const int MaxStates = 2000000;

        List<string> validationErrors; // null until Validate is pressed
        Evaluation.LevelDifficultyResult difficulty; // null until Evaluate difficulty is pressed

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
            EditorGUILayout.PropertyField(serializedObject.FindProperty("timeLimit"), new GUIContent("Time Limit (s)"));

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

            DrawBlockList();
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(doorsProp, true);

            DrawPropertiesExcluding(serializedObject, "m_Script", "levelNumber", "timeLimit", "maxRows", "maxCols",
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

            if (cellStyle == null) {
                cellStyle = new GUIStyle(GUI.skin.button) {
                    fontSize = 9,
                    padding = new RectOffset(1, 1, 1, 1),
                    alignment = TextAnchor.MiddleCenter,
                    clipping = TextClipping.Clip,
                };
            }

            var badgedIds = new HashSet<int>(); // badges go on each block's first cell only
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
                    var content = new GUIContent(id > 0 ? id.ToString() : "");
                    if (data != null) {
                        content.tooltip = FeatureSummary(data);
                        string badges = Badges(data);
                        if (badges.Length > 0 && badgedIds.Add(id)) content.text += "\n" + badges;
                    }
                    if (GUILayout.Button(content, cellStyle, GUILayout.Width(CellSize), GUILayout.Height(CellSize))) {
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
            // Inserting copies the previous entry; a new block starts plain.
            entry.FindPropertyRelative("features").ClearArray();

            ids.Add(nextId);
            names.Add($"{nextId} {color}");
            return ids.Count - 1;
        }

        // One box per block: id, color, remove, then its features and an "Add Feature" menu.
        void DrawBlockList() {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Block settings", EditorStyles.boldLabel);
            if (blocksProp.arraySize == 0) {
                EditorGUILayout.HelpBox("No blocks yet. Use \"+ New block\" above.", MessageType.None);
                return;
            }

            int removeBlock = -1;
            for (int i = 0; i < blocksProp.arraySize; i++) {
                SerializedProperty entry = blocksProp.GetArrayElementAtIndex(i);
                SerializedProperty idProp = entry.FindPropertyRelative("id");
                SerializedProperty colorProp = entry.FindPropertyRelative("color");
                SerializedProperty featuresProp = entry.FindPropertyRelative("features");

                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.BeginHorizontal();
                Color oldBg = GUI.backgroundColor;
                GUI.backgroundColor = BlockColorPalette.ToColor((BlockColor)colorProp.intValue);
                GUILayout.Box(GUIContent.none, GUILayout.Width(16), GUILayout.Height(16));
                GUI.backgroundColor = oldBg;
                float oldLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 20;
                EditorGUILayout.PropertyField(idProp, new GUIContent("Id"), GUILayout.Width(70));
                EditorGUIUtility.labelWidth = 40;
                EditorGUILayout.PropertyField(colorProp, new GUIContent("Color"));
                EditorGUIUtility.labelWidth = oldLabelWidth;
                if (GUILayout.Button(new GUIContent("✕", "Remove this block and erase its painted cells"), GUILayout.Width(22))) {
                    removeBlock = i;
                }
                EditorGUILayout.EndHorizontal();

                int removeFeature = -1;
                EditorGUI.indentLevel++;
                for (int j = 0; j < featuresProp.arraySize; j++) {
                    SerializedProperty featureProp = featuresProp.GetArrayElementAtIndex(j);
                    object feature = featureProp.managedReferenceValue;
                    EditorGUILayout.BeginHorizontal();
                    if (feature == null) {
                        EditorGUILayout.HelpBox("Missing feature: its class was renamed or deleted.", MessageType.Warning);
                    } else {
                        EditorGUILayout.PropertyField(featureProp, new GUIContent(FeatureName(feature.GetType())), true);
                    }
                    if (GUILayout.Button(new GUIContent("✕", "Remove this feature"), GUILayout.Width(22))) removeFeature = j;
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUI.indentLevel--;

                if (removeFeature >= 0) featuresProp.DeleteArrayElementAtIndex(removeFeature);

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Add Feature ▾", EditorStyles.miniPullDown, GUILayout.Width(110))) {
                    ShowAddFeatureMenu(i, featuresProp);
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.EndVertical();
            }

            if (removeBlock >= 0) RemoveBlock(removeBlock);
        }

        void RemoveBlock(int index) {
            int id = blocksProp.GetArrayElementAtIndex(index).FindPropertyRelative("id").intValue;
            blocksProp.DeleteArrayElementAtIndex(index);
            for (int i = 0; i < blockMapProp.arraySize; i++) {
                SerializedProperty cell = blockMapProp.GetArrayElementAtIndex(i);
                if (cell.intValue == id) cell.intValue = 0;
            }
        }

        // One entry per feature class; ones the block already has are greyed out (a block has each at most once).
        void ShowAddFeatureMenu(int blockIndex, SerializedProperty featuresProp) {
            var present = new HashSet<Type>();
            for (int j = 0; j < featuresProp.arraySize; j++) {
                object value = featuresProp.GetArrayElementAtIndex(j).managedReferenceValue;
                if (value != null) present.Add(value.GetType());
            }

            var menu = new GenericMenu();
            foreach (Type type in FeatureTypes) {
                var label = new GUIContent(FeatureName(type));
                if (present.Contains(type)) {
                    menu.AddDisabledItem(label, true);
                } else {
                    menu.AddItem(label, false, () => AddFeature(blockIndex, type));
                }
            }
            if (FeatureTypes.Count == 0) menu.AddDisabledItem(new GUIContent("No feature classes found"));
            menu.ShowAsContext();
        }

        // Runs from the menu callback, outside OnInspectorGUI, so it refreshes and applies on its own.
        void AddFeature(int blockIndex, Type type) {
            serializedObject.Update();
            if (blockIndex >= blocksProp.arraySize) return;
            SerializedProperty features = blocksProp.GetArrayElementAtIndex(blockIndex).FindPropertyRelative("features");
            int k = features.arraySize;
            features.InsertArrayElementAtIndex(k);
            features.GetArrayElementAtIndex(k).managedReferenceValue = Activator.CreateInstance(type);
            serializedObject.ApplyModifiedProperties();
        }

        // "LockFeatureData" -> "Lock"
        static string FeatureName(Type type) {
            string name = type.Name;
            foreach (string suffix in new[] { "FeatureData", "Data", "Feature" }) {
                if (name.Length > suffix.Length && name.EndsWith(suffix)) {
                    name = name.Substring(0, name.Length - suffix.Length);
                    break;
                }
            }
            return ObjectNames.NicifyVariableName(name);
        }

        static string Badges(BlockData block) {
            if (block.features == null) return "";
            return string.Concat(block.features.Where(f => f != null).Select(f => f.EditorBadge));
        }

        static string FeatureSummary(BlockData block) {
            if (block.features == null || block.features.Count == 0) return $"Block {block.id}";
            var names = block.features.Select(f => f == null ? "Missing" : $"{FeatureName(f.GetType())} ({f.EditorBadge})");
            return $"Block {block.id}: " + string.Join(", ", names);
        }

        void DrawValidation() {
            EditorGUILayout.Space();
            if (GUILayout.Button("Validate", GUILayout.Height(24))) {
                var level = (LevelSO)target;
                validationErrors = Validate(level);
                // The rule checks can't see the board layout: a locked block standing in the way of the blocks it
                // waits for passes them. Only a search over the real moves can tell, so run it once the rules pass.
                if (validationErrors.Count == 0) {
                    difficulty = LevelDifficultyWindow.EvaluateWithProgress(level, new Evaluation.DifficultyWeights(), MaxStates);
                    if (!difficulty.solvable) {
                        validationErrors.Add(difficulty.complete
                            ? "No solution: the blocks can never all leave the board. The rule checks pass, so the board " +
                              "layout is the problem, such as a locked block standing in the way of the blocks it waits for."
                            : $"Couldn't confirm a solution: {difficulty.message}");
                    }
                }
            }

            if (validationErrors != null) {
                if (validationErrors.Count == 0) {
                    EditorGUILayout.HelpBox("Level is valid.", MessageType.Info);
                } else {
                    EditorGUILayout.HelpBox(string.Join("\n", validationErrors), MessageType.Warning);
                }
            }

            DrawDifficulty();
        }

        void DrawDifficulty() {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Evaluate difficulty", GUILayout.Height(24))) {
                difficulty = LevelDifficultyWindow.EvaluateWithProgress((LevelSO)target, new Evaluation.DifficultyWeights(), MaxStates);
            }
            if (GUILayout.Button("All levels…", GUILayout.Height(24), GUILayout.Width(90))) LevelDifficultyWindow.Open();
            EditorGUILayout.EndHorizontal();

            if (difficulty == null) return;
            if (!difficulty.solvable || !difficulty.complete) {
                string text = difficulty.complete ? "No solution." : "Search incomplete.";
                if (difficulty.optimalMoves >= 0) text += $" Shortest solution: {difficulty.optimalMoves} moves.";
                EditorGUILayout.HelpBox(text, difficulty.solvable ? MessageType.Warning : MessageType.Error);
            } else {
                var r = difficulty;
                EditorGUILayout.HelpBox(
                    $"Score {r.score:0.0}  ·  {r.optimalMoves} moves: {r.forcedMoves} forced, {r.obviousMoves} obvious, " +
                    $"{r.decisionMoves} decisions, {r.counterIntuitiveMoves} counter-intuitive\n" +
                    $"Dependency depth {r.dependencyDepth}  ·  {r.blocksMoved} blocks move  ·  " +
                    $"dead ends {r.deadEndRatio * 100f:0}%  ·  {r.reachableStates:N0} positions",
                    MessageType.Info);
            }
            LevelDifficultyWindow.DrawDetails(difficulty);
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

                if (block.features == null) continue;
                var seenFeatures = new HashSet<Type>();
                foreach (var feature in block.features) {
                    if (feature == null) {
                        errors.Add($"Block {block.id} has a missing feature (its class was renamed or deleted).");
                        continue;
                    }
                    if (!seenFeatures.Add(feature.GetType())) {
                        errors.Add($"Block {block.id} has {FeatureName(feature.GetType())} more than once.");
                    }
                    feature.Validate(level, block, errors);
                }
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

            ValidateLockedDoors(level, cellsById.Keys, errors);
            return errors;
        }

        // Locked doors open after N blocks leave. Catch doors that can never open in time.
        static void ValidateLockedDoors(LevelSO level, IEnumerable<int> paintedIds, List<string> errors) {
            var doorColors = new HashSet<BlockColor>(level.doors.Where(d => d != null && d.color != BlockColor.None)
                                                                .Select(d => d.color));
            // Blocks that have to leave: painted, with a door of their real color.
            int leavers = paintedIds.Select(id => FindBlock(level, id))
                                    .Count(block => block != null && doorColors.Contains(block.color));

            for (int i = 0; i < level.doors.Count; i++) {
                var door = level.doors[i];
                if (door == null || door.exitsToUnlock <= 0) continue;
                if (door.exitsToUnlock >= leavers) {
                    errors.Add($"Door {i} ({door.side}) needs {door.exitsToUnlock} exits to unlock, " +
                               $"but only {leavers} block(s) can leave, so it never opens while it's needed.");
                }
            }

            ValidateExitOrder(level, paintedIds, errors);
            ValidateKeyDoors(level, paintedIds, errors);
        }

        // Plays out the order in which blocks can leave, ignoring the board layout (the evaluator handles that).
        // A block leaves once its Lock has seen enough other exits and every color it shows (its own, then each
        // Stack layer) has an open door. A door opens after its exitsToUnlock exits and, if it needs a key, once
        // the key's block has left. Exits and keys only ever add up, so letting every ready block go, round after
        // round, finds the most exits possible. Whatever is still waiting at the end can never leave.
        static void ValidateExitOrder(LevelSO level, IEnumerable<int> paintedIds, List<string> errors) {
            var doors = level.doors.Where(d => d != null && d.color != BlockColor.None).ToList();

            // Blocks that have to leave: painted, with a door for every color they show.
            var waiting = new List<BlockData>();
            foreach (int id in paintedIds) {
                BlockData block = FindBlock(level, id);
                if (block != null && ColorsShown(block).All(c => doors.Any(d => d.color == c))) waiting.Add(block);
            }

            int exits = 0;
            var keys = new HashSet<int>();
            bool progress = true;
            while (progress) {
                progress = false;
                for (int i = waiting.Count - 1; i >= 0; i--) {
                    BlockData block = waiting[i];
                    if (LockExits(block) > exits) continue;
                    if (!ColorsShown(block).All(c => doors.Any(d => d.color == c && IsOpen(d, exits, keys)))) continue;
                    waiting.RemoveAt(i);
                    exits++;
                    foreach (var key in block.features.OfType<KeyFeatureData>()) keys.Add(key.keyId);
                    progress = true;
                }
            }

            foreach (var block in waiting.OrderBy(b => b.id)) {
                var reasons = new List<string>();
                int lockExits = LockExits(block);
                if (lockExits > exits) reasons.Add($"its Lock needs {lockExits} other block(s) to leave first");
                foreach (var color in ColorsShown(block).Distinct()) {
                    var shut = doors.Where(d => d.color == color).ToList();
                    if (shut.Any(d => IsOpen(d, exits, keys))) continue;
                    var why = shut.Select(d => d.NeedsKey && !keys.Contains(d.keyId)
                                              ? (d.exitsToUnlock > exits ? $"{d.exitsToUnlock} exits and key {d.keyId}" : $"key {d.keyId}")
                                              : $"{d.exitsToUnlock} exits");
                    reasons.Add($"every {color} door stays shut (needs {string.Join(" / ", why)})");
                }
                errors.Add($"Block {block.id} can never leave: {string.Join(", and ", reasons)}, " +
                           $"but only {exits} block(s) can ever leave before it. Unsolvable.");
            }
        }

        static bool IsOpen(DoorData door, int exits, HashSet<int> keys) =>
            exits >= door.exitsToUnlock && (!door.NeedsKey || keys.Contains(door.keyId));

        static int LockExits(BlockData block) =>
            block.features?.OfType<LockFeatureData>().Select(l => l.exitsToUnlock).DefaultIfEmpty(0).Max() ?? 0;

        // The block's own color, then each Stack layer it peels to. It needs an open door for every one.
        static IEnumerable<BlockColor> ColorsShown(BlockData block) {
            yield return block.color;
            if (block.features == null) yield break;
            foreach (var stack in block.features.OfType<StackFeatureData>()) {
                foreach (var color in stack.layersBelow) {
                    if (color != BlockColor.None) yield return color;
                }
            }
        }

        // Key doors open when the block carrying their key leaves. That block has to exist and be able to leave.
        static void ValidateKeyDoors(LevelSO level, IEnumerable<int> paintedIds, List<string> errors) {
            var holders = new Dictionary<int, List<BlockData>>();
            foreach (int id in paintedIds) {
                BlockData block = FindBlock(level, id);
                if (block?.features == null) continue;
                foreach (var key in block.features.OfType<KeyFeatureData>()) {
                    if (!holders.TryGetValue(key.keyId, out var list)) holders[key.keyId] = list = new List<BlockData>();
                    list.Add(block);
                }
            }

            // One key opens one door: each key id belongs to exactly one block and one door.
            foreach (var pair in holders.Where(p => p.Value.Count > 1)) {
                errors.Add($"Key {pair.Key} is on {pair.Value.Count} blocks " +
                           $"({string.Join(", ", pair.Value.Select(b => b.id))}). Give each key its own id.");
            }
            foreach (var group in level.doors.Where(d => d != null && d.NeedsKey).GroupBy(d => d.keyId)
                                             .Where(g => g.Count() > 1)) {
                errors.Add($"Key {group.Key} is on {group.Count()} doors. One key opens one door: give each door its own id.");
            }

            for (int i = 0; i < level.doors.Count; i++) {
                var door = level.doors[i];
                if (door == null || !door.NeedsKey) continue;
                if (!holders.TryGetValue(door.keyId, out var keyBlocks)) {
                    errors.Add($"Door {i} ({door.side}) needs key {door.keyId}, but no block has a Key {door.keyId}. It never opens.");
                    continue;
                }
                foreach (var holder in keyBlocks) {
                    var exits = level.doors.Where(d => d != null && d.color == holder.color).ToList();
                    if (exits.Count == 0) {
                        errors.Add($"Block {holder.id} holds key {door.keyId} but has no {holder.color} door to leave through.");
                    } else if (exits.All(d => d.keyId == door.keyId)) {
                        errors.Add($"Block {holder.id} holds key {door.keyId}, but every {holder.color} door needs that " +
                                   "same key. The key is locked behind its own door.");
                    }
                }
            }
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
