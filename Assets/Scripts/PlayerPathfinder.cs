using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Player-originated pathfinding component:
/// 1. Starts from the Player and computes A* (<see cref="ABPath"/>) trunk paths to at most 2 nearest main entries
///    on the platform the player is currently standing on (preferring 1 Left + 1 Right entry).
/// 2. Extends each path through at most 1 additional platform entry / sub-entry (hard cap: max 2 platform entries per path)
///    and onward via <see cref="ABPath"/> to each assigned off-platform enemy.
/// 3. Draws the outward paths from the Player in Scene/Game Gizmos, and reverses both the entry chain and A* vector/node
///    paths so assigned <see cref="EnemyAI"/> units traverse them toward the player.
/// </summary>
[AddComponentMenu("ForgottenKing/Player Pathfinder")]
public class PlayerPathfinder : MonoBehaviour
{
    /// <summary>
    /// Traversal provider for player trunk ABPaths that prevents a path starting on one side of the player
    /// from cutting across the player's hitbox to reach an entry on the opposite side, while exempting nodes
    /// immediately around the start point so the search is never trapped.
    /// </summary>
    class PlayerOriginTraversalProvider : ITraversalProvider
    {
        bool active;
        Bounds blockedBounds;
        Vector3 allowedOrigin;

        public void Configure(Bounds playerBounds, Vector3 startOrigin)
        {
            active = true;
            blockedBounds = playerBounds;
            blockedBounds.Expand(new Vector3(0.08f, 0f, 0.5f));
            allowedOrigin = startOrigin;
        }

        public void Clear()
        {
            active = false;
        }

        public bool CanTraverse(Path path, GraphNode node)
        {
            if (!DefaultITraversalProvider.CanTraverse(path, node))
                return false;

            if (active && node != null)
            {
                Vector3 pos = (Vector3)node.position;
                bool inside =
                    pos.x >= blockedBounds.min.x && pos.x <= blockedBounds.max.x &&
                    pos.y >= blockedBounds.min.y && pos.y <= blockedBounds.max.y;

                if (inside)
                {
                    float dx = pos.x - allowedOrigin.x;
                    float dy = pos.y - allowedOrigin.y;
                    if (dx * dx + dy * dy > 0.64f)
                        return false;
                }
            }

            return true;
        }

        public uint GetTraversalCost(Path path, GraphNode node)
        {
            return DefaultITraversalProvider.GetTraversalCost(path, node);
        }
    }

    class SegmentPathRecord
    {
        public Vector3 requestedStart;
        public Vector3 requestedEnd;
        public float lastRequestTime = -999f;
        public bool hasEverRequested;
        public ABPath pendingPath;
        public ABPath completedPath;
        public readonly List<Vector3> cachedVectorPath = new List<Vector3>();
        public readonly List<GraphNode> cachedNodePath = new List<GraphNode>();
        public float cachedLength = -1f;
    }

    /// <summary>
    /// Snapshot of a single outward path drawn from the Player to an assigned Enemy,
    /// along with the reversed entry + A* waypoint data pushed to that <see cref="EnemyAI"/>.
    /// </summary>
    public class PlayerAssignedEnemyRoute
    {
        public EnemyAI enemy;
        public PlatformEntries playerPlatform;
        public int mainEntrySlotOrder; // 0 or 1 among the player's 2 active main entries
        public int mainEntryIndex;
        public Transform mainEntryTransform;
        public bool hasSecondEntry;
        public PlatformEntries.EntryWaypointStep secondEntryStep;

        public readonly List<Vector3> forwardVectorPath = new List<Vector3>();
        public readonly List<PlatformEntries.EntryWaypointStep> reversedEntrySteps = new List<PlatformEntries.EntryWaypointStep>(2);
        public readonly List<List<Vector3>> reversedStepVectorPaths = new List<List<Vector3>>(2);
        public readonly List<Vector3> reversedFinalApproachVectorPath = new List<Vector3>();
        public readonly List<Vector3> fullReversedVectorPath = new List<Vector3>();
        public readonly List<GraphNode> fullReversedNodePath = new List<GraphNode>();
        public float totalCost;
    }

    [Header("Player Path Limits")]
    [Tooltip("Maximum number of nearest main entries on the player's current platform used to originate paths.")]
    [Range(1, 2)]
    public int maxMainEntries = 2;

    [Tooltip("Maximum total platform entries allowed on any single path from the player to an enemy (MainEntry + at most 1 linked/sub-entry = 2).")]
    [Range(1, 2)]
    public int maxEntriesPerPath = 2;

    [Header("A* Segment Refresh")]
    [Tooltip("Minimum seconds between A* segment recalculations when endpoints move continuously.")]
    [Min(0.05f)]
    public float repathInterval = 0.25f;

    [Tooltip("World-space movement threshold required to trigger a new A* segment calculation.")]
    [Min(0.05f)]
    public float endpointMoveThreshold = 0.45f;

    [Header("Gizmos")]
    [Tooltip("Draw all active outward paths from the Player through the 2 nearest platform entries to assigned enemies.")]
    public bool drawPlayerPathsGizmos = true;
    public Color mainEntryZeroColor = new Color(0.15f, 0.95f, 1.0f, 0.95f);
    public Color mainEntryOneColor = new Color(1.0f, 0.72f, 0.15f, 0.95f);

    Seeker playerSeeker;
    BoxCollider playerBox;
    PlayerTargetPoints targetPoints;

    readonly Dictionary<int, SegmentPathRecord> trunkSegments = new Dictionary<int, SegmentPathRecord>();
    readonly Dictionary<(int mainEntryIdx, Transform secondTf), SegmentPathRecord> branchSegments =
        new Dictionary<(int mainEntryIdx, Transform secondTf), SegmentPathRecord>();
    readonly Dictionary<EnemyAI, SegmentPathRecord> leafSegments = new Dictionary<EnemyAI, SegmentPathRecord>();
    readonly Dictionary<int, List<PlatformEntries.EntryWaypointStep>> cachedCandidatesByMainEntry =
        new Dictionary<int, List<PlatformEntries.EntryWaypointStep>>();

    readonly List<int> activeMainEntryIndices = new List<int>(2);
    readonly Dictionary<EnemyAI, PlayerAssignedEnemyRoute> activeRoutes = new Dictionary<EnemyAI, PlayerAssignedEnemyRoute>();
    readonly List<PlayerAssignedEnemyRoute> activeRouteList = new List<PlayerAssignedEnemyRoute>();

    PlatformEntries trackedPlayerPlatform;
    bool completedSegmentSinceLastPush;

    public IReadOnlyList<int> ActiveMainEntryIndices => activeMainEntryIndices;
    public IReadOnlyList<PlayerAssignedEnemyRoute> ActiveRoutes => activeRouteList;
    public bool ConsumeCompletedSegmentFlag()
    {
        if (!completedSegmentSinceLastPush) return false;
        completedSegmentSinceLastPush = false;
        return true;
    }

    public static PlayerPathfinder GetOrCreate(Transform playerTransform)
    {
        if (playerTransform == null) return null;
        var existing = playerTransform.GetComponent<PlayerPathfinder>();
        if (existing != null)
        {
            existing.EnsureComponents();
            return existing;
        }
        var created = playerTransform.gameObject.AddComponent<PlayerPathfinder>();
        created.EnsureComponents();
        return created;
    }

    void Awake()
    {
        EnsureComponents();
    }

    void OnDisable()
    {
        ReleaseAllSegments();
    }

    void OnDestroy()
    {
        ReleaseAllSegments();
    }

    public void EnsureComponents()
    {
        if (playerBox == null) playerBox = GetComponent<BoxCollider>();
        if (targetPoints == null) targetPoints = PlayerTargetPoints.GetOrCreate(transform);

        if (playerSeeker == null)
        {
            playerSeeker = GetComponent<Seeker>();
            if (playerSeeker == null && Application.isPlaying)
            {
                playerSeeker = gameObject.AddComponent<Seeker>();
            }
        }

        if (playerSeeker != null)
        {
            // PlayerPathfinder renders all multi-branch player paths together in OnDrawGizmos
            playerSeeker.drawGizmos = false;
        }
    }

    public Vector3 GetPlayerCenter()
    {
        if (playerBox != null) return playerBox.bounds.center;
        return transform.position;
    }

    Vector3 GetPlayerOriginForEntry(Vector3 entryWorldPos)
    {
        Vector3 center = GetPlayerCenter();
        if (targetPoints == null) return center;

        targetPoints.UpdateTargetPositions();
        PlayerTargetSlot sideSlot = entryWorldPos.x <= center.x ? PlayerTargetSlot.Left : PlayerTargetSlot.Right;
        Transform sideTf = targetPoints.GetTargetTransform(sideSlot);
        return sideTf != null ? sideTf.position : center;
    }

    /// <summary>
    /// Updates the up-to-2 nearest main entries on <paramref name="playerPlatform"/> and refreshes trunk ABPath segments
    /// from the player to each active main entry. Returns true if the selected main entry set changed.
    /// </summary>
    public bool RefreshMainEntriesForPlatform(PlatformEntries playerPlatform)
    {
        EnsureComponents();

        if (playerPlatform != trackedPlayerPlatform)
        {
            ReleaseAllTrunkAndBranchSegments();
            cachedCandidatesByMainEntry.Clear();
            trackedPlayerPlatform = playerPlatform;
        }

        var prevIndices = new List<int>(activeMainEntryIndices);
        activeMainEntryIndices.Clear();

        if (playerPlatform == null || playerPlatform.entries == null || playerPlatform.entries.Count == 0)
        {
            return prevIndices.Count > 0;
        }

        int cappedMain = Mathf.Clamp(maxMainEntries, 1, 2);
        Vector3 playerCenter = GetPlayerCenter();
        playerPlatform.SelectNearestMainEntriesForPlayer(playerCenter, cappedMain, activeMainEntryIndices);

        for (int s = 0; s < activeMainEntryIndices.Count; s++)
        {
            int entryIdx = activeMainEntryIndices[s];
            if (entryIdx < 0 || entryIdx >= playerPlatform.entries.Count) continue;
            Transform entryTf = playerPlatform.entries[entryIdx];
            if (entryTf == null) continue;

            Vector3 origin = GetPlayerOriginForEntry(entryTf.position);
            SegmentPathRecord trunkRec = GetOrCreateTrunkRecord(entryIdx);
            RequestOrRefreshSegment(trunkRec, origin, entryTf.position, true);

            if (!cachedCandidatesByMainEntry.TryGetValue(entryIdx, out List<PlatformEntries.EntryWaypointStep> candidates))
            {
                candidates = new List<PlatformEntries.EntryWaypointStep>();
                cachedCandidatesByMainEntry[entryIdx] = candidates;
            }
            playerPlatform.CollectOneHopApproachCandidates(entryIdx, candidates);

            if (maxEntriesPerPath >= 2)
            {
                for (int c = 0; c < candidates.Count; c++)
                {
                    Transform candTf = candidates[c].target;
                    if (candTf == null) continue;
                    SegmentPathRecord branchRec = GetOrCreateBranchRecord(entryIdx, candTf);
                    RequestOrRefreshSegment(branchRec, entryTf.position, candTf.position, false);
                }
            }
        }

        if (prevIndices.Count != activeMainEntryIndices.Count)
            return true;
        for (int i = 0; i < prevIndices.Count; i++)
        {
            if (prevIndices[i] != activeMainEntryIndices[i])
                return true;
        }
        return false;
    }

    /// <summary>
    /// Evaluates the shortest 1-or-2-entry path cost from the player through <paramref name="mainEntryIndex"/>
    /// to <paramref name="enemy"/>, outputting whether an optional 2nd entry is used.
    /// </summary>
    public float EvaluateBestRouteOption(
        PlatformEntries playerPlatform,
        int mainEntryIndex,
        EnemyAI enemy,
        PlatformEntries enemyCurrentPlatform,
        out bool useSecondEntry,
        out PlatformEntries.EntryWaypointStep chosenSecondEntry)
    {
        useSecondEntry = false;
        chosenSecondEntry = default;

        if (playerPlatform == null || enemy == null ||
            playerPlatform.entries == null || mainEntryIndex < 0 || mainEntryIndex >= playerPlatform.entries.Count)
        {
            return float.MaxValue;
        }

        Transform mainEntryTf = playerPlatform.entries[mainEntryIndex];
        if (mainEntryTf == null) return float.MaxValue;

        Vector3 playerOrigin = GetPlayerOriginForEntry(mainEntryTf.position);
        Vector3 mainPos = mainEntryTf.position;
        Vector3 enemyPos = enemy.transform.position;

        float trunkCost = GetSegmentCostOrDistance(trunkSegments.TryGetValue(mainEntryIndex, out var tRec) ? tRec : null, playerOrigin, mainPos);
        float directLeafCost = Vector2.Distance(mainPos, enemyPos);

        // If maxEntriesPerPath == 1 or the enemy is already right at the main entry, connect MainEntry -> Enemy directly (1 entry)
        if (maxEntriesPerPath < 2 || directLeafCost <= Mathf.Max(1.25f, enemy.entryReachDistance * 1.25f))
        {
            return trunkCost + directLeafCost;
        }

        if (!cachedCandidatesByMainEntry.TryGetValue(mainEntryIndex, out List<PlatformEntries.EntryWaypointStep> candidates) ||
            candidates == null)
        {
            candidates = new List<PlatformEntries.EntryWaypointStep>();
            playerPlatform.CollectOneHopApproachCandidates(mainEntryIndex, candidates);
            cachedCandidatesByMainEntry[mainEntryIndex] = candidates;
        }

        if (candidates.Count == 0)
        {
            return trunkCost + directLeafCost;
        }

        int bestTier = int.MaxValue;
        float bestSubTotal = float.MaxValue;
        PlatformEntries.EntryWaypointStep bestStep = default;
        bool foundValidCandidate = false;

        for (int i = 0; i < candidates.Count; i++)
        {
            PlatformEntries.EntryWaypointStep cand = candidates[i];
            if (cand.target == null) continue;

            Vector3 candPos = cand.target.position;
            SegmentPathRecord bRec = branchSegments.TryGetValue((mainEntryIndex, cand.target), out var br) ? br : null;
            float branchCost = GetSegmentCostOrDistance(bRec, mainPos, candPos);
            float candToEnemyCost = Vector2.Distance(candPos, enemyPos);
            float subTotal = branchCost + candToEnemyCost;

            bool onEnemyPlatform = enemyCurrentPlatform != null && cand.ownerPlatform == enemyCurrentPlatform && cand.isPlatformMainEntry;
            bool isLocalLeadIn = !cand.isPlatformMainEntry && cand.ownerPlatform == playerPlatform;

            int tier;
            if (onEnemyPlatform)
            {
                tier = 0;
            }
            else if (isLocalLeadIn)
            {
                tier = 1;
            }
            else if (subTotal <= directLeafCost * 1.65f)
            {
                tier = 2;
            }
            else
            {
                // Unrelated branch pointing away from this enemy: prefer 1-entry direct connection unless another candidate fits
                continue;
            }

            if (tier < bestTier || (tier == bestTier && subTotal < bestSubTotal))
            {
                bestTier = tier;
                bestSubTotal = subTotal;
                bestStep = cand;
                foundValidCandidate = true;
            }
        }

        if (foundValidCandidate)
        {
            useSecondEntry = true;
            chosenSecondEntry = bestStep;
            return trunkCost + bestSubTotal;
        }

        return trunkCost + directLeafCost;
    }

    /// <summary>
    /// Builds (or refreshes) the player-drawn A* path for <paramref name="enemy"/> through its assigned
    /// main entry (and optional 2nd entry, max 2 entries total), reverses it, and applies it to <paramref name="enemy"/>.
    /// </summary>
    public void BuildAndApplyRouteForEnemy(
        EnemyAI enemy,
        PlatformEntries playerPlatform,
        int mainEntrySlotOrder,
        int mainEntryIndex,
        bool useSecondEntry,
        PlatformEntries.EntryWaypointStep secondEntry)
    {
        if (enemy == null || playerPlatform == null ||
            playerPlatform.entries == null || mainEntryIndex < 0 || mainEntryIndex >= playerPlatform.entries.Count)
        {
            return;
        }

        Transform mainEntryTf = playerPlatform.entries[mainEntryIndex];
        if (mainEntryTf == null) return;

        Vector3 playerOrigin = GetPlayerOriginForEntry(mainEntryTf.position);
        Vector3 mainPos = mainEntryTf.position;
        Vector3 enemyPos = enemy.transform.position;

        SegmentPathRecord trunkRec = GetOrCreateTrunkRecord(mainEntryIndex);
        RequestOrRefreshSegment(trunkRec, playerOrigin, mainPos, true);

        SegmentPathRecord branchRec = null;
        Vector3 terminalEntryPos = mainPos;
        if (useSecondEntry && maxEntriesPerPath >= 2 && secondEntry.target != null)
        {
            terminalEntryPos = secondEntry.target.position;
            branchRec = GetOrCreateBranchRecord(mainEntryIndex, secondEntry.target);
            RequestOrRefreshSegment(branchRec, mainPos, terminalEntryPos, false);
        }
        else
        {
            useSecondEntry = false;
        }

        SegmentPathRecord leafRec = GetOrCreateLeafRecord(enemy);
        RequestOrRefreshSegment(leafRec, terminalEntryPos, enemyPos, false);

        if (!activeRoutes.TryGetValue(enemy, out PlayerAssignedEnemyRoute route))
        {
            route = new PlayerAssignedEnemyRoute { enemy = enemy };
            activeRoutes[enemy] = route;
        }

        route.playerPlatform = playerPlatform;
        route.mainEntrySlotOrder = mainEntrySlotOrder;
        route.mainEntryIndex = mainEntryIndex;
        route.mainEntryTransform = mainEntryTf;
        route.hasSecondEntry = useSecondEntry;
        route.secondEntryStep = secondEntry;

        route.reversedEntrySteps.Clear();
        if (useSecondEntry && secondEntry.target != null)
        {
            route.reversedEntrySteps.Add(secondEntry);
        }
        route.reversedEntrySteps.Add(new PlatformEntries.EntryWaypointStep
        {
            target = mainEntryTf,
            ownerPlatform = playerPlatform,
            isPlatformMainEntry = true
        });

        IReadOnlyList<Vector3> trunkPts = GetSegmentPointsOrFallback(trunkRec, playerOrigin, mainPos);
        IReadOnlyList<GraphNode> trunkNodes = trunkRec.cachedNodePath;

        IReadOnlyList<Vector3> branchPts = useSecondEntry
            ? GetSegmentPointsOrFallback(branchRec, mainPos, terminalEntryPos)
            : null;
        IReadOnlyList<GraphNode> branchNodes = useSecondEntry ? branchRec.cachedNodePath : null;

        IReadOnlyList<Vector3> leafPts = GetSegmentPointsOrFallback(leafRec, terminalEntryPos, enemyPos);
        IReadOnlyList<GraphNode> leafNodes = leafRec.cachedNodePath;

        ReverseAndStitchSegments(
            trunkPts,
            trunkNodes,
            branchPts,
            branchNodes,
            leafPts,
            leafNodes,
            useSecondEntry,
            route.forwardVectorPath,
            route.reversedStepVectorPaths,
            route.reversedFinalApproachVectorPath,
            route.fullReversedVectorPath,
            route.fullReversedNodePath);

        float trunkLen = GetSegmentCostOrDistance(trunkRec, playerOrigin, mainPos);
        float branchLen = useSecondEntry ? GetSegmentCostOrDistance(branchRec, mainPos, terminalEntryPos) : 0f;
        float leafLen = GetSegmentCostOrDistance(leafRec, terminalEntryPos, enemyPos);
        route.totalCost = trunkLen + branchLen + leafLen;

        if (!activeRouteList.Contains(route))
        {
            activeRouteList.Add(route);
        }

        enemy.ApplyPlayerAssignedRoute(
            playerPlatform,
            mainEntryIndex,
            route.reversedEntrySteps,
            route.reversedStepVectorPaths,
            route.fullReversedVectorPath,
            route.fullReversedNodePath);
    }

    public void ClearEnemyRoute(EnemyAI enemy)
    {
        if (enemy == null) return;
        if (activeRoutes.TryGetValue(enemy, out PlayerAssignedEnemyRoute route))
        {
            activeRouteList.Remove(route);
            activeRoutes.Remove(enemy);
        }
        if (leafSegments.TryGetValue(enemy, out SegmentPathRecord rec))
        {
            ReleaseSegmentRecord(rec);
            leafSegments.Remove(enemy);
        }
    }

    public void PruneInactiveEnemies(HashSet<EnemyAI> activeOffPlatformSet)
    {
        for (int i = activeRouteList.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = activeRouteList[i].enemy;
            if (ai == null || activeOffPlatformSet == null || !activeOffPlatformSet.Contains(ai))
            {
                if (ai != null)
                {
                    activeRoutes.Remove(ai);
                    if (leafSegments.TryGetValue(ai, out SegmentPathRecord rec))
                    {
                        ReleaseSegmentRecord(rec);
                        leafSegments.Remove(ai);
                    }
                }
                activeRouteList.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Pure helper that stitches the Player's outward segments (<c>Trunk -&gt; [Branch] -&gt; Leaf</c>) into a forward
    /// visualization polyline AND reverses each segment so the Enemy follows <c>Enemy -&gt; [SecondEntry] -&gt; MainEntry -&gt; Player</c>.
    /// </summary>
    public static void ReverseAndStitchSegments(
        IReadOnlyList<Vector3> trunkPts,
        IReadOnlyList<GraphNode> trunkNodes,
        IReadOnlyList<Vector3> branchPts,
        IReadOnlyList<GraphNode> branchNodes,
        IReadOnlyList<Vector3> leafPts,
        IReadOnlyList<GraphNode> leafNodes,
        bool hasSecondEntry,
        List<Vector3> outForwardVectorPath,
        List<List<Vector3>> outReversedStepVectorPaths,
        List<Vector3> outReversedFinalApproach,
        List<Vector3> outFullReversedVectorPath,
        List<GraphNode> outFullReversedNodePath)
    {
        outForwardVectorPath?.Clear();
        outReversedFinalApproach?.Clear();
        outFullReversedVectorPath?.Clear();
        outFullReversedNodePath?.Clear();

        if (outReversedStepVectorPaths != null)
        {
            outReversedStepVectorPaths.Clear();
        }

        // 1. Forward path from Player -> MainEntry -> [SecondEntry] -> Enemy
        if (outForwardVectorPath != null)
        {
            AppendPointsDeduplicated(outForwardVectorPath, trunkPts, false);
            if (hasSecondEntry && branchPts != null)
                AppendPointsDeduplicated(outForwardVectorPath, branchPts, false);
            AppendPointsDeduplicated(outForwardVectorPath, leafPts, false);
        }

        // 2. Per-step reversed A* vectorPaths for the enemy's max-2 entry steps
        if (outReversedStepVectorPaths != null)
        {
            var firstStepPts = new List<Vector3>();
            AppendPointsDeduplicated(firstStepPts, leafPts, true); // Enemy -> SecondEntry (or MainEntry if 1 entry)
            outReversedStepVectorPaths.Add(firstStepPts);

            if (hasSecondEntry && branchPts != null)
            {
                var secondStepPts = new List<Vector3>();
                AppendPointsDeduplicated(secondStepPts, branchPts, true); // SecondEntry -> MainEntry
                outReversedStepVectorPaths.Add(secondStepPts);
            }
        }

        // 3. Reversed trunk path (MainEntry -> PlayerOrigin)
        if (outReversedFinalApproach != null)
        {
            AppendPointsDeduplicated(outReversedFinalApproach, trunkPts, true);
        }

        // 4. Full reversed vector & node path (Enemy -> ... -> PlayerOrigin)
        if (outFullReversedVectorPath != null)
        {
            AppendPointsDeduplicated(outFullReversedVectorPath, leafPts, true);
            if (hasSecondEntry && branchPts != null)
                AppendPointsDeduplicated(outFullReversedVectorPath, branchPts, true);
            AppendPointsDeduplicated(outFullReversedVectorPath, trunkPts, true);
        }

        if (outFullReversedNodePath != null)
        {
            AppendNodesDeduplicated(outFullReversedNodePath, leafNodes, true);
            if (hasSecondEntry && branchNodes != null)
                AppendNodesDeduplicated(outFullReversedNodePath, branchNodes, true);
            AppendNodesDeduplicated(outFullReversedNodePath, trunkNodes, true);
        }
    }

    /// <summary>
    /// Pure deterministic solver that distributes enemies across the active main entries (1 or 2)
    /// in strictly even order (<c>|count[0] - count[1]| &lt;= 1</c>), pairing closest enemy-entry pairs
    /// while preserving non-imbalanced existing assignments when <paramref name="preserveExisting"/> is true.
    /// </summary>
    public static void AssignEnemiesEvenlyToMainEntries(
        int mainEntrySlotCount,
        int enemyCount,
        float[,] costMatrix,
        int[] enemyOrderTieBreak,
        int[] existingAssignedSlots,
        bool preserveExisting,
        int[] outAssignedSlots)
    {
        if (outAssignedSlots == null || enemyCount <= 0) return;

        for (int i = 0; i < enemyCount; i++)
        {
            outAssignedSlots[i] = -1;
        }

        if (mainEntrySlotCount <= 0) return;

        var slotCounts = new int[mainEntrySlotCount];
        int unassigned = enemyCount;

        if (preserveExisting && existingAssignedSlots != null && existingAssignedSlots.Length >= enemyCount)
        {
            int maxAllowedPerSlot = Mathf.CeilToInt(enemyCount / (float)mainEntrySlotCount);

            // Sort indices so closest enemies keep their preserved slot first if a slot exceeds maxAllowedPerSlot
            var preservedOrder = new List<int>(enemyCount);
            for (int i = 0; i < enemyCount; i++) preservedOrder.Add(i);
            preservedOrder.Sort((a, b) =>
            {
                int sa = existingAssignedSlots[a];
                int sb = existingAssignedSlots[b];
                float ca = (sa >= 0 && sa < mainEntrySlotCount && costMatrix != null) ? costMatrix[a, sa] : float.MaxValue;
                float cb = (sb >= 0 && sb < mainEntrySlotCount && costMatrix != null) ? costMatrix[b, sb] : float.MaxValue;
                int cmp = ca.CompareTo(cb);
                if (cmp != 0) return cmp;
                int oa = enemyOrderTieBreak != null && a < enemyOrderTieBreak.Length ? enemyOrderTieBreak[a] : a;
                int ob = enemyOrderTieBreak != null && b < enemyOrderTieBreak.Length ? enemyOrderTieBreak[b] : b;
                return oa.CompareTo(ob);
            });

            for (int k = 0; k < preservedOrder.Count; k++)
            {
                int idx = preservedOrder[k];
                int prevSlot = existingAssignedSlots[idx];
                if (prevSlot >= 0 && prevSlot < mainEntrySlotCount &&
                    slotCounts[prevSlot] < maxAllowedPerSlot &&
                    (costMatrix == null || costMatrix[idx, prevSlot] < float.MaxValue))
                {
                    outAssignedSlots[idx] = prevSlot;
                    slotCounts[prevSlot]++;
                    unassigned--;
                }
            }
        }

        while (unassigned > 0)
        {
            int minReachableCount = int.MaxValue;
            for (int s = 0; s < mainEntrySlotCount; s++)
            {
                bool anyReachable = false;
                for (int i = 0; i < enemyCount; i++)
                {
                    if (outAssignedSlots[i] >= 0) continue;
                    float c = costMatrix != null ? costMatrix[i, s] : 0f;
                    if (c < float.MaxValue)
                    {
                        anyReachable = true;
                        break;
                    }
                }
                if (anyReachable && slotCounts[s] < minReachableCount)
                {
                    minReachableCount = slotCounts[s];
                }
            }

            bool fallbackUnreachable = minReachableCount == int.MaxValue;
            if (fallbackUnreachable)
            {
                for (int s = 0; s < mainEntrySlotCount; s++)
                {
                    if (slotCounts[s] < minReachableCount)
                        minReachableCount = slotCounts[s];
                }
            }

            int bestEnemy = -1;
            int bestSlot = -1;
            float bestCost = float.MaxValue;

            for (int i = 0; i < enemyCount; i++)
            {
                if (outAssignedSlots[i] >= 0) continue;
                int orderI = enemyOrderTieBreak != null && i < enemyOrderTieBreak.Length ? enemyOrderTieBreak[i] : i;

                for (int s = 0; s < mainEntrySlotCount; s++)
                {
                    if (slotCounts[s] != minReachableCount) continue;

                    float c = (!fallbackUnreachable && costMatrix != null) ? costMatrix[i, s] : 0f;
                    if (!fallbackUnreachable && c >= float.MaxValue) continue;

                    int orderBest = (bestEnemy >= 0 && enemyOrderTieBreak != null && bestEnemy < enemyOrderTieBreak.Length)
                        ? enemyOrderTieBreak[bestEnemy]
                        : bestEnemy;

                    bool better = c < bestCost - 0.001f ||
                        (Mathf.Abs(c - bestCost) <= 0.001f &&
                         (bestEnemy < 0 || orderI < orderBest || (orderI == orderBest && s < bestSlot)));

                    if (better)
                    {
                        bestCost = c;
                        bestEnemy = i;
                        bestSlot = s;
                    }
                }
            }

            if (bestEnemy < 0 || bestSlot < 0)
                break;

            outAssignedSlots[bestEnemy] = bestSlot;
            slotCounts[bestSlot]++;
            unassigned--;
        }
    }

    static void AppendPointsDeduplicated(List<Vector3> dest, IReadOnlyList<Vector3> src, bool reverse)
    {
        if (dest == null || src == null || src.Count == 0) return;

        if (!reverse)
        {
            for (int i = 0; i < src.Count; i++)
            {
                Vector3 pt = src[i];
                if (dest.Count == 0 || (dest[dest.Count - 1] - pt).sqrMagnitude > 0.0004f)
                    dest.Add(pt);
            }
        }
        else
        {
            for (int i = src.Count - 1; i >= 0; i--)
            {
                Vector3 pt = src[i];
                if (dest.Count == 0 || (dest[dest.Count - 1] - pt).sqrMagnitude > 0.0004f)
                    dest.Add(pt);
            }
        }
    }

    static void AppendNodesDeduplicated(List<GraphNode> dest, IReadOnlyList<GraphNode> src, bool reverse)
    {
        if (dest == null || src == null || src.Count == 0) return;

        if (!reverse)
        {
            for (int i = 0; i < src.Count; i++)
            {
                GraphNode n = src[i];
                if (n == null) continue;
                if (dest.Count == 0 || dest[dest.Count - 1] != n)
                    dest.Add(n);
            }
        }
        else
        {
            for (int i = src.Count - 1; i >= 0; i--)
            {
                GraphNode n = src[i];
                if (n == null) continue;
                if (dest.Count == 0 || dest[dest.Count - 1] != n)
                    dest.Add(n);
            }
        }
    }

    SegmentPathRecord GetOrCreateTrunkRecord(int mainEntryIdx)
    {
        if (!trunkSegments.TryGetValue(mainEntryIdx, out SegmentPathRecord rec))
        {
            rec = new SegmentPathRecord();
            trunkSegments[mainEntryIdx] = rec;
        }
        return rec;
    }

    SegmentPathRecord GetOrCreateBranchRecord(int mainEntryIdx, Transform secondTf)
    {
        var key = (mainEntryIdx, secondTf);
        if (!branchSegments.TryGetValue(key, out SegmentPathRecord rec))
        {
            rec = new SegmentPathRecord();
            branchSegments[key] = rec;
        }
        return rec;
    }

    SegmentPathRecord GetOrCreateLeafRecord(EnemyAI enemy)
    {
        if (!leafSegments.TryGetValue(enemy, out SegmentPathRecord rec))
        {
            rec = new SegmentPathRecord();
            leafSegments[enemy] = rec;
        }
        return rec;
    }

    void RequestOrRefreshSegment(SegmentPathRecord rec, Vector3 start, Vector3 end, bool blockOppositePlayerSide)
    {
        if (rec == null) return;

        if (AstarPath.active == null || !Application.isPlaying)
        {
            rec.requestedStart = start;
            rec.requestedEnd = end;
            rec.hasEverRequested = true;
            rec.cachedVectorPath.Clear();
            rec.cachedVectorPath.Add(start);
            if ((end - start).sqrMagnitude > 0.0004f)
                rec.cachedVectorPath.Add(end);
            rec.cachedNodePath.Clear();
            rec.cachedLength = Vector2.Distance(start, end);
            return;
        }

        // Wait for any in-flight calculation on this record to finish rather than thrashing cancellations
        if (rec.pendingPath != null && !rec.pendingPath.IsDone())
            return;

        float thresholdSq = endpointMoveThreshold * endpointMoveThreshold;
        bool endpointsMoved = !rec.hasEverRequested ||
            (rec.requestedStart - start).sqrMagnitude > thresholdSq ||
            (rec.requestedEnd - end).sqrMagnitude > thresholdSq;

        if (!endpointsMoved) return;

        if (rec.hasEverRequested && Time.time - rec.lastRequestTime < repathInterval)
            return;

        rec.requestedStart = start;
        rec.requestedEnd = end;
        rec.lastRequestTime = Time.time;
        rec.hasEverRequested = true;

        ABPath ab = ABPath.Construct(start, end, p => OnSegmentPathComplete(rec, p));
        if (playerSeeker != null)
        {
            ab.nnConstraint.graphMask = playerSeeker.graphMask;
            ab.enabledTags = playerSeeker.traversableTags;
            ab.tagPenalties = playerSeeker.tagPenalties;
        }

        if (blockOppositePlayerSide && playerBox != null)
        {
            var provider = new PlayerOriginTraversalProvider();
            provider.Configure(playerBox.bounds, start);
            ab.traversalProvider = provider;
        }

        rec.pendingPath = ab;
        AstarPath.StartPath(ab);
    }

    void OnSegmentPathComplete(SegmentPathRecord rec, Path p)
    {
        ABPath ab = p as ABPath;
        if (rec == null || ab == null) return;

        if (rec.pendingPath == ab)
        {
            rec.pendingPath = null;
        }

        if (this == null || !isActiveAndEnabled)
        {
            ab.Claim(this);
            ab.Release(this, true);
            return;
        }

        ab.Claim(this);

        if (!ab.error)
        {
            if (playerSeeker != null)
            {
                playerSeeker.PostProcess(ab);
            }

            rec.cachedVectorPath.Clear();
            if (ab.vectorPath != null && ab.vectorPath.Count > 0)
            {
                rec.cachedVectorPath.AddRange(ab.vectorPath);
            }
            else
            {
                rec.cachedVectorPath.Add(rec.requestedStart);
                rec.cachedVectorPath.Add(rec.requestedEnd);
            }

            rec.cachedNodePath.Clear();
            if (ab.path != null && ab.path.Count > 0)
            {
                rec.cachedNodePath.AddRange(ab.path);
            }

            rec.cachedLength = ComputePolylineLength2D(rec.cachedVectorPath);
            completedSegmentSinceLastPush = true;
        }

        if (rec.completedPath != null)
        {
            rec.completedPath.Release(this, true);
        }
        rec.completedPath = ab;
    }

    static IReadOnlyList<Vector3> GetSegmentPointsOrFallback(SegmentPathRecord rec, Vector3 start, Vector3 end)
    {
        if (rec != null && rec.cachedVectorPath.Count >= 2)
        {
            return rec.cachedVectorPath;
        }
        return new List<Vector3>(2) { start, end };
    }

    static float GetSegmentCostOrDistance(SegmentPathRecord rec, Vector3 start, Vector3 end)
    {
        if (rec != null && rec.cachedLength >= 0f)
            return rec.cachedLength;
        return Vector2.Distance(start, end);
    }

    static float ComputePolylineLength2D(IReadOnlyList<Vector3> pts)
    {
        if (pts == null || pts.Count < 2) return 0f;
        float sum = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            sum += Vector2.Distance(pts[i], pts[i + 1]);
        }
        return sum;
    }

    void ReleaseSegmentRecord(SegmentPathRecord rec)
    {
        if (rec == null) return;
        rec.pendingPath = null;
        if (rec.completedPath != null)
        {
            rec.completedPath.Release(this, true);
            rec.completedPath = null;
        }
        rec.cachedVectorPath.Clear();
        rec.cachedNodePath.Clear();
        rec.cachedLength = -1f;
        rec.hasEverRequested = false;
    }

    void ReleaseAllTrunkAndBranchSegments()
    {
        foreach (var kvp in trunkSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        trunkSegments.Clear();

        foreach (var kvp in branchSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        branchSegments.Clear();
    }

    void ReleaseAllSegments()
    {
        ReleaseAllTrunkAndBranchSegments();
        foreach (var kvp in leafSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        leafSegments.Clear();
        activeRoutes.Clear();
        activeRouteList.Clear();
    }

    void OnDrawGizmos()
    {
        if (!drawPlayerPathsGizmos) return;

        // 1. Draw the Player's trunk paths to the up-to-2 active main entries even if 0 off-platform enemies exist yet
        if (trackedPlayerPlatform != null && trackedPlayerPlatform.entries != null)
        {
            for (int s = 0; s < activeMainEntryIndices.Count; s++)
            {
                int entryIdx = activeMainEntryIndices[s];
                if (entryIdx < 0 || entryIdx >= trackedPlayerPlatform.entries.Count) continue;
                Transform entryTf = trackedPlayerPlatform.entries[entryIdx];
                if (entryTf == null) continue;

                Color trunkColor = s == 0 ? mainEntryZeroColor : mainEntryOneColor;
                Vector3 origin = GetPlayerOriginForEntry(entryTf.position);
                IReadOnlyList<Vector3> pts = trunkSegments.TryGetValue(entryIdx, out var rec)
                    ? GetSegmentPointsOrFallback(rec, origin, entryTf.position)
                    : new List<Vector3>(2) { origin, entryTf.position };

                DrawPolylineWithArrows(pts, trunkColor);
                Gizmos.color = trunkColor;
                Gizmos.DrawWireSphere(entryTf.position, 0.42f);
            }
        }

        // 2. Draw full outward Player -> Entry_1 -> [Entry_2] -> Enemy paths color-coded by assigned main entry
        for (int i = 0; i < activeRouteList.Count; i++)
        {
            PlayerAssignedEnemyRoute route = activeRouteList[i];
            if (route == null || route.enemy == null || !route.enemy.IsActiveForCoordination) continue;

            Color c = route.mainEntrySlotOrder == 0 ? mainEntryZeroColor : mainEntryOneColor;
            DrawPolylineWithArrows(route.forwardVectorPath, c);

            if (route.hasSecondEntry && route.secondEntryStep.target != null)
            {
                Gizmos.color = c;
                Gizmos.DrawWireCube(route.secondEntryStep.target.position, Vector3.one * 0.36f);
            }
        }
    }

    static void DrawPolylineWithArrows(IReadOnlyList<Vector3> pts, Color color)
    {
        if (pts == null || pts.Count < 2) return;
        Gizmos.color = color;

        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector3 a = pts[i];
            Vector3 b = pts[i + 1];
            Gizmos.DrawLine(a, b);
        }

        // Draw a directional arrowhead near the midpoint of the polyline showing Player -> Enemy direction
        int midIdx = pts.Count / 2;
        Vector3 from = pts[Mathf.Max(0, midIdx - 1)];
        Vector3 to = pts[Mathf.Min(pts.Count - 1, midIdx)];
        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len > 0.08f)
        {
            Vector3 fwd = dir / len;
            Vector3 perp = new Vector3(-fwd.y, fwd.x, 0f);
            float head = Mathf.Min(0.3f, len * 0.4f);
            Vector3 tip = Vector3.Lerp(from, to, 0.65f);
            Gizmos.DrawLine(tip, tip - fwd * head + perp * (head * 0.55f));
            Gizmos.DrawLine(tip, tip - fwd * head - perp * (head * 0.55f));
        }
    }
}
