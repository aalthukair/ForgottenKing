using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Orchestrates Chapter 3: Arena 1 — The Dead Forest (5 curated levels linked by Procedural Portal
/// Effect gates, culminating in Boss: The Warden, Clue Message 1, Key 1, and Return Portal to the
/// Cave Hub).
///
/// Uses the existing <see cref="SpawnController"/>, <see cref="PlatformEntries"/>, and A* graph
/// non-destructively so all 4 enemy AI types navigate platforms cleanly across every level.
/// </summary>
public class DeadForestController : MonoBehaviour
{
    public const int TotalLevels = 5;

    /// <summary>True while this arena is being replayed as an endless run.</summary>
    bool Endless => EndlessMode.Active;
    /// <summary>Last level that exists. Endless runs have no last level.</summary>
    int LevelCap => Endless ? int.MaxValue : TotalLevels;
    /// <summary>A boss waits at the end of every chapter, and every 5 levels after that.</summary>
    bool IsBossLevel(int level) => Endless ? EndlessWaves.IsBossLevel(level) : level == TotalLevels;

    [Header("Core References")]
    public SpawnController spawner;
    public Light mainDirectionalLight;
    public Vector3 playerLevelStartPosition = new Vector3(-21.4f, 4.5f, 0f);
    public string caveHubSceneName = "CaveHub";

    [Header("Difficulty")]
    [Tooltip("Multiplier for how difficult enemies and The Warden boss are to finish (scales HP, damage, aggression, and defensive combo-breaks). Multiplies with Settings > Enemy Difficulty.")]
    [Range(0.25f, 4.0f)] public float enemyFinishDifficulty = 1.0f;

    float EffectiveDifficulty => Mathf.Clamp(enemyFinishDifficulty * GameSettings.EnemyDifficulty, 0.25f, 4.0f);

    [Header("Portals & Story Landmarks")]
    public GameObject levelPortalObject;
    public PortalVisualController levelPortalVisual;
    public WorldInteractable levelPortalInteractable;

    public GameObject returnPortalObject;
    public PortalVisualController returnPortalVisual;
    public WorldInteractable returnPortalInteractable;

    public GameObject tornPageObject;
    public WorldInteractable tornPageInteractable;

    public GameObject rewardAltarObject;
    public WorldInteractable rewardAltarInteractable;

    [Header("Debug (Read-Only)")]
    public int currentLevel;
    public bool levelCleared;
    public bool arenaCompleted;

    PlayerController playerController;
    PlayerCombat playerCombat;
    Enemy wardenBoss;
    float wardenAuraTimer;
    bool startedInitialLevel;
    bool rewardClaimed;

    readonly List<Enemy> activeLevelEnemies = new List<Enemy>();

    // Dead Forest HUD + Boss Health Bar
    Canvas forestHudCanvas;
    Text headerTitleText;
    Text headerSubText;
    Text enemyCountText;
    GameObject bossBarRoot;
    Image bossBarFill;
    Text bossNameText;
    Text bossHpText;

    static readonly string[] LevelNames =
    {
        "Grey Edge",
        "Hanging Roots",
        "The Hunters' Path",
        "Hollow Grove",
        "Heart of the Forest"
    };

    static readonly Color[] LevelLightColors =
    {
        new Color(0.80f, 0.86f, 0.90f),
        new Color(0.72f, 0.84f, 0.78f),
        new Color(0.64f, 0.76f, 0.84f),
        new Color(0.58f, 0.68f, 0.82f),
        new Color(0.72f, 0.56f, 0.64f)
    };

    static readonly float[] LevelLightIntensities = { 1.05f, 0.95f, 0.88f, 0.82f, 0.76f };

    const string TornPageBody =
        "\"The roots here drink no rain, only shadow. Every time I close my eyes I forget the colour of my own cloak.\n\n" +
        "The King's shades stalk these paths looking for living minds. If you are reading this, keep moving toward the Heart of the Forest.\"\n— Torn page from the Scholar's Journal";

    const string Clue1CanonBody =
        "\"From your King: you need to go to the Upper World and bring some humans to charge my power.\"\n\n" +
        "— You realize the truth: the missing people did not walk into the Shatter by chance. The King's servants take them, and the world forgets them.\n\n" +
        "KEY I OBTAINED — Return through the portal to the Cave Hub.";

    void Awake()
    {
        StoryDialogueUI.EnsureInCurrentScene();
        if (spawner == null) spawner = FindAnyObjectByType<SpawnController>();
        if (spawner != null)
        {
            spawner.spawnOnStart = false;
            spawner.autoAdvanceRounds = false;
            spawner.showRoundUI = false;
        }

        playerController = FindAnyObjectByType<PlayerController>();
        playerCombat = FindAnyObjectByType<PlayerCombat>();

        HideAllLandmarks();
        BuildForestHud();
    }

    void OnEnable()
    {
        if (levelPortalInteractable != null) levelPortalInteractable.Interacted += HandleLevelPortal;
        if (returnPortalInteractable != null) returnPortalInteractable.Interacted += HandleReturnPortal;
        if (tornPageInteractable != null) tornPageInteractable.Interacted += HandleTornPage;
        if (rewardAltarInteractable != null) rewardAltarInteractable.Interacted += HandleRewardAltar;
    }

    void OnDisable()
    {
        if (levelPortalInteractable != null) levelPortalInteractable.Interacted -= HandleLevelPortal;
        if (returnPortalInteractable != null) returnPortalInteractable.Interacted -= HandleReturnPortal;
        if (tornPageInteractable != null) tornPageInteractable.Interacted -= HandleTornPage;
        if (rewardAltarInteractable != null) rewardAltarInteractable.Interacted -= HandleRewardAltar;
    }

    void OnDestroy()
    {
        if (forestHudCanvas != null) Destroy(forestHudCanvas.gameObject);
    }

    void Start()
    {
        GameSaveData.SavedSceneName = "DeadForest";
    }

    void HideAllLandmarks()
    {
        if (levelPortalObject != null) levelPortalObject.SetActive(false);
        if (returnPortalObject != null) returnPortalObject.SetActive(false);
        if (tornPageObject != null) tornPageObject.SetActive(false);
        if (rewardAltarObject != null) rewardAltarObject.SetActive(false);
    }

    void Update()
    {
        bool menuOpen = GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None;
        bool dead = playerCombat != null && playerCombat.IsDead;

        if (forestHudCanvas != null)
        {
            bool showHud = !menuOpen && !dead && !StoryDialogueUI.IsModalOpen;
            if (forestHudCanvas.gameObject.activeSelf != showHud)
                forestHudCanvas.gameObject.SetActive(showHud);
        }

        if (dead) return;

        if (!startedInitialLevel && !GameMenuUI.IsGameplayBlocked)
        {
            startedInitialLevel = true;
            BeginLevel(1);
            return;
        }

        if (!startedInitialLevel) return;

        UpdateBossVisualsAndHud();

        int alive = CountAliveEnemies();
        UpdateForestHudCounts(alive);

        if (!levelCleared && alive == 0)
        {
            OnCurrentLevelCleared();
        }
    }

    // ==================== LEVEL ORCHESTRATION ====================

    void BeginLevel(int level)
    {
        currentLevel = Mathf.Clamp(level, 1, LevelCap);
        levelCleared = false;
        arenaCompleted = false;
        wardenBoss = null;

        HideAllLandmarks();
        activeLevelEnemies.Clear();
        if (spawner != null) spawner.ClearAllSpawnedEnemies();

        // Position player cleanly at the western entrance of the forest clearing
        if (playerController != null)
        {
            var rb = playerController.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = playerLevelStartPosition;
                rb.linearVelocity = Vector3.zero;
            }
            playerController.transform.position = playerLevelStartPosition;
            playerController.SetFacing(1);
        }

        // Shift forest lighting mood subtly deeper with each level
        int idx = currentLevel - 1;
        if (mainDirectionalLight != null)
        {
            mainDirectionalLight.color = LevelLightColors[idx];
            mainDirectionalLight.intensity = LevelLightIntensities[idx];
        }

        // In an endless run the only way on is the next-level portal, so the return
        // portal stays shut for the whole run - otherwise both sit lit at once the
        // moment a level is cleared. Leaving is done by dying or quitting to the menu.
        if (Endless)
        {
            if (returnPortalObject != null) returnPortalObject.SetActive(false);
            if (returnPortalVisual != null) returnPortalVisual.SetPortalActive(false);
        }

        SpawnCuratedWave(currentLevel);
        TriggerLevelStoryBeat(currentLevel);

        if (headerTitleText != null)
            headerTitleText.text = EndlessWaves.Header("ARENA I: THE DEAD FOREST", currentLevel, TotalLevels, Endless);
        if (headerSubText != null)
            headerSubText.text = LevelNames[idx].ToUpperInvariant();
    }

    void SpawnCuratedWave(int level)
    {
        // An endless run builds its own waves: the curated five are a scripted story
        // beat, not a difficulty curve that can keep going.
        if (Endless) { SpawnEndlessWave(level); return; }

        if (spawner == null || spawner.enemyPrefabs == null || spawner.enemyPrefabs.Length == 0) return;

        GameObject soldier = FindEnemyPrefab("enemy", "soldier", 0);
        GameObject slime   = FindEnemyPrefab("enemy2", "slime", 1);
        GameObject rat     = FindEnemyPrefab("rat", "rat", 2);
        GameObject bat     = FindEnemyPrefab("bat", "bat", 3);

        float diff = EffectiveDifficulty;
        switch (level)
        {
            case 1: // Grey Edge: learn combat on weak forest shades
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 0.85f, 0.85f, new Vector3(4f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 0.85f, 0.85f, new Vector3(16f, 3.5f, 0f), diff));
                break;

            case 2: // Hanging Roots: shades + slime + torn scholar journal page
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.0f, 1.0f, new Vector3(2f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.0f, 1.0f, new Vector3(15f, 9.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.0f, 1.0f, new Vector3(22f, 3.5f, 0f), diff));
                if (tornPageObject != null) tornPageObject.SetActive(true);
                break;

            case 3: // The Hunters' Path: full 4-type squad
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.1f, 1.05f, new Vector3(0f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.1f, 1.05f, new Vector3(12f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(rat,     1.1f, 1.05f, new Vector3(19f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat,     1.0f, 1.05f, new Vector3(10f, 11.5f, 0f), diff));
                break;

            case 4: // Hollow Grove: heavier mix
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.2f, 1.1f, new Vector3(-2f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.2f, 1.1f, new Vector3(18f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.2f, 1.1f, new Vector3(10f, 9.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(rat,     1.15f, 1.1f, new Vector3(23f, 3.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat,     1.1f, 1.1f, new Vector3(14f, 12.0f, 0f), diff));
                break;

            case 5: // Heart of the Forest: BOSS — THE WARDEN (Full Multi-Phase Boss AI!) + forest shades
                wardenBoss = spawner.SpawnSpecificEnemy(soldier, 1f, 1f, new Vector3(14f, 4.8f, 0f), 1f);
                if (wardenBoss != null)
                {
                    BossCombatBrain.AttachToBoss(
                        wardenBoss,
                        bossName: "THE WARDEN",
                        scaleMultiplier: 1.55f,
                        baseHpMultiplier: 6.0f,
                        difficulty: diff,
                        bossColor: new Color(0.32f, 0.96f, 0.62f, 1f),
                        enrageSpeaker: "THE WARDEN ENRAGES",
                        enrageLine: "Dead roots surge with green fire — The Warden's strikes grow relentless!");
                    AddEnemy(wardenBoss);
                }
                AddEnemy(spawner.SpawnSpecificEnemy(bat, 0.9f, 0.95f, new Vector3(6f, 12.0f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(rat, 0.9f, 0.95f, new Vector3(22f, 3.5f, 0f), diff));
                break;
        }
    }

    /// <summary>
    /// Procedural wave for an endless run. Enemy count and stats climb with the level,
    /// and every fifth level fields the arena's boss again, tougher each cycle.
    /// </summary>
    void SpawnEndlessWave(int level)
    {
        if (spawner == null || spawner.enemyPrefabs == null || spawner.enemyPrefabs.Length == 0) return;

        GameObject soldier = FindEnemyPrefab("enemy", "soldier", 0);
        GameObject slime   = FindEnemyPrefab("enemy2", "slime", 1);
        GameObject rat     = FindEnemyPrefab("rat", "rat", 2);
        GameObject bat     = FindEnemyPrefab("bat", "bat", 3);

        float diff = EffectiveDifficulty;
        float hp   = EndlessWaves.HealthScale(level);
        float dmg  = EndlessWaves.DamageScale(level);

        if (EndlessWaves.IsBossLevel(level))
        {
            var boss = spawner.SpawnSpecificEnemy(soldier, 1f, 1f, new Vector3(14f, 4.8f, 0f), 1f);
            if (boss != null)
            {
                int cycle = EndlessWaves.BossCycle(level);
                BossCombatBrain.AttachToBoss(
                    boss,
                    bossName: cycle > 1 ? "THE WARDEN" + "  " + Roman(cycle) : "THE WARDEN",
                    scaleMultiplier: 1.55f * EndlessWaves.BossScale(level),
                    baseHpMultiplier: 6.0f * EndlessWaves.BossHealthScale(level),
                    difficulty: diff,
                    bossColor: new Color(0.32f, 0.96f, 0.62f, 1f),
                    enrageSpeaker: "THE WARDEN ENRAGES",
                    enrageLine: "Dead roots surge with green fire - The Warden's strikes grow relentless!");
                AddEnemy(boss);
            }
        }

        // Spread the escort across the arena so they do not all arrive from one side.
        int count = EndlessWaves.MobCount(level);
        var types = new GameObject[] { soldier, slime, rat, bat };
        for (int i = 0; i < count; i++)
        {
            GameObject type = types[i % types.Length];
            bool flier = type == bat;
            float x = -4f + (i * 29f / Mathf.Max(1, count));
            float y = flier ? 12.0f : 4.8f;
            AddEnemy(spawner.SpawnSpecificEnemy(type, hp, dmg, new Vector3(x, y, 0f), diff));
        }

        EndlessMode.SubmitRound("DeadForest", level);
    }

    static string Roman(int n)
    {
        switch (n)
        {
            case 1: return "I";   case 2: return "II";  case 3: return "III";
            case 4: return "IV";  case 5: return "V";   case 6: return "VI";
            case 7: return "VII"; case 8: return "VIII"; case 9: return "IX";
            default: return n.ToString();
        }
    }

    GameObject FindEnemyPrefab(string fileHint, string nameHint, int fallbackIdx)
    {
        var list = spawner.enemyPrefabs;
        for (int i = 0; i < list.Length; i++)
        {
            if (list[i] == null) continue;
            string n = list[i].name.ToLowerInvariant();
            var e = list[i].GetComponent<Enemy>();
            string en = e != null ? e.enemyName.ToLowerInvariant() : string.Empty;
            if (n == fileHint || en.Contains(nameHint) || n.Contains(nameHint))
                return list[i];
        }
        return list[Mathf.Clamp(fallbackIdx, 0, list.Length - 1)];
    }

    void AddEnemy(Enemy e)
    {
        if (e != null) activeLevelEnemies.Add(e);
    }

    int CountAliveEnemies()
    {
        int alive = 0;
        for (int i = activeLevelEnemies.Count - 1; i >= 0; i--)
        {
            if (activeLevelEnemies[i] == null)
            {
                activeLevelEnemies.RemoveAt(i);
                continue;
            }
            if (!activeLevelEnemies[i].IsDead) alive++;
        }
        return alive;
    }

    void TriggerLevelStoryBeat(int level)
    {
        var ui = StoryDialogueUI.Instance;
        if (ui == null) return;

        switch (level)
        {
            case 1:
                ui.ShowWhisper("LEVEL 1 — GREY EDGE", "Footprints in the ash... the Scholar came through here.", 4.6f, new Color(0.75f, 0.88f, 0.82f));
                break;
            case 2:
                ui.ShowWhisper("LEVEL 2 — HANGING ROOTS", "A torn page from the Scholar's journal lies glinting on the ground.", 4.6f, new Color(0.88f, 0.78f, 0.45f));
                break;
            case 3:
                ui.ShowWhisper("LEVEL 3 — THE HUNTERS' PATH", "Through the mist, shadow servants drag a sleeping villager toward a rift...", 5.0f, new Color(0.65f, 0.82f, 1f));
                break;
            case 4:
                ui.ShowWhisper("FORGOTTEN VILLAGER", "\"...Crown...\"", 4.4f, new Color(0.82f, 0.64f, 1f));
                break;
            case 5:
                ui.ShowWhisper("LEVEL 5 — HEART OF THE FOREST", "THE WARDEN rises from the dead wood! Defeat the forest guardian to claim Key I.", 5.5f, new Color(1f, 0.48f, 0.42f));
                break;
        }
    }

    void OnCurrentLevelCleared()
    {
        levelCleared = true;

        // Restore some HP between Dead Forest levels
        if (playerCombat != null && !playerCombat.IsDead)
        {
            playerCombat.SetHealth(Mathf.Min(playerCombat.maxHealth, playerCombat.health + 22f));
        }

        if (currentLevel < LevelCap)
        {
            int nextLevel = currentLevel + 1;
            string nextName = EndlessWaves.NameFor(LevelNames, nextLevel);

            if (levelPortalObject != null)
            {
                levelPortalObject.SetActive(true);
                FXKit.Sparkle(levelPortalObject.transform.position + Vector3.up * 1.2f, 2.2f, new Color(0.35f, 0.96f, 0.72f), 16f);
            }
            if (levelPortalVisual != null)
            {
                bool isBossNext = IsBossLevel(nextLevel);
                levelPortalVisual.Configure(
                    isBossNext ? new Color(1f, 0.35f, 0.30f, 1f) : new Color(0.32f, 0.96f, 0.72f, 1f),
                    isBossNext ? new Color(0.16f, 0.02f, 0.04f, 1f) : new Color(0.02f, 0.14f, 0.12f, 1f),
                    isBossNext ? new Color(0.85f, 0.18f, 0.16f, 1f) : new Color(0.10f, 0.75f, 0.56f, 1f),
                    Color.white,
                    true);
            }
            if (levelPortalInteractable != null)
            {
                levelPortalInteractable.promptLabel = $"ENTER LEVEL {nextLevel} — {nextName.ToUpperInvariant()}";
                levelPortalInteractable.secondarySubtitle = IsBossLevel(nextLevel) ? "BOSS AHEAD • THE WARDEN" : "Step through the forest portal";
                levelPortalInteractable.accentColor = IsBossLevel(nextLevel) ? new Color(1f, 0.40f, 0.34f) : new Color(0.35f, 0.96f, 0.72f);
            }

            StoryDialogueUI.Instance?.PlayCue(true);
            StoryDialogueUI.Instance?.ShowWhisper(
                $"LEVEL {currentLevel} CLEARED",
                $"A forest portal opens to the east — step through to Level {nextLevel}: {nextName}.",
                5.0f,
                new Color(0.38f, 0.96f, 0.74f));
        }
        else
        {
            // Level 5 (The Warden) defeated!
            arenaCompleted = true;
            GameFeel.Shake(0.40f);
            StoryDialogueUI.Instance?.PlayCue(true);

            // Chapter done: this arena can now be replayed endlessly from the hub.
            if (!Endless) EndlessMode.MarkCleared("DeadForest");

            if (rewardAltarObject != null)
            {
                rewardAltarObject.SetActive(true);
                FXKit.Sparkle(rewardAltarObject.transform.position + Vector3.up * 1.2f, 2.5f, new Color(1f, 0.88f, 0.35f), 16f);
            }

            // Also reveal the return portal (locked until Clue I & Key I are picked up!)
            if (returnPortalObject != null) returnPortalObject.SetActive(true);
            if (returnPortalVisual != null) returnPortalVisual.SetPortalActive(rewardClaimed);
            if (returnPortalInteractable != null)
            {
                returnPortalInteractable.promptLabel = "RETURN TO THE CAVE HUB";
                returnPortalInteractable.secondarySubtitle = rewardClaimed ? "Carry Key I to the Sealed Door" : "Claim Clue I & Key I first";
            }

            StoryDialogueUI.Instance?.ShowWhisper(
                "THE WARDEN HAS FALLEN",
                "The forest guardian dropped the King's Order (Clue I) and Key I! Claim them at the golden relic.",
                6.0f,
                new Color(1f, 0.88f, 0.38f));
        }
    }

    // ==================== INTERACTABLE HANDLERS ====================

    void HandleLevelPortal(WorldInteractable item)
    {
        if (!levelCleared || currentLevel >= LevelCap) return;
        int next = currentLevel + 1;
        string nextName = EndlessWaves.NameFor(LevelNames, next);
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndRun(
            Endless ? $"LEVEL {next} — {nextName.ToUpperInvariant()}" : $"LEVEL {next} / {TotalLevels} — {nextName.ToUpperInvariant()}",
            IsBossLevel(next) ? "HEART OF THE FOREST • BOSS ENCOUNTER" : "ARENA I • THE DEAD FOREST",
            () => BeginLevel(next),
            0.55f);
    }

    void HandleTornPage(WorldInteractable item)
    {
        GameSaveData.StoryReadTornPage = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "TORN JOURNAL PAGE • HANGING ROOTS",
            "Notes of the Scholar",
            TornPageBody,
            new Color(0.50f, 0.86f, 0.56f));
    }

    void HandleRewardAltar(WorldInteractable item)
    {
        rewardClaimed = true;
        GameSaveData.StoryHasClue1 = true;
        GameSaveData.StoryHasKey1 = true;
        GameSaveData.StoryReturningFromForest = true;

        if (rewardAltarInteractable != null)
        {
            rewardAltarInteractable.promptLabel = "RE-READ CLUE I (THE KING'S ORDER)";
            rewardAltarInteractable.secondarySubtitle = "Key I claimed ✓";
        }
        if (returnPortalVisual != null) returnPortalVisual.SetPortalActive(true);
        if (returnPortalInteractable != null)
        {
            returnPortalInteractable.priority = 3;
            returnPortalInteractable.promptLabel = "RETURN TO THE CAVE HUB";
            returnPortalInteractable.secondarySubtitle = "Bring Key I to the Sealed Chamber Door";
            returnPortalInteractable.accentColor = new Color(0.45f, 0.86f, 1f);
        }

        StoryDialogueUI.Instance?.ShowDocument(
            "CLUE MESSAGE I & KEY I OBTAINED",
            "The King's Order",
            Clue1CanonBody,
            new Color(1f, 0.84f, 0.34f),
            () =>
            {
                StoryDialogueUI.Instance?.ShowWhisper(
                    "RETURN PORTAL OPEN",
                    "Step through the glowing blue portal on the right to return to the Cave Hub with Key I!",
                    5.5f,
                    new Color(0.55f, 0.88f, 1f));
            });
    }

    void HandleReturnPortal(WorldInteractable item)
    {
        if (!rewardClaimed && !GameSaveData.StoryHasKey1)
        {
            StoryDialogueUI.Instance?.PlayCue(false);
            StoryDialogueUI.Instance?.ShowWhisper(
                "KEY I REMAINS",
                "Claim Clue I & Key I from the golden relic before returning to the Cave Hub!",
                4.0f,
                new Color(1f, 0.84f, 0.36f));
            return;
        }

        GameSaveData.StoryReturningFromForest = true;
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndLoadScene(
            caveHubSceneName,
            "THE SHATTER — CAVE HUB",
            "Place Key I into the Sealed Chamber Door",
            preservePlayerState: true);
    }

    // ==================== BOSS & HUD ====================

    void UpdateBossVisualsAndHud()
    {
        bool showBoss = currentLevel == TotalLevels && wardenBoss != null && !wardenBoss.IsDead;
        if (bossBarRoot != null && bossBarRoot.activeSelf != showBoss)
            bossBarRoot.SetActive(showBoss);

        if (!showBoss) return;

        float frac = Mathf.Clamp01(wardenBoss.health / Mathf.Max(1f, wardenBoss.maxHealth));
        if (bossBarFill != null) bossBarFill.fillAmount = frac;
        if (bossHpText != null) bossHpText.text = $"{Mathf.CeilToInt(wardenBoss.health)} / {Mathf.CeilToInt(wardenBoss.maxHealth)}";

        wardenAuraTimer -= Time.deltaTime;
        if (wardenAuraTimer <= 0f)
        {
            wardenAuraTimer = 0.14f;
            FXKit.SoulMote(
                wardenBoss.transform.position + new Vector3(Random.Range(-1.1f, 1.1f), Random.Range(-0.4f, 1.6f), 0f),
                new Color(0.32f, 0.92f, 0.52f),
                0.95f);
        }
    }

    void UpdateForestHudCounts(int alive)
    {
        if (enemyCountText == null) return;
        if (arenaCompleted)
        {
            enemyCountText.text = rewardClaimed
                ? "ARENA CLEARED — ENTER THE RETURN PORTAL"
                : "BOSS DEFEATED — CLAIM CLUE I & KEY I";
            enemyCountText.color = new Color(1f, 0.88f, 0.40f);
        }
        else if (levelCleared)
        {
            enemyCountText.text = $"LEVEL CLEARED — ENTER PORTAL TO LEVEL {currentLevel + 1}";
            enemyCountText.color = new Color(0.40f, 0.96f, 0.74f);
        }
        else
        {
            enemyCountText.text = alive == 1 ? "1 ENEMY REMAINING" : $"{alive} ENEMIES REMAINING";
            enemyCountText.color = new Color(0.88f, 0.90f, 0.94f);
        }
    }

    void BuildForestHud()
    {
        var canvasGO = new GameObject("DeadForestHUD Canvas", typeof(Canvas), typeof(CanvasScaler));
        forestHudCanvas = canvasGO.GetComponent<Canvas>();
        forestHudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        forestHudCanvas.sortingOrder = 95;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font f = GameFonts.Prose;

        headerTitleText = CreateTopText("ForestTitle", canvasGO.transform, new Vector2(0f, -20f), new Vector2(920f, 30f), 20, FontStyle.Bold, new Color(0.92f, 0.86f, 0.68f), f);
        headerSubText   = CreateTopText("ForestSub",   canvasGO.transform, new Vector2(0f, -46f), new Vector2(760f, 22f), 14, FontStyle.Bold, new Color(0.55f, 0.92f, 0.74f), f);
        enemyCountText  = CreateTopText("EnemyCount",  canvasGO.transform, new Vector2(0f, -70f), new Vector2(760f, 22f), 14, FontStyle.Normal, Color.white, f);

        // Boss Health Bar (Level 5 — The Warden)
        bossBarRoot = new GameObject("BossHealthBar", typeof(RectTransform), typeof(Image));
        bossBarRoot.transform.SetParent(canvasGO.transform, false);
        var brt = bossBarRoot.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 1f);
        brt.pivot = new Vector2(0.5f, 1f);
        brt.anchoredPosition = new Vector2(0f, -104f);
        brt.sizeDelta = new Vector2(620f, 26f);

        Sprite white = CreateWhiteSprite();
        var bgImg = bossBarRoot.GetComponent<Image>();
        bgImg.sprite = white;
        bgImg.color = new Color(0.06f, 0.06f, 0.09f, 0.90f);

        var fillGO = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGO.transform.SetParent(brt, false);
        var frt = fillGO.GetComponent<RectTransform>();
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        frt.offsetMin = new Vector2(3f, 3f);
        frt.offsetMax = new Vector2(-3f, -3f);
        bossBarFill = fillGO.GetComponent<Image>();
        bossBarFill.sprite = white;
        bossBarFill.type = Image.Type.Filled;
        bossBarFill.fillMethod = Image.FillMethod.Horizontal;
        bossBarFill.color = new Color(0.86f, 0.22f, 0.28f, 1f);

        bossNameText = CreateTopText("BossName", brt, new Vector2(0f, 22f), new Vector2(620f, 22f), 15, FontStyle.Bold, new Color(1f, 0.72f, 0.68f), f);
        bossNameText.text = "THE WARDEN — FOREST GUARDIAN";

        bossHpText = CreateTopText("BossHp", brt, new Vector2(0f, -3f), new Vector2(620f, 22f), 13, FontStyle.Bold, Color.white, f);
        bossBarRoot.SetActive(false);
    }

    static Text CreateTopText(string name, Transform parent, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, Font font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var txt = go.GetComponent<Text>();
        txt.font = font;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color = col;
        txt.raycastTarget = false;
        var sh = go.GetComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
        sh.effectDistance = new Vector2(1.5f, -1.5f);
        return txt;
    }

    static Sprite CreateWhiteSprite()
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2);
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }
}
