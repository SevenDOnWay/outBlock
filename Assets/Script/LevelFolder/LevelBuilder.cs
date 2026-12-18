using System.Collections.Generic;
using Assets.Script.Features;
using Assets.Script.Helper;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    // Spawns a LevelSO onto the board. Row 0 is the top row, col 0 the left column.
    // The board lies on the XZ plane: with a UnityEngine.Grid, set its Cell Swizzle to XZY.
    // Without a Grid, cells are 1 unit apart starting at the parent's position.
    public class LevelBuilder {

        readonly LevelSO levelSO;
        readonly Grid grid;
        readonly Transform parent;
        readonly GameObject floorPrefab;
        readonly GameObject wallPrefab;
        readonly GameObject blockCellPrefab;
        readonly GameObject doorPrefab;
        // Layer index (not a mask) of the "Block" layer from Tags & Layers. -1 if the layer doesn't exist.
        static readonly int BlockLayer = LayerMask.NameToLayer("Block");

        readonly BuildContext context;

        public readonly List<Block> Blocks = new List<Block>();
        public readonly List<Door> Doors = new List<Door>();

        // Game events of this level. Block features listen here; gameplay code raises them.
        public LevelEvents Events => context.Events;

        public LevelBuilder( LevelSO levelSO, Grid grid, Transform parent = null,
                            GameObject floorPrefab = null, GameObject wallPrefab = null,
                            GameObject blockCellPrefab = null, GameObject doorPrefab = null,
                            FeatureVisualsSO featureVisuals = null ) {
            this.levelSO = levelSO;
            this.grid = grid;
            this.parent = parent != null ? parent : grid != null ? grid.transform : null;
            this.floorPrefab = floorPrefab;
            this.wallPrefab = wallPrefab;
            this.blockCellPrefab = blockCellPrefab;
            this.doorPrefab = doorPrefab;
            context = new BuildContext(levelSO, this, new LevelEvents(), featureVisuals);
        }

        public void BuildLevel() {
            if ( levelSO == null ) {
                Debug.LogError("LevelBuilder: no LevelSO assigned.");
                return;
            }

            Blocks.Clear();
            Doors.Clear();

            BuildTiles();
            BuildBlocks();
            BuildDoors();
        }

        // World position of a cell's center. Rows/cols outside the board are allowed (used for doors).
        public Vector3 CellToWorld( int row, int col ) {
            int flippedRow = levelSO.maxRows - 1 - row;
            if ( grid != null ) {
                return grid.GetCellCenterWorld(new Vector3Int(col, flippedRow, 0));
            }
            Vector3 origin = parent != null ? parent.position : Vector3.zero;
            return origin + new Vector3(col + 0.5f, 0f, flippedRow + 0.5f);
        }

        // Board cell (x = col, y = row) under a world position. May be outside the board.
        public Vector2Int WorldToCell( Vector3 world ) {
            int col, flippedRow;
            if ( grid != null ) {
                Vector3Int cell = grid.WorldToCell(world);
                col = cell.x;
                flippedRow = cell.y;
            }
            else {
                Vector3 local = world - (parent != null ? parent.position : Vector3.zero);
                col = Mathf.FloorToInt(local.x);
                flippedRow = Mathf.FloorToInt(local.z);
            }
            return new Vector2Int(col, levelSO.maxRows - 1 - flippedRow);
        }

        void BuildTiles() {
            for ( int r = 0; r < levelSO.maxRows; r++ ) {
                for ( int c = 0; c < levelSO.maxCols; c++ ) {
                    switch ( GetTile(r, c) ) {
                        case TileTypeId.Empty:
                            break;
                        case TileTypeId.Floor:
                            Spawn(floorPrefab, PrimitiveType.Cube, new Vector3(1f, 0.1f, 1f),
                                  CellToWorld(r, c) + Vector3.down * 0.05f, $"Floor_{r}_{c}", parent);
                            break;
                        case TileTypeId.Wall:
                            Spawn(wallPrefab, PrimitiveType.Cube, Vector3.one,
                                  CellToWorld(r, c) + Vector3.up * 0.5f, $"Wall_{r}_{c}", parent);
                            break;
                    }
                }
            }
        }

        void BuildBlocks() {
            foreach ( var pair in CollectBlockCells() ) {
                BlockData data = FindBlock(pair.Key);
                if ( data == null ) continue;

                // Cells come in row-major order, so cells[0] is the top-left-most cell of the shape.
                // The root sits on that anchor cell's center, so snapping the pivot to a cell
                // snaps the whole shape (an L's average position would fall between cells).
                List<Vector2Int> cells = pair.Value;
                Vector2Int anchor = cells[0];

                var root = new GameObject($"Block_{data.id}_{data.color}");
                root.transform.SetParent(parent, false);
                root.transform.position = CellToWorld(anchor.y, anchor.x);
                if ( BlockLayer >= 0 ) root.layer = BlockLayer;

                var pieces = new List<GameObject>();
                foreach ( var cell in cells ) {
                    GameObject piece = Spawn(blockCellPrefab, PrimitiveType.Cube, new Vector3(0.9f, 0.6f, 0.9f),
                                             CellToWorld(cell.y, cell.x) + Vector3.up * 0.3f,
                                             $"Cell_{cell.y}_{cell.x}", root.transform);
                    // A cell must not carry its own Block: the input raycast hits the cell's collider and
                    // GetComponentInParent would grab that empty Block instead of the root's real one.
                    foreach ( var stray in piece.GetComponentsInChildren<Block>(true) ) Object.DestroyImmediate(stray);
                    // The raycast hits the cells' colliders, so they need the Block layer, not just the root.
                    if ( BlockLayer >= 0 ) SetLayerRecursive(piece, BlockLayer);
                    pieces.Add(piece);
                }

                Block block = root.AddComponent<Block>();
                block.Initialize(data.id, data.color, cells, pieces);

                // The builder doesn't know what any feature does: each one sets itself up.
                if ( data.features != null ) {
                    foreach ( var feature in data.features ) {
                        if ( feature != null ) feature.Apply(block, context);
                    }
                }
                block.RefreshTint(); // after the features, so a Cover can hide the color from the start
                Blocks.Add(block);
            }
        }

        // Spawns each door's pieces under one root and hands them to a Door, which owns the door's look
        // (including its locked tint). The builder only places things.
        void BuildDoors() {
            for ( int i = 0; i < levelSO.doors.Count; i++ ) {
                DoorData door = levelSO.doors[i];

                var root = new GameObject($"Door_{i}_{door.side}");
                root.transform.SetParent(parent, false);

                var pieces = new List<GameObject>();
                for ( int k = 0; k < door.length; k++ ) {
                    int index = door.start + k;
                    int row, col;
                    switch ( door.side ) {
                        case BoardSide.Top: row = -1; col = index; break;
                        case BoardSide.Bottom: row = levelSO.maxRows; col = index; break;
                        case BoardSide.Left: row = index; col = -1; break;
                        default: row = index; col = levelSO.maxCols; break;
                    }

                    bool horizontal = door.side == BoardSide.Top || door.side == BoardSide.Bottom;
                    Vector3 scale = horizontal ? new Vector3(1f, 0.3f, 0.3f) : new Vector3(0.3f, 0.3f, 1f);
                    // Pull the door piece back against the board edge instead of the middle of the outer cell.
                    Vector3 toBoard = (CellToWorld(Mathf.Clamp(row, 0, levelSO.maxRows - 1), Mathf.Clamp(col, 0, levelSO.maxCols - 1))
                                       - CellToWorld(row, col)) * 0.35f;

                    pieces.Add(Spawn(doorPrefab, PrimitiveType.Cube, scale,
                                     CellToWorld(row, col) + toBoard + Vector3.up * 0.15f,
                                     $"Door_{i}_{door.side}_{index}", root.transform));
                }

                Door script = root.AddComponent<Door>();
                script.Initialize(door, context.Events, pieces);
                Doors.Add(script);
            }
        }

        TileTypeId GetTile( int row, int col ) {
            int i = row * levelSO.maxCols + col;
            return levelSO.tiles != null && i < levelSO.tiles.Length ? (TileTypeId)levelSO.tiles[i] : TileTypeId.Empty;
        }

        BlockData FindBlock( int id ) {
            foreach ( var block in levelSO.blocks ) {
                if ( block.id == id ) return block;
            }
            return null;
        }

        // Cells (x = col, y = row) of every block id painted in blockMap.
        Dictionary<int, List<Vector2Int>> CollectBlockCells() {
            var result = new Dictionary<int, List<Vector2Int>>();
            if ( levelSO.blockMap == null ) return result;
            for ( int r = 0; r < levelSO.maxRows; r++ ) {
                for ( int c = 0; c < levelSO.maxCols; c++ ) {
                    int i = r * levelSO.maxCols + c;
                    int id = i < levelSO.blockMap.Length ? levelSO.blockMap[i] : 0;
                    if ( id <= 0 ) continue;
                    if ( !result.TryGetValue(id, out var cells) ) {
                        cells = new List<Vector2Int>();
                        result[id] = cells;
                    }
                    cells.Add(new Vector2Int(c, r));
                }
            }
            return result;
        }

        static GameObject Spawn( GameObject prefab, PrimitiveType fallback, Vector3 fallbackScale,
                                Vector3 position, string name, Transform parent ) {
            GameObject instance;
            if ( prefab != null ) {
                // Keep the prefab's own rotation (a Quad floor is rotated 90° on X to lie flat).
                instance = Object.Instantiate(prefab, position, prefab.transform.rotation, parent);
                // Lets you keep a disabled template object in the scene and still get active copies.
                instance.SetActive(true);
            }
            else {
                instance = GameObject.CreatePrimitive(fallback);
                instance.transform.SetParent(parent, false);
                instance.transform.position = position;
                instance.transform.localScale = fallbackScale;
            }
            instance.name = name;
            return instance;
        }

        static void SetLayerRecursive( GameObject target, int layer ) {
            foreach ( var t in target.GetComponentsInChildren<Transform>(true) ) t.gameObject.layer = layer;
        }
    }
}
