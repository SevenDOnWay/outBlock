using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Assets.Script.Features;
using Assets.Script.LevelFolder.Evaluation;
using UnityEditor;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    // Feature blocks to put in a generated level. Counts are blocks, each gets one feature.
    [Serializable]
    public class GeneratedFeatures {
        [Tooltip("Blocks that can't be dragged until this many moves have been made.")]
        [Min(0)] public int locked;
        [Min(1)] public int lockMovesMin = 2;
        [Min(1)] public int lockMovesMax = 4;

        [Tooltip("Blocks hidden under a cover (grey, can't be dragged or leave) until this many moves have been made.")]
        [Min(0)] public int covered;
        [Min(1)] public int coverMovesMin = 1;
        [Min(1)] public int coverMovesMax = 3;

        [Tooltip("Blocks that peel to another color at each matching door before they leave.")]
        [Min(0)] public int stacked;
        [Min(1)] public int stackLayersMin = 1;
        [Min(1)] public int stackLayersMax = 2;

        public GeneratedFeatures Clone() => (GeneratedFeatures)MemberwiseClone();
    }

    // What one generated level should look like and how hard it should be.
    [Serializable]
    public class LevelSpec {
        // Shown as the list entry's name in the generator window (Unity names entries by their first string).
        [HideInInspector] public string label;
        [Min(1)] public int levelNumber = 2;
        [Tooltip("Score to aim for, as rated by LevelEvaluator with the window's weights.")]
        [Min(0f)] public float targetScore = 6f;
        [Tooltip("How far from the target is still a hit, as a share of the target (0.1 = ±10%).")]
        [Range(0.02f, 0.5f)] public float tolerance = 0.1f;

        [Range(4, 10)] public int rows = 6;
        [Range(4, 10)] public int cols = 6;
        [Tooltip("Colors used. Each color gets one door.")]
        [Range(2, 8)] public int colors = 4;
        [Min(1)] public int blocksMin = 5;
        [Min(1)] public int blocksMax = 6;
        [Tooltip("Wall tiles: obstacles that never move, placed inside the board (never on the edge, so doors stay usable). " +
                 "They make corridors, which keeps the evaluator fast and the blocks in each other's way.")]
        [Min(0)] public int walls = 4;

        public GeneratedFeatures features = new GeneratedFeatures();

        [Tooltip("How long to keep looking for a board that hits the target.")]
        [Min(5f)] public float searchSeconds = 60f;

        public LevelSpec Clone() {
            var copy = (LevelSpec)MemberwiseClone();
            copy.features = features.Clone();
            return copy;
        }
    }

    // A generated board and its rating.
    public sealed class GeneratedLevel {
        public int rows, cols;
        public int[] tiles, blockMap;
        public List<BlockData> blocks;
        public List<DoorData> doors;
        public LevelDifficultyResult result;
        public int seed;
    }

    // Builds random boards for a LevelSpec, rates each with LevelEvaluator and keeps the one closest to the
    // spec's target score. Every block that has to leave gets a door of its color (and of each stack layer's
    // color), just wide enough for it.
    public static class LevelGenerator {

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

        static readonly BlockColor[] AllColors = {
            BlockColor.Red, BlockColor.Blue, BlockColor.Green, BlockColor.Yellow,
            BlockColor.Purple, BlockColor.Orange, BlockColor.Cyan, BlockColor.Pink,
        };

        static Vector2Int V(int x, int y) => new Vector2Int(x, y);

        public sealed class SearchStats {
            public int tried, unbuilt, unsolvable, tooOpen, rated;
            public bool hit, canceled;
            public override string ToString() =>
                $"{tried} boards: {unbuilt} couldn't be laid out, {unsolvable} unsolvable, {tooOpen} too open to rate, {rated} rated";
        }

        // Keeps building boards until one lands within the spec's tolerance or the time runs out, and returns
        // the closest one found (null if none could be rated). progress gets 0..1 and a status line, returns true to cancel.
        public static GeneratedLevel Search(LevelSpec spec, DifficultyWeights weights, int maxStates, int baseSeed,
                                            out SearchStats stats, Func<float, string, bool> progress = null) {
            stats = new SearchStats();
            GeneratedLevel best = null;
            float band = spec.targetScore * spec.tolerance;
            var timer = Stopwatch.StartNew();

            for (int seed = baseSeed + spec.levelNumber * 100000; timer.Elapsed.TotalSeconds < spec.searchSeconds; seed++) {
                string status = $"Level {spec.levelNumber}: {stats.tried} boards, closest " +
                                (best != null ? best.result.score.ToString("0.0") : "-") + $" (want {spec.targetScore:0.0})";
                if (progress != null && progress((float)(timer.Elapsed.TotalSeconds / spec.searchSeconds), status)) {
                    stats.canceled = true;
                    break;
                }
                stats.tried++;

                GeneratedLevel level = Build(spec, new System.Random(seed));
                if (level == null) { stats.unbuilt++; continue; }
                level.seed = seed;
                if (!EveryBlockCanLeaveAlone(level)) { stats.unsolvable++; continue; }

                var solver = new SolverLevel(level.rows, level.cols, level.tiles, level.blockMap, level.blocks, level.doors);
                level.result = LevelEvaluator.Evaluate(solver, $"Level_{spec.levelNumber:000}", weights, maxStates);
                if (!level.result.complete) { stats.tooOpen++; continue; }
                if (!level.result.solvable) { stats.unsolvable++; continue; }
                stats.rated++;

                float miss = Mathf.Abs(level.result.score - spec.targetScore);
                if (best == null || miss < Mathf.Abs(best.result.score - spec.targetScore)) best = level;
                if (miss <= band) {
                    stats.hit = true;
                    break;
                }
            }
            return best;
        }

        // A random board for the spec, or null if the blocks or doors didn't fit.
        public static GeneratedLevel Build(LevelSpec spec, System.Random rng) {
            int rows = spec.rows, cols = spec.cols, n = rows * cols;
            GeneratedFeatures f = spec.features;
            var tiles = Enumerable.Repeat((int)TileTypeId.Floor, n).ToArray();
            var blockMap = new int[n];

            // Walls go on distinct inner cells, off the edges, so no door lane is blocked for good.
            var inner = new List<int>();
            for (int r = 1; r < rows - 1; r++) for (int c = 1; c < cols - 1; c++) inner.Add(r * cols + c);
            foreach (int cell in inner.OrderBy(_ => rng.Next()).Take(spec.walls)) tiles[cell] = (int)TileTypeId.Wall;

            int colors = Mathf.Clamp(spec.colors, 1, AllColors.Length);
            int wanted = rng.Next(spec.blocksMin, Mathf.Max(spec.blocksMin, spec.blocksMax) + 1);
            wanted = Mathf.Max(wanted, colors); // every color needs a block
            var shapes = new List<Vector2Int[]>();
            for (int attempt = 0; attempt < 400 && shapes.Count < wanted; attempt++) {
                var shape = Shapes[rng.Next(Shapes.Length)];
                int ar = rng.Next(rows), ac = rng.Next(cols);
                bool fits = shape.All(o => {
                    int r = ar + o.y, c = ac + o.x;
                    return r < rows && c < cols && tiles[r * cols + c] == (int)TileTypeId.Floor && blockMap[r * cols + c] == 0;
                });
                if (!fits) continue;
                shapes.Add(shape);
                foreach (var o in shape) blockMap[(ar + o.y) * cols + ac + o.x] = shapes.Count;
            }
            if (shapes.Count < wanted) return null;

            // Shuffle which painted shape gets which color: one block per color first, the rest random.
            var palette = AllColors.OrderBy(_ => rng.Next()).Take(colors).ToArray();
            var movers = Enumerable.Range(0, shapes.Count).OrderBy(_ => rng.Next()).ToList();
            var blocks = new BlockData[shapes.Count];
            for (int k = 0; k < movers.Count; k++) {
                int b = movers[k];
                blocks[b] = new BlockData { id = b + 1, color = k < palette.Length ? palette[k] : palette[rng.Next(palette.Length)] };
            }

            // Features go on distinct movable blocks; if there aren't enough, the later ones get fewer.
            var free = movers.OrderBy(_ => rng.Next()).ToList();
            int Take() {
                if (free.Count == 0) return -1;
                int b = free[0];
                free.RemoveAt(0);
                return b;
            }
            for (int i = 0; i < f.stacked; i++) {
                int b = Take();
                if (b < 0) break;
                var stack = new StackFeatureData();
                int layers = RandomRange(rng, f.stackLayersMin, f.stackLayersMax);
                BlockColor previous = blocks[b].color;
                for (int l = 0; l < layers; l++) {
                    // Different from the color above it, so each peel asks for another door.
                    var options = palette.Where(c => c != previous).ToArray();
                    if (options.Length == 0) break;
                    previous = options[rng.Next(options.Length)];
                    stack.layersBelow.Add(previous);
                }
                if (stack.layersBelow.Count > 0) blocks[b].features.Add(stack);
            }
            for (int i = 0; i < f.locked; i++) {
                int b = Take();
                if (b < 0) break;
                blocks[b].features.Add(new LockFeatureData { movesToUnlock = RandomRange(rng, f.lockMovesMin, f.lockMovesMax) });
            }
            for (int i = 0; i < f.covered; i++) {
                int b = Take();
                if (b < 0) break;
                blocks[b].features.Add(new CoverFeatureData { movesToReveal = RandomRange(rng, f.coverMovesMin, f.coverMovesMax) });
            }

            // One door per color on a random side, wide enough for every block that leaves (or peels) through it.
            var used = new Dictionary<BoardSide, bool[]> {
                { BoardSide.Top, new bool[cols] }, { BoardSide.Bottom, new bool[cols] },
                { BoardSide.Left, new bool[rows] }, { BoardSide.Right, new bool[rows] },
            };
            var doors = new List<DoorData>();
            foreach (var color in palette) {
                var users = movers.Where(b => blocks[b].color == color || LayersOf(blocks[b]).Contains(color)).ToList();
                if (users.Count == 0) continue;
                bool placed = false;
                foreach (var side in ((BoardSide[])Enum.GetValues(typeof(BoardSide))).OrderBy(_ => rng.Next())) {
                    bool horizontal = side == BoardSide.Top || side == BoardSide.Bottom;
                    int edge = horizontal ? cols : rows;
                    int length = users.Max(b => horizontal ? shapes[b].Max(o => o.x) + 1 : shapes[b].Max(o => o.y) + 1);
                    var starts = Enumerable.Range(0, Mathf.Max(0, edge - length + 1))
                                           .Where(s => Enumerable.Range(s, length).All(k => !used[side][k]))
                                           .ToList();
                    if (starts.Count == 0) continue;
                    int start = starts[rng.Next(starts.Count)];
                    for (int k = start; k < start + length; k++) used[side][k] = true;
                    doors.Add(new DoorData { side = side, start = start, length = length, color = color });
                    placed = true;
                    break;
                }
                if (!placed) return null;
            }

            return new GeneratedLevel {
                rows = rows, cols = cols, tiles = tiles, blockMap = blockMap, blocks = blocks.ToList(), doors = doors,
            };
        }

        // Cheap filter before the full search: with only the walls around, can each block reach its door(s)?
        // Lock and Cover are left out here: alone, no other move would ever tick them.
        // A board failing this can't be solved, and rating it fully is what costs the most time.
        static bool EveryBlockCanLeaveAlone(GeneratedLevel level) {
            foreach (var block in level.blocks) {
                var solo = new BlockData { id = block.id, color = block.color };
                solo.features.AddRange(block.features.OfType<StackFeatureData>());
                var map = level.blockMap.Select(v => v == block.id ? v : 0).ToArray();
                var solver = new SolverLevel(level.rows, level.cols, level.tiles, map, new List<BlockData> { solo }, level.doors);
                if (!LevelEvaluator.Evaluate(solver, "solo", new DifficultyWeights(), 5000).solvable) return false;
            }
            return true;
        }

        static IEnumerable<BlockColor> LayersOf(BlockData block) =>
            block.features.OfType<StackFeatureData>().SelectMany(s => s.layersBelow);

        static int RandomRange(System.Random rng, int min, int max) => rng.Next(min, Mathf.Max(min, max) + 1);

        static void EnsureFolder(string folder) {
            if (AssetDatabase.IsValidFolder(folder)) return;
            int slash = folder.LastIndexOf('/');
            string parent = folder.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder.Substring(slash + 1));
        }

        // Writes the level to folder/Level_NNN.asset, replacing one that's already there.
        public static string Save(string folder, int number, GeneratedLevel g) {
            EnsureFolder(folder);
            string path = $"{folder}/Level_{number:000}.asset";
            var level = AssetDatabase.LoadAssetAtPath<LevelSO>(path);
            bool fresh = level == null;
            if (fresh) level = ScriptableObject.CreateInstance<LevelSO>();
            level.levelNumber = number;
            level.maxRows = g.rows;
            level.maxCols = g.cols;
            level.tiles = g.tiles;
            level.blockMap = g.blockMap;
            level.blocks = g.blocks;
            level.doors = g.doors;
            if (fresh) AssetDatabase.CreateAsset(level, path);
            else EditorUtility.SetDirty(level);
            return path;
        }
    }
}
