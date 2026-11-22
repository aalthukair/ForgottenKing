using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Coordinates active <see cref="EnemyAI"/> instances:
/// 1. Divides the player into 4 directional targets (Left, Right, Top, Down) via <see cref="PlayerTargetPoints"/>.
/// 2. Randomly and evenly distributes targets across all living enemies according to each enemy's <see cref="EnemyTargetAxis"/>.
/// 3. Immediately redistributes targets randomly and evenly whenever an enemy is killed.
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
    public static EnemyFlankCoordinator Instance
    {
        get
        {
            if (instance == null && Application.isPlaying)
            {
                var existing = Object.FindFirstObjectByType<EnemyFlankCoordinator>();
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
    readonly Dictionary<EnemyAI, List<GraphNode>> activeEnemyPaths = new Dictionary<EnemyAI, List<GraphNode>>();

    readonly List<EnemyAI> leftList = new List<EnemyAI>();
    readonly List<EnemyAI> rightList = new List<EnemyAI>();
    readonly List<EnemyAI> tempLiving = new List<EnemyAI>();
    readonly List<EnemyAI> tempHorizontal = new List<EnemyAI>();
    readonly List<EnemyAI> tempVertical = new List<EnemyAI>();
    readonly List<EnemyAI> tempAllAxis = new List<EnemyAI>();
    readonly HashSet<GraphNode> sharedNodeBuffer = new HashSet<GraphNode>();

    Transform cachedPlayer;
    PlayerTargetPoints cachedTargetPoints;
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
            Destroy(gameObject);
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
        if (registered.Remove(ai))
        {
            assignments.Remove(ai);
            targetsNeedRedistribution = true;
            dirty = true;
        }
    }

    /// <summary>
    /// Called immediately when an enemy dies so remaining living enemies have their
    /// directional player targets randomly and evenly reassigned right away.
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
                assignments.Remove(ai);
            }
        }

        targetsNeedRedistribution = true;
        dirty = true;
        RedistributeTargets();
        Rebalance();
    }

    public void MarkDirty()
    {
        dirty = true;
    }

    void FixedUpdate()
    {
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

        rebalanceTimer -= Time.fixedDeltaTime;
        if (dirty || rebalanceTimer <= 0f)
        {
            rebalanceTimer = rebalanceInterval;
            dirty = false;
            Rebalance();
        }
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
        if (cachedPlayer != null && cachedTargetPoints == null)
        {
            cachedTargetPoints = PlayerTargetPoints.GetOrCreate(cachedPlayer);
        }
        return cachedPlayer != null && cachedTargetPoints != null;
    }

    /// <summary>
    /// Randomly and evenly distributes the 4 player directional targets across all living enemies,
    /// respecting each enemy's <see cref="EnemyTargetAxis"/> (Horizontal -> Left/Right, Vertical -> Top/Down, All -> 4-way).
    /// </summary>
    public void RedistributeTargets()
    {
        targetsNeedRedistribution = false;
        if (!EnsurePlayerReferences()) return;

        cachedTargetPoints.UpdateTargetPositions();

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
    }

    void AssignGroupEvenly(List<EnemyAI> group, PlayerTargetSlot[] allowedSlots, int[] slotCounts)
    {
        if (group.Count == 0 || allowedSlots == null || allowedSlots.Length == 0) return;

        // Randomize starting slot offset so odd enemy counts don't always bias toward the first slot
        int randomSlotOffset = Random.Range(0, allowedSlots.Length);

        for (int i = 0; i < group.Count; i++)
        {
            EnemyAI ai = group[i];

            // Pick the allowed slot with the minimum assigned enemies so far (breaking ties using randomSlotOffset)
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
            ai.SetAssignedTarget(bestSlot, targetTransform);
        }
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
    /// If it does, outputs the overlapping nodes so the enemy can penalize them and take a different path.
    /// </summary>
    public bool TryCheckAndRegisterPath(EnemyAI requester, List<GraphNode> candidateNodes, float thresholdPercent, HashSet<GraphNode> overlappingNodesOut)
    {
        if (requester == null || candidateNodes == null || candidateNodes.Count == 0)
            return false;

        // Clean up any dead/inactive entries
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

                // Strictly more than threshold (e.g. > 90% means same path)
                if (similarityPercent > effectiveThreshold)
                {
                    foundSamePath = true;
                    if (overlappingNodesOut != null)
                    {
                        // Penalize the interior nodes of the shared path so an alternate branch is chosen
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

        // Store a copy of the latest node list for this enemy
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

        // Gather all active enemies using their assigned target slot (Left vs Right)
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

        // Sort closest-to-player first so the nearest enemy on the player's vertical tier takes slot 0 (vanguard).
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

        // Clamp maximum distance on this side if a wall is nearby.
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
