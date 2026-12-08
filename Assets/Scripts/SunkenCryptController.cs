using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Orchestrates Chapter 4: Arena II — The Sunken Crypt (5 curated levels linked by Procedural Portal
/// Effect gates, culminating in Boss: The Royal Guard, the Empty Royal Tomb, Clue Message II, Key II,
/// the King's first direct whisper, and the Return Portal to the Cave Hub).
///
/// Built non-destructively over Arena 2's tiered platform layout, <see cref="PlatformEntries"/>,
/// <see cref="SpawnController"/>, and A* graph so all enemy AI tracking remains 100% intact.
/// </summary>
public class SunkenCryptController : MonoBehaviour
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
    public Transform floodWaterLayer;
    public Vector3 playerLevelStartPosition = new Vector3(-22f, 4.6f, 0f);
    public string caveHubSceneName = "CaveHub";

    [Header("Difficulty")]
    [Tooltip("Multiplier for how difficult Sunken Crypt enemies and The Royal Guard boss are to finish (scales HP, damage, aggression, and combo breaks). Multiplies with Settings > Enemy Difficulty.")]
    [Range(0.25f, 4.0f)] public float enemyFinishDifficulty = 1.0f;

    float EffectiveDifficulty => Mathf.Clamp(enemyFinishDifficulty * GameSettings.EnemyDifficulty, 0.25f, 4.0f);

    [Header("Portals & Story Landmarks")]
    public GameObject levelPortalObject;
    public PortalVisualController levelPortalVisual;
    public WorldInteractable levelPortalInteractable;

    public GameObject returnPortalObject;
    public PortalVisualController returnPortalVisual;
    public WorldInteractable returnPortalInteractable;

    public GameObject kingPortraitObject;
    public WorldInteractable kingPortraitInteractable;

    public GameObject ossuarySealObject;
    public WorldInteractable ossuarySealInteractable;

    public GameObject sorcererMarkObject;
    public WorldInteractable sorcererMarkInteractable;

    public GameObject emptyTombObject;
    public WorldInteractable emptyTombInteractable;

    [Header("Debug (Read-Only)")]
    public int currentLevel;
    public bool levelCleared;
    public bool arenaCompleted;
    public bool ossuarySealBroken;

    PlayerController playerController;
    PlayerCombat playerCombat;
    Enemy royalGuardBoss;
    float bossAuraTimer;
    bool startedInitialLevel;
    bool rewardClaimed;
    Vector3 baseWaterPos;
    bool hasBaseWaterPos;

    // Level 3 Ossuary undead-resurrection tracking
    readonly List<Enemy> activeLevelEnemies = new List<Enemy>();
    readonly List<Enemy> trackedUndyingSoldiers = new List<Enemy>();
    readonly List<float> pendingRespawnTimers = new List<float>();
    readonly List<Vector3> pendingRespawnPositions = new List<Vector3>();
    bool ossuaryReviveHintShown;

    // Sunken Crypt HUD + Boss Health Bar
    Canvas cryptHudCanvas;
    Text headerTitleText;
    Text headerSubText;
    Text enemyCountText;
    GameObject bossBarRoot;
    Image bossBarFill;
    Text bossNameText;
    Text bossHpText;

    static readonly string[] LevelNames =
    {
        "Drowned Gate",
        "Hall of Crowns",
        "The Ossuary",
        "Sorcerer's Mark",
        "The Empty Tomb"
    };

    static readonly Color[] LevelLightColors =
    {
        new Color(0.56f, 0.78f, 0.94f),
        new Color(0.50f, 0.74f, 0.92f),
        new Color(0.64f, 0.56f, 0.88f),
        new Color(0.66f, 0.48f, 0.94f),
        new Color(0.54f, 0.68f, 0.98f)
    };

    static readonly float[] LevelLightIntensities = { 0.88f, 0.82f, 0.76f, 0.72f, 0.80f };

    const string KingPortraitBody =
        "A grand royal portrait hangs above the black water, preserved by cold stone and shadow.\n\n" +
        "The crown is older than your father's kingdom — yet his eyes, his brow, the line of his jaw...\n\n" +
        "He looks unmistakably like you.";

    const string SorcererMarkBody =
        "A jagged arcane sigil is carved into every archway of the Sunken Crypt, still humming with dark warmth.\n\n" +
        "You recognize it at once — it is the exact same royal mark that sealed the Forbidden Library back in the palace.\n\n" +
        "Whoever bound the library also built the magic that holds this tomb together.";

    const string Clue2CanonBody =
        "\"I was king of this land long before your grandfathers were born. I feared death more than any enemy. " +
        "So I called a sorcerer, and he gave me a life without end. No blade can kill me. No time can end me. " +
        "Your blood is my blood, little prince. You are my child's child's child.\"\n\n" +
        "— Carved inside the empty royal sarcophagus. Key II rests upon the stone lid.\n\n" +
        "KEY II OBTAINED — Return through the portal to the Cave Hub.";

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

        if (floodWaterLayer != null)
        {
            baseWaterPos = floodWaterLayer.position;
            hasBaseWaterPos = true;
        }

        HideAllLandmarks();
        BuildCryptHud();
    }

    void OnEnable()
    {
        if (levelPortalInteractable != null) levelPortalInteractable.Interacted += HandleLevelPortal;
        if (returnPortalInteractable != null) returnPortalInteractable.Interacted += HandleReturnPortal;
        if (kingPortraitInteractable != null) kingPortraitInteractable.Interacted += HandleKingPortrait;
        if (ossuarySealInteractable != null) ossuarySealInteractable.Interacted += HandleOssuarySeal;
        if (sorcererMarkInteractable != null) sorcererMarkInteractable.Interacted += HandleSorcererMark;
        if (emptyTombInteractable != null) emptyTombInteractable.Interacted += HandleEmptyTomb;
    }

    void OnDisable()
    {
        if (levelPortalInteractable != null) levelPortalInteractable.Interacted -= HandleLevelPortal;
        if (returnPortalInteractable != null) returnPortalInteractable.Interacted -= HandleReturnPortal;
        if (kingPortraitInteractable != null) kingPortraitInteractable.Interacted -= HandleKingPortrait;
        if (ossuarySealInteractable != null) ossuarySealInteractable.Interacted -= HandleOssuarySeal;
        if (sorcererMarkInteractable != null) sorcererMarkInteractable.Interacted -= HandleSorcererMark;
        if (emptyTombInteractable != null) emptyTombInteractable.Interacted -= HandleEmptyTomb;
    }

    void OnDestroy()
    {
        if (cryptHudCanvas != null) Destroy(cryptHudCanvas.gameObject);
    }

    void Start()
    {
        GameSaveData.SavedSceneName = "SunkenCrypt";
    }

    void HideAllLandmarks()
    {
        if (levelPortalObject != null) levelPortalObject.SetActive(false);
        if (returnPortalObject != null) returnPortalObject.SetActive(false);
        if (kingPortraitObject != null) kingPortraitObject.SetActive(false);
        if (ossuarySealObject != null) ossuarySealObject.SetActive(false);
        if (sorcererMarkObject != null) sorcererMarkObject.SetActive(false);
        if (emptyTombObject != null) emptyTombObject.SetActive(false);
    }

    void Update()
    {
        bool menuOpen = GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None;
        bool dead = playerCombat != null && playerCombat.IsDead;

        if (cryptHudCanvas != null)
        {
            bool showHud = !menuOpen && !dead && !StoryDialogueUI.IsModalOpen;
            if (cryptHudCanvas.gameObject.activeSelf != showHud)
                cryptHudCanvas.gameObject.SetActive(showHud);
        }

        if (dead) return;

        if (!startedInitialLevel && !GameMenuUI.IsGameplayBlocked)
        {
            startedInitialLevel = true;
            BeginLevel(1);
            return;
        }

        if (!startedInitialLevel) return;

        UpdateFloodWaterVisual();
        UpdateOssuaryResurrection();
        UpdateBossVisualsAndHud();

        int alive = CountAliveEnemies();
        bool sealBlockingClear = (currentLevel == 3 && !ossuarySealBroken);
        UpdateCryptHudCounts(alive, sealBlockingClear);

        if (!levelCleared && !sealBlockingClear && alive == 0 && pendingRespawnTimers.Count == 0)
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
        ossuarySealBroken = (currentLevel != 3);
        ossuaryReviveHintShown = false;
        royalGuardBoss = null;

        HideAllLandmarks();
        activeLevelEnemies.Clear();
        trackedUndyingSoldiers.Clear();
        pendingRespawnTimers.Clear();
        pendingRespawnPositions.Clear();

        if (spawner != null) spawner.ClearAllSpawnedEnemies();

        // Place player cleanly on the left side of the flooded crypt hall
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
            headerTitleText.text = EndlessWaves.Header("ARENA II: THE SUNKEN CRYPT", currentLevel, TotalLevels, Endless);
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
            case 1: // Drowned Gate: flooded outer hall with broken king statues
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.0f, 1.0f, new Vector3(2f, 4.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.0f, 1.0f, new Vector3(12f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.0f, 1.0f, new Vector3(20f, 4.5f, 0f), diff));
                break;

            case 2: // Hall of Crowns: rising tide + portrait of the Old King on the gallery
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.15f, 1.05f, new Vector3(-4f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.15f, 1.05f, new Vector3(8f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(rat,     1.1f,  1.05f, new Vector3(18f, 4.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.15f, 1.05f, new Vector3(22f, 4.5f, 0f), diff));
                if (kingPortraitObject != null) kingPortraitObject.SetActive(true);
                break;

            case 3: // The Ossuary: Undying Crypt Soldiers rise again until the Ossuary Seal is broken!
                var u1 = spawner.SpawnSpecificEnemy(soldier, 1.15f, 1.1f, new Vector3(2f, 4.5f, 0f), diff);
                var u2 = spawner.SpawnSpecificEnemy(soldier, 1.15f, 1.1f, new Vector3(18f, 4.5f, 0f), diff);
                RegisterUndyingSoldier(u1);
                RegisterUndyingSoldier(u2);
                AddEnemy(spawner.SpawnSpecificEnemy(rat, 1.15f, 1.05f, new Vector3(8f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat, 1.05f, 1.05f, new Vector3(0f, 14.5f, 0f), diff));
                if (ossuarySealObject != null) ossuarySealObject.SetActive(true);
                break;

            case 4: // Sorcerer's Mark: dark arcane crypt halls with the Forbidden Library sigil
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.3f, 1.15f, new Vector3(-6f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(soldier, 1.3f, 1.15f, new Vector3(18f, 4.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(slime,   1.25f, 1.15f, new Vector3(4f, 14.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(rat,     1.2f, 1.1f, new Vector3(22f, 4.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat,     1.15f, 1.1f, new Vector3(-2f, 15.0f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat,     1.15f, 1.1f, new Vector3(14f, 14.5f, 0f), diff));
                if (sorcererMarkObject != null) sorcererMarkObject.SetActive(true);
                break;

            case 5: // The Empty Tomb: BOSS — THE ROYAL GUARD (Full Multi-Phase Boss AI!)
                royalGuardBoss = spawner.SpawnSpecificEnemy(soldier, 1f, 1f, new Vector3(14f, 5.2f, 0f), 1f);
                if (royalGuardBoss != null)
                {
                    BossCombatBrain.AttachToBoss(
                        royalGuardBoss,
                        bossName: "THE ROYAL GUARD",
                        scaleMultiplier: 1.65f,
                        baseHpMultiplier: 7.2f,
                        difficulty: diff,
                        bossColor: new Color(0.42f, 0.78f, 1.0f, 1f),
                        enrageSpeaker: "THE ROYAL GUARD UNLEASHES ROYAL FURY",
                        enrageLine: "Spectral blue lightning erupts from the King's first knight — dodge the shockwaves!");
                    AddEnemy(royalGuardBoss);
                }
                AddEnemy(spawner.SpawnSpecificEnemy(slime, 1.0f, 1.0f, new Vector3(0f, 8.5f, 0f), diff));
                AddEnemy(spawner.SpawnSpecificEnemy(bat,   1.0f, 1.0f, new Vector3(8f, 14.5f, 0f), diff));
                break;
        }
    }

    void RegisterUndyingSoldier(Enemy e)
    {
        if (e == null) return;
        e.enemyName = "Undying Guard";
        AddEnemy(e);
        trackedUndyingSoldiers.Add(e);
    }

    void UpdateOssuaryResurrection()
    {
        if (currentLevel != 3 || ossuarySealBroken) return;

        // Detect any undying soldier that died while the seal is still intact and queue their resurrection
        for (int i = trackedUndyingSoldiers.Count - 1; i >= 0; i--)
        {
            var e = trackedUndyingSoldiers[i];
            if (e == null || e.IsDead)
            {
                Vector3 pos = e != null ? e.transform.position : new Vector3(10f, 4.5f, 0f);
                pos.y = Mathf.Max(4.5f, pos.y);
                trackedUndyingSoldiers.RemoveAt(i);
                pendingRespawnTimers.Add(1.65f);
                pendingRespawnPositions.Add(pos);

                if (!ossuaryReviveHintShown)
                {
                    ossuaryReviveHintShown = true;
                    StoryDialogueUI.Instance?.ShowWhisper(
                        "THE OSSUARY SEAL",
                        "Undead soldiers rise again while the crimson seal stands! Climb to the middle gallery and press [E] to break it!",
                        5.8f,
                        new Color(0.95f, 0.36f, 0.72f));
                }
            }
        }

        // Tick pending resurrections
        for (int i = pendingRespawnTimers.Count - 1; i >= 0; i--)
        {
            pendingRespawnTimers[i] -= Time.deltaTime;
            if (pendingRespawnTimers[i] <= 0f)
            {
                Vector3 pos = pendingRespawnPositions[i];
                pendingRespawnTimers.RemoveAt(i);
                pendingRespawnPositions.RemoveAt(i);

                GameObject soldier = FindEnemyPrefab("enemy", "soldier", 0);
                if (spawner != null && soldier != null)
                {
                    var revived = spawner.SpawnSpecificEnemy(soldier, 1.1f, 1.05f, pos, EffectiveDifficulty);
                    RegisterUndyingSoldier(revived);
                    FXKit.Sparkle(pos, 2.2f, new Color(0.86f, 0.32f, 0.96f), 14f);
                    for (int k = 0; k < 8; k++)
                    {
                        FXKit.SoulMote(pos + new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(-0.5f, 1.2f), 0f),
                                       new Color(0.86f, 0.32f, 0.96f), 0.9f);
                    }
                    StoryDialogueUI.Instance?.PlayCue(false);
                }
            }
        }
    }

    void UpdateFloodWaterVisual()
    {
        if (!hasBaseWaterPos || floodWaterLayer == null) return;
        // Level 2 (Hall of Crowns): dark tide swells upward gently, then settles back once cleared
        float targetOffset = (currentLevel == 2 && !levelCleared)
            ? 0.95f + 0.16f * Mathf.Sin(Time.time * 1.4f)
            : 0.08f * Mathf.Sin(Time.time * 1.1f);
        Vector3 target = baseWaterPos + new Vector3(0f, targetOffset, 0f);
        floodWaterLayer.position = Vector3.Lerp(floodWaterLayer.position, target, Time.deltaTime * 1.8f);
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
                    bossName: cycle > 1 ? "THE ROYAL GUARD" + "  " + Roman(cycle) : "THE ROYAL GUARD",
                    scaleMultiplier: 1.6f * EndlessWaves.BossScale(level),
                    baseHpMultiplier: 6.5f * EndlessWaves.BossHealthScale(level),
                    difficulty: diff,
                    bossColor: new Color(0.86f, 0.48f, 1f, 1f),
                    enrageSpeaker: "THE ROYAL GUARD ENRAGES",
                    enrageLine: "Black water floods the tomb - the Guard's blade quickens!");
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

        EndlessMode.SubmitRound("SunkenCrypt", level);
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
                ui.ShowWhisper("LEVEL 1 — DROWNED GATE", "Statues of old kings line the flooded hall — every single face has been shattered.", 5.0f, new Color(0.55f, 0.84f, 1f));
                break;
            case 2:
                ui.ShowWhisper("LEVEL 2 — HALL OF CROWNS", "Black water rises across the stone. A royal portrait hangs intact on the upper gallery...", 5.2f, new Color(0.60f, 0.86f, 1f));
                break;
            case 3:
                ui.ShowWhisper("LEVEL 3 — THE OSSUARY", "Undying soldiers patrol beneath a glowing crimson seal on the gallery. Break the seal [E] to end their revival!", 5.6f, new Color(0.95f, 0.42f, 0.76f));
                break;
            case 4:
                ui.ShowWhisper("LEVEL 4 — SORCERER'S MARK", "The same magic symbol that sealed the Forbidden Library glows on the crypt wall above...", 5.2f, new Color(0.76f, 0.56f, 1f));
                break;
            case 5:
                ui.ShowWhisper("LEVEL 5 — THE EMPTY TOMB", "THE ROYAL GUARD — the King's first knight — steps forward to defend the empty sarcophagus!", 5.6f, new Color(0.58f, 0.82f, 1f));
                break;
        }
    }

    void OnCurrentLevelCleared()
    {
        levelCleared = true;

        // Restore some HP between Sunken Crypt levels
        if (playerCombat != null && !playerCombat.IsDead)
        {
            playerCombat.SetHealth(Mathf.Min(playerCombat.maxHealth, playerCombat.health + 24f));
        }

        if (currentLevel < LevelCap)
        {
            int nextLevel = currentLevel + 1;
            string nextName = EndlessWaves.NameFor(LevelNames, nextLevel);

            if (levelPortalObject != null)
            {
                levelPortalObject.SetActive(true);
                FXKit.Sparkle(levelPortalObject.transform.position + Vector3.up * 1.2f, 2.2f, new Color(0.38f, 0.72f, 1f), 16f);
            }
            if (levelPortalVisual != null)
            {
                bool isBossNext = IsBossLevel(nextLevel);
                levelPortalVisual.Configure(
                    isBossNext ? new Color(0.88f, 0.42f, 1.0f, 1f) : new Color(0.38f, 0.72f, 1.0f, 1f),
                    isBossNext ? new Color(0.12f, 0.02f, 0.18f, 1f) : new Color(0.02f, 0.06f, 0.18f, 1f),
                    isBossNext ? new Color(0.66f, 0.20f, 0.92f, 1f) : new Color(0.16f, 0.48f, 0.96f, 1f),
                    Color.white,
                    true);
            }
            if (levelPortalInteractable != null)
            {
                levelPortalInteractable.priority = 3;
                levelPortalInteractable.promptLabel = $"ENTER LEVEL {nextLevel} — {nextName.ToUpperInvariant()}";
                levelPortalInteractable.secondarySubtitle = IsBossLevel(nextLevel) ? "BOSS AHEAD • THE ROYAL GUARD" : "Descend deeper into the Sunken Crypt";
                levelPortalInteractable.accentColor = IsBossLevel(nextLevel) ? new Color(0.86f, 0.48f, 1f) : new Color(0.45f, 0.78f, 1f);
            }

            StoryDialogueUI.Instance?.PlayCue(true);
            StoryDialogueUI.Instance?.ShowWhisper(
                $"LEVEL {currentLevel} CLEARED",
                $"A sapphire rift opens to the east — enter Level {nextLevel}: {nextName}.",
                5.0f,
                new Color(0.48f, 0.80f, 1f));
        }
        else
        {
            // Level 5 (The Royal Guard) defeated!
            // Chapter done: this arena can now be replayed endlessly from the hub.
            if (!Endless) EndlessMode.MarkCleared("SunkenCrypt");

            arenaCompleted = true;
            GameFeel.Shake(0.42f);
            StoryDialogueUI.Instance?.PlayCue(true);

            if (emptyTombObject != null)
            {
                emptyTombObject.SetActive(true);
                FXKit.Sparkle(emptyTombObject.transform.position + Vector3.up * 1.4f, 2.6f, new Color(0.65f, 0.88f, 1f), 18f);
            }

            if (returnPortalObject != null) returnPortalObject.SetActive(true);
            if (returnPortalVisual != null) returnPortalVisual.SetPortalActive(rewardClaimed);
            if (returnPortalInteractable != null)
            {
                returnPortalInteractable.priority = rewardClaimed ? 3 : 2;
                returnPortalInteractable.promptLabel = "RETURN TO THE CAVE HUB";
                returnPortalInteractable.secondarySubtitle = rewardClaimed ? "Carry Key II to the Sealed Door" : "Inspect the Empty Tomb for Clue II & Key II first";
            }

            StoryDialogueUI.Instance?.ShowWhisper(
                "THE ROYAL GUARD HAS FALLEN",
                "The sarcophagus stands open... empty. Inspect the Empty Tomb to read Clue II and claim Key II.",
                6.0f,
                new Color(0.62f, 0.86f, 1f));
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
            IsBossLevel(next) ? "THE EMPTY TOMB • BOSS ENCOUNTER" : "ARENA II • THE SUNKEN CRYPT",
            () => BeginLevel(next),
            0.55f);
    }

    void HandleKingPortrait(WorldInteractable item)
    {
        GameSaveData.StoryReadCryptPortrait = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "HALL OF CROWNS • ROYAL PORTRAIT",
            "Portrait of the Old King",
            KingPortraitBody,
            new Color(0.48f, 0.76f, 1f));
    }

    void HandleOssuarySeal(WorldInteractable item)
    {
        if (ossuarySealBroken) return;
        ossuarySealBroken = true;
        pendingRespawnTimers.Clear();
        pendingRespawnPositions.Clear();

        GameFeel.Shake(0.35f);
        StoryDialogueUI.Instance?.PlayCue(true);

        if (ossuarySealObject != null)
        {
            Vector3 p = ossuarySealObject.transform.position + Vector3.up * 1.4f;
            FXKit.Sparkle(p, 2.8f, new Color(0.95f, 0.38f, 0.82f), 20f);
            for (int i = 0; i < 14; i++)
            {
                FXKit.SoulMote(p + new Vector3(Random.Range(-2f, 2f), Random.Range(-0.5f, 2f), 0f),
                               new Color(0.95f, 0.38f, 0.82f), 1.0f);
            }
            ossuarySealObject.SetActive(false);
        }

        StoryDialogueUI.Instance?.ShowWhisper(
            "OSSUARY SEAL SHATTERED",
            "The necromantic ward breaks! The undead soldiers can no longer rise — finish them off!",
            5.2f,
            new Color(0.55f, 0.94f, 0.86f));
    }

    void HandleSorcererMark(WorldInteractable item)
    {
        GameSaveData.StoryReadCryptMark = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "SORCERER'S MARK • CRYPT INSCRIPTION",
            "The Same Arcane Seal",
            SorcererMarkBody,
            new Color(0.76f, 0.48f, 1f));
    }

    void HandleEmptyTomb(WorldInteractable item)
    {
        rewardClaimed = true;
        GameSaveData.StoryHasClue2 = true;
        GameSaveData.StoryHasKey2 = true;
        GameSaveData.StoryReturningFromCrypt = true;

        if (emptyTombInteractable != null)
        {
            emptyTombInteractable.promptLabel = "RE-READ CLUE II (THE EMPTY TOMB)";
            emptyTombInteractable.secondarySubtitle = "Key II claimed ✓";
        }
        if (returnPortalVisual != null) returnPortalVisual.SetPortalActive(true);
        if (returnPortalInteractable != null)
        {
            returnPortalInteractable.priority = 3;
            returnPortalInteractable.promptLabel = "RETURN TO THE CAVE HUB";
            returnPortalInteractable.secondarySubtitle = "Bring Key II to the Sealed Chamber Door";
            returnPortalInteractable.accentColor = new Color(0.45f, 0.86f, 1f);
        }

        StoryDialogueUI.Instance?.ShowDocument(
            "CLUE MESSAGE II & KEY II OBTAINED",
            "Blood of the Undying King",
            Clue2CanonBody,
            new Color(0.48f, 0.78f, 1f),
            () =>
            {
                // Canon Chapter 4 key moment: the King speaks to the prince for the first time
                GameFeel.Shake(0.28f);
                StoryDialogueUI.Instance?.ShowWhisper(
                    "VOICE IN THE DARK",
                    "\"Welcome home, my blood.\"   (Return through the sapphire portal on the right to place Key II!)",
                    6.8f,
                    new Color(0.84f, 0.44f, 1f));
            });
    }

    void HandleReturnPortal(WorldInteractable item)
    {
        if (!rewardClaimed && !GameSaveData.StoryHasKey2)
        {
            StoryDialogueUI.Instance?.PlayCue(false);
            StoryDialogueUI.Instance?.ShowWhisper(
                "KEY II REMAINS",
                "Inspect the Empty Royal Tomb to claim Clue II & Key II before returning to the Cave Hub!",
                4.2f,
                new Color(0.55f, 0.82f, 1f));
            return;
        }

        GameSaveData.StoryReturningFromCrypt = true;
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndLoadScene(
            caveHubSceneName,
            "THE SHATTER — CAVE HUB",
            "Place Key II into the Sealed Chamber Door",
            preservePlayerState: true);
    }

    // ==================== BOSS & HUD ====================

    void UpdateBossVisualsAndHud()
    {
        bool showBoss = currentLevel == TotalLevels && royalGuardBoss != null && !royalGuardBoss.IsDead;
        if (bossBarRoot != null && bossBarRoot.activeSelf != showBoss)
            bossBarRoot.SetActive(showBoss);

        if (!showBoss) return;

        float frac = Mathf.Clamp01(royalGuardBoss.health / Mathf.Max(1f, royalGuardBoss.maxHealth));
        if (bossBarFill != null) bossBarFill.fillAmount = frac;
        if (bossHpText != null) bossHpText.text = $"{Mathf.CeilToInt(royalGuardBoss.health)} / {Mathf.CeilToInt(royalGuardBoss.maxHealth)}";

        bossAuraTimer -= Time.deltaTime;
        if (bossAuraTimer <= 0f)
        {
            bossAuraTimer = 0.13f;
            FXKit.SoulMote(
                royalGuardBoss.transform.position + new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(-0.4f, 1.8f), 0f),
                new Color(0.45f, 0.78f, 1f),
                1.0f);
        }
    }

    void UpdateCryptHudCounts(int alive, bool sealBlockingClear)
    {
        if (enemyCountText == null) return;
        if (arenaCompleted)
        {
            enemyCountText.text = rewardClaimed
                ? "ARENA II CLEARED — ENTER THE RETURN PORTAL"
                : "BOSS DEFEATED — INSPECT THE EMPTY TOMB FOR CLUE II & KEY II";
            enemyCountText.color = new Color(0.64f, 0.90f, 1f);
        }
        else if (levelCleared)
        {
            enemyCountText.text = $"LEVEL CLEARED — ENTER PORTAL TO LEVEL {currentLevel + 1}";
            enemyCountText.color = new Color(0.48f, 0.84f, 1f);
        }
        else if (sealBlockingClear)
        {
            enemyCountText.text = $"OSSUARY SEAL ACTIVE (BREAK WITH [E] ON GALLERY)  •  {alive} ENEMIES";
            enemyCountText.color = new Color(0.98f, 0.48f, 0.80f);
        }
        else
        {
            enemyCountText.text = alive == 1 ? "1 ENEMY REMAINING" : $"{alive} ENEMIES REMAINING";
            enemyCountText.color = new Color(0.88f, 0.92f, 0.98f);
        }
    }

    void BuildCryptHud()
    {
        var canvasGO = new GameObject("SunkenCryptHUD Canvas", typeof(Canvas), typeof(CanvasScaler));
        cryptHudCanvas = canvasGO.GetComponent<Canvas>();
        cryptHudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        cryptHudCanvas.sortingOrder = 95;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font f = GameFonts.Prose;

        headerTitleText = CreateTopText("CryptTitle", canvasGO.transform, new Vector2(0f, -20f), new Vector2(960f, 30f), 20, FontStyle.Bold, new Color(0.82f, 0.90f, 1f), f);
        headerSubText   = CreateTopText("CryptSub",   canvasGO.transform, new Vector2(0f, -46f), new Vector2(760f, 22f), 14, FontStyle.Bold, new Color(0.46f, 0.78f, 1f), f);
        enemyCountText  = CreateTopText("EnemyCount", canvasGO.transform, new Vector2(0f, -70f), new Vector2(920f, 22f), 14, FontStyle.Normal, Color.white, f);

        // Boss Health Bar (Level 5 — The Royal Guard)
        bossBarRoot = new GameObject("BossHealthBar", typeof(RectTransform), typeof(Image));
        bossBarRoot.transform.SetParent(canvasGO.transform, false);
        var brt = bossBarRoot.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 1f);
        brt.pivot = new Vector2(0.5f, 1f);
        brt.anchoredPosition = new Vector2(0f, -104f);
        brt.sizeDelta = new Vector2(640f, 26f);

        Sprite white = CreateWhiteSprite();
        var bgImg = bossBarRoot.GetComponent<Image>();
        bgImg.sprite = white;
        bgImg.color = new Color(0.04f, 0.06f, 0.12f, 0.92f);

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
        bossBarFill.color = new Color(0.32f, 0.62f, 0.98f, 1f);

        bossNameText = CreateTopText("BossName", brt, new Vector2(0f, 22f), new Vector2(640f, 22f), 15, FontStyle.Bold, new Color(0.76f, 0.88f, 1f), f);
        bossNameText.text = "THE ROYAL GUARD — THE KING'S FIRST KNIGHT";

        bossHpText = CreateTopText("BossHp", brt, new Vector2(0f, -3f), new Vector2(640f, 22f), 13, FontStyle.Bold, Color.white, f);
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
