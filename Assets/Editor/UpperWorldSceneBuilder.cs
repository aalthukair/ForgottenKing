using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Builds Chapter 0 (<c>Assets/Scenes/KingdomTown.unity</c> — Sunlit Town, Royal Palace, and
/// The Outside Shatter in the Eastern Ruins) and Chapter 1 (<c>Assets/Scenes/ForbiddenLibrary.unity</c>
/// — Vertical Royal Archive with 2-Lever Light Puzzle and 4 Scholar Journal Pages) using the
/// project's Unity Asset Store packs (<c>American Forest</c>, <c>Legacy Dungeon Assets</c>,
/// <c>Cave Platformer Tileset</c>, <c>FreeKnight_v1</c>, <c>Fantasy Wooden GUI</c>, and
/// <c>Procedural Portal Effect</c>).
/// </summary>
public static class UpperWorldSceneBuilder
{
    const string SourceArena1Path  = "Assets/Scenes/Arena 1.unity";
    const string SourceArena2Path  = "Assets/Scenes/Arena 2.unity";
    const string KingdomTownPath   = "Assets/Scenes/KingdomTown.unity";
    const string LibraryScenePath  = "Assets/Scenes/ForbiddenLibrary.unity";

    const string AmericanForestSheet = "Assets/2D Pixel Art Platformer Biome - American Forest/Sprites.png";
    const string LegacyAssetsPath    = "Assets/IMPORTED/Final/Assets/Assets.png";
    const string VillagerSheetPath   = "Assets/IMPORTED/Final/Assets/Character_Sprite_Sheet.png";
    const string GuardIdleSheetPath  = "Assets/IMPORTED/FreeKnight_v1/Colour2/Outline/120x80_PNGSheets/_Idle.png";
    const string CaveTilesetPath     = "Assets/Cave Platformer Tileset/Enviroment sprite sheets/cave_tileset.png";
    const string MiscAnimSheetPath   = "Assets/Cave Platformer Tileset/Enviroment sprite sheets/objects_misc_animated.png";
    const string FountainDir         = "Assets/Cave Platformer Tileset/Individual PNG files/Tileset/objects_fountain_animated/objects_fountain_animated_";
    const string PortalPrefabPath    = "Assets/Procedural Portal Effect/Prefabs/Procedural Portal Effect.prefab";
    const string ParchmentPath       = "Assets/Resources/UI/ParchmentBoard.png";
    const string DustMotesPrefabPath = "Assets/Dark Platformer/Prefabs/Particles/DustMotesCalm.prefab";
    const string CutoutMatPath       = "Assets/Resources/PlatformTileCutout.mat";
    const string WhiteSquarePath     = "Assets/Resources/CaveTiles/CaveSolidWhite.png";
    const string UpperSpriteDir      = "Assets/Resources/UpperWorld";

    [MenuItem("ForgottenKing/Story/Build Upper World (Kingdom Town & Forbidden Library)")]
    public static void BuildUpperWorldScenes()
    {
        EnsureUpperWorldSpritesExtracted();
        BuildKingdomTownScene();
        BuildForbiddenLibraryScene();
        StorySceneBuilder.UpdateBuildSettings();

        EditorSceneManager.OpenScene(KingdomTownPath, OpenSceneMode.Single);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[UpperWorldSceneBuilder] Built KingdomTown.unity, ForbiddenLibrary.unity, and updated Build Settings.");
    }

    // ==================== 1. KINGDOM TOWN + PALACE + OUTSIDE SHATTER ====================

    [MenuItem("ForgottenKing/Story/Build Kingdom Town Scene Only")]
    public static void BuildKingdomTownScene()
    {
        EnsureDirectories();
        EnsureUpperWorldSpritesExtracted();

        if (File.Exists(KingdomTownPath)) AssetDatabase.DeleteAsset(KingdomTownPath);
        AssetDatabase.CopyAsset(SourceArena1Path, KingdomTownPath);
        AssetDatabase.Refresh();

        Scene scene = EditorSceneManager.OpenScene(KingdomTownPath, OpenSceneMode.Single);

        // Strip arena combat geometry & AI spawners so the Kingdom is a calm sunlit narrative hub
        StripArenaCombatObjects(scene, keepFloatingPlatforms: false);

        // Wide 112-unit playable Upper World (x = -48..+56): Town -> Royal Palace -> Eastern Ruins & Shatter
        ConfigureBounds(scene, floorCenterX: 4f, floorWidth: 112f, leftX: -48f, rightX: 56f, topY: 24f);

        // Bright sunlit Upper World camera & warm daylight (matches American Forest Background5 sky seamlessly!)
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.45f, 0.63f, 0.67f, 1f);
            cam.transform.position = new Vector3(-36f, 6.5f, -26.5f);
        }

        Light mainSun = null;
        foreach (var lt in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (lt.type == LightType.Directional)
            {
                lt.color = new Color(1.0f, 0.96f, 0.88f);
                lt.intensity = 1.18f;
                mainSun = lt;
            }
        }

        // Hybrid pixel-art ground: sunlit grey cobblestone road in Town/Palace -> American Forest grass in Eastern Ruins
        BuildKingdomGroundTilemap();

        // Layered sunlit American Forest parallax mountains/hills + Village houses + Palace + Eastern Ruins
        BuildKingdomEnvironment();

        // ---- INTERACTABLE STORY LANDMARKS ----
        var motherInteract = BuildMotherCottageTable(new Vector3(-34f, 0.5f, 0.1f));
        var boyInteract    = BuildCryingBoyProp(new Vector3(-20f, 0.5f, 0.1f));
        var drawingInteract = BuildFamilyDrawingProp(new Vector3(1.5f, 0.5f, 0.1f));
        var guardInteract   = BuildRoyalGuardProp(new Vector3(11.0f, 0.5f, 0.15f));
        var (libDoorInteract, libSealVisual, libDoorLight) = BuildForbiddenLibraryDoor(new Vector3(16.5f, 0.5f, 0.45f));
        var (gateInteract, gateClosedVisual, gateBlocker)  = BuildEasternPalaceGate(new Vector3(26.5f, 0.5f, 0.2f));
        var (shatterVisual, shatterInteract, shatterCenter) = BuildOutsideShatter(new Vector3(46.0f, 3.6f, 0.25f));

        // Spawn points (y = 4.6 matches Player's feet-to-pivot collider cleanly)
        var spRoot = new GameObject("KingdomSpawnPoints");
        var startSp = new GameObject("Spawn_TownStart").transform;
        startSp.SetParent(spRoot.transform);
        startSp.position = new Vector3(-42.5f, 4.6f, 0f);

        var returnLibSp = new GameObject("Spawn_ReturnFromLibrary").transform;
        returnLibSp.SetParent(spRoot.transform);
        returnLibSp.position = new Vector3(16.5f, 4.6f, 0f);

        var player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null) player.transform.position = startSp.position;

        // Wire KingdomTownController
        var ctrlGO = new GameObject("KingdomTownController");
        var town = ctrlGO.AddComponent<KingdomTownController>();
        town.townStartSpawn = startSp;
        town.returnFromLibrarySpawn = returnLibSp;
        town.motherInteractable = motherInteract;
        town.boyInteractable = boyInteract;
        town.familyDrawingInteractable = drawingInteract;
        town.palaceGuardInteractable = guardInteract;
        town.libraryDoorInteractable = libDoorInteract;
        town.eastGateInteractable = gateInteract;
        town.outsideShatterInteractable = shatterInteract;
        town.librarySealVisual = libSealVisual;
        town.libraryDoorLight = libDoorLight;
        town.eastGateClosedVisual = gateClosedVisual;
        town.eastGateBlockingCollider = gateBlocker;
        town.outsideShatterVisual = shatterVisual;
        town.outsideShatterCenter = shatterCenter;
        town.mainSunlight = mainSun;
        town.mainCamera = cam;
        town.librarySceneName = "ForbiddenLibrary";
        town.caveHubSceneName = "CaveHub";

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, KingdomTownPath);
        Debug.Log("[UpperWorldSceneBuilder] Saved " + KingdomTownPath);
    }

    // ==================== 2. FORBIDDEN LIBRARY (CHAPTER 1) ====================

    [MenuItem("ForgottenKing/Story/Build Forbidden Library Scene Only")]
    public static void BuildForbiddenLibraryScene()
    {
        EnsureDirectories();
        EnsureUpperWorldSpritesExtracted();

        if (File.Exists(LibraryScenePath)) AssetDatabase.DeleteAsset(LibraryScenePath);
        string src = File.Exists(SourceArena2Path) ? SourceArena2Path : SourceArena1Path;
        AssetDatabase.CopyAsset(src, LibraryScenePath);
        AssetDatabase.Refresh();

        Scene scene = EditorSceneManager.OpenScene(LibraryScenePath, OpenSceneMode.Single);

        // Keep Arena 2's 3-tier archive platforms (ground, wide y=6 gallery, high y=12 Scholar study), strip combat AI!
        StripArenaCombatObjects(scene, keepFloatingPlatforms: true);

        // Ensure elevated platforms have OneWayPlatform so the Prince can jump UP cleanly to the Scholar's desk!
        foreach (var col in Object.FindObjectsByType<BoxCollider>(FindObjectsInactive.Include))
        {
            if (col == null || col.gameObject.layer != 6) continue;
            string n = col.gameObject.name.ToLowerInvariant();
            if (n.Contains("upper") || n.Contains("platform"))
            {
                if (!n.Contains("bottom") && col.GetComponent<OneWayPlatform>() == null)
                    col.gameObject.AddComponent<OneWayPlatform>();
            }
        }

        // Warm dusty golden-mahogany archive lighting
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.055f, 0.045f, 1f);
            cam.transform.position = new Vector3(-8f, 7.5f, -29f);
        }

        foreach (var lt in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (lt.type == LightType.Directional)
            {
                lt.color = new Color(1.0f, 0.86f, 0.64f);
                lt.intensity = 0.72f;
            }
        }

        // Paint warm wooden-stone archive galleries over Arena 2's exact colliders
        Physics.SyncTransforms();
        BuildLibraryTilemap();

        // Build gothic windows, sunbeams, bookshelves across all 3 tiers, chains, lanterns, and floating dust
        Light[] archiveLights = BuildLibraryEnvironment();

        // ---- INTERACTABLES (EXIT, 2 PUZZLE LEVERS, 3 PAGES + SCHOLAR'S UPPER DESK) ----
        var exitInteract = BuildLibraryExitDoor(new Vector3(-23.5f, 0.5f, 0.35f));

        Sprite leverOff = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/LeverOff.png");
        Sprite leverOn  = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/LeverOn.png");
        var (lever1Interact, lever1SR) = BuildArchiveLever(new Vector3(-15.5f, 0.5f, 0.1f), "ArchiveLever_1", "LEVER I", leverOff);
        var (lever2Interact, lever2SR) = BuildArchiveLever(new Vector3( 18.0f, 0.5f, 0.1f), "ArchiveLever_2", "LEVER II", leverOff);

        var (p1Interact, p1Glow) = BuildJournalPageProp(new Vector3(-5.0f, 0.5f, 0.05f), "JournalPage_1", "READ JOURNAL PAGE I", "Scholar's Journal (1/4)", "PAGE I");
        var (p2Interact, p2Glow) = BuildJournalPageProp(new Vector3(-8.5f, 6.5f, 0.05f), "JournalPage_2", "READ JOURNAL PAGE II", "Scholar's Journal (2/4)", "PAGE II");
        var (p3Interact, p3Glow) = BuildJournalPageProp(new Vector3( 8.5f, 6.5f, 0.05f), "JournalPage_3", "READ JOURNAL PAGE III", "Scholar's Journal (3/4)", "PAGE III");
        var (deskInteract, deskWard, deskGlow) = BuildScholarStudyDesk(new Vector3(0f, 12.5f, 0.05f));

        var spRoot = new GameObject("LibrarySpawnPoints");
        var entrySp = new GameObject("Spawn_LibraryEntry").transform;
        entrySp.SetParent(spRoot.transform);
        entrySp.position = new Vector3(-20.5f, 4.6f, 0f);

        var player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null) player.transform.position = entrySp.position;

        // Wire ForbiddenLibraryController
        var ctrlGO = new GameObject("ForbiddenLibraryController");
        var lib = ctrlGO.AddComponent<ForbiddenLibraryController>();
        lib.libraryEntrySpawn = entrySp;
        lib.exitDoorInteractable = exitInteract;
        lib.kingdomTownSceneName = "KingdomTown";
        lib.lever1Interactable = lever1Interact;
        lib.lever2Interactable = lever2Interact;
        lib.lever1Renderer = lever1SR;
        lib.lever2Renderer = lever2SR;
        lib.leverOnSprite = leverOn;
        lib.deskWardVisual = deskWard;
        lib.archivePuzzleLights = archiveLights;
        lib.page1Interactable = p1Interact;
        lib.page2Interactable = p2Interact;
        lib.page3Interactable = p3Interact;
        lib.scholarDeskInteractable = deskInteract;
        lib.pageGlowRenderers = new[] { p1Glow, p2Glow, p3Glow, deskGlow };

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, LibraryScenePath);
        Debug.Log("[UpperWorldSceneBuilder] Saved " + LibraryScenePath);
    }

    // ==================== KINGDOM TOWN ENVIRONMENT & PROPS ====================

    static void BuildKingdomGroundTilemap()
    {
        Sprite roadA = LoadSubSprite(CaveTilesetPath, "tileset-cave_0");
        Sprite roadB = LoadSubSprite(CaveTilesetPath, "tileset-cave_1");
        Sprite grassA = LoadSubSprite(AmericanForestSheet, "TileGround2");
        Sprite grassB = LoadSubSprite(AmericanForestSheet, "TileGround1");
        Sprite dirtFill = LoadSubSprite(AmericanForestSheet, "TileGround5");
        Sprite cobbleBedrock = EnsureWarmStoneBedrock16();

        Tile tRoadA = EnsureTile("Assets/Resources/UpperWorld/Tile_TownRoadA.asset", roadA);
        Tile tRoadB = EnsureTile("Assets/Resources/UpperWorld/Tile_TownRoadB.asset", roadB != null ? roadB : roadA);
        Tile tRoadFill = EnsureTile("Assets/Resources/UpperWorld/Tile_TownRoadFill.asset", cobbleBedrock);
        Tile tGrassA = EnsureTile("Assets/Resources/UpperWorld/Tile_RuinsGrassA.asset", grassA);
        Tile tGrassB = EnsureTile("Assets/Resources/UpperWorld/Tile_RuinsGrassB.asset", grassB != null ? grassB : grassA);
        Tile tDirtFill = EnsureTile("Assets/Resources/UpperWorld/Tile_RuinsDirt.asset", dirtFill != null ? dirtFill : cobbleBedrock);

        // 1) Cobblestone street Tilemap (16px @ 100 PPU * 6.25 = 1.0u cells) for Town & Royal Palace (x = -52..+27)
        var roadGrid = new GameObject("TownCobblestoneGrid");
        roadGrid.transform.position = new Vector3(0f, -0.5f, 0.5f);
        roadGrid.transform.localScale = new Vector3(6.25f, 6.25f, 1f);
        var g1 = roadGrid.AddComponent<Grid>();
        g1.cellSize = new Vector3(0.16f, 0.16f, 0f);
        var tm1GO = new GameObject("CobblestoneTilemap");
        tm1GO.transform.SetParent(roadGrid.transform, false);
        var tm1 = tm1GO.AddComponent<Tilemap>();
        var tr1 = tm1GO.AddComponent<TilemapRenderer>();
        var cutoutMat = AssetDatabase.LoadAssetAtPath<Material>(CutoutMatPath);
        if (cutoutMat != null) tr1.sharedMaterial = cutoutMat;
        tr1.sortingOrder = 0;

        for (int x = -52; x <= 27; x++)
        {
            tm1.SetTile(new Vector3Int(x, 0, 0), ((x & 1) == 0) ? tRoadA : tRoadB);
            for (int y = -1; y >= -5; y--) tm1.SetTile(new Vector3Int(x, y, 0), tRoadFill);
        }
        tm1.RefreshAllTiles();

        // 2) Sunlit American Forest grass & earth Tilemap (16px @ 16 PPU = 1.0u native cells!) for Eastern Ruins (x = +28..+60)
        var ruinsGrid = new GameObject("EasternRuinsGrassGrid");
        ruinsGrid.transform.position = new Vector3(0f, -0.5f, 0.5f);
        var g2 = ruinsGrid.AddComponent<Grid>();
        g2.cellSize = new Vector3(1f, 1f, 0f);
        var tm2GO = new GameObject("RuinsGrassTilemap");
        tm2GO.transform.SetParent(ruinsGrid.transform, false);
        var tm2 = tm2GO.AddComponent<Tilemap>();
        var tr2 = tm2GO.AddComponent<TilemapRenderer>();
        if (cutoutMat != null) tr2.sharedMaterial = cutoutMat;
        tr2.sortingOrder = 0;

        for (int x = 28; x <= 60; x++)
        {
            tm2.SetTile(new Vector3Int(x, 0, 0), (x == 28) ? tGrassB : tGrassA);
            for (int y = -1; y >= -5; y--) tm2.SetTile(new Vector3Int(x, y, 0), tDirtFill);
        }
        tm2.RefreshAllTiles();
    }

    static void BuildKingdomEnvironment()
    {
        var root = new GameObject("KingdomEnvironment");

        // 1. Seamless American Forest sunlit mountain & forest parallax sky across x = -35, 0, +35, +70
        Sprite bg5 = LoadSubSprite(AmericanForestSheet, "Background5");
        Sprite bg4 = LoadSubSprite(AmericanForestSheet, "Background4");
        Sprite bg3 = LoadSubSprite(AmericanForestSheet, "Background3");
        Sprite bg2 = LoadSubSprite(AmericanForestSheet, "Background2");
        Sprite bg1 = LoadSubSprite(AmericanForestSheet, "Background1");

        float[] bgXs = { -70f, -35f, 0f, 35f, 70f };
        for (int i = 0; i < bgXs.Length; i++)
        {
            if (bg5 != null) CreateSpriteObj(root.transform, $"SkyLayer_{i}",  bg5, new Vector3(bgXs[i], 12.5f, 24f), new Vector3(2.25f, 2.8f, 1f), Color.white, -35);
            if (bg4 != null) CreateSpriteObj(root.transform, $"MistLayer_{i}", bg4, new Vector3(bgXs[i], 9.0f, 21f), new Vector3(2.25f, 1.9f, 1f), new Color(0.92f, 0.96f, 1f, 0.95f), -30);
            if (bg3 != null) CreateSpriteObj(root.transform, $"HillLayer_{i}", bg3, new Vector3(bgXs[i], 7.0f, 18f), new Vector3(2.25f, 1.7f, 1f), new Color(0.76f, 0.88f, 0.80f, 1f), -25);
            if (bg2 != null) CreateSpriteObj(root.transform, $"PineFar_{i}",   bg2, new Vector3(bgXs[i], 5.8f, 15f), new Vector3(2.25f, 1.5f, 1f), new Color(0.68f, 0.82f, 0.74f, 1f), -20);
            if (bg1 != null) CreateSpriteObj(root.transform, $"PineNear_{i}",  bg1, new Vector3(bgXs[i], 4.8f, 12f), new Vector3(2.25f, 1.4f, 1f), new Color(0.62f, 0.76f, 0.68f, 1f), -15);
        }

        // 2. American Forest sunlit trees framing the Town & Eastern Ruins (16 PPU -> native world units!)
        Sprite[] trees =
        {
            LoadSubSprite(AmericanForestSheet, "Tree1"),
            LoadSubSprite(AmericanForestSheet, "Tree2"),
            LoadSubSprite(AmericanForestSheet, "Tree3"),
            LoadSubSprite(AmericanForestSheet, "Tree4"),
            LoadSubSprite(AmericanForestSheet, "Tree5")
        };
        float[] treeXs = { -45f, -39.5f, -27.5f, -15.5f, -7.5f, 30.5f, 35.5f, 40.5f, 51.5f };
        for (int i = 0; i < treeXs.Length; i++)
        {
            Sprite t = trees[i % trees.Length];
            if (t == null) continue;
            float sc = (i >= 5) ? 1.15f : 1.05f;
            float halfH = t.bounds.extents.y * sc;
            // Eastern Ruins trees near The Shatter shift slightly paler/cooler
            Color tint = (treeXs[i] >= 35f) ? new Color(0.70f, 0.78f, 0.84f, 1f) : Color.white;
            CreateSpriteObj(root.transform, $"KingdomTree_{i}", t, new Vector3(treeXs[i], 0.5f + halfH, 5.2f + (i % 2) * 1.2f), new Vector3(sc, sc, 1f), tint, -10);
        }

        // Rustic wooden town fences, flowers, bushes & wooden signposts
        Sprite fenceMid = LoadSubSprite(AmericanForestSheet, "TileFence2");
        if (fenceMid != null)
        {
            for (int x = -46; x <= -8; x++)
            {
                if ((x >= -36 && x <= -32) || (x >= -22 && x <= -18)) continue; // gaps for Mother & Boy
                CreateSpriteObj(root.transform, $"TownFence_{x}", fenceMid, new Vector3(x + 0.5f, 1.0f, 1.8f), Vector3.one, Color.white, -6);
            }
        }

        Sprite signPost = LoadSubSprite(AmericanForestSheet, "Table1");
        if (signPost != null)
        {
            var sp1 = CreateSpriteObj(root.transform, "TownSignpost", signPost, new Vector3(-40.5f, 1.4f, 1.5f), Vector3.one, Color.white, -5);
            CreateWorldSign(sp1.transform, "ROYAL PALACE →", new Vector3(0f, 1.55f, -0.2f), new Color(1f, 0.94f, 0.72f));
            var sp2 = CreateSpriteObj(root.transform, "RuinsSignpost", signPost, new Vector3(31.5f, 1.4f, 1.5f), Vector3.one, new Color(0.84f, 0.86f, 0.92f), -5);
            CreateWorldSign(sp2.transform, "OLD RUINS →", new Vector3(0f, 1.55f, -0.2f), new Color(0.84f, 0.90f, 1f));
        }

        Sprite[] plants =
        {
            LoadSubSprite(AmericanForestSheet, "Plant1"),
            LoadSubSprite(AmericanForestSheet, "Plant2"),
            LoadSubSprite(AmericanForestSheet, "Plant3"),
            LoadSubSprite(AmericanForestSheet, "Stone1"),
            LoadSubSprite(AmericanForestSheet, "Stone3")
        };
        float[] decorXs = { -43f, -29f, -17f, 29f, 33.5f, 38f, 42.5f, 49.5f };
        for (int i = 0; i < decorXs.Length; i++)
        {
            Sprite p = plants[i % plants.Length];
            if (p != null)
                CreateSpriteObj(root.transform, $"TownDecor_{i}", p, new Vector3(decorXs[i], 0.5f + p.bounds.extents.y, 1.5f), Vector3.one, Color.white, -5);
        }

        // 3. Cozy Timber-and-Stone Town Houses (x = -34, -22, -11.5) composed from Assets.png slices
        Sprite castleBrick = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/CastleBrick.png");
        Sprite woodPanel   = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/WoodPanel.png");
        Sprite gothicWin   = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/GothicWindow.png");
        Sprite banner      = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/RoyalBanner.png");
        Sprite square      = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);

        BuildTownCottage(root.transform, "TownCottage_Mother", new Vector3(-34f, 0.5f, 3.0f), castleBrick, woodPanel, square, new Color(0.56f, 0.24f, 0.20f));
        BuildTownCottage(root.transform, "TownCottage_Square", new Vector3(-22f, 0.5f, 3.2f), castleBrick, woodPanel, square, new Color(0.28f, 0.36f, 0.52f));
        BuildTownCottage(root.transform, "TownCottage_East",   new Vector3(-11.5f, 0.5f, 3.0f), castleBrick, woodPanel, square, new Color(0.48f, 0.30f, 0.22f));

        // 4. Grand Royal Palace Facade (x = -4 .. +25) with Gothic Windows, Royal Banners & Marble Fountains
        var palace = new GameObject("RoyalPalaceFacade");
        palace.transform.SetParent(root.transform);
        palace.transform.position = new Vector3(10.5f, 0.5f, 3.6f);

        // Towering stone castle wall & battlements
        CreateSpriteObj(palace.transform, "PalaceWallBase", square, new Vector3(0f, 6.2f, 0.5f), new Vector3(29f, 12.4f, 1f), new Color(0.26f, 0.24f, 0.28f, 1f), -9);
        if (castleBrick != null)
        {
            for (float bx = -12f; bx <= 12f; bx += 4f)
            for (float by = 1.5f; by <= 10.5f; by += 3f)
            {
                CreateSpriteObj(palace.transform, $"Brick_{bx}_{by}", castleBrick, new Vector3(bx, by, 0.35f), new Vector3(1f, 1f, 1f), new Color(0.86f, 0.84f, 0.88f, 0.92f), -8);
            }
        }
        // Stone parapet merlons along the top
        for (float mx = -13.5f; mx <= 13.5f; mx += 2.2f)
        {
            CreateSpriteObj(palace.transform, $"Battlement_{mx}", square, new Vector3(mx, 12.8f, 0.25f), new Vector3(1.2f, 1.1f, 1f), new Color(0.38f, 0.36f, 0.42f, 1f), -7);
        }
        // 4 Towering Gothic Arched Stained-Glass Windows
        float[] winXs = { -10.5f, -4.0f, 3.5f, 10.5f };
        for (int i = 0; i < winXs.Length; i++)
        {
            if (gothicWin != null)
            {
                CreateSpriteObj(palace.transform, $"PalaceWindow_{i}", gothicWin, new Vector3(winXs[i], 6.4f, 0.1f), new Vector3(1.05f, 1.05f, 1f), new Color(1f, 0.96f, 0.84f, 1f), -6);
            }
        }
        // Royal Hanging Banners
        float[] banXs = { -7.2f, -0.2f, 7.2f, 13.5f };
        for (int i = 0; i < banXs.Length; i++)
        {
            if (banner != null)
                CreateSpriteObj(palace.transform, $"RoyalBanner_{i}", banner, new Vector3(banXs[i], 8.8f, 0.05f), new Vector3(1.5f, 1.6f, 1f), Color.white, -5);
        }
        CreateWorldSign(palace.transform, "THE ROYAL PALACE", new Vector3(0f, 14.2f, -0.2f), new Color(1f, 0.90f, 0.56f));

        // Flanking animated royal courtyard marble fountains
        var fountainFrames = LoadSequentialSprites(FountainDir, 0, 8, 100f);
        if (fountainFrames.Length > 0)
        {
            float[] fxs = { -3.5f, 21.5f };
            for (int i = 0; i < fxs.Length; i++)
            {
                var fgo = new GameObject($"PalaceFountain_{i}");
                fgo.transform.SetParent(root.transform);
                fgo.transform.position = new Vector3(fxs[i], 2.85f, 2.0f);
                fgo.transform.localScale = new Vector3(7.2f, 7.2f, 1f);
                var sr = fgo.AddComponent<SpriteRenderer>();
                sr.sprite = fountainFrames[0];
                sr.sortingOrder = -4;
                var anim = fgo.AddComponent<SpriteFrameAnimator>();
                anim.frames = fountainFrames;
                anim.fps = 8f;
            }
        }

        // Warm palace braziers & town street lanterns
        var fireFrames = LoadFireFrames();
        float[] lanternXs = { -38f, -26f, -15f, -5.5f, 7.5f, 23.0f };
        for (int i = 0; i < lanternXs.Length; i++)
        {
            var bgo = new GameObject($"StreetBrazier_{i}");
            bgo.transform.SetParent(root.transform);
            bgo.transform.position = new Vector3(lanternXs[i], 1.1f, 1.2f);
            bgo.transform.localScale = new Vector3(6.5f, 6.5f, 1f);
            var sr = bgo.AddComponent<SpriteRenderer>();
            if (fireFrames.Length > 0) sr.sprite = fireFrames[0];
            sr.sortingOrder = -3;
            var anim = bgo.AddComponent<SpriteFrameAnimator>();
            anim.frames = fireFrames;
            anim.fps = 9f;
        }
    }

    static void BuildTownCottage(Transform parent, string name, Vector3 pos, Sprite brick, Sprite wood, Sprite square, Color roofTint)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent);
        go.transform.position = pos;

        // Stone lower foundation & warm timber upper wall
        CreateSpriteObj(go.transform, "WallFill", square, new Vector3(0f, 3.2f, 0.25f), new Vector3(7.8f, 6.4f, 1f), new Color(0.32f, 0.24f, 0.18f, 1f), -8);
        if (brick != null)
        {
            CreateSpriteObj(go.transform, "BaseL", brick, new Vector3(-2.0f, 1.5f, 0.15f), Vector3.one, new Color(0.90f, 0.86f, 0.80f), -7);
            CreateSpriteObj(go.transform, "BaseR", brick, new Vector3( 2.0f, 1.5f, 0.15f), Vector3.one, new Color(0.90f, 0.86f, 0.80f), -7);
        }
        if (wood != null)
        {
            CreateSpriteObj(go.transform, "UpperL", wood, new Vector3(-2.0f, 4.5f, 0.12f), Vector3.one, new Color(0.95f, 0.88f, 0.78f), -7);
            CreateSpriteObj(go.transform, "UpperR", wood, new Vector3( 2.0f, 4.5f, 0.12f), Vector3.one, new Color(0.95f, 0.88f, 0.78f), -7);
        }
        // Stepped pitched roof
        CreateSpriteObj(go.transform, "Roof1", square, new Vector3(0f, 6.5f, 0.05f), new Vector3(8.8f, 0.9f, 1f), roofTint, -6);
        CreateSpriteObj(go.transform, "Roof2", square, new Vector3(0f, 7.3f, 0.05f), new Vector3(6.8f, 0.9f, 1f), roofTint * 0.92f, -6);
        CreateSpriteObj(go.transform, "Roof3", square, new Vector3(0f, 8.0f, 0.05f), new Vector3(4.2f, 0.8f, 1f), roofTint * 0.85f, -6);
        // Warm glowing amber cottage windows & doorway
        CreateSpriteObj(go.transform, "Door", square, new Vector3(0f, 1.4f, 0.04f), new Vector3(1.6f, 2.8f, 1f), new Color(0.24f, 0.14f, 0.08f, 1f), -6);
        CreateSpriteObj(go.transform, "WinL", square, new Vector3(-2.3f, 4.4f, 0.04f), new Vector3(1.2f, 1.3f, 1f), new Color(1f, 0.84f, 0.44f, 0.95f), -6);
        CreateSpriteObj(go.transform, "WinR", square, new Vector3( 2.3f, 4.4f, 0.04f), new Vector3(1.2f, 1.3f, 1f), new Color(1f, 0.84f, 0.44f, 0.95f), -6);
    }

    static WorldInteractable BuildMotherCottageTable(Vector3 pos)
    {
        var go = new GameObject("NPC_MotherTable");
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        Sprite[] motherFrames = LoadExtractedFrames("MotherIdle_", 4);

        // Unarmed village Mother standing calmly beside her sunlit porch table (gentle slow breathing)
        var npc = new GameObject("MotherSprite");
        npc.transform.SetParent(go.transform, false);
        npc.transform.localPosition = new Vector3(-1.55f, 0.0f, 0f);
        npc.transform.localScale = new Vector3(1.18f, 1.18f, 1f);
        var sr = npc.AddComponent<SpriteRenderer>();
        if (motherFrames.Length > 0) sr.sprite = motherFrames[0];
        sr.color = Color.white;
        sr.sortingOrder = 2;
        if (motherFrames.Length > 1)
        {
            var anim = npc.AddComponent<SpriteFrameAnimator>();
            anim.frames = motherFrames;
            anim.fps = 1.6f;
        }

        // Wooden porch table set with THREE white plates (walkthrough Chapter 0 opening image!)
        CreateSpriteObj(go.transform, "TableTop",  square, new Vector3(1.0f, 1.05f, 0.05f), new Vector3(2.8f, 0.28f, 1f), new Color(0.48f, 0.30f, 0.16f, 1f), 1);
        CreateSpriteObj(go.transform, "TableLegL", square, new Vector3(-0.1f, 0.50f, 0.08f), new Vector3(0.24f, 1.0f, 1f), new Color(0.36f, 0.22f, 0.12f, 1f), 0);
        CreateSpriteObj(go.transform, "TableLegR", square, new Vector3( 2.1f, 0.50f, 0.08f), new Vector3(0.24f, 1.0f, 1f), new Color(0.36f, 0.22f, 0.12f, 1f), 0);
        CreateSpriteObj(go.transform, "Plate1",    square, new Vector3(0.2f, 1.24f, 0.02f), new Vector3(0.55f, 0.14f, 1f), new Color(0.96f, 0.94f, 0.88f, 1f), 2);
        CreateSpriteObj(go.transform, "Plate2",    square, new Vector3(1.0f, 1.24f, 0.02f), new Vector3(0.55f, 0.14f, 1f), new Color(0.96f, 0.94f, 0.88f, 1f), 2);
        CreateSpriteObj(go.transform, "Plate3",    square, new Vector3(1.8f, 1.24f, 0.02f), new Vector3(0.55f, 0.14f, 1f), new Color(1.00f, 0.92f, 0.65f, 1f), 2);

        CreateWorldSign(go.transform, "THE MOTHER\n(THREE PLATES)", new Vector3(0.2f, 3.45f, -0.2f), new Color(1f, 0.92f, 0.68f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "SPEAK TO THE MOTHER";
        inter.secondarySubtitle = "A table set for three — one chair empty";
        inter.accentColor = new Color(1f, 0.86f, 0.45f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 4.2f, 0f);
        inter.priority = 2;
        return inter;
    }

    static WorldInteractable BuildCryingBoyProp(Vector3 pos)
    {
        var go = new GameObject("NPC_CryingBoy");
        go.transform.position = pos;

        Sprite[] boyFrames = LoadExtractedFrames("CryingBoyIdle_", 4);
        var npc = new GameObject("BoySprite");
        npc.transform.SetParent(go.transform, false);
        npc.transform.localPosition = new Vector3(0f, 0.0f, 0f);
        npc.transform.localScale = new Vector3(-1.05f, 1.05f, 1f); // unarmed young boy facing west, wiping tears calmly
        var sr = npc.AddComponent<SpriteRenderer>();
        if (boyFrames.Length > 0) sr.sprite = boyFrames[0];
        sr.color = Color.white;
        sr.sortingOrder = 2;
        if (boyFrames.Length > 1)
        {
            var anim = npc.AddComponent<SpriteFrameAnimator>();
            anim.frames = boyFrames;
            anim.fps = 1.8f;
        }

        CreateWorldSign(go.transform, "CRYING BOY", new Vector3(0f, 2.75f, -0.2f), new Color(0.76f, 0.90f, 1f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "SPEAK TO THE CRYING BOY";
        inter.secondarySubtitle = "Crying in the street without knowing why";
        inter.accentColor = new Color(0.62f, 0.86f, 1f);
        inter.interactRadius = 3.4f;
        inter.promptOffset = new Vector3(0f, 3.5f, 0f);
        inter.priority = 2;
        return inter;
    }

    static WorldInteractable BuildFamilyDrawingProp(Vector3 pos)
    {
        var go = new GameObject("PalaceFamilyDrawing");
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        Sprite parch  = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);

        // Wooden alcove easel holding the child's scratched-out royal family drawing
        CreateSpriteObj(go.transform, "EaselPost", square, new Vector3(0f, 0.9f, 0.12f), new Vector3(0.32f, 1.8f, 1f), new Color(0.42f, 0.26f, 0.14f, 1f), 1);
        CreateSpriteObj(go.transform, "Frame",     square, new Vector3(0f, 1.95f, 0.08f), new Vector3(2.0f, 1.6f, 1f), new Color(0.62f, 0.46f, 0.22f, 1f), 2);
        if (parch != null)
            CreateSpriteObj(go.transform, "DrawingPaper", parch, new Vector3(0f, 1.95f, 0.04f), new Vector3(0.24f, 0.26f, 1f), Color.white, 3);
        CreateSpriteObj(go.transform, "ScratchedFace", square, new Vector3(0.35f, 2.0f, 0.02f), new Vector3(0.36f, 0.42f, 1f), new Color(0.10f, 0.08f, 0.12f, 0.92f), 4);

        CreateWorldSign(go.transform, "CHILD'S\nDRAWING", new Vector3(0f, 3.45f, -0.2f), new Color(1f, 0.88f, 0.56f));

        var ltGO = new GameObject("DrawingLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 2.0f, -1.2f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(1f, 0.86f, 0.52f);
        lt.range = 8f;
        lt.intensity = 2.2f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "INSPECT CHILD'S DRAWING";
        inter.secondarySubtitle = "One royal face is scratched out";
        inter.accentColor = new Color(1f, 0.86f, 0.48f);
        inter.interactRadius = 3.4f;
        inter.promptOffset = new Vector3(0f, 4.1f, 0f);
        inter.priority = 2;
        return inter;
    }

    static WorldInteractable BuildRoyalGuardProp(Vector3 pos)
    {
        var go = new GameObject("NPC_RoyalGuard");
        go.transform.position = pos;

        Sprite[] guardFrames = LoadExtractedFrames("GuardIdle_", 10);
        var npc = new GameObject("GuardSprite");
        npc.transform.SetParent(go.transform, false);
        npc.transform.localPosition = new Vector3(0f, 2.55f, 0f);
        npc.transform.localScale = new Vector3(-2.65f, 2.65f, 1f); // matches Prince height & faces west!
        var sr = npc.AddComponent<SpriteRenderer>();
        if (guardFrames.Length > 0) sr.sprite = guardFrames[0];
        sr.sortingOrder = 2;
        if (guardFrames.Length > 1)
        {
            var anim = npc.AddComponent<SpriteFrameAnimator>();
            anim.frames = guardFrames;
            anim.fps = 8f;
        }

        CreateWorldSign(go.transform, "ROYAL GUARD", new Vector3(0f, 3.65f, -0.2f), new Color(1f, 0.88f, 0.58f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "SPEAK TO THE ROYAL GUARD";
        inter.secondarySubtitle = "Guard of the Forbidden Library";
        inter.accentColor = new Color(1f, 0.86f, 0.45f);
        inter.interactRadius = 3.4f;
        inter.promptOffset = new Vector3(0f, 4.3f, 0f);
        inter.priority = 2;
        return inter;
    }

    static (WorldInteractable interact, GameObject sealVisual, Light doorLight) BuildForbiddenLibraryDoor(Vector3 pos)
    {
        var go = new GameObject("Palace_ForbiddenLibraryDoor");
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        CreateSpriteObj(go.transform, "ArchOuter",  square, new Vector3(0f, 3.3f, 0.25f), new Vector3(5.2f, 6.6f, 1f), new Color(0.28f, 0.24f, 0.22f, 1f), -3);
        CreateSpriteObj(go.transform, "DoorLeafL",  square, new Vector3(-1.05f, 2.95f, 0.20f), new Vector3(2.0f, 5.8f, 1f), new Color(0.18f, 0.11f, 0.08f, 1f), -2);
        CreateSpriteObj(go.transform, "DoorLeafR",  square, new Vector3( 1.05f, 2.95f, 0.20f), new Vector3(2.0f, 5.8f, 1f), new Color(0.18f, 0.11f, 0.08f, 1f), -2);
        CreateSpriteObj(go.transform, "GoldLintel", square, new Vector3(0f, 6.1f, 0.15f), new Vector3(5.4f, 0.42f, 1f), new Color(0.76f, 0.60f, 0.26f, 1f), -1);

        // Glowing Old Royal Mark Seal (shatters when Prince touches it with his power!)
        var sealRoot = new GameObject("OldRoyalSealMark");
        sealRoot.transform.SetParent(go.transform, false);
        sealRoot.transform.localPosition = new Vector3(0f, 3.0f, 0.05f);
        var sOuter = CreateSpriteObj(sealRoot.transform, "SealHalo", square, Vector3.zero, new Vector3(2.2f, 2.2f, 1f), new Color(0.72f, 0.46f, 1f, 0.48f), 1);
        sOuter.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        var sCore = CreateSpriteObj(sealRoot.transform, "SealCore", square, new Vector3(0f, 0f, -0.02f), new Vector3(1.1f, 1.1f, 1f), new Color(0.95f, 0.82f, 1f, 0.95f), 2);
        sCore.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        CreateWorldSign(go.transform, "FORBIDDEN LIBRARY", new Vector3(0f, 7.2f, -0.2f), new Color(1f, 0.88f, 0.50f));

        var ltGO = new GameObject("LibraryDoorLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 3.2f, -1.6f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(0.72f, 0.44f, 1f);
        lt.range = 13f;
        lt.intensity = 2.8f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "BREAK ROYAL SEAL WITH YOUR POWER";
        inter.secondarySubtitle = "Your royal blood resonates with the ancient mark";
        inter.accentColor = new Color(0.76f, 0.50f, 1f);
        inter.interactRadius = 3.8f;
        inter.promptOffset = new Vector3(0f, 5.4f, 0f);
        inter.priority = 3;

        return (inter, sealRoot, lt);
    }

    static (WorldInteractable interact, GameObject closedVisual, Collider blockingCol) BuildEasternPalaceGate(Vector3 pos)
    {
        var go = new GameObject("EasternPalaceGate");
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        // Stone gate pillars (always visible)
        CreateSpriteObj(go.transform, "PillarL", square, new Vector3(-0.8f, 4.0f, 0.3f), new Vector3(0.9f, 8.0f, 1f), new Color(0.36f, 0.34f, 0.38f, 1f), -2);
        CreateSpriteObj(go.transform, "PillarR", square, new Vector3( 0.8f, 4.0f, 0.3f), new Vector3(0.9f, 8.0f, 1f), new Color(0.36f, 0.34f, 0.38f, 1f), -2);
        CreateSpriteObj(go.transform, "ArchTop", square, new Vector3( 0.0f, 7.8f, 0.25f), new Vector3(2.8f, 0.9f, 1f), new Color(0.44f, 0.40f, 0.42f, 1f), -1);

        // Closed iron portcullis bars (hides once Scholar's Map is found in the Forbidden Library!)
        var closed = new GameObject("ClosedPortcullisBars");
        closed.transform.SetParent(go.transform, false);
        for (int i = -1; i <= 1; i++)
        {
            CreateSpriteObj(closed.transform, $"Bar_{i}", square, new Vector3(i * 0.45f, 3.8f, 0.1f), new Vector3(0.16f, 7.4f, 1f), new Color(0.18f, 0.18f, 0.24f, 1f), 1);
        }
        CreateSpriteObj(closed.transform, "CrossBar", square, new Vector3(0f, 3.4f, 0.08f), new Vector3(1.5f, 0.28f, 1f), new Color(0.55f, 0.42f, 0.20f, 1f), 2);
        CreateWorldSign(closed.transform, "EASTERN GATE\n(LOCKED)", new Vector3(0f, 8.8f, -0.2f), new Color(0.96f, 0.84f, 0.56f));

        // Solid collider on Ground layer (6) blocking walking past until Scholar's Map is claimed
        var blockerGO = new GameObject("GateBlockerCollider");
        blockerGO.transform.SetParent(go.transform, false);
        blockerGO.transform.localPosition = new Vector3(0f, 5.0f, 0f);
        blockerGO.layer = 6;
        var bc = blockerGO.AddComponent<BoxCollider>();
        bc.size = new Vector3(1.4f, 14f, 4f);

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "INSPECT EASTERN PALACE GATE";
        inter.secondarySubtitle = "Find the Scholar's Map in the Forbidden Library";
        inter.accentColor = new Color(0.95f, 0.80f, 0.45f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 5.2f, 0f);
        inter.priority = 2;

        return (inter, closed, bc);
    }

    static (PortalVisualController visual, WorldInteractable interact, Transform center) BuildOutsideShatter(Vector3 pos)
    {
        var portalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PortalPrefabPath);
        GameObject go = portalPrefab != null
            ? (GameObject)PrefabUtility.InstantiatePrefab(portalPrefab)
            : GameObject.CreatePrimitive(PrimitiveType.Quad);

        go.name = "OutsideShatterPortal";
        go.transform.position = pos;
        go.transform.localScale = new Vector3(3.4f, 4.8f, 1f);

        // Inverted Reality Fracture material: pure black darkness inside, jagged pale ice-white glass rim!
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/Shaders/URPProceduralPortal.shader")
                        ?? Shader.Find("ForgottenKing/URPProceduralPortal");
        if (shader != null)
        {
            const string matPath = "Assets/Resources/PortalMaterials/OutsideShatterPortal.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = shader;

            mat.SetFloat("_MeshExpand", 1.0f);
            mat.SetVector("_Size", new Vector4(0.54f, 1.0f, 0f, 0f)); // narrower cracked-glass silhouette!
            mat.SetFloat("_OuterFrameWidth", 0.11f);
            mat.SetFloat("_InnerFrameOffset", 0.04f);
            mat.SetFloat("_InnerFrameWidth", 0.03f);
            mat.SetFloat("_OuterHaloWidth", 0.18f);
            mat.SetFloat("_EdgeWobble", 0.095f); // jagged shattered glass edge!
            mat.SetFloat("_EdgeFlicker", 1.15f);
            mat.SetColor("_HoleColor", Color.black);
            PortalVisualController.ApplyPaletteToMaterial(
                mat,
                outer: new Color(0.88f, 0.96f, 1.0f, 1f),
                innerA: Color.black,
                innerB: new Color(0.01f, 0.015f, 0.04f, 1f),
                spark: Color.white,
                active: true,
                activeIntensity: 2.6f,
                activeInnerIntensity: 0.25f,
                activeHaloIntensity: 0.04f);
            EditorUtility.SetDirty(mat);

            var r = go.GetComponentInChildren<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }

        var ltGO = new GameObject("ShatterLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 0f, -1.0f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(0.74f, 0.88f, 1f);
        lt.range = 16f;
        lt.intensity = 3.2f;

        var pvc = go.AddComponent<PortalVisualController>();
        pvc.outerColor = new Color(0.88f, 0.96f, 1.0f, 1f);
        pvc.innerColorA = Color.black;
        pvc.innerColorB = new Color(0.01f, 0.015f, 0.04f, 1f);
        pvc.sparkColor = Color.white;
        pvc.activeIntensity = 2.6f;
        pvc.activeInnerIntensity = 0.25f;
        pvc.activeHaloIntensity = 0.04f;
        pvc.isActivePortal = true;
        pvc.portalLight = lt;

        var signAnchor = new GameObject("SignAnchor");
        signAnchor.transform.SetParent(go.transform, false);
        signAnchor.transform.localScale = new Vector3(1f / 3.4f, 1f / 4.8f, 1f);
        CreateWorldSign(signAnchor.transform, "THE SHATTER\n(STEP INTO DARKNESS)", new Vector3(0f, 4.1f, -0.2f), new Color(0.90f, 0.96f, 1f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "STEP INTO THE SHATTER";
        inter.secondarySubtitle = "One-way rift — anyone who enters is forgotten";
        inter.accentColor = new Color(0.84f, 0.94f, 1f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 3.2f, 0f);
        inter.priority = 4;

        return (pvc, inter, go.transform);
    }

    // ==================== FORBIDDEN LIBRARY ENVIRONMENT & PROPS ====================

    static void BuildLibraryTilemap()
    {
        // Warm antique brown stone/timber from cave_tileset.png (distinct from grey Crypt, blue Cave, green Forest!)
        Sprite floorA = LoadSubSprite(CaveTilesetPath, "tileset-cave_32");
        Sprite floorB = LoadSubSprite(CaveTilesetPath, "tileset-cave_33");
        Sprite platL  = LoadSubSprite(CaveTilesetPath, "tileset-cave_108");
        Sprite platM1 = LoadSubSprite(CaveTilesetPath, "tileset-cave_109");
        Sprite platM2 = LoadSubSprite(CaveTilesetPath, "tileset-cave_110");
        Sprite platR  = LoadSubSprite(CaveTilesetPath, "tileset-cave_111");
        Sprite bedrock = EnsureWarmStoneBedrock16();

        Tile tFloorA = EnsureTile("Assets/Resources/UpperWorld/Tile_LibFloorA.asset", floorA);
        Tile tFloorB = EnsureTile("Assets/Resources/UpperWorld/Tile_LibFloorB.asset", floorB != null ? floorB : floorA);
        Tile tFill   = EnsureTile("Assets/Resources/UpperWorld/Tile_LibFill.asset", bedrock);
        Tile tPlatL  = EnsureTile("Assets/Resources/UpperWorld/Tile_LibPlatL.asset", platL != null ? platL : floorA);
        Tile tPlatM1 = EnsureTile("Assets/Resources/UpperWorld/Tile_LibPlatM1.asset", platM1 != null ? platM1 : floorA);
        Tile tPlatM2 = EnsureTile("Assets/Resources/UpperWorld/Tile_LibPlatM2.asset", platM2 != null ? platM2 : floorB);
        Tile tPlatR  = EnsureTile("Assets/Resources/UpperWorld/Tile_LibPlatR.asset", platR != null ? platR : floorA);

        var gridGO = new GameObject("LibraryTilesGrid");
        gridGO.transform.position = new Vector3(0f, -0.5f, 0.5f);
        gridGO.transform.localScale = new Vector3(6.25f, 6.25f, 1f);
        var grid = gridGO.AddComponent<Grid>();
        grid.cellSize = new Vector3(0.16f, 0.16f, 0f);

        var tmGO = new GameObject("LibraryTilemap");
        tmGO.transform.SetParent(gridGO.transform, false);
        var tm = tmGO.AddComponent<Tilemap>();
        var tr = tmGO.AddComponent<TilemapRenderer>();
        var cutoutMat = AssetDatabase.LoadAssetAtPath<Material>(CutoutMatPath);
        if (cutoutMat != null) tr.sharedMaterial = cutoutMat;
        tr.sortingOrder = 0;

        foreach (var col in Object.FindObjectsByType<BoxCollider>(FindObjectsInactive.Include))
        {
            if (col == null || !col.enabled || col.isTrigger || col.gameObject.layer != 6) continue;
            if (col.GetComponent<PlayerController>() != null) continue;

            string n = col.gameObject.name.ToLowerInvariant();
            Bounds b = col.bounds;
            bool isWall = b.size.y > b.size.x * 1.5f;
            bool isCeil = !isWall && (n.Contains("top") || n.Contains("ceil") || b.center.y > 18f);

            var mr = col.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;
            if (isWall || isCeil) continue;

            int minX = Mathf.RoundToInt(b.min.x);
            int maxX = Mathf.RoundToInt(b.max.x) - 1;
            int topY = Mathf.RoundToInt(b.max.y - (-0.5f)) - 1;
            if (maxX < minX) maxX = minX;

            if (n.Contains("bottom") || topY <= 1)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    tm.SetTile(new Vector3Int(x, topY, 0), ((x & 1) == 0) ? tFloorA : tFloorB);
                    for (int y = topY - 1; y >= topY - 5; y--) tm.SetTile(new Vector3Int(x, y, 0), tFill);
                }
            }
            else
            {
                for (int x = minX; x <= maxX; x++)
                {
                    Tile t = (x == minX) ? tPlatL : (x == maxX ? tPlatR : (((x & 1) == 0) ? tPlatM1 : tPlatM2));
                    tm.SetTile(new Vector3Int(x, topY, 0), t);
                }
            }
        }
        tm.RefreshAllTiles();
    }

    static Light[] BuildLibraryEnvironment()
    {
        var root = new GameObject("ForbiddenLibraryEnvironment");

        Sprite castleBrick = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/CastleBrick.png");
        Sprite woodPanel   = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/WoodPanel.png");
        Sprite gothicWin   = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/GothicWindow.png");
        Sprite banner      = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/RoyalBanner.png");
        Sprite square      = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);

        // Warm mahogany & antique masonry interior walls
        CreateSpriteObj(root.transform, "ArchiveBackWall", square, new Vector3(0f, 10f, 10f), new Vector3(76f, 26f, 1f), new Color(0.11f, 0.075f, 0.06f, 1f), -20);
        if (castleBrick != null)
        {
            for (float x = -30f; x <= 30f; x += 6f)
            for (float y = 2f; y <= 18f; y += 4.5f)
            {
                CreateSpriteObj(root.transform, $"LibBrick_{x}_{y}", castleBrick, new Vector3(x, y, 8.5f), new Vector3(1.5f, 1.5f, 1f), new Color(0.45f, 0.34f, 0.28f, 0.72f), -16);
            }
        }

        // 5 Towering Gothic Arched Windows casting soft diagonal golden sunbeams!
        float[] winXs = { -22f, -11f, 0f, 11f, 22f };
        for (int i = 0; i < winXs.Length; i++)
        {
            if (gothicWin != null)
                CreateSpriteObj(root.transform, $"LibGothicWindow_{i}", gothicWin, new Vector3(winXs[i], 10.5f, 6.5f), new Vector3(1.2f, 1.25f, 1f), new Color(0.95f, 0.88f, 0.72f, 0.92f), -12);
            var beam = CreateSpriteObj(root.transform, $"Sunbeam_{i}", square, new Vector3(winXs[i] + 1.8f, 6.2f, 5.2f), new Vector3(3.0f, 14f, 1f), new Color(1f, 0.88f, 0.56f, 0.042f), -9);
            beam.transform.localRotation = Quaternion.Euler(0f, 0f, 14f);
        }

        // Tall Wooden Royal Bookshelves lined with colorful leather-bound tomes across all 3 tiers!
        Vector3[] shelfPositions =
        {
            new Vector3(-18.5f, 0.5f, 2.2f),
            new Vector3(-10.5f, 0.5f, 2.2f),
            new Vector3(  2.5f, 0.5f, 2.2f),
            new Vector3( 12.0f, 0.5f, 2.2f),
            new Vector3( 22.5f, 0.5f, 2.2f),
            new Vector3(-11.5f, 6.5f, 2.2f),
            new Vector3(  0.0f, 6.5f, 2.2f),
            new Vector3( 11.5f, 6.5f, 2.2f),
            new Vector3( -5.0f, 12.5f, 2.2f),
            new Vector3(  5.0f, 12.5f, 2.2f)
        };
        for (int i = 0; i < shelfPositions.Length; i++)
        {
            BuildBookshelf(root.transform, $"Bookshelf_{i}", shelfPositions[i], woodPanel, square);
        }

        if (banner != null)
        {
            CreateSpriteObj(root.transform, "ArchiveBannerL", banner, new Vector3(-6.2f, 15.8f, 3.0f), new Vector3(1.5f, 1.6f, 1f), new Color(0.92f, 0.86f, 0.74f), -7);
            CreateSpriteObj(root.transform, "ArchiveBannerR", banner, new Vector3( 6.2f, 15.8f, 3.0f), new Vector3(1.5f, 1.6f, 1f), new Color(0.92f, 0.86f, 0.74f), -7);
        }

        // Warm amber archive candle braziers (brighten as the 2 puzzle levers are pulled!)
        var fireFrames = LoadFireFrames();
        var puzzleLights = new List<Light>();
        Vector3[] brazierPos =
        {
            new Vector3(-16.5f, 1.15f, 1.2f),
            new Vector3( 16.5f, 1.15f, 1.2f),
            new Vector3( -5.0f, 7.15f, 1.2f),
            new Vector3(  5.0f, 7.15f, 1.2f),
            new Vector3( -3.5f, 13.15f, 1.2f),
            new Vector3(  3.5f, 13.15f, 1.2f)
        };
        for (int i = 0; i < brazierPos.Length; i++)
        {
            var bgo = new GameObject($"ArchiveSconce_{i}");
            bgo.transform.SetParent(root.transform);
            bgo.transform.position = brazierPos[i];
            bgo.transform.localScale = new Vector3(6.5f, 6.5f, 1f);
            var sr = bgo.AddComponent<SpriteRenderer>();
            if (fireFrames.Length > 0) sr.sprite = fireFrames[0];
            sr.sortingOrder = -2;
            var anim = bgo.AddComponent<SpriteFrameAnimator>();
            anim.frames = fireFrames;
            anim.fps = 8.5f;

            var lgo = new GameObject("ArchiveLight");
            lgo.transform.SetParent(bgo.transform, false);
            lgo.transform.localPosition = new Vector3(0f, 0.2f, -0.35f);
            var lt = lgo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1f, 0.78f, 0.38f);
            lt.range = 16f;
            lt.intensity = 1.6f;
            puzzleLights.Add(lt);
        }

        // Floating golden archive dust motes
        var dustPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DustMotesPrefabPath);
        if (dustPrefab != null)
        {
            var dust = (GameObject)PrefabUtility.InstantiatePrefab(dustPrefab);
            dust.name = "LibraryDustMotes";
            dust.transform.SetParent(root.transform);
            dust.transform.position = new Vector3(0f, 9f, 1.5f);
            dust.transform.localScale = new Vector3(3.8f, 2.8f, 1f);
        }

        return puzzleLights.ToArray();
    }

    static void BuildBookshelf(Transform parent, string name, Vector3 pos, Sprite woodPanel, Sprite square)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent);
        go.transform.position = pos;

        // Tall dark-mahogany frame
        CreateSpriteObj(go.transform, "ShelfOuter", square, new Vector3(0f, 2.35f, 0.15f), new Vector3(3.4f, 4.7f, 1f), new Color(0.24f, 0.14f, 0.09f, 1f), -6);
        if (woodPanel != null)
            CreateSpriteObj(go.transform, "ShelfBack", woodPanel, new Vector3(0f, 2.35f, 0.12f), new Vector3(0.75f, 1.45f, 1f), new Color(0.42f, 0.28f, 0.18f, 0.9f), -5);

        // 4 Horizontal wooden shelves filled with colorful leather-bound books
        Color[] bookColors =
        {
            new Color(0.62f, 0.20f, 0.18f),
            new Color(0.20f, 0.34f, 0.56f),
            new Color(0.22f, 0.44f, 0.28f),
            new Color(0.72f, 0.56f, 0.24f),
            new Color(0.46f, 0.24f, 0.48f)
        };
        for (int row = 0; row < 4; row++)
        {
            float sy = 0.65f + row * 1.05f;
            CreateSpriteObj(go.transform, $"Plank_{row}", square, new Vector3(0f, sy, 0.06f), new Vector3(3.1f, 0.16f, 1f), new Color(0.36f, 0.22f, 0.13f, 1f), -4);
            for (int b = 0; b < 7; b++)
            {
                int seed = (row * 13 + b * 7 + name.GetHashCode()) & 0x7FFFFFFF;
                if (seed % 9 == 0) continue; // natural occasional missing book gap!
                float bx = -1.25f + b * 0.41f;
                float bh = 0.56f + (seed % 3) * 0.11f;
                Color bc = bookColors[seed % bookColors.Length];
                CreateSpriteObj(go.transform, $"Book_{row}_{b}", square, new Vector3(bx, sy + 0.08f + bh * 0.5f, 0.04f), new Vector3(0.30f, bh, 1f), bc, -4);
            }
        }
    }

    static WorldInteractable BuildLibraryExitDoor(Vector3 pos)
    {
        var go = new GameObject("LibraryExitDoor");
        go.transform.position = pos;
        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        CreateSpriteObj(go.transform, "Frame", square, new Vector3(0f, 2.9f, 0.2f), new Vector3(4.0f, 5.8f, 1f), new Color(0.34f, 0.26f, 0.18f, 1f), -2);
        CreateSpriteObj(go.transform, "Inner", square, new Vector3(0f, 2.7f, 0.15f), new Vector3(3.1f, 5.1f, 1f), new Color(0.16f, 0.11f, 0.08f, 1f), -1);
        CreateWorldSign(go.transform, "EXIT TO\nROYAL PALACE", new Vector3(0f, 6.5f, -0.2f), new Color(1f, 0.90f, 0.60f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "RETURN TO THE ROYAL PALACE";
        inter.secondarySubtitle = "Exit the Forbidden Library";
        inter.accentColor = new Color(1f, 0.88f, 0.48f);
        inter.interactRadius = 3.6f;
        inter.promptOffset = new Vector3(0f, 4.8f, 0f);
        inter.priority = 3;
        return inter;
    }

    static (WorldInteractable interact, SpriteRenderer sr) BuildArchiveLever(Vector3 pos, string name, string signText, Sprite leverOff)
    {
        var go = new GameObject(name);
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        CreateSpriteObj(go.transform, "Pedestal", square, new Vector3(0f, 0.55f, 0.1f), new Vector3(1.2f, 1.1f, 1f), new Color(0.32f, 0.28f, 0.26f, 1f), 1);

        var leverGO = new GameObject("LeverVisual");
        leverGO.transform.SetParent(go.transform, false);
        leverGO.transform.localPosition = new Vector3(0f, 1.45f, 0f);
        leverGO.transform.localScale = new Vector3(1.35f, 1.35f, 1f);
        var sr = leverGO.AddComponent<SpriteRenderer>();
        sr.sprite = leverOff != null ? leverOff : square;
        sr.sortingOrder = 3;

        CreateWorldSign(go.transform, signText, new Vector3(0f, 2.75f, -0.2f), new Color(1f, 0.88f, 0.46f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = $"PULL ARCHIVE {signText}";
        inter.secondarySubtitle = "Ignite archive light conduit";
        inter.accentColor = new Color(1f, 0.86f, 0.40f);
        inter.interactRadius = 3.4f;
        inter.promptOffset = new Vector3(0f, 3.4f, 0f);
        inter.priority = 3;
        return (inter, sr);
    }

    static (WorldInteractable interact, SpriteRenderer glow) BuildJournalPageProp(Vector3 pos, string name, string prompt, string sub, string sign)
    {
        var go = new GameObject(name);
        go.transform.position = pos;

        Sprite parch = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);
        var glow = CreateSpriteObj(go.transform, "PageGlow", parch, new Vector3(0f, 1.3f, 0.04f), new Vector3(0.30f, 0.32f, 1f), new Color(1f, 0.86f, 0.38f, 0.72f), 2);
        var note = CreateSpriteObj(go.transform, "PageVisual", parch, new Vector3(0f, 1.3f, 0f), new Vector3(0.22f, 0.24f, 1f), Color.white, 3);
        note.transform.localRotation = Quaternion.Euler(0f, 0f, -6f);

        CreateWorldSign(go.transform, sign, new Vector3(0f, 2.6f, -0.2f), new Color(1f, 0.90f, 0.56f));

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = prompt;
        inter.secondarySubtitle = sub;
        inter.accentColor = new Color(1f, 0.86f, 0.42f);
        inter.interactRadius = 3.2f;
        inter.promptOffset = new Vector3(0f, 3.3f, 0f);
        inter.priority = 3;
        return (inter, glow);
    }

    static (WorldInteractable interact, GameObject wardVisual, SpriteRenderer glow) BuildScholarStudyDesk(Vector3 pos)
    {
        var go = new GameObject("ScholarStudyDesk");
        go.transform.position = pos;

        Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WhiteSquarePath);
        Sprite parch  = AssetDatabase.LoadAssetAtPath<Sprite>(ParchmentPath);

        // Grand Scholar's mahogany desk
        CreateSpriteObj(go.transform, "DeskTop",  square, new Vector3(0f, 1.25f, 0.08f), new Vector3(4.0f, 0.36f, 1f), new Color(0.46f, 0.28f, 0.14f, 1f), 1);
        CreateSpriteObj(go.transform, "DeskBody", square, new Vector3(0f, 0.62f, 0.10f), new Vector3(3.4f, 1.1f, 1f), new Color(0.30f, 0.18f, 0.10f, 1f), 0);

        var glow = CreateSpriteObj(go.transform, "JournalGlow", parch, new Vector3(0f, 1.85f, 0.04f), new Vector3(0.36f, 0.38f, 1f), new Color(1f, 0.88f, 0.40f, 0.78f), 2);
        CreateSpriteObj(go.transform, "JournalOpen", parch, new Vector3(0f, 1.85f, 0f), new Vector3(0.28f, 0.30f, 1f), Color.white, 3);

        // Arcane ward dome (vanishes once both archive levers are pulled!)
        var ward = new GameObject("DeskArcaneWard");
        ward.transform.SetParent(go.transform, false);
        ward.transform.localPosition = new Vector3(0f, 2.0f, -0.05f);
        var w1 = CreateSpriteObj(ward.transform, "WardDiamond", square, Vector3.zero, new Vector3(2.8f, 2.8f, 1f), new Color(0.72f, 0.44f, 1f, 0.35f), 4);
        w1.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        CreateWorldSign(go.transform, "SCHOLAR'S DESK\n(FINAL PAGE & MAP)", new Vector3(0f, 3.85f, -0.2f), new Color(1f, 0.90f, 0.50f));

        var ltGO = new GameObject("DeskLight");
        ltGO.transform.SetParent(go.transform, false);
        ltGO.transform.localPosition = new Vector3(0f, 2.4f, -1.4f);
        var lt = ltGO.AddComponent<Light>();
        lt.type = LightType.Point;
        lt.color = new Color(1f, 0.86f, 0.45f);
        lt.range = 12f;
        lt.intensity = 3.2f;

        var inter = go.AddComponent<WorldInteractable>();
        inter.promptLabel = "READ SCHOLAR'S FINAL PAGE & MAP";
        inter.secondarySubtitle = "Pull both archive levers below first";
        inter.accentColor = new Color(1f, 0.88f, 0.40f);
        inter.interactRadius = 3.8f;
        inter.promptOffset = new Vector3(0f, 4.4f, 0f);
        inter.priority = 4;
        return (inter, ward, glow);
    }

    // ==================== NON-DESTRUCTIVE SPRITE EXTRACTION ====================

    static void EnsureUpperWorldSpritesExtracted()
    {
        EnsureDirectories();

        // Pure CPU LoadImage guarantees exact Unity bottom-left coordinates (zero Metal RenderTexture Y-flip!)
        Texture2D assetsTex = LoadRawPngFromAsset(LegacyAssetsPath);
        if (assetsTex != null)
        {
            ExtractSubSprite(assetsTex, new RectInt(  0,  16, 56, 108), $"{UpperSpriteDir}/GothicWindow.png", 16f);
            ExtractSubSprite(assetsTex, new RectInt(128, 176, 16,  32), $"{UpperSpriteDir}/RoyalBanner.png",  16f);
            ExtractSubSprite(assetsTex, new RectInt(144, 176, 64,  48), $"{UpperSpriteDir}/WoodPanel.png",    16f);
            ExtractSubSprite(assetsTex, new RectInt(176,  80, 64,  48), $"{UpperSpriteDir}/CastleBrick.png",  16f);
            ExtractSubSprite(assetsTex, new RectInt( 64, 128, 16,  16), $"{UpperSpriteDir}/LeverOff.png",     16f);
            ExtractSubSprite(assetsTex, new RectInt( 80, 128, 16,  16), $"{UpperSpriteDir}/LeverOn.png",      16f);
            Object.DestroyImmediate(assetsTex);
        }

        Texture2D guardTex = LoadRawPngFromAsset(GuardIdleSheetPath);
        if (guardTex != null)
        {
            int fw = guardTex.width / 10;
            for (int i = 0; i < 10; i++)
                ExtractSubSprite(guardTex, new RectInt(i * fw, 0, fw, guardTex.height), $"{UpperSpriteDir}/GuardIdle_{i}.png", 32f);
            Object.DestroyImmediate(guardTex);
        }

        // Configure handcrafted unarmed villager NPC sprites (BottomCenter pivot, crisp Point filter)
        for (int i = 0; i < 4; i++)
        {
            ConfigureNpcSpriteImport($"{UpperSpriteDir}/MotherIdle_{i}.png", 16f);
            ConfigureNpcSpriteImport($"{UpperSpriteDir}/CryingBoyIdle_{i}.png", 16f);
        }
    }

    static void ConfigureNpcSpriteImport(string assetPath, float ppu)
    {
        if (!File.Exists(assetPath)) return;
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (imp == null) return;
        imp.textureType = TextureImporterType.Sprite;
        imp.spriteImportMode = SpriteImportMode.Single;
        imp.spritePixelsPerUnit = ppu;
        imp.filterMode = FilterMode.Point;
        imp.textureCompression = TextureImporterCompression.Uncompressed;
        var settings = new TextureImporterSettings();
        imp.ReadTextureSettings(settings);
        settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
        settings.spritePivot = new Vector2(0.5f, 0f);
        imp.SetTextureSettings(settings);
        imp.SaveAndReimport();
    }

    static Texture2D LoadRawPngFromAsset(string assetPath)
    {
        if (!File.Exists(assetPath)) return null;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.LoadImage(File.ReadAllBytes(assetPath));
        return tex;
    }

    static void ExtractSubSprite(Texture2D src, RectInt pixelRect, string outPath, float ppu)
    {
        if (src == null) return;
        int w = Mathf.Clamp(pixelRect.width, 1, src.width - pixelRect.x);
        int h = Mathf.Clamp(pixelRect.height, 1, src.height - pixelRect.y);

        Color[] pixels = src.GetPixels(pixelRect.x, pixelRect.y, w, h);
        Texture2D cropped = new Texture2D(w, h, TextureFormat.RGBA32, false);
        cropped.SetPixels(pixels);
        cropped.Apply();
        File.WriteAllBytes(outPath, cropped.EncodeToPNG());
        Object.DestroyImmediate(cropped);

        AssetDatabase.ImportAsset(outPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(outPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.spritePixelsPerUnit = ppu;
            imp.filterMode = FilterMode.Point;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }
    }

    // ==================== COMMON HELPERS ====================

    static void EnsureDirectories()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder("Assets/Resources/UpperWorld"))
            AssetDatabase.CreateFolder("Assets/Resources", "UpperWorld");
        if (!AssetDatabase.IsValidFolder("Assets/Resources/PortalMaterials"))
            AssetDatabase.CreateFolder("Assets/Resources", "PortalMaterials");
    }

    static void StripArenaCombatObjects(Scene scene, bool keepFloatingPlatforms)
    {
        var keep = new HashSet<string> { "bottomPlatform", "leftWall", "rightWall", "topWall" };
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go == null) continue;
            string n = go.name;
            if (n == "A*" || n == "Backgrounds" || n == "PlatformTilesGrid" || n == "ArenaPlatformTilemap" || n == "Enemy" || n == "Enemy(Clone)")
            {
                Object.DestroyImmediate(go);
                continue;
            }
            if (!keepFloatingPlatforms && !keep.Contains(n) && go.layer == 6 &&
                go.GetComponent<BoxCollider>() != null && go.GetComponent<PlayerController>() == null)
            {
                Object.DestroyImmediate(go);
            }
        }
        foreach (var sc in Object.FindObjectsByType<SpawnController>(FindObjectsInactive.Include))
            Object.DestroyImmediate(sc);
        foreach (var pe in Object.FindObjectsByType<PlatformEntries>(FindObjectsInactive.Include))
            Object.DestroyImmediate(pe);
        if (!keepFloatingPlatforms)
        {
            foreach (var ow in Object.FindObjectsByType<OneWayPlatform>(FindObjectsInactive.Include))
                Object.DestroyImmediate(ow);
        }
    }

    static void ConfigureBounds(Scene scene, float floorCenterX, float floorWidth, float leftX, float rightX, float topY)
    {
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go == null) continue;
            if (go.name == "bottomPlatform")
            {
                go.transform.position = new Vector3(floorCenterX, 0f, 0f);
                go.transform.localScale = new Vector3(floorWidth, 1f, 4f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "leftWall")
            {
                go.transform.position = new Vector3(leftX, 12f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "rightWall")
            {
                go.transform.position = new Vector3(rightX, 12f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            else if (go.name == "topWall")
            {
                go.transform.position = new Vector3(floorCenterX, topY, 0f);
                go.transform.localScale = new Vector3(floorWidth + 8f, 1f, 4f);
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
        }
    }

    static Sprite EnsureWarmStoneBedrock16()
    {
        const string texPath = "Assets/Resources/UpperWorld/WarmStoneBedrock16.png";
        var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        Color baseC = new Color(0.22f, 0.19f, 0.17f, 1f);
        Color darkC = new Color(0.16f, 0.13f, 0.12f, 1f);
        Color litC  = new Color(0.28f, 0.25f, 0.22f, 1f);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            int h = (x * 73856093 ^ y * 19349663) & 31;
            Color c = (h == 3 || h == 15 || y == 8) ? darkC : ((h == 7 || h == 21) ? litC : baseC);
            tex.SetPixel(x, y, c);
        }
        tex.Apply();
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.spritePixelsToUnits = 100f;
            imp.filterMode = FilterMode.Point;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(texPath);
    }

    static Sprite[] LoadExtractedFrames(string prefix, int count)
    {
        var list = new List<Sprite>();
        for (int i = 0; i < count; i++)
        {
            var s = AssetDatabase.LoadAssetAtPath<Sprite>($"{UpperSpriteDir}/{prefix}{i}.png");
            if (s != null) list.Add(s);
        }
        return list.ToArray();
    }

    static Sprite[] LoadSequentialSprites(string prefix, int start, int end, float ppu)
    {
        var list = new List<Sprite>();
        for (int i = start; i <= end; i++)
        {
            string p = $"{prefix}{i}.png";
            var imp = AssetImporter.GetAtPath(p) as TextureImporter;
            if (imp != null && (imp.textureType != TextureImporterType.Sprite || imp.spriteImportMode != SpriteImportMode.Single))
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.spritePixelsToUnits = ppu;
                imp.filterMode = FilterMode.Point;
                imp.SaveAndReimport();
            }
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(p);
            if (s != null) list.Add(s);
        }
        return list.ToArray();
    }

    static Sprite[] LoadFireFrames()
    {
        var list = new List<Sprite>();
        for (int i = 21; i <= 26; i++)
        {
            var s = LoadSubSprite(MiscAnimSheetPath, $"objects-animated-1_{i}");
            if (s != null) list.Add(s);
        }
        return list.ToArray();
    }

    static Sprite LoadSubSprite(string sheetPath, string spriteName)
    {
        var all = AssetDatabase.LoadAllAssetsAtPath(sheetPath);
        for (int i = 0; i < all.Length; i++)
            if (all[i] is Sprite s && s.name == spriteName) return s;
        return null;
    }

    static Tile EnsureTile(string assetPath, Sprite sprite)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Tile>(assetPath);
        if (existing != null) { existing.sprite = sprite; EditorUtility.SetDirty(existing); return existing; }
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.None;
        AssetDatabase.CreateAsset(tile, assetPath);
        return tile;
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
}
