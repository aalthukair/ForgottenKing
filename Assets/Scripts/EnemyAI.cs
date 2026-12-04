using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Autonomous AI for the Martial Hero enemy:
/// - Maintains a Priority Target Queue:
///   1. Priority 0 (Platform Entry): If on a different platform from the player, ALWAYS targets the assigned PlatformEntries
///      approach path first (prioritizing the shortest route to the player while avoiding >= X% path overlap with other enemies).
///   2. Priority 1 (Player Directional Target): Once the platform entry is reached/dequeued (or on the same platform),
///      targets the assigned Player directional point (Left/Right for Horizontal enemies, Top/Down for Vertical).
/// - Ensures no more than one enemy follows the same path when overlap >= X% (EnemyFlankCoordinator.samePathThresholdPercent).
/// - Walks toward the active queued target when near; jumps and dashes when far away.
/// - Uses Attack1 (1 damage) in melee range, and Attack2 while jumping toward the player.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class EnemyAI : MonoBehaviour
{
    /// <summary>
    /// Custom A* traversal provider that penalizes nodes shared with another enemy's path
    /// whenever path similarity exceeded <see cref="samePathThresholdPercent"/>.
    /// </summary>
    class SharedPathPenaltyProvider : ITraversalProvider
    {
        readonly Dictionary<GraphNode, uint> nodePenalties = new Dictionary<GraphNode, uint>();

        public bool HasPenalties => nodePenalties.Count > 0;

        public void Clear()
        {
            nodePenalties.Clear();
        }

        public void AddPenalties(HashSet<GraphNode> nodes, uint penaltyPerNode)
        {
            if (nodes == null || penaltyPerNode == 0) return;
            foreach (GraphNode node in nodes)
            {
                if (node == null) continue;
                if (nodePenalties.TryGetValue(node, out uint current))
                    nodePenalties[node] = current + penaltyPerNode;
                else
                    nodePenalties[node] = penaltyPerNode;
            }
        }

        public bool CanTraverse(Path path, GraphNode node)
        {
            return DefaultITraversalProvider.CanTraverse(path, node);
        }

        public uint GetTraversalCost(Path path, GraphNode node)
        {
            uint baseCost = DefaultITraversalProvider.GetTraversalCost(path, node);
            if (node != null && nodePenalties.TryGetValue(node, out uint extra))
            {
                return baseCost + extra;
            }
            return baseCost;
        }
    }

    [Header("Target & Path Diversity")]
    [Tooltip("Which directional targets on the player this enemy can be assigned to (Enemy 1 = Horizontal: Left or Right).")]
    public EnemyTargetAxis targetAxis = EnemyTargetAxis.Horizontal;
    [Tooltip("Fallback overlap percentage if no EnemyFlankCoordinator is present; overridden by EnemyFlankCoordinator.samePathThresholdPercent when coordinated.")]
    [Range(0f, 100f)]
    public float samePathThresholdPercent = 90f;
    [Tooltip("Traversal cost penalty added to shared path nodes when rerouting away from a duplicate path.")]
    public uint sharedPathNodePenalty = 15000;
    [Tooltip("Maximum alternate path recalculation attempts per cycle when avoiding an identical path.")]
    [Range(1, 5)]
    public int maxAlternatePathRetries = 2;
    [Tooltip("Distance threshold to consider a queued PlatformEntries point reached and dequeue it.")]
    public float entryReachDistance = 1.25f;

    [Header("Priority Target Queue (Read-Only)")]
    [Tooltip("The active head of the priority queue currently fed into AIDestinationSetter.target.")]
    public Transform currentQueuedTarget;
    [Tooltip("Priority 0: Current active waypoint/entry along the assigned PlatformEntries approach path.")]
    public Transform assignedPlatformEntryTarget;
    [Tooltip("Priority 0 (Read-Only): Remaining waypoints in the active PlatformEntries path (Sub_0 -> ... -> Entry_i).")]
    public List<Transform> activeEntryWaypoints = new List<Transform>();
    [Tooltip("Priority 1: Assigned directional target slot on the player (Left, Right, Top, or Down).")]
    public PlayerTargetSlot assignedSlot = PlayerTargetSlot.Left;
    [Tooltip("Priority 1: Assigned directional target Transform on the player.")]
    public Transform assignedTargetTransform;

    [Header("Detection")]
    [Tooltip("Maximum horizontal distance to notice and chase the player.")]
    public float aggroRange = 24f;
    [Tooltip("Beyond this horizontal distance, the enemy jumps and dashes to close the gap.")]
    public float farRange = 7.5f;
    [Tooltip("Horizontal distance to stop walking and perform Attack1.")]
    public float meleeRange = 2.6f;

    [Header("Surround & Flanking")]
    [Tooltip("Ideal horizontal distance from the player for the front attacker on each side.")]
    public float meleeHoldDist = 2.1f;
    [Tooltip("Extra horizontal spacing per additional enemy waiting on the same side.")]
    public float slotSpacing = 1.8f;
    [Tooltip("Minimum horizontal distance from the player before stepping back slightly.")]
    public float minPersonalSpace = 1.15f;
    [Tooltip("Horizontal distance within which an enemy assigned to the opposite side will leap-dash over the player.")]
    public float flankJumpRange = 6.5f;
    [Tooltip("Radius within which nearby allies gently push apart horizontally.")]
    public float separationRadius = 1.25f;
    [Tooltip("Strength of horizontal ally separation.")]
    public float separationWeight = 1.8f;

    [Header("Walk")]
    public float walkSpeed = 4.2f;
    public float walkAccel = 28f;

    [Header("Jump & Dash")]
    public float jumpVelocity = 12.5f;
    public float dashSpeed = 14f;
    public float dashDuration = 0.42f;
    public float dashCooldown = 1.6f;
    [Tooltip("Extra downward acceleration so jumps feel crisp rather than floaty.")]
    public float extraGravity = 22f;

    [Header("Attacks")]
    public float attack1Cooldown = 1.1f;
    public float attack2Cooldown = 1.5f;
    [Tooltip("Horizontal distance while airborne to trigger the jumping Attack2 slash.")]
    public float jumpAttackRange = 3.0f;

    [Header("Jump-On-Player Main Attack")]
    [Tooltip("When enabled, this enemy's main attack is leaping onto the player from the ground.")]
    public bool mainAttackIsJumpOnPlayer = false;
    [Tooltip("Minimum horizontal distance for the jump-pounce attack.")]
    public float jumpAttackMinRange = 0.5f;
    [Tooltip("Maximum horizontal distance to initiate the jump-pounce attack.")]
    public float jumpAttackMaxRange = 8.5f;
    [Tooltip("Windup seconds before launching off the ground during the jump-pounce attack.")]
    public float jumpAttackWindup = 0.22f;

    [Header("Ground Check")]
    [Tooltip("Layers counted as solid ground (layers 6 and 7 in SampleScene = 192).")]
    public LayerMask groundMask = 192;
    public float groundCheckDist = 0.12f;
    public float groundCastLift = 0.10f;
    [Range(0f, 1f)] public float minGroundNormalY = 0.5f;
    [Tooltip("Grace seconds before reporting airborne to the Animator when not intentionally jumping.")]
    public float airborneAnimGrace = 0.08f;

    [Header("Platform Navigation")]
    [Tooltip("When enabled, this enemy only jumps to travel from one platform to another and never jump-dashes, vaults, or jump-attacks the player.")]
    public bool onlyJumpBetweenPlatforms = false;
    [Tooltip("Minimum vertical elevation difference to trigger a jump toward an elevated platform or target.")]
    public float minJumpElevation = 1.2f;
    [Tooltip("Maximum vertical elevation difference the enemy can jump to reach a platform.")]
    public float maxJumpElevation = 10.5f;
    [Tooltip("Minimum vertical drop to consider dropping down from an elevated platform.")]
    public float minDropElevation = 1.5f;
    [Tooltip("Allow this enemy to pass through the left/right edges of OneWayPlatforms when its feet are below the top surface.")]
    public bool allowPlatformEdgePassThrough = true;

    Enemy enemy;
    Rigidbody rb;
    BoxCollider box;
    Animator anim;
    PlayerCombat target;
    TimeWarp targetWarp;
    AIDestinationSetter destSetter;
    Seeker seeker;
    IAstarAI astarAI;
    OneWayPlatform currentPlatform;
    Collider currentGroundCollider;
    Collider lastGroundCollider;
    Collider previousGroundCollider;
    float platformDropCooldownTimer;

    PlatformEntries currentAssignedPlatform;
    int currentAssignedEntryIndex = -1;
    readonly List<PlatformEntries.EntryWaypointStep> assignedEntryPath = new List<PlatformEntries.EntryWaypointStep>();
    int activeEntryStepIndex;
    readonly HashSet<PlatformEntries> completedPlatformEntries = new HashSet<PlatformEntries>();
    readonly List<Transform> priorityTargetQueue = new List<Transform>(2);

    readonly SharedPathPenaltyProvider traversalPenaltyProvider = new SharedPathPenaltyProvider();
    readonly HashSet<GraphNode> overlappingNodesBuffer = new HashSet<GraphNode>();
    int currentRerouteRetries;
    bool isReroutingDuplicatePath;
    bool pendingDuplicatePathReroute;
    bool isFollowingDetourPlatform;
    PlatformEntries detourAvoidPlatform;
    bool pendingSamePathDetour;

    bool grounded = true;
    public bool IsGrounded => grounded;
    public Collider CurrentGroundCollider => currentGroundCollider;
    public Collider LastGroundCollider => lastGroundCollider;
    public PlatformEntries CurrentAssignedPlatform => currentAssignedPlatform;
    public int CurrentAssignedEntryIndex => currentAssignedEntryIndex;
    public IReadOnlyList<PlatformEntries.EntryWaypointStep> ActiveEntryPath => assignedEntryPath;
    public int ActiveEntryStepIndex => activeEntryStepIndex;
    public bool IsFollowingDetourPlatform => isFollowingDetourPlatform;
    public float FeetY => box != null ? box.bounds.min.y : transform.position.y;
    public bool IsActiveForCoordination => enabled && gameObject.activeInHierarchy && enemy != null && !enemy.IsDead;
    public bool IsAttackingOrStunned => enemy != null && (enemy.IsAttacking || enemy.IsStunned);
    public Vector3 AssignedPlayerTargetPosition =>
        assignedTargetTransform != null
            ? assignedTargetTransform.position
            : (target != null ? target.transform.position : transform.position);

    float dashTimer;
    float dashCooldownTimer;
    float attack1CooldownTimer;
    float attack2CooldownTimer;
    bool airAttackTriggered;
    float jumpWindupTimer;
    bool jumpAttackLaunched;
    float ungroundedTimer;

    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY     = Animator.StringToHash("VelY");
    static PhysicsMaterial sharedFrictionlessMat;
    readonly RaycastHit[] groundHits = new RaycastHit[8];

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        if (box != null)
        {
            if (sharedFrictionlessMat == null)
            {
                sharedFrictionlessMat = new PhysicsMaterial("EnemyFrictionless")
                {
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Minimum
                };
            }
            box.sharedMaterial = sharedFrictionlessMat;
        }
        anim = GetComponentInChildren<Animator>();
        destSetter = GetComponent<AIDestinationSetter>();
        seeker = GetComponent<Seeker>();
        astarAI = GetComponent<IAstarAI>();
        if (astarAI != null) astarAI.canMove = false;
        FindTarget();
    }

    void OnEnable()
    {
        if (astarAI == null) astarAI = GetComponent<IAstarAI>();
        if (astarAI != null) astarAI.canMove = false;

        if (seeker == null) seeker = GetComponent<Seeker>();
        if (seeker != null)
        {
            seeker.preProcessPath += OnPreProcessPath;
            seeker.postProcessPath += OnPostProcessPath;
        }

        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.Register(this);
        }
    }

    void OnDisable()
    {
        if (seeker != null)
        {
            seeker.preProcessPath -= OnPreProcessPath;
            seeker.postProcessPath -= OnPostProcessPath;
        }

        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.Unregister(this);
        }
    }

    void Start()
    {
        UpdateGrounded();
        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.EnsureEnemyHasTarget(this);
        }
    }

    void OnPreProcessPath(Path p)
    {
        if (p == null) return;
        if (!isReroutingDuplicatePath)
        {
            // Fresh repath cycle: clear old temporary shared-path penalties so paths don't degrade over time
            currentRerouteRetries = 0;
            traversalPenaltyProvider.Clear();
        }
        if (traversalPenaltyProvider.HasPenalties)
        {
            p.traversalProvider = traversalPenaltyProvider;
        }
    }

    void OnPostProcessPath(Path p)
    {
        if (p == null || p.error || p.path == null || p.path.Count == 0) return;

        var coordinator = EnemyFlankCoordinator.Instance;
        if (coordinator == null) return;

        overlappingNodesBuffer.Clear();
        bool isSamePath = coordinator.TryCheckAndRegisterPath(
            this,
            p.path,
            coordinator.samePathThresholdPercent,
            overlappingNodesBuffer,
            out bool shouldDetour);

        if (isSamePath && shouldDetour && !isFollowingDetourPlatform)
        {
            // Defer detour assignment to Update() so we never replace seeker.path mid-callback
            pendingSamePathDetour = true;
        }
        else if (isSamePath && overlappingNodesBuffer.Count > 0 && currentRerouteRetries < maxAlternatePathRetries)
        {
            currentRerouteRetries++;
            traversalPenaltyProvider.AddPenalties(overlappingNodesBuffer, sharedPathNodePenalty * (uint)currentRerouteRetries);
            // Defer SearchPath() to Update() so we never replace seeker.path mid-callback inside Seeker.OnPathComplete
            pendingDuplicatePathReroute = true;
        }
    }

    public bool HasCompletedPlatformEntry(PlatformEntries pe)
    {
        return pe != null && completedPlatformEntries.Contains(pe);
    }

    /// <summary>
    /// Sets Priority 1 in the target queue: one of the 4 directional player target points (Left, Right, Top, Down).
    /// </summary>
    public void SetAssignedPlayerTarget(PlayerTargetSlot slot, Transform slotTransform)
    {
        assignedSlot = slot;
        assignedTargetTransform = slotTransform;
        RebuildPriorityQueueAndApplyTarget(true);
    }

    /// <summary>
    /// Legacy alias for <see cref="SetAssignedPlayerTarget"/>.
    /// </summary>
    public void SetAssignedTarget(PlayerTargetSlot slot, Transform slotTransform)
    {
        SetAssignedPlayerTarget(slot, slotTransform);
    }

    /// <summary>
    /// Sets Priority 0 in the target queue using a pre-resolved waypoint path from <see cref="EnemyFlankCoordinator"/>,
    /// preserving K-shortest diverse routes without re-collapsing to the single shortest route.
    /// </summary>
    public void SetAssignedPlatformPath(
        PlatformEntries platform,
        int entryIndex,
        IReadOnlyList<PlatformEntries.EntryWaypointStep> resolvedSteps)
    {
        isFollowingDetourPlatform = false;
        detourAvoidPlatform = null;

        if (platform == null || entryIndex < 0)
        {
            ClearAssignedEntryPath();
            RebuildPriorityQueueAndApplyTarget(true);
            return;
        }

        if (resolvedSteps == null || resolvedSteps.Count == 0)
        {
            SetAssignedPlatformEntry(platform, entryIndex);
            return;
        }

        // Preserve mid-path progress if the remaining waypoint sequence is already identical
        if (currentAssignedPlatform == platform &&
            currentAssignedEntryIndex == entryIndex &&
            activeEntryStepIndex < assignedEntryPath.Count &&
            assignedEntryPath.Count - activeEntryStepIndex == resolvedSteps.Count)
        {
            bool identicalRemaining = true;
            for (int i = 0; i < resolvedSteps.Count; i++)
            {
                if (assignedEntryPath[activeEntryStepIndex + i].target != resolvedSteps[i].target)
                {
                    identicalRemaining = false;
                    break;
                }
            }
            if (identicalRemaining)
            {
                SyncActiveEntryTargetFromPath();
                RebuildPriorityQueueAndApplyTarget(false);
                return;
            }
        }

        currentAssignedPlatform = platform;
        currentAssignedEntryIndex = entryIndex;
        activeEntryStepIndex = 0;
        assignedEntryPath.Clear();
        for (int i = 0; i < resolvedSteps.Count; i++)
        {
            if (resolvedSteps[i].target != null)
            {
                assignedEntryPath.Add(resolvedSteps[i]);
            }
        }

        SyncActiveEntryTargetFromPath();
        RebuildPriorityQueueAndApplyTarget(true);
    }

    /// <summary>
    /// Sets Priority 0 in the target queue: an entry index on a <see cref="PlatformEntries"/> platform,
    /// resolving its full ordered sub-entry &amp; cross-platform approach path.
    /// </summary>
    public void SetAssignedPlatformEntry(PlatformEntries platform, int entryIndex)
    {
        isFollowingDetourPlatform = false;
        if (platform == null || entryIndex < 0)
        {
            ClearAssignedEntryPath();
            RebuildPriorityQueueAndApplyTarget(true);
            return;
        }

        currentAssignedPlatform = platform;
        currentAssignedEntryIndex = entryIndex;
        activeEntryStepIndex = 0;

        Collider enemyCol = currentGroundCollider != null ? currentGroundCollider : lastGroundCollider;
        PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);
        platform.ResolveEntryPath(entryIndex, transform.position, enemyCurrentPlatform, assignedEntryPath);

        SyncActiveEntryTargetFromPath();
        RebuildPriorityQueueAndApplyTarget(true);
    }

    /// <summary>
    /// Assigns a flanking detour platform at Priority 0 (visited before approaching the player's platform),
    /// ensuring <paramref name="avoidIntermediatePlatform"/> (the player's platform) is never used as an intermediate stop.
    /// </summary>
    public void SetAssignedDetourPlatform(PlatformEntries detourPlatform, int entryIndex, PlatformEntries avoidIntermediatePlatform = null)
    {
        if (detourPlatform == null || entryIndex < 0)
        {
            ClearDetourPlatform();
            return;
        }

        isFollowingDetourPlatform = true;
        detourAvoidPlatform = avoidIntermediatePlatform;
        currentAssignedPlatform = detourPlatform;
        currentAssignedEntryIndex = entryIndex;
        activeEntryStepIndex = 0;

        Collider enemyCol = currentGroundCollider != null ? currentGroundCollider : lastGroundCollider;
        PlatformEntries enemyCurrentPlatform = PlatformEntries.FromCollider(enemyCol);
        detourPlatform.ResolveEntryPath(entryIndex, transform.position, enemyCurrentPlatform, assignedEntryPath, detourAvoidPlatform);

        SyncActiveEntryTargetFromPath();
        RebuildPriorityQueueAndApplyTarget(true);
    }

    /// <summary>
    /// Cancels any active flanking detour platform assignment.
    /// </summary>
    public void ClearDetourPlatform()
    {
        if (!isFollowingDetourPlatform) return;
        ClearAssignedEntryPath();
        RebuildPriorityQueueAndApplyTarget(true);
    }

    /// <summary>
    /// Sets Priority 0 in the target queue using an entry Transform on a <see cref="PlatformEntries"/> platform.
    /// </summary>
    public void SetAssignedPlatformEntry(PlatformEntries platform, Transform entryTransform)
    {
        if (platform == null || entryTransform == null)
        {
            ClearAssignedEntryPath();
            RebuildPriorityQueueAndApplyTarget(true);
            return;
        }

        if (platform.TryGetEntryIndex(entryTransform, out int entryIndex))
        {
            SetAssignedPlatformEntry(platform, entryIndex);
            return;
        }

        currentAssignedPlatform = platform;
        currentAssignedEntryIndex = -1;
        activeEntryStepIndex = 0;
        assignedEntryPath.Clear();
        assignedEntryPath.Add(new PlatformEntries.EntryWaypointStep
        {
            target = entryTransform,
            ownerPlatform = platform,
            isPlatformMainEntry = true
        });
        SyncActiveEntryTargetFromPath();
        RebuildPriorityQueueAndApplyTarget(true);
    }

    void ClearAssignedEntryPath()
    {
        assignedEntryPath.Clear();
        activeEntryWaypoints.Clear();
        activeEntryStepIndex = 0;
        assignedPlatformEntryTarget = null;
        currentAssignedPlatform = null;
        currentAssignedEntryIndex = -1;
        isFollowingDetourPlatform = false;
        detourAvoidPlatform = null;
    }

    void SyncActiveEntryTargetFromPath()
    {
        while (activeEntryStepIndex < assignedEntryPath.Count && assignedEntryPath[activeEntryStepIndex].target == null)
        {
            activeEntryStepIndex++;
        }

        activeEntryWaypoints.Clear();
        for (int i = activeEntryStepIndex; i < assignedEntryPath.Count; i++)
        {
            if (assignedEntryPath[i].target != null)
                activeEntryWaypoints.Add(assignedEntryPath[i].target);
        }

        assignedPlatformEntryTarget = activeEntryStepIndex < assignedEntryPath.Count
            ? assignedEntryPath[activeEntryStepIndex].target
            : null;
    }

    bool IsPlatformInRemainingPath(PlatformEntries platform)
    {
        if (platform == null) return false;
        for (int i = activeEntryStepIndex; i < assignedEntryPath.Count; i++)
        {
            if (assignedEntryPath[i].ownerPlatform == platform)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Rebuilds the priority target queue:
    /// - Only maintains a platform entry path if it belongs to the platform the player is currently on AND
    ///   the enemy is on a DIFFERENT platform than the player.
    /// - If the enemy is on the SAME platform as the player (or if an entry belonged to any other platform),
    ///   the entry path is cleared and the enemy immediately targets the player.
    /// </summary>
    void RebuildPriorityQueueAndApplyTarget(bool forceRepathIfChanged)
    {
        priorityTargetQueue.Clear();

        var coordinator = EnemyFlankCoordinator.Instance;
        bool onDifferentPlatform = coordinator != null && coordinator.IsEnemyOnDifferentPlatform(this);
        PlatformEntries playerCurrentPlatform = coordinator != null ? coordinator.PlayerCurrentPlatformEntries : null;

        bool shouldQueuePlatformEntry;

        if (isFollowingDetourPlatform && currentAssignedPlatform != null)
        {
            // Keep the flanking detour platform queued at Priority 0 even if currently on the player's platform
            SyncActiveEntryTargetFromPath();
            shouldQueuePlatformEntry = assignedPlatformEntryTarget != null;
        }
        else
        {
            // Remove any queued platform entry that is not the platform the player is currently on,
            // or if the enemy is already on the same platform as the player.
            if (!onDifferentPlatform || currentAssignedPlatform == null || currentAssignedPlatform != playerCurrentPlatform)
            {
                ClearAssignedEntryPath();
            }
            else
            {
                SyncActiveEntryTargetFromPath();
            }

            shouldQueuePlatformEntry =
                onDifferentPlatform &&
                assignedPlatformEntryTarget != null &&
                currentAssignedPlatform != null &&
                currentAssignedPlatform == playerCurrentPlatform &&
                !completedPlatformEntries.Contains(currentAssignedPlatform);
        }

        if (shouldQueuePlatformEntry)
        {
            priorityTargetQueue.Add(assignedPlatformEntryTarget);
        }

        if (assignedTargetTransform != null)
        {
            priorityTargetQueue.Add(assignedTargetTransform);
        }
        else if (target != null)
        {
            priorityTargetQueue.Add(target.transform);
        }

        Transform nextHead = priorityTargetQueue.Count > 0 ? priorityTargetQueue[0] : null;
        bool targetChanged = nextHead != currentQueuedTarget;
        currentQueuedTarget = nextHead;

        if (destSetter == null) destSetter = GetComponent<AIDestinationSetter>();
        if (destSetter != null && currentQueuedTarget != null && destSetter.target != currentQueuedTarget)
        {
            destSetter.target = currentQueuedTarget;
        }

        if (targetChanged && forceRepathIfChanged)
        {
            traversalPenaltyProvider.Clear();
            currentRerouteRetries = 0;
            if (astarAI == null) astarAI = GetComponent<IAstarAI>();
            if (astarAI != null && currentQueuedTarget != null)
            {
                astarAI.destination = currentQueuedTarget.position;
                astarAI.SearchPath();
            }
        }
    }

    /// <summary>
    /// Evaluates whether the active waypoint/entry at the front of the priority target queue has been reached
    /// and advances through sub-entries until the destination platform's main entry is completed.
    /// </summary>
    void TickPriorityTargetQueue()
    {
        if (currentGroundCollider != null && currentGroundCollider != previousGroundCollider)
        {
            previousGroundCollider = currentGroundCollider;
            PlatformEntries landedPlatform = PlatformEntries.FromCollider(currentGroundCollider);

            // If we landed directly on our active detour platform, complete the detour and route to the player's platform
            if (isFollowingDetourPlatform && landedPlatform != null && landedPlatform == currentAssignedPlatform)
            {
                PlatformEntries completedDetour = currentAssignedPlatform;
                ClearAssignedEntryPath();
                completedPlatformEntries.Clear();
                EnemyFlankCoordinator.Instance?.OnEnemyCompletedDetourPlatform(this, completedDetour);
            }
            // If we are on a short player platform during a detour, don't leave it to detour and come back — engage immediately
            else if (isFollowingDetourPlatform &&
                     EnemyFlankCoordinator.Instance != null &&
                     !EnemyFlankCoordinator.Instance.IsPlayerOnLongPlatform(out PlatformEntries shortPlayerPlat, out _) &&
                     landedPlatform != null && landedPlatform == shortPlayerPlat)
            {
                ClearDetourPlatform();
                completedPlatformEntries.Clear();
                EnemyFlankCoordinator.Instance.NotifyEnemyPlatformStateChanged(this);
            }
            // If we landed on an intermediate linked platform along our current path,
            // advance past already-traversed steps on that platform while preserving our distinct K-shortest route.
            else if (!isFollowingDetourPlatform &&
                landedPlatform != null &&
                currentAssignedPlatform != null &&
                landedPlatform != currentAssignedPlatform &&
                currentAssignedEntryIndex >= 0 &&
                IsPlatformInRemainingPath(landedPlatform))
            {
                int nextIdx = activeEntryStepIndex;
                while (nextIdx < assignedEntryPath.Count && assignedEntryPath[nextIdx].ownerPlatform != landedPlatform)
                {
                    nextIdx++;
                }
                while (nextIdx + 1 < assignedEntryPath.Count && assignedEntryPath[nextIdx + 1].ownerPlatform == landedPlatform)
                {
                    nextIdx++;
                }
                if (nextIdx < assignedEntryPath.Count)
                {
                    activeEntryStepIndex = nextIdx;
                }
                SyncActiveEntryTargetFromPath();
            }
            // If we are following a detour and landed on an intermediate linked branch, re-resolve from here.
            else if (isFollowingDetourPlatform &&
                landedPlatform != null &&
                currentAssignedPlatform != null &&
                landedPlatform != currentAssignedPlatform &&
                currentAssignedEntryIndex >= 0 &&
                (IsPlatformInRemainingPath(landedPlatform) ||
                 currentAssignedPlatform.ContainsLinkedPlatformInEntry(currentAssignedEntryIndex, landedPlatform)))
            {
                currentAssignedPlatform.ResolveEntryPath(
                    currentAssignedEntryIndex,
                    transform.position,
                    landedPlatform,
                    assignedEntryPath,
                    detourAvoidPlatform);
                activeEntryStepIndex = 0;
                SyncActiveEntryTargetFromPath();
            }
            else if (!isFollowingDetourPlatform)
            {
                // Landing on an unexpected platform resets completed entries and triggers fresh shortest-diverse routing
                completedPlatformEntries.Clear();
                EnemyFlankCoordinator.Instance?.NotifyEnemyPlatformStateChanged(this);
            }
        }

        if (currentAssignedPlatform != null && activeEntryStepIndex < assignedEntryPath.Count)
        {
            SyncActiveEntryTargetFromPath();

            if (activeEntryStepIndex < assignedEntryPath.Count)
            {
                PlatformEntries.EntryWaypointStep step = assignedEntryPath[activeEntryStepIndex];
                if (step.target != null)
                {
                    float distToEntry = Vector2.Distance(transform.position, step.target.position);
                    bool reached;

                    if (step.isPlatformMainEntry && step.ownerPlatform != null)
                    {
                        float platformTopY = step.ownerPlatform.GetPlatformWorldBounds().max.y;
                        bool reachedHeight = FeetY >= platformTopY - 0.65f || currentGroundCollider == step.ownerPlatform.PlatformCollider;
                        reached = distToEntry <= entryReachDistance && reachedHeight;
                    }
                    else
                    {
                        reached = distToEntry <= entryReachDistance;
                    }

                    if (reached)
                    {
                        activeEntryStepIndex++;
                        if (activeEntryStepIndex >= assignedEntryPath.Count)
                        {
                            if (isFollowingDetourPlatform)
                            {
                                PlatformEntries completedDetour = currentAssignedPlatform;
                                ClearAssignedEntryPath();
                                completedPlatformEntries.Clear();
                                EnemyFlankCoordinator.Instance?.OnEnemyCompletedDetourPlatform(this, completedDetour);
                            }
                            else
                            {
                                // Reached the destination platform's final entry: mark complete and dequeue!
                                completedPlatformEntries.Add(currentAssignedPlatform);
                                ClearAssignedEntryPath();
                                EnemyFlankCoordinator.Instance?.NotifyEnemyPlatformStateChanged(this);
                            }
                        }
                        else
                        {
                            SyncActiveEntryTargetFromPath();
                        }
                    }
                }
            }
        }

        if (currentQueuedTarget == null)
        {
            EnemyFlankCoordinator.Instance?.EnsureEnemyHasTarget(this);
        }

        RebuildPriorityQueueAndApplyTarget(true);
    }

    void FindTarget()
    {
        if (target == null)
        {
            target = Object.FindFirstObjectByType<PlayerCombat>();
            if (target != null)
            {
                targetWarp = target.GetComponent<TimeWarp>();
                PlayerTargetPoints.GetOrCreate(target.transform);
            }
        }

        if (destSetter == null) destSetter = GetComponent<AIDestinationSetter>();
        if (currentQueuedTarget != null && destSetter != null && destSetter.target != currentQueuedTarget)
        {
            destSetter.target = currentQueuedTarget;
        }
    }

    /// <summary>
    /// Brief recovery pause after shoving the player away so the enemy does not immediately
    /// start a phantom swing on the same frame as the defensive push.
    /// </summary>
    public void OnDefensivePushTriggered()
    {
        attack1CooldownTimer = Mathf.Max(attack1CooldownTimer, 0.45f);
        attack2CooldownTimer = Mathf.Max(attack2CooldownTimer, 0.45f);
        dashCooldownTimer = Mathf.Max(dashCooldownTimer, 0.35f);
    }

    void Update()
    {
        if (pendingSamePathDetour)
        {
            pendingSamePathDetour = false;
            var coordinator = EnemyFlankCoordinator.Instance;
            bool assignedDetour = coordinator != null && coordinator.TryAssignSamePathDetour(this);
            if (!assignedDetour && overlappingNodesBuffer.Count > 0 && currentRerouteRetries < maxAlternatePathRetries)
            {
                currentRerouteRetries++;
                traversalPenaltyProvider.AddPenalties(overlappingNodesBuffer, sharedPathNodePenalty * (uint)currentRerouteRetries);
                pendingDuplicatePathReroute = true;
            }
        }

        if (pendingDuplicatePathReroute)
        {
            pendingDuplicatePathReroute = false;
            if (astarAI == null) astarAI = GetComponent<IAstarAI>();
            if (astarAI != null && currentQueuedTarget != null && !astarAI.pathPending)
            {
                isReroutingDuplicatePath = true;
                astarAI.destination = currentQueuedTarget.position;
                astarAI.SearchPath();
                isReroutingDuplicatePath = false;
            }
        }

        if (dashCooldownTimer > 0f) dashCooldownTimer -= Time.deltaTime;
        if (attack1CooldownTimer > 0f) attack1CooldownTimer -= Time.deltaTime;
        if (attack2CooldownTimer > 0f) attack2CooldownTimer -= Time.deltaTime;
        if (platformDropCooldownTimer > 0f) platformDropCooldownTimer -= Time.deltaTime;

        if (anim != null)
        {
            bool animGrounded = grounded || (ungroundedTimer < airborneAnimGrace && rb.linearVelocity.y <= 1.0f);
            anim.SetBool(H_Grounded, animGrounded);
            anim.SetFloat(H_VelY, rb.linearVelocity.y);
        }
    }

    void FixedUpdate()
    {
        if (enemy.IsDead || enemy.IsStunned)
        {
            enemy.IsLocomotionControlled = false;
            dashTimer = 0f;
            return;
        }

        UpdatePlatformPassThrough();
        UpdateGrounded();

        if (grounded)
            ungroundedTimer = 0f;
        else
            ungroundedTimer += Time.fixedDeltaTime;

        if (!grounded && extraGravity > 0f)
        {
            rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
        }

        if (target == null) FindTarget();

        if (target == null || target.IsDead)
        {
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        TickPriorityTargetQueue();

        bool targetingPlatformEntryFirst = currentQueuedTarget != null && currentQueuedTarget == assignedPlatformEntryTarget;
        Vector3 activeTargetPos = currentQueuedTarget != null
            ? currentQueuedTarget.position
            : (assignedTargetTransform != null ? assignedTargetTransform.position : target.transform.position);

        float dxToPlayer = target.transform.position.x - transform.position.x;
        float absDxToPlayer = Mathf.Abs(dxToPlayer);
        float dyToPlayer = target.transform.position.y - transform.position.y;
        int dirToPlayer = dxToPlayer >= 0f ? 1 : -1;

        float dxToQueued = activeTargetPos.x - transform.position.x;
        float absDxToQueued = Mathf.Abs(dxToQueued);
        float dyToQueued = activeTargetPos.y - transform.position.y;
        int dirToQueued = dxToQueued >= 0f ? 1 : -1;

        if (absDxToPlayer > aggroRange && absDxToQueued > aggroRange)
        {
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        enemy.IsLocomotionControlled = true;

        if (dashTimer > 0f)
        {
            dashTimer -= Time.fixedDeltaTime;
        }

        // While swinging: Attack1 plants feet on the ground; Attack2 keeps airborne momentum.
        if (enemy.IsAttacking)
        {
            if (mainAttackIsJumpOnPlayer)
            {
                if (!jumpAttackLaunched)
                {
                    jumpWindupTimer -= Time.fixedDeltaTime;
                    if (jumpWindupTimer <= 0f)
                    {
                        jumpAttackLaunched = true;
                        grounded = false;
                        ungroundedTimer = airborneAnimGrace;
                        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
                        float launchVy = jumpVelocity;
                        if (dyToQueued > 0.5f)
                        {
                            float neededVy = Mathf.Sqrt(2f * gravity * (dyToQueued + 0.85f));
                            launchVy = Mathf.Max(launchVy, neededVy);
                        }
                        float flightTime = Mathf.Max(0.35f, (2f * launchVy) / Mathf.Max(gravity, 1f));
                        float vx = Mathf.Clamp(dxToQueued / flightTime, -dashSpeed, dashSpeed);
                        rb.linearVelocity = new Vector2(vx, launchVy);
                        UpdatePlatformPassThrough();
                    }
                    else
                    {
                        BrakeHorizontal();
                    }
                }
                else if (grounded && rb.linearVelocity.y <= 0.1f)
                {
                    BrakeHorizontal();
                }
                return;
            }

            if (enemy.CurrentAttackIndex == 0 && grounded)
                BrakeHorizontal();
            return;
        }

        enemy.SetFacing(targetingPlatformEntryFirst && absDxToQueued > 0.2f ? dirToQueued : dirToPlayer);

        bool playerExecutingTeleport = targetWarp != null && (targetWarp.IsExecuting || targetWarp.IsSlowing);

        if (!grounded)
        {
            if (mainAttackIsJumpOnPlayer || onlyJumpBetweenPlatforms) return;

            float effectiveJumpAttackRange = Mathf.Min(jumpAttackRange, 3.0f);
            if (!playerExecutingTeleport &&
                !airAttackTriggered &&
                attack2CooldownTimer <= 0f &&
                rb.linearVelocity.y <= 3.5f &&
                absDxToPlayer <= effectiveJumpAttackRange &&
                Mathf.Abs(dyToPlayer) <= 2.4f)
            {
                airAttackTriggered = true;
                attack2CooldownTimer = attack2Cooldown;
                enemy.Attack(1);
            }
            return;
        }

        // If the priority queue head is currently a PlatformEntries target (e.g. enemy is on a different platform),
        // navigate directly toward that platform entry first!
        if (targetingPlatformEntryFirst)
        {
            EnemyFlankCoordinator coord = EnemyFlankCoordinator.Instance;
            float sepEntry = coord != null ? coord.ComputeHorizontalSeparation(this, separationRadius, separationWeight) : 0f;

            if (dyToQueued > minJumpElevation && dyToQueued <= maxJumpElevation && dashCooldownTimer <= 0f && absDxToQueued <= flankJumpRange + 5f)
            {
                JumpToPlatform(activeTargetPos.x, dyToQueued);
                return;
            }

            if (dyToQueued < -minDropElevation && currentPlatform != null && absDxToQueued <= 2.5f)
            {
                DropThroughPlatform();
                return;
            }

            if (NeedsHorizontalPlatformGapJump(activeTargetPos.x, dyToQueued, dirToQueued))
            {
                JumpToPlatform(activeTargetPos.x, Mathf.Max(0f, dyToQueued));
                return;
            }
            else if (!onlyJumpBetweenPlatforms && absDxToQueued > farRange && dashCooldownTimer <= 0f && Mathf.Abs(dyToQueued) <= 2.5f)
            {
                StartJumpDash(dirToQueued);
                return;
            }

            if (absDxToQueued <= 0.35f && Mathf.Abs(sepEntry) < 0.1f)
            {
                BrakeHorizontal();
            }
            else
            {
                float desiredDir = absDxToQueued > 0.35f ? dirToQueued : 0f;
                float desiredVx = Mathf.Clamp(desiredDir * walkSpeed + sepEntry, -walkSpeed, walkSpeed);
                MoveHorizontalToward(desiredVx);
            }
            return;
        }

        // Grounded decisions when targeting the Player slot (Priority 1)
        if (mainAttackIsJumpOnPlayer)
        {
            if (absDxToPlayer <= jumpAttackMaxRange && dyToQueued >= -8.0f && dyToQueued <= maxJumpElevation)
            {
                BrakeHorizontal();
                if (!playerExecutingTeleport && attack2CooldownTimer <= 0f)
                {
                    attack2CooldownTimer = attack2Cooldown;
                    jumpWindupTimer = jumpAttackWindup;
                    jumpAttackLaunched = false;
                    enemy.Attack(1);
                }
            }
            else if (dyToQueued < -minDropElevation && currentPlatform != null)
            {
                DropThroughPlatform();
            }
            else
            {
                var v = rb.linearVelocity;
                v.x = Mathf.MoveTowards(v.x, dirToQueued * walkSpeed, walkAccel * Time.fixedDeltaTime);
                rb.linearVelocity = v;
            }
            return;
        }

        EnemyFlankCoordinator coordinator = EnemyFlankCoordinator.Instance;
        bool onDifferentPlatform = coordinator != null && coordinator.IsEnemyOnDifferentPlatform(this);
        int assignedSide = assignedSlot == PlayerTargetSlot.Left ? -1 : 1;
        int slotIndex = 0;
        float targetX = activeTargetPos.x;
        if (coordinator != null)
        {
            coordinator.TryGetSurroundTarget(this, target.transform, out assignedSide, out slotIndex, out targetX);
        }

        int currentSide = transform.position.x < target.transform.position.x ? -1 : 1;

        // Platform navigation: jump toward elevated platform/target
        bool canJumpToElevatedTarget = !onlyJumpBetweenPlatforms || onDifferentPlatform;
        if (canJumpToElevatedTarget && dyToQueued > minJumpElevation && dyToQueued <= maxJumpElevation && dashCooldownTimer <= 0f && absDxToPlayer <= flankJumpRange + 5f)
        {
            JumpToPlatform(targetX, dyToQueued);
            return;
        }

        if (onlyJumpBetweenPlatforms && onDifferentPlatform && NeedsHorizontalPlatformGapJump(targetX, dyToQueued, dirToPlayer))
        {
            JumpToPlatform(targetX, Mathf.Max(0f, dyToQueued));
            return;
        }

        // Platform navigation: drop down through platform toward lower target
        if (dyToQueued < -minDropElevation && currentPlatform != null)
        {
            DropThroughPlatform();
            return;
        }

        if (currentSide != assignedSide)
        {
            bool canVault = !onlyJumpBetweenPlatforms &&
                            absDxToPlayer <= flankJumpRange &&
                            dashCooldownTimer <= 0f &&
                            Mathf.Abs(dyToQueued) <= 2.2f &&
                            (coordinator == null || coordinator.HasSideClearance(target.transform.position, assignedSide, meleeHoldDist + 0.4f));

            if (canVault)
            {
                StartJumpDash(assignedSide);
            }
            else if (!onlyJumpBetweenPlatforms && absDxToPlayer > farRange && dashCooldownTimer <= 0f)
            {
                StartJumpDash(dirToPlayer);
            }
            else if (absDxToPlayer <= meleeRange && Mathf.Abs(dyToQueued) <= 3.0f)
            {
                BrakeHorizontal();
                if (!playerExecutingTeleport && attack1CooldownTimer <= 0f)
                {
                    attack1CooldownTimer = attack1Cooldown;
                    enemy.Attack(0);
                }
            }
            else
            {
                MoveHorizontalToward(dirToPlayer * walkSpeed);
            }
            return;
        }

        float distToSlot = targetX - transform.position.x;
        float absDistToSlot = Mathf.Abs(distToSlot);
        float sep = coordinator != null ? coordinator.ComputeHorizontalSeparation(this, separationRadius, separationWeight) : 0f;

        if (slotIndex == 0 && absDxToPlayer <= meleeRange && Mathf.Abs(dyToQueued) <= 3.0f)
        {
            if (absDxToPlayer < minPersonalSpace)
            {
                MoveHorizontalToward(-dirToPlayer * walkSpeed * 0.75f);
            }
            else
            {
                BrakeHorizontal();
            }

            if (!playerExecutingTeleport && attack1CooldownTimer <= 0f)
            {
                attack1CooldownTimer = attack1Cooldown;
                enemy.Attack(0);
            }
        }
        else if (!onlyJumpBetweenPlatforms && absDxToPlayer > farRange && dashCooldownTimer <= 0f)
        {
            int dashDir = distToSlot >= 0f ? 1 : -1;
            StartJumpDash(dashDir);
        }
        else if (absDistToSlot <= 0.35f && Mathf.Abs(sep) < 0.1f)
        {
            if (dyToQueued < -minDropElevation)
            {
                MoveHorizontalToward(dirToPlayer * walkSpeed);
            }
            else
            {
                BrakeHorizontal();
            }
        }
        else
        {
            float desiredDir = absDistToSlot > 0.35f ? Mathf.Sign(distToSlot) : 0f;
            float desiredVx = Mathf.Clamp(desiredDir * walkSpeed + sep, -walkSpeed, walkSpeed);
            MoveHorizontalToward(desiredVx);
        }
    }

    bool NeedsHorizontalPlatformGapJump(float targetPosX, float dyToTarget, int moveDir)
    {
        if (currentGroundCollider == null || dashCooldownTimer > 0f || moveDir == 0) return false;
        if (dyToTarget < -minDropElevation || dyToTarget > maxJumpElevation) return false;

        Bounds groundBounds = currentGroundCollider.bounds;
        float edgeX = moveDir > 0 ? groundBounds.max.x : groundBounds.min.x;
        bool targetPastEdge = (targetPosX - edgeX) * moveDir > 0.35f;
        if (!targetPastEdge) return false;

        float distToEdge = (edgeX - transform.position.x) * moveDir;
        return distToEdge <= 1.1f;
    }

    void JumpToPlatform(float destX, float elevDy)
    {
        dashTimer = dashDuration;
        dashCooldownTimer = dashCooldown;
        airAttackTriggered = false;
        grounded = false;
        ungroundedTimer = airborneAnimGrace;

        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
        float targetHeight = Mathf.Max(1.5f, elevDy + 0.85f);
        float reqVy = Mathf.Sqrt(2f * gravity * targetHeight);
        float tApex = reqVy / gravity;

        float reqVx = Mathf.Clamp((destX - transform.position.x) / tApex, -dashSpeed, dashSpeed);
        rb.linearVelocity = new Vector2(reqVx, reqVy);
        UpdatePlatformPassThrough();
    }

    void DropThroughPlatform()
    {
        if (currentPlatform != null && platformDropCooldownTimer <= 0f)
        {
            currentPlatform.DropThrough(box, 0.45f);
            platformDropCooldownTimer = 0.5f;
            dashCooldownTimer = Mathf.Max(dashCooldownTimer, 0.35f);
            grounded = false;
            ungroundedTimer = airborneAnimGrace;
            var v = rb.linearVelocity;
            v.y = -2.5f;
            rb.linearVelocity = v;
        }
    }

    void UpdatePlatformPassThrough()
    {
        if (box == null) return;
        float vy = rb.linearVelocity.y;
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p != null) p.UpdatePassThrough(box, vy, allowPlatformEdgePassThrough);
        }
    }

    void StartJumpDash(int dashDir)
    {
        dashTimer = dashDuration;
        dashCooldownTimer = dashCooldown;
        airAttackTriggered = false;
        grounded = false;
        ungroundedTimer = airborneAnimGrace;
        rb.linearVelocity = new Vector2(dashDir * dashSpeed, jumpVelocity);
        UpdatePlatformPassThrough();
    }

    void MoveHorizontalToward(float targetVelX)
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, targetVelX, walkAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void BrakeHorizontal()
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, walkAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void UpdateGrounded()
    {
        if (box == null)
        {
            grounded = false;
            currentPlatform = null;
            currentGroundCollider = null;
            return;
        }

        Bounds b = box.bounds;
        Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.85f), 0.05f, Mathf.Max(0.05f, b.extents.z * 0.5f));
        Vector3 origin = new Vector3(b.center.x, b.min.y + groundCastLift, b.center.z);
        float dist = groundCastLift + groundCheckDist;

        int hitCount = Physics.BoxCastNonAlloc(origin, halfExtents, Vector3.down, groundHits, Quaternion.identity, dist, groundMask, QueryTriggerInteraction.Ignore);
        bool foundGround = false;
        Collider bestCol = null;
        float bestDist = float.PositiveInfinity;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider == null || hit.collider == box) continue;
            if (Physics.GetIgnoreCollision(box, hit.collider)) continue;
            if (hit.normal.y < minGroundNormalY) continue;
            if (hit.distance < bestDist)
            {
                bestDist = hit.distance;
                bestCol = hit.collider;
                foundGround = true;
            }
        }

        if (foundGround && rb.linearVelocity.y <= 0.5f)
        {
            bool wasGrounded = grounded;
            grounded = true;
            currentGroundCollider = bestCol;
            lastGroundCollider = bestCol;
            currentPlatform = bestCol != null ? bestCol.GetComponent<OneWayPlatform>() : null;
            if (!wasGrounded) airAttackTriggered = false;
        }
        else
        {
            grounded = false;
            currentGroundCollider = null;
            currentPlatform = null;
        }
    }
}
