using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Builds the Chapter 2 Cave Hub scene (<c>Assets/Scenes/CaveHub.unity</c>) and Chapter 3 Dead Forest
/// scene (<c>Assets/Scenes/DeadForest.unity</c>) using the project's existing Cave Platformer Tileset,
/// Dark Platformer props, Forest background, Woods Tilemap platforms, Fantasy Wooden parchment GUI,
/// and Procedural Portal Effect assets, and registers all scenes in Build Settings.
/// </summary>
public static class StorySceneBuilder
{
    const string SourceArenaPath = "Assets/Scenes/Arena 1.unity";
    const string CaveHubPath     = "Assets/Scenes/CaveHub.unity";
    const string DeadForestPath  = "Assets/Scenes/DeadForest.unity";

    const string PortalPrefabPath     = "Assets/Procedural Portal Effect/Prefabs/Procedural Portal Effect.prefab";
    const string CaveTilesetPath      = "Assets/Cave Platformer Tileset/Enviroment sprite sheets/cave_tileset.png";
    const string MiscAnimSheetPath    = "Assets/Cave Platformer Tileset/Enviroment sprite sheets/objects_misc_animated.png";
    const string CaveBg04Path         = "Assets/Cave Platformer Tileset/Example stage layers/bg_04_dungeon_b.png";
    const string CaveBg05Path         = "Assets/Cave Platformer Tileset/Example stage layers/bg_05_cave_b.png";
    const string CaveBg06Path         = "Assets/Cave Platformer Tileset/Example stage layers/bg_06_caveinside_b.png";
    const string CaveTopsPath         = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/parallax_cave_tops/parallax_cave_tops_blueish.png";
    const string CaveBgObjRock1Path   = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/bg_objects/bg_objects_01.png";
    const string CaveBgObjRock2Path   = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/bg_objects/bg_objects_02.png";
    const string CaveBgObjRoot1Path   = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/bg_objects/bg_objects_11.png";
    const string CaveBgObjRoot2Path   = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/bg_objects/bg_objects_13.png";
    const string ForgottenStatuePath  = "Assets/Dark Platformer/Sprites/Extra/statue.png";
    const string ParchmentPath        = "Assets/Resources/UI/ParchmentBoard.png";
    const string DustMotesPrefabPath  = "Assets/Dark Platformer/Prefabs/Particles/DustMotesCalm.prefab";
    const string LeavesPrefabPath     = "Assets/Dark Platformer/Prefabs/Particles/FallingLeaves.prefab";
    const string CutoutMatPath        = "Assets/Resources/PlatformTileCutout.mat";

    [MenuItem("ForgottenKing/Story/Build Cave Hub & Dead Forest Scenes")]
    public static void BuildAllStoryScenes()
    {
        BuildCaveHubScene();
        BuildDeadForestScene();
        UpdateBuildSettings();

        EditorSceneManager.OpenScene(CaveHubPath, OpenSceneMode.Single);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[StorySceneBuilder] Built CaveHub.unity, DeadForest.unity, and updated Build Settings.");
    }

    // ==================== 1. CAVE HUB (CHAPTER 2: THE SHATTER) ====================

    [MenuItem("ForgottenKing/Story/Build Cave Hub Scene Only")]
    public static void BuildCaveHubScene()
    {
        EnsureDirectories();

        // Start from a clean copy of Arena 1 so the Player, HUD Canvas, CameraFollow,
        // Global Volume, and GameSystems (FXKit, TimeController, PhysicsLayers, etc.) match 100%.
        if (File.Exists(CaveHubPath)) AssetDatabase.DeleteAsset(CaveHubPath);
        AssetDatabase.CopyAsset(SourceArenaPath, CaveHubPath);
        AssetDatabase.Refresh();

        Scene scene = EditorSceneManager.OpenScene(CaveHubPath, OpenSceneMode.Single);

        // Remove arena combat-only objects so the Cave Hub is a calm, atmospheric exploration hub
        DestroyRootsByName(scene,
            "A*", "Backgrounds", "Platform", "Platform (1)", "Platform (2)", "Platform (3)",
            "leftPlatform", "rightPlatform", "upperPlatform", "midPlatform", "middlePlatform", "centerPlatform",
            "PlatformTilesGrid", "ArenaPlatformTilemap", "Enemy", "Enemy(Clone)");

        // Destroy ANY remaining arena platform objects (regardless of name) except the 4 outer bounds
        var keepBounds = new HashSet<string> { "bottomPlatform", "leftWall", "rightWall", "topWall" };
        var extraPlatformsToDestroy = new HashSet<GameObject>();
        foreach (var pe in Object.FindObjectsByType<PlatformEntries>(FindObjectsInactive.Include))
        {
            if (pe != null && !keepBounds.Contains(pe.gameObject.name))
                extraPlatformsToDestroy.Add(pe.gameObject);
        }
        foreach (var owp in Object.FindObjectsByType<OneWayPlatform>(FindObjectsInactive.Include))
        {
            if (owp != null && !keepBounds.Contains(owp.gameObject.name))
                extraPlatformsToDestroy.Add(owp.gameObject);
        }
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go == null || keepBounds.Contains(go.name)) continue;
            if (go.layer == 6 && go.GetComponent<BoxCollider>() != null &&
                go.GetComponent<PlayerController>() == null && go.GetComponent<Enemy>() == null)
            {
                extraPlatformsToDestroy.Add(go);
            }
        }
        foreach (var go in extraPlatformsToDestroy)
        {
            if (go != null) Object.DestroyImmediate(go);
        }

        // Strip SpawnController from GameSystems & remove PlatformEntries/OneWayPlatform from bottomPlatform
        foreach (var sc in Object.FindObjectsByType<SpawnController>(FindObjectsInactive.Include))
            Object.DestroyImmediate(sc);
        foreach (var pe in Object.FindObjectsByType<PlatformEntries>(FindObjectsInactive.Include))
            Object.DestroyImmediate(pe);
        foreach (var owp in Object.FindObjectsByType<OneWayPlatform>(FindObjectsInactive.Include))
            Object.DestroyImmediate(owp);

        // Configure solid dark cave floor and invisible outer walls
        ConfigureCaveBounds(scene);

        // Configure moody midnight-blue cave lighting & camera backdrop
        ConfigureCaveLightingAndCamera();

        // Paint crisp pixel-art blueish cave stone Tilemap over floor & stepped cave ledges
        BuildCaveStoneTilemap();

        // Build layered cave background (dungeon stone -> cave arches -> cave interior -> stalactite ceiling -> dark rocks & roots)
        BuildCaveBackdropAndProps();

        // Build animated campfires + warm lights
        var hopeLights = BuildCaveBraziers();

        // Build the Forgotten silhouettes in the dark
        BuildForgottenFigures(out Transform[] forgottenTransforms, out WorldInteractable[] forgottenInteracts);

        // Build the Closed Shatter (left), Scholar's Pinned Letter, Monumental Sealed Door (center), and 3 Arena Portals (right)
        var portalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PortalPrefabPath);

        var (closedVisual, closedInteract) = BuildPortalLandmark(
            portalPrefab, "ClosedShatterPortal", new Vector3(-26f, 3.2f, 0.35f), new Vector3(2.8f, 3.8f, 1f),
            new Color(0.55f, 0.78f, 1.0f, 1f), new Color(0.02f, 0.05f, 0.12f, 1f), new Color(0.18f, 0.42f, 0.72f, 1f),
            active: false, signText: "THE SHATTER\n(SEALED)", promptLabel: "INSPECT CLOSED SHATTER",
            subtitle: "One-way rift from the Upper World", accent: new Color(0.62f, 0.80f, 1f));

        var (letterInteract, letterGlow) = BuildScholarLetterProp(new Vector3(-12.5f, 0.5f, 0.05f), "ScholarLetter", "READ SCHOLAR'S LETTER", "Pinned to the rock with a dagger", "SCHOLAR'S\nLETTER");

        var (doorInteract, keyholes, chamberLights) = BuildSealedKingDoor(new Vector3(0f, 0.5f, 0.6f));

        var (p1Visual, p1Interact) = BuildPortalLandmark(
            portalPrefab, "Portal_Arena1_DeadForest", new Vector3(12f, 3.3f, 0.35f), new Vector3(3.2f, 4.4f, 1f),
            new Color(0.32f, 0.96f, 0.72f, 1f), new Color(0.02f, 0.14f, 0.12f, 1f), new Color(0.12f, 0.76f, 0.56f, 1f),
            active: true, signText: "ARENA I\nTHE DEAD FOREST", promptLabel: "ENTER THE DEAD FOREST",
            subtitle: "Arena I • 5 Levels • Clue I & Key I", accent: new Color(0.36f, 0.96f, 0.74f));

        var (p2Visual, p2Interact) = BuildPortalLandmark(
            portalPrefab, "Portal_Arena2_SunkenCrypt", new Vector3(20.5f, 3.3f, 0.35f), new Vector3(3.0f, 4.1f, 1f),
            new Color(0.35f, 0.56f, 0.98f, 1f), new Color(0.02f, 0.04f, 0.14f, 1f), new Color(0.10f, 0.24f, 0.58f, 1f),
            active: false, signText: "ARENA II\nTHE SUNKEN CRYPT\n(SEALED)", promptLabel: "INSPECT SUNKEN CRYPT PORTAL",
            subtitle: "Dormant • Coming Soon", accent: new Color(0.45f, 0.65f, 1f));

        var (p3Visual, p3Interact) = BuildPortalLandmark(
            portalPrefab, "Portal_Arena3_EmberSpire", new Vector3(28.5f, 3.3f, 0.35f), new Vector3(3.0f, 4.1f, 1f),
            new Color(1.0f, 0.42f, 0.22f, 1f), new Color(0.14f, 0.03f, 0.02f, 1f), new Color(0.65f, 0.18f, 0.08f, 1f),
            active: false, signText: "ARENA III\nTHE EMBER SPIRE\n(SEALED)", promptLabel: "INSPECT EMBER SPIRE PORTAL",
            subtitle: "Dormant • Coming Soon", accent: new Color(1f, 0.48f, 0.25f));

        // Spawn points
        var spRoot = new GameObject("HubSpawnPoints");
        var entrySp = new GameObject("Spawn_EntryFromShatter").transform;
        entrySp.SetParent(spRoot.transform);
        entrySp.position = new Vector3(-21.5f, 2.8f, 0f);

        var returnSp = new GameObject("Spawn_ReturnFromDeadForest").transform;
        returnSp.SetParent(spRoot.transform);
        returnSp.position = new Vector3(11.5f, 2.8f, 0f);

        // Place Player cleanly at entry spawn
        var player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null)
        {
            player.transform.position = entrySp.position;
        }

        // Wire CaveHubController
        var ctrlGO = new GameObject("CaveHubController");
        var hub = ctrlGO.AddComponent<CaveHubController>();
        hub.entrySpawnPoint = entrySp;
        hub.returnFromForestSpawnPoint = returnSp;
        hub.closedShatterInteractable = closedInteract;
        hub.scholarLetterInteractable = letterInteract;
        hub.sealedDoorInteractable = doorInteract;
        hub.portal1ForestInteractable = p1Interact;
        hub.portal2CryptInteractable = p2Interact;
        hub.portal3SpireInteractable = p3Interact;
        hub.forgottenInteractables = forgottenInteracts;
        hub.closedShatterVisual = closedVisual;
        hub.portal1Visual = p1Visual;
        hub.portal2Visual = p2Visual;
        hub.portal3Visual = p3Visual;
        hub.keyholeRenderers = keyholes;
        hub.scholarLetterGlow = letterGlow;
        hub.forgottenFigures = forgottenTransforms;
        hub.chamberLights = chamberLights;
        hub.hopeLights = hopeLights;
        hub.deadForestSceneName = "DeadForest";

        // Atmospheric floating cave dust particles
        var dustPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DustMotesPrefabPath);
        if (dustPrefab != null)
        {
            var dust = (GameObject)PrefabUtility.InstantiatePrefab(dustPrefab);
            dust.name = "CaveDustMotes";
            dust.transform.position = new Vector3(0f, 6f, 1.5f);
            dust.transform.localScale = new Vector3(3.5f, 2.2f, 1f);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, CaveHubPath);
        Debug.Log("[StorySceneBuilder] Saved " + CaveHubPath);
    }

    // ==================== 2. DEAD FOREST (CHAPTER 3: ARENA 1) ====================

    [MenuItem("ForgottenKing/Story/Build Dead Forest Scene Only")]
    public static void BuildDeadForestScene()
    {
        EnsureDirectories();

        // Clone Arena 1 so 100% of the working Player, A* graph, Platform.prefab entries,
        // OneWayPlatforms, Forest Background, Woods Tilemap, and SpawnController remain intact.
        if (File.Exists(DeadForestPath)) AssetDatabase.DeleteAsset(DeadForestPath);
        AssetDatabase.CopyAsset(SourceArenaPath, DeadForestPath);
        AssetDatabase.Refresh();

        Scene scene = EditorSceneManager.OpenScene(DeadForestPath, OpenSceneMode.Single);

        // Configure SpawnController for DeadForestController orchestration
        var spawner = Object.FindAnyObjectByType<SpawnController>();
        if (spawner != null)
        {
            spawner.spawnOnStart = false;
            spawner.autoAdvanceRounds = false;
            spawner.showRoundUI = false;
        }

        // Bake the Woods pixel-art Tilemap directly into DeadForest.unity so mossy platforms
        // render crisply in both Edit Mode and Play Mode while leaving all PlatformEntries,
        // OneWayPlatform, BoxCollider, and A* graph data 100% untouched.
        Physics.SyncTransforms();
        var woodsPalette = AssetDatabase.LoadAssetAtPath<WoodsPlatformPalette>("Assets/Resources/WoodsPlatformPalette.asset");
        if (woodsPalette != null && woodsPalette.HasAnyTiles)
        {
            var existingTileMgr = Object.FindAnyObjectByType<ArenaPlatformTilemap>();
            if (existingTileMgr != null) Object.DestroyImmediate(existingTileMgr.gameObject);

            var gridGO = new GameObject("PlatformTilesGrid");
            var tileMgr = gridGO.AddComponent<ArenaPlatformTilemap>();
            tileMgr.palette = woodsPalette;
            tileMgr.skinSideWalls = false;
            tileMgr.skinCeiling = false;
            tileMgr.hideGrayboxMeshes = true;
            tileMgr.PaintAllPlatforms();
            tileMgr.bakedInEditor = true;
        }

        // Keep left/right/top invisible boundary walls hidden without touching their colliders
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go == null) continue;
            if (go.name == "leftWall" || go.name == "rightWall" || go.name == "topWall")
            {
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
        }

        // Add subtle dead-forest particle atmosphere (zero foreground sprites blocking Forest_background!)
        BuildDeadForestProps();

        var portalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PortalPrefabPath);

        // Level Advance Portal (spawns on right side after clearing Levels 1-4)
        var (lvlVisual, lvlInteract) = BuildPortalLandmark(
            portalPrefab, "ForestLevelPortal", new Vector3(23f, 3.3f, 0.35f), new Vector3(3.2f, 4.4f, 1f),
            new Color(0.32f, 0.96f, 0.72f, 1f), new Color(0.02f, 0.14f, 0.12f, 1f), new Color(0.12f, 0.76f, 0.56f, 1f),
            active: true, signText: "NEXT LEVEL", promptLabel: "ENTER NEXT LEVEL",
            subtitle: "Proceed deeper into the Dead Forest", accent: new Color(0.36f, 0.96f, 0.74f));
        lvlVisual.gameObject.SetActive(false);

        // Return to Cave Hub Portal (spawns after defeating Level 5 Boss: The Warden)
        var (retVisual, retInteract) = BuildPortalLandmark(
            portalPrefab, "ForestReturnToCavePortal", new Vector3(23f, 3.3f, 0.35f), new Vector3(3.4f, 4.6f, 1f),
            new Color(0.45f, 0.85f, 1.0f, 1f), new Color(0.02f, 0.06f, 0.18f, 1f), new Color(0.16f, 0.52f, 0.95f, 1f),
            active: false, signText: "RETURN TO\nTHE CAVE HUB", promptLabel: "RETURN TO THE CAVE HUB",
            subtitle: "Carry Key I to the Sealed Chamber Door", accent: new Color(0.48f, 0.86f, 1f));
        retVisual.gameObject.SetActive(false);

        // Torn Scholar Journal Page (appears on Level 2: Hanging Roots)
        var (tornInteract, _) = BuildScholarLetterProp(new Vector3(-2f, 0.5f, 0.05f), "TornScholarPage", "READ TORN JOURNAL PAGE", "Dropped by the Scholar", "TORN JOURNAL\nPAGE");
        tornInteract.gameObject.SetActive(false);

        // Clue I & Key I Relic Altar (appears after defeating The Warden on Level 5)
        var altarInteract = BuildKeyRewardAltar(new Vector3(12f, 0.5f, 0.15f));
        altarInteract.gameObject.SetActive(false);

        // Wire DeadForestController
        var ctrlGO = new GameObject("DeadForestController");
        var forest = ctrlGO.AddComponent<DeadForestController>();
        forest.spawner = spawner;
        forest.mainDirectionalLight = Object.FindAnyObjectByType<Light>();
        forest.playerLevelStartPosition = new Vector3(-21.4f, 4.5f, 0f);
        forest.caveHubSceneName = "CaveHub";
        forest.levelPortalObject = lvlVisual.gameObject;
        forest.levelPortalVisual = lvlVisual;
        forest.levelPortalInteractable = lvlInteract;
        forest.returnPortalObject = retVisual.gameObject;
        forest.returnPortalVisual = retVisual;
        forest.returnPortalInteractable = retInteract;
        forest.tornPageObject = tornInteract.gameObject;
        forest.tornPageInteractable = tornInteract;
        forest.rewardAltarObject = altarInteract.gameObject;
        forest.rewardAltarInteractable = altarInteract;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, DeadForestPath);
        Debug.Log("[StorySceneBuilder] Saved " + DeadForestPath);
    }

    // ==================== 3. BUILD SETTINGS ====================

    [MenuItem("ForgottenKing/Story/Update Build Settings")]
    public static void UpdateBuildSettings()
    {
        var ordered = new List<string>
        {
            CaveHubPath,
            DeadForestPath,
            "Assets/Scenes/Arena 1.unity",
            "Assets/Scenes/Arena 2.unity",
            "Assets/Scenes/Arena 3.unity",
            "Assets/Scenes/SampleScene.unity"
        };

        var buildScenes = new List<EditorBuildSettingsScene>();
        foreach (var path in ordered)
        {
            if (File.Exists(path))
            {
                buildScenes.Add(new EditorBuildSettingsScene(path, true));
            }
        }
        EditorBuildSettings.scenes = buildScenes.ToArray();
        Debug.Log($"[StorySceneBuilder] Updated Build Settings with {buildScenes.Count} scenes (0 = CaveHub, 1 = DeadForest).");
    }

    // ==================== HELPERS ====================

    static void EnsureDirectories()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder("Assets/Resources/CaveTiles"))
            AssetDatabase.CreateFolder("Assets/Resources", "CaveTiles");
        if (!AssetDatabase.IsValidFolder("Assets/Resources/PortalMaterials"))
            AssetDatabase.CreateFolder("Assets/Resources", "PortalMaterials");
    }

    static void DestroyRootsByName(Scene scene, params string[] names)
    {
        var set = new HashSet<string>(names);
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go != null && set.Contains(go.name))
            {
                Object.DestroyImmediate(go);
            }
        }
    }

    static void ConfigureCaveBounds(Scene scene)
    {
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go == null) continue;
            if (go.name == "bottomPlatform")
            {
                go.transform.position = new Vector3(0f, 0f, 0f);
                go.transform.localScale = new Vector3(72f, 1f, 4f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "leftWall")
            {
                go.transform.position = new Vector3(-34f, 12f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "rightWall")
            {
                go.transform.position = new Vector3(34f, 12f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "topWall")
            {
                go.transform.position = new Vector3(0f, 22f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
        }
    }

    static void ConfigureCaveLightingAndCamera()
    {
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.035f, 0.07f, 1f);
            cam.transform.position = new Vector3(-16f, 6.5f, -26.5f);
        }

        foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (light.type == LightType.Directional)
            {
                light.color = new Color(0.46f, 0.56f, 0.82f);
                light.intensity = 0.55f;
            }
        }
    }

    static void BuildCaveStoneTilemap()
    {
        Sprite topStoneA = LoadSubSprite(CaveTilesetPath, "tileset-cave_64");
        Sprite topStoneB = LoadSubSprite(CaveTilesetPath, "tileset-cave_65");
        if (topStoneA == null) topStoneA = LoadSubSprite(CaveTilesetPath, "tileset-cave_0");
        if (topStoneB == null) topStoneB = topStoneA;

        // 16x16 @ 100 PPU dark midnight-indigo stone texture matching cave_tileset cell size exactly (no stripes!)
        Sprite bedrockSprite = EnsureCaveBedrock16SpriteAsset();

        Tile topTileA = EnsureTileAsset("Assets/Resources/CaveTiles/CaveTopStone.asset", topStoneA);
        Tile topTileB = EnsureTileAsset("Assets/Resources/CaveTiles/CaveTopStoneB.asset", topStoneB);
        Tile fillTile = EnsureTileAsset("Assets/Resources/CaveTiles/CaveFillStone.asset", bedrockSprite);

        var gridGO = new GameObject("CaveStoneTilesGrid");
        gridGO.transform.position = new Vector3(0f, -0.5f, 0.5f);
        gridGO.transform.localScale = new Vector3(6.25f, 6.25f, 1f); // 16px @ 100 PPU = 0.16u * 6.25 = 1.0u!
        var grid = gridGO.AddComponent<Grid>();
        grid.cellSize = new Vector3(0.16f, 0.16f, 0f);

        var tmGO = new GameObject("CaveStoneTilemap");
        tmGO.transform.SetParent(gridGO.transform, false);
        var tm = tmGO.AddComponent<Tilemap>();
        var tr = tmGO.AddComponent<TilemapRenderer>();
        var cutoutMat = AssetDatabase.LoadAssetAtPath<Material>(CutoutMatPath);
        if (cutoutMat != null) tr.sharedMaterial = cutoutMat;
        tr.sortingOrder = 0;

        // Paint floor x = -38..+37, y = 0 (blueish cave stone top crust) and y = -1..-5 (seamless dark bedrock)
        for (int x = -38; x <= 37; x++)
        {
            Tile tTop = ((x & 1) == 0) ? topTileA : topTileB;
            if (tTop != null) tm.SetTile(new Vector3Int(x, 0, 0), tTop);
            for (int y = -1; y >= -5; y--)
            {
                if (fillTile != null) tm.SetTile(new Vector3Int(x, y, 0), fillTile);
            }
        }
        tm.RefreshAllTiles();
    }

    static void BuildCaveBackdropAndProps()
    {
        var root = new GameObject("CaveEnvironment");

        Sprite bg04 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBg04Path);
        Sprite bg05 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBg05Path);
        Sprite bg06 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBg06Path);
        Sprite tops = AssetDatabase.LoadAssetAtPath<Sprite>(CaveTopsPath);
        Sprite rock1 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBgObjRock1Path);
        Sprite rock2 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBgObjRock2Path);
        Sprite root1 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBgObjRoot1Path);
        Sprite root2 = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBgObjRoot2Path);

        // Tile cave layers smoothly across x = -30, 0, +30 so there are zero empty gaps
        float[] xs = { -30f, 0f, 30f };
        for (int i = 0; i < xs.Length; i++)
        {
            if (bg04 != null)
                CreateSpriteObj(root.transform, $"CaveLayer_Deep_{i}", bg04, new Vector3(xs[i], 6.0f, 18f), new Vector3(4.5f, 4.5f, 1f), new Color(0.18f, 0.20f, 0.30f, 1f), -30);
            if (bg05 != null)
                CreateSpriteObj(root.transform, $"CaveLayer_Mid_{i}", bg05, new Vector3(xs[i], 6.5f, 14f), new Vector3(4.5f, 4.5f, 1f), new Color(0.28f, 0.32f, 0.45f, 1f), -20);
            if (bg06 != null)
                CreateSpriteObj(root.transform, $"CaveLayer_Near_{i}", bg06, new Vector3(xs[i], 6.5f, 10f), new Vector3(4.5f, 4.5f, 1f), new Color(0.45f, 0.48f, 0.62f, 1f), -10);
            if (tops != null)
                CreateSpriteObj(root.transform, $"CaveCeiling_{i}", tops, new Vector3(xs[i], 19.5f, 4f), new Vector3(4.5f, -4.5f, 1f), new Color(0.22f, 0.25f, 0.36f, 1f), -5);
        }

        // Cave boulders & twisted roots along the floor (kept clear of Scholar's Letter and portals)
        float[] rockXs = { -29.5f, -17.5f, -9.2f, -6.2f, 6.8f, 15.8f, 24.5f, 31.5f };
        for (int i = 0; i < rockXs.Length; i++)
        {
            Sprite r = (i % 2 == 0) ? rock1 : rock2;
            if (r != null)
            {
                float s = (i % 3 == 0) ? 7.0f : 5.5f;
                CreateSpriteObj(root.transform, $"CaveBoulder_{i}", r, new Vector3(rockXs[i], 0.9f, 1.8f), new Vector3(s, s, 1f), new Color(0.62f, 0.66f, 0.80f, 1f), -3);
            }
        }

        float[] rootXs = { -23.2f, -10.2f, -3.8f, 4.2f, 17.5f, 26f };
        for (int i = 0; i < rootXs.Length; i++)
        {
            Sprite rt = (i % 2 == 0) ? root1 : root2;
            if (rt != null)
                CreateSpriteObj(root.transform, $"CaveRoots_{i}", rt, new Vector3(rootXs[i], 1.15f, 1.4f), new Vector3(6.2f, 6.2f, 1f), new Color(0.55f, 0.58f, 0.72f, 1f), -2);
        }
    }

    static Light[] BuildCaveBraziers()
    {
        var fireFrames = new List<Sprite>();
        for (int i = 21; i <= 26; i++)
        {
            Sprite s = LoadSubSprite(MiscAnimSheetPath, $"objects-animated-1_{i}");
            if (s != null) fireFrames.Add(s);
        }

        var root = new GameObject("CaveBraziers");
        float[] xs = { -14.8f, -4.8f, 4.8f, 15.8f, 24.5f };
        var hopeLights = new List<Light>();

        for (int i = 0; i < xs.Length; i++)
        {
            var go = new GameObject($"CaveBrazier_{i}");
            go.transform.SetParent(root.transform);
            go.transform.position = new Vector3(xs[i], 1.15f, 0.8f);
            go.transform.localScale = new Vector3(7.5f, 7.5f, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            if (fireFrames.Count > 0) sr.sprite = fireFrames[0];
            sr.sortingOrder = -1;

            var anim = go.AddComponent<SpriteFrameAnimator>();
            anim.frames = fireFrames.ToArray();
            anim.fps = 9f;

            var lightGO = new GameObject("FireLight");
            lightGO.transform.SetParent(go.transform, false);
            lightGO.transform.localPosition = new Vector3(0f, 0.18f, -0.35f);
            var lt = lightGO.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.62f, 0.24f);
            lt.range = 14f;
            lt.intensity = (i == 0) ? 2.4f : 1.5f;
            if (i != 0) hopeLights.Add(lt);
        }

        return hopeLights.ToArray();
    }

    static void BuildForgottenFigures(out Transform[] transforms, out WorldInteractable[] interactables)
    {
        Sprite statue = AssetDatabase.LoadAssetAtPath<Sprite>(ForgottenStatuePath);
        var root = new GameObject("TheForgotten");

        float[] xs = { -18.5f, -8.0f, 7.2f, 17.6f };
        var tList = new List<Transform>();
        var iList = new List<WorldInteractable>();

        for (int i = 0; i < xs.Length; i++)
        {
            var go = new GameObject($"Forgotten_{i + 1}");
            go.transform.SetParent(root.transform);
            go.transform.position = new Vector3(xs[i], 1.95f, 0.85f);
            float dir = (i % 2 == 0) ? -1f : 1f;
            go.transform.localScale = new Vector3(dir * 0.26f, 0.26f, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = statue;
            sr.color = new Color(0.92f, 0.95f, 1.0f, 0.92f);
            sr.sortingOrder = -1;

            var inter = go.AddComponent<WorldInteractable>();
            inter.promptLabel = "SPEAK TO THE FORGOTTEN";
            inter.secondarySubtitle = "A silent shadow with empty eyes";
            inter.accentColor = new Color(0.65f, 0.72f, 0.88f, 1f);
            inter.interactRadius = 2.6f;
            inter.promptOffset = new Vector3(0f, 2.3f, 0f);
            inter.priority = -1;

            tList.Add(go.transform);
            iList.Add(inter);
        }

        transforms = tList.ToArray();
        interactables = iList.ToArray();
    }

    static (WorldInteractable interact, SpriteRenderer glow) BuildScholarLetterProp(
        Vector3 pos,
        string name = "ScholarLetter",
        string promptLabel = "READ SCHOLAR'S LETTER",
        string subtitle = "Pinned to the rock with a dagger",
        string worldSignText = "SCHOLAR'S\nLETTER")
    {
        var go = new GameObject(name);
        go.transform.position = pos;

        // Stone rock pedestal the letter is pinned onto
        Sprite rockSprite = AssetDatabase.LoadAssetAtPath<Sprite>(CaveBgObjRock1Path);
        if (rockSprite != null)
        {
            CreateSpriteObj(go.transform, "LetterRockPedestal", rockSprite, new Vector3(0f, 0.55f, 0.15f), new Vector3(5.2f, 5.2f, 1f), new Color(0.68f, 0.72f, 0.86f, 1f), 0);
        }

        // Crisp glowing parchment note pinned high & cleanly visible
        EnsureSpriteImport(ParchmentPath, 100f);
        Sprite parch = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);
        if (parch == null) parch = EnsureWhiteSquareSpriteAsset();
        var noteGO = new GameObject("NoteVisual");
        noteGO.transform.SetParent(go.transform, false);
        noteGO.transform.localPosition = new Vector3(0f, 1.65f, -0.05f);
        noteGO.transform.localRotation = Quaternion.Euler(0f, 0f, -6f);
        noteGO.transform.localScale = new Vector3(0.24f, 0.26f, 1f);
        var noteSR = noteGO.AddComponent<SpriteRenderer>();
        noteSR.sprite = parch;
        noteSR.color = Color.white;
        noteSR.sortingOrder = 4;

        // Golden glow halo
        var glowGO = new GameObject("LetterGlow");
        glowGO.transform.SetParent(go.transform, false);
        glowGO.transform.localPosition = new Vector3(0f, 1.65f, 0.02f);
        glowGO.transform.localScale = new Vector3(0.30f, 0.32f, 1f);
        var glowSR = glowGO.AddComponent<SpriteRenderer>();
        glowSR.sprite = parch;
        glowSR.color = new Color(1f, 0.86f, 0.38f, 0.72f);
        glowSR.sortingOrder = 3;

        if (!string.IsNullOrEmpty(worldSignText))
        {
            CreateWorldSign(go.transform, worldSignText, new Vector3(0f, 3.25f, -0.2f), new Color(1f, 0.90f, 0.52f));
        }

        var ltGO = new GameObject("LetterLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 1.6f, -1.2f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(1f, 0.82f, 0.40f);
        lt.range = 9f;
        lt.intensity = 2.6f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = promptLabel;
        inter.secondarySubtitle = subtitle;
        inter.accentColor = new Color(1f, 0.85f, 0.38f, 1f);
        inter.interactRadius = 3.2f;
        inter.promptOffset = new Vector3(0f, 3.8f, 0f);
        inter.priority = 2;

        return (inter, glowSR);
    }

    static (WorldInteractable doorInteract, SpriteRenderer[] keyholes, Light[] chamberLights) BuildSealedKingDoor(Vector3 pos)
    {
        var doorGO = new GameObject("KingsChamber_SealedDoor");
        doorGO.transform.position = pos;

        Sprite square = EnsureWhiteSquareSpriteAsset();

        // Outer stone frame
        CreateSpriteObj(doorGO.transform, "DoorFrameOuter", square, new Vector3(0f, 3.8f, 0.25f), new Vector3(6.6f, 7.6f, 1f), new Color(0.16f, 0.17f, 0.24f, 1f), -4);
        // Inner obsidian double door
        CreateSpriteObj(doorGO.transform, "DoorLeafLeft",  square, new Vector3(-1.32f, 3.45f, 0.20f), new Vector3(2.55f, 6.7f, 1f), new Color(0.07f, 0.08f, 0.13f, 1f), -3);
        CreateSpriteObj(doorGO.transform, "DoorLeafRight", square, new Vector3( 1.32f, 3.45f, 0.20f), new Vector3(2.55f, 6.7f, 1f), new Color(0.07f, 0.08f, 0.13f, 1f), -3);
        // Royal lintel & trim
        CreateSpriteObj(doorGO.transform, "DoorTrimTop",   square, new Vector3(0f, 7.0f, 0.15f), new Vector3(6.8f, 0.45f, 1f), new Color(0.42f, 0.36f, 0.24f, 1f), -2);
        CreateSpriteObj(doorGO.transform, "DoorSeam",      square, new Vector3(0f, 3.45f, 0.15f), new Vector3(0.10f, 6.7f, 1f), new Color(0.32f, 0.28f, 0.20f, 1f), -2);

        // 3 Keyhole sockets (Key 1 = Dead Forest, Key 2 = Sunken Crypt, Key 3 = Ember Spire)
        var keyholes = new SpriteRenderer[3];
        float[] kx = { -1.35f, 0f, 1.35f };
        for (int i = 0; i < 3; i++)
        {
            CreateSpriteObj(doorGO.transform, $"KeyholeBorder_{i + 1}", square, new Vector3(kx[i], 3.1f, 0.12f), new Vector3(0.72f, 1.05f, 1f), new Color(0.45f, 0.38f, 0.25f, 1f), -2);
            var kh = CreateSpriteObj(doorGO.transform, $"KeyholeSocket_{i + 1}", square, new Vector3(kx[i], 3.1f, 0.10f), new Vector3(0.46f, 0.78f, 1f), new Color(0.18f, 0.20f, 0.28f, 1f), -1);
            keyholes[i] = kh;
        }

        CreateWorldSign(doorGO.transform, "THE KING'S CHAMBER\nTHREE KEYS SEAL THE DOOR", new Vector3(0f, 8.2f, 0f), new Color(0.92f, 0.82f, 0.54f));

        // Dramatic lights flanking the sealed door
        var lights = new List<Light>();
        float[] lx = { -2.8f, 2.8f };
        for (int i = 0; i < lx.Length; i++)
        {
            var lgo = new GameObject($"ChamberLight_{i}");
            lgo.transform.SetParent(doorGO.transform, false);
            lgo.transform.localPosition = new Vector3(lx[i], 4.8f, -2.0f);
            var lt = lgo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(0.45f, 0.62f, 0.95f);
            lt.range = 18f;
            lt.intensity = 1.6f;
            lights.Add(lt);
        }

        var inter = doorGO.AddComponent<WorldInteractable>();
        inter.promptLabel = "INSPECT SEALED DOOR";
        inter.secondarySubtitle = "0 / 3 Keys Placed";
        inter.accentColor = new Color(0.92f, 0.78f, 0.42f, 1f);
        inter.interactRadius = 3.8f;
        inter.promptOffset = new Vector3(0f, 5.2f, 0f);
        inter.priority = 3;

        return (inter, keyholes, lights.ToArray());
    }

    static (PortalVisualController visual, WorldInteractable interact) BuildPortalLandmark(
        GameObject portalPrefab,
        string objName,
        Vector3 pos,
        Vector3 scale,
        Color outer,
        Color innerA,
        Color innerB,
        bool active,
        string signText,
        string promptLabel,
        string subtitle,
        Color accent)
    {
        GameObject go;
        if (portalPrefab != null)
        {
            go = (GameObject)PrefabUtility.InstantiatePrefab(portalPrefab);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
        }

        go.name = objName;
        go.transform.position = pos;
        go.transform.localScale = scale;

        Color sparkColor = Color.Lerp(outer, Color.white, 0.4f);

        // Assign a dedicated native URP Procedural Portal material asset so every portal renders
        // with its exact glowing swirling colour in both Edit Mode and Play Mode (zero URP magenta!).
        var portalRenderer = go.GetComponentInChildren<Renderer>();
        if (portalRenderer != null)
        {
            Material urpPortalMat = EnsureURPPortalMaterialAsset(objName, outer, innerA, innerB, sparkColor, active);
            if (urpPortalMat != null)
                portalRenderer.sharedMaterial = urpPortalMat;
        }

        var ltGO = new GameObject("PortalLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 0f, -0.8f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.range = 12f;
        lt.color = outer;
        lt.intensity = active ? 3.2f : 0.45f;

        var pvc = go.AddComponent<PortalVisualController>();
        pvc.outerColor = outer;
        pvc.innerColorA = innerA;
        pvc.innerColorB = innerB;
        pvc.sparkColor = sparkColor;
        pvc.isActivePortal = active;
        pvc.portalLight = lt;

        if (!string.IsNullOrEmpty(signText))
        {
            var signAnchor = new GameObject("SignAnchor");
            signAnchor.transform.SetParent(go.transform, false);
            signAnchor.transform.localScale = new Vector3(1f / Mathf.Max(0.1f, scale.x), 1f / Mathf.Max(0.1f, scale.y), 1f);
            CreateWorldSign(signAnchor.transform, signText, new Vector3(0f, scale.y * 0.84f, -0.2f), active ? Color.Lerp(outer, Color.white, 0.35f) : new Color(0.60f, 0.64f, 0.72f));
        }

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = promptLabel;
        inter.secondarySubtitle = subtitle;
        inter.accentColor = accent;
        inter.interactRadius = 3.2f;
        inter.promptOffset = new Vector3(0f, 2.7f, 0f);
        inter.priority = active ? 2 : 1;

        return (pvc, inter);
    }

    static WorldInteractable BuildKeyRewardAltar(Vector3 pos)
    {
        var go = new GameObject("Key1_Clue1_RewardAltar");
        go.transform.position = pos;

        Sprite chest = LoadSubSprite(MiscAnimSheetPath, "objects-animated-1_33");
        if (chest == null) chest = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);

        var chestGO = new GameObject("RelicChest");
        chestGO.transform.SetParent(go.transform, false);
        chestGO.transform.localPosition = new Vector3(0f, 0.72f, 0f);
        chestGO.transform.localScale = new Vector3(8.5f, 8.5f, 1f);
        var sr = chestGO.AddComponent<SpriteRenderer>();
        sr.sprite = chest;
        sr.sortingOrder = 2;

        var ltGO = new GameObject("RelicLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 1.5f, -1.2f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(1f, 0.86f, 0.34f);
        lt.range = 12f;
        lt.intensity = 3.5f;

        CreateWorldSign(go.transform, "CLUE I & KEY I", new Vector3(0f, 2.6f, -0.2f), new Color(1f, 0.90f, 0.42f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "CLAIM CLUE I & KEY I";
        inter.secondarySubtitle = "The King's Order dropped by The Warden";
        inter.accentColor = new Color(1f, 0.88f, 0.35f, 1f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 3.2f, 0f);
        inter.priority = 5;

        return inter;
    }

    static void BuildDeadForestProps()
    {
        var root = new GameObject("DeadForestAtmosphere");

        // Falling dead leaves particles across the forest (clean atmosphere, never obscures Forest_background)
        var leavesPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeavesPrefabPath);
        if (leavesPrefab != null)
        {
            var leaves = (GameObject)PrefabUtility.InstantiatePrefab(leavesPrefab);
            leaves.name = "DeadForestFallingLeaves";
            leaves.transform.SetParent(root.transform);
            leaves.transform.position = new Vector3(0f, 16f, 2f);
            leaves.transform.localScale = new Vector3(3.2f, 2.0f, 1f);
        }

        // Subtle misty forest spores drifting through the canopy
        var dustPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DustMotesPrefabPath);
        if (dustPrefab != null)
        {
            var dust = (GameObject)PrefabUtility.InstantiatePrefab(dustPrefab);
            dust.name = "DeadForestMistMotes";
            dust.transform.SetParent(root.transform);
            dust.transform.position = new Vector3(0f, 7f, 2.2f);
            dust.transform.localScale = new Vector3(3.5f, 2.2f, 1f);
        }
    }

    static SpriteRenderer CreateSpriteObj(Transform parent, string name, Sprite sprite, Vector3 localPos, Vector3 localScale, Color tint, int sortingOrder)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = tint;
        sr.sortingOrder = sortingOrder;
        return sr;
    }

    static void CreateWorldSign(Transform parent, string text, Vector3 localPos, Color color)
    {
        var go = new GameObject("WorldSign");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.fontSize = 42;
        tm.characterSize = 0.11f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.fontStyle = FontStyle.Bold;
        tm.color = color;
        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null) mr.sortingOrder = 10;
    }

    static Sprite LoadSubSprite(string sheetPath, string spriteName)
    {
        var all = AssetDatabase.LoadAllAssetsAtPath(sheetPath);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] is Sprite s && s.name == spriteName) return s;
        }
        return null;
    }

    static Tile EnsureTileAsset(string assetPath, Sprite sprite)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Tile>(assetPath);
        if (existing != null)
        {
            existing.sprite = sprite;
            EditorUtility.SetDirty(existing);
            return existing;
        }
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.None;
        AssetDatabase.CreateAsset(tile, assetPath);
        return tile;
    }

    static Sprite EnsureWhiteSquareSpriteAsset()
    {
        const string texPath = "Assets/Resources/CaveTiles/CaveSolidWhite.png";
        if (!File.Exists(texPath))
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = Color.white;
            tex.SetPixels(px);
            tex.Apply();
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        }

        var importer = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (importer != null && (importer.textureType != TextureImporterType.Sprite || importer.spritePixelsToUnits != 4f))
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spritePixelsToUnits = 4f; // 4x4 @ 4 PPU = 1.0 x 1.0 world units!
            importer.filterMode = FilterMode.Point;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(texPath);
    }

    static Sprite EnsureCaveBedrock16SpriteAsset()
    {
        const string texPath = "Assets/Resources/CaveTiles/CaveBedrock16.png";
        // Deterministic 16x16 dark midnight-indigo pixel-art stone texture matching cave_tileset 100 PPU
        var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        Color baseStone = new Color(0.11f, 0.115f, 0.175f, 1f);
        Color darkCrack = new Color(0.08f, 0.085f, 0.135f, 1f);
        Color litSpeck  = new Color(0.155f, 0.165f, 0.245f, 1f);

        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            int h = (x * 73856093 ^ y * 19349663) & 31;
            Color c = baseStone;
            if (h == 3 || h == 11 || h == 23 || (y == 7 && (x == 3 || x == 4 || x == 11)) || (y == 13 && (x == 8 || x == 9)))
                c = darkCrack;
            else if (h == 5 || h == 19)
                c = litSpeck;
            tex.SetPixel(x, y, c);
        }
        tex.Apply();
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);

        var importer = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsToUnits = 100f; // Matches cave_tileset.png (16px @ 100 PPU = 0.16u local = 1.0u world)
            importer.filterMode = FilterMode.Point;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(texPath);
    }

    static Material EnsureURPPortalMaterialAsset(string portalName, Color outer, Color innerA, Color innerB, Color spark, bool active)
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/Shaders/URPProceduralPortal.shader")
                        ?? Shader.Find("ForgottenKing/URPProceduralPortal");
        if (shader == null)
        {
            Debug.LogWarning("[StorySceneBuilder] URPProceduralPortal.shader not found yet.");
            return null;
        }

        string matPath = $"Assets/Resources/PortalMaterials/{portalName}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, matPath);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        mat.SetFloat("_MeshExpand", 1.0f);
        mat.SetVector("_Size", new Vector4(0.65f, 1.0f, 0f, 0f));
        mat.SetFloat("_OuterFrameWidth", 0.18f);
        mat.SetFloat("_InnerFrameOffset", 0.075f);
        mat.SetFloat("_InnerFrameWidth", 0.05f);
        mat.SetFloat("_OuterHaloWidth", 0.22f);
        mat.SetColor("_HoleColor", new Color(0.01f, 0.01f, 0.02f, 1f));
        PortalVisualController.ApplyPaletteToMaterial(mat, outer, innerA, innerB, spark, active);

        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void EnsureSpriteImport(string assetPath, float ppu)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null) return;
        if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsToUnits = ppu;
            importer.SaveAndReimport();
        }
    }
}
