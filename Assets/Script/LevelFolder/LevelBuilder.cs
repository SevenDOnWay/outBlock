using System.Collections.Generic;
using Assets.Script.Features;
using Assets.Script.Helper;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    [System.Serializable]
    public class BoardFitSettings {
        [Tooltip("Camera that frames the board. Empty = Camera.main.")]
        public Camera camera;
        [Range(0f, 0.4f)] public float paddingSide = 0.05f;
        [Range(0f, 0.4f)] public float paddingTop = 0.12f;
        [Range(0f, 0.4f)] public float paddingBottom = 0.08f;
        [Tooltip("Largest cell (block) size in world units, so small boards don't blow up.")]
        [Min(0.01f)] public float maxCellSize = 1.5f;
    }

    public class LevelBuilder {

        readonly LevelSO levelSO;
        readonly Grid grid;
        readonly Transform parent;
        readonly GameObject floorPrefab;
        readonly GameObject wallPrefab;
        readonly GameObject blockCellPrefab;
        readonly GameObject doorPrefab;
        static readonly int BlockLayer = LayerMask.NameToLayer("Block");

        readonly BuildContext context;
        readonly BoardFitSettings fit;

        // World size of one cell. Offsets (heights, lifts) are scaled by it.
        public float CellSize { get; private set; } = 1f;

        public readonly List<Block> Blocks = new List<Block>();
        public readonly List<Door> Doors = new List<Door>();

        // Game events of this level. Block features listen here; gameplay code raises them.
        public LevelEvents Events => context.Events;

        public LevelBuilder( LevelSO levelSO, Grid grid, Transform parent = null,
                            GameObject floorPrefab = null, GameObject wallPrefab = null,
                            GameObject blockCellPrefab = null, GameObject doorPrefab = null,
                            FeatureVisualsSO featureVisuals = null, BoardFitSettings fit = null,
                            Material placeholderMaterial = null ) {
            this.fit = fit;
            this.levelSO = levelSO;
            this.grid = grid;
            this.parent = parent != null ? parent : grid != null ? grid.transform : null;
            this.floorPrefab = floorPrefab;
            this.wallPrefab = wallPrefab;
            this.blockCellPrefab = blockCellPrefab;
            this.doorPrefab = doorPrefab;
            context = new BuildContext(levelSO, this, new LevelEvents(), featureVisuals, placeholderMaterial);
        }

        public void BuildLevel() {
            if ( levelSO == null ) {
                Debug.LogError("LevelBuilder: no LevelSO assigned.");
                return;
            }

            Blocks.Clear();
            Doors.Clear();

            FitToScreen();
            Transform root = BoardRoot;
            CellSize = (grid != null ? grid.cellSize.x : 1f) * (root != null ? root.lossyScale.x : 1f);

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
            return origin + new Vector3(col + 0.5f, 0f, flippedRow + 0.5f) * CellSize;
        }

        // The transform that is scaled and moved to fit the screen. Spawned pieces must sit under it.
        Transform BoardRoot => grid != null ? grid.transform : parent;

        // Scales and centers the board root so the whole board, door ring included, fits inside
        // the screen's safe area minus padding, with cells no bigger than maxCellSize.
        // Assumes the camera looks down without yaw (screen right = +X, screen up = +Z) and the root isn't rotated.
        void FitToScreen() {
            if ( fit == null ) return;
            Camera cam = fit.camera != null ? fit.camera : Camera.main;
            Transform root = BoardRoot;
            if ( cam == null || root == null ) return;

            Rect safe = Screen.safeArea;
            float padX = safe.width * fit.paddingSide;
            Rect area = Rect.MinMaxRect(safe.xMin + padX, safe.yMin + safe.height * fit.paddingBottom,
                                        safe.xMax - padX, safe.yMax - safe.height * fit.paddingTop);
            if ( area.width <= 0f || area.height <= 0f ) return;

            // Project the padded rect onto the board plane. Taking the inner edges keeps this
            // correct for a perspective camera too, where the projection is a trapezoid.
            var plane = new Plane(Vector3.up, root.position);
            if ( !ScreenToPlane(cam, plane, new Vector2(area.xMin, area.yMin), out Vector3 bl) ||
                 !ScreenToPlane(cam, plane, new Vector2(area.xMax, area.yMin), out Vector3 br) ||
                 !ScreenToPlane(cam, plane, new Vector2(area.xMin, area.yMax), out Vector3 tl) ||
                 !ScreenToPlane(cam, plane, new Vector2(area.xMax, area.yMax), out Vector3 tr) ) return;
            float xMin = Mathf.Max(bl.x, tl.x), xMax = Mathf.Min(br.x, tr.x);
            float zMin = Mathf.Max(bl.z, br.z), zMax = Mathf.Min(tl.z, tr.z);

            // Board bounds in cells: the grid plus one outer cell on each side that has a door.
            HasDoorOn(out bool top, out bool bottom, out bool left, out bool right);
            float minX = left ? -1f : 0f, maxX = levelSO.maxCols + (right ? 1f : 0f);
            float minZ = bottom ? -1f : 0f, maxZ = levelSO.maxRows + (top ? 1f : 0f);

            float size = Mathf.Min((xMax - xMin) / (maxX - minX), (zMax - zMin) / (maxZ - minZ), fit.maxCellSize);
            if ( size <= 0f ) return;

            float gridCell = grid != null ? grid.cellSize.x : 1f;
            float parentScale = root.parent != null ? root.parent.lossyScale.x : 1f;
            root.localScale = Vector3.one * (size / gridCell / parentScale);

            Vector3 boardCenter = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f) * size;
            Vector3 areaCenter = new Vector3((xMin + xMax) * 0.5f, root.position.y, (zMin + zMax) * 0.5f);
            root.position = areaCenter - boardCenter;
        }

        static bool ScreenToPlane( Camera cam, Plane plane, Vector2 screen, out Vector3 point ) {
            Ray ray = cam.ScreenPointToRay(screen);
            bool hit = plane.Raycast(ray, out float distance);
            point = hit ? ray.GetPoint(distance) : Vector3.zero;
            return hit;
        }

        void HasDoorOn( out bool top, out bool bottom, out bool left, out bool right ) {
            top = bottom = left = right = false;
            if ( levelSO.doors == null ) return;
            foreach ( var door in levelSO.doors ) {
                switch ( door.side ) {
                    case BoardSide.Top: top = true; break;
                    case BoardSide.Bottom: bottom = true; break;
                    case BoardSide.Left: left = true; break;
                    default: right = true; break;
                }
            }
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
                Vector3 local = (world - (parent != null ? parent.position : Vector3.zero)) / CellSize;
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
                                  CellToWorld(r, c) + Vector3.down * (0.05f * CellSize), $"Floor_{r}_{c}", parent);
                            break;
                        case TileTypeId.Wall:
                            Spawn(wallPrefab, PrimitiveType.Cube, Vector3.one,
                                  CellToWorld(r, c) + Vector3.up * (0.5f * CellSize), $"Wall_{r}_{c}", parent);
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
                // One cell in size, so its cells and feature visuals come out cell-sized.
                root.transform.localScale = Vector3.one * ToLocalScale(parent);
                root.transform.position = CellToWorld(anchor.y, anchor.x);
                if ( BlockLayer >= 0 ) root.layer = BlockLayer;

                var pieces = new List<GameObject>();
                foreach ( var cell in cells ) {
                    GameObject piece = Spawn(blockCellPrefab, PrimitiveType.Cube, new Vector3(0.9f, 0.6f, 0.9f),
                                             CellToWorld(cell.y, cell.x) + Vector3.up * (0.3f * CellSize),
                                             $"Cell_{cell.y}_{cell.x}", root.transform);
                    // A cell must not carry its own Block: the input raycast hits the cell's collider and
                    // GetComponentInParent would grab that empty Block instead of the root's real one.
                    foreach ( var stray in piece.GetComponentsInChildren<Block>(true) ) Object.DestroyImmediate(stray);
                    // The raycast hits the cells' colliders, so they need the Block layer, not just the root.
                    if ( BlockLayer >= 0 ) SetLayerRecursive(piece, BlockLayer);
                    FitCellToBlock(piece, cell, cells);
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
                    Vector3 shape = horizontal ? new Vector3(1f, 0.3f, 0.3f) : new Vector3(0.3f, 0.3f, 1f);
                    // Pull the door piece back against the board edge instead of the middle of the outer cell.
                    Vector3 toBoard = (CellToWorld(Mathf.Clamp(row, 0, levelSO.maxRows - 1), Mathf.Clamp(col, 0, levelSO.maxCols - 1))
                                       - CellToWorld(row, col)) * 0.35f;

                    GameObject piece = Spawn(doorPrefab, PrimitiveType.Cube, Vector3.one,
                                             CellToWorld(row, col) + toBoard + Vector3.up * (0.15f * CellSize),
                                             $"Door_{i}_{door.side}_{index}", root.transform);
                    // The door's thin bar shape applies to a prefab too (treated as a unit cube, like block cells),
                    // so a plain 1x1x1 cube prefab comes out the right size on every side.
                    piece.transform.localScale = Vector3.Scale(piece.transform.localScale, shape);
                    pieces.Add(piece);
                }

                Door script = root.AddComponent<Door>();
                script.Initialize(door, context.Events, pieces);
                Doors.Add(script);
            }
        }

        // Gap between two different blocks, in cells. Each side of the seam gives up half of it.
        const float BlockGap = 0.08f;

        // Sizes one cell piece so a block reads as one shape: a side shared with a cell of the same block
        // reaches the cell edge (no seam inside the block), any other side pulls back by half of BlockGap
        // (a visible gap to the next block, even one of the same color). Height is left as it was.
        // Assumes a unit-sized mesh (like the Cube primitive) under a root that is one cell wide.
        void FitCellToBlock( GameObject piece, Vector2Int cell, List<Vector2Int> blockCells ) {
            float inset = BlockGap * 0.5f;
            bool Has( int dx, int dy ) => blockCells.Contains(new Vector2Int(cell.x + dx, cell.y + dy));

            // Cell edges in cells from the cell center: x = toward higher cols, y = toward higher rows.
            float left = Has(-1, 0) ? -0.5f : -0.5f + inset;
            float right = Has(1, 0) ? 0.5f : 0.5f - inset;
            float top = Has(0, -1) ? -0.5f : -0.5f + inset;
            float bottom = Has(0, 1) ? 0.5f : 0.5f - inset;

            // Board directions of one cell step, so this works with or without a Grid.
            Vector3 colStep = CellToWorld(cell.y, cell.x + 1) - CellToWorld(cell.y, cell.x);
            Vector3 rowStep = CellToWorld(cell.y + 1, cell.x) - CellToWorld(cell.y, cell.x);
            piece.transform.position += colStep * ((left + right) * 0.5f) + rowStep * ((top + bottom) * 0.5f);

            Vector3 scale = piece.transform.localScale;
            piece.transform.localScale = new Vector3(right - left, scale.y, bottom - top);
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

        // Local scale under 'holder' that makes one unit one cell wide. The fit scales the Grid,
        // which may not be the object the pieces are spawned under (e.g. a separate Level Loader).
        float ToLocalScale( Transform holder ) {
            float holderScale = holder != null ? holder.lossyScale.x : 1f;
            return holderScale > 0f ? CellSize / holderScale : 1f;
        }

        GameObject Spawn( GameObject prefab, PrimitiveType fallback, Vector3 fallbackScale,
                                Vector3 position, string name, Transform parent ) {
            GameObject instance;
            if ( prefab != null ) {
                // Keep the prefab's own rotation (a Quad floor is rotated 90° on X to lie flat).
                // Its scale counts in cells, so pieces fill their cells however the board is scaled.
                instance = Object.Instantiate(prefab, parent, false);
                instance.transform.localScale = prefab.transform.localScale * ToLocalScale(parent);
                instance.transform.position = position;
                // Lets you keep a disabled template object in the scene and still get active copies.
                instance.SetActive(true);
            }
            else {
                instance = GameObject.CreatePrimitive(fallback);
                instance.transform.SetParent(parent, false);
                instance.transform.position = position;
                instance.transform.localScale = fallbackScale * ToLocalScale(parent);
                if ( context.PlaceholderMaterial != null )
                    instance.GetComponent<Renderer>().sharedMaterial = context.PlaceholderMaterial;
            }
            instance.name = name;
            return instance;
        }

        static void SetLayerRecursive( GameObject target, int layer ) {
            foreach ( var t in target.GetComponentsInChildren<Transform>(true) ) t.gameObject.layer = layer;
        }
    }
}
