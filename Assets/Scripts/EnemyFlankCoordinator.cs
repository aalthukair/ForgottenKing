using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Coordinates active <see cref="EnemyAI"/> instances:
/// 1. Divides the player into 4 directional targets (Left, Right, Top, Down) via <see cref="PlayerTargetPoints"/>.
/// 2. Manages a Priority Target Queue for each enemy:
///    - Priority 0: Platform entry (<see cref="PlatformEntries"/>) — ALWAYS targeted first if the enemy is on a different
///      platform than the player (or if on the same platform and an unvisited entry is closer than the player).
///      When a platform has multiple entries, enemies targeting that platform are randomly yet evenly distributed across its entries.
///    - Priority 1: Player directional target (<see cref="PlayerTargetPoints"/>) — randomly yet evenly distributed across
///      all living enemies according to each enemy's <see cref="EnemyTargetAxis"/>.
/// 3. Immediately redistributes targets randomly and evenly whenever an enemy is killed or completes a platform entry.
/// 4. Prevents enemies from following the same A* path (if path overlap exceeds the similarity slider threshold, e.g. > 90%).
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
    [Tooltip("If two enemies' paths overlap by more than this percentage, it is considered the same path and one will reroute.")]
    [Range(0f, 100f)]
    public float samePathThresholdPercent = 90f;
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
    readonly Dictionary<EnemyAI, PlatformEntries> assignedDetourPlatforms = new Dictionary<EnemyAI, PlatformEntries>();
    readonly Dictionary<EnemyAI, HashSet<PlatformEntries>> visitedDetourPlatforms = new Dictionary<EnemyAI, HashSet<PlatformEntries>>();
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
        assignedTargetSlots.Remove(ai);
        assignedEnemyPlatforms.Remove(ai);
        assignedPlatformEntryIndices.Remove(ai);
        assignedPlatformEntries.Remove(ai);
        assignedDetourPlatforms.Remove(ai);
        visitedDetourPlatforms.Remove(ai);
        if (registered.Remove(ai))
        {
            assignments.Remove(ai);
            targetsNeedRedistribution = true;
            dirty = true;
        }
    }

    /// <summary>
    /// Called immediately when an enemy dies so remaining living enemies have their
    /// directional player targets and platform entry targets randomly and evenly reassigned right away.
    /// </summary>
    public void OnEnemyKilled(Enemy killedEnemy)
    {
        if (killedEnemy != null)
        {
            var ai = killedEnemy.GetComponent<EnemyAI>();
            if (ai != null)
            {
                activeEnemyPaths.Remove(ai);
                assignedTargetSlots.Remove(ai);
                assignedEnemyPlatforms.Remove(ai);
                assignedPlatformEntryIndices.Remove(ai);
                assignedPlatformEntries.Remove(ai);
                assignedDetourPlatforms.Remove(ai);
                visitedDetourPlatforms.Remove(ai);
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

        if (targetsNeedRedistribution)
        {
            RedistributeTargets();
        }
        else
        {
            // Continuously evaluate whether enemies changed platforms or need a platform entry queued
            RefreshPlatformEntryAssignments(false);
        }

        rebalanceTimer -= Time.fixedDeltaTime;
        if (dirty || rebalanceTimer <= 0f)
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
    /// Returns true if the player's current platform has horizontal width >= <see cref="longPlatformSizeThreshold"/>.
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

        return platformWidth >= longPlatformSizeThreshold;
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
    /// Randomly and evenly distributes:
    /// 1. The 4 player directional targets across all living enemies (Priority 1 target).
    /// 2. The PlatformEntries target points across all enemies targeting a platform (Priority 0 target).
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
                assignedTargetSlots.Remove(ai);
                assignedEnemyPlatforms.Remove(ai);
                assignedPlatformEntryIndices.Remove(ai);
                assignedPlatformEntries.Remove(ai);
                assignedDetourPlatforms.Remove(ai);
                visitedDetourPlatforms.Remove(ai);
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

        // Track global slot counts across all enemies so distribution across Left, Right, Top, Down is even.
        int[] slotCounts = new int[4];

        // 1. Randomly shuffle and evenly assign constrained axis groups first (Horizontal & Vertical)
        ShuffleList(tempHorizontal);
        AssignGroupEvenly(tempHorizontal, HorizontalSlots, slotCounts);

        ShuffleList(tempVertical);
        AssignGroupEvenly(tempVertical, VerticalSlots, slotCounts);

        // 2. Randomly shuffle and evenly assign unconstrained (All-axis) enemies across all 4 targets
        ShuffleList(tempAllAxis);
        AssignGroupEvenly(tempAllAxis, AllSlots, slotCounts);

        // 3. Force a fresh random & even distribution of PlatformEntries for Priority 0 in the queue
        RefreshPlatformEntryAssignments(true);
    }

    void AssignGroupEvenly(List<EnemyAI> group, PlayerTargetSlot[] allowedSlots, int[] slotCounts)
    {
        if (group.Count == 0 || allowedSlots == null || allowedSlots.Length == 0) return;

        int randomSlotOffset = Random.Range(0, allowedSlots.Length);

        for (int i = 0; i < group.Count; i++)
        {
            EnemyAI ai = group[i];

            PlayerTargetSlot bestSlot = allowedSlots[randomSlotOffset % allowedSlots.Length];
            int minCount = slotCounts[(int)bestSlot];

            for (int s = 1; s < allowedSlots.Length; s++)
            {
                PlayerTargetSlot candidate = allowedSlots[(randomSlotOffset + s) % allowedSlots.Length];
                int count = slotCounts[(int)candidate];
                if (count < minCount)
                {
                    minCount = count;
                    bestSlot = candidate;
                }
            }

            slotCounts[(int)bestSlot]++;
            assignedTargetSlots[ai] = bestSlot;

            Transform targetTransform = cachedTargetPoints.GetTargetTransform(bestSlot);
            ai.SetAssignedPlayerTarget(bestSlot, targetTransform);
        }
    }

    /// <summary>
    /// Evaluates which <see cref="PlatformEntries"/> (if any) each living enemy should queue as Priority 0,
    /// and randomly yet evenly distributes each platform's entry points among the enemies targeting that platform.
    /// </summary>
    public void RefreshPlatformEntryAssignments(bool forceReshuffleAll)
    {
        if (!EnsurePlayerReferences()) return;

        PlatformEntries.EnsureRegistryPopulated();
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
            return;
        }

        bool anyPlatformGroupChanged = forceReshuffleAll;
        platformGroups.Clear();

        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null || !ai.IsActiveForCoordination) continue;

            // Preserve active detour platform assignment until the enemy reaches/completes it
            if (!forceReshuffleAll &&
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
                anyPlatformGroupChanged = true;
                if (desiredPlatform == null)
                {
                    assignedEnemyPlatforms.Remove(ai);
                    assignedPlatformEntryIndices.Remove(ai);
                    assignedPlatformEntries.Remove(ai);
                    ai.SetAssignedPlatformEntry(null, -1);
                }
                else
                {
                    assignedEnemyPlatforms[ai] = desiredPlatform;
                    if (desiredPlatform != prevPlatform)
                    {
                        assignedPlatformEntryIndices.Remove(ai);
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

        if (!anyPlatformGroupChanged) return;

        // For each PlatformEntries with targeting enemies, randomly & evenly distribute its entry indices
        // (preserving existing valid assignments when not force-reshuffling so enemies don't flip-flop mid-path)
        foreach (var kvp in platformGroups)
        {
            PlatformEntries platform = kvp.Key;
            List<EnemyAI> enemiesForPlatform = kvp.Value;
            if (platform == null || platform.entries == null || platform.entries.Count == 0 || enemiesForPlatform.Count == 0)
                continue;

            int entryCount = platform.entries.Count;
            int[] counts = new int[entryCount];
            var needsAssignment = new List<EnemyAI>(enemiesForPlatform.Count);

            if (!forceReshuffleAll)
            {
                for (int i = 0; i < enemiesForPlatform.Count; i++)
                {
                    EnemyAI ai = enemiesForPlatform[i];
                    if (assignedPlatformEntryIndices.TryGetValue(ai, out int existingIdx) &&
                        existingIdx >= 0 && existingIdx < entryCount &&
                        platform.entries[existingIdx] != null &&
                        ai.CurrentAssignedPlatform == platform &&
                        ai.assignedPlatformEntryTarget != null)
                    {
                        counts[existingIdx]++;
                    }
                    else
                    {
                        needsAssignment.Add(ai);
                    }
                }
            }
            else
            {
                needsAssignment.AddRange(enemiesForPlatform);
            }

            ShuffleList(needsAssignment);

            int randomStartOffset = Random.Range(0, entryCount);

            for (int i = 0; i < needsAssignment.Count; i++)
            {
                EnemyAI ai = needsAssignment[i];
                int bestIdx = -1;
                int minCount = int.MaxValue;

                for (int e = 0; e < entryCount; e++)
                {
                    int candidateIdx = (randomStartOffset + e) % entryCount;
                    if (platform.entries[candidateIdx] == null) continue;
                    if (counts[candidateIdx] < minCount)
                    {
                        minCount = counts[candidateIdx];
                        bestIdx = candidateIdx;
                    }
                }

                if (bestIdx < 0) continue;

                counts[bestIdx]++;
                Transform chosenEntry = platform.entries[bestIdx];
                assignedPlatformEntryIndices[ai] = bestIdx;
                assignedPlatformEntries[ai] = chosenEntry;
                ai.SetAssignedPlatformEntry(platform, bestIdx);
            }
        }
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

    static void ShuffleList<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            T temp = list[i];
            list[i] = list[j];
            list[j] = temp;
        }
    }

    /// <summary>
    /// Evaluates whether the newly calculated path for <paramref name="requester"/> overlaps
    /// by more than the similarity threshold percentage (e.g. > 90%) with any other living enemy's active path.
    /// If it does, outputs the overlapping nodes and indicates whether <paramref name="requester"/> should yield
    /// and detour to another platform (the closer/lead enemy stays on the direct path).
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

        float effectiveThreshold = Mathf.Clamp(thresholdPercent, 0f, 100f);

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

            foreach (var kvp in activeEnemyPaths)
            {
                EnemyAI other = kvp.Key;
                List<GraphNode> otherNodes = kvp.Value;
                if (other == null || other == requester || !other.IsActiveForCoordination || otherNodes == null || otherNodes.Count <= 1)
                    continue;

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

                if (similarityPercent > effectiveThreshold)
                {
                    foundSamePath = true;

                    if (!other.IsFollowingDetourPlatform)
                    {
                        float otherDistSq = cachedPlayer != null
                            ? (other.transform.position - playerPos).sqrMagnitude
                            : 0f;
                        bool otherIsLead = otherDistSq < requesterDistSq - 0.01f ||
                                           (Mathf.Abs(otherDistSq - requesterDistSq) <= 0.01f && registered.IndexOf(other) < registered.IndexOf(requester));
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

    /// <summary>
    /// Assigns a flanking detour platform to <paramref name="requester"/> when it is following the same path as another enemy:
    /// - Small player platform (width &lt; <see cref="longPlatformSizeThreshold"/>): picks the nearest other unvisited platform.
    /// - Long player platform (width &gt;= <see cref="longPlatformSizeThreshold"/>): picks the nearest other unvisited platform
    ///   that has a valid path leading to the player's long platform in the bidirectional platform graph.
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

        visitedDetourPlatforms.TryGetValue(requester, out HashSet<PlatformEntries> visited);

        PlatformEntries bestPlatform = null;
        int bestEntryIdx = -1;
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

            // Long platform condition: detour platform must have a path to the player's long platform
            if (isLongPlatform)
            {
                if (playerPlatform == null || !candidate.HasPathTo(playerPlatform))
                    continue;
            }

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

            int othersDetouringHere = CountEnemiesDetouringTo(candidate, requester);
            float score = dist + othersDetouringHere * 12f;

            if (score < bestScore)
            {
                bestScore = score;
                bestPlatform = candidate;
                bestEntryIdx = entryIdx;
            }
        }

        if (bestPlatform == null || bestEntryIdx < 0)
            return false;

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
