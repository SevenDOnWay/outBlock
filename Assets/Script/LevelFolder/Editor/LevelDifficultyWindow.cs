using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Assets.Script.LevelFolder.Evaluation;
using UnityEditor;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    // Tools > Level Difficulty: rates every LevelSO in the project and lists them by score.
    public class LevelDifficultyWindow : EditorWindow {

        [SerializeField] DifficultyWeights weights = new DifficultyWeights();
        [SerializeField] int maxStates = 200000;
        [SerializeField] List<LevelDifficultyResult> results = new List<LevelDifficultyResult>();
        [SerializeField] bool showWeights;

        readonly Dictionary<string, bool> expanded = new Dictionary<string, bool>();
        Vector2 scroll;
        SerializedObject serialized;

        [MenuItem("Tools/Level Difficulty")]
        public static void Open() => GetWindow<LevelDifficultyWindow>("Level Difficulty");

        // Shared by the LevelSO inspector button.
        public static LevelDifficultyResult EvaluateWithProgress(LevelSO level, DifficultyWeights weights, int maxStates) {
            try {
                return LevelEvaluator.Evaluate(level, weights, maxStates,
                    p => EditorUtility.DisplayCancelableProgressBar("Level Difficulty", $"Solving {level.name}…", p));
            } finally {
                EditorUtility.ClearProgressBar();
            }
        }

        void OnEnable() => serialized = new SerializedObject(this);

        void OnGUI() {
            serialized.Update();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Evaluate all levels", GUILayout.Height(26))) EvaluateAll();
            using (new EditorGUI.DisabledScope(!Selection.objects.OfType<LevelSO>().Any())) {
                if (GUILayout.Button("Evaluate selected", GUILayout.Height(26))) Evaluate(Selection.objects.OfType<LevelSO>());
            }
            using (new EditorGUI.DisabledScope(results.Count == 0)) {
                if (GUILayout.Button("Export CSV", GUILayout.Height(26), GUILayout.Width(90))) ExportCsv();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(maxStates)),
                new GUIContent("Max states", "Stop exploring after this many positions. Bigger = slower, but complete on bigger levels."));
            showWeights = EditorGUILayout.Foldout(showWeights, "Score weights", true);
            if (showWeights) {
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(serialized.FindProperty(nameof(weights)), GUIContent.none, true);
                if (EditorGUI.EndChangeCheck()) {
                    serialized.ApplyModifiedProperties();
                    foreach (var r in results) r.score = LevelEvaluator.Score(r, weights);
                    results.Sort(CompareByScore);
                }
            }
            serialized.ApplyModifiedProperties();

            EditorGUILayout.Space();
            if (results.Count == 0) {
                EditorGUILayout.HelpBox("Evaluate levels to see their difficulty here, hardest last.", MessageType.Info);
                return;
            }

            DrawHeader();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var r in results) DrawRow(r);
            EditorGUILayout.EndScrollView();
        }

        static readonly (string title, float width, string tip)[] Columns = {
            ("Level", 130, ""),
            ("Score", 50, "Weighted difficulty"),
            ("Moves", 46, "Shortest solution"),
            ("Forced", 46, "Moves with nothing to think about"),
            ("Obv.", 40, "Moves a greedy player would make anyway"),
            ("Decis.", 46, "Moves where the player has to choose"),
            ("Back", 40, "Counter-intuitive moves: the right move looks like a step backward"),
            ("Depth", 44, "Longest chain of moves that depend on each other"),
            ("Blocks", 46, "Distinct blocks that have to move"),
            ("Dead%", 46, "Share of reachable positions that can't be solved any more"),
            ("States", 60, "Reachable positions"),
        };

        static void DrawHeader() {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Space(14);
            foreach (var c in Columns) GUILayout.Label(new GUIContent(c.title, c.tip), EditorStyles.miniBoldLabel, GUILayout.Width(c.width));
            EditorGUILayout.EndHorizontal();
        }

        void DrawRow(LevelDifficultyResult r) {
            expanded.TryGetValue(r.levelName, out bool open);
            EditorGUILayout.BeginHorizontal();
            open = GUILayout.Toggle(open, GUIContent.none, EditorStyles.foldout, GUILayout.Width(14));
            expanded[r.levelName] = open;

            if (!r.solvable || !r.complete) {
                GUILayout.Label(r.levelName, GUILayout.Width(Columns[0].width));
                string text = !r.solvable && r.complete ? "UNSOLVABLE" : "Incomplete";
                if (r.optimalMoves >= 0) text += $" (shortest: {r.optimalMoves} moves)";
                GUILayout.Label(text, EditorStyles.boldLabel);
            } else {
                string[] cells = {
                    r.levelName, r.score.ToString("0.0"), r.optimalMoves.ToString(), r.forcedMoves.ToString(),
                    r.obviousMoves.ToString(), r.decisionMoves.ToString(), r.counterIntuitiveMoves.ToString(),
                    r.dependencyDepth.ToString(), r.blocksMoved.ToString(), (r.deadEndRatio * 100f).ToString("0"),
                    r.reachableStates.ToString("N0"),
                };
                for (int i = 0; i < cells.Length; i++) GUILayout.Label(cells[i], GUILayout.Width(Columns[i].width));
            }
            EditorGUILayout.EndHorizontal();

            if (open) DrawDetails(r);
        }

        public static void DrawDetails(LevelDifficultyResult r) {
            EditorGUI.indentLevel++;
            if (!string.IsNullOrEmpty(r.message)) EditorGUILayout.HelpBox(r.message, r.solvable ? MessageType.Warning : MessageType.Error);
            foreach (var w in r.warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (r.solvable && r.complete) {
                EditorGUILayout.LabelField($"Decision bits: {r.decisionBits:0.0}   Solved in {r.elapsedMs} ms", EditorStyles.miniLabel);
                for (int i = 0; i < r.solution.Count; i++) {
                    EditorGUILayout.LabelField($"{i + 1}. {r.solution[i]}", EditorStyles.miniLabel);
                }
            }
            EditorGUI.indentLevel--;
            EditorGUILayout.Space(4);
        }

        void EvaluateAll() {
            var levels = AssetDatabase.FindAssets("t:LevelSO")
                .Select(guid => AssetDatabase.LoadAssetAtPath<LevelSO>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(l => l != null);
            Evaluate(levels);
        }

        void Evaluate(IEnumerable<LevelSO> levels) {
            var list = levels.ToList();
            var fresh = new List<LevelDifficultyResult>();
            try {
                for (int i = 0; i < list.Count; i++) {
                    LevelSO level = list[i];
                    int done = i;
                    var r = LevelEvaluator.Evaluate(level, weights, maxStates, p =>
                        EditorUtility.DisplayCancelableProgressBar("Level Difficulty",
                            $"{level.name} ({done + 1}/{list.Count})", (done + p) / list.Count));
                    fresh.Add(r);
                    if (r.message == "Canceled.") break;
                }
            } finally {
                EditorUtility.ClearProgressBar();
            }

            // Re-evaluated levels replace their old rows.
            var names = new HashSet<string>(fresh.Select(r => r.levelName));
            results.RemoveAll(r => names.Contains(r.levelName));
            results.AddRange(fresh);
            results.Sort(CompareByScore);
        }

        // Easiest first; unsolvable and incomplete levels at the end.
        static int CompareByScore(LevelDifficultyResult a, LevelDifficultyResult b) {
            bool okA = a.solvable && a.complete, okB = b.solvable && b.complete;
            if (okA != okB) return okA ? -1 : 1;
            return a.score.CompareTo(b.score);
        }

        void ExportCsv() {
            string path = EditorUtility.SaveFilePanel("Export difficulty", "", "level_difficulty.csv", "csv");
            if (string.IsNullOrEmpty(path)) return;

            var sb = new StringBuilder();
            sb.AppendLine("level,solvable,complete,score,optimalMoves,forced,obvious,decision,counterIntuitive,decisionBits,dependencyDepth,blocksMoved,deadEndRatio,states,ms");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var r in results) {
                sb.AppendLine(string.Join(",", new[] {
                    r.levelName, r.solvable.ToString(), r.complete.ToString(), r.score.ToString("0.###", inv),
                    r.optimalMoves.ToString(), r.forcedMoves.ToString(), r.obviousMoves.ToString(), r.decisionMoves.ToString(),
                    r.counterIntuitiveMoves.ToString(), r.decisionBits.ToString("0.###", inv), r.dependencyDepth.ToString(),
                    r.blocksMoved.ToString(), r.deadEndRatio.ToString("0.####", inv), r.reachableStates.ToString(), r.elapsedMs.ToString(),
                }));
            }
            File.WriteAllText(path, sb.ToString());
            Debug.Log($"Level difficulty exported to {path}");
        }
    }
}
