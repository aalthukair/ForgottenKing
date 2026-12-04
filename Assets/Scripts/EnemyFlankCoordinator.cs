using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Coordinates active <see cref="EnemyAI"/> instances:
/// 1. Divides the player into 4 directional targets (Left, Right, Top, Down) via <see cref="PlayerTargetPoints"/>.
/// 2. Manages a Priority Target Queue for each enemy:
///    - Priority 0: Platform entry (<see cref="PlatformEntries"/>) — ALWAYS targeted first if the enemy is on a different
///      platform than the player. Enemies prioritize the shortest total path to the player, while ensuring no more than
///      one enemy takes paths whose similarity is &gt;= <see cref="samePathThresholdPercent"/> (closest enemies claim first;
///      subsequent enemies take the next-shortest distinct route).
///    - Priority 1: Player directional target (<see cref="PlayerTargetPoints"/>) — assigned closest-first to the nearest
///      least-occupied directional slot according to each enemy's <see cref="EnemyTargetAxis"/>.
/// 3. Immediately redistributes targets whenever an enemy is killed or completes a platform entry.
/// 4. Enforces the X% path-similarity threshold across both platform routes and A* navigation paths.
/// </summary>
public class EnemyFlankCoordinator : MonoBehaviour
{
    struct SlotAssignment
    {
        public PlayerTargetSlot targetSlot;
        public Transform targetTransform;
        public int side;       // -1 = left of player, +1 = right of player
        public int slotIndex;  // 0 = vanguard melee slot, 1+ = outer surround slots
        public float targetX;
    }

    static EnemyFlankCoordinator instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        instance = null;
    }

    public static EnemyFlankCoordinator Instance
    {
        get
        {
            if (instance == null && Application.isPlaying)
            {
                var existing = Object.FindAnyObjectByType<EnemyFlankCoordinator>();
                if (existing != null)
                {
                    instance = existing;
                }
                else
                {
                    var go = new GameObject("EnemyFlankCoordinator");
                    instance = go.AddComponent<EnemyFlankCoordinator>();
                }
            }
            return instance;
        }
    }

    [Header("Timing")]
    [Tooltip("Seconds between full slot-spacing re-evaluations.")]
    public float rebalanceInterval = 0.25f;

    [Header("Path Diversity")]
    [Tooltip("If two enemies' paths overlap by at least this percentage, it is considered the same path and only one enemy may take it.")]
    [Range(0f, 100f)]
    public float samePathThresholdPercent = 90f;
    [Tooltip("Maximum number of shortest candidate paths evaluated per enemy when searching for a distinct route.")]
    [Range(2, 20)]
    public int maxCandidatePathsPerEnemy = 8;
    [Tooltip("Minimum path length improvement (world units) required before an enemy switches away from its current valid, non-conflicting path.")]
    [Min(0f)]
    public float pathSwitchHysteresis = 1.5f;
    [Tooltip("When enabled, platforms with horizontal width >= Long Platform Size Threshold are treated as long platforms. Uncheck to disable the long platform size threshold.")]
    public bool useLongPlatformSizeThreshold = true;
    [Tooltip("Platforms with horizontal width >= this value are treated as long platforms. When the player is on a long platform, detouring enemies only visit other platforms that have a path leading to the long platform.")]
    [Range(1f, 50f)]
    public float longPlatformSizeThreshold = 12f;

    [Header("Wall Awareness")]
    [Tooltip("Minimum horizontal clearance from the player required to assign an enemy to that side.")]
    public float minFlankClearance = 2.0f;
    [Tooltip("Height above the player's pivot used for horizontal wall raycasts.")]
    public float wallCheckHeightOffset = 0.9f;
    [Tooltip("Layers counted as solid level geometry (matches EnemyAI.groundMask).")]
    public LayerMask groundMask = 192;

    readonly List<EnemyAI> registered = new List<EnemyAI>();
    readonly Dictionary<EnemyAI, SlotAssignment> assignments = new Dictionary<EnemyAI, SlotAssignment>();
    readonly Dictionary<EnemyAI, PlayerTargetSlot> assignedTargetSlots = new Dictionary<EnemyAI, PlayerTargetSlot>();
    readonly Dictionary<EnemyAI, PlatformEntries> assignedEnemyPlatforms = new Dictionary<EnemyAI, PlatformEntries>();
    readonly Dictionary<EnemyAI, int> assignedPlatformEntryIndices = new Dictionary<EnemyAI, int>();
    readonly Dictionary<EnemyAI, Transform> assignedPlatformEntries = new Dictionary<EnemyAI, Transform>();
    struct ForbiddenReentry
    {
        public PlatformEntries platform;
        public int entryIndex;
    }

    readonly Dictionary<EnemyAI, PlatformEntries> assignedDetourPlatforms = new Dictionary<EnemyAI, PlatformEntries>();
    readonly Dictionary<EnemyAI, HashSet<PlatformEntries>> visitedDetourPlatforms = new Dictionary<EnemyAI, HashSet<PlatformEntries>>();
    readonly Dictionary<EnemyAI, ForbiddenReentry> forbiddenReentryEntries = new Dictionary<EnemyAI, ForbiddenReentry>();
    readonly List<PlatformEntries.EntryWaypointStep> tempExitPathSteps = new List<PlatformEntries.EntryWaypointStep>();
    readonly Dictionary<EnemyAI, List<PlatformEntries.EntryWaypointStep>> claimedPlatformPaths = new Dictionary<EnemyAI, List<PlatformEntries.EntryWaypointStep>>();
    readonly Dictionary<EnemyAI, List<GraphNode>> activeEnemyPaths = new Dictionary<EnemyAI, List<GraphNode>>();

    readonly List<EnemyAI> leftList = new List<EnemyAI>();
    readonly List<EnemyAI> rightList = new List<EnemyAI>();
    readonly List<EnemyAI> tempLiving = new List<EnemyAI>();
    readonly List<EnemyAI> tempHorizontal = new List<EnemyAI>();
    readonly List<EnemyAI> tempVertical = new List<EnemyAI>();
    readonly List<EnemyAI> tempAllAxis = new List<EnemyAI>();
    readonly Dictionary<PlatformEntries, List<EnemyAI>> platformGroups = new Dictionary<PlatformEntries, List<EnemyAI>>();
    readonly HashSet<GraphNode> sharedNodeBuffer = new HashSet<GraphNode>();

    Transform cachedPlayer;
    BoxCollider cachedPlayerBox;
    PlayerTargetPoints cachedTargetPoints;
    Collider cachedPlayerGroundCollider;
    PlatformEntries cachedPlayerPlatformEntries;
    float rebalanceTimer;
    bool dirty = true;
    bool targetsNeedRedistribution = true;
    int lastLivingCount = -1;

    static readonly PlayerTargetSlot[] HorizontalSlots = { PlayerTargetSlot.Left, PlayerTargetSlot.Right };
    static readonly PlayerTargetSlot[] VerticalSlots = { PlayerTargetSlot.Top, PlayerTargetSlot.Down };
    static readonly PlayerTargetSlot[] AllSlots = { PlayerTargetSlot.Left, PlayerTargetSlot.Right, PlayerTargetSlot.Top, PlayerTargetSlot.Down };

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(this);
            return;
        }
        instance = this;
        EnsureArenaPlatforms();
    }

    void EnsureArenaPlatforms()
    {
        var arenaPlatformsRoot = GameObject.Find("ArenaPlatforms");
        if (arenaPlatformsRoot != null)
        {
            foreach (Transform child in arenaPlatformsRoot.transform)
            {
                if (child.name.ToLower().Contains("bottom") || child.name.ToLower().Contains("floor"))
                    continue;

                var c = child.GetComponent<Collider>();
                if (c != null && child.GetComponent<OneWayPlatform>() == null)
                {
                    child.gameObject.AddComponent<OneWayPlatform>();
                }
            }
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public void Register(EnemyAI ai)
    {
        if (ai == null || registered.Contains(ai)) return;
        registered.Add(ai);
        targetsNeedRedistribution = true;
        dirty = true;
    }

    public void Unregister(EnemyAI ai)
    {
        if (ai == null) return;
        activeEnemyPaths.Remove(ai);
        claimedPlatformPaths.Remove(ai);
        assignedTargetSlots.Remove(ai);
        assignedEnemyPlatforms.Remove(ai);
        assignedPlatformEntryIndices.Remove(ai);
        assignedPlatformEntries.Remove(ai);
        assignedDetourPlatforms.Remove(ai);
        visitedDetourPlatforms.Remove(ai);
        forbiddenReentryEntries.Remove(ai);
        if (registered.Remove(ai))
        {
            assignments.Remove(ai);
            targetsNeedRedistribution = true;
            dirty = true;
        }
    }

    /// <summary>
    /// Called immediately when an enemy dies so remaining living enemies have their
    /// directional player targets and shortest distinct platform paths reassigned right away.
    /// </summary>
    public void OnEnemyKilled(Enemy killedEnemy)
    {
        if (killedEnemy != null)
        {
            var ai = killedEnemy.GetComponent<EnemyAI>();
            if (ai != null)
            {
                activeEnemyPaths.Remove(ai);
                claimedPlatformPaths.Remove(ai);
                assignedTargetSlots.Remove(ai);
                assignedEnemyPlatforms.Remove(ai);
                assignedPlatformEntryIndices.Remove(ai);
                assignedPlatformEntries.Remove(ai);
                assignedDetourPlatforms.Remove(ai);
                visitedDetourPlatforms.Remove(ai);
                forbiddenReentryEntries.Remove(ai);
                assignments.Remove(ai);
            }
        }

        targetsNeedRedistribution = true;
        dirty = true;
        RedistributeTargets();
        Rebalance();
    }

    /// <summary>
    /// Called by an <see cref="EnemyAI"/> when its current platform changes or it reaches/dequeues
    /// a platform entry, so platform entry assignments can be refreshed.
    /// </summary>
    public void NotifyEnemyPlatformStateChanged(EnemyAI ai)
    {
        if (ai == null) return;
        RefreshPlatformEntryAssignments(false);
    }

    public void MarkDirty()
    {
        dirty = true;
    }

    void FixedUpdate()
    {
        UpdatePlayerGroundCollider();

        int currentLiving = CountLivingEnemies();
        if (currentLiving != lastLivingCount)
        {
            targetsNeedRedistribution = true;
            dirty = true;
        }

        rebalanceTimer -= Time.fixedDeltaTime;
        bool periodicTick = dirty || rebalanceTimer <= 0f;

        if (targetsNeedRedistribution)
        {
            RedistributeTargets();
        }
        else
        {
            // Continuously evaluate platform changes, conflicts, and (on periodic ticks) shorter routes
            RefreshPlatformEntryAssignmentsInternal(false, periodicTick);
        }

        if (periodicTick)
        {
            rebalanceTimer = rebalanceInterval;
            dirty = false;
            Rebalance();
        }
    }

    /// <summary>
    /// Ensures a newly spawned or unassigned enemy immediately receives both its Player directional target
    /// and (if on a different platform) its assigned PlatformEntries target.
    /// </summary>
    public void EnsureEnemyHasTarget(EnemyAI ai)
    {
        if (ai == null || !ai.IsActiveForCoordination) return;
        if (!registered.Contains(ai)) registered.Add(ai);
        UpdatePlayerGroundCollider();
        if (!assignedTargetSlots.ContainsKey(ai))
        {
            RedistributeTargets();
        }
        else
        {
            RefreshPlatformEntryAssignments(false);
        }
    }

    void UpdatePlayerGroundCollider()
    {
        if (!EnsurePlayerReferences()) return;

        Collider detectedCol = null;
        if (cachedPlayerBox != null)
        {
            Bounds b = cachedPlayerBox.bounds;
            Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.85f), 0.04f, Mathf.Max(0.05f, b.extents.z * 0.85f));
            Vector3 castFrom = new Vector3(b.center.x, b.min.y + 0.15f, b.center.z);
            float castDist = cachedPlayerGroundCollider == null ? 6.0f : 0.65f;

            if (Physics.BoxCast(castFrom, halfExtents, Vector3.down, out RaycastHit hit, Quaternion.identity, castDist, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y >= 0.5f)
                {
                    detectedCol = hit.collider;
                }
            }
        }
        else
        {
            Vector3 origin = cachedPlayer.position + Vector3.up * 0.25f;
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 8.0f, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y >= 0.5f)
                {
                    detectedCol = hit.collider;
                }
            }
        }

        if (detectedCol != null)
        {
            PlatformEntries newPe = PlatformEntries.FromCollider(detectedCol);
            if (detectedCol != cachedPlayerGroundCollider || newPe != cachedPlayerPlatformEntries)
            {
                cachedPlayerGroundCollider = detectedCol;
                cachedPlayerPlatformEntries = newPe;
                // Player changed platforms: cancel any active/visited detour platforms and reassign for the player's current platform
                ClearAllDetours();
                RefreshPlatformEntryAssignments(true);
            }
        }
    }

    void ClearAllDetours()
    {
        assignedDetourPlatforms.Clear();
        visitedDetourPlatforms.Clear();
        forbiddenReentryEntries.Clear();
        for (int i = 0; i < registered.Count; i++)
        {
            EnemyAI ai = registered[i];
            if (ai != null && ai.IsFollowingDetourPlatform)
            {
                ai.ClearDetourPlatform();
            }
        }
    }

    /// <summary>
    /// Returns true if <see cref="useLongPlatformSizeThreshold"/> is enabled and the player's current platform
    /// has horizontal width >= <see cref="longPlatformSizeThreshold"/>.
    /// </summary>
    public bool IsPlayerOnLongPlatform(out PlatformEntries playerPlatform, out float platformWidth)
    {
        playerPlatform = cachedPlayerPlatformEntries != null
            ? cachedPlayerPlatformEntries
            : PlatformEntries.FromCollider(cachedPlayerGroundCollider);

        if (playerPlatform != null)
        {
            platformWidth = playerPlatform.PlatformWidth;
        }
        else if (cachedPlayerGroundCollider != null)
        {
            platformWidth = cachedPlayerGroundCollider.bounds.size.x;
        }
        else
        {
            platformWidth = 0f;
        }

        return useLongPlatformSizeThreshold && platformWidth >= longPlatformSizeThreshold;
    }

    public Collider PlayerGroundCollider => cachedPlayerGroundCollider;
    public PlatformEntries PlayerCurrentPlatformEntries => cachedPlayerPlatformEntries;
    public float PlayerFeetY => cachedPlayerBox != null ? cachedPlayerBox.bounds.min.y : (cachedPlayer != null ? cachedPlayer.position.y : 0f);

    /// <summary>
    /// Returns true if the enemy is currently on a different platform / elevation than the player.
    /// </summary>
    public bool IsEnemyOnDifferentPlatform(EnemyAI ai)
    {
        if (ai == null || cachedPlayer == null) return false;

        Collider enemyCol = ai.CurrentGroundCollider != null ? ai.CurrentGroundCollider : ai.LastGroundCollider;
        Collider playerCol = cachedPlayerGroundCollider;

        if (enemyCol != null && playerCol != null)
        {
            return enemyCol != playerCol;
        }

        // Fallback if either character has not yet landed on a ground collider: compare world feet Y
        float dy = Mathf.Abs(ai.FeetY - PlayerFeetY);
        return dy > 1.35f;
    }

    int CountLivingEnemies()
    {
        int count = 0;
        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null)
            {
                registered.RemoveAt(i);
                continue;
            }
            if (ai.IsActiveForCoordination) count++;
        }
        return count;
    }

    bool EnsurePlayerReferences()
    {
        if (cachedPlayer == null)
        {
            var pc = Object.FindFirstObjectByType<PlayerCombat>();
            if (pc != null) cachedPlayer = pc.transform;
            else
            {
                var pObj = GameObject.FindWithTag("Player");
                if (pObj == null) pObj = GameObject.Find("Player");
                if (pObj != null) cachedPlayer = pObj.transform;
            }
        }
        if (cachedPlayer != null && cachedPlayerBox == null)
        {
            cachedPlayerBox = cachedPlayer.GetComponent<BoxCollider>();
        }
        if (cachedPlayer != null && cachedTargetPoints == null)
        {
            cachedTargetPoints = PlayerTargetPoints.GetOrCreate(cachedPlayer);
        }
        return cachedPlayer != null && cachedTargetPoints != null;
    }

    /// <summary>
    /// Assigns:
    /// 1. Each living enemy's Player directional target (Priority 1) closest-first across least-occupied slots.
    /// 2. Each enemy's PlatformEntries path (Priority 0) using shortest-first diverse claiming.
    /// </summary>
    public void RedistributeTargets()
    {
        targetsNeedRedistribution = false;
        if (!EnsurePlayerReferences()) return;

        cachedTargetPoints.UpdateTargetPositions();
        UpdatePlayerGroundCollider();

        tempLiving.Clear();
        tempHorizontal.Clear();
        tempVertical.Clear();
        tempAllAxis.Clear();

        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null)
            {
                registered.RemoveAt(i);
                continue;
            }
            if (!ai.IsActiveForCoordination)
            {
                activeEnemyPaths.Remove(ai);
                claimedPlatformPaths.Remove(ai);
                assignedTargetSlots.Remove(ai);
                assignedEnemyPlatforms.Remove(ai);
                assignedPlatformEntryIndices.Remove(ai);
                assignedPlatformEntries.Remove(ai);
                assignedDetourPlatforms.Remove(ai);
                visitedDetourPlatforms.Remove(ai);
                forbiddenReentryEntries.Remove(ai);
                continue;
            }

            tempLiving.Add(ai);
            switch (ai.targetAxis)
            {
                case EnemyTargetAxis.Horizontal:
                    tempHorizontal.Add(ai);
                    break;
                case EnemyTargetAxis.Vertical:
                    tempVertical.Add(ai);
                    break;
                default:
                    tempAllAxis.Add(ai);
                    break;
            }
        }

        lastLivingCount = tempLiving.Count;
        assignedTargetSlots.Clear();

        if (tempLiving.Count == 0) return;

        // Track global slot counts across all enemies so distribution across Left, Right, Top, Down remains balanced.
        int[] slotCounts = new int[4];

        // 1. Assign constrained axis groups closest-first to their nearest least-occupied slots
        AssignGroupClosestFirst(tempHorizontal, HorizontalSlots, slotCounts);
        AssignGroupClosestFirst(tempVertical, VerticalSlots, slotCounts);

        // 2. Assign unconstrained (All-axis) enemies closest-first across all 4 slots
        AssignGroupClosestFirst(tempAllAxis, AllSlots, slotCounts);

        // 3. Recompute shortest diverse PlatformEntries routes for Priority 0
        RefreshPlatformEntryAssignments(true);
    }

    void AssignGroupClosestFirst(List<EnemyAI> group, PlayerTargetSlot[] allowedSlots, int[] slotCounts)
    {
        if (group.Count == 0 || allowedSlots == null || allowedSlots.Length == 0) return;

        group.Sort((a, b) =>
        {
            float minDistA = GetMinDistanceToAllowedSlots(a, allowedSlots);
            float minDistB = GetMinDistanceToAllowedSlots(b, allowedSlots);
            int cmp = minDistA.CompareTo(minDistB);
            return cmp != 0 ? cmp : registered.IndexOf(a).CompareTo(registered.IndexOf(b));
        });

        for (int i = 0; i < group.Count; i++)
        {
            EnemyAI ai = group[i];

            int minCount = int.MaxValue;
            for (int s = 0; s < allowedSlots.Length; s++)
            {
                int c = slotCounts[(int)allowedSlots[s]];
                if (c < minCount) minCount = c;
            }

            PlayerTargetSlot bestSlot = allowedSlots[0];
            float bestDistSq = float.MaxValue;
            for (int s = 0; s < allowedSlots.Length; s++)
            {
                PlayerTargetSlot candidate = allowedSlots[s];
                if (slotCounts[(int)candidate] != minCount) continue;

                Transform tf = cachedTargetPoints.GetTargetTransform(candidate);
                float distSq = tf != null
                    ? (ai.transform.position - tf.position).sqrMagnitude
                    : float.MaxValue;

                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestSlot = candidate;
                }
            }

            slotCounts[(int)bestSlot]++;
            assignedTargetSlots[ai] = bestSlot;

            Transform targetTransform = cachedTargetPoints.GetTargetTransform(bestSlot);
            ai.SetAssignedPlayerTarget(bestSlot, targetTransform);
        }
    }

    float GetMinDistanceToAllowedSlots(EnemyAI ai, PlayerTargetSlot[] allowedSlots)
    {
        if (ai == null || cachedTargetPoints == null || allowedSlots == null || allowedSlots.Length == 0)
            return float.MaxValue;

        float minDistSq = float.MaxValue;
        for (int i = 0; i < allowedSlots.Length; i++)
        {
            Transform tf = cachedTargetPoints.GetTargetTransform(allowedSlots[i]);
            if (tf == null) continue;
            float dSq = (ai.transform.position - tf.position).sqrMagnitude;
            if (dSq < minDistSq) minDistSq = dSq;
        }
        return minDistSq;
    }

    static bool IsSimilarityConflict(float similarityPercent, float thresholdPercent)
    {
        float clamped = Mathf.Clamp(thresholdPercent, 0f, 100f);
        return clamped <= 0f ? similarityPercent > 0f : similarityPercent >= clamped;
    }

    /// <summary>
    /// Evaluates which <see cref="PlatformEntries"/> (if any) each living enemy should queue as Priority 0,
    /// prioritizing the shortest path to the player while ensuring no two enemies claim paths whose
    /// similarity is &gt;= <see cref="samePathThresholdPercent"/>.
    /// </summary>
    public void RefreshPlatformEntryAssignments(bool forceReshuffleAll)
    {
        RefreshPlatformEntryAssignmentsInternal(forceReshuffleAll, forceReshuffleAll);
    }

    struct EnemyCandidateGroupItem
    {
        public int enemyIdx;
        public EnemyAI ai;
        public Vector3 goalPos;
        public int assignedValidEntryIdx;
        public float assignedShortestCost;
        public int registeredOrder;
    }

    void RefreshPlatformEntryAssignmentsInternal(bool forceReassignAll, bool periodicReevaluate)
    {
        if (!EnsurePlayerReferences()) return;

        PlatformEntries.EnsureRegistryPopulated(false);
        if (PlatformEntries.ActivePlatformEntries.Count == 0)
        {
            foreach (var ai in registered)
            {
                if (ai != null && ai.IsActiveForCoordination)
                {
                    ai.SetAssignedPlatformEntry(null, -1);
                }
            }
            assignedEnemyPlatforms.Clear();
            assignedPlatformEntryIndices.Clear();
            assignedPlatformEntries.Clear();
            claimedPlatformPaths.Clear();
            return;
        }

        bool anyPlatformGroupChanged = forceReassignAll;
        platformGroups.Clear();

        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null || !ai.IsActiveForCoordination) continue;

            // Preserve active detour platform assignment until the enemy reaches/completes it
            if (!forceReassignAll &&
                ai.IsFollowingDetourPlatform &&
                assignedDetourPlatforms.TryGetValue(ai, out PlatformEntries activeDetour) &&
                activeDetour != null &&
                ai.CurrentAssignedPlatform == activeDetour)
            {
                continue;
            }

            PlatformEntries desiredPlatform = SelectDesiredPlatformForEnemy(ai);
            assignedEnemyPlatforms.TryGetValue(ai, out PlatformEntries prevPlatform);
            bool enemyMissingEntry = desiredPlatform != null && (ai.assignedPlatformEntryTarget == null || ai.CurrentAssignedPlatform != desiredPlatform);

            if (desiredPlatform != prevPlatform || enemyMissingEntry)
            {
                if (desiredPlatform == null)
                {
                    // Enemy reached the targeted platform: clear only its own assignment without disturbing other enemies' paths
                    assignedEnemyPlatforms.Remove(ai);
                    assignedPlatformEntryIndices.Remove(ai);
                    assignedPlatformEntries.Remove(ai);
                    claimedPlatformPaths.Remove(ai);
                    forbiddenReentryEntries.Remove(ai);
                    ai.SetAssignedPlatformEntry(null, -1);
                }
                else
                {
                    anyPlatformGroupChanged = true;
                    assignedEnemyPlatforms[ai] = desiredPlatform;
                    if (desiredPlatform != prevPlatform)
                    {
                        assignedPlatformEntryIndices.Remove(ai);
                        claimedPlatformPaths.Remove(ai);
                    }
                }
            }

            if (desiredPlatform != null)
            {
                if (!platformGroups.TryGetValue(desiredPlatform, out List<EnemyAI> list))
                {
                    list = new List<EnemyAI>();
                    platformGroups[desiredPlatform] = list;
                }
                list.Add(ai);
            }
        }

        bool anyClaimedConflict = !anyPlatformGroupChanged && !periodicReevaluate && HasAnyClaimedPathConflict();
        if (!anyPlatformGroupChanged && !periodicReevaluate && !anyClaimedConflict)
            return;

        int maxCandidates = Mathf.Max(2, maxCandidatePathsPerEnemy);
        var activeDetourRemainingPaths = new List<List<PlatformEntries.EntryWaypointStep>>();
        foreach (var kvp in assignedDetourPlatforms)
        {
            EnemyAI detourEnemy = kvp.Key;
            if (detourEnemy == null || !detourEnemy.IsActiveForCoordination || !detourEnemy.IsFollowingDetourPlatform)
                continue;
            var rem = ExtractRemainingSteps(detourEnemy);
            if (rem != null && rem.Count > 0)
                activeDetourRemainingPaths.Add(rem);
        }

        foreach (var kvp in platformGroups)
        {
            PlatformEntries platform = kvp.Key;
            List<EnemyAI> enemiesForPlatform = kvp.Value;
            if (platform == null || platform.entries == null || platform.entries.Count == 0 || enemiesForPlatform.Count == 0)
                continue;

            var validEntries = new List<int>(platform.entries.Count);
            for (int e = 0; e < platform.entries.Count; e++)
            {
                if (platform.entries[e] != null)
                    validEntries.Add(e);
            }
            if (validEntries.Count == 0) continue;

            int enemyCount = enemiesForPlatform.Count;
            int validEntryCount = validEntries.Count;
            var perEntryCandidates = new List<PlatformEntries.CandidatePlatformPath>[enemyCount, validEntryCount];
            var bestEntryCost = new float[enemyCount, validEntryCount];
            var enemyGoalPositions = new Vector3[enemyCount];
            var enemyRegisteredOrders = new int[enemyCount];

            // Phase 1a: Compute K-shortest candidate paths from each enemy to each main entry on the platform
            for (int i = 0; i < enemyCount; i++)
            {
                EnemyAI ai = enemiesForPlatform[i];
                claimedPlatformPaths.Remove(ai);

                Vector3 goalPos = ai.assignedTargetTransform != null ? ai.assignedTargetTransform.position : cachedPlayer.position;
                enemyGoalPositions[i] = goalPos;
                enemyRegisteredOrders[i] = registered.IndexOf(ai);

                Collider enemyCol = ai.CurrentGroundCollider != null ? ai.CurrentGroundCollider : ai.LastGroundCollider;
                PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);
                int forbiddenEntry = GetForbiddenEntryIndex(ai, platform, validEntryCount);

                for (int eIdx = 0; eIdx < validEntryCount; eIdx++)
                {
                    int entryIndex = validEntries[eIdx];
                    if (entryIndex == forbiddenEntry)
                    {
                        perEntryCandidates[i, eIdx] = null;
                        bestEntryCost[i, eIdx] = float.MaxValue;
                        continue;
                    }

                    var candidates = new List<PlatformEntries.CandidatePlatformPath>(maxCandidates);
                    platform.FindKShortestPathsToPlatform(
                        ai.transform.position,
                        enemyCurrentPlatform,
                        goalPos,
                        maxCandidates,
                        candidates,
                        null,
                        entryIndex);

                    perEntryCandidates[i, eIdx] = candidates;
                    bestEntryCost[i, eIdx] = candidates.Count > 0 ? candidates[0].totalCost : float.MaxValue;
                }
            }

            // Phase 1b: Evenly distribute main entries first, pairing closest enemy to closest available entry
            var entryAssignedCounts = new int[validEntryCount];
            var enemyAssignedValidIdx = new int[enemyCount];
            for (int i = 0; i < enemyCount; i++) enemyAssignedValidIdx[i] = -1;

            int unassignedRemaining = enemyCount;

            // Preserve existing valid main-entry assignments when not force-reassigning so one enemy
            // reaching the targeted platform never causes other enemies to switch away from their current path.
            if (!forceReassignAll)
            {
                for (int i = 0; i < enemyCount; i++)
                {
                    EnemyAI ai = enemiesForPlatform[i];
                    int forbiddenEntry = GetForbiddenEntryIndex(ai, platform, validEntryCount);
                    if (ai.CurrentAssignedPlatform == platform &&
                        ai.ActiveEntryPath != null &&
                        ai.ActiveEntryStepIndex < ai.ActiveEntryPath.Count &&
                        ai.CurrentAssignedEntryIndex >= 0 &&
                        ai.CurrentAssignedEntryIndex != forbiddenEntry)
                    {
                        int existingValidIdx = validEntries.IndexOf(ai.CurrentAssignedEntryIndex);
                        if (existingValidIdx >= 0)
                        {
                            enemyAssignedValidIdx[i] = existingValidIdx;
                            entryAssignedCounts[existingValidIdx]++;
                            unassignedRemaining--;
                        }
                    }
                }
            }

            while (unassignedRemaining > 0)
            {
                int minReachableCount = int.MaxValue;
                for (int eIdx = 0; eIdx < validEntryCount; eIdx++)
                {
                    bool hasReachableEnemy = false;
                    for (int i = 0; i < enemyCount; i++)
                    {
                        if (enemyAssignedValidIdx[i] < 0 && bestEntryCost[i, eIdx] < float.MaxValue)
                        {
                            hasReachableEnemy = true;
                            break;
                        }
                    }
                    if (hasReachableEnemy && entryAssignedCounts[eIdx] < minReachableCount)
                    {
                        minReachableCount = entryAssignedCounts[eIdx];
                    }
                }

                bool useDirectFallback = minReachableCount == int.MaxValue;
                int targetCount = minReachableCount;
                if (useDirectFallback)
                {
                    targetCount = int.MaxValue;
                    for (int eIdx = 0; eIdx < validEntryCount; eIdx++)
                    {
                        bool hasAllowedEnemy = false;
                        for (int i = 0; i < enemyCount; i++)
                        {
                            if (enemyAssignedValidIdx[i] >= 0) continue;
                            int forbidden = GetForbiddenEntryIndex(enemiesForPlatform[i], platform, validEntryCount);
                            if (validEntries[eIdx] != forbidden)
                            {
                                hasAllowedEnemy = true;
                                break;
                            }
                        }
                        if (hasAllowedEnemy && entryAssignedCounts[eIdx] < targetCount)
                            targetCount = entryAssignedCounts[eIdx];
                    }
                }

                int bestEnemy = -1;
                int bestEntry = -1;
                float bestPairCost = float.MaxValue;

                for (int i = 0; i < enemyCount; i++)
                {
                    if (enemyAssignedValidIdx[i] >= 0) continue;
                    EnemyAI ai = enemiesForPlatform[i];
                    int forbidden = GetForbiddenEntryIndex(ai, platform, validEntryCount);

                    for (int eIdx = 0; eIdx < validEntryCount; eIdx++)
                    {
                        if (entryAssignedCounts[eIdx] != targetCount) continue;
                        if (validEntries[eIdx] == forbidden) continue;

                        float pairCost = useDirectFallback
                            ? Vector2.Distance(ai.transform.position, platform.entries[validEntries[eIdx]].position)
                            : bestEntryCost[i, eIdx];
                        if (pairCost >= float.MaxValue) continue;

                        bool isBetter = pairCost < bestPairCost - 0.001f ||
                            (Mathf.Abs(pairCost - bestPairCost) <= 0.001f &&
                             (bestEnemy < 0 ||
                              enemyRegisteredOrders[i] < enemyRegisteredOrders[bestEnemy] ||
                              (enemyRegisteredOrders[i] == enemyRegisteredOrders[bestEnemy] && eIdx < bestEntry)));

                        if (isBetter)
                        {
                            bestPairCost = pairCost;
                            bestEnemy = i;
                            bestEntry = eIdx;
                        }
                    }
                }

                if (bestEnemy < 0 || bestEntry < 0) break;

                enemyAssignedValidIdx[bestEnemy] = bestEntry;
                entryAssignedCounts[bestEntry]++;
                unassignedRemaining--;
            }

            // Phase 2: Sort enemies by shortest path cost to their assigned entry and claim distinct (< X% similar) routes
            var enemyItems = new List<EnemyCandidateGroupItem>(enemyCount);
            for (int i = 0; i < enemyCount; i++)
            {
                int assignedValid = enemyAssignedValidIdx[i];
                if (assignedValid < 0)
                {
                    int forbidden = GetForbiddenEntryIndex(enemiesForPlatform[i], platform, validEntryCount);
                    assignedValid = 0;
                    for (int eIdx = 0; eIdx < validEntryCount; eIdx++)
                    {
                        if (validEntries[eIdx] != forbidden)
                        {
                            assignedValid = eIdx;
                            break;
                        }
                    }
                }
                enemyItems.Add(new EnemyCandidateGroupItem
                {
                    enemyIdx = i,
                    ai = enemiesForPlatform[i],
                    goalPos = enemyGoalPositions[i],
                    assignedValidEntryIdx = assignedValid,
                    assignedShortestCost = bestEntryCost[i, assignedValid],
                    registeredOrder = enemyRegisteredOrders[i]
                });
            }

            enemyItems.Sort((a, b) =>
            {
                int cmp = a.assignedShortestCost.CompareTo(b.assignedShortestCost);
                return cmp != 0 ? cmp : a.registeredOrder.CompareTo(b.registeredOrder);
            });

            var claimedStepsForGroup = new List<List<PlatformEntries.EntryWaypointStep>>(activeDetourRemainingPaths);

            for (int i = 0; i < enemyItems.Count; i++)
            {
                EnemyCandidateGroupItem item = enemyItems[i];
                EnemyAI ai = item.ai;
                int assignedEntryIndex = validEntries[item.assignedValidEntryIdx];
                List<PlatformEntries.CandidatePlatformPath> candidates = perEntryCandidates[item.enemyIdx, item.assignedValidEntryIdx];

                PlatformEntries.CandidatePlatformPath bestDistinct = null;
                PlatformEntries.CandidatePlatformPath bestFallback = null;
                float bestFallbackSimilarity = float.MaxValue;

                if (candidates != null)
                {
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        PlatformEntries.CandidatePlatformPath cand = candidates[c];
                        float maxSim = ComputeMaxSimilarityAgainstClaimed(cand.steps, claimedStepsForGroup);

                        if (!IsSimilarityConflict(maxSim, samePathThresholdPercent))
                        {
                            if (bestDistinct == null)
                                bestDistinct = cand;
                            break;
                        }

                        if (maxSim < bestFallbackSimilarity - 0.01f ||
                            (Mathf.Abs(maxSim - bestFallbackSimilarity) <= 0.01f &&
                             (bestFallback == null || cand.totalCost < bestFallback.totalCost)))
                        {
                            bestFallbackSimilarity = maxSim;
                            bestFallback = cand;
                        }
                    }
                }

                // Hysteresis: keep current valid non-conflicting path if already targeting the same assigned main entry
                if (!forceReassignAll &&
                    ai.CurrentAssignedPlatform == platform &&
                    ai.CurrentAssignedEntryIndex == assignedEntryIndex &&
                    ai.ActiveEntryPath != null &&
                    ai.ActiveEntryStepIndex < ai.ActiveEntryPath.Count)
                {
                    List<PlatformEntries.EntryWaypointStep> currentRemaining = ExtractRemainingSteps(ai);
                    if (currentRemaining != null && currentRemaining.Count > 0)
                    {
                        float currentMaxSim = ComputeMaxSimilarityAgainstClaimed(currentRemaining, claimedStepsForGroup);
                        if (!IsSimilarityConflict(currentMaxSim, samePathThresholdPercent))
                        {
                            float currentCost = PlatformEntries.ComputeRemainingPathCost(
                                ai.transform.position,
                                currentRemaining,
                                0,
                                item.goalPos);

                            if (bestDistinct == null || currentCost <= bestDistinct.totalCost + pathSwitchHysteresis)
                            {
                                claimedPlatformPaths[ai] = currentRemaining;
                                claimedStepsForGroup.Add(currentRemaining);
                                continue;
                            }
                        }
                    }
                }

                PlatformEntries.CandidatePlatformPath chosen = bestDistinct ?? bestFallback;
                if (chosen != null && chosen.targetEntryIndex >= 0 && chosen.targetEntryIndex < platform.entries.Count)
                {
                    var copiedSteps = new List<PlatformEntries.EntryWaypointStep>(chosen.steps);
                    claimedPlatformPaths[ai] = copiedSteps;
                    claimedStepsForGroup.Add(copiedSteps);

                    assignedPlatformEntryIndices[ai] = chosen.targetEntryIndex;
                    assignedPlatformEntries[ai] = platform.entries[chosen.targetEntryIndex];
                    ai.SetAssignedPlatformPath(platform, chosen.targetEntryIndex, chosen.steps);
                }
                else
                {
                    assignedPlatformEntryIndices[ai] = assignedEntryIndex;
                    assignedPlatformEntries[ai] = platform.entries[assignedEntryIndex];
                    ai.SetAssignedPlatformEntry(platform, assignedEntryIndex);
                }
            }
        }
    }

    bool HasAnyClaimedPathConflict()
    {
        if (claimedPlatformPaths.Count < 2) return false;

        var activePaths = new List<List<PlatformEntries.EntryWaypointStep>>(claimedPlatformPaths.Count);
        foreach (var kvp in claimedPlatformPaths)
        {
            if (kvp.Key != null && kvp.Key.IsActiveForCoordination && kvp.Value != null && kvp.Value.Count > 0)
                activePaths.Add(kvp.Value);
        }

        for (int i = 0; i < activePaths.Count; i++)
        {
            for (int j = i + 1; j < activePaths.Count; j++)
            {
                float sim = PlatformEntries.ComputeWaypointPathSimilarityPercent(activePaths[i], activePaths[j]);
                if (IsSimilarityConflict(sim, samePathThresholdPercent))
                    return true;
            }
        }
        return false;
    }

    static float ComputeMaxSimilarityAgainstClaimed(
        IReadOnlyList<PlatformEntries.EntryWaypointStep> candidateSteps,
        List<List<PlatformEntries.EntryWaypointStep>> claimedPaths)
    {
        float maxSim = 0f;
        for (int i = 0; i < claimedPaths.Count; i++)
        {
            float sim = PlatformEntries.ComputeWaypointPathSimilarityPercent(candidateSteps, claimedPaths[i]);
            if (sim > maxSim) maxSim = sim;
        }
        return maxSim;
    }

    static List<PlatformEntries.EntryWaypointStep> ExtractRemainingSteps(EnemyAI ai)
    {
        if (ai == null || ai.ActiveEntryPath == null) return null;
        int start = Mathf.Max(0, ai.ActiveEntryStepIndex);
        if (start >= ai.ActiveEntryPath.Count) return null;

        var remaining = new List<PlatformEntries.EntryWaypointStep>(ai.ActiveEntryPath.Count - start);
        for (int i = start; i < ai.ActiveEntryPath.Count; i++)
        {
            if (ai.ActiveEntryPath[i].target != null)
                remaining.Add(ai.ActiveEntryPath[i]);
        }
        return remaining;
    }

    /// <summary>
    /// Determines which <see cref="PlatformEntries"/> platform (if any) an enemy should target first:
    /// - The queue ONLY maintains an entry from the platform the player is currently on (<see cref="cachedPlayerPlatformEntries"/>).
    ///   Any entry from any other platform is immediately removed from the queue.
    /// - If the enemy is on the SAME platform as the player, it immediately targets the player (returns null).
    /// - If the enemy is on a DIFFERENT platform than the player, it targets the player's current platform's <see cref="PlatformEntries"/>
    ///   until it reaches that entry / lands on the player's platform.
    /// </summary>
    PlatformEntries SelectDesiredPlatformForEnemy(EnemyAI ai)
    {
        if (ai == null || cachedPlayer == null) return null;

        // If the enemy is on the same platform as the player, immediately target the player!
        if (!IsEnemyOnDifferentPlatform(ai))
        {
            return null;
        }

        // Only maintain the entry of the platform that the player is currently on.
        PlatformEntries playerPlatformEntries = cachedPlayerPlatformEntries != null
            ? cachedPlayerPlatformEntries
            : PlatformEntries.FromCollider(cachedPlayerGroundCollider);

        if (playerPlatformEntries != null &&
            playerPlatformEntries.entries != null &&
            playerPlatformEntries.entries.Count > 0 &&
            !ai.HasCompletedPlatformEntry(playerPlatformEntries))
        {
            return playerPlatformEntries;
        }

        return null;
    }

    /// <summary>
    /// Evaluates whether the newly calculated path for <paramref name="requester"/> overlaps
    /// by at least <see cref="samePathThresholdPercent"/> (or <paramref name="thresholdPercent"/>) with any other
    /// living enemy's active path. If it does, outputs the overlapping nodes and indicates whether
    /// <paramref name="requester"/> should yield and detour (the shorter/lead enemy stays on the direct path).
    /// </summary>
    public bool TryCheckAndRegisterPath(EnemyAI requester, List<GraphNode> candidateNodes, float thresholdPercent, HashSet<GraphNode> overlappingNodesOut)
    {
        return TryCheckAndRegisterPath(requester, candidateNodes, thresholdPercent, overlappingNodesOut, out _);
    }

    public bool TryCheckAndRegisterPath(EnemyAI requester, List<GraphNode> candidateNodes, float thresholdPercent, HashSet<GraphNode> overlappingNodesOut, out bool shouldDetour)
    {
        shouldDetour = false;
        if (requester == null || candidateNodes == null || candidateNodes.Count == 0)
            return false;

        float effectiveThreshold = Mathf.Clamp(samePathThresholdPercent, 0f, 100f);

        bool foundSamePath = false;
        if (candidateNodes.Count > 1)
        {
            sharedNodeBuffer.Clear();
            for (int i = 0; i < candidateNodes.Count; i++)
            {
                if (candidateNodes[i] != null)
                    sharedNodeBuffer.Add(candidateNodes[i]);
            }

            Vector3 playerPos = cachedPlayer != null ? cachedPlayer.position : Vector3.zero;
            float requesterDistSq = cachedPlayer != null
                ? (requester.transform.position - playerPos).sqrMagnitude
                : 0f;

            claimedPlatformPaths.TryGetValue(requester, out List<PlatformEntries.EntryWaypointStep> reqClaimed);
            float requesterRemainingCost = (reqClaimed != null && reqClaimed.Count > 0)
                ? PlatformEntries.ComputeRemainingPathCost(requester.transform.position, reqClaimed, 0, requester.AssignedPlayerTargetPosition)
                : float.MaxValue;

            foreach (var kvp in activeEnemyPaths)
            {
                EnemyAI other = kvp.Key;
                List<GraphNode> otherNodes = kvp.Value;
                if (other == null || other == requester || !other.IsActiveForCoordination || otherNodes == null || otherNodes.Count <= 1)
                    continue;

                // If both enemies are already on distinct macro platform routes (< X% similar),
                // do not trigger a false A* reroute/detour just for sharing initial floor nodes.
                if (reqClaimed != null && reqClaimed.Count > 0 &&
                    claimedPlatformPaths.TryGetValue(other, out List<PlatformEntries.EntryWaypointStep> otherClaimed) &&
                    otherClaimed != null && otherClaimed.Count > 0)
                {
                    float macroSim = PlatformEntries.ComputeWaypointPathSimilarityPercent(reqClaimed, otherClaimed);
                    if (!IsSimilarityConflict(macroSim, effectiveThreshold))
                        continue;
                }

                int sharedCount = 0;
                for (int i = 0; i < otherNodes.Count; i++)
                {
                    if (otherNodes[i] != null && sharedNodeBuffer.Contains(otherNodes[i]))
                    {
                        sharedCount++;
                    }
                }

                int minLen = Mathf.Min(candidateNodes.Count, otherNodes.Count);
                float similarityPercent = (minLen > 0) ? (sharedCount / (float)minLen) * 100f : 0f;

                if (IsSimilarityConflict(similarityPercent, effectiveThreshold))
                {
                    foundSamePath = true;

                    if (!other.IsFollowingDetourPlatform)
                    {
                        bool otherIsLead;
                        if (reqClaimed != null && reqClaimed.Count > 0 &&
                            claimedPlatformPaths.TryGetValue(other, out List<PlatformEntries.EntryWaypointStep> otherPath) &&
                            otherPath != null && otherPath.Count > 0)
                        {
                            float otherCost = PlatformEntries.ComputeRemainingPathCost(other.transform.position, otherPath, 0, other.AssignedPlayerTargetPosition);
                            otherIsLead = otherCost < requesterRemainingCost - 0.05f ||
                                          (Mathf.Abs(otherCost - requesterRemainingCost) <= 0.05f && registered.IndexOf(other) < registered.IndexOf(requester));
                        }
                        else
                        {
                            float otherDistSq = cachedPlayer != null
                                ? (other.transform.position - playerPos).sqrMagnitude
                                : 0f;
                            otherIsLead = otherDistSq < requesterDistSq - 0.01f ||
                                          (Mathf.Abs(otherDistSq - requesterDistSq) <= 0.01f && registered.IndexOf(other) < registered.IndexOf(requester));
                        }
                        if (otherIsLead)
                        {
                            shouldDetour = true;
                        }
                    }

                    if (overlappingNodesOut != null)
                    {
                        int startIdx = otherNodes.Count > 2 ? 1 : 0;
                        int endIdx = otherNodes.Count > 2 ? otherNodes.Count - 1 : otherNodes.Count;
                        for (int i = startIdx; i < endIdx; i++)
                        {
                            if (otherNodes[i] != null && sharedNodeBuffer.Contains(otherNodes[i]))
                            {
                                overlappingNodesOut.Add(otherNodes[i]);
                            }
                        }
                    }
                }
            }
        }

        if (!activeEnemyPaths.TryGetValue(requester, out List<GraphNode> storedList) || storedList == null)
        {
            storedList = new List<GraphNode>(candidateNodes.Count);
            activeEnemyPaths[requester] = storedList;
        }
        else
        {
            storedList.Clear();
        }
        storedList.AddRange(candidateNodes);

        return foundSamePath;
    }

    int GetForbiddenEntryIndex(EnemyAI ai, PlatformEntries platform, int validEntryCount)
    {
        if (validEntryCount <= 1 || ai == null || platform == null)
            return -1;
        if (forbiddenReentryEntries.TryGetValue(ai, out ForbiddenReentry rec) && rec.platform == platform)
            return rec.entryIndex;
        return -1;
    }

    /// <summary>
    /// Assigns a flanking detour platform to <paramref name="requester"/> when it is following the same path as another enemy:
    /// - Small player platform (width &lt; <see cref="longPlatformSizeThreshold"/>): picks the nearest other unvisited platform.
    /// - Long player platform (width &gt;= <see cref="longPlatformSizeThreshold"/>): picks the nearest other unvisited platform
    ///   that has a valid path leading to the player's long platform in the bidirectional platform graph.
    /// - If the enemy is currently on the player's platform, only picks a detour platform that can return to the player's
    ///   platform through a different entry than the exit entry, and records that exit entry as forbidden for re-entry.
    /// </summary>
    public bool TryAssignSamePathDetour(EnemyAI requester)
    {
        if (requester == null || !requester.IsActiveForCoordination || requester.IsFollowingDetourPlatform)
            return false;
        if (!EnsurePlayerReferences()) return false;

        PlatformEntries.EnsureRegistryPopulated(false);
        if (PlatformEntries.ActivePlatformEntries.Count == 0)
            return false;

        bool isLongPlatform = IsPlayerOnLongPlatform(out PlatformEntries playerPlatform, out _);
        Collider enemyCol = requester.CurrentGroundCollider != null ? requester.CurrentGroundCollider : requester.LastGroundCollider;
        PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);

        // On a short platform, never send an enemy that is ALREADY on the player's platform off to detour and come back
        if (!isLongPlatform && !IsEnemyOnDifferentPlatform(requester))
            return false;

        bool leavingPlayerPlatform = playerPlatform != null && enemyCurrentPlatform == playerPlatform;
        int playerPlatformEntryCount = playerPlatform != null && playerPlatform.entries != null
            ? playerPlatform.entries.Count
            : 0;

        // If leaving the player's platform, there must be at least 2 entries so the enemy can re-enter from a different entry
        if (leavingPlayerPlatform && playerPlatformEntryCount <= 1)
            return false;

        int existingForbiddenEntry = GetForbiddenEntryIndex(requester, playerPlatform, playerPlatformEntryCount);
        visitedDetourPlatforms.TryGetValue(requester, out HashSet<PlatformEntries> visited);

        PlatformEntries bestPlatform = null;
        int bestEntryIdx = -1;
        int bestExitEntryIdx = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < PlatformEntries.ActivePlatformEntries.Count; i++)
        {
            PlatformEntries candidate = PlatformEntries.ActivePlatformEntries[i];
            if (candidate == null || candidate.entries == null || candidate.entries.Count == 0)
                continue;
            if (candidate == playerPlatform || candidate == enemyCurrentPlatform)
                continue;
            if (visited != null && visited.Contains(candidate))
                continue;

            // Never pick a detour platform whose only path from the enemy's current platform passes through playerPlatform as an intermediate stop
            if (enemyCurrentPlatform != null &&
                playerPlatform != null &&
                enemyCurrentPlatform != playerPlatform &&
                enemyCurrentPlatform.HasPathTo(candidate) &&
                !enemyCurrentPlatform.HasPathTo(candidate, playerPlatform))
            {
                continue;
            }

            int entryIdx = candidate.GetClosestEntryIndex(requester.transform.position, out float dist);
            if (entryIdx < 0) continue;

            int candidateExitEntryIdx = -1;
            if (leavingPlayerPlatform)
            {
                candidate.ResolveEntryPath(entryIdx, requester.transform.position, playerPlatform, tempExitPathSteps, playerPlatform);
                if (!PlatformEntries.TryGetLastMainEntryIndex(playerPlatform, tempExitPathSteps, out candidateExitEntryIdx))
                {
                    Vector3 exitRefPos = tempExitPathSteps.Count > 0 && tempExitPathSteps[0].target != null
                        ? tempExitPathSteps[0].target.position
                        : requester.transform.position;
                    candidateExitEntryIdx = playerPlatform.GetClosestEntryIndex(exitRefPos, out _);
                }
            }

            int effectiveForbiddenEntry = leavingPlayerPlatform ? candidateExitEntryIdx : existingForbiddenEntry;

            // Long platform or active re-entry restriction: detour platform must have a path back to playerPlatform
            // via an entry other than effectiveForbiddenEntry
            if (isLongPlatform || effectiveForbiddenEntry >= 0)
            {
                if (playerPlatform == null || !candidate.HasPathTo(playerPlatform, null, effectiveForbiddenEntry))
                    continue;
            }

            int othersDetouringHere = CountEnemiesDetouringTo(candidate, requester);
            float score = dist + othersDetouringHere * 12f;

            if (score < bestScore)
            {
                bestScore = score;
                bestPlatform = candidate;
                bestEntryIdx = entryIdx;
                bestExitEntryIdx = candidateExitEntryIdx;
            }
        }

        if (bestPlatform == null || bestEntryIdx < 0)
            return false;

        if (leavingPlayerPlatform && bestExitEntryIdx >= 0)
        {
            forbiddenReentryEntries[requester] = new ForbiddenReentry
            {
                platform = playerPlatform,
                entryIndex = bestExitEntryIdx
            };
        }

        assignedDetourPlatforms[requester] = bestPlatform;
        assignedEnemyPlatforms[requester] = bestPlatform;
        assignedPlatformEntryIndices[requester] = bestEntryIdx;
        assignedPlatformEntries[requester] = bestPlatform.entries[bestEntryIdx];
        requester.SetAssignedDetourPlatform(bestPlatform, bestEntryIdx, playerPlatform);
        return true;
    }

    int CountEnemiesDetouringTo(PlatformEntries platform, EnemyAI exclude)
    {
        int count = 0;
        foreach (var kvp in assignedDetourPlatforms)
        {
            if (kvp.Key != null && kvp.Key != exclude && kvp.Key.IsActiveForCoordination && kvp.Value == platform)
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Called by <see cref="EnemyAI"/> once it reaches or lands on its assigned detour platform,
    /// marking it visited and immediately routing the enemy from the detour platform toward the player's platform.
    /// </summary>
    public void OnEnemyCompletedDetourPlatform(EnemyAI ai, PlatformEntries detourPlatform)
    {
        if (ai == null) return;

        if (detourPlatform != null)
        {
            if (!visitedDetourPlatforms.TryGetValue(ai, out HashSet<PlatformEntries> visited) || visited == null)
            {
                visited = new HashSet<PlatformEntries>();
                visitedDetourPlatforms[ai] = visited;
            }
            visited.Add(detourPlatform);
        }

        assignedDetourPlatforms.Remove(ai);
        assignedEnemyPlatforms.Remove(ai);
        assignedPlatformEntryIndices.Remove(ai);
        assignedPlatformEntries.Remove(ai);
        claimedPlatformPaths.Remove(ai);

        RefreshPlatformEntryAssignments(false);
    }

    /// <summary>
    /// Returns the assigned flank side (-1 left, +1 right), slot index (0 = front),
    /// and desired world X position for the requesting enemy.
    /// </summary>
    public bool TryGetSurroundTarget(EnemyAI requester, Transform player, out int assignedSide, out int slotIndex, out float targetX)
    {
        if (player != null && cachedPlayer == null) cachedPlayer = player;

        if (targetsNeedRedistribution)
        {
            RedistributeTargets();
        }

        if (dirty)
        {
            dirty = false;
            rebalanceTimer = rebalanceInterval;
            Rebalance();
        }

        if (assignments.TryGetValue(requester, out SlotAssignment slot))
        {
            assignedSide = slot.side;
            slotIndex = slot.slotIndex;
            targetX = slot.targetX;
            return true;
        }

        if (assignedTargetSlots.TryGetValue(requester, out PlayerTargetSlot targetSlot))
        {
            assignedSide = targetSlot == PlayerTargetSlot.Left ? -1 : 1;
        }
        else
        {
            assignedSide = requester.transform.position.x < player.position.x ? -1 : 1;
        }
        slotIndex = 0;
        targetX = player.position.x + assignedSide * requester.meleeHoldDist;
        return false;
    }

    /// <summary>
    /// Computes a soft horizontal repulsion velocity from nearby living allies so enemies
    /// do not overlap on the same X coordinate.
    /// </summary>
    public float ComputeHorizontalSeparation(EnemyAI requester, float radius, float weight)
    {
        if (requester == null || radius <= 0.01f || weight <= 0f) return 0f;

        float myX = requester.transform.position.x;
        float myY = requester.transform.position.y;
        int requesterIdx = registered.IndexOf(requester);
        float push = 0f;

        for (int i = 0; i < registered.Count; i++)
        {
            EnemyAI other = registered[i];
            if (other == null || other == requester || !other.IsActiveForCoordination) continue;

            float dy = Mathf.Abs(other.transform.position.y - myY);
            if (dy > 2.2f) continue;

            float dx = myX - other.transform.position.x;
            float absDx = Mathf.Abs(dx);
            if (absDx >= radius) continue;

            float dir = absDx > 0.01f ? Mathf.Sign(dx) : (requesterIdx > i ? 1f : -1f);
            float strength = 1f - (absDx / radius);
            push += dir * strength * weight;
        }

        return push;
    }

    /// <summary>
    /// Checks whether the given side (-1 or +1) of the player has enough horizontal space
    /// before hitting a wall.
    /// </summary>
    public bool HasSideClearance(Vector3 playerPos, int side, float requiredDist)
    {
        Vector3 origin = playerPos + Vector3.up * wallCheckHeightOffset;
        Vector3 dir = new Vector3(side, 0f, 0f);
        return !Physics.Raycast(origin, dir, requiredDist, groundMask, QueryTriggerInteraction.Ignore);
    }

    void Rebalance()
    {
        if (!EnsurePlayerReferences()) return;

        if (assignedTargetSlots.Count == 0 && CountLivingEnemies() > 0)
        {
            RedistributeTargets();
        }

        Vector3 playerPos = cachedPlayer.position;

        leftList.Clear();
        rightList.Clear();

        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null)
            {
                registered.RemoveAt(i);
                continue;
            }
            if (!ai.IsActiveForCoordination) continue;

            if (!assignedTargetSlots.TryGetValue(ai, out PlayerTargetSlot slot))
            {
                RedistributeTargets();
                if (!assignedTargetSlots.TryGetValue(ai, out slot))
                {
                    slot = ai.transform.position.x < playerPos.x ? PlayerTargetSlot.Left : PlayerTargetSlot.Right;
                }
            }

            int side;
            if (slot == PlayerTargetSlot.Left) side = -1;
            else if (slot == PlayerTargetSlot.Right) side = 1;
            else side = ai.transform.position.x < playerPos.x ? -1 : 1;

            if (side < 0) leftList.Add(ai);
            else rightList.Add(ai);
        }

        assignments.Clear();
        if (leftList.Count == 0 && rightList.Count == 0) return;

        AssignSideSlots(leftList, -1, playerPos);
        AssignSideSlots(rightList, 1, playerPos);
    }

    void AssignSideSlots(List<EnemyAI> sideList, int side, Vector3 playerPos)
    {
        if (sideList.Count == 0) return;

        sideList.Sort((a, b) =>
        {
            float da = Mathf.Abs(a.transform.position.x - playerPos.x);
            float db = Mathf.Abs(b.transform.position.x - playerPos.x);

            float dya = Mathf.Abs(a.transform.position.y - playerPos.y);
            float dyb = Mathf.Abs(b.transform.position.y - playerPos.y);

            float tierA = dya > 2.2f ? dya * 10f + 50f : 0f;
            float tierB = dyb > 2.2f ? dyb * 10f + 50f : 0f;

            float scoreA = da + tierA;
            float scoreB = db + tierB;

            return scoreA.CompareTo(scoreB);
        });

        float maxClearDist = float.MaxValue;
        Vector3 rayOrigin = playerPos + Vector3.up * wallCheckHeightOffset;
        if (Physics.Raycast(rayOrigin, new Vector3(side, 0f, 0f), out RaycastHit hit, 16f, groundMask, QueryTriggerInteraction.Ignore))
        {
            maxClearDist = Mathf.Max(0.8f, hit.distance - 0.75f);
        }

        for (int i = 0; i < sideList.Count; i++)
        {
            EnemyAI ai = sideList[i];
            PlayerTargetSlot slot = assignedTargetSlots.TryGetValue(ai, out PlayerTargetSlot s)
                ? s
                : (side < 0 ? PlayerTargetSlot.Left : PlayerTargetSlot.Right);
            Transform slotTransform = cachedTargetPoints != null ? cachedTargetPoints.GetTargetTransform(slot) : cachedPlayer;

            float baseHoldDist = ai.meleeHoldDist;
            if (slotTransform != null && cachedPlayer != null)
            {
                float offsetDist = Mathf.Abs(slotTransform.position.x - playerPos.x);
                if (offsetDist > 0.05f) baseHoldDist = Mathf.Max(baseHoldDist, offsetDist);
            }

            float desiredDist = Mathf.Min(maxClearDist, baseHoldDist + i * ai.slotSpacing);
            float targetX = playerPos.x + side * desiredDist;

            assignments[ai] = new SlotAssignment
            {
                targetSlot = slot,
                targetTransform = slotTransform,
                side = side,
                slotIndex = i,
                targetX = targetX
            };
        }
    }
}
