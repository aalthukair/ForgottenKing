using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Coordinates active <see cref="EnemyAI"/> instances so enemies split evenly to the left and
/// right of the player, stagger into formation slots instead of stacking, and avoid walls.
/// Auto-creates itself at runtime; no manual scene setup is required.
/// </summary>
public class EnemyFlankCoordinator : MonoBehaviour
{
    struct SlotAssignment
    {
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
    [Tooltip("Seconds between full side-balance re-evaluations.")]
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
    readonly List<EnemyAI> leftList = new List<EnemyAI>();
    readonly List<EnemyAI> rightList = new List<EnemyAI>();

    Transform cachedPlayer;
    float rebalanceTimer;
    bool dirty = true;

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
        dirty = true;
    }

    public void Unregister(EnemyAI ai)
    {
        if (ai == null) return;
        if (registered.Remove(ai))
        {
            assignments.Remove(ai);
            dirty = true;
        }
    }

    public void MarkDirty()
    {
        dirty = true;
    }

    void FixedUpdate()
    {
        rebalanceTimer -= Time.fixedDeltaTime;
        if (dirty || rebalanceTimer <= 0f)
        {
            rebalanceTimer = rebalanceInterval;
            dirty = false;
            Rebalance();
        }
    }

    /// <summary>
    /// Returns the assigned flank side (-1 left, +1 right), slot index (0 = front),
    /// and desired world X position for the requesting enemy.
    /// </summary>
    public bool TryGetSurroundTarget(EnemyAI requester, Transform player, out int assignedSide, out int slotIndex, out float targetX)
    {
        if (player != null) cachedPlayer = player;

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

        assignedSide = requester.transform.position.x < player.position.x ? -1 : 1;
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
        if (cachedPlayer == null)
        {
            var pc = Object.FindFirstObjectByType<PlayerCombat>();
            if (pc != null) cachedPlayer = pc.transform;
        }
        if (cachedPlayer == null) return;

        Vector3 playerPos = cachedPlayer.position;
        float playerX = playerPos.x;

        leftList.Clear();
        rightList.Clear();

        // Gather all active, aggroed enemies and keep their existing side if available.
        for (int i = registered.Count - 1; i >= 0; i--)
        {
            EnemyAI ai = registered[i];
            if (ai == null)
            {
                registered.RemoveAt(i);
                continue;
            }
            if (!ai.IsActiveForCoordination) continue;

            float absDx = Mathf.Abs(ai.transform.position.x - playerX);
            if (absDx > ai.aggroRange) continue;

            int side;
            if (assignments.TryGetValue(ai, out SlotAssignment prev))
                side = prev.side;
            else
                side = ai.transform.position.x < playerX ? -1 : 1;

            if (side < 0) leftList.Add(ai);
            else rightList.Add(ai);
        }

        assignments.Clear();
        if (leftList.Count == 0 && rightList.Count == 0) return;

        bool leftOpen = HasSideClearance(playerPos, -1, minFlankClearance);
        bool rightOpen = HasSideClearance(playerPos, 1, minFlankClearance);

        if (!leftOpen && rightOpen)
        {
            rightList.AddRange(leftList);
            leftList.Clear();
        }
        else if (!rightOpen && leftOpen)
        {
            leftList.AddRange(rightList);
            rightList.Clear();
        }
        else
        {
            // Balance counts so |left - right| <= 1, preferring to flip the closest
            // grounded, non-attacking enemy so it can vault over the player cleanly.
            while (leftList.Count - rightList.Count > 1)
            {
                int idx = PickBestCrossoverCandidate(leftList, playerX);
                EnemyAI moved = leftList[idx];
                leftList.RemoveAt(idx);
                rightList.Add(moved);
            }
            while (rightList.Count - leftList.Count > 1)
            {
                int idx = PickBestCrossoverCandidate(rightList, playerX);
                EnemyAI moved = rightList[idx];
                rightList.RemoveAt(idx);
                leftList.Add(moved);
            }
        }

        AssignSideSlots(leftList, -1, playerPos);
        AssignSideSlots(rightList, 1, playerPos);
    }

    int PickBestCrossoverCandidate(List<EnemyAI> list, float playerX)
    {
        int bestIdx = 0;
        float bestScore = float.MaxValue;

        for (int i = 0; i < list.Count; i++)
        {
            EnemyAI ai = list[i];
            float dist = Mathf.Abs(ai.transform.position.x - playerX);
            float penalty = 0f;
            if (!ai.IsGrounded) penalty += 100f;
            if (ai.IsAttackingOrStunned) penalty += 200f;
            if (cachedPlayer != null)
            {
                float dy = Mathf.Abs(ai.transform.position.y - cachedPlayer.position.y);
                if (dy > 2.2f) penalty += dy * 25f;
            }
            float score = dist + penalty;
            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }
        return bestIdx;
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

            // Tier penalty: enemies on different vertical tiers (> 2.2m) get heavily penalized so
            // grounded enemies near the player take frontline melee slots first.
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
            float desiredDist = Mathf.Min(maxClearDist, ai.meleeHoldDist + i * ai.slotSpacing);
            float targetX = playerPos.x + side * desiredDist;

            assignments[ai] = new SlotAssignment
            {
                side = side,
                slotIndex = i,
                targetX = targetX
            };
        }
    }
}
