using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Assets.Script.Features;
using Assets.Script.LevelFolder.Evaluation;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;

namespace Assets.Script.LevelFolder.Editor {

    // Feature blocks and locked doors to put in a generated level. Block counts are blocks, each gets one feature.
    [Serializable]
    public class GeneratedFeatures {
        [Tooltip("Blocks that can't be dragged until this many other blocks have left the board.")]
        [Min(0)] public int locked;
        [Min(1)] public int lockExitsMin = 1;
        [Min(1)] public int lockExitsMax = 2;

        [Tooltip("Blocks hidden under a cover (grey, can't be dragged or leave) until this many moves have been made.")]
        [Min(0)] public int covered;
        [Min(1)] public int coverMovesMin = 1;
        [Min(1)] public int coverMovesMax = 3;

        [Tooltip("Blocks that peel to another color at each matching door before they leave.")]
        [Min(0)] public int stacked;
        [Min(1)] public int stackLayersMin = 1;
        [Min(1)] public int stackLayersMax = 2;

        [Tooltip("Doors that stay shut until this many blocks have left the board.")]
        [Min(0)] public int lockedDoors;
        [Min(1)] public int doorExitsMin = 1;
        [Min(1)] public int doorExitsMax = 2;

        [Tooltip("Doors that need a key: each gets a key block of another color, and opens when that block leaves.")]
        [Min(0)] public int keyDoors;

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
            public int tried, unbuilt, unsolvable, tooOpen, rated, improved, restarts;
            public bool hit, canceled;
            public override string ToString() =>
                $"{tried} boards: {unbuilt} couldn't be laid out, {unsolvable} unsolvable, {tooOpen} too open to rate, {rated} rated; " +
                $"{improved} improvements over {restarts + (rated > 0 ? 1 : 0)} climb(s)";
        }

        // Changes in a row that don't get closer to the target before the climb starts over from a new random board.
        const int StaleLimit = 60;

        // Random boards in a row that can't be solved before the start is built sparser (one block per color);
        // the climb then adds blocks back up to the spec's count.
        const int SparseStartAfter = 40;

        // Finds a board for the spec by climbing: start from a random board that can be solved, then keep
        // making small changes to it (move or reshape a block, move a wall or door, swap colors, move a feature)
        // and keep each change that brings the score closer to the target. Random boards are mostly unsolvable,
        // and the harder the target the rarer a lucky one gets; a change to a solvable board usually stays
        // solvable. When the climb stops getting closer it starts over from a new random board.
        // Stops when a board lands within the spec's tolerance or the time runs out, and returns the closest
        // one found (null if none could be rated). progress gets 0..1 and a status line, returns true to cancel.
        public static GeneratedLevel Search(LevelSpec spec, DifficultyWeights weights, int maxStates, int baseSeed,
                                            out SearchStats stats, Func<float, string, bool> progress = null) {
            var st = new SearchStats(); // a local, since the stop check below can't use the out parameter
            stats = st;
            GeneratedLevel best = null, current = null;
            float band = spec.targetScore * spec.tolerance;
            float Miss(GeneratedLevel g) => Mathf.Abs(g.result.score - spec.targetScore);
            // A board with fewer blocks than the spec asks for only counts as best while nothing in range is found.
            bool InRange(GeneratedLevel g) => g.blocks.Count >= Mathf.Min(spec.blocksMin, spec.blocksMax);
            bool Better(GeneratedLevel g, GeneratedLevel than) =>
                than == null || (InRange(g) != InRange(than) ? InRange(g) : Miss(g) < Miss(than));
            LevelSpec sparse = spec.Clone();
            sparse.blocksMin = sparse.blocksMax = Mathf.Min(spec.colors, spec.blocksMin);
            int stale = 0, failedStarts = 0;
            int seed = baseSeed + spec.levelNumber * 100000;
            var rng = new System.Random(seed);
            var timer = Stopwatch.StartNew();
            string status = "";
            double lastProgress = -1;

            // Asked during a rating too, so a long one stops when the time is up or the user cancels.
            // The progress bar (and its Cancel button) is checked at most ten times a second.
            bool ShouldStop() {
                double now = timer.Elapsed.TotalSeconds;
                if (st.canceled || now >= spec.searchSeconds) return true;
                if (progress != null && now - lastProgress >= 0.1) {
                    lastProgress = now;
                    if (progress((float)(now / spec.searchSeconds), status)) st.canceled = true;
                }
                return st.canceled;
            }

            while (true) {
                status = $"Level {spec.levelNumber}: {st.tried} boards, closest " +
                                (best != null ? best.result.score.ToString("0.0") : "-") + $" (want {spec.targetScore:0.0})" +
                                (current != null ? $", climbing from {current.result.score:0.0}" : ", looking for a start");
                if (ShouldStop()) break;
                st.tried++;

                bool climbing = current != null;
                GeneratedLevel level;
                if (climbing) {
                    level = Mutate(current, spec, rng);
                } else {
                    level = Build(failedStarts >= SparseStartAfter ? sparse : spec, new System.Random(seed));
                    if (level != null) level.seed = seed;
                    seed++;
                }

                bool rated = false;
                if (level == null) st.unbuilt++;
                else if (!EveryBlockCanLeaveAlone(level)) st.unsolvable++;
                else {
                    var solver = new SolverLevel(level.rows, level.cols, level.tiles, level.blockMap, level.blocks, level.doors);
                    level.result = LevelEvaluator.Evaluate(solver, $"Level_{spec.levelNumber:000}", weights, maxStates,
                                                           _ => ShouldStop());
                    if (st.canceled || (timer.Elapsed.TotalSeconds >= spec.searchSeconds && !level.result.complete)) {
                        st.tried--; // stopped part way: not a board that was rated
                        break;
                    }
                    if (!level.result.complete) st.tooOpen++;
                    else if (!level.result.solvable) st.unsolvable++;
                    else rated = true;
                }

                if (!rated) {
                    if (!climbing) failedStarts++;
                    else if (++stale >= StaleLimit) Restart(ref current, ref stale, st);
                    continue;
                }
                st.rated++;
                if (!climbing) failedStarts = 0;

                if (Better(level, best)) best = level;
                if (InRange(level) && Miss(level) <= band) {
                    st.hit = true;
                    break;
                }

                if (!climbing) {
                    current = level;
                    stale = 0;
                } else if (Better(level, current)) {
                    current = level;
                    stale = 0;
                    st.improved++;
                } else {
                    // A change that's just as close is taken too, so the climb can cross flat stretches.
                    if (Miss(level) == Miss(current)) current = level;
                    if (++stale >= StaleLimit) Restart(ref current, ref stale, st);
                }
            }
            return best;
        }

        static void Restart(ref GeneratedLevel current, ref int stale, SearchStats stats) {
            current = null;
            stale = 0;
            stats.restarts++;
        }

        // ---- Changes for the climb ----

        // A copy of the level with one small random change, or null if none could be made.
        static GeneratedLevel Mutate(GeneratedLevel level, LevelSpec spec, System.Random rng) {
            for (int attempt = 0; attempt < 8; attempt++) {
                GeneratedLevel copy = Copy(level);
                bool changed;
                switch (rng.Next(11)) {
                    case 10: changed = ChangeDoorLock(copy, spec.features, rng); break;
                    case 8: changed = copy.blocks.Count < spec.blocksMax && AddBlock(copy, rng); break;
                    case 9: changed = copy.blocks.Count > spec.blocksMin && RemoveBlock(copy, rng); break;
                    case 0: case 1: changed = MoveBlock(copy, rng, reshape: false); break;
                    case 2: changed = MoveBlock(copy, rng, reshape: true); break;
                    case 3: changed = MoveWall(copy, rng); break;
                    case 4: changed = SwapColors(copy, rng); break;
                    case 5: changed = MoveDoor(copy, rng); break;
                    default: changed = ChangeFeature(copy, spec.features, rng); break;
                }
                if (changed && FitDoors(copy, rng)) return copy;
            }
            return null;
        }

        // Moves one block somewhere else, keeping its shape or (reshape) giving it a new one.
        static bool MoveBlock(GeneratedLevel g, System.Random rng, bool reshape) {
            if (g.blocks.Count == 0) return false;
            int id = g.blocks[rng.Next(g.blocks.Count)].id;
            Vector2Int[] shape = reshape ? Shapes[rng.Next(Shapes.Length)] : ShapeOf(CellsOf(g, id));
            return MoveBlock(g, id, shape, rng);
        }

        // Puts block id (taken off the board first) with the given shape at a random free spot.
        static bool MoveBlock(GeneratedLevel g, int id, Vector2Int[] shape, System.Random rng) {
            for (int i = 0; i < g.blockMap.Length; i++) if (g.blockMap[i] == id) g.blockMap[i] = 0;
            for (int attempt = 0; attempt < 40; attempt++) {
                int ar = rng.Next(g.rows), ac = rng.Next(g.cols);
                bool fits = shape.All(o => {
                    int r = ar + o.y, c = ac + o.x;
                    return r < g.rows && c < g.cols && g.tiles[r * g.cols + c] == (int)TileTypeId.Floor && g.blockMap[r * g.cols + c] == 0;
                });
                if (!fits) continue;
                foreach (var o in shape) g.blockMap[(ar + o.y) * g.cols + ac + o.x] = id;
                return true;
            }
            return false;
        }

        // Adds a block of a color already in use, somewhere free.
        static bool AddBlock(GeneratedLevel g, System.Random rng) {
            BlockColor[] palette = Palette(g);
            if (palette.Length == 0) return false;
            var block = new BlockData { id = g.blocks.Max(b => b.id) + 1, color = palette[rng.Next(palette.Length)] };
            g.blocks.Add(block);
            return MoveBlock(g, block.id, Shapes[rng.Next(Shapes.Length)], rng);
        }

        // Removes a plain block whose color another block still has, so every door keeps its use.
        static bool RemoveBlock(GeneratedLevel g, System.Random rng) {
            var spare = g.blocks.Where(b => b.features.Count == 0 && g.blocks.Count(o => o.color == b.color) > 1).ToList();
            if (spare.Count == 0) return false;
            BlockData block = spare[rng.Next(spare.Count)];
            for (int i = 0; i < g.blockMap.Length; i++) if (g.blockMap[i] == block.id) g.blockMap[i] = 0;
            g.blocks.Remove(block);
            return true;
        }

        // Moves one wall to another free inner cell (the wall count stays the same).
        static bool MoveWall(GeneratedLevel g, System.Random rng) {
            var walls = new List<int>();
            var free = new List<int>();
            for (int r = 1; r < g.rows - 1; r++) {
                for (int c = 1; c < g.cols - 1; c++) {
                    int i = r * g.cols + c;
                    if (g.tiles[i] == (int)TileTypeId.Wall) walls.Add(i);
                    else if (g.tiles[i] == (int)TileTypeId.Floor && g.blockMap[i] == 0) free.Add(i);
                }
            }
            if (walls.Count == 0 || free.Count == 0) return false;
            g.tiles[walls[rng.Next(walls.Count)]] = (int)TileTypeId.Floor;
            g.tiles[free[rng.Next(free.Count)]] = (int)TileTypeId.Wall;
            return true;
        }

        // Swaps the colors of two blocks (every color still has its block).
        static bool SwapColors(GeneratedLevel g, System.Random rng) {
            if (g.blocks.Count < 2) return false;
            BlockData a = g.blocks[rng.Next(g.blocks.Count)], b = g.blocks[rng.Next(g.blocks.Count)];
            if (a.color == b.color) return false;
            (a.color, b.color) = (b.color, a.color);
            FixStackLayers(a, g, rng);
            FixStackLayers(b, g, rng);
            return true;
        }

        // Puts one door somewhere else on the edge; it keeps its lock and key.
        static bool MoveDoor(GeneratedLevel g, System.Random rng) {
            if (g.doors.Count == 0) return false;
            int i = rng.Next(g.doors.Count);
            DoorData door = g.doors[i];
            g.doors.RemoveAt(i);
            return PlaceDoor(g, door.color, door, rng, i);
        }

        // Moves a door lock (exitsToUnlock) or a key door's key to another door, or re-rolls a lock.
        static bool ChangeDoorLock(GeneratedLevel g, GeneratedFeatures f, System.Random rng) {
            var locked = g.doors.Where(d => d.exitsToUnlock > 0).ToList();
            var keyed = g.doors.Where(d => d.keyId > 0).ToList();
            switch (rng.Next(3)) {
                case 0 when locked.Count > 0:
                    locked[rng.Next(locked.Count)].exitsToUnlock = DoorExits(g, f, rng);
                    return true;
                case 1 when locked.Count > 0: {
                    var open = g.doors.Where(d => d.exitsToUnlock == 0).ToList();
                    if (open.Count == 0) return false;
                    DoorData from = locked[rng.Next(locked.Count)], to = open[rng.Next(open.Count)];
                    (to.exitsToUnlock, from.exitsToUnlock) = (from.exitsToUnlock, 0);
                    return true;
                }
                case 2 when keyed.Count > 0: {
                    DoorData from = keyed[rng.Next(keyed.Count)];
                    var open = g.doors.Where(d => d.keyId == 0).ToList();
                    if (open.Count == 0) return false;
                    DoorData to = open[rng.Next(open.Count)];
                    (to.keyId, from.keyId) = (from.keyId, 0);
                    return true; // FitKeys moves the key off a block of the new door's color
                }
                default: return false;
            }
        }

        static int DoorExits(GeneratedLevel g, GeneratedFeatures f, System.Random rng) =>
            Mathf.Clamp(RandomRange(rng, f.doorExitsMin, f.doorExitsMax), 1, Mathf.Max(1, g.blocks.Count - 1));

        // Every key door has exactly one key block, of a color that doesn't use that door (it would be shut
        // in by its own key), and no key is left without a door. False if a key door has no block to take its key.
        static bool FitKeys(GeneratedLevel g, System.Random rng) {
            var keyIds = new HashSet<int>(g.doors.Where(d => d.keyId > 0).Select(d => d.keyId));
            foreach (var block in g.blocks) block.features.RemoveAll(x => x is KeyFeatureData k && !keyIds.Contains(k.keyId));
            foreach (var door in g.doors.Where(d => d.keyId > 0)) {
                bool Fits(BlockData b) => b.color != door.color && !LayersOf(b).Contains(door.color);
                BlockData holder = g.blocks.FirstOrDefault(b => b.features.OfType<KeyFeatureData>().Any(k => k.keyId == door.keyId));
                if (holder != null && Fits(holder)) continue;
                holder?.features.RemoveAll(x => x is KeyFeatureData k && k.keyId == door.keyId);
                var options = g.blocks.Where(b => Fits(b) && !b.features.OfType<KeyFeatureData>().Any()).ToList();
                if (options.Count == 0) return false;
                options[rng.Next(options.Count)].features.Add(new KeyFeatureData { keyId = door.keyId });
            }
            return true;
        }

        // Re-rolls a feature's moves or layers, or moves a block's features to a block that has none.
        static bool ChangeFeature(GeneratedLevel g, GeneratedFeatures f, System.Random rng) {
            var featured = g.blocks.Where(b => b.features.Count > 0).ToList();
            if (featured.Count == 0) return false;
            BlockData from = featured[rng.Next(featured.Count)];
            if (rng.Next(2) == 0) {
                var plain = g.blocks.Where(b => b.features.Count == 0).ToList();
                if (plain.Count == 0) return false;
                BlockData to = plain[rng.Next(plain.Count)];
                to.features.AddRange(from.features);
                from.features.Clear();
                FixStackLayers(to, g, rng);
                return true;
            }
            foreach (var feature in from.features) {
                switch (feature) {
                    case LockFeatureData l: l.exitsToUnlock = LockExits(g.blocks.Count, f, rng); break;
                    case CoverFeatureData c: c.movesToReveal = RandomRange(rng, f.coverMovesMin, f.coverMovesMax); break;
                    case StackFeatureData st: RollLayers(st, from.color, st.layersBelow.Count, Palette(g), rng); break;
                }
            }
            return true;
        }

        // After a block's color changed: its first stack layer must differ from it, so each peel needs another door.
        static void FixStackLayers(BlockData block, GeneratedLevel g, System.Random rng) {
            foreach (var stack in block.features.OfType<StackFeatureData>()) {
                if (stack.layersBelow.Count > 0 && stack.layersBelow[0] == block.color) {
                    RollLayers(stack, block.color, stack.layersBelow.Count, Palette(g), rng);
                }
            }
        }

        static void RollLayers(StackFeatureData stack, BlockColor top, int count, BlockColor[] palette, System.Random rng) {
            stack.layersBelow.Clear();
            BlockColor previous = top;
            for (int l = 0; l < count; l++) {
                var options = palette.Where(c => c != previous).ToArray();
                if (options.Length == 0) break;
                previous = options[rng.Next(options.Length)];
                stack.layersBelow.Add(previous);
            }
        }

        static BlockColor[] Palette(GeneratedLevel g) => g.blocks.Select(b => b.color).Distinct().ToArray();

        // Makes the doors fit the blocks again: one door per color in use, wide enough for every block that
        // leaves or peels through it. Doors that still fit stay where they are. False if a door has no room.
        static bool FitDoors(GeneratedLevel g, System.Random rng) {
            var needed = new HashSet<BlockColor>(g.blocks.SelectMany(b => LayersOf(b).Prepend(b.color)));
            g.doors.RemoveAll(d => !needed.Contains(d.color));
            foreach (var color in needed) {
                DoorData door = g.doors.FirstOrDefault(d => d.color == color);
                if (door != null) {
                    bool horizontal = door.side == BoardSide.Top || door.side == BoardSide.Bottom;
                    if (door.length >= DoorWidth(g, color, horizontal)) continue;
                }
                int index = door != null ? g.doors.IndexOf(door) : g.doors.Count;
                if (door != null) g.doors.Remove(door);
                if (!PlaceDoor(g, color, door, rng, index)) return false;
            }
            return FitKeys(g, rng);
        }

        // Widest block (along that edge) that leaves or peels through the color's door.
        static int DoorWidth(GeneratedLevel g, BlockColor color, bool horizontal) =>
            g.blocks.Where(b => b.color == color || LayersOf(b).Contains(color))
                    .Select(b => ShapeOf(CellsOf(g, b.id)))
                    .Max(sh => horizontal ? sh.Max(o => o.x) + 1 : sh.Max(o => o.y) + 1);

        // Puts the color's door at a random free spot on a random side, at position index in the door list
        // (keys pick doors in list order). It keeps template's lock and key, if given.
        static bool PlaceDoor(GeneratedLevel g, BlockColor color, DoorData template, System.Random rng, int index) {
            foreach (var side in ((BoardSide[])Enum.GetValues(typeof(BoardSide))).OrderBy(_ => rng.Next())) {
                bool horizontal = side == BoardSide.Top || side == BoardSide.Bottom;
                int edge = horizontal ? g.cols : g.rows;
                int length = DoorWidth(g, color, horizontal);
                var taken = new bool[edge];
                foreach (var d in g.doors.Where(d => d.side == side)) {
                    for (int k = d.start; k < d.start + d.length && k < edge; k++) taken[k] = true;
                }
                var starts = Enumerable.Range(0, Mathf.Max(0, edge - length + 1))
                                       .Where(st => Enumerable.Range(st, length).All(k => !taken[k]))
                                       .ToList();
                if (starts.Count == 0) continue;
                g.doors.Insert(Mathf.Clamp(index, 0, g.doors.Count), new DoorData {
                    side = side, start = starts[rng.Next(starts.Count)], length = length, color = color,
                    exitsToUnlock = template?.exitsToUnlock ?? 0, keyId = template?.keyId ?? 0,
                });
                return true;
            }
            return false;
        }

        static List<Vector2Int> CellsOf(GeneratedLevel g, int id) {
            var cells = new List<Vector2Int>();
            for (int i = 0; i < g.blockMap.Length; i++) {
                if (g.blockMap[i] == id) cells.Add(new Vector2Int(i % g.cols, i / g.cols));
            }
            return cells;
        }

        // Cells as offsets from their top-left corner.
        static Vector2Int[] ShapeOf(List<Vector2Int> cells) {
            int minX = cells.Min(c => c.x), minY = cells.Min(c => c.y);
            return cells.Select(c => new Vector2Int(c.x - minX, c.y - minY)).ToArray();
        }

        static readonly MethodInfo MemberwiseCloneMethod =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        static GeneratedLevel Copy(GeneratedLevel g) => new GeneratedLevel {
            rows = g.rows, cols = g.cols, seed = g.seed,
            tiles = (int[])g.tiles.Clone(),
            blockMap = (int[])g.blockMap.Clone(),
            blocks = g.blocks.Select(b => new BlockData {
                id = b.id, color = b.color,
                features = b.features.Select(CopyFeature).ToList(),
            }).ToList(),
            doors = g.doors.Select(CopyDoor).ToList(),
        };

        static DoorData CopyDoor(DoorData d) => new DoorData {
            side = d.side, start = d.start, length = d.length, color = d.color, exitsToUnlock = d.exitsToUnlock, keyId = d.keyId,
        };

        static BlockFeatureData CopyFeature(BlockFeatureData feature) {
            var copy = (BlockFeatureData)MemberwiseCloneMethod.Invoke(feature, null);
            if (copy is StackFeatureData stack) stack.layersBelow = new List<BlockColor>(stack.layersBelow);
            return copy;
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
                blocks[b].features.Add(new LockFeatureData { exitsToUnlock = LockExits(blocks.Length, f, rng) });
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

            var level = new GeneratedLevel {
                rows = rows, cols = cols, tiles = tiles, blockMap = blockMap, blocks = blocks.ToList(), doors = doors,
            };

            // Locked doors and key doors on distinct doors; FitKeys hands each key door its key block.
            var doorOrder = doors.OrderBy(_ => rng.Next()).ToList();
            foreach (var door in doorOrder.Take(f.lockedDoors)) door.exitsToUnlock = DoorExits(level, f, rng);
            int keyId = 1;
            foreach (var door in doorOrder.Skip(f.lockedDoors).Take(f.keyDoors)) door.keyId = keyId++;
            return FitKeys(level, rng) ? level : null;
        }

        // A lock can't wait for more exits than there are other blocks.
        static int LockExits(int blockCount, GeneratedFeatures f, System.Random rng) =>
            Mathf.Clamp(RandomRange(rng, f.lockExitsMin, f.lockExitsMax), 1, Mathf.Max(1, blockCount - 1));

        // Cheap filter before the full search: with only the walls around, can each block reach its door(s)?
        // Lock, Cover and locked doors are left out here: alone, nothing else would ever open them.
        // A board failing this can't be solved, and rating it fully is what costs the most time.
        static bool EveryBlockCanLeaveAlone(GeneratedLevel level) {
            foreach (var block in level.blocks) {
                var solo = new BlockData { id = block.id, color = block.color };
                solo.features.AddRange(block.features.OfType<StackFeatureData>());
                var map = level.blockMap.Select(v => v == block.id ? v : 0).ToArray();
                // Doors count as open here: alone, nothing else would ever leave to open them.
                var openDoors = level.doors.Select(CopyDoor).ToList();
                foreach (var door in openDoors) { door.exitsToUnlock = 0; door.keyId = 0; }
                var solver = new SolverLevel(level.rows, level.cols, level.tiles, map, new List<BlockData> { solo }, openDoors);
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
            MakeLoadable(path);
            return path;
        }

        // Must match the label GamePlayController loads levels by.
        public const string LevelLabel = "Level";

        // Makes sure the game will load the level: it needs the Level label, either on the asset itself or on
        // an Addressables folder entry it sits in (Assets/Levels has one). A level saved anywhere else is
        // added to the default group with the label.
        static void MakeLoadable(string path) {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) {
                UnityEngine.Debug.LogWarning($"{path}: Addressables isn't set up, so the game won't find this level.");
                return;
            }
            for (string at = path; !string.IsNullOrEmpty(at); at = System.IO.Path.GetDirectoryName(at)?.Replace('\\', '/')) {
                var entry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(at));
                if (entry == null) continue;
                if (at == path) entry.SetLabel(LevelLabel, true, true); // the level's own entry: just label it
                else if (!entry.labels.Contains(LevelLabel)) {
                    UnityEngine.Debug.LogWarning($"{path} is in Addressables entry {at} without the \"{LevelLabel}\" label, " +
                                                 "so the game won't load it. Add the label there or save to Assets/Levels.");
                }
                return;
            }
            var added = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(path), settings.DefaultGroup);
            added.SetLabel(LevelLabel, true, true);
            UnityEngine.Debug.Log($"{path}: added to Addressables group {settings.DefaultGroup.Name} with the \"{LevelLabel}\" label.");
        }
    }
}
