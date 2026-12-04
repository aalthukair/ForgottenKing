using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Coordinates active <see cref="EnemyAI"/> instances using player-originated pathfinding:
/// 1. Drives <see cref="PlayerPathfinder"/> on the Player to draw outward A* (<c>ABPath</c>) paths first to the
///    2 nearest flanking main entries on the platform the player is standing on, and through at most 1 additional
///    platform entry/sub-entry (maximum 2 platform entries per path) to off-platform enemies.
/// 2. Assigns those paths to off-platform enemies in strictly even distribution order across the 2 active main entries
///    (<c>|count_A - count_B| &lt;= 1</c>), aligning each enemy's <see cref="PlayerTargetSlot"/> with its entry's side.
/// 3. Allows enemies already on the player's platform to engage Left/Right target slots directly, detouring via
///    a 1-hop platform entry only if walking directly would cross through the player's hitbox.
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

    struct ForbiddenReentry
    {
        public PlatformEntries platform;
        public int entryIndex;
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
    [Tooltip("Seconds between periodic path & surround slot re-evaluations.")]
    public float rebalanceInterval = 0.25f;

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
    readonly Dictionary<EnemyAI, int> assignedEnemyMainEntryIndices = new Dictionary<EnemyAI, int>();

    readonly Dictionary<EnemyAI, PlatformEntries> assignedDetourPlatforms = new Dictionary<EnemyAI, PlatformEntries>();
    readonly Dictionary<EnemyAI, HashSet<PlatformEntries>> visitedDetourPlatforms = new Dictionary<EnemyAI, HashSet<PlatformEntries>>();
    readonly Dictionary<EnemyAI, ForbiddenReentry> forbiddenReentryEntries = new Dictionary<EnemyAI, ForbiddenReentry>();
    readonly List<PlatformEntries.EntryWaypointStep> tempExitPathSteps = new List<PlatformEntries.EntryWaypointStep>();

    readonly List<EnemyAI> leftList = new List<EnemyAI>();
    readonly List<EnemyAI> rightList = new List<EnemyAI>();
    readonly List<EnemyAI> tempLiving = new List<EnemyAI>();
    readonly List<EnemyAI> tempHorizontal = new List<EnemyAI>();
    readonly List<EnemyAI> tempVertical = new List<EnemyAI>();
    readonly List<EnemyAI> tempAllAxis = new List<EnemyAI>();
    readonly List<EnemyAI> tempOffPlatform = new List<EnemyAI>();
    readonly HashSet<EnemyAI> tempOffPlatformSet = new HashSet<EnemyAI>();

    Transform cachedPlayer;
    BoxCollider cachedPlayerBox;
    PlayerTargetPoints cachedTargetPoints;
    PlayerPathfinder cachedPlayerPathfinder;
    Collider cachedPlayerGroundCollider;
    PlatformEntries cachedPlayerPlatformEntries;
    float rebalanceTimer;
    bool dirty = true;
    bool targetsNeedRedistribution = true;
    int lastLivingCount = -1;

    static readonly PlayerTargetSlot[] HorizontalSlots = { PlayerTargetSlot.Left, PlayerTargetSlot.Right };
    static readonly PlayerTargetSlot[] VerticalSlots = { PlayerTargetSlot.Top, PlayerTargetSlot.Down };
    static readonly PlayerTargetSlot[] AllSlots = { PlayerTargetSlot.Left, PlayerTargetSlot.Right, PlayerTargetSlot.Top, PlayerTargetSlot.Down };

    public Collider PlayerGroundCollider => cachedPlayerGroundCollider;
    public PlatformEntries PlayerCurrentPlatformEntries => cachedPlayerPlatformEntries;
    public PlayerPathfinder ActivePlayerPathfinder => cachedPlayerPathfinder;
    public float PlayerFeetY => cachedPlayerBox != null ? cachedPlayerBox.bounds.min.y : (cachedPlayer != null ? cachedPlayer.position.y : 0f);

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
        ClearEnemyTracking(ai);
        if (registered.Remove(ai))
        {
            assignments.Remove(ai);
            targetsNeedRedistribution = true;
            dirty = true;
        }
    }

    /// <summary>
    /// Called immediately when an enemy dies so remaining living enemies have their
    /// player-drawn main entry assignments rebalanced right away.
    /// </summary>
    public void OnEnemyKilled(Enemy killedEnemy)
    {
        if (killedEnemy != null)
        {
            var ai = killedEnemy.GetComponent<EnemyAI>();
            if (ai != null)
            {
                ClearEnemyTracking(ai);
                assignments.Remove(ai);
            }
        }

        targetsNeedRedistribution = true;
        dirty = true;
        RedistributeTargets();
        Rebalance();
    }

    void ClearEnemyTracking(EnemyAI ai)
    {
        if (ai == null) return;
        assignedTargetSlots.Remove(ai);
        assignedEnemyMainEntryIndices.Remove(ai);
        assignedDetourPlatforms.Remove(ai);
        visitedDetourPlatforms.Remove(ai);
        forbiddenReentryEntries.Remove(ai);
        cachedPlayerPathfinder?.ClearEnemyRoute(ai);
    }

    /// <summary>
    /// Called by an <see cref="EnemyAI"/> when its current platform changes or it completes a platform entry.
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

        bool segmentCompleted = cachedPlayerPathfinder != null && cachedPlayerPathfinder.ConsumeCompletedSegmentFlag();

        rebalanceTimer -= Time.fixedDeltaTime;
        bool periodicTick = dirty || rebalanceTimer <= 0f;

        if (targetsNeedRedistribution)
        {
            RedistributeTargets();
        }
        else
        {
            RefreshPlatformEntryAssignmentsInternal(false, periodicTick || segmentCompleted);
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
    /// and (if off-platform) its evenly distributed player-originated route.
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
    /// Outputs the world-space hitbox bounds of the player.
    /// </summary>
    public bool GetPlayerHitboxBounds(out Bounds bounds)
    {
        if (!EnsurePlayerReferences())
        {
            bounds = default;
            return false;
        }

        if (cachedPlayerBox != null)
        {
            bounds = cachedPlayerBox.bounds;
            return true;
        }

        bounds = new Bounds(cachedPlayer.position + Vector3.up * 0.9f, new Vector3(1.0f, 1.8f, 1.0f));
        return true;
    }

    /// <summary>
    /// Returns true if the 2D (XY) line segment from <paramref name="a"/> to <paramref name="b"/>
    /// intersects the player's hitbox bounds.
    /// </summary>
    public bool SegmentIntersectsPlayerHitbox(Vector3 a, Vector3 b, float horizontalPadding = 0.05f)
    {
        if (!GetPlayerHitboxBounds(out Bounds bounds))
            return false;

        float minX = bounds.min.x - horizontalPadding;
        float maxX = bounds.max.x + horizontalPadding;
        float minY = bounds.min.y;
        float maxY = bounds.max.y;

        float dx = b.x - a.x;
        float dy = b.y - a.y;

        float tMin = 0f;
        float tMax = 1f;

        if (Mathf.Abs(dx) < 0.0001f)
        {
            if (a.x < minX || a.x > maxX) return false;
        }
        else
        {
            float invDx = 1f / dx;
            float t1 = (minX - a.x) * invDx;
            float t2 = (maxX - a.x) * invDx;
            if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
            tMin = Mathf.Max(tMin, t1);
            tMax = Mathf.Min(tMax, t2);
            if (tMin > tMax) return false;
        }

        if (Mathf.Abs(dy) < 0.0001f)
        {
            if (a.y < minY || a.y > maxY) return false;
        }
        else
        {
            float invDy = 1f / dy;
            float t1 = (minY - a.y) * invDy;
            float t2 = (maxY - a.y) * invDy;
            if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
            tMin = Mathf.Max(tMin, t1);
            tMax = Mathf.Min(tMax, t2);
            if (tMin > tMax) return false;
        }

        return tMax >= tMin && tMax >= 0f && tMin <= 1f;
    }

    /// <summary>
    /// Returns true if walking directly from <paramref name="fromPos"/> to <paramref name="toPos"/>
    /// would cut through the player's hitbox (e.g., walking from the right of the player to the left side).
    /// </summary>
    public bool WouldHorizontalWalkCrossPlayerHitbox(Vector3 fromPos, Vector3 toPos, float horizontalPadding = 0.05f)
    {
        if (!GetPlayerHitboxBounds(out Bounds bounds))
            return false;

        if (SegmentIntersectsPlayerHitbox(fromPos, toPos, horizontalPadding))
            return true;

        float minY = bounds.min.y - 1.35f;
        float maxY = bounds.max.y + 0.65f;
        bool atPlayerElevation =
            fromPos.y >= minY && fromPos.y <= maxY &&
            toPos.y >= minY && toPos.y <= maxY;

        if (!atPlayerElevation)
            return false;

        float centerX = bounds.center.x;
        float fromOffset = fromPos.x - centerX;
        float toOffset = toPos.x - centerX;

        return fromOffset * toOffset < -0.01f;
    }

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
        if (cachedPlayer != null && cachedPlayerPathfinder == null)
        {
            cachedPlayerPathfinder = PlayerPathfinder.GetOrCreate(cachedPlayer);
        }
        return cachedPlayer != null && cachedTargetPoints != null && cachedPlayerPathfinder != null;
    }

    /// <summary>
    /// Assigns initial Player directional targets and computes player-originated evenly distributed
    /// platform entry paths for all off-platform enemies.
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
                ClearEnemyTracking(ai);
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

        if (tempLiving.Count == 0)
        {
            tempOffPlatformSet.Clear();
            cachedPlayerPathfinder.PruneInactiveEnemies(tempOffPlatformSet);
            return;
        }

        int[] slotCounts = new int[4];
        AssignGroupClosestFirst(tempHorizontal, HorizontalSlots, slotCounts);
        AssignGroupClosestFirst(tempVertical, VerticalSlots, slotCounts);
        AssignGroupClosestFirst(tempAllAxis, AllSlots, slotCounts);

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

    /// <summary>
    /// Refreshes the player-originated paths (through up to 2 nearest main entries on the player's platform,
    /// with at most 2 platform entries per path) and assigns them to off-platform enemies in evenly distributed order.
    /// </summary>
    public void RefreshPlatformEntryAssignments(bool forceReshuffleAll)
    {
        RefreshPlatformEntryAssignmentsInternal(forceReshuffleAll, true);
    }

    void RefreshPlatformEntryAssignmentsInternal(bool forceReassignAll, bool refreshRoutes)
    {
        if (!EnsurePlayerReferences()) return;

        PlatformEntries.EnsureRegistryPopulated(false);
        PlatformEntries playerPlatform = cachedPlayerPlatformEntries != null
            ? cachedPlayerPlatformEntries
            : PlatformEntries.FromCollider(cachedPlayerGroundCollider);

        bool mainEntriesChanged = cachedPlayerPathfinder.RefreshMainEntriesForPlatform(playerPlatform);
        IReadOnlyList<int> activeMainEntries = cachedPlayerPathfinder.ActiveMainEntryIndices;

        tempOffPlatform.Clear();
        tempOffPlatformSet.Clear();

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
                ClearEnemyTracking(ai);
                continue;
            }

            // Preserve active hitbox-avoidance detour until completed
            if (!forceReassignAll &&
                ai.IsFollowingDetourPlatform &&
                assignedDetourPlatforms.TryGetValue(ai, out PlatformEntries activeDetour) &&
                activeDetour != null &&
                ai.CurrentAssignedPlatform == activeDetour)
            {
                continue;
            }

            bool onDifferentPlatform = IsEnemyOnDifferentPlatform(ai);
            bool needsPlayerRoute =
                onDifferentPlatform &&
                playerPlatform != null &&
                activeMainEntries.Count > 0 &&
                !ai.HasCompletedPlatformEntry(playerPlatform);

            if (!needsPlayerRoute)
            {
                // Enemy is on the player's platform (or no platform entries exist): clear player-drawn entry route
                assignedEnemyMainEntryIndices.Remove(ai);
                forbiddenReentryEntries.Remove(ai);
                cachedPlayerPathfinder.ClearEnemyRoute(ai);
                if (ai.assignedPlatformEntryTarget != null && !ai.IsFollowingDetourPlatform)
                {
                    ai.SetAssignedPlatformEntry(null, -1);
                }

                // Same-platform enemies engage Left/Right directly; detour only if blocked by the player's hitbox
                if (!onDifferentPlatform && !ai.IsFollowingDetourPlatform && ai.onlyJumpBetweenPlatforms)
                {
                    Vector3 goalPos = ai.assignedTargetTransform != null ? ai.assignedTargetTransform.position : cachedPlayer.position;
                    if (WouldHorizontalWalkCrossPlayerHitbox(ai.transform.position, goalPos))
                    {
                        TryAssignOtherPlatformRouteDetour(ai, true);
                    }
                }
                continue;
            }

            tempOffPlatform.Add(ai);
            tempOffPlatformSet.Add(ai);
        }

        cachedPlayerPathfinder.PruneInactiveEnemies(tempOffPlatformSet);

        int enemyCount = tempOffPlatform.Count;
        int mainSlotCount = activeMainEntries.Count;
        if (enemyCount == 0 || mainSlotCount == 0 || playerPlatform == null)
            return;

        var costMatrix = new float[enemyCount, mainSlotCount];
        var useSecondMatrix = new bool[enemyCount, mainSlotCount];
        var secondStepMatrix = new PlatformEntries.EntryWaypointStep[enemyCount, mainSlotCount];
        var tieBreakOrders = new int[enemyCount];
        var existingMainSlots = new int[enemyCount];
        var assignedMainSlots = new int[enemyCount];
        bool anyUnassigned = false;

        for (int i = 0; i < enemyCount; i++)
        {
            EnemyAI ai = tempOffPlatform[i];
            tieBreakOrders[i] = registered.IndexOf(ai);

            int existingSlot = -1;
            if (assignedEnemyMainEntryIndices.TryGetValue(ai, out int prevEntryIdx))
            {
                for (int s = 0; s < mainSlotCount; s++)
                {
                    if (activeMainEntries[s] == prevEntryIdx)
                    {
                        existingSlot = s;
                        break;
                    }
                }
            }
            existingMainSlots[i] = existingSlot;
            if (existingSlot < 0 || ai.assignedPlatformEntryTarget == null || ai.CurrentAssignedPlatform != playerPlatform)
            {
                anyUnassigned = true;
            }

            Collider enemyCol = ai.CurrentGroundCollider != null ? ai.CurrentGroundCollider : ai.LastGroundCollider;
            PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);
            int forbiddenEntry = GetForbiddenEntryIndex(ai, playerPlatform, mainSlotCount);

            for (int s = 0; s < mainSlotCount; s++)
            {
                int mainEntryIdx = activeMainEntries[s];
                if (mainEntryIdx == forbiddenEntry)
                {
                    costMatrix[i, s] = float.MaxValue;
                    useSecondMatrix[i, s] = false;
                    secondStepMatrix[i, s] = default;
                    continue;
                }

                costMatrix[i, s] = cachedPlayerPathfinder.EvaluateBestRouteOption(
                    playerPlatform,
                    mainEntryIdx,
                    ai,
                    enemyCurrentPlatform,
                    out useSecondMatrix[i, s],
                    out secondStepMatrix[i, s]);
            }
        }

        if (!forceReassignAll && !mainEntriesChanged && !refreshRoutes && !anyUnassigned && !IsExistingSlotDistributionImbalanced(existingMainSlots, mainSlotCount))
        {
            return;
        }

        bool preserveExisting = !forceReassignAll && !mainEntriesChanged;
        PlayerPathfinder.AssignEnemiesEvenlyToMainEntries(
            mainSlotCount,
            enemyCount,
            costMatrix,
            tieBreakOrders,
            existingMainSlots,
            preserveExisting,
            assignedMainSlots);

        Vector3 playerCenter = cachedPlayerPathfinder.GetPlayerCenter();

        for (int i = 0; i < enemyCount; i++)
        {
            EnemyAI ai = tempOffPlatform[i];
            int slotOrder = assignedMainSlots[i] >= 0 ? assignedMainSlots[i] : 0;
            int mainEntryIdx = activeMainEntries[slotOrder];

            bool mainChangedForEnemy =
                !assignedEnemyMainEntryIndices.TryGetValue(ai, out int prevIdx) ||
                prevIdx != mainEntryIdx ||
                ai.CurrentAssignedPlatform != playerPlatform ||
                ai.assignedPlatformEntryTarget == null;

            assignedEnemyMainEntryIndices[ai] = mainEntryIdx;

            // Align horizontal player target slot (Left vs Right) with the side of the assigned main entry
            // so once the enemy finishes its platform entry it engages that side directly without crossing the player's hitbox.
            if (ai.targetAxis != EnemyTargetAxis.Vertical &&
                mainEntryIdx >= 0 &&
                mainEntryIdx < playerPlatform.entries.Count &&
                playerPlatform.entries[mainEntryIdx] != null)
            {
                Vector3 entryPos = playerPlatform.entries[mainEntryIdx].position;
                PlayerTargetSlot matchingSlot = entryPos.x <= playerCenter.x ? PlayerTargetSlot.Left : PlayerTargetSlot.Right;
                if (!assignedTargetSlots.TryGetValue(ai, out PlayerTargetSlot currSlot) || currSlot != matchingSlot)
                {
                    assignedTargetSlots[ai] = matchingSlot;
                    ai.SetAssignedPlayerTarget(matchingSlot, cachedTargetPoints.GetTargetTransform(matchingSlot));
                    dirty = true;
                }
            }

            if (refreshRoutes || forceReassignAll || mainEntriesChanged || mainChangedForEnemy)
            {
                cachedPlayerPathfinder.BuildAndApplyRouteForEnemy(
                    ai,
                    playerPlatform,
                    slotOrder,
                    mainEntryIdx,
                    useSecondMatrix[i, slotOrder],
                    secondStepMatrix[i, slotOrder]);
            }
        }
    }

    static bool IsExistingSlotDistributionImbalanced(int[] existingSlots, int mainSlotCount)
    {
        if (mainSlotCount <= 1 || existingSlots == null || existingSlots.Length == 0)
            return false;

        var counts = new int[mainSlotCount];
        for (int i = 0; i < existingSlots.Length; i++)
        {
            int s = existingSlots[i];
            if (s < 0 || s >= mainSlotCount) return true;
            counts[s]++;
        }

        int min = counts[0];
        int max = counts[0];
        for (int s = 1; s < mainSlotCount; s++)
        {
            if (counts[s] < min) min = counts[s];
            if (counts[s] > max) max = counts[s];
        }
        return (max - min) > 1;
    }

    int GetForbiddenEntryIndex(EnemyAI ai, PlatformEntries platform, int activeSlotCount)
    {
        if (activeSlotCount <= 1 || ai == null || platform == null)
            return -1;
        if (forbiddenReentryEntries.TryGetValue(ai, out ForbiddenReentry rec) && rec.platform == platform)
            return rec.entryIndex;
        return -1;
    }

    /// <summary>
    /// Assigns a 1-hop platform detour when a same-platform enemy is blocked from walking to its assigned side
    /// by the player's hitbox and cannot vault over the player.
    /// </summary>
    public bool TryAssignOtherPlatformRouteDetour(EnemyAI requester, bool allowOnShortPlatformForHitboxAvoidance = false)
    {
        if (requester == null || !requester.IsActiveForCoordination || requester.IsFollowingDetourPlatform)
            return false;
        if (!EnsurePlayerReferences()) return false;

        PlatformEntries.EnsureRegistryPopulated(false);
        if (PlatformEntries.ActivePlatformEntries.Count == 0)
            return false;

        PlatformEntries playerPlatform = cachedPlayerPlatformEntries != null
            ? cachedPlayerPlatformEntries
            : PlatformEntries.FromCollider(cachedPlayerGroundCollider);

        Collider enemyCol = requester.CurrentGroundCollider != null ? requester.CurrentGroundCollider : requester.LastGroundCollider;
        PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);

        if (!allowOnShortPlatformForHitboxAvoidance && !IsEnemyOnDifferentPlatform(requester))
            return false;

        bool leavingPlayerPlatform = playerPlatform != null && enemyCurrentPlatform == playerPlatform;
        int playerPlatformEntryCount = playerPlatform != null && playerPlatform.entries != null
            ? playerPlatform.entries.Count
            : 0;

        if (leavingPlayerPlatform && playerPlatformEntryCount <= 1)
            return false;

        int existingForbiddenEntry = GetForbiddenEntryIndex(requester, playerPlatform, playerPlatformEntryCount);
        visitedDetourPlatforms.TryGetValue(requester, out HashSet<PlatformEntries> visited);

        if (!TryFindBestOtherPlatformDetour(
                requester,
                playerPlatform,
                enemyCurrentPlatform,
                leavingPlayerPlatform,
                existingForbiddenEntry,
                visited,
                out PlatformEntries bestPlatform,
                out int bestEntryIdx,
                out int bestExitEntryIdx))
        {
            if (visited != null && visited.Count > 0)
            {
                visited.Clear();
                if (!TryFindBestOtherPlatformDetour(
                        requester,
                        playerPlatform,
                        enemyCurrentPlatform,
                        leavingPlayerPlatform,
                        existingForbiddenEntry,
                        null,
                        out bestPlatform,
                        out bestEntryIdx,
                        out bestExitEntryIdx))
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        if (leavingPlayerPlatform && bestExitEntryIdx >= 0)
        {
            forbiddenReentryEntries[requester] = new ForbiddenReentry
            {
                platform = playerPlatform,
                entryIndex = bestExitEntryIdx
            };
        }

        cachedPlayerPathfinder.ClearEnemyRoute(requester);
        assignedDetourPlatforms[requester] = bestPlatform;
        requester.SetAssignedDetourPlatform(bestPlatform, bestEntryIdx, playerPlatform);
        return true;
    }

    bool TryFindBestOtherPlatformDetour(
        EnemyAI requester,
        PlatformEntries playerPlatform,
        PlatformEntries enemyCurrentPlatform,
        bool leavingPlayerPlatform,
        int existingForbiddenEntry,
        HashSet<PlatformEntries> visited,
        out PlatformEntries bestPlatform,
        out int bestEntryIdx,
        out int bestExitEntryIdx)
    {
        bestPlatform = null;
        bestEntryIdx = -1;
        bestExitEntryIdx = -1;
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

            int othersDetouringHere = CountEnemiesDetouringTo(candidate, requester);

            for (int eIdx = 0; eIdx < candidate.entries.Count; eIdx++)
            {
                Transform entryTf = candidate.entries[eIdx];
                if (entryTf == null) continue;

                int candidateExitEntryIdx = -1;
                Vector3 firstStepPos = entryTf.position;

                if (leavingPlayerPlatform)
                {
                    candidate.ResolveEntryPath(eIdx, requester.transform.position, playerPlatform, tempExitPathSteps, playerPlatform);
                    if (tempExitPathSteps.Count > 0 && tempExitPathSteps[0].target != null)
                    {
                        firstStepPos = tempExitPathSteps[0].target.position;
                    }

                    if (!PlatformEntries.TryGetLastMainEntryIndex(playerPlatform, tempExitPathSteps, out candidateExitEntryIdx))
                    {
                        candidateExitEntryIdx = playerPlatform.GetClosestEntryIndex(firstStepPos, out _);
                    }
                }

                if (WouldHorizontalWalkCrossPlayerHitbox(requester.transform.position, firstStepPos) ||
                    SegmentIntersectsPlayerHitbox(requester.transform.position, entryTf.position))
                {
                    continue;
                }

                int effectiveForbiddenEntry = leavingPlayerPlatform ? candidateExitEntryIdx : existingForbiddenEntry;
                if (effectiveForbiddenEntry >= 0)
                {
                    if (playerPlatform == null || !candidate.HasPathTo(playerPlatform, null, effectiveForbiddenEntry))
                        continue;
                }

                float dist = Vector2.Distance(requester.transform.position, entryTf.position);
                float score = dist + othersDetouringHere * 12f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestPlatform = candidate;
                    bestEntryIdx = eIdx;
                    bestExitEntryIdx = candidateExitEntryIdx;
                }
            }
        }

        return bestPlatform != null && bestEntryIdx >= 0;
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
    /// marking it visited and immediately routing the enemy via the player's evenly distributed paths.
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
        assignedEnemyMainEntryIndices.Remove(ai);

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
