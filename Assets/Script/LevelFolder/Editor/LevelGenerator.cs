using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Assets.Script.LevelFolder.Evaluation;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Assets.Script.LevelFolder.Editor {

    // Tools > Level Generator: builds random packed boards, rates each with LevelEvaluator and saves the
    // ones whose score climbs from the level before. Every block gets a door of its color, sized to fit it.
    public static class LevelGenerator {

        // One entry per level to make, easiest first. Score targets are multiples of the previous level's score.
        sealed class Plan {
            public int number;
            public int rows, cols;
            public int colors;
            public int blocksMin, blocksMax; // block count, picked per board
            public int walls;
            public float target;     // wanted score = previous score * target
            public float minStep;    // must beat the previous score by at least this factor
            public float seconds = 60f; // search time
        }

        static readonly Plan[] Plans = {
            // Interior walls turn the board into corridors: blocks get in each other's way without the
            // position count (and the evaluator's time) blowing up the way an open board does.
            new Plan { number = 2, rows = 6, cols = 6, colors = 4, blocksMin = 5, blocksMax = 6, walls = 4, target = 1.6f, minStep = 1.25f },
            new Plan { number = 3, rows = 7, cols = 6, colors = 5, blocksMin = 6, blocksMax = 7, walls = 5, target = 1.6f, minStep = 1.25f },
            new Plan { number = 4, rows = 7, cols = 7, colors = 5, blocksMin = 7, blocksMax = 8, walls = 4, target = 1.6f, minStep = 1.25f, seconds = 120f },
        };

        const string Folder = "Assets/Levels";
        const int MaxStates = 120000; // boards past this are too open to rate quickly; skip them

        // Shapes as (col, row) offsets; orientations are listed out since blocks never rotate in play.
        static readonly Vector2Int[][] Shapes = {
            new[] { V(0, 0), V(1, 0) },
            new[] { V(0, 0), V(0, 1) },
            new[] { V(0, 0), V(1, 0), V(2, 0) },
            new[] { V(0, 0), V(0, 1), V(0, 2) },
            new[] { V(0, 0), V(1, 0), V(0, 1), V(1, 1) },
            new[] { V(0, 0), V(0, 1), V(1, 1) },
            new[] { V(0, 0), V(1, 0), V(0, 1) },
            new[] { V(0, 0), V(1, 0), V(1, 1) },
            new[] { V(1, 0), V(0, 1), V(1, 1) },
            new[] { V(0, 0), V(0, 1), V(0, 2), V(1, 2) },
            new[] { V(0, 0), V(1, 0), V(2, 0), V(0, 1) },
            new[] { V(0, 0), V(1, 0), V(1, 1), V(1, 2) },
            new[] { V(2, 0), V(0, 1), V(1, 1), V(2, 1) },
            new[] { V(0, 0), V(1, 0), V(2, 0), V(3, 0) },
            new[] { V(0, 0), V(0, 1), V(0, 2), V(0, 3) },
        };

        static Vector2Int V(int x, int y) => new Vector2Int(x, y);

        sealed class Candidate {
            public int rows, cols;
            public int[] tiles, blockMap;
            public List<BlockData> blocks;
            public List<DoorData> doors;
            public LevelDifficultyResult result;
            public int seed;
        }

        [MenuItem("Tools/Level Generator/Generate Levels 2-4")]
        static void GenerateAll() {
            LevelSO first = LoadLevel(1);
            if (first == null) {
                Debug.LogError("LevelGenerator: level 1 not found; it sets the starting difficulty.");
                return;
            }
            var weights = new DifficultyWeights();
            var baseline = LevelEvaluator.Evaluate(first, weights, 1000000);
            if (!baseline.solvable || !baseline.complete) {
                Debug.LogError($"LevelGenerator: level 1 couldn't be rated ({baseline.message}).");
                return;
            }

            var report = new StringBuilder();
            report.AppendLine($"LevelGenerator: level 1 score {baseline.score:0.00} ({baseline.optimalMoves} moves)");
            float previous = baseline.score;
            try {
                foreach (var plan in Plans) {
                    Candidate pick = Search(plan, previous, out int tried, out int rated, out string why);
                    report.AppendLine($"Level {plan.number} search: {why}");
                    if (pick == null) {
                        report.AppendLine($"Level {plan.number}: nothing solvable found ({tried} boards tried). Stopped.");
                        break;
                    }
                    Save(plan.number, pick);
                    var r = pick.result;
                    bool reached = r.score >= previous * plan.minStep;
                    report.AppendLine($"Level {plan.number}: score {r.score:0.00} (wanted {previous * plan.target:0.00}){(reached ? "" : " — BELOW the minimum step")}, " +
                                      $"{plan.rows}x{plan.cols}, {pick.blocks.Count} blocks, {r.optimalMoves} moves, " +
                                      $"forced {r.forcedMoves} / obvious {r.obviousMoves} / decision {r.decisionMoves} / counter-intuitive {r.counterIntuitiveMoves}, " +
                                      $"chain {r.dependencyDepth}, dead ends {r.deadEndRatio:P0}, {r.reachableStates} states, seed {pick.seed}, " +
                                      $"{rated}/{tried} boards rated");
                    for (int i = 0; i < r.solution.Count; i++) report.AppendLine($"    {i + 1}. {r.solution[i]}");
                    previous = r.score;
                }
            } finally {
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
        }

        static Candidate Search(Plan plan, float previous, out int tried, out int rated, out string why) {
            int unbuilt = 0, unsolvable = 0, tooOpen = 0, tooEasy = 0;
            float min = previous * plan.minStep, target = previous * plan.target;
            Candidate best = null, strongest = null;
            var timer = Stopwatch.StartNew();
            tried = rated = 0;
            for (int seed = plan.number * 100000; timer.Elapsed.TotalSeconds < plan.seconds; seed++) {
                if (EditorUtility.DisplayCancelableProgressBar("Level Generator",
                        $"Level {plan.number}: {tried} boards, best {(best != null ? best.result.score.ToString("0.0") : "-")} (want {target:0.0})",
                        (float)(timer.Elapsed.TotalSeconds / plan.seconds))) break;
                tried++;
                Candidate c = Build(plan, new System.Random(seed));
                if (c == null) { unbuilt++; continue; }
                c.seed = seed;
                if (!EveryBlockCanLeaveAlone(c)) { unsolvable++; continue; }
                var solver = new SolverLevel(c.rows, c.cols, c.tiles, c.blockMap, c.blocks, c.doors);
                c.result = LevelEvaluator.Evaluate(solver, $"Level_{plan.number:000}", new DifficultyWeights(), MaxStates);
                if (!c.result.complete) { tooOpen++; continue; }
                if (!c.result.solvable) { unsolvable++; continue; }
                rated++;
                if (strongest == null || c.result.score > strongest.result.score) strongest = c;
                if (c.result.score < min) { tooEasy++; continue; }
                if (best == null || Mathf.Abs(c.result.score - target) < Mathf.Abs(best.result.score - target)) best = c;
            }
            why = $"{tried} boards: {unbuilt} couldn't get doors, {tooOpen} too open to rate, {unsolvable} unsolvable, " +
                  $"{tooEasy} rated but too easy, strongest {(strongest != null ? strongest.result.score.ToString("0.00") : "-")}";
            return best ?? strongest;
        }

        // A random packed board, or null if the blocks couldn't all get doors.
        static Candidate Build(Plan plan, System.Random rng) {
            int rows = plan.rows, cols = plan.cols, n = rows * cols;
            var tiles = Enumerable.Repeat((int)TileTypeId.Floor, n).ToArray();
            var blockMap = new int[n];
            for (int w = 0; w < plan.walls; w++) {
                // Keep walls off the edges so no door lane is blocked for good.
                int r = rng.Next(1, rows - 1), c = rng.Next(1, cols - 1);
                tiles[r * cols + c] = (int)TileTypeId.Wall;
            }

            int id = 0;
            var shapes = new List<Vector2Int[]>();
            int wanted = rng.Next(plan.blocksMin, plan.blocksMax + 1);
            for (int attempt = 0; attempt < 400 && id < wanted; attempt++) {
                var shape = Shapes[rng.Next(Shapes.Length)];
                int ar = rng.Next(rows), ac = rng.Next(cols);
                bool fits = shape.All(o => {
                    int r = ar + o.y, c = ac + o.x;
                    return r < rows && c < cols && tiles[r * cols + c] == (int)TileTypeId.Floor && blockMap[r * cols + c] == 0;
                });
                if (!fits) continue;
                id++;
                foreach (var o in shape) blockMap[(ar + o.y) * cols + ac + o.x] = id;
                shapes.Add(shape);
            }
            if (id < wanted) return null;

            // Colors: every color used at least once, the rest random.
            var palette = new[] { BlockColor.Red, BlockColor.Blue, BlockColor.Green, BlockColor.Yellow,
                                  BlockColor.Purple, BlockColor.Orange, BlockColor.Cyan, BlockColor.Pink }
                          .OrderBy(_ => rng.Next()).Take(plan.colors).ToArray();
            var blocks = new List<BlockData>();
            for (int b = 0; b < id; b++) {
                BlockColor color = b < palette.Length ? palette[b] : palette[rng.Next(palette.Length)];
                blocks.Add(new BlockData { id = b + 1, color = color });
            }
            // Shuffle which shape gets which color; ids stay matched to the painted shapes.
            blocks = blocks.OrderBy(_ => rng.Next()).ToList();
            for (int b = 0; b < id; b++) blocks[b].id = b + 1;

            // One door per color on a random side, just wide enough for that color's widest block.
            var used = new Dictionary<BoardSide, bool[]> {
                { BoardSide.Top, new bool[cols] }, { BoardSide.Bottom, new bool[cols] },
                { BoardSide.Left, new bool[rows] }, { BoardSide.Right, new bool[rows] },
            };
            var doors = new List<DoorData>();
            foreach (var color in palette) {
                var mine = Enumerable.Range(0, id).Where(b => blocks[b].color == color).ToList();
                bool placed = false;
                foreach (var side in ((BoardSide[])System.Enum.GetValues(typeof(BoardSide))).OrderBy(_ => rng.Next())) {
                    bool horizontal = side == BoardSide.Top || side == BoardSide.Bottom;
                    int edge = horizontal ? cols : rows;
                    int length = mine.Max(b => horizontal ? shapes[b].Max(o => o.x) + 1 : shapes[b].Max(o => o.y) + 1);
                    var free = Enumerable.Range(0, edge - length + 1)
                                         .Where(s => Enumerable.Range(s, length).All(k => !used[side][k]))
                                         .ToList();
                    if (free.Count == 0) continue;
                    int start = free[rng.Next(free.Count)];
                    for (int k = start; k < start + length; k++) used[side][k] = true;
                    doors.Add(new DoorData { side = side, start = start, length = length, color = color });
                    placed = true;
                    break;
                }
                if (!placed) return null;
            }
            return new Candidate { rows = rows, cols = cols, tiles = tiles, blockMap = blockMap, blocks = blocks, doors = doors };
        }

        // Cheap filter before the full search: with the other blocks gone, can each block reach its door
        // around the walls? A board failing this can't be solved, and rating it fully costs the most time.
        static bool EveryBlockCanLeaveAlone(Candidate c) {
            foreach (var block in c.blocks) {
                var map = c.blockMap.Select(v => v == block.id ? v : 0).ToArray();
                var solo = new SolverLevel(c.rows, c.cols, c.tiles, map, new List<BlockData> { block },
                                           c.doors.Where(d => d.color == block.color).ToList());
                if (!LevelEvaluator.Evaluate(solo, "solo", new DifficultyWeights(), 1000).solvable) return false;
            }
            return true;
        }

        static LevelSO LoadLevel(int number) =>
            AssetDatabase.FindAssets("t:LevelSO", new[] { Folder })
                         .Select(g => AssetDatabase.LoadAssetAtPath<LevelSO>(AssetDatabase.GUIDToAssetPath(g)))
                         .FirstOrDefault(l => l != null && l.levelNumber == number);

        static void Save(int number, Candidate c) {
            string path = $"{Folder}/Level_{number:000}.asset";
            var level = AssetDatabase.LoadAssetAtPath<LevelSO>(path);
            bool fresh = level == null;
            if (fresh) level = ScriptableObject.CreateInstance<LevelSO>();
            level.levelNumber = number;
            level.maxRows = c.rows;
            level.maxCols = c.cols;
            level.tiles = c.tiles;
            level.blockMap = c.blockMap;
            level.blocks = c.blocks;
            level.doors = c.doors;
            if (fresh) AssetDatabase.CreateAsset(level, path);
            else EditorUtility.SetDirty(level);
        }
    }
}
