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
    const string SourceArenaPath  = "Assets/Scenes/Arena 1.unity";
    const string SourceArena2Path = "Assets/Scenes/Arena 2.unity";
    const string CaveHubPath      = "Assets/Scenes/CaveHub.unity";
    const string DeadForestPath   = "Assets/Scenes/DeadForest.unity";
    const string SunkenCryptPath  = "Assets/Scenes/SunkenCrypt.unity";

    const string CryptBg04Path    = "Assets/Cave Platformer Tileset/Example stage layers/bg_04_dungeon_g.png";
    const string CryptBg05Path    = "Assets/Cave Platformer Tileset/Example stage layers/bg_05_cave_g.png";
    const string CryptBg06Path    = "Assets/Cave Platformer Tileset/Example stage layers/bg_06_caveinside_g.png";
    const string CryptTopsPath    = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/parallax_cave_tops/parallax_cave_tops_greenish.png";
    const string CryptWaterDir    = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/water_animated/water_animated_";
    const string CryptFountainDir = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/objects_fountain_animated/objects_fountain_animated_";
    const string CryptChestDir    = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/objects_bigchest_animated/objects_bigchest_animated_";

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

    [MenuItem("ForgottenKing/Story/Build All Story Scenes (Upper World, Cave Hub, Dead Forest & Sunken Crypt)")]
    public static void BuildAllStoryScenes()
    {
        UpperWorldSceneBuilder.BuildKingdomTownScene();
        UpperWorldSceneBuilder.BuildForbiddenLibraryScene();
        BuildCaveHubScene();
        BuildDeadForestScene();
        BuildSunkenCryptScene();
        UpdateBuildSettings();

        EditorSceneManager.OpenScene("Assets/Scenes/KingdomTown.unity", OpenSceneMode.Single);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[StorySceneBuilder] Built KingdomTown, ForbiddenLibrary, CaveHub, DeadForest, SunkenCrypt, and updated Build Settings.");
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
            portalPrefab, "Portal_Arena2_SunkenCrypt", new Vector3(20.5f, 3.3f, 0.35f), new Vector3(3.2f, 4.4f, 1f),
            new Color(0.36f, 0.72f, 1.0f, 1f), new Color(0.02f, 0.06f, 0.20f, 1f), new Color(0.14f, 0.48f, 0.98f, 1f),
            active: true, signText: "ARENA II\nTHE SUNKEN CRYPT", promptLabel: "ENTER THE SUNKEN CRYPT",
            subtitle: "Arena II • 5 Levels • Clue II & Key II", accent: new Color(0.42f, 0.76f, 1f));

        var (p3Visual, p3Interact) = BuildPortalLandmark(
            portalPrefab, "Portal_Arena3_EmberSpire", new Vector3(28.5f, 3.3f, 0.35f), new Vector3(3.0f, 4.1f, 1f),
            new Color(1.0f, 0.42f, 0.22f, 1f), new Color(0.14f, 0.03f, 0.02f, 1f), new Color(0.65f, 0.18f, 0.08f, 1f),
            active: false, signText: "ARENA III\nTHE EMBER SPIRE\n(SEALED)", promptLabel: "INSPECT EMBER SPIRE PORTAL",
            subtitle: "Dormant • Coming Soon", accent: new Color(1f, 0.48f, 0.25f));

        // Spawn points (y = 4.6 matches the Player's feet-to-pivot collider height cleanly)
        var spRoot = new GameObject("HubSpawnPoints");
        var entrySp = new GameObject("Spawn_EntryFromShatter").transform;
        entrySp.SetParent(spRoot.transform);
        entrySp.position = new Vector3(-21.5f, 4.6f, 0f);

        var returnSp = new GameObject("Spawn_ReturnFromDeadForest").transform;
        returnSp.SetParent(spRoot.transform);
        returnSp.position = new Vector3(11.5f, 4.6f, 0f);

        var returnCryptSp = new GameObject("Spawn_ReturnFromSunkenCrypt").transform;
        returnCryptSp.SetParent(spRoot.transform);
        returnCryptSp.position = new Vector3(20.0f, 4.6f, 0f);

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
        hub.returnFromCryptSpawnPoint = returnCryptSp;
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
        hub.sunkenCryptSceneName = "SunkenCrypt";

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

    // ==================== 3. SUNKEN CRYPT (CHAPTER 4: ARENA II) ====================

    [MenuItem("ForgottenKing/Story/Build Sunken Crypt Scene Only")]
    public static void BuildSunkenCryptScene()
    {
        EnsureDirectories();

        // Clone Arena 2 so its unique tiered royal crypt platform geometry (bottom + wide gallery + upper dais),
        // PlatformEntries, BoxColliders, A* graph, SpawnController, Player, and HUD remain 100% intact.
        if (File.Exists(SunkenCryptPath)) AssetDatabase.DeleteAsset(SunkenCryptPath);
        string src = File.Exists(SourceArena2Path) ? SourceArena2Path : SourceArenaPath;
        AssetDatabase.CopyAsset(src, SunkenCryptPath);
        AssetDatabase.Refresh();

        Scene scene = EditorSceneManager.OpenScene(SunkenCryptPath, OpenSceneMode.Single);

        // Remove Arena 2's forest backdrop & any stray tilemap/enemies so our flooded Sunken Crypt shines
        DestroyRootsByName(scene, "Backgrounds", "PlatformTilesGrid", "ArenaPlatformTilemap", "Enemy", "Enemy(Clone)");

        var spawner = Object.FindAnyObjectByType<SpawnController>();
        if (spawner != null)
        {
            spawner.spawnOnStart = false;
            spawner.autoAdvanceRounds = false;
            spawner.showRoundUI = false;
        }

        // Abyssal sapphire-teal lighting & camera backdrop
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.045f, 0.085f, 1f);
        }

        Light mainDirLight = null;
        foreach (var lt in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (lt.type == LightType.Directional)
            {
                lt.color = new Color(0.56f, 0.78f, 0.94f);
                lt.intensity = 0.88f;
                mainDirLight = lt;
            }
        }

        // Paint Ancient Grey Crypt Stone Tilemap non-destructively over Arena 2's exact platform colliders
        Physics.SyncTransforms();
        BuildCryptStoneTilemap(scene);

        // Build flooded crypt halls, animated black-water tide, animated marble fountains, broken king statues, blue braziers & mist
        Transform floodWaterRoot = BuildSunkenCryptEnvironment();

        var portalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PortalPrefabPath);

        // Level Advance Portal (sapphire vortex on right after clearing Levels 1-4)
        var (lvlVisual, lvlInteract) = BuildPortalLandmark(
            portalPrefab, "CryptLevelPortal", new Vector3(23f, 3.3f, 0.35f), new Vector3(3.2f, 4.4f, 1f),
            new Color(0.38f, 0.72f, 1.0f, 1f), new Color(0.02f, 0.06f, 0.18f, 1f), new Color(0.16f, 0.48f, 0.96f, 1f),
            active: true, signText: "NEXT LEVEL", promptLabel: "ENTER NEXT LEVEL",
            subtitle: "Descend deeper into the Sunken Crypt", accent: new Color(0.44f, 0.78f, 1f));
        lvlInteract.priority = 3;
        lvlVisual.gameObject.SetActive(false);

        // Return to Cave Hub Portal (appears after defeating Level 5 Boss: The Royal Guard)
        var (retVisual, retInteract) = BuildPortalLandmark(
            portalPrefab, "CryptReturnToCavePortal", new Vector3(23f, 3.3f, 0.35f), new Vector3(3.4f, 4.6f, 1f),
            new Color(0.58f, 0.88f, 1.0f, 1f), new Color(0.03f, 0.08f, 0.22f, 1f), new Color(0.24f, 0.64f, 1.0f, 1f),
            active: false, signText: "RETURN TO\nTHE CAVE HUB", promptLabel: "RETURN TO THE CAVE HUB",
            subtitle: "Carry Key II to the Sealed Chamber Door", accent: new Color(0.58f, 0.88f, 1f));
        retVisual.gameObject.SetActive(false);

        // Level 2 Landmark: Royal Portrait of the Old King on the wide middle gallery (y = 6.5)
        var portraitInteract = BuildCryptPortraitProp(new Vector3(0f, 6.5f, 0.05f));
        portraitInteract.gameObject.SetActive(false);

        // Level 3 Interactive Mechanic: Crimson Necromantic Ossuary Seal on the middle gallery (y = 6.5)
        var sealInteract = BuildCryptSigilProp(
            new Vector3(0f, 6.5f, 0.05f),
            "CryptOssuarySeal",
            "OSSUARY SEAL\n[E] SHATTER",
            "SHATTER OSSUARY SEAL",
            "Stop the undead soldiers from rising again",
            new Color(0.95f, 0.32f, 0.72f),
            priority: 4);
        sealInteract.gameObject.SetActive(false);

        // Level 4 Landmark: Glowing Sorcerer's Mark on the middle gallery (y = 6.5)
        var markInteract = BuildCryptSigilProp(
            new Vector3(0f, 6.5f, 0.05f),
            "CryptSorcererMark",
            "SORCERER'S\nMARK",
            "INSPECT SORCERER'S MARK",
            "The same arcane seal from the Forbidden Library",
            new Color(0.68f, 0.44f, 1.0f),
            priority: 3);
        markInteract.gameObject.SetActive(false);

        // Level 5 Reward: The Empty Royal Sarcophagus (Clue II & Key II)
        var tombInteract = BuildEmptyTombAltar(new Vector3(10f, 0.5f, 0.05f));
        tombInteract.gameObject.SetActive(false);

        // Place player cleanly at western crypt entry
        var player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null)
        {
            player.transform.position = new Vector3(-22f, 4.6f, 0f);
        }

        // Wire SunkenCryptController
        var ctrlGO = new GameObject("SunkenCryptController");
        var crypt = ctrlGO.AddComponent<SunkenCryptController>();
        crypt.spawner = spawner;
        crypt.mainDirectionalLight = mainDirLight;
        crypt.floodWaterLayer = floodWaterRoot;
        crypt.playerLevelStartPosition = new Vector3(-22f, 4.6f, 0f);
        crypt.caveHubSceneName = "CaveHub";
        crypt.levelPortalObject = lvlVisual.gameObject;
        crypt.levelPortalVisual = lvlVisual;
        crypt.levelPortalInteractable = lvlInteract;
        crypt.returnPortalObject = retVisual.gameObject;
        crypt.returnPortalVisual = retVisual;
        crypt.returnPortalInteractable = retInteract;
        crypt.kingPortraitObject = portraitInteract.gameObject;
        crypt.kingPortraitInteractable = portraitInteract;
        crypt.ossuarySealObject = sealInteract.gameObject;
        crypt.ossuarySealInteractable = sealInteract;
        crypt.sorcererMarkObject = markInteract.gameObject;
        crypt.sorcererMarkInteractable = markInteract;
        crypt.emptyTombObject = tombInteract.gameObject;
        crypt.emptyTombInteractable = tombInteract;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, SunkenCryptPath);
        Debug.Log("[StorySceneBuilder] Saved " + SunkenCryptPath);
    }

    // ==================== 4. BUILD SETTINGS ====================

    [MenuItem("ForgottenKing/Story/Update Build Settings")]
    public static void UpdateBuildSettings()
    {
        var ordered = new List<string>
        {
            "Assets/Scenes/KingdomTown.unity",
            "Assets/Scenes/ForbiddenLibrary.unity",
            CaveHubPath,
            DeadForestPath,
            SunkenCryptPath,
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
        Debug.Log($"[StorySceneBuilder] Updated Build Settings with {buildScenes.Count} scenes (0 = KingdomTown, 1 = ForbiddenLibrary, 2 = CaveHub, 3 = DeadForest, 4 = SunkenCrypt).");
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
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
        }
    }

    // ==================== SUNKEN CRYPT VISUAL HELPERS ====================

    static void BuildCryptStoneTilemap(Scene scene)
    {
        // Grey ancient crypt masonry from cave_tileset.png (distinct from CaveHub indigo & DeadForest moss)
        Sprite floorA = LoadSubSprite(CaveTilesetPath, "tileset-cave_0");
        Sprite floorB = LoadSubSprite(CaveTilesetPath, "tileset-cave_1");
        Sprite platL  = LoadSubSprite(CaveTilesetPath, "tileset-cave_104");
        Sprite platM1 = LoadSubSprite(CaveTilesetPath, "tileset-cave_105");
        Sprite platM2 = LoadSubSprite(CaveTilesetPath, "tileset-cave_106");
        Sprite platR  = LoadSubSprite(CaveTilesetPath, "tileset-cave_107");
        Sprite bedrock = EnsureCryptBedrock16SpriteAsset();

        Tile tFloorA = EnsureTileAsset("Assets/Resources/CaveTiles/CryptTopStoneA.asset", floorA);
        Tile tFloorB = EnsureTileAsset("Assets/Resources/CaveTiles/CryptTopStoneB.asset", floorB != null ? floorB : floorA);
        Tile tFill   = EnsureTileAsset("Assets/Resources/CaveTiles/CryptFillStone.asset", bedrock);
        Tile tPlatL  = EnsureTileAsset("Assets/Resources/CaveTiles/CryptPlatLeft.asset", platL != null ? platL : floorA);
        Tile tPlatM1 = EnsureTileAsset("Assets/Resources/CaveTiles/CryptPlatMid1.asset", platM1 != null ? platM1 : floorA);
        Tile tPlatM2 = EnsureTileAsset("Assets/Resources/CaveTiles/CryptPlatMid2.asset", platM2 != null ? platM2 : floorB);
        Tile tPlatR  = EnsureTileAsset("Assets/Resources/CaveTiles/CryptPlatRight.asset", platR != null ? platR : floorA);

        var gridGO = new GameObject("CryptStoneTilesGrid");
        gridGO.transform.position = new Vector3(0f, -0.5f, 0.5f);
        gridGO.transform.localScale = new Vector3(6.25f, 6.25f, 1f); // 16px @ 100 PPU = 0.16u * 6.25 = 1.0u!
        var grid = gridGO.AddComponent<Grid>();
        grid.cellSize = new Vector3(0.16f, 0.16f, 0f);

        var tmGO = new GameObject("CryptStoneTilemap");
        tmGO.transform.SetParent(gridGO.transform, false);
        var tm = tmGO.AddComponent<Tilemap>();
        var tr = tmGO.AddComponent<TilemapRenderer>();
        var cutoutMat = AssetDatabase.LoadAssetAtPath<Material>(CutoutMatPath);
        if (cutoutMat != null) tr.sharedMaterial = cutoutMat;
        tr.sortingOrder = 0;

        // Scan Ground-layer BoxColliders non-destructively (never modifying colliders, PlatformEntries, or A*)
        var allCols = Object.FindObjectsByType<BoxCollider>(FindObjectsInactive.Include);
        foreach (var col in allCols)
        {
            if (col == null || !col.enabled || col.isTrigger) continue;
            if (col.gameObject.layer != 6) continue;
            if (col.GetComponent<PlayerController>() != null || col.GetComponent<Enemy>() != null) continue;

            string n = col.gameObject.name.ToLowerInvariant();
            Bounds b = col.bounds;
            bool isWall = b.size.y > b.size.x * 1.5f;
            bool isCeil = !isWall && (n.Contains("top") || n.Contains("ceil") || b.center.y > 18f);

            // Hide graybox cube renderers on all bounds & platforms while keeping 3D colliders untouched
            var mr = col.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;

            if (isWall || isCeil) continue;

            int minX = Mathf.RoundToInt(b.min.x);
            int maxX = Mathf.RoundToInt(b.max.x) - 1;
            int topY = Mathf.RoundToInt(b.max.y - (-0.5f)) - 1;
            if (maxX < minX) maxX = minX;

            bool isBottomFloor = n.Contains("bottom") || n.Contains("floor") || topY <= 1;
            if (isBottomFloor)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    tm.SetTile(new Vector3Int(x, topY, 0), ((x & 1) == 0) ? tFloorA : tFloorB);
                    for (int y = topY - 1; y >= topY - 5; y--)
                        tm.SetTile(new Vector3Int(x, y, 0), tFill);
                }
            }
            else
            {
                // Crisp grey crypt stone ledges for elevated galleries
                for (int x = minX; x <= maxX; x++)
                {
                    Tile t = (x == minX) ? tPlatL : (x == maxX ? tPlatR : (((x & 1) == 0) ? tPlatM1 : tPlatM2));
                    tm.SetTile(new Vector3Int(x, topY, 0), t);
                }
            }
        }
        tm.RefreshAllTiles();
    }

    static Transform BuildSunkenCryptEnvironment()
    {
        var root = new GameObject("SunkenCryptEnvironment");

        EnsureSpriteImport(CryptBg04Path, 100f);
        EnsureSpriteImport(CryptBg05Path, 100f);
        EnsureSpriteImport(CryptBg06Path, 100f);
        EnsureSpriteImport(CryptTopsPath, 100f);

        Sprite bg04 = AssetDatabase.LoadAssetAtPath<Sprite>(CryptBg04Path);
        Sprite bg05 = AssetDatabase.LoadAssetAtPath<Sprite>(CryptBg05Path);
        Sprite bg06 = AssetDatabase.LoadAssetAtPath<Sprite>(CryptBg06Path);
        Sprite tops = AssetDatabase.LoadAssetAtPath<Sprite>(CryptTopsPath);
        Sprite statue = AssetDatabase.LoadAssetAtPath<Sprite>(ForgottenStatuePath);
        Sprite square = EnsureWhiteSquareSpriteAsset();

        // Layered flooded dungeon halls (tinted abyssal sea-blue & slate) across x = -30, 0, +30
        float[] xs = { -30f, 0f, 30f };
        for (int i = 0; i < xs.Length; i++)
        {
            if (bg04 != null)
                CreateSpriteObj(root.transform, $"CryptLayer_Deep_{i}", bg04, new Vector3(xs[i], 6.5f, 18f), new Vector3(4.6f, 4.6f, 1f), new Color(0.14f, 0.24f, 0.36f, 1f), -30);
            if (bg05 != null)
                CreateSpriteObj(root.transform, $"CryptLayer_Mid_{i}", bg05, new Vector3(xs[i], 6.5f, 14f), new Vector3(4.6f, 4.6f, 1f), new Color(0.20f, 0.34f, 0.48f, 1f), -20);
            if (bg06 != null)
                CreateSpriteObj(root.transform, $"CryptLayer_Near_{i}", bg06, new Vector3(xs[i], 6.5f, 10f), new Vector3(4.6f, 4.6f, 1f), new Color(0.30f, 0.44f, 0.58f, 1f), -10);
            if (tops != null)
                CreateSpriteObj(root.transform, $"CryptCeiling_{i}", tops, new Vector3(xs[i], 19.5f, 4f), new Vector3(4.6f, -4.6f, 1f), new Color(0.16f, 0.28f, 0.40f, 1f), -5);
        }

        // Animated marble water fountains flanking the flooded royal hall
        var fountainFrames = new List<Sprite>();
        for (int i = 0; i <= 8; i++)
        {
            string p = $"{CryptFountainDir}{i}.png";
            EnsureSpriteImport(p, 100f);
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(p);
            if (s != null) fountainFrames.Add(s);
        }
        float[] fountainXs = { -16.5f, 16.5f };
        for (int i = 0; i < fountainXs.Length; i++)
        {
            var fgo = new GameObject($"RoyalFountain_{i}");
            fgo.transform.SetParent(root.transform);
            fgo.transform.position = new Vector3(fountainXs[i], 2.9f, 2.2f);
            fgo.transform.localScale = new Vector3(7.5f, 7.5f, 1f);
            var sr = fgo.AddComponent<SpriteRenderer>();
            if (fountainFrames.Count > 0) sr.sprite = fountainFrames[0];
            sr.color = new Color(0.72f, 0.86f, 1.0f, 0.94f);
            sr.sortingOrder = -4;
            var anim = fgo.AddComponent<SpriteFrameAnimator>();
            anim.frames = fountainFrames.ToArray();
            anim.fps = 8f;
        }

        // Ancient weathered king statues guarding the drowned hall & middle gallery
        if (statue != null)
        {
            Vector3[] statuePos =
            {
                new Vector3(-25f, 2.0f, 2.4f),
                new Vector3(-11f, 8.0f, 2.2f),
                new Vector3( 11f, 8.0f, 2.2f),
                new Vector3( 25f, 2.0f, 2.4f)
            };
            for (int i = 0; i < statuePos.Length; i++)
            {
                float dir = (i < 2) ? 1f : -1f;
                CreateSpriteObj(root.transform, $"BrokenKingStatue_{i}", statue, statuePos[i], new Vector3(dir * 0.27f, 0.27f, 1f), new Color(0.56f, 0.72f, 0.88f, 0.85f), -3);
            }
        }

        // Cold spectral-blue crypt braziers across the floor & elevated gallery
        var fireFrames = new List<Sprite>();
        for (int i = 21; i <= 26; i++)
        {
            Sprite s = LoadSubSprite(MiscAnimSheetPath, $"objects-animated-1_{i}");
            if (s != null) fireFrames.Add(s);
        }
        Vector3[] brazierPos =
        {
            new Vector3(-19.5f, 1.15f, 1.1f),
            new Vector3(-6.5f,  1.15f, 1.1f),
            new Vector3( 6.5f,  1.15f, 1.1f),
            new Vector3( 19.5f, 1.15f, 1.1f),
            new Vector3(-8.0f,  7.15f, 1.1f),
            new Vector3( 8.0f,  7.15f, 1.1f),
            new Vector3( 0.0f, 13.15f, 1.1f)
        };
        for (int i = 0; i < brazierPos.Length; i++)
        {
            var bgo = new GameObject($"CryptBrazier_{i}");
            bgo.transform.SetParent(root.transform);
            bgo.transform.position = brazierPos[i];
            bgo.transform.localScale = new Vector3(7.0f, 7.0f, 1f);
            var sr = bgo.AddComponent<SpriteRenderer>();
            if (fireFrames.Count > 0) sr.sprite = fireFrames[0];
            sr.color = new Color(0.45f, 0.82f, 1.0f, 1f);
            sr.sortingOrder = -2;
            var anim = bgo.AddComponent<SpriteFrameAnimator>();
            anim.frames = fireFrames.ToArray();
            anim.fps = 9f;

            var lgo = new GameObject("CryptFlameLight");
            lgo.transform.SetParent(bgo.transform, false);
            lgo.transform.localPosition = new Vector3(0f, 0.18f, -0.35f);
            var lt = lgo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(0.38f, 0.74f, 1.0f);
            lt.range = 15f;
            lt.intensity = 2.4f;
        }

        // Animated Black-Water Flood Layer across the crypt floor (rises gently during Level 2: Hall of Crowns!)
        var waterRoot = new GameObject("CryptFloodWater");
        waterRoot.transform.SetParent(root.transform);
        waterRoot.transform.position = new Vector3(0f, 0.85f, 0.85f);

        var waterFrames = new List<Sprite>();
        for (int i = 0; i <= 3; i++)
        {
            string wp = $"{CryptWaterDir}{i}.png";
            EnsureSpriteImport(wp, 100f);
            var ws = AssetDatabase.LoadAssetAtPath<Sprite>(wp);
            if (ws != null) waterFrames.Add(ws);
        }
        // 80px @ 100 PPU * 6.25 scale = 5.0u wide each -> 16 strips cover x = -37.5..+37.5 seamlessly
        for (int i = 0; i < 16; i++)
        {
            float wx = -37.5f + i * 5.0f;
            var wgo = new GameObject($"FloodWave_{i}");
            wgo.transform.SetParent(waterRoot.transform, false);
            wgo.transform.localPosition = new Vector3(wx, 0f, 0f);
            wgo.transform.localScale = new Vector3(6.25f, 6.25f, 1f);
            var sr = wgo.AddComponent<SpriteRenderer>();
            if (waterFrames.Count > 0) sr.sprite = waterFrames[0];
            sr.color = new Color(0.28f, 0.56f, 0.82f, 0.58f);
            sr.sortingOrder = 1;
            var anim = wgo.AddComponent<SpriteFrameAnimator>();
            anim.frames = waterFrames.ToArray();
            anim.fps = 5.5f;
        }
        // Translucent abyssal water body under the wave crest
        CreateSpriteObj(waterRoot.transform, "FloodWaterDepth", square, new Vector3(0f, -1.5f, 0.05f), new Vector3(80f, 2.2f, 1f), new Color(0.06f, 0.18f, 0.34f, 0.48f), 1);

        // Drifting crypt mist motes
        var dustPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DustMotesPrefabPath);
        if (dustPrefab != null)
        {
            var dust = (GameObject)PrefabUtility.InstantiatePrefab(dustPrefab);
            dust.name = "CryptMistMotes";
            dust.transform.SetParent(root.transform);
            dust.transform.position = new Vector3(0f, 8f, 2.0f);
            dust.transform.localScale = new Vector3(3.6f, 2.4f, 1f);
        }

        return waterRoot.transform;
    }

    static WorldInteractable BuildCryptPortraitProp(Vector3 pos)
    {
        var go = new GameObject("CryptKingPortrait");
        go.transform.position = pos;

        Sprite square = EnsureWhiteSquareSpriteAsset();
        EnsureSpriteImport(ParchmentPath, 100f);
        Sprite parch = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);

        // Ornate gilded royal portrait frame
        CreateSpriteObj(go.transform, "FrameOuter", square, new Vector3(0f, 2.0f, 0.14f), new Vector3(2.4f, 3.0f, 1f), new Color(0.68f, 0.54f, 0.24f, 1f), 1);
        CreateSpriteObj(go.transform, "CanvasInner", square, new Vector3(0f, 2.0f, 0.11f), new Vector3(2.0f, 2.6f, 1f), new Color(0.10f, 0.14f, 0.24f, 1f), 2);
        // Silhouetted crowned royal bust inside the portrait
        CreateSpriteObj(go.transform, "KingShoulders", square, new Vector3(0f, 1.35f, 0.08f), new Vector3(1.45f, 0.9f, 1f), new Color(0.24f, 0.34f, 0.52f, 1f), 3);
        CreateSpriteObj(go.transform, "KingHead",      square, new Vector3(0f, 2.15f, 0.07f), new Vector3(0.68f, 0.72f, 1f), new Color(0.55f, 0.64f, 0.78f, 1f), 3);
        CreateSpriteObj(go.transform, "KingCrown",     square, new Vector3(0f, 2.66f, 0.06f), new Vector3(0.84f, 0.28f, 1f), new Color(1.0f, 0.84f, 0.30f, 1f), 4);
        if (parch != null)
            CreateSpriteObj(go.transform, "Plaque", parch, new Vector3(0f, 0.45f, 0.05f), new Vector3(0.18f, 0.12f, 1f), new Color(0.95f, 0.88f, 0.68f, 0.9f), 4);

        CreateWorldSign(go.transform, "PORTRAIT OF\nTHE OLD KING", new Vector3(0f, 4.1f, -0.2f), new Color(0.96f, 0.86f, 0.52f));

        var ltGO = new GameObject("PortraitLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 2.2f, -1.4f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(0.95f, 0.82f, 0.45f);
        lt.range = 10f;
        lt.intensity = 2.8f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "INSPECT ROYAL PORTRAIT";
        inter.secondarySubtitle = "Hall of Crowns • An eerie resemblance";
        inter.accentColor = new Color(0.95f, 0.84f, 0.46f, 1f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 4.7f, 0f);
        inter.priority = 3;
        return inter;
    }

    static WorldInteractable BuildCryptSigilProp(
        Vector3 pos,
        string objName,
        string signText,
        string promptLabel,
        string subtitle,
        Color accent,
        int priority)
    {
        var go = new GameObject(objName);
        go.transform.position = pos;

        Sprite square = EnsureWhiteSquareSpriteAsset();

        // Layered rotated arcane diamonds forming a crisp glowing royal seal
        var outer = CreateSpriteObj(go.transform, "SigilOuter", square, new Vector3(0f, 1.9f, 0.10f), new Vector3(2.1f, 2.1f, 1f), new Color(accent.r, accent.g, accent.b, 0.38f), 2);
        outer.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        var mid = CreateSpriteObj(go.transform, "SigilMid", square, new Vector3(0f, 1.9f, 0.08f), new Vector3(1.55f, 1.55f, 1f), new Color(0.06f, 0.05f, 0.12f, 0.92f), 3);
        mid.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        var inner = CreateSpriteObj(go.transform, "SigilCore", square, new Vector3(0f, 1.9f, 0.06f), new Vector3(1.05f, 1.05f, 1f), accent, 4);
        inner.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);

        var center = CreateSpriteObj(go.transform, "SigilEye", square, new Vector3(0f, 1.9f, 0.04f), new Vector3(0.42f, 0.42f, 1f), Color.white, 5);
        center.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        CreateWorldSign(go.transform, signText, new Vector3(0f, 3.85f, -0.2f), Color.Lerp(accent, Color.white, 0.35f));

        var ltGO = new GameObject("SigilLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 2.0f, -1.4f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = accent;
        lt.range = 12f;
        lt.intensity = 3.6f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = promptLabel;
        inter.secondarySubtitle = subtitle;
        inter.accentColor = accent;
        inter.interactRadius = 3.8f;
        inter.promptOffset = new Vector3(0f, 4.5f, 0f);
        inter.priority = priority;
        return inter;
    }

    static WorldInteractable BuildEmptyTombAltar(Vector3 pos)
    {
        var go = new GameObject("Key2_Clue2_EmptyTomb");
        go.transform.position = pos;

        var chestFrames = new List<Sprite>();
        for (int i = 0; i <= 7; i++)
        {
            string p = $"{CryptChestDir}{i}.png";
            EnsureSpriteImport(p, 100f);
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(p);
            if (s != null) chestFrames.Add(s);
        }

        var tombGO = new GameObject("RoyalSarcophagus");
        tombGO.transform.SetParent(go.transform, false);
        tombGO.transform.localPosition = new Vector3(0f, 0.95f, -0.05f);
        tombGO.transform.localScale = new Vector3(8.5f, 8.5f, 1f);
        var sr = tombGO.AddComponent<SpriteRenderer>();
        sr.sprite = chestFrames.Count > 0 ? chestFrames[0] : EnsureWhiteSquareSpriteAsset();
        sr.color = new Color(0.88f, 0.94f, 1f, 1f);
        sr.sortingOrder = 3;
        if (chestFrames.Count > 1)
        {
            var anim = tombGO.AddComponent<SpriteFrameAnimator>();
            anim.frames = chestFrames.ToArray();
            anim.fps = 6f;
        }

        var ltGO = new GameObject("TombLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 1.8f, -1.4f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(0.48f, 0.80f, 1.0f);
        lt.range = 14f;
        lt.intensity = 4.0f;

        CreateWorldSign(go.transform, "THE EMPTY TOMB\nCLUE II & KEY II", new Vector3(0f, 3.1f, -0.2f), new Color(0.68f, 0.90f, 1.0f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "INSPECT THE EMPTY TOMB (CLUE II & KEY II)";
        inter.secondarySubtitle = "Carved inside the King's sarcophagus";
        inter.accentColor = new Color(0.52f, 0.84f, 1f, 1f);
        inter.interactRadius = 3.8f;
        inter.promptOffset = new Vector3(0f, 3.8f, 0f);
        inter.priority = 5;
        return inter;
    }

    static Sprite EnsureCryptBedrock16SpriteAsset()
    {
        const string texPath = "Assets/Resources/CaveTiles/CryptBedrock16.png";
        var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        Color baseStone = new Color(0.085f, 0.125f, 0.175f, 1f);
        Color darkCrack = new Color(0.055f, 0.085f, 0.125f, 1f);
        Color litSpeck  = new Color(0.135f, 0.195f, 0.265f, 1f);

        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            int h = (x * 73856093 ^ y * 19349663) & 31;
            Color c = baseStone;
            if (h == 2 || h == 13 || h == 25 || (y == 6 && (x == 4 || x == 5 || x == 12)) || (y == 12 && (x == 7 || x == 8)))
                c = darkCrack;
            else if (h == 7 || h == 21)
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
            importer.spritePixelsToUnits = 100f;
            importer.filterMode = FilterMode.Point;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(texPath);
    }
}
