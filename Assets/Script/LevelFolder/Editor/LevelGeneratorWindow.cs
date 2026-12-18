using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Assets.Script.LevelFolder.Evaluation;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    // Tools > Generate Levels: make any number of levels, each with its own target difficulty, board and
    // feature blocks. "Fill" builds the list for you: N levels whose target score grows step by step,
    // with the board and features moving from the Easiest setup to the Hardest one.
    public class LevelGeneratorWindow : EditorWindow {

        const string PrefsKey = "outBlock.LevelGeneratorWindow";

        [Serializable]
        class Settings {
            public string folder = "Assets/Levels";
            public DifficultyWeights weights = new DifficultyWeights();
            public int maxStates = 150000;
            public int seed;
            public bool overwrite;

            public int fillCount = 3;
            public int fillFirstNumber = 2;
            public float fillStartScore = 6f;
            public float fillGrowth = 1.5f;
            public LevelSpec easiest = new LevelSpec { rows = 6, cols = 6, colors = 4, blocksMin = 5, blocksMax = 6, walls = 4 };
            public LevelSpec hardest = new LevelSpec { rows = 7, cols = 7, colors = 5, blocksMin = 7, blocksMax = 8, walls = 5, searchSeconds = 120f };

            // What the list's + button adds. Its number and target are worked out from the level above it.
            public LevelSpec newLevel = new LevelSpec();

            public List<LevelSpec> levels = new List<LevelSpec>();
        }

        [SerializeField] Settings settings = new Settings();
        [SerializeField] List<string> lastReport = new List<string>();
        [SerializeField] bool showFill = true, showAdvanced, showTemplate;

        SerializedObject serialized;
        ReorderableList levelList;
        Vector2 scroll;

        [MenuItem("Tools/Generate Levels")]
        static void Open() => GetWindow<LevelGeneratorWindow>("Level Generator");

        void OnEnable() {
            string json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) {
                try { JsonUtility.FromJsonOverwrite(json, settings); } catch (ArgumentException) { }
            }
            if (settings.levels.Count == 0) settings.fillFirstNumber = NextFreeNumber();
            serialized = new SerializedObject(this);
            levelList = BuildLevelList();
        }

        // Like the default list, except + adds a level from the template instead of copying the last one.
        ReorderableList BuildLevelList() {
            SerializedProperty levels = serialized.FindProperty(nameof(settings)).FindPropertyRelative(nameof(Settings.levels));
            var list = new ReorderableList(serialized, levels, true, true, true, true);
            list.drawHeaderCallback = rect => EditorGUI.LabelField(rect, $"Levels ({levels.arraySize})");
            list.elementHeightCallback = i => EditorGUI.GetPropertyHeight(levels.GetArrayElementAtIndex(i), true) + 4f;
            list.drawElementCallback = (rect, i, active, focused) => {
                SerializedProperty element = levels.GetArrayElementAtIndex(i);
                rect.xMin += 10f; // room for the foldout arrow
                rect.y += 2f;
                EditorGUI.PropertyField(rect, element, new GUIContent(element.FindPropertyRelative(nameof(LevelSpec.label)).stringValue), true);
            };
            list.onAddCallback = _ => AddFromTemplate();
            return list;
        }

        // Draws a class field's fields without its own foldout, leaving out the ones named in skip.
        static void DrawChildren(SerializedProperty property, params string[] skip) {
            SerializedProperty child = property.Copy();
            SerializedProperty end = property.GetEndProperty();
            bool enter = true;
            while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end)) {
                enter = false;
                if (!skip.Contains(child.name)) EditorGUILayout.PropertyField(child, true);
            }
        }

        void AddFromTemplate() {
            serialized.ApplyModifiedProperties();
            Undo.RecordObject(this, "Add level");
            LevelSpec spec = settings.newLevel.Clone();
            LevelSpec above = settings.levels.LastOrDefault();
            if (above != null) {
                spec.levelNumber = above.levelNumber + 1;
                spec.targetScore = (float)Math.Round(above.targetScore * settings.fillGrowth, 1);
            } else {
                spec.levelNumber = NextFreeNumber();
            }
            spec.label = $"Level {spec.levelNumber} · target {spec.targetScore:0.0}";
            settings.levels.Add(spec);
            serialized.Update();
        }

        void OnDisable() => EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(settings));

        void OnGUI() {
            foreach (var spec in settings.levels) spec.label = $"Level {spec.levelNumber} · target {spec.targetScore:0.0}";
            serialized.Update();
            SerializedProperty s = serialized.FindProperty(nameof(settings));
            EditorGUIUtility.labelWidth = Mathf.Max(170f, position.width * 0.4f);
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.folder)),
                new GUIContent("Save to", "Levels are written as <folder>/Level_NNN.asset."));
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.overwrite)),
                new GUIContent("Overwrite existing", "Replace a level file that already has that number. Off: those levels are skipped."));

            showAdvanced = EditorGUILayout.Foldout(showAdvanced, "Rating", true);
            if (showAdvanced) {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.maxStates)),
                    new GUIContent("Max states", "Boards needing more positions than this are skipped as too open to rate."));
                EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.seed)),
                    new GUIContent("Seed", "Same seed and settings give the same boards (search time permitting)."));
                EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.weights)), new GUIContent("Score weights"), true);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6);
            showFill = EditorGUILayout.Foldout(showFill, "Fill the list", true);
            if (showFill) DrawFill(s);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Levels to generate", EditorStyles.boldLabel);
            showTemplate = EditorGUILayout.Foldout(showTemplate, new GUIContent("New level template",
                "What + adds. The number follows the last level in the list, and the target is its target × " +
                "\"Score × per level\" (the template's own target is used for the first level)."), true);
            if (showTemplate) {
                EditorGUI.indentLevel++;
                DrawChildren(s.FindPropertyRelative(nameof(Settings.newLevel)), nameof(LevelSpec.levelNumber));
                EditorGUI.indentLevel--;
            }
            levelList.DoLayoutList();

            serialized.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            using (new EditorGUI.DisabledScope(settings.levels.Count == 0)) {
                if (GUILayout.Button($"Generate {settings.levels.Count} level(s)", GUILayout.Height(30))) Generate();
            }

            if (lastReport.Count > 0) {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Last run", EditorStyles.boldLabel);
                foreach (var line in lastReport) EditorGUILayout.HelpBox(line, line.StartsWith("✗") ? MessageType.Warning : MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawFill(SerializedProperty s) {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.fillCount)), new GUIContent("How many levels"));
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.fillFirstNumber)), new GUIContent("First level number"));
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.fillStartScore)),
                new GUIContent("First target score", "Level 1 rates about 4.2; open Tools > Level Difficulty to compare."));
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.fillGrowth)),
                new GUIContent("Score × per level", "Each level's target is the previous one times this (1.5 = 50% harder each level)."));
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.easiest)), new GUIContent("Easiest setup (first level)"), true);
            EditorGUILayout.PropertyField(s.FindPropertyRelative(nameof(Settings.hardest)), new GUIContent("Hardest setup (last level)"), true);
            serialized.ApplyModifiedProperties();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Continue after last level",
                    "Rates the highest-numbered level in the folder and starts the list right after it, one step harder."))) {
                ContinueAfterLastLevel();
            }
            if (GUILayout.Button("Fill list")) Fill();
            EditorGUILayout.EndHorizontal();
            EditorGUI.indentLevel--;
        }

        void ContinueAfterLastLevel() {
            LevelSO last = LoadLevels().OrderByDescending(l => l.levelNumber).FirstOrDefault();
            if (last == null) {
                ShowNotification(new GUIContent("No levels in the folder yet."));
                return;
            }
            var r = LevelDifficultyWindow.EvaluateWithProgress(last, settings.weights, Mathf.Max(settings.maxStates, 1000000));
            if (!r.solvable || !r.complete) {
                ShowNotification(new GUIContent($"Couldn't rate {last.name}: {r.message}"));
                return;
            }
            Undo.RecordObject(this, "Continue after last level");
            settings.fillFirstNumber = last.levelNumber + 1;
            settings.fillStartScore = (float)Math.Round(r.score * settings.fillGrowth, 1);
            serialized.Update();
            ShowNotification(new GUIContent($"{last.name} rates {r.score:0.0}: next target {settings.fillStartScore:0.0}"));
        }

        void Fill() {
            Undo.RecordObject(this, "Fill level list");
            settings.levels.Clear();
            int count = Mathf.Max(1, settings.fillCount);
            for (int i = 0; i < count; i++) {
                float t = count == 1 ? 0f : (float)i / (count - 1);
                LevelSpec spec = Lerp(settings.easiest, settings.hardest, t);
                spec.levelNumber = settings.fillFirstNumber + i;
                spec.targetScore = (float)Math.Round(settings.fillStartScore * Mathf.Pow(settings.fillGrowth, i), 1);
                settings.levels.Add(spec);
            }
            serialized.Update();
        }

        static LevelSpec Lerp(LevelSpec a, LevelSpec b, float t) {
            int I(int x, int y) => Mathf.RoundToInt(Mathf.Lerp(x, y, t));
            var spec = a.Clone();
            spec.tolerance = Mathf.Lerp(a.tolerance, b.tolerance, t);
            spec.rows = I(a.rows, b.rows);
            spec.cols = I(a.cols, b.cols);
            spec.colors = I(a.colors, b.colors);
            spec.blocksMin = I(a.blocksMin, b.blocksMin);
            spec.blocksMax = I(a.blocksMax, b.blocksMax);
            spec.walls = I(a.walls, b.walls);
            spec.searchSeconds = Mathf.Lerp(a.searchSeconds, b.searchSeconds, t);
            GeneratedFeatures fa = a.features, fb = b.features, f = spec.features;
            f.locked = I(fa.locked, fb.locked);
            f.lockExitsMin = I(fa.lockExitsMin, fb.lockExitsMin);
            f.lockExitsMax = I(fa.lockExitsMax, fb.lockExitsMax);
            f.covered = I(fa.covered, fb.covered);
            f.coverMovesMin = I(fa.coverMovesMin, fb.coverMovesMin);
            f.coverMovesMax = I(fa.coverMovesMax, fb.coverMovesMax);
            f.stacked = I(fa.stacked, fb.stacked);
            f.stackLayersMin = I(fa.stackLayersMin, fb.stackLayersMin);
            f.stackLayersMax = I(fa.stackLayersMax, fb.stackLayersMax);
            f.lockedDoors = I(fa.lockedDoors, fb.lockedDoors);
            f.doorExitsMin = I(fa.doorExitsMin, fb.doorExitsMin);
            f.doorExitsMax = I(fa.doorExitsMax, fb.doorExitsMax);
            f.keyDoors = I(fa.keyDoors, fb.keyDoors);
            return spec;
        }

        void Generate() {
            var report = new List<string>();
            var log = new StringBuilder("LevelGenerator:\n");
            var specs = settings.levels.ToList();
            try {
                for (int i = 0; i < specs.Count; i++) {
                    LevelSpec spec = specs[i];
                    string path = $"{settings.folder}/Level_{spec.levelNumber:000}.asset";
                    if (!settings.overwrite && AssetDatabase.LoadAssetAtPath<LevelSO>(path) != null) {
                        report.Add($"✗ Level {spec.levelNumber}: {path} already exists (turn on Overwrite existing to replace it).");
                        continue;
                    }

                    int index = i;
                    var level = LevelGenerator.Search(spec, settings.weights, settings.maxStates, settings.seed, out var stats,
                        (p, status) => EditorUtility.DisplayCancelableProgressBar("Level Generator",
                            $"({index + 1}/{specs.Count}) {status}", (index + p) / specs.Count));

                    if (level == null) {
                        report.Add($"✗ Level {spec.levelNumber}: no solvable board found. {stats}. " +
                                   "Try more search time, fewer walls or blocks, or fewer features.");
                    } else {
                        LevelGenerator.Save(settings.folder, spec.levelNumber, level);
                        var r = level.result;
                        string mark = stats.hit ? "✓" : "✗";
                        string note = stats.hit ? "" : $" — closest found; outside ±{spec.tolerance:P0}";
                        report.Add($"{mark} Level {spec.levelNumber}: score {r.score:0.0} (target {spec.targetScore:0.0}){note}. " +
                                   $"{spec.rows}x{spec.cols}, {level.blocks.Count} blocks{FeatureSummary(level)}, {r.optimalMoves} moves, " +
                                   $"{r.decisionMoves} decisions, {r.counterIntuitiveMoves} counter-intuitive, chain {r.dependencyDepth}. {stats}.");
                        log.AppendLine(report[report.Count - 1]);
                        for (int k = 0; k < r.solution.Count; k++) log.AppendLine($"    {k + 1}. {r.solution[k]}");
                    }
                    if (stats.canceled) {
                        report.Add("✗ Canceled.");
                        break;
                    }
                }
            } finally {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }
            lastReport = report;
            Debug.Log(log.ToString() + string.Join("\n", report.Where(l => l.StartsWith("✗"))));
            Repaint();
        }

        static string FeatureSummary(GeneratedLevel level) {
            var names = level.blocks.SelectMany(b => b.features).Where(f => f != null)
                                    .GroupBy(f => f.GetType().Name.Replace("FeatureData", ""))
                                    .Select(g => $"{g.Count()} {g.Key}").ToList();
            int lockedDoors = level.doors.Count(d => d.exitsToUnlock > 0), keyDoors = level.doors.Count(d => d.keyId > 0);
            if (lockedDoors > 0) names.Add($"{lockedDoors} locked door(s)");
            if (keyDoors > 0) names.Add($"{keyDoors} key door(s)");
            string list = string.Join(", ", names);
            return list.Length > 0 ? $" ({list})" : "";
        }

        IEnumerable<LevelSO> LoadLevels() =>
            AssetDatabase.FindAssets("t:LevelSO", new[] { settings.folder })
                         .Select(g => AssetDatabase.LoadAssetAtPath<LevelSO>(AssetDatabase.GUIDToAssetPath(g)))
                         .Where(l => l != null);

        int NextFreeNumber() {
            var levels = LoadLevels().ToList();
            return levels.Count == 0 ? 1 : levels.Max(l => l.levelNumber) + 1;
        }
    }
}
