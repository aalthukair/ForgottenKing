using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Editor tooling for painting the karsiori Woods tiles onto a visual-only Tilemap
/// over every Arena platform without modifying any PlatformEntries / OneWayPlatform /
/// BoxCollider / AI tracking configurations.
/// </summary>
[InitializeOnLoad]
public static class ArenaPlatformTilemapTools
{
    const string TilesFolder = "Assets/IMPORTED/karsiori/TileMap/Tiles";
    const string PaletteAssetPath = "Assets/Resources/WoodsPlatformPalette.asset";
    const string CutoutMatAssetPath = "Assets/Resources/PlatformTileCutout.mat";
    const string CutoutShaderPath = "Assets/Resources/Shaders/PlatformTileCutout.shader";
    const string TilePalettePrefabPath = "Assets/IMPORTED/karsiori/TileMap/WoodsTilePalette.prefab";

    static ArenaPlatformTilemapTools()
    {
        // Defer asset creation until Unity finishes domain reload so AssetDatabase is ready.
        EditorApplication.delayCall += EnsureWoodsPaletteAssetSilently;
    }

    static void EnsureWoodsPaletteAssetSilently()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        EnsureWoodsPaletteAsset(forceRefresh: false);
        EnsureCutoutMaterialAsset();
    }

    public static Material EnsureCutoutMaterialAsset()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(CutoutMatAssetPath);
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(CutoutShaderPath)
                        ?? Shader.Find("ForgottenKing/PlatformTileCutout");
        if (shader == null) return existing;

        if (existing != null)
        {
            if (existing.shader != shader)
            {
                existing.shader = shader;
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();
            }
            return existing;
        }

        string dir = Path.GetDirectoryName(CutoutMatAssetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var mat = new Material(shader) { name = "PlatformTileCutout" };
        AssetDatabase.CreateAsset(mat, CutoutMatAssetPath);
        AssetDatabase.SaveAssets();
        return mat;
    }

    public static WoodsPlatformPalette EnsureWoodsPaletteAsset(bool forceRefresh)
    {
        var existing = AssetDatabase.LoadAssetAtPath<WoodsPlatformPalette>(PaletteAssetPath);
        if (existing != null && existing.HasAnyTiles && !forceRefresh)
            return existing;

        string dir = Path.GetDirectoryName(PaletteAssetPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        WoodsPlatformPalette pal = existing != null ? existing : ScriptableObject.CreateInstance<WoodsPlatformPalette>();

        // Floating mossy-stone platforms (1-tile tall, rounded cobble undersides)
        pal.floatingLeft   = LoadWoodsTile(29);
        pal.floatingMiddle = Compact(LoadWoodsTile(30), LoadWoodsTile(36), LoadWoodsTile(37));
        pal.floatingRight  = LoadWoodsTile(31);
        pal.floatingSingle = LoadWoodsTile(34);

        // Bottom forest floor (lush green grass top + deep dark earth foundation)
        pal.groundTopLeft      = LoadWoodsTile(65);
        pal.groundTopMiddle    = Compact(LoadWoodsTile(66), LoadWoodsTile(42), LoadWoodsTile(43), LoadWoodsTile(44));
        pal.groundTopAccent    = LoadWoodsTile(48);
        pal.groundTopRight     = LoadWoodsTile(67);
        pal.groundLeftEdge     = LoadWoodsTile(78);
        pal.groundFill         = LoadWoodsTile(79);
        pal.groundRightEdge    = LoadWoodsTile(80);
        pal.groundBottomLeft   = LoadWoodsTile(85);
        pal.groundBottomMiddle = LoadWoodsTile(86);
        pal.groundBottomRight  = LoadWoodsTile(87);

        // Side walls & ceiling
        pal.leftWallInner  = LoadWoodsTile(13); // cobbles facing right (inward)
        pal.rightWallInner = LoadWoodsTile(11); // cobbles facing left (inward)
        pal.thinWallColumn = LoadWoodsTile(59);
        pal.solidEarthFill = LoadWoodsTile(12);
        pal.ceilingLeft    = LoadWoodsTile(22);
        pal.ceilingMiddle  = LoadWoodsTile(23); // cobbles facing down (inward)
        pal.ceilingRight   = LoadWoodsTile(24);

        if (existing == null)
        {
            AssetDatabase.CreateAsset(pal, PaletteAssetPath);
        }
        else
        {
            EditorUtility.SetDirty(pal);
        }
        AssetDatabase.SaveAssets();
        return pal;
    }

    static TileBase LoadWoodsTile(int index)
    {
        return AssetDatabase.LoadAssetAtPath<TileBase>($"{TilesFolder}/Tilesheet - WOODS_{index}.asset");
    }

    static TileBase[] Compact(params TileBase[] tiles)
    {
        int count = 0;
        for (int i = 0; i < tiles.Length; i++)
            if (tiles[i] != null) count++;
        var arr = new TileBase[count];
        int k = 0;
        for (int i = 0; i < tiles.Length; i++)
            if (tiles[i] != null) arr[k++] = tiles[i];
        return arr;
    }

    [MenuItem("ForgottenKing/Paint Woods Tiles Over Platforms (Current Scene)")]
    public static void PaintWoodsTilesInCurrentScene()
    {
        EnsureCutoutMaterialAsset();
        var pal = EnsureWoodsPaletteAsset(forceRefresh: true);
        if (pal == null || !pal.HasAnyTiles)
        {
            Debug.LogError($"[ForgottenKing] Could not find Woods tile assets in '{TilesFolder}'.");
            return;
        }

        var mgr = Object.FindAnyObjectByType<ArenaPlatformTilemap>();
        if (mgr == null)
        {
            var gridGO = new GameObject("PlatformTilesGrid");
            Undo.RegisterCreatedObjectUndo(gridGO, "Create PlatformTilesGrid");
            mgr = gridGO.AddComponent<ArenaPlatformTilemap>();
        }
        else
        {
            Undo.RecordObject(mgr, "Paint Woods Tiles Over Platforms");
        }

        mgr.palette = pal;
        mgr.bakedInEditor = true;
        mgr.EnsureTilemapReady();

        // Record Undo on every platform MeshRenderer before hiding grayboxes.
        foreach (var col in Object.FindObjectsByType<BoxCollider>())
        {
            if (col == null || ((1 << col.gameObject.layer) & mgr.platformLayerMask.value) == 0) continue;
            var mr = col.GetComponent<MeshRenderer>();
            if (mr != null) Undo.RecordObject(mr, "Hide Graybox Platform MeshRenderer");
        }
        if (mgr.targetTilemap != null) Undo.RecordObject(mgr.targetTilemap, "Paint Woods Platform Tiles");

        int count = mgr.PaintAllPlatforms();
        EditorUtility.SetDirty(mgr);
        if (mgr.targetTilemap != null) EditorUtility.SetDirty(mgr.targetTilemap);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = mgr.targetTilemap != null ? mgr.targetTilemap.gameObject : mgr.gameObject;

        Debug.Log($"[ForgottenKing] Painted Woods Tilemap over {count} platforms/walls without altering any PlatformEntries, OneWayPlatform, or BoxCollider settings.");
    }

    [MenuItem("ForgottenKing/Restore Platform Graybox Cubes (Current Scene)")]
    public static void RestoreGrayboxMeshesInCurrentScene()
    {
        var mgr = Object.FindAnyObjectByType<ArenaPlatformTilemap>();
        int layerMask = mgr != null ? mgr.platformLayerMask.value : (1 << 6);

        int restored = 0;
        foreach (var col in Object.FindObjectsByType<BoxCollider>())
        {
            if (col == null || ((1 << col.gameObject.layer) & layerMask) == 0) continue;
            var mr = col.GetComponent<MeshRenderer>();
            if (mr != null && !mr.enabled)
            {
                Undo.RecordObject(mr, "Restore Graybox Platform MeshRenderer");
                mr.enabled = true;
                EditorUtility.SetDirty(mr);
                restored++;
            }
        }
        if (restored > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log($"[ForgottenKing] Restored {restored} graybox platform MeshRenderers.");
    }

    [MenuItem("ForgottenKing/Create Woods Tile Palette Asset")]
    public static void CreateWoodsTilePalettePrefab()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(TilePalettePrefabPath) != null)
        {
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(TilePalettePrefabPath);
            EditorGUIUtility.PingObject(Selection.activeObject);
            Debug.Log($"[ForgottenKing] Woods Tile Palette already exists at {TilePalettePrefabPath}.");
            return;
        }

        var root = new GameObject("WoodsTilePalette");
        var grid = root.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);

        var layer = new GameObject("Layer1");
        layer.transform.SetParent(root.transform, false);
        var tm = layer.AddComponent<Tilemap>();
        var tr = layer.AddComponent<TilemapRenderer>();
        tr.sortingOrder = 0;

        // Place all 88 Woods tiles neatly in a 16-column grid matching the original spritesheet layout.
        for (int i = 0; i <= 87; i++)
        {
            var tile = LoadWoodsTile(i);
            if (tile == null) continue;
            int col = i % 16;
            int row = -(i / 16);
            tm.SetTile(new Vector3Int(col, row, 0), tile);
        }

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, TilePalettePrefabPath);
        Object.DestroyImmediate(root);

        var gridPalette = ScriptableObject.CreateInstance<GridPalette>();
        gridPalette.name = "Palette Settings";
        gridPalette.cellSizing = GridPalette.CellSizing.Automatic;
        AssetDatabase.AddObjectToAsset(gridPalette, prefab);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Selection.activeObject = prefab;
        EditorGUIUtility.PingObject(prefab);
        Debug.Log($"[ForgottenKing] Created Tile Palette prefab at {TilePalettePrefabPath}. Open Window -> 2D -> Tile Palette to paint manually.");
    }
}

[CustomEditor(typeof(ArenaPlatformTilemap))]
public class ArenaPlatformTilemapInspector : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var mgr = (ArenaPlatformTilemap)target;
        EditorGUILayout.Space(8);

        if (GUILayout.Button("Repaint Tiles to Match Platforms", GUILayout.Height(30)))
        {
            Undo.RecordObject(mgr, "Repaint Woods Platform Tiles");
            if (mgr.targetTilemap != null) Undo.RecordObject(mgr.targetTilemap, "Repaint Woods Platform Tiles");
            mgr.bakedInEditor = true;
            int count = mgr.PaintAllPlatforms();
            EditorUtility.SetDirty(mgr);
            if (mgr.targetTilemap != null) EditorUtility.SetDirty(mgr.targetTilemap);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log($"[ForgottenKing] Repainted {count} platforms/walls.");
        }

        if (GUILayout.Button("Restore Graybox Platform Cubes"))
        {
            ArenaPlatformTilemapTools.RestoreGrayboxMeshesInCurrentScene();
        }
    }
}
