using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Assets.Script.LevelFolder.Evaluation {

    public enum StepKind {
        Forced,           // the only move, or every other move leads to a dead end
        CounterIntuitive, // the right move makes the door heuristic worse
        Obvious,          // what a greedy player would do anyway, or a block pushed out through its door
        Decision,         // several sensible moves and only some of them are right
    }

    [Serializable]
    public class DifficultyWeights {
        [Tooltip("Per move with nothing to think about.")] public float forced = 0.1f;
        [Tooltip("Per move a greedy player would make anyway.")] public float obvious = 0.3f;
        [Tooltip("Per move where the player had to choose.")] public float decision = 1f;
        [Tooltip("Per move that looks like a step backward.")] public float counterIntuitive = 1.5f;
        [Tooltip("Per step of the longest chain of moves that depend on each other.")] public float dependencyDepth = 1f;
        [Tooltip("Per distinct block that has to move.")] public float blocksMoved = 0.5f;
        [Tooltip("Times the share (0-1) of reachable positions that can no longer be solved.")] public float deadEndRatio = 5f;
        [Tooltip("Per bit of guessing (log2 of safe moves / right moves), summed over the solution. 0 = off.")] public float decisionBits = 0f;
    }

    [Serializable]
    public class SolutionStep {
        public int blockId;
        public BlockColor color;
        public SolverMoveKind kind;
        public Vector2Int from;
        public Vector2Int to;
        public StepKind label;
        public int safeMoves;     // legal moves (not undoing the last one) that keep the level solvable
        public int rightMoves;    // of those, the ones on a shortest solution
        public int dependsOnStep; // 1-based step this one waited for (-1 = none)
        public int chainDepth;

        public override string ToString() {
            string where = kind == SolverMoveKind.Relocate
                ? $"({from.y},{from.x}) → ({to.y},{to.x})"
                : $"at ({to.y},{to.x})";
            string dep = dependsOnStep > 0 ? $", after step {dependsOnStep}" : "";
            return $"Block {blockId} ({color}) {kind} {where}  [{label}, {rightMoves}/{safeMoves} right{dep}]";
        }
    }

    [Serializable]
    public class LevelDifficultyResult {
        public string levelName;
        public bool solvable;
        public bool complete = true;  // false when the search hit maxStates or was canceled
        public string message = "";
        public List<string> warnings = new List<string>();

        public int reachableStates;
        public int optimalMoves = -1;
        public int forcedMoves, obviousMoves, decisionMoves, counterIntuitiveMoves;
        public float decisionBits;
        public int dependencyDepth;
        public int blocksMoved;
        public float deadEndRatio;
        public float score;
        public long elapsedMs;
        public List<SolutionStep> solution = new List<SolutionStep>();
    }

    // Rates a level's difficulty:
    // 1. Lists every position reachable from the start (one drag = one move).
    // 2. Walks backward from the solved positions to get the exact number of moves left from each one,
    //    which gives a shortest solution, which moves are safe, and which are dead ends.
    // 3. Labels each step of the solution (forced / counter-intuitive / obvious / decision) and builds the
    //    chain of moves that free space for later ones (dependency depth).
    // 4. Combines it all with DifficultyWeights into one score.
    public static class LevelEvaluator {

        const int Unsolvable = int.MaxValue;

        // progress gets 0..1 and returns true to cancel.
        public static LevelDifficultyResult Evaluate(LevelSO level, DifficultyWeights weights,
                                                     int maxStates = 200000, Func<float, bool> progress = null) {
            if (level == null) return new LevelDifficultyResult { levelName = "(none)", complete = false, message = "No level." };
            return Evaluate(new SolverLevel(level), level.name, weights, maxStates, progress);
        }

        public static LevelDifficultyResult Evaluate(SolverLevel solver, string levelName, DifficultyWeights weights,
                                                     int maxStates = 200000, Func<float, bool> progress = null) {
            var timer = Stopwatch.StartNew();
            var result = new LevelDifficultyResult { levelName = levelName };
            result.warnings.AddRange(solver.Warnings);
            if (solver.CellCount >= SolverLevel.Gone) {
                result.complete = false;
                result.message = "Board too large.";
                return result;
            }

            // ---- 1. Every reachable position ----
            var states = new List<byte[]>();
            var index = new Dictionary<byte[], int>(ByteArrayComparer.Instance);
            var successors = new List<int[]>();
            var start = solver.StartState();
            states.Add(start);
            index.Add(start, 0);
            int firstGoalDepth = solver.IsGoal(start) ? 0 : -1;
            var depth = new List<int> { 0 };

            var moves = new List<SolverMove>();
            var occ = new int[solver.CellCount];
            var next = new List<int>();
            bool stopped = false;

            for (int i = 0; i < states.Count && !stopped; i++) {
                if (progress != null && (i & 511) == 0 && progress(Mathf.Clamp01((float)states.Count / maxStates))) {
                    stopped = true;
                    result.message = "Canceled.";
                    break;
                }
                byte[] s = states[i];
                if (solver.IsGoal(s)) { // the game ends here
                    successors.Add(Array.Empty<int>());
                    continue;
                }

                moves.Clear();
                solver.GenerateMoves(s, moves, occ, false);
                next.Clear();
                foreach (var m in moves) {
                    if (!index.TryGetValue(m.Result, out int j)) {
                        if (states.Count >= maxStates) {
                            stopped = true;
                            result.message = $"Stopped at {maxStates:N0} positions: raise Max states for a full analysis.";
                            break;
                        }
                        j = states.Count;
                        states.Add(m.Result);
                        index.Add(m.Result, j);
                        depth.Add(depth[i] + 1);
                        if (firstGoalDepth < 0 && solver.IsGoal(m.Result)) firstGoalDepth = depth[i] + 1;
                    }
                    if (!next.Contains(j)) next.Add(j);
                }
                successors.Add(next.ToArray());
            }

            result.reachableStates = states.Count;
            if (stopped) {
                // Positions were added in BFS order, so the first solved one found is still a shortest solution.
                result.complete = false;
                result.solvable = firstGoalDepth >= 0;
                result.optimalMoves = firstGoalDepth;
                result.elapsedMs = timer.ElapsedMilliseconds;
                return result;
            }

            // ---- 2. Moves left from every position (BFS backward from the solved ones) ----
            int n = states.Count;
            int[] dist = MovesLeft(solver, states, successors);
            if (dist[0] == Unsolvable) {
                result.solvable = false;
                result.message = "No solution: the level can't be cleared.";
                result.deadEndRatio = 1f;
                result.elapsedMs = timer.ElapsedMilliseconds;
                return result;
            }
            result.solvable = true;
            result.optimalMoves = dist[0];

            int deadEnds = 0;
            foreach (int d in dist) if (d == Unsolvable) deadEnds++;
            result.deadEndRatio = (float)deadEnds / n;

            // ---- 3. A shortest solution, labeled ----
            var heuristic = new Dictionary<int, int>();
            int H(int state) {
                if (!heuristic.TryGetValue(state, out int h)) {
                    h = solver.Heuristic(states[state]);
                    heuristic[state] = h;
                }
                return h;
            }

            // Among shortest moves, follow the one the door heuristic likes best: the path a player is most likely to see.
            var path = new List<int> { 0 };
            for (int cur = 0; dist[cur] > 0;) {
                int best = -1;
                foreach (int j in successors[cur]) {
                    if (dist[j] != dist[cur] - 1) continue;
                    if (best == -1 || H(j) < H(best)) best = j;
                }
                path.Add(best);
                cur = best;
            }

            var solutionMoves = new List<SolverMove>();
            for (int k = 0; k + 1 < path.Count; k++) {
                SolverMove found = solver.FindMove(states[path[k]], states[path[k + 1]]);
                if (found == null) { // can't happen unless GenerateMoves isn't deterministic
                    result.complete = false;
                    result.message = $"Internal error: couldn't rebuild solution step {k + 1}.";
                    result.elapsedMs = timer.ElapsedMilliseconds;
                    return result;
                }
                solutionMoves.Add(found);
            }

            var movedBlocks = new HashSet<int>();
            for (int k = 0; k < solutionMoves.Count; k++) {
                int s = path[k], t = path[k + 1];
                int previous = k > 0 ? path[k - 1] : -1;
                SolverMove move = solutionMoves[k];
                movedBlocks.Add(move.Block);

                // Undoing the last move isn't a real option, so it doesn't count.
                int legal = 0, safe = 0, right = 0, minH = int.MaxValue;
                foreach (int j in successors[s]) {
                    if (j == previous) continue;
                    legal++;
                    if (dist[j] != Unsolvable) safe++;
                    if (dist[j] == dist[s] - 1) right++;
                    minH = Mathf.Min(minH, H(j));
                }
                bool greedyIsRight = true;
                foreach (int j in successors[s]) {
                    if (j != previous && H(j) == minH && dist[j] != dist[s] - 1) greedyIsRight = false;
                }

                StepKind label;
                if (legal <= 1 || safe <= 1) label = StepKind.Forced;
                else if (H(t) > H(s)) label = StepKind.CounterIntuitive;
                else if (move.Kind == SolverMoveKind.Exit || (H(t) == minH && greedyIsRight)) label = StepKind.Obvious;
                else label = StepKind.Decision;

                switch (label) {
                    case StepKind.Forced: result.forcedMoves++; break;
                    case StepKind.CounterIntuitive: result.counterIntuitiveMoves++; break;
                    case StepKind.Obvious: result.obviousMoves++; break;
                    default: result.decisionMoves++; break;
                }
                if (safe > 0 && right > 0) result.decisionBits += Mathf.Log((float)safe / right, 2f);

                var block = solver.Blocks[move.Block];
                result.solution.Add(new SolutionStep {
                    blockId = block.Id,
                    color = solver.ColorOf(states[s], move.Block),
                    kind = move.Kind,
                    from = solver.CellOf(move.FromAnchor),
                    to = solver.CellOf(move.ToAnchor),
                    label = label,
                    safeMoves = safe,
                    rightMoves = right,
                });
            }
            result.blocksMoved = movedBlocks.Count;

            // ---- 4. Which moves free space for which ----
            result.dependencyDepth = Dependencies(solver, states, path, solutionMoves, result.solution);

            result.score = Score(result, weights);
            result.elapsedMs = timer.ElapsedMilliseconds;
            return result;
        }

        public static float Score(LevelDifficultyResult r, DifficultyWeights w) {
            if (!r.solvable || !r.complete) return 0f;
            return w.forced * r.forcedMoves
                 + w.obvious * r.obviousMoves
                 + w.decision * r.decisionMoves
                 + w.counterIntuitive * r.counterIntuitiveMoves
                 + w.dependencyDepth * r.dependencyDepth
                 + w.blocksMoved * r.blocksMoved
                 + w.deadEndRatio * r.deadEndRatio
                 + w.decisionBits * r.decisionBits;
        }

        static int[] MovesLeft(SolverLevel solver, List<byte[]> states, List<int[]> successors) {
            int n = states.Count;

            // Reverse edges, packed: predecessors of j are pred[offset[j] .. offset[j + 1]).
            var offset = new int[n + 1];
            foreach (var list in successors) foreach (int j in list) offset[j + 1]++;
            for (int i = 0; i < n; i++) offset[i + 1] += offset[i];
            var pred = new int[offset[n]];
            var fill = (int[])offset.Clone();
            for (int i = 0; i < n; i++) foreach (int j in successors[i]) pred[fill[j]++] = i;

            var dist = new int[n];
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++) {
                if (solver.IsGoal(states[i])) {
                    dist[i] = 0;
                    queue.Enqueue(i);
                } else {
                    dist[i] = Unsolvable;
                }
            }
            while (queue.Count > 0) {
                int j = queue.Dequeue();
                for (int p = offset[j]; p < offset[j + 1]; p++) {
                    int i = pred[p];
                    if (dist[i] != Unsolvable) continue;
                    dist[i] = dist[j] + 1;
                    queue.Enqueue(i);
                }
            }
            return dist;
        }

        // Move j depends on an earlier move i (of another block) when i vacated a cell that j's block slides
        // through, lands on, or needs clear to leave through its door. Returns the longest such chain.
        static int Dependencies(SolverLevel solver, List<byte[]> states, List<int> path,
                                List<SolverMove> moves, List<SolutionStep> steps) {
            var lastVacatedBy = new Dictionary<int, int>();
            var chain = new int[moves.Count];
            int deepest = 0;

            for (int j = 0; j < moves.Count; j++) {
                SolverMove move = moves[j];
                int b = move.Block;

                var swept = new HashSet<int>();
                foreach (var anchor in move.Path) swept.UnionWith(solver.CellsAt(b, anchor));
                if (move.Kind == SolverMoveKind.Exit) {
                    swept.UnionWith(solver.LaneCells(b, solver.CellOf(move.ToAnchor), move.ExitDirection));
                }

                int longest = 0, waitedFor = -1;
                foreach (int cell in swept) {
                    if (!lastVacatedBy.TryGetValue(cell, out int i) || moves[i].Block == b) continue;
                    if (chain[i] > longest) {
                        longest = chain[i];
                        waitedFor = i;
                    }
                }
                chain[j] = longest + 1;
                deepest = Mathf.Max(deepest, chain[j]);
                steps[j].chainDepth = chain[j];
                steps[j].dependsOnStep = waitedFor >= 0 ? waitedFor + 1 : -1;

                var before = new HashSet<int>(solver.CellsAt(b, solver.CellOf(move.FromAnchor)));
                if (move.Kind != SolverMoveKind.Exit) before.ExceptWith(solver.CellsAt(b, solver.CellOf(move.ToAnchor)));
                foreach (int cell in before) lastVacatedBy[cell] = j;
            }
            return deepest;
        }
    }
}
