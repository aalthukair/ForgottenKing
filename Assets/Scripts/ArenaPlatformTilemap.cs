using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Non-destructively paints the Woods pixel-art tiles onto a dedicated visual-only Unity
/// <see cref="Tilemap"/> aligned to every platform's 3D <see cref="BoxCollider"/> bounds.
///
/// Safety guarantees for the Enemy AI tracking system:
/// - NEVER modifies, renames, reparents, moves, or deletes any <see cref="PlatformEntries"/>,
///   <see cref="OneWayPlatform"/>, <see cref="BoxCollider"/>, child entry waypoints, layers, or A* graph.
/// - Creates a separate Layer-0 visual <see cref="Tilemap"/> with NO collider.
/// - Only toggles <see cref="MeshRenderer.enabled"/> off on the underlying graybox cubes.
/// </summary>
public class ArenaPlatformTilemap : MonoBehaviour
{
    public static ArenaPlatformTilemap Instance { get; private set; }

    static bool sceneHookRegistered;

    [Header("Tile References")]
    [Tooltip("Palette asset auto-loaded from Resources/WoodsPlatformPalette if left unassigned.")]
    public WoodsPlatformPalette palette;

    [Header("Tilemap Target")]
    [Tooltip("Child Tilemap used for visual platform tiles (no collider).")]
    public Tilemap targetTilemap;
    [Tooltip("Sorting order for the platform TilemapRenderer (0 matches scene default; Z-depth handles front/back cleanly via AlphaTest).")]
    public int sortingOrder = 0;
    [Tooltip("World Z depth of the visual tilemap plane (at +0.5: cleanly behind z=0 characters and in front of z=+16..+21 backgrounds).")]
    public float tilemapZ = 0.5f;

    [Header("Platform Matching")]
    [Tooltip("Layers scanned for platform/wall BoxColliders (default: layer 6 = Ground).")]
    public LayerMask platformLayerMask = 1 << 6;
    [Tooltip("Disable the graybox MeshRenderer on each skinned platform while keeping its 3D BoxCollider untouched.")]
    public bool hideGrayboxMeshes = true;
    [Tooltip("Paint rocky tiles over vertical arena boundary walls (leftWall / rightWall).")]
    public bool skinSideWalls = false;
    [Tooltip("Paint rocky underside tiles over ceiling geometry (topWall).")]
    public bool skinCeiling = false;
    [Tooltip("Extra visual-only rows of dark forest earth painted below bottomPlatform.")]
    [Range(0, 8)] public int bottomGroundExtraDepth = 4;
    [Tooltip("Extra visual-only columns/rows of solid earth behind outer walls and above ceiling.")]
    [Range(0, 6)] public int outerWallExtraThickness = 2;

    [Header("Editor Baking")]
    [Tooltip("When true, Play Mode preserves the Tilemap saved in the scene (including any custom Tile Palette edits) instead of regenerating it.")]
    public bool bakedInEditor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        Instance = null;
        sceneHookRegistered = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoBootstrap()
    {
        if (!sceneHookRegistered)
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
            sceneHookRegistered = true;
        }
        EnsureInCurrentScene();
    }

    static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureInCurrentScene();
    }

    static void EnsureInCurrentScene()
    {
        var existing = UnityEngine.Object.FindAnyObjectByType<ArenaPlatformTilemap>();
        if (existing != null)
        {
            Instance = existing;
            if (!existing.bakedInEditor)
            {
                existing.PaintAllPlatforms();
            }
            else
            {
                existing.EnsureTilemapReady();
                if (existing.hideGrayboxMeshes)
                    existing.SetPlatformGrayboxMeshesVisible(false);
            }
            return;
        }

        // Never auto-paint forest Woods grass inside non-forest story scenes (Cave Hub, Sunken Crypt, Kingdom Town, Forbidden Library).
        var activeScene = SceneManager.GetActiveScene();
        if (activeScene.IsValid() &&
            (activeScene.name.IndexOf("Cave", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
             activeScene.name.IndexOf("Crypt", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
             activeScene.name.IndexOf("Kingdom", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
             activeScene.name.IndexOf("Library", System.StringComparison.OrdinalIgnoreCase) >= 0))
            return;

        // Only auto-create in arena scenes that actually have gameplay platforms/spawner.
        bool hasArena = UnityEngine.Object.FindAnyObjectByType<SpawnController>() != null
                        || UnityEngine.Object.FindAnyObjectByType<PlatformEntries>() != null;
        if (!hasArena) return;

        var pal = Resources.Load<WoodsPlatformPalette>("WoodsPlatformPalette");
        if (pal == null || !pal.HasAnyTiles) return;

        var gridGO = new GameObject("PlatformTilesGrid");
        var mgr = gridGO.AddComponent<ArenaPlatformTilemap>();
        mgr.palette = pal;
        mgr.PaintAllPlatforms();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (!bakedInEditor)
        {
            PaintAllPlatforms();
        }
        else
        {
            EnsureTilemapReady();
            if (hideGrayboxMeshes)
                SetPlatformGrayboxMeshesVisible(false);
        }
    }

    Material runtimeTileMat;

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (runtimeTileMat != null)
        {
            if (Application.isPlaying) Destroy(runtimeTileMat);
            else DestroyImmediate(runtimeTileMat);
            runtimeTileMat = null;
        }
    }

    /// <summary>Ensures this object has a 1x1 Grid aligned at y = -0.5 and a collider-free visual Tilemap child.</summary>
    public Tilemap EnsureTilemapReady()
    {
        // Align grid origin to y = -0.5 so integer rows match 1-unit platforms centered at integer Y (e.g. y=0 -> [-0.5, +0.5]).
        transform.position = new Vector3(0f, -0.5f, tilemapZ);
        transform.rotation = Quaternion.identity;
        transform.localScale = Vector3.one;
        gameObject.layer = 0; // Default layer — never Ground (6), so A* and 3D physics ignore it completely.

        var grid = GetComponent<Grid>();
        if (grid == null) grid = gameObject.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellGap = Vector3.zero;
        grid.cellLayout = GridLayout.CellLayout.Rectangle;
        grid.cellSwizzle = GridLayout.CellSwizzle.XYZ;

        if (targetTilemap == null)
        {
            var existingChild = transform.Find("PlatformTilemap");
            if (existingChild != null) targetTilemap = existingChild.GetComponent<Tilemap>();
        }

        if (targetTilemap == null)
        {
            var tmGO = new GameObject("PlatformTilemap");
            tmGO.transform.SetParent(transform, false);
            tmGO.layer = 0;
            targetTilemap = tmGO.AddComponent<Tilemap>();
            tmGO.AddComponent<TilemapRenderer>();
        }

        targetTilemap.gameObject.layer = 0;
        targetTilemap.tileAnchor = new Vector3(0.5f, 0.5f, 0f);

        var renderer = targetTilemap.GetComponent<TilemapRenderer>();
        if (renderer == null) renderer = targetTilemap.gameObject.AddComponent<TilemapRenderer>();
        renderer.sortingOrder = sortingOrder;
        renderer.mode = TilemapRenderer.Mode.Chunk;

        // Always use our unlit AlphaTest cutout material (never Unity's 2D Sprite-Lit-Default, which renders black in 3D URP).
        bool needsMat = renderer.sharedMaterial == null ||
                        renderer.sharedMaterial.shader == null ||
                        renderer.sharedMaterial.shader.name != "ForgottenKing/PlatformTileCutout";
        if (needsMat)
        {
            Material sharedAssetMat = Resources.Load<Material>("PlatformTileCutout");
            if (sharedAssetMat != null)
            {
                renderer.sharedMaterial = sharedAssetMat;
            }
            else
            {
                Shader cutout = Resources.Load<Shader>("Shaders/PlatformTileCutout")
                                ?? Shader.Find("ForgottenKing/PlatformTileCutout")
                                ?? Shader.Find("Sprites/Default");
                if (cutout != null)
                {
                    if (runtimeTileMat == null || runtimeTileMat.shader != cutout)
                    {
                        runtimeTileMat = new Material(cutout)
                        {
                            name = "PlatformTilemap_Cutout",
                            hideFlags = HideFlags.DontSave
                        };
                    }
                    renderer.sharedMaterial = runtimeTileMat;
                }
            }
        }

        return targetTilemap;
    }

    /// <summary>
    /// Scans all Ground-layer platform BoxColliders in the scene, paints crisp Woods tiles
    /// matching each collider's exact world bounds, and hides only the graybox MeshRenderers.
    /// </summary>
    public int PaintAllPlatforms()
    {
        if (palette == null)
            palette = Resources.Load<WoodsPlatformPalette>("WoodsPlatformPalette");
        if (palette == null || !palette.HasAnyTiles)
        {
            Debug.LogWarning("[ArenaPlatformTilemap] WoodsPlatformPalette not found or empty. Run 'ForgottenKing/Paint Woods Tiles Over Platforms' in Unity Editor.");
            return 0;
        }

        var tm = EnsureTilemapReady();
        tm.ClearAllTiles();

        var platforms = CollectPlatformColliders();
        if (platforms.Count == 0) return 0;

        // Classify platforms so walls/ceiling/ground paint first, and floating platforms paint cleanly on top.
        var walls = new List<BoxCollider>();
        var ceilings = new List<BoxCollider>();
        var floors = new List<BoxCollider>();
        var floaters = new List<BoxCollider>();

        float lowestFloorY = float.PositiveInfinity;
        for (int i = 0; i < platforms.Count; i++)
        {
            var b = platforms[i].bounds;
            if (b.size.x >= b.size.y && b.min.y < lowestFloorY)
                lowestFloorY = b.min.y;
        }

        for (int i = 0; i < platforms.Count; i++)
        {
            var col = platforms[i];
            Bounds b = col.bounds;
            string n = col.gameObject.name.ToLowerInvariant();
            bool isOneWay = col.GetComponent<OneWayPlatform>() != null;
            bool hasEntries = col.GetComponent<PlatformEntries>() != null;

            bool isVerticalWall = b.size.y > b.size.x * 1.5f;
            bool isTopCeiling = !isVerticalWall && !isOneWay && !hasEntries &&
                                (n.Contains("top") || n.Contains("ceil") || b.center.y > lowestFloorY + 18f);
            bool isBottomFloor = !isVerticalWall && !isTopCeiling && !isOneWay &&
                                 (n.Contains("bottom") || n.Contains("floor") || Mathf.Abs(b.min.y - lowestFloorY) < 1.25f);

            if (isVerticalWall)
                walls.Add(col);
            else if (isTopCeiling)
                ceilings.Add(col);
            else if (isBottomFloor)
                floors.Add(col);
            else
                floaters.Add(col);
        }

        Vector3 origin = transform.position;
        int skinnedCount = 0;

        // 1. Paint vertical boundary walls
        if (skinSideWalls)
        {
            for (int i = 0; i < walls.Count; i++)
            {
                PaintVerticalWall(tm, walls[i].bounds, origin);
                SetGrayboxVisible(walls[i], !hideGrayboxMeshes);
                skinnedCount++;
            }
        }

        // 2. Paint ceiling
        if (skinCeiling)
        {
            for (int i = 0; i < ceilings.Count; i++)
            {
                PaintCeiling(tm, ceilings[i].bounds, origin);
                SetGrayboxVisible(ceilings[i], !hideGrayboxMeshes);
                skinnedCount++;
            }
        }

        // 3. Paint main bottom ground floor (with lush grass top + dark forest earth depth below)
        for (int i = 0; i < floors.Count; i++)
        {
            PaintBottomFloor(tm, floors[i].bounds, origin);
            SetGrayboxVisible(floors[i], !hideGrayboxMeshes);
            skinnedCount++;
        }

        // 4. Paint floating one-way platforms last so caps stay crisp and never overwritten
        for (int i = 0; i < floaters.Count; i++)
        {
            PaintFloatingPlatform(tm, floaters[i].bounds, origin);
            SetGrayboxVisible(floaters[i], !hideGrayboxMeshes);
            skinnedCount++;
        }

        tm.CompressBounds();
        tm.RefreshAllTiles();
        return skinnedCount;
    }

    /// <summary>Toggles only the graybox MeshRenderer visibility on all Ground-layer platform cubes.</summary>
    public void SetPlatformGrayboxMeshesVisible(bool visible)
    {
        var platforms = CollectPlatformColliders();
        for (int i = 0; i < platforms.Count; i++)
        {
            Bounds b = platforms[i].bounds;
            string n = platforms[i].gameObject.name.ToLowerInvariant();
            bool isWall = b.size.y > b.size.x * 1.5f;
            bool isCeil = !isWall && (n.Contains("top") || n.Contains("ceil"));

            if (isWall && !skinSideWalls) continue;
            if (isCeil && !skinCeiling) continue;
            SetGrayboxVisible(platforms[i], visible);
        }
    }

    static void SetGrayboxVisible(BoxCollider col, bool visible)
    {
        if (col == null) return;
        var mr = col.GetComponent<MeshRenderer>();
        if (mr != null) mr.enabled = visible;
    }

    List<BoxCollider> CollectPlatformColliders()
    {
        var result = new List<BoxCollider>();
        var all = UnityEngine.Object.FindObjectsByType<BoxCollider>();
        for (int i = 0; i < all.Length; i++)
        {
            var col = all[i];
            if (col == null || !col.enabled || col.isTrigger) continue;
            if (((1 << col.gameObject.layer) & platformLayerMask.value) == 0) continue;
            if (col.GetComponent<PlayerController>() != null || col.GetComponent<Enemy>() != null) continue;
            result.Add(col);
        }
        return result;
    }

    void PaintFloatingPlatform(Tilemap tm, Bounds b, Vector3 origin)
    {
        int minX = Mathf.RoundToInt(b.min.x - origin.x);
        int maxX = Mathf.RoundToInt(b.max.x - origin.x) - 1;
        int minY = Mathf.RoundToInt(b.min.y - origin.y);
        int maxY = Mathf.RoundToInt(b.max.y - origin.y) - 1;
        if (maxX < minX) maxX = minX;
        if (maxY < minY) maxY = minY;

        int width = maxX - minX + 1;
        int height = maxY - minY + 1;

        if (height <= 1)
        {
            for (int x = minX; x <= maxX; x++)
            {
                TileBase tile;
                if (width == 1)
                    tile = palette.floatingSingle != null ? palette.floatingSingle : palette.floatingLeft;
                else if (x == minX)
                    tile = palette.floatingLeft;
                else if (x == maxX)
                    tile = palette.floatingRight;
                else
                    tile = PickVariant(palette.floatingMiddle, x, maxY);

                if (tile != null) tm.SetTile(new Vector3Int(x, maxY, 0), tile);
            }
            return;
        }

        // Multi-row floating block: grass top + earth body + rocky underside
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            TileBase tile;
            if (y == maxY)
            {
                if (x == minX) tile = palette.groundTopLeft;
                else if (x == maxX) tile = palette.groundTopRight;
                else tile = PickVariant(palette.groundTopMiddle, x, y);
            }
            else if (y == minY)
            {
                if (x == minX) tile = palette.groundBottomLeft;
                else if (x == maxX) tile = palette.groundBottomRight;
                else tile = palette.groundBottomMiddle;
            }
            else
            {
                if (x == minX) tile = palette.groundLeftEdge;
                else if (x == maxX) tile = palette.groundRightEdge;
                else tile = palette.groundFill;
            }
            if (tile != null) tm.SetTile(new Vector3Int(x, y, 0), tile);
        }
    }

    void PaintBottomFloor(Tilemap tm, Bounds b, Vector3 origin)
    {
        int minX = Mathf.RoundToInt(b.min.x - origin.x);
        int maxX = Mathf.RoundToInt(b.max.x - origin.x) - 1;
        int topY = Mathf.RoundToInt(b.max.y - origin.y) - 1;
        int baseMinY = Mathf.RoundToInt(b.min.y - origin.y);
        int bottomY = baseMinY - bottomGroundExtraDepth;

        for (int x = minX; x <= maxX; x++)
        {
            // Top walkable grass surface
            TileBase topTile;
            if (x == minX)
                topTile = palette.groundTopLeft;
            else if (x == maxX)
                topTile = palette.groundTopRight;
            else if (palette.groundTopAccent != null && Hash(x, topY) % 13 == 0)
                topTile = palette.groundTopAccent;
            else
                topTile = PickVariant(palette.groundTopMiddle, x, topY);

            if (topTile != null) tm.SetTile(new Vector3Int(x, topY, 0), topTile);

            // Deep solid earth underneath (visual depth, no collider)
            for (int y = topY - 1; y >= bottomY; y--)
            {
                TileBase subTile;
                if (y == bottomY)
                {
                    if (x == minX) subTile = palette.groundBottomLeft;
                    else if (x == maxX) subTile = palette.groundBottomRight;
                    else subTile = palette.groundBottomMiddle;
                }
                else
                {
                    if (x == minX) subTile = palette.groundLeftEdge;
                    else if (x == maxX) subTile = palette.groundRightEdge;
                    else subTile = palette.groundFill != null ? palette.groundFill : palette.solidEarthFill;
                }

                if (subTile != null) tm.SetTile(new Vector3Int(x, y, 0), subTile);
            }
        }
    }

    void PaintVerticalWall(Tilemap tm, Bounds b, Vector3 origin)
    {
        bool isLeftWall = b.center.x < 0f;
        int minY = Mathf.RoundToInt(b.min.y - origin.y) - bottomGroundExtraDepth;
        int maxY = Mathf.RoundToInt(b.max.y - origin.y) - 1 + outerWallExtraThickness;

        // Place the cobble face symmetrically right along the playable arena edges
        int faceX = isLeftWall
            ? Mathf.RoundToInt(b.center.x - origin.x) - 1
            : Mathf.RoundToInt(b.center.x - origin.x);

        TileBase faceTile = isLeftWall
            ? (palette.leftWallInner != null ? palette.leftWallInner : palette.thinWallColumn)
            : (palette.rightWallInner != null ? palette.rightWallInner : palette.thinWallColumn);

        TileBase fillTile = palette.solidEarthFill != null ? palette.solidEarthFill : palette.groundFill;

        for (int y = minY; y <= maxY; y++)
        {
            if (faceTile != null) tm.SetTile(new Vector3Int(faceX, y, 0), faceTile);

            if (fillTile != null)
            {
                for (int k = 1; k <= outerWallExtraThickness; k++)
                {
                    int bx = isLeftWall ? (faceX - k) : (faceX + k);
                    tm.SetTile(new Vector3Int(bx, y, 0), fillTile);
                }
            }
        }
    }

    void PaintCeiling(Tilemap tm, Bounds b, Vector3 origin)
    {
        int minX = Mathf.RoundToInt(b.min.x - origin.x) - outerWallExtraThickness;
        int maxX = Mathf.RoundToInt(b.max.x - origin.x) - 1 + outerWallExtraThickness;
        int bottomY = Mathf.RoundToInt(b.min.y - origin.y);
        int topY = Mathf.RoundToInt(b.max.y - origin.y) - 1 + outerWallExtraThickness;

        TileBase ceilTile = palette.ceilingMiddle != null ? palette.ceilingMiddle : palette.solidEarthFill;
        TileBase fillTile = palette.solidEarthFill != null ? palette.solidEarthFill : palette.groundFill;

        for (int x = minX; x <= maxX; x++)
        {
            if (ceilTile != null) tm.SetTile(new Vector3Int(x, bottomY, 0), ceilTile);
            for (int y = bottomY + 1; y <= topY; y++)
            {
                if (fillTile != null) tm.SetTile(new Vector3Int(x, y, 0), fillTile);
            }
        }
    }

    static TileBase PickVariant(TileBase[] list, int x, int y)
    {
        if (list == null || list.Length == 0) return null;
        int h = Hash(x, y);
        return list[h % list.Length];
    }

    static int Hash(int x, int y)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263;
            h = (h ^ (h >> 13)) * 1274126177;
            return (h ^ (h >> 16)) & 0x7FFFFFFF;
        }
    }
}
