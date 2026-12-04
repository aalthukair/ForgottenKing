using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Player-originated pathfinding component:
/// 1. Starts from the Player and computes A* (<see cref="ABPath"/>) trunk paths to the 1 or 2 nearest flanking
///    main entries on the platform the player is currently standing on.
/// 2. Expands all distinct loopless outward entry sequences across the <see cref="PlatformEntries"/> graph from each
///    active main entry, caching A* segments along every entry-to-entry graph edge and to each assigned enemy.
/// 3. Distributes enemies evenly BOTH across the 2 active main entries AND across the available entry sequences
///    under each main entry (<c>|count_i - count_j| &lt;= 1</c>).
/// 4. Evaluates whether the line from the player to the active main entries crosses an enemy's hitbox before reaching
///    the entry (allowing only those enemies to engage the player directly).
/// 5. Draws color-coded outward paths in Scene/Game Gizmos and pushes reversed A* + entry sequences to <see cref="EnemyAI"/>.
/// </summary>
[AddComponentMenu("ForgottenKing/Player Pathfinder")]
public class PlayerPathfinder : MonoBehaviour
{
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
    /// Snapshot of a single outward path drawn from the Player through an entry sequence to an assigned Enemy,
    /// along with the reversed entry sequence + A* waypoint data pushed to that <see cref="EnemyAI"/>.
    /// </summary>
    public class PlayerAssignedEnemyRoute
    {
        public EnemyAI enemy;
        public PlatformEntries playerPlatform;
        public int mainEntrySlotOrder; // 0 or 1 among the player's active main entries
        public int mainEntryIndex;
        public int sequenceIndex;      // Index of the chosen outward sequence under mainEntryIndex
        public Transform mainEntryTransform;

        public readonly List<PlatformEntries.EntryWaypointStep> forwardEntrySteps = new List<PlatformEntries.EntryWaypointStep>();
        public readonly List<Vector3> forwardVectorPath = new List<Vector3>();
        public readonly List<PlatformEntries.EntryWaypointStep> reversedEntrySteps = new List<PlatformEntries.EntryWaypointStep>();
        public readonly List<List<Vector3>> reversedStepVectorPaths = new List<List<Vector3>>();
        public readonly List<Vector3> reversedFinalApproachVectorPath = new List<Vector3>();
        public readonly List<Vector3> fullReversedVectorPath = new List<Vector3>();
        public readonly List<GraphNode> fullReversedNodePath = new List<GraphNode>();
        public float totalCost;
    }

    [Header("Player Path Limits")]
    [Tooltip("Maximum number of nearest main entries on the player's current platform used to originate paths (1 or 2).")]
    [Range(1, 2)]
    public int maxMainEntries = 2;

    [Tooltip("Maximum distinct outward entry sequences enumerated per main entry across the PlatformEntries graph.")]
    [Range(2, 32)]
    public int maxSequencesPerMainEntry = 24;

    [Tooltip("Maximum number of platform entry steps allowed in a single loopless outward sequence.")]
    [Range(2, 12)]
    public int maxSequenceDepth = 8;

    [Header("A* Segment Refresh")]
    [Tooltip("Minimum seconds between A* segment recalculations when endpoints move continuously.")]
    [Min(0.05f)]
    public float repathInterval = 0.25f;

    [Tooltip("World-space movement threshold required to trigger a new A* segment calculation.")]
    [Min(0.05f)]
    public float endpointMoveThreshold = 0.45f;

    [Header("Gizmos")]
    [Tooltip("Draw all active outward paths from the Player through the entries graph to assigned enemies.")]
    public bool drawPlayerPathsGizmos = true;
    public Color mainEntryZeroColor = new Color(0.15f, 0.95f, 1.0f, 0.95f);
    public Color mainEntryOneColor = new Color(1.0f, 0.72f, 0.15f, 0.95f);

    Seeker playerSeeker;
    BoxCollider playerBox;
    PlayerTargetPoints targetPoints;

    readonly Dictionary<int, SegmentPathRecord> trunkSegments = new Dictionary<int, SegmentPathRecord>();
    readonly Dictionary<(Transform fromTf, Transform toTf), SegmentPathRecord> edgeSegments =
        new Dictionary<(Transform fromTf, Transform toTf), SegmentPathRecord>();
    readonly Dictionary<EnemyAI, SegmentPathRecord> leafSegments = new Dictionary<EnemyAI, SegmentPathRecord>();
    readonly Dictionary<int, List<List<PlatformEntries.EntryWaypointStep>>> cachedSequencesByMainEntry =
        new Dictionary<int, List<List<PlatformEntries.EntryWaypointStep>>>();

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
            playerSeeker.drawGizmos = false;
        }
    }

    public Vector3 GetPlayerCenter()
    {
        if (playerBox != null) return playerBox.bounds.center;
        return transform.position;
    }

    public float GetPlayerFeetY()
    {
        if (playerBox != null) return playerBox.bounds.min.y;
        return transform.position.y;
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
    /// Updates the up-to-2 nearest flanking main entries on <paramref name="playerPlatform"/>, enumerates all
    /// loopless outward entry sequences across the <see cref="PlatformEntries"/> graph, and pre-warms A* segments.
    /// Returns true if the selected main entry indices changed.
    /// </summary>
    public bool RefreshMainEntriesForPlatform(PlatformEntries playerPlatform)
    {
        EnsureComponents();

        if (playerPlatform != trackedPlayerPlatform)
        {
            ReleaseAllTrunkAndEdgeSegments();
            cachedSequencesByMainEntry.Clear();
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

            if (!cachedSequencesByMainEntry.TryGetValue(entryIdx, out List<List<PlatformEntries.EntryWaypointStep>> seqList))
            {
                seqList = new List<List<PlatformEntries.EntryWaypointStep>>();
                cachedSequencesByMainEntry[entryIdx] = seqList;
            }

            playerPlatform.EnumerateOutwardEntrySequences(
                entryIdx,
                Mathf.Max(2, maxSequencesPerMainEntry),
                Mathf.Max(2, maxSequenceDepth),
                seqList);

            // Pre-request static entry-to-entry A* graph edges along all enumerated sequences
            for (int q = 0; q < seqList.Count; q++)
            {
                var seq = seqList[q];
                if (seq == null) continue;
                for (int k = 0; k < seq.Count - 1; k++)
                {
                    Transform a = seq[k].target;
                    Transform b = seq[k + 1].target;
                    if (a == null || b == null) continue;
                    SegmentPathRecord edgeRec = GetOrCreateEdgeRecord(a, b);
                    RequestOrRefreshSegment(edgeRec, a.position, b.position, false);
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
    /// Returns the enumerated outward entry sequences starting at <paramref name="mainEntryIndex"/> on <paramref name="playerPlatform"/>.
    /// </summary>
    public IReadOnlyList<List<PlatformEntries.EntryWaypointStep>> GetEnumeratedSequencesForMainEntry(
        PlatformEntries playerPlatform,
        int mainEntryIndex)
    {
        if (playerPlatform == null) return null;
        if (!cachedSequencesByMainEntry.TryGetValue(mainEntryIndex, out var seqList) || seqList == null || seqList.Count == 0)
        {
            seqList = new List<List<PlatformEntries.EntryWaypointStep>>();
            playerPlatform.EnumerateOutwardEntrySequences(
                mainEntryIndex,
                Mathf.Max(2, maxSequencesPerMainEntry),
                Mathf.Max(2, maxSequenceDepth),
                seqList);
            cachedSequencesByMainEntry[mainEntryIndex] = seqList;
        }
        return seqList;
    }

    /// <summary>
    /// Returns true if the line from the player to the active 1 or 2 main entries on <paramref name="playerPlatform"/>
    /// crosses <paramref name="enemy"/>'s hitbox before reaching the entry.
    /// If the enemy is currently mid-traversal on a multi-step route (e.g. climbing an overpass toward the opposite
    /// main entry), only checks the line to that enemy's assigned final main entry so it does not abort mid-overpass.
    /// </summary>
    public bool DoesPlayerToActiveEntriesCrossEnemyHitbox(
        PlatformEntries playerPlatform,
        EnemyAI enemy,
        bool enemyOnSamePlatform)
    {
        if (playerPlatform == null || enemy == null || activeMainEntryIndices.Count == 0 || playerPlatform.entries == null)
            return false;

        Bounds enemyBounds = enemy.WorldHitboxBounds;
        Vector3 playerCenter = GetPlayerCenter();
        float playerFeetY = GetPlayerFeetY();

        bool midMultiStepOverpass =
            enemy.CurrentAssignedPlatform == playerPlatform &&
            enemy.ActiveEntryPath != null &&
            enemy.ActiveEntryPath.Count > 1 &&
            enemy.ActiveEntryStepIndex < enemy.ActiveEntryPath.Count - 1 &&
            enemy.CurrentAssignedEntryIndex >= 0;

        for (int s = 0; s < activeMainEntryIndices.Count; s++)
        {
            int entryIdx = activeMainEntryIndices[s];
            if (midMultiStepOverpass && entryIdx != enemy.CurrentAssignedEntryIndex)
                continue;

            if (entryIdx < 0 || entryIdx >= playerPlatform.entries.Count) continue;
            Transform entryTf = playerPlatform.entries[entryIdx];
            if (entryTf == null) continue;

            if (DoesLineToEntryCrossHitboxBeforeEntry(
                    playerCenter,
                    playerFeetY,
                    entryTf.position,
                    enemyBounds,
                    enemyOnSamePlatform))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Pure geometric test: returns true if the line from <paramref name="playerCenter"/> to <paramref name="entryPos"/>
    /// crosses <paramref name="enemyBounds"/> strictly before reaching <paramref name="entryPos"/>.
    /// </summary>
    public static bool DoesLineToEntryCrossHitboxBeforeEntry(
        Vector3 playerCenter,
        float playerFeetY,
        Vector3 entryPos,
        Bounds enemyBounds,
        bool enemyOnSamePlatform,
        float entryEndpointMargin = 0.25f)
    {
        Vector2 toEntry = new Vector2(entryPos.x - playerCenter.x, entryPos.y - playerCenter.y);
        float len = toEntry.magnitude;
        if (len < 0.05f)
        {
            return enemyOnSamePlatform && Vector2.Distance(playerCenter, enemyBounds.center) <= 1.5f;
        }

        Vector2 dir = toEntry / len;
        Vector2 toEnemyCenter = new Vector2(enemyBounds.center.x - playerCenter.x, enemyBounds.center.y - playerCenter.y);

        // Require the enemy's center to lie strictly before the entry along the Player -> Entry axis
        float proj = Vector2.Dot(toEnemyCenter, dir);
        if (proj >= len - 0.1f || proj < -0.6f)
        {
            // Also verify horizontal projection when on the same platform (since Entry_i may sit elevated above the surface)
            if (!enemyOnSamePlatform)
                return false;

            float dxEntry = entryPos.x - playerCenter.x;
            float absDxEntry = Mathf.Abs(dxEntry);
            if (absDxEntry < 0.05f) return false;

            float horizSign = Mathf.Sign(dxEntry);
            float enemyHorizProj = (enemyBounds.center.x - playerCenter.x) * horizSign;
            if (enemyHorizProj >= absDxEntry - 0.1f || enemyHorizProj < -0.6f)
                return false;
        }
        else if (enemyOnSamePlatform)
        {
            float dxEntry = entryPos.x - playerCenter.x;
            float absDxEntry = Mathf.Abs(dxEntry);
            if (absDxEntry >= 0.05f)
            {
                float horizSign = Mathf.Sign(dxEntry);
                float enemyHorizProj = (enemyBounds.center.x - playerCenter.x) * horizSign;
                if (enemyHorizProj >= absDxEntry - 0.1f || enemyHorizProj < -0.6f)
                    return false;
            }
        }

        float trim = Mathf.Min(entryEndpointMargin, len * 0.25f);
        Vector3 trimmedEnd = Vector3.Lerp(playerCenter, entryPos, (len - trim) / len);

        if (SegmentIntersectsBounds2D(playerCenter, trimmedEnd, enemyBounds, 0.05f))
            return true;

        // When on the same platform, Entry_i gizmo pins may be placed several units above the surface (e.g. +3.5u)
        // above shorter enemies like Slimes; check the platform-level line along enemy torso height as well.
        if (enemyOnSamePlatform && Mathf.Abs(enemyBounds.min.y - playerFeetY) <= 1.75f)
        {
            float checkY = enemyBounds.center.y;
            Vector3 levelStart = new Vector3(playerCenter.x, checkY, playerCenter.z);
            Vector3 levelEnd = new Vector3(trimmedEnd.x, checkY, playerCenter.z);
            if (SegmentIntersectsBounds2D(levelStart, levelEnd, enemyBounds, 0.05f))
                return true;
        }

        return false;
    }

    static bool SegmentIntersectsBounds2D(Vector3 a, Vector3 b, Bounds bounds, float xPad)
    {
        float minX = bounds.min.x - xPad;
        float maxX = bounds.max.x + xPad;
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
    /// Computes the valid sequence costs from <c>(playerPlatform, mainEntryIndex)</c> to <paramref name="enemy"/>
    /// across all enumerated outward sequences <paramref name="sequences"/>, writing <c>float.MaxValue</c> for sequences
    /// that do not connect cleanly to the enemy's platform or that would cross the player's hitbox.
    /// Returns the minimum cost across all valid sequences.
    /// </summary>
    public float EvaluateSequenceCostsForEnemy(
        PlatformEntries playerPlatform,
        int mainEntryIndex,
        IReadOnlyList<List<PlatformEntries.EntryWaypointStep>> sequences,
        EnemyAI enemy,
        PlatformEntries enemyCurrentPlatform,
        EnemyFlankCoordinator coordinator,
        float[] outSequenceCosts)
    {
        if (sequences == null || sequences.Count == 0 || enemy == null || playerPlatform == null || outSequenceCosts == null)
            return float.MaxValue;

        int seqCount = sequences.Count;
        for (int q = 0; q < seqCount; q++)
        {
            outSequenceCosts[q] = float.MaxValue;
        }

        if (playerPlatform.entries == null || mainEntryIndex < 0 || mainEntryIndex >= playerPlatform.entries.Count)
            return float.MaxValue;
        Transform mainEntryTf = playerPlatform.entries[mainEntryIndex];
        if (mainEntryTf == null) return float.MaxValue;

        Vector3 playerOrigin = GetPlayerOriginForEntry(mainEntryTf.position);
        Vector3 mainPos = mainEntryTf.position;
        Vector3 enemyPos = enemy.transform.position;
        bool enemyOnPlayerPlatform = enemyCurrentPlatform != null && enemyCurrentPlatform == playerPlatform;

        float trunkCost = GetSegmentCostOrDistance(
            trunkSegments.TryGetValue(mainEntryIndex, out var tRec) ? tRec : null,
            playerOrigin,
            mainPos);

        float enemyPlatTopY = enemyCurrentPlatform != null ? enemyCurrentPlatform.GetPlatformWorldBounds().max.y : enemy.FeetY;

        bool anyPlatformMatchedNonCrossing = false;
        bool anyNonCrossing = false;
        var rawCosts = new float[seqCount];
        var crossesHitbox = new bool[seqCount];
        var matchesEnemyPlat = new bool[seqCount];

        for (int q = 0; q < seqCount; q++)
        {
            var seq = sequences[q];
            if (seq == null || seq.Count == 0)
            {
                rawCosts[q] = float.MaxValue;
                continue;
            }

            PlatformEntries.EntryWaypointStep terminal = seq[seq.Count - 1];
            if (terminal.target == null)
            {
                rawCosts[q] = float.MaxValue;
                continue;
            }

            // Compute total sequence cost: Trunk + GraphEdges + Terminal-to-Enemy
            float edgesCost = 0f;
            for (int k = 0; k < seq.Count - 1; k++)
            {
                Transform a = seq[k].target;
                Transform b = seq[k + 1].target;
                if (a == null || b == null) continue;
                SegmentPathRecord eRec = edgeSegments.TryGetValue((a, b), out var er) ? er : null;
                edgesCost += GetSegmentCostOrDistance(eRec, a.position, b.position);
            }

            float leafCost = Vector2.Distance(terminal.target.position, enemyPos);
            rawCosts[q] = trunkCost + edgesCost + leafCost;

            bool crosses =
                enemyOnPlayerPlatform &&
                coordinator != null &&
                coordinator.WouldHorizontalWalkCrossPlayerHitbox(enemyPos, terminal.target.position);
            crossesHitbox[q] = crosses;

            bool platMatch;
            if (enemyCurrentPlatform != null)
            {
                bool directOwnerMatch = terminal.ownerPlatform == enemyCurrentPlatform && terminal.isPlatformMainEntry;
                bool subEntryNearSurface =
                    !terminal.isPlatformMainEntry &&
                    Mathf.Abs(terminal.target.position.y - enemyPlatTopY) <= 2.75f &&
                    (!enemyOnPlayerPlatform || terminal.ownerPlatform == playerPlatform);

                platMatch = directOwnerMatch || subEntryNearSurface;
            }
            else
            {
                platMatch = true;
            }
            matchesEnemyPlat[q] = platMatch;

            if (!crosses)
            {
                anyNonCrossing = true;
                if (platMatch)
                {
                    anyPlatformMatchedNonCrossing = true;
                }
            }
        }

        float bestCost = float.MaxValue;
        for (int q = 0; q < seqCount; q++)
        {
            if (rawCosts[q] >= float.MaxValue) continue;
            if (anyNonCrossing && crossesHitbox[q]) continue;
            if (anyPlatformMatchedNonCrossing && !matchesEnemyPlat[q]) continue;

            outSequenceCosts[q] = rawCosts[q];
            if (rawCosts[q] < bestCost)
            {
                bestCost = rawCosts[q];
            }
        }

        return bestCost;
    }

    /// <summary>
    /// Builds (or refreshes) the player-drawn multi-step A* path for <paramref name="enemy"/> along the chosen
    /// outward <paramref name="forwardSequence"/>, reverses it, and pushes it to <paramref name="enemy"/>.
    /// </summary>
    public void BuildAndApplySequenceForEnemy(
        EnemyAI enemy,
        PlatformEntries playerPlatform,
        int mainEntrySlotOrder,
        int mainEntryIndex,
        int sequenceIndex,
        IReadOnlyList<PlatformEntries.EntryWaypointStep> forwardSequence)
    {
        if (enemy == null || playerPlatform == null || forwardSequence == null || forwardSequence.Count == 0)
            return;
        if (playerPlatform.entries == null || mainEntryIndex < 0 || mainEntryIndex >= playerPlatform.entries.Count)
            return;

        Transform mainEntryTf = playerPlatform.entries[mainEntryIndex];
        if (mainEntryTf == null) return;

        Vector3 playerOrigin = GetPlayerOriginForEntry(mainEntryTf.position);
        Vector3 mainPos = mainEntryTf.position;
        Vector3 enemyPos = enemy.transform.position;

        SegmentPathRecord trunkRec = GetOrCreateTrunkRecord(mainEntryIndex);
        RequestOrRefreshSegment(trunkRec, playerOrigin, mainPos, true);

        int stepCount = forwardSequence.Count;
        var edgePtsList = new List<IReadOnlyList<Vector3>>(Mathf.Max(0, stepCount - 1));
        var edgeNodesList = new List<IReadOnlyList<GraphNode>>(Mathf.Max(0, stepCount - 1));
        float totalEdgesLen = 0f;

        for (int k = 0; k < stepCount - 1; k++)
        {
            Transform a = forwardSequence[k].target;
            Transform b = forwardSequence[k + 1].target;
            if (a == null || b == null) continue;

            SegmentPathRecord edgeRec = GetOrCreateEdgeRecord(a, b);
            RequestOrRefreshSegment(edgeRec, a.position, b.position, false);
            edgePtsList.Add(GetSegmentPointsOrFallback(edgeRec, a.position, b.position));
            edgeNodesList.Add(edgeRec.cachedNodePath);
            totalEdgesLen += GetSegmentCostOrDistance(edgeRec, a.position, b.position);
        }

        Transform terminalTf = forwardSequence[stepCount - 1].target;
        Vector3 terminalPos = terminalTf != null ? terminalTf.position : mainPos;

        SegmentPathRecord leafRec = GetOrCreateLeafRecord(enemy);
        RequestOrRefreshSegment(leafRec, terminalPos, enemyPos, false);

        if (!activeRoutes.TryGetValue(enemy, out PlayerAssignedEnemyRoute route))
        {
            route = new PlayerAssignedEnemyRoute { enemy = enemy };
            activeRoutes[enemy] = route;
        }

        route.playerPlatform = playerPlatform;
        route.mainEntrySlotOrder = mainEntrySlotOrder;
        route.mainEntryIndex = mainEntryIndex;
        route.sequenceIndex = sequenceIndex;
        route.mainEntryTransform = mainEntryTf;

        route.forwardEntrySteps.Clear();
        route.reversedEntrySteps.Clear();
        for (int i = 0; i < stepCount; i++)
        {
            if (forwardSequence[i].target != null)
                route.forwardEntrySteps.Add(forwardSequence[i]);
        }
        for (int i = stepCount - 1; i >= 0; i--)
        {
            if (forwardSequence[i].target != null)
                route.reversedEntrySteps.Add(forwardSequence[i]);
        }

        IReadOnlyList<Vector3> trunkPts = GetSegmentPointsOrFallback(trunkRec, playerOrigin, mainPos);
        IReadOnlyList<GraphNode> trunkNodes = trunkRec.cachedNodePath;
        IReadOnlyList<Vector3> leafPts = GetSegmentPointsOrFallback(leafRec, terminalPos, enemyPos);
        IReadOnlyList<GraphNode> leafNodes = leafRec.cachedNodePath;

        ReverseAndStitchMultiStepSequence(
            trunkPts,
            trunkNodes,
            edgePtsList,
            edgeNodesList,
            leafPts,
            leafNodes,
            route.forwardVectorPath,
            route.reversedStepVectorPaths,
            route.reversedFinalApproachVectorPath,
            route.fullReversedVectorPath,
            route.fullReversedNodePath);

        float trunkLen = GetSegmentCostOrDistance(trunkRec, playerOrigin, mainPos);
        float leafLen = GetSegmentCostOrDistance(leafRec, terminalPos, enemyPos);
        route.totalCost = trunkLen + totalEdgesLen + leafLen;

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

    public int GetAssignedSequenceIndex(EnemyAI enemy, PlatformEntries expectedPlatform, int expectedMainEntryIndex)
    {
        if (enemy != null &&
            activeRoutes.TryGetValue(enemy, out PlayerAssignedEnemyRoute route) &&
            route != null &&
            route.playerPlatform == expectedPlatform &&
            route.mainEntryIndex == expectedMainEntryIndex)
        {
            return route.sequenceIndex;
        }
        return -1;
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

    public void PruneInactiveEnemies(HashSet<EnemyAI> activeRoutedSet)
    {
        for (int i = activeRouteList.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = activeRouteList[i].enemy;
            if (ai == null || activeRoutedSet == null || !activeRoutedSet.Contains(ai))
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
    /// Stitches a multi-step outward path (<c>Trunk -&gt; Edge_0 -&gt; ... -&gt; Edge_{L-2} -&gt; Leaf</c>)
    /// into a forward polyline for Gizmo visualization AND reverses every segment so the Enemy traverses
    /// <c>Enemy -&gt; Step_{L-1} -&gt; ... -&gt; Step_0 (MainEntry) -&gt; PlayerOrigin</c>.
    /// </summary>
    public static void ReverseAndStitchMultiStepSequence(
        IReadOnlyList<Vector3> trunkPts,
        IReadOnlyList<GraphNode> trunkNodes,
        IReadOnlyList<IReadOnlyList<Vector3>> edgePtsList,
        IReadOnlyList<IReadOnlyList<GraphNode>> edgeNodesList,
        IReadOnlyList<Vector3> leafPts,
        IReadOnlyList<GraphNode> leafNodes,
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
        outReversedStepVectorPaths?.Clear();

        int edgeCount = edgePtsList != null ? edgePtsList.Count : 0;

        // 1. Forward path: Player -> MainEntry -> ... -> TerminalEntry -> Enemy
        if (outForwardVectorPath != null)
        {
            AppendPointsDeduplicated(outForwardVectorPath, trunkPts, false);
            for (int e = 0; e < edgeCount; e++)
            {
                AppendPointsDeduplicated(outForwardVectorPath, edgePtsList[e], false);
            }
            AppendPointsDeduplicated(outForwardVectorPath, leafPts, false);
        }

        // 2. Per-step reversed A* vectorPaths:
        //    Step 0 = Reverse(Leaf) [Enemy -> TerminalEntry]
        //    Step 1..L-1 = Reverse(Edge_{L-2} .. Edge_0) [TerminalEntry -> ... -> MainEntry]
        if (outReversedStepVectorPaths != null)
        {
            var firstStepPts = new List<Vector3>();
            AppendPointsDeduplicated(firstStepPts, leafPts, true);
            outReversedStepVectorPaths.Add(firstStepPts);

            for (int e = edgeCount - 1; e >= 0; e--)
            {
                var stepPts = new List<Vector3>();
                AppendPointsDeduplicated(stepPts, edgePtsList[e], true);
                outReversedStepVectorPaths.Add(stepPts);
            }
        }

        // 3. Reversed trunk path: MainEntry -> PlayerOrigin
        if (outReversedFinalApproach != null)
        {
            AppendPointsDeduplicated(outReversedFinalApproach, trunkPts, true);
        }

        // 4. Full reversed vector & node path: Enemy -> ... -> PlayerOrigin
        if (outFullReversedVectorPath != null)
        {
            AppendPointsDeduplicated(outFullReversedVectorPath, leafPts, true);
            for (int e = edgeCount - 1; e >= 0; e--)
            {
                AppendPointsDeduplicated(outFullReversedVectorPath, edgePtsList[e], true);
            }
            AppendPointsDeduplicated(outFullReversedVectorPath, trunkPts, true);
        }

        int nodeEdgeCount = edgeNodesList != null ? edgeNodesList.Count : 0;
        if (outFullReversedNodePath != null)
        {
            AppendNodesDeduplicated(outFullReversedNodePath, leafNodes, true);
            for (int e = nodeEdgeCount - 1; e >= 0; e--)
            {
                AppendNodesDeduplicated(outFullReversedNodePath, edgeNodesList[e], true);
            }
            AppendNodesDeduplicated(outFullReversedNodePath, trunkNodes, true);
        }
    }

    /// <summary>
    /// Backwards-compatible wrapper for 1- or 2-step segment stitching.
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
        var edges = hasSecondEntry && branchPts != null
            ? new List<IReadOnlyList<Vector3>>(1) { branchPts }
            : null;
        var edgeNodes = hasSecondEntry && branchNodes != null
            ? new List<IReadOnlyList<GraphNode>>(1) { branchNodes }
            : null;

        ReverseAndStitchMultiStepSequence(
            trunkPts,
            trunkNodes,
            edges,
            edgeNodes,
            leafPts,
            leafNodes,
            outForwardVectorPath,
            outReversedStepVectorPaths,
            outReversedFinalApproach,
            outFullReversedVectorPath,
            outFullReversedNodePath);
    }

    /// <summary>
    /// Pure deterministic solver that distributes items/enemies across any number of slots (either the 2 main entries
    /// OR the K available entry sequences under a main entry) in strictly even order (<c>|count[a] - count[b]| &lt;= 1</c>
    /// among mutually reachable slots), pairing lowest-cost assignments while preserving non-imbalanced existing assignments.
    /// </summary>
    public static void AssignEnemiesEvenlyToMainEntries(
        int slotCount,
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

        if (slotCount <= 0) return;

        var slotCounts = new int[slotCount];
        int unassigned = enemyCount;

        // Count how many slots are actually reachable by at least one enemy so maxAllowedPerSlot uses active reachable slots
        int reachableSlotCount = 0;
        for (int s = 0; s < slotCount; s++)
        {
            for (int i = 0; i < enemyCount; i++)
            {
                float c = costMatrix != null ? costMatrix[i, s] : 0f;
                if (c < float.MaxValue)
                {
                    reachableSlotCount++;
                    break;
                }
            }
        }
        int effectiveDivisor = Mathf.Max(1, reachableSlotCount);

        if (preserveExisting && existingAssignedSlots != null && existingAssignedSlots.Length >= enemyCount)
        {
            int maxAllowedPerSlot = Mathf.CeilToInt(enemyCount / (float)effectiveDivisor);

            var preservedOrder = new List<int>(enemyCount);
            for (int i = 0; i < enemyCount; i++) preservedOrder.Add(i);
            preservedOrder.Sort((a, b) =>
            {
                int sa = existingAssignedSlots[a];
                int sb = existingAssignedSlots[b];
                float ca = (sa >= 0 && sa < slotCount && costMatrix != null) ? costMatrix[a, sa] : float.MaxValue;
                float cb = (sb >= 0 && sb < slotCount && costMatrix != null) ? costMatrix[b, sb] : float.MaxValue;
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
                if (prevSlot >= 0 && prevSlot < slotCount &&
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
            for (int s = 0; s < slotCount; s++)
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
                for (int s = 0; s < slotCount; s++)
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

                for (int s = 0; s < slotCount; s++)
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

    SegmentPathRecord GetOrCreateEdgeRecord(Transform fromTf, Transform toTf)
    {
        var key = (fromTf, toTf);
        if (!edgeSegments.TryGetValue(key, out SegmentPathRecord rec))
        {
            rec = new SegmentPathRecord();
            edgeSegments[key] = rec;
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

    void ReleaseAllTrunkAndEdgeSegments()
    {
        foreach (var kvp in trunkSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        trunkSegments.Clear();

        foreach (var kvp in edgeSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        edgeSegments.Clear();
    }

    void ReleaseAllSegments()
    {
        ReleaseAllTrunkAndEdgeSegments();
        foreach (var kvp in leafSegments)
        {
            ReleaseSegmentRecord(kvp.Value);
        }
        leafSegments.Clear();
        activeRoutes.Clear();
        activeRouteList.Clear();
    }

    Color GetSequenceColor(int mainSlotOrder, int sequenceIndex)
    {
        Color baseColor = mainSlotOrder == 0 ? mainEntryZeroColor : mainEntryOneColor;
        if (sequenceIndex <= 0) return baseColor;

        Color.RGBToHSV(baseColor, out float h, out float s, out float v);
        float hueShift = ((sequenceIndex % 4) * 0.06f) * (mainSlotOrder == 0 ? 1f : -1f);
        h = Mathf.Repeat(h + hueShift, 1f);
        Color shifted = Color.HSVToRGB(h, Mathf.Clamp01(s * 0.92f), v);
        shifted.a = baseColor.a;
        return shifted;
    }

    void OnDrawGizmos()
    {
        if (!drawPlayerPathsGizmos) return;

        Vector3 playerCenter = GetPlayerCenter();

        // 1. Draw the Player's trunk lines to the active 1 or 2 main entries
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
                    : new List<Vector3>(2) { playerCenter, entryTf.position };

                DrawPolylineWithArrows(pts, trunkColor);
                Gizmos.color = trunkColor;
                Gizmos.DrawWireSphere(entryTf.position, 0.42f);
            }
        }

        // 2. Draw full outward Player -> EntrySequence -> Enemy paths color-coded by main entry & sequence
        for (int i = 0; i < activeRouteList.Count; i++)
        {
            PlayerAssignedEnemyRoute route = activeRouteList[i];
            if (route == null || route.enemy == null || !route.enemy.IsActiveForCoordination) continue;

            Color c = GetSequenceColor(route.mainEntrySlotOrder, route.sequenceIndex);
            DrawPolylineWithArrows(route.forwardVectorPath, c);

            for (int k = 1; k < route.forwardEntrySteps.Count; k++)
            {
                Transform stepTf = route.forwardEntrySteps[k].target;
                if (stepTf != null)
                {
                    Gizmos.color = c;
                    Gizmos.DrawWireCube(stepTf.position, Vector3.one * 0.34f);
                }
            }
        }
    }

    static void DrawPolylineWithArrows(IReadOnlyList<Vector3> pts, Color color)
    {
        if (pts == null || pts.Count < 2) return;
        Gizmos.color = color;

        for (int i = 0; i < pts.Count - 1; i++)
        {
            Gizmos.DrawLine(pts[i], pts[i + 1]);
        }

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
