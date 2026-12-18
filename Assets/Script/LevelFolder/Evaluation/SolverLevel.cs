using System.Collections.Generic;
using System.Linq;
using Assets.Script.Features;
using UnityEngine;

namespace Assets.Script.LevelFolder.Evaluation {

    public enum SolverMoveKind {
        Relocate, // dragged to another cell and released there
        Exit,     // left the board through a matching door
        Peel,     // the drag peeled one or more stack layers at matching doors: the block stays, with its next color
    }

    public sealed class SolverMove {
        public int Block;            // index into SolverLevel.Blocks
        public SolverMoveKind Kind;
        public int FromAnchor;       // cell index (row * cols + col)
        public int ToAnchor;         // cell index; for Exit, the cell it left from
        public Vector2Int ExitDirection;
        public byte[] Result;
        public List<Vector2Int> Path; // anchors the block passes through, start and end included (only when asked for)
    }

    // The gameplay rules on plain data, so the evaluator can try every move without GameObjects:
    // BoardState (placement, doors), BlockDragController (one drag = one move, auto-exit on arrival)
    // and the block features (Lock, Cover, Stack, Fixed, Key), plus locked doors (DoorData.exitsToUnlock, keyId).
    // It is a copy: keep it in step with those classes when the rules change.
    //
    // A state is a byte[]: per block [anchor cell index or Gone, layers peeled], then the move counter
    // (clamped, only needed by Cover). Lock and locked doors go by exits, which the Gone blocks already tell.
    public sealed class SolverLevel {

        public const byte Gone = 255;

        public sealed class SolverBlock {
            public int Id;
            public BlockColor BaseColor;
            public Vector2Int[] Shape;        // offsets from the anchor (the shape's first cell in row-major order)
            public int StartAnchor;           // cell index
            public BlockColor[] Layers = new BlockColor[0];
            public bool IsFixed;
            public int LockExits;             // other blocks that must leave before this one can be dragged
            public int CoverMoves;
            public int KeyId;                 // > 0: leaving sends a key to a door with this keyId
        }

        // A door and what keeps it shut.
        sealed class SolverDoor {
            public DoorData Data;
            public int KeyRank; // doors with the same keyId before this one: keys go to the first one still waiting
        }

        public readonly int Rows;
        public readonly int Cols;
        public readonly List<SolverBlock> Blocks = new List<SolverBlock>();
        public readonly List<string> Warnings = new List<string>();

        readonly bool[] floor;
        readonly List<DoorData> doors = new List<DoorData>();
        readonly List<SolverDoor> doorRules = new List<SolverDoor>();
        readonly int maxCounter;
        readonly int stateSize;

        static readonly Vector2Int[] Steps = {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
        };

        public int CellCount => Rows * Cols;
        public int StateSize => stateSize;

        public SolverLevel(LevelSO level)
            : this(level.maxRows, level.maxCols, level.tiles, level.blockMap, level.blocks, level.doors) { }

        // Plain-data version, for tests and tools that don't have a LevelSO.
        public SolverLevel(int rows, int cols, int[] tiles, int[] blockMap, List<BlockData> blocks, List<DoorData> doors) {
            Rows = rows;
            Cols = cols;
            if (CellCount >= Gone) Warnings.Add($"Board has {CellCount} cells; the evaluator supports at most {Gone - 1}.");

            floor = new bool[CellCount];
            for (int i = 0; i < CellCount; i++) {
                floor[i] = tiles != null && i < tiles.Length && tiles[i] == (int)TileTypeId.Floor;
            }

            if (doors != null) {
                foreach (var door in doors) {
                    if (door == null) continue;
                    int rank = door.keyId > 0 ? this.doors.Count(d => d.keyId == door.keyId) : 0;
                    this.doors.Add(door);
                    doorRules.Add(new SolverDoor { Data = door, KeyRank = rank });
                }
            }

            // Same grouping as LevelBuilder: cells of each painted id, row-major, first cell is the anchor.
            var cellsById = new Dictionary<int, List<Vector2Int>>();
            var order = new List<int>();
            if (blockMap != null) {
                for (int r = 0; r < Rows; r++) {
                    for (int c = 0; c < Cols; c++) {
                        int i = r * Cols + c;
                        int id = i < blockMap.Length ? blockMap[i] : 0;
                        if (id <= 0) continue;
                        if (!cellsById.TryGetValue(id, out var list)) {
                            list = new List<Vector2Int>();
                            cellsById[id] = list;
                            order.Add(id);
                        }
                        list.Add(new Vector2Int(c, r));
                    }
                }
            }

            foreach (int id in order) {
                BlockData data = blocks?.Find(b => b != null && b.id == id);
                if (data == null) continue;
                var cells = cellsById[id];
                var block = new SolverBlock {
                    Id = id,
                    BaseColor = data.color,
                    StartAnchor = cells[0].y * Cols + cells[0].x,
                    Shape = new Vector2Int[cells.Count],
                };
                for (int k = 0; k < cells.Count; k++) block.Shape[k] = cells[k] - cells[0];
                ReadFeatures(data, block);
                Blocks.Add(block);
                maxCounter = Mathf.Max(maxCounter, block.CoverMoves);
            }
            if (Blocks.Count > 64) Warnings.Add("More than 64 blocks: the blocker heuristic only tracks the first 64.");

            stateSize = Blocks.Count * 2 + 1;
        }

        void ReadFeatures(BlockData data, SolverBlock block) {
            if (data.features == null) return;
            foreach (var feature in data.features) {
                switch (feature) {
                    case null: break;
                    case FixedFeatureData _: block.IsFixed = true; break;
                    case LockFeatureData f: block.LockExits = f.exitsToUnlock; break;
                    case KeyFeatureData f: block.KeyId = f.keyId; break;
                    case CoverFeatureData f: block.CoverMoves = f.movesToReveal; break;
                    case StackFeatureData f:
                        var layers = new List<BlockColor>();
                        foreach (var color in f.layersBelow) if (color != BlockColor.None) layers.Add(color);
                        block.Layers = layers.ToArray();
                        break;
                    default:
                        Warnings.Add($"Block {data.id}: feature {feature.GetType().Name} is unknown to the evaluator and was ignored.");
                        break;
                }
            }
        }

        // ---------- State access ----------

        public byte[] StartState() {
            var s = new byte[stateSize];
            for (int b = 0; b < Blocks.Count; b++) s[b * 2] = (byte)Blocks[b].StartAnchor;
            return s;
        }

        public static bool Present(byte[] s, int b) => s[b * 2] != Gone;
        public static int AnchorIndex(byte[] s, int b) => s[b * 2];
        int Counter(byte[] s) => s[stateSize - 1];

        public BlockColor ColorOf(byte[] s, int b) => ColorAfterPeels(b, s[b * 2 + 1]);

        BlockColor ColorAfterPeels(int b, int peeled) => peeled == 0 ? Blocks[b].BaseColor : Blocks[b].Layers[peeled - 1];

        int LayersLeft(byte[] s, int b) => Blocks[b].Layers.Length - s[b * 2 + 1];
        // Blocks that have left the board (LevelEvents.ExitCount). A peel isn't an exit.
        int Exits(byte[] s) {
            int n = 0;
            for (int b = 0; b < Blocks.Count; b++) if (!Present(s, b)) n++;
            return n;
        }

        // A locked block only counts others leaving, and it can't leave itself while locked.
        bool Locked(byte[] s, int b) => Blocks[b].LockExits > Exits(s);

        // Door.IsOpen: enough exits, and its key has arrived. Keys with one id go to that id's doors in list
        // order (KeyFeature), so the door ranked r is keyed once more than r key blocks of that id are gone.
        // The key's flight is taken as instant. Nothing here changes during a drag: only leaving ends one.
        bool DoorOpen(byte[] s, SolverDoor door) {
            if (Exits(s) < door.Data.exitsToUnlock) return false;
            if (door.Data.keyId <= 0) return true;
            int keys = 0;
            for (int b = 0; b < Blocks.Count; b++) {
                if (!Present(s, b) && Blocks[b].KeyId == door.Data.keyId) keys++;
            }
            return keys > door.KeyRank;
        }
        bool Covered(byte[] s, int b) => Blocks[b].CoverMoves > Counter(s);

        bool CanDrag(byte[] s, int b) =>
            !Blocks[b].IsFixed && !Locked(s, b) && !Covered(s, b); // a covered block can't be dragged (CoverFeature)


        public bool HasDoorFor(BlockColor color) {
            if (color == BlockColor.None) return false;
            foreach (var door in doors) if (door.color == color) return true;
            return false;
        }

        // Same as BlockDragController.CheckCleared: every block whose real color has a door is gone.
        public bool IsGoal(byte[] s) {
            for (int b = 0; b < Blocks.Count; b++) {
                if (Present(s, b) && HasDoorFor(ColorOf(s, b))) return false;
            }
            return true;
        }

        public Vector2Int CellOf(int index) => new Vector2Int(index % Cols, index / Cols);
        int IndexOf(Vector2Int cell) => cell.y * Cols + cell.x;
        bool InBounds(Vector2Int c) => c.x >= 0 && c.x < Cols && c.y >= 0 && c.y < Rows;

        public void FillOccupancy(byte[] s, int[] occ) {
            for (int i = 0; i < occ.Length; i++) occ[i] = -1;
            for (int b = 0; b < Blocks.Count; b++) {
                if (!Present(s, b)) continue;
                Vector2Int anchor = CellOf(AnchorIndex(s, b));
                foreach (var offset in Blocks[b].Shape) {
                    Vector2Int cell = anchor + offset;
                    if (InBounds(cell)) occ[IndexOf(cell)] = b;
                }
            }
        }

        public IEnumerable<int> CellsAt(int b, Vector2Int anchor) {
            foreach (var offset in Blocks[b].Shape) {
                Vector2Int cell = anchor + offset;
                if (InBounds(cell)) yield return IndexOf(cell);
            }
        }

        // ---------- Rules (mirror BoardState) ----------

        bool CanPlace(int b, Vector2Int anchor, int[] occ) {
            foreach (var offset in Blocks[b].Shape) {
                Vector2Int cell = anchor + offset;
                if (!InBounds(cell)) return false;
                int i = IndexOf(cell);
                if (!floor[i]) return false;
                if (occ[i] != -1 && occ[i] != b) return false;
            }
            return true;
        }

        bool TouchesSide(int b, Vector2Int anchor, BoardSide side) {
            foreach (var offset in Blocks[b].Shape) {
                Vector2Int cell = anchor + offset;
                switch (side) {
                    case BoardSide.Top: if (cell.y == 0) return true; break;
                    case BoardSide.Bottom: if (cell.y == Rows - 1) return true; break;
                    case BoardSide.Left: if (cell.x == 0) return true; break;
                    case BoardSide.Right: if (cell.x == Cols - 1) return true; break;
                }
            }
            return false;
        }

        bool FitsDoorSpan(int b, Vector2Int anchor, DoorData door) {
            bool horizontal = door.side == BoardSide.Top || door.side == BoardSide.Bottom;
            int last = door.start + door.length - 1;
            foreach (var offset in Blocks[b].Shape) {
                Vector2Int cell = anchor + offset;
                int along = horizontal ? cell.x : cell.y;
                if (along < door.start || along > last) return false;
            }
            return true;
        }

        // The cells between the block and the edge it leaves through (excluding its own cells).
        public IEnumerable<int> LaneCells(int b, Vector2Int anchor, Vector2Int dir) {
            var own = new HashSet<int>(CellsAt(b, anchor));
            var seen = new HashSet<int>();
            foreach (var offset in Blocks[b].Shape) {
                for (Vector2Int cell = anchor + offset + dir; InBounds(cell); cell += dir) {
                    int i = IndexOf(cell);
                    if (!own.Contains(i) && seen.Add(i)) yield return i;
                }
            }
        }

        // What happens when the block, with 'peeled' layers peeled so far, tries to leave at anchor:
        // BoardState.TryFindExit, then Block.TryExit. Returns null when it doesn't leave, Exit or Peel otherwise.
        // Cover can't change during a drag (counters only move when a drag ends), so s still answers that.
        SolverMoveKind? ExitAt(byte[] s, int b, Vector2Int anchor, int peeled, int[] occ, out Vector2Int dir) {
            dir = Vector2Int.zero;
            // A covered block matches nothing (and Cover refuses the exit).
            BlockColor shown = Covered(s, b) ? BlockColor.None : ColorAfterPeels(b, peeled);
            if (shown == BlockColor.None) return null;

            foreach (var rule in doorRules) {
                DoorData door = rule.Data;
                if (door.color == BlockColor.None || door.color != shown) continue;
                if (!DoorOpen(s, rule)) continue; // BoardState.IsDoorOpen
                Vector2Int d = BoardState.SideDirection(door.side);
                if (!TouchesSide(b, anchor, door.side)) continue;
                if (!FitsDoorSpan(b, anchor, door)) continue;
                if (!LaneClear(b, anchor, d, occ)) continue;
                dir = d;
                return Blocks[b].Layers.Length - peeled > 0 ? SolverMoveKind.Peel : SolverMoveKind.Exit;
            }
            return null;
        }

        bool LaneClear(int b, Vector2Int anchor, Vector2Int dir, int[] occ) {
            foreach (int i in LaneCells(b, anchor, dir)) {
                if (!floor[i]) return false;
                if (occ[i] != -1 && occ[i] != b) return false;
            }
            return true;
        }

        // ---------- Moves ----------

        // Every move the player can make from s. One drag = one move: a block can go anywhere it can slide to
        // (around corners too), but it leaves the moment it reaches a cell lined up with its door.
        // withPaths fills SolverMove.Path (slower; the evaluator only needs it for the solution).
        public void GenerateMoves(byte[] s, List<SolverMove> into, int[] occ, bool withPaths) {
            FillOccupancy(s, occ);
            for (int b = 0; b < Blocks.Count; b++) {
                if (Present(s, b) && CanDrag(s, b)) BlockMoves(s, b, occ, into, withPaths);
            }
        }

        // One drag, as BlockDragController plays it. The search runs over (cell, layers peeled), because a
        // peel doesn't end the drag: the block keeps following the finger with its next color.
        //  - Arriving at a cell lined up with a matching door tries the exit right away (forced): the last
        //    layer leaves, any other layer peels and the drag goes on from that cell.
        //  - Pushing into the board edge tries it on purpose, at the start or after a peel (pulling back and
        //    pushing again is what lets a block peel twice at the same door).
        // Every place the block can be released becomes one move; leaving through a door is one move too.
        void BlockMoves(byte[] s, int b, int[] occ, List<SolverMove> into, bool withPaths) {
            int stride = Blocks[b].Layers.Length + 1; // node = cell * stride + layers peeled
            int startCell = AnchorIndex(s, b);
            int startNode = startCell * stride + s[b * 2 + 1];
            var parent = new int[CellCount * stride];
            for (int i = 0; i < parent.Length; i++) parent[i] = -2;
            parent[startNode] = -1;

            bool exitAdded = false;
            var queue = new Queue<int>();

            // A place the block can be released at (and keep dragging from).
            void Settle(int node) {
                bool peeledAny = node % stride != startNode % stride;
                into.Add(MakeMove(s, b, peeledAny ? SolverMoveKind.Peel : SolverMoveKind.Relocate,
                                  startCell, node, stride, Vector2Int.zero, parent, withPaths));
                queue.Enqueue(node);
            }

            // The exit attempt at node: leave, or peel and stay at the same cell.
            void TryLeave(int node, Vector2Int cell, int peeled) {
                var exit = ExitAt(s, b, cell, peeled, occ, out Vector2Int dir);
                if (exit == SolverMoveKind.Exit) {
                    // Every way out ends in the same state; BFS order makes the first one the shortest drag.
                    if (!exitAdded) into.Add(MakeMove(s, b, SolverMoveKind.Exit, startCell, node, stride, dir, parent, withPaths));
                    exitAdded = true;
                } else if (exit == SolverMoveKind.Peel) {
                    int peeledNode = node + 1;
                    if (parent[peeledNode] != -2) return;
                    parent[peeledNode] = node;
                    Settle(peeledNode);
                }
            }

            queue.Enqueue(startNode);
            while (queue.Count > 0) {
                int node = queue.Dequeue();
                int peeled = node % stride;
                Vector2Int cur = CellOf(node / stride);

                // Pushing into the edge is optional, so it's tried from every place the block can rest.
                TryLeave(node, cur, peeled);

                foreach (var step in Steps) {
                    Vector2Int next = cur + step;
                    if (!InBounds(next)) continue;
                    int nextNode = IndexOf(next) * stride + peeled;
                    if (parent[nextNode] != -2 || !CanPlace(b, next, occ)) continue;
                    parent[nextNode] = node;

                    // Arriving lined up with a matching door: the exit attempt is forced, so the block
                    // can't stop or slide on from here with this color.
                    if (ExitAt(s, b, next, peeled, occ, out _).HasValue) TryLeave(nextNode, next, peeled);
                    else Settle(nextNode);
                }
            }
        }

        // node = cell * stride + layers peeled: where the drag ends (for Exit, the cell it left from).
        SolverMove MakeMove(byte[] s, int b, SolverMoveKind kind, int from, int node, int stride, Vector2Int dir,
                            int[] parent, bool withPaths) {
            int to = node / stride;
            var result = (byte[])s.Clone();
            if (kind == SolverMoveKind.Exit) {
                result[b * 2] = Gone; // layers peeled stays as it was, so every way out is the same state
            } else {
                result[b * 2] = (byte)to;
                result[b * 2 + 1] = (byte)(node % stride);
            }
            // Like BlockDragController: leaving always ends the drag as a move; otherwise the drag counts only
            // if the block ends on another cell (a peel in place, or a drag back to the start, doesn't).
            bool countsAsMove = kind == SolverMoveKind.Exit || to != from;
            int counter = result[stateSize - 1];
            if (countsAsMove && counter < maxCounter) result[stateSize - 1] = (byte)(counter + 1);

            var move = new SolverMove { Block = b, Kind = kind, FromAnchor = from, ToAnchor = to, ExitDirection = dir, Result = result };
            if (withPaths) {
                move.Path = new List<Vector2Int>();
                for (int n = node; n >= 0; n = parent[n]) {
                    Vector2Int cell = CellOf(n / stride);
                    if (move.Path.Count == 0 || move.Path[move.Path.Count - 1] != cell) move.Path.Add(cell);
                }
                move.Path.Reverse();
            }
            return move;
        }

        // The move from s that produces target (with its path), or null.
        public SolverMove FindMove(byte[] s, byte[] target) {
            var moves = new List<SolverMove>();
            GenerateMoves(s, moves, new int[CellCount], true);
            foreach (var m in moves) {
                if (ByteArrayComparer.Instance.Equals(m.Result, target)) return m;
            }
            return null;
        }

        // ---------- Door heuristic ----------

        // Guess of the work left, from the doors' point of view: for every block that still has to leave,
        // its exits (one per stack layer, plus the last) and the fewest blocks standing between it and a
        // matching door over any route. Only used to label moves, not to search, so it doesn't need to be exact.
        public int Heuristic(byte[] s) {
            var occ = new int[CellCount];
            FillOccupancy(s, occ);
            int total = 0;
            for (int b = 0; b < Blocks.Count; b++) {
                if (!Present(s, b) || !HasDoorFor(ColorOf(s, b))) continue;
                total += 1 + LayersLeft(s, b);
                total += MinBlockers(s, b, occ);
            }
            return total;
        }

        int MinBlockers(byte[] s, int b, int[] occ) {
            BlockColor color = ColorOf(s, b); // the real color: the evaluator knows what's under a cover
            int n = CellCount;
            var cost = new int[n];
            var masks = new ulong[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) cost[i] = int.MaxValue;
            int startIndex = AnchorIndex(s, b);
            cost[startIndex] = 0;
            masks[startIndex] = BlockersAt(b, CellOf(startIndex), occ, out _);
            int best = int.MaxValue;

            // Dijkstra on anchors; n is tiny, so a linear scan for the next anchor is fine.
            while (true) {
                int cur = -1;
                for (int i = 0; i < n; i++) {
                    if (!done[i] && cost[i] != int.MaxValue && (cur == -1 || cost[i] < cost[cur])) cur = i;
                }
                if (cur == -1 || cost[cur] >= best) break;
                done[cur] = true;
                Vector2Int anchor = CellOf(cur);

                foreach (var door in doors) {
                    if (door.color != color || !TouchesSide(b, anchor, door.side) || !FitsDoorSpan(b, anchor, door)) continue;
                    ulong lane = 0;
                    bool blockedForGood = false;
                    foreach (int i in LaneCells(b, anchor, BoardState.SideDirection(door.side))) {
                        if (!floor[i]) { blockedForGood = true; break; }
                        int o = occ[i];
                        if (o == -1 || o == b) continue;
                        if (Blocks[o].IsFixed) { blockedForGood = true; break; }
                        if (o < 64) lane |= 1UL << o;
                    }
                    if (blockedForGood) continue;
                    best = Mathf.Min(best, cost[cur] + PopCount(lane & ~masks[cur]));
                }

                foreach (var step in Steps) {
                    Vector2Int next = anchor + step;
                    if (!InBounds(next)) continue;
                    int ni = IndexOf(next);
                    if (done[ni]) continue;
                    ulong mask = BlockersAt(b, next, occ, out bool possible);
                    if (!possible) continue;
                    int c = cost[cur] + PopCount(mask & ~masks[cur]);
                    if (c < cost[ni]) {
                        cost[ni] = c;
                        masks[ni] = mask | masks[cur];
                    }
                }
            }
            return best == int.MaxValue ? CellCount : best; // no door reachable even with every block gone
        }

        // Movable blocks overlapping the block at that anchor. possible = false if walls, the edge or a fixed block are in the way.
        ulong BlockersAt(int b, Vector2Int anchor, int[] occ, out bool possible) {
            ulong mask = 0;
            possible = true;
            foreach (var offset in Blocks[b].Shape) {
                Vector2Int cell = anchor + offset;
                if (!InBounds(cell)) { possible = false; return 0; }
                int i = IndexOf(cell);
                if (!floor[i]) { possible = false; return 0; }
                int o = occ[i];
                if (o == -1 || o == b) continue;
                if (Blocks[o].IsFixed) { possible = false; return 0; }
                if (o < 64) mask |= 1UL << o;
            }
            return mask;
        }

        static int PopCount(ulong v) {
            int count = 0;
            while (v != 0) { v &= v - 1; count++; }
            return count;
        }
    }

    public sealed class ByteArrayComparer : IEqualityComparer<byte[]> {
        public static readonly ByteArrayComparer Instance = new ByteArrayComparer();

        public bool Equals(byte[] a, byte[] b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public int GetHashCode(byte[] a) {
            unchecked {
                uint h = 2166136261;
                foreach (byte x in a) h = (h ^ x) * 16777619;
                return (int)h;
            }
        }
    }
}
