using System;
using System.Collections.Generic;
using UnityEngine;

public enum RoundState
{
    Idle,
    Intermission,
    InProgress,
    Victory,
    GameOver
}

/// <summary>
/// Manages wave-based round progression and spawns enemies at random valid positions.
/// Tracks all enemies spawned for the current round and automatically starts the next
/// round once every enemy in the current round has been killed.
/// </summary>
public class SpawnController : MonoBehaviour
{
    public static SpawnController Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        Instance = null;
    }

    [Header("Prefabs")]
    [Tooltip("Enemy prefabs to choose from randomly when spawning.")]
    public GameObject[] enemyPrefabs;

    [Header("Round Counts")]
    [Tooltip("Automatically start round 1 when the scene starts.")]
    public bool spawnOnStart = true;
    [Tooltip("Number of enemies spawned in the first round.")]
    [Min(0)] public int firstRoundCount = 5;
    [Tooltip("Additional enemies added per round after round 1.")]
    [Min(0)] public int enemiesAddedPerRound = 2;
    [Tooltip("Maximum enemies spawned in a single round (0 = uncapped).")]
    [Min(0)] public int maxEnemiesPerRound = 30;
    [Tooltip("Optional per-round overrides (index 0 = round 1). Values > 0 override the formula.")]
    public int[] roundCountOverrides;

    [Header("Round Progression")]
    [Tooltip("Automatically advance to the next round when all enemies in the current round are killed.")]
    public bool autoAdvanceRounds = true;
    [Tooltip("Seconds of breathing room between clearing a round and spawning the next round.")]
    [Min(0f)] public float timeBetweenRounds = 3f;
    [Tooltip("Optional delay before round 1 starts when spawnOnStart is enabled.")]
    [Min(0f)] public float initialRoundDelay = 0f;
    [Tooltip("Total rounds to clear for Victory (0 = endless).")]
    [Min(0)] public int maxRounds = 0;
    [Tooltip("Delay between individual enemy spawns within a round (0 = spawn all at once).")]
    [Min(0f)] public float spawnInterval = 0f;

    [Header("Round Scaling & Rewards")]
    [Tooltip("Additional fraction of max health per round after round 1 (e.g. 0.1 = +10% per round).")]
    [Min(0f)] public float healthScalePerRound = 0.1f;
    [Tooltip("Additional fraction of attack damage per round after round 1 (e.g. 0.05 = +5% per round).")]
    [Min(0f)] public float damageScalePerRound = 0.05f;
    [Tooltip("Health restored to the player upon clearing a round (0 = no heal).")]
    [Min(0f)] public float healPlayerBetweenRounds = 15f;

    [Header("Difficulty")]
    [Tooltip("How difficult enemies are to finish (scales HP, damage, hit-stun resistance, aggression, and defensive push). Multiplies with Settings > Enemy Difficulty.")]
    [Range(0.25f, 4.0f)] public float enemyFinishDifficulty = 1.0f;

    public float EffectiveEnemyDifficulty => Mathf.Clamp(enemyFinishDifficulty * GameSettings.EnemyDifficulty, 0.25f, 4.0f);

    [Header("UI")]
    [Tooltip("Automatically create a runtime RoundUI overlay if none exists in the scene.")]
    public bool showRoundUI = true;

    [Header("Spawn Area")]
    [Tooltip("Minimum horizontal X position for random spawns.")]
    public float minX = -40f;
    [Tooltip("Maximum horizontal X position for random spawns.")]
    public float maxX = 40f;
    [Tooltip("Z plane where enemies and the player operate.")]
    public float spawnZ = 0f;

    [Header("Ground Placement")]
    [Tooltip("Layers counted as solid ground for raycast placement (layers 6 and 7 = 192).")]
    public LayerMask groundMask = 192;
    [Tooltip("Y coordinate to start downward ground raycasts from.")]
    public float raycastStartY = 25f;
    [Tooltip("Maximum downward raycast distance when searching for ground.")]
    public float raycastDistance = 40f;
    [Tooltip("Vertical offset above the hit surface so the enemy collider does not overlap the floor.")]
    public float spawnYOffset = 1.5f;
    [Tooltip("Fallback Y position used if a ground raycast misses.")]
    public float fallbackSpawnY = 4.5f;

    [Header("Safety")]
    [Tooltip("Minimum horizontal distance from the player when picking a random spawn X.")]
    [Min(0f)] public float minDistanceFromPlayer = 6f;
    [Tooltip("Maximum attempts to find a valid spawn position before falling back.")]
    [Min(1)] public int maxPlacementAttempts = 20;

    [Header("Debug (read-only)")]
    public int currentRound;
    public RoundState state = RoundState.Idle;
    public int totalKills;
    public int roundKills;
    public List<Enemy> spawnedEnemies = new List<Enemy>();

    public event Action<int> OnRoundStarted;
    public event Action<int> OnRoundCleared;
    public event Action<int, int> OnEnemyCountChanged;
    public event Action<int> OnAllRoundsCompleted;
    public event Action<int> OnGameOver;

    Transform playerTransform;
    PlayerCombat playerCombat;
    int currentRoundTotalEnemies;
    int remainingToSpawn;
    int pendingRound;
    float nextRoundTimer;
    float spawnIntervalTimer;
    int lastReportedRemaining = -1;

    public RoundState State => state;
    public int CurrentRound => currentRound;
    public int PendingRound => pendingRound;
    public int TotalEnemiesInRound => currentRoundTotalEnemies;
    public int EnemiesRemaining => AliveEnemyCount + remainingToSpawn;
    public int TotalKills => totalKills;
    public int RoundKills => roundKills;
    public float NextRoundCountdown => Mathf.Max(0f, nextRoundTimer);
    public bool IsIntermission => state == RoundState.Intermission;

    /// <summary>Number of currently spawned enemies that are still alive.</summary>
    public int AliveEnemyCount
    {
        get
        {
            int alive = 0;
            for (int i = spawnedEnemies.Count - 1; i >= 0; i--)
            {
                Enemy e = spawnedEnemies[i];
                if (e == null)
                {
                    spawnedEnemies.RemoveAt(i);
                    continue;
                }
                if (!e.IsDead) alive++;
            }
            return alive;
        }
    }

    void Awake()
    {
        if (Instance == null) Instance = this;

        CachePlayer();
        // Platforms operate at z = 0; auto-correct legacy -9f serialized value if present
        if (Mathf.Approximately(spawnZ, -9f))
        {
            spawnZ = 0f;
        }
    }

    void OnEnable()
    {
        Enemy.OnAnyEnemyDied += HandleEnemyDied;
    }

    void OnDisable()
    {
        Enemy.OnAnyEnemyDied -= HandleEnemyDied;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        CachePlayer();

        if (showRoundUI && UnityEngine.Object.FindAnyObjectByType<RoundUI>() == null)
        {
            var uiGo = new GameObject("RoundUI");
            var ui = uiGo.AddComponent<RoundUI>();
            ui.Bind(this);
        }

        if (spawnOnStart && state == RoundState.Idle && !GameMenuUI.ShouldHoldInitialSpawn)
        {
            StartRounds();
        }
    }

    void Update()
    {
        CachePlayer();

        if (playerCombat != null && playerCombat.IsDead)
        {
            if (state != RoundState.GameOver && state != RoundState.Idle)
            {
                state = RoundState.GameOver;
                remainingToSpawn = 0;
                nextRoundTimer = 0f;
                OnGameOver?.Invoke(currentRound);
            }
            return;
        }

        if (state == RoundState.Intermission)
        {
            nextRoundTimer -= Time.deltaTime;
            if (nextRoundTimer <= 0f)
            {
                nextRoundTimer = 0f;
                SpawnRound(Mathf.Max(1, pendingRound));
            }
            return;
        }

        if (state != RoundState.InProgress) return;

        if (remainingToSpawn > 0)
        {
            spawnIntervalTimer -= Time.deltaTime;
            if (spawnIntervalTimer <= 0f)
            {
                SpawnScaledEnemyForCurrentRound();
                remainingToSpawn--;
                spawnIntervalTimer = spawnInterval;
                NotifyEnemyCountIfChanged();
            }
        }

        int remaining = EnemiesRemaining;
        if (remaining != lastReportedRemaining)
        {
            lastReportedRemaining = remaining;
            OnEnemyCountChanged?.Invoke(remaining, currentRoundTotalEnemies);
        }

        if (remaining == 0)
        {
            CompleteCurrentRound();
        }
    }

    void CachePlayer()
    {
        if (playerCombat == null)
        {
            playerCombat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            if (playerCombat != null) playerTransform = playerCombat.transform;
        }
        else if (playerTransform == null)
        {
            playerTransform = playerCombat.transform;
        }
    }

    /// <summary>Starts the rounds loop from round 1.</summary>
    public void StartRounds()
    {
        StartFromRound(1, 0);
    }

    /// <summary>Starts or resumes the rounds loop from a specific 1-based round and kill total.</summary>
    public void StartFromRound(int startRound, int initialTotalKills = 0)
    {
        int targetRound = Mathf.Max(1, startRound);
        totalKills = Mathf.Max(0, initialTotalKills);
        roundKills = 0;
        currentRound = 0;
        remainingToSpawn = 0;

        if (initialRoundDelay > 0f)
        {
            pendingRound = targetRound;
            nextRoundTimer = initialRoundDelay;
            state = RoundState.Intermission;
        }
        else
        {
            SpawnRound(targetRound);
        }
    }

    /// <summary>Destroys all currently spawned enemies and restarts from round 1.</summary>
    public void RestartRounds()
    {
        for (int i = spawnedEnemies.Count - 1; i >= 0; i--)
        {
            if (spawnedEnemies[i] != null)
            {
                Destroy(spawnedEnemies[i].gameObject);
            }
        }
        spawnedEnemies.Clear();
        StartRounds();
    }

    /// <summary>Immediately skips any intermission and begins the next round.</summary>
    public void ForceNextRound()
    {
        int next = state == RoundState.Intermission && pendingRound > 0
            ? pendingRound
            : currentRound + 1;
        SpawnRound(Mathf.Max(1, next));
    }

    /// <summary>Computes how many enemies should be spawned for the given 1-based round.</summary>
    public int GetEnemyCountForRound(int round)
    {
        int r = Mathf.Max(1, round);
        if (roundCountOverrides != null && r - 1 < roundCountOverrides.Length && roundCountOverrides[r - 1] > 0)
        {
            return roundCountOverrides[r - 1];
        }

        int count = firstRoundCount + (r - 1) * enemiesAddedPerRound;
        if (maxEnemiesPerRound > 0)
        {
            count = Mathf.Min(count, maxEnemiesPerRound);
        }
        return Mathf.Max(0, count);
    }

    /// <summary>Spawns the configured number of random enemies for the given 1-based round.</summary>
    public void SpawnRound(int round)
    {
        CleanupInactiveCorpses();

        currentRound = Mathf.Max(1, round);
        pendingRound = 0;
        nextRoundTimer = 0f;
        roundKills = 0;
        remainingToSpawn = 0;

        if (enemyPrefabs == null || enemyPrefabs.Length == 0)
        {
            Debug.LogWarning("[SpawnController] No enemy prefabs assigned.", this);
            state = RoundState.Idle;
            return;
        }

        CachePlayer();
        int count = GetEnemyCountForRound(currentRound);
        currentRoundTotalEnemies = count;
        state = RoundState.InProgress;

        if (count == 0)
        {
            lastReportedRemaining = 0;
            OnRoundStarted?.Invoke(currentRound);
            OnEnemyCountChanged?.Invoke(0, 0);
            CompleteCurrentRound();
            return;
        }

        if (spawnInterval <= 0f)
        {
            for (int i = 0; i < count; i++)
            {
                SpawnScaledEnemyForCurrentRound();
            }
        }
        else
        {
            SpawnScaledEnemyForCurrentRound();
            remainingToSpawn = count - 1;
            spawnIntervalTimer = spawnInterval;
        }

        lastReportedRemaining = EnemiesRemaining;
        OnRoundStarted?.Invoke(currentRound);
        OnEnemyCountChanged?.Invoke(lastReportedRemaining, currentRoundTotalEnemies);
    }

    /// <summary>Spawns a single random enemy prefab at a valid random position.</summary>
    public Enemy SpawnRandomEnemy()
    {
        GameObject prefab = PickRandomPrefab();
        if (prefab == null) return null;

        Vector3 position = PickRandomSpawnPosition();
        GameObject instance = Instantiate(prefab, position, Quaternion.identity);
        Enemy enemy = instance.GetComponent<Enemy>();
        if (enemy != null)
        {
            spawnedEnemies.Add(enemy);
        }
        return enemy;
    }

    /// <summary>Spawns a specific enemy prefab at a raycast-validated arena position with custom scaling and difficulty tuning.</summary>
    public Enemy SpawnSpecificEnemy(
        GameObject prefab,
        float healthMultiplier = 1f,
        float damageMultiplier = 1f,
        Vector3? forcedPosition = null,
        float difficultyOverride = -1f)
    {
        if (prefab == null) return null;
        CachePlayer();

        Vector3 position = forcedPosition.HasValue ? forcedPosition.Value : PickRandomSpawnPosition();
        GameObject instance = Instantiate(prefab, position, Quaternion.identity);
        Enemy enemy = instance.GetComponent<Enemy>();
        if (enemy != null)
        {
            enemy.ApplyRoundScaling(healthMultiplier, damageMultiplier);
            float diff = difficultyOverride > 0f ? difficultyOverride : EffectiveEnemyDifficulty;
            enemy.ApplyDifficultyTuning(diff);
            spawnedEnemies.Add(enemy);
        }
        return enemy;
    }

    /// <summary>Destroys all currently tracked enemies/corpses (used when transitioning between Dead Forest levels).</summary>
    public void ClearAllSpawnedEnemies()
    {
        for (int i = spawnedEnemies.Count - 1; i >= 0; i--)
        {
            if (spawnedEnemies[i] != null)
            {
                Destroy(spawnedEnemies[i].gameObject);
            }
        }
        spawnedEnemies.Clear();
    }

    Enemy SpawnScaledEnemyForCurrentRound()
    {
        Enemy enemy = SpawnRandomEnemy();
        if (enemy == null) return null;

        int roundsPastFirst = Mathf.Max(0, currentRound - 1);
        float hpMult = 1f + roundsPastFirst * healthScalePerRound;
        float dmgMult = 1f + roundsPastFirst * damageScalePerRound;
        enemy.ApplyRoundScaling(hpMult, dmgMult);
        enemy.ApplyDifficultyTuning(EffectiveEnemyDifficulty);
        return enemy;
    }

    void HandleEnemyDied(Enemy deadEnemy)
    {
        if (state != RoundState.InProgress || deadEnemy == null) return;
        if (!spawnedEnemies.Contains(deadEnemy)) return;

        totalKills++;
        roundKills++;
        NotifyEnemyCountIfChanged();

        if (EnemiesRemaining == 0)
        {
            CompleteCurrentRound();
        }
    }

    void NotifyEnemyCountIfChanged()
    {
        int remaining = EnemiesRemaining;
        if (remaining == lastReportedRemaining) return;
        lastReportedRemaining = remaining;
        OnEnemyCountChanged?.Invoke(remaining, currentRoundTotalEnemies);
    }

    void CompleteCurrentRound()
    {
        if (state != RoundState.InProgress) return;

        OnRoundCleared?.Invoke(currentRound);

        if (healPlayerBetweenRounds > 0f && playerCombat != null && !playerCombat.IsDead)
        {
            playerCombat.health = Mathf.Min(playerCombat.maxHealth, playerCombat.health + healPlayerBetweenRounds);
        }

        if (maxRounds > 0 && currentRound >= maxRounds)
        {
            state = RoundState.Victory;
            OnAllRoundsCompleted?.Invoke(currentRound);
            return;
        }

        if (autoAdvanceRounds)
        {
            pendingRound = currentRound + 1;
            nextRoundTimer = timeBetweenRounds;
            state = RoundState.Intermission;
        }
        else
        {
            state = RoundState.Idle;
        }
    }

    /// <summary>Destroys corpses that have already finished their absorb window and deactivated.</summary>
    void CleanupInactiveCorpses()
    {
        for (int i = spawnedEnemies.Count - 1; i >= 0; i--)
        {
            Enemy e = spawnedEnemies[i];
            if (e == null)
            {
                spawnedEnemies.RemoveAt(i);
                continue;
            }

            if (e.IsDead && !e.gameObject.activeSelf)
            {
                Destroy(e.gameObject);
                spawnedEnemies.RemoveAt(i);
            }
        }
    }

    GameObject PickRandomPrefab()
    {
        if (enemyPrefabs == null || enemyPrefabs.Length == 0) return null;
        int startIndex = UnityEngine.Random.Range(0, enemyPrefabs.Length);
        for (int i = 0; i < enemyPrefabs.Length; i++)
        {
            GameObject candidate = enemyPrefabs[(startIndex + i) % enemyPrefabs.Length];
            if (candidate != null) return candidate;
        }
        return null;
    }

    Vector3 PickRandomSpawnPosition()
    {
        float lowX = Mathf.Min(minX, maxX);
        float highX = Mathf.Max(minX, maxX);
        float chosenX = UnityEngine.Random.Range(lowX, highX);
        float chosenY = fallbackSpawnY;
        bool foundAnyGround = false;

        for (int attempt = 0; attempt < maxPlacementAttempts; attempt++)
        {
            float candidateX = UnityEngine.Random.Range(lowX, highX);
            if (!TryFindGroundY(candidateX, out float groundY))
            {
                continue;
            }

            chosenX = candidateX;
            chosenY = groundY;
            foundAnyGround = true;

            if (playerTransform != null && Mathf.Abs(candidateX - playerTransform.position.x) < minDistanceFromPlayer)
            {
                continue;
            }

            return new Vector3(candidateX, groundY, spawnZ);
        }

        if (!foundAnyGround && TryFindGroundY(chosenX, out float fallbackGroundY))
        {
            chosenY = fallbackGroundY;
        }

        return new Vector3(chosenX, chosenY, spawnZ);
    }

    bool TryFindGroundY(float x, out float y)
    {
        if (RaycastGroundAt(x, spawnZ, out y)) return true;
        // Fallback to z = 0 if spawnZ missed (e.g. if platforms are at z = 0 and spawnZ was offset)
        if (!Mathf.Approximately(spawnZ, 0f) && RaycastGroundAt(x, 0f, out y))
        {
            spawnZ = 0f;
            return true;
        }

        y = fallbackSpawnY;
        return false;
    }

    bool RaycastGroundAt(float x, float z, out float y)
    {
        Vector3 origin = new Vector3(x, raycastStartY, z);
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, raycastDistance, groundMask, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            int validCount = 0;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].normal.y >= 0.5f)
                {
                    validCount++;
                }
            }

            if (validCount > 0)
            {
                int pick = UnityEngine.Random.Range(0, validCount);
                for (int i = 0; i < hits.Length; i++)
                {
                    if (hits[i].normal.y < 0.5f) continue;
                    if (pick == 0)
                    {
                        y = hits[i].point.y + spawnYOffset;
                        return true;
                    }
                    pick--;
                }
            }
        }

        y = fallbackSpawnY;
        return false;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.75f);
        float lowX = Mathf.Min(minX, maxX);
        float highX = Mathf.Max(minX, maxX);
        Vector3 left = new Vector3(lowX, raycastStartY, spawnZ);
        Vector3 right = new Vector3(highX, raycastStartY, spawnZ);
        Gizmos.DrawLine(left, right);
        Gizmos.DrawLine(left, left + Vector3.down * raycastDistance);
        Gizmos.DrawLine(right, right + Vector3.down * raycastDistance);
    }
}
