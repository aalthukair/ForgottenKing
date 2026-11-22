using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Spawns enemies at random valid positions in the level.
/// Exposes round-scaling parameters and <see cref="SpawnRound"/> so future round logic
/// can drive wave progression; on scene start it spawns round 1 when enabled.
/// </summary>
public class SpawnController : MonoBehaviour
{
    [Header("Prefabs")]
    [Tooltip("Enemy prefabs to choose from randomly when spawning.")]
    public GameObject[] enemyPrefabs;

    [Header("Round Counts")]
    [Tooltip("Automatically spawn round 1 when the scene starts.")]
    public bool spawnOnStart = true;
    [Tooltip("Number of enemies spawned in the first round.")]
    [Min(0)] public int firstRoundCount = 5;
    [Tooltip("Additional enemies added per round after round 1.")]
    [Min(0)] public int enemiesAddedPerRound = 2;
    [Tooltip("Maximum enemies spawned in a single round (0 = uncapped).")]
    [Min(0)] public int maxEnemiesPerRound = 30;
    [Tooltip("Optional per-round overrides (index 0 = round 1). Values > 0 override the formula.")]
    public int[] roundCountOverrides;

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
    public List<Enemy> spawnedEnemies = new List<Enemy>();

    Transform playerTransform;

    /// <summary>Number of spawned enemies that are still alive.</summary>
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
        CachePlayer();
        // Platforms operate at z = 0; auto-correct legacy -9f serialized value if present
        if (Mathf.Approximately(spawnZ, -9f))
        {
            spawnZ = 0f;
        }
    }

    void Start()
    {
        CachePlayer();
        if (spawnOnStart)
        {
            SpawnRound(1);
        }
    }

    void CachePlayer()
    {
        if (playerTransform != null) return;
        PlayerCombat player = Object.FindFirstObjectByType<PlayerCombat>();
        if (player != null) playerTransform = player.transform;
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
        currentRound = Mathf.Max(1, round);
        if (enemyPrefabs == null || enemyPrefabs.Length == 0)
        {
            Debug.LogWarning("[SpawnController] No enemy prefabs assigned.", this);
            return;
        }

        CachePlayer();
        int count = GetEnemyCountForRound(currentRound);
        for (int i = 0; i < count; i++)
        {
            SpawnRandomEnemy();
        }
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

    GameObject PickRandomPrefab()
    {
        if (enemyPrefabs == null || enemyPrefabs.Length == 0) return null;
        int startIndex = Random.Range(0, enemyPrefabs.Length);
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
        float chosenX = Random.Range(lowX, highX);
        float chosenY = fallbackSpawnY;
        bool foundAnyGround = false;

        for (int attempt = 0; attempt < maxPlacementAttempts; attempt++)
        {
            float candidateX = Random.Range(lowX, highX);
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
                int pick = Random.Range(0, validCount);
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
