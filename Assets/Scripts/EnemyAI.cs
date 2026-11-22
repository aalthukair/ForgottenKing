using System.Collections.Generic;
using UnityEngine;
using Pathfinding;

/// <summary>
/// Autonomous AI for the Martial Hero enemy:
/// - Targets one of the player's directional target points (Left/Right for Horizontal enemies, Top/Down for Vertical enemies).
/// - Ensures no two enemies follow the same A* path (rerouting when path overlap exceeds the similarity slider percentage).
/// - Walks toward the assigned target when near; jumps and dashes when far away.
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
    [Tooltip("If this enemy's path overlaps more than this percentage with another enemy's path, it is considered the same path and will reroute.")]
    [Range(0f, 100f)]
    public float samePathThresholdPercent = 90f;
    [Tooltip("Traversal cost penalty added to shared path nodes when rerouting away from a duplicate path.")]
    public uint sharedPathNodePenalty = 15000;
    [Tooltip("Maximum alternate path recalculation attempts per cycle when avoiding an identical path.")]
    [Range(1, 5)]
    public int maxAlternatePathRetries = 2;

    [Header("Assigned Target (Read-Only)")]
    public PlayerTargetSlot assignedSlot = PlayerTargetSlot.Left;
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

    [Header("Platform Navigation")]
    [Tooltip("Minimum vertical elevation difference to trigger a jump toward an elevated platform or target.")]
    public float minJumpElevation = 1.2f;
    [Tooltip("Maximum vertical elevation difference the enemy can jump to reach a platform.")]
    public float maxJumpElevation = 10.5f;
    [Tooltip("Minimum vertical drop to consider dropping down from an elevated platform.")]
    public float minDropElevation = 1.5f;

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
    float platformDropCooldownTimer;

    readonly SharedPathPenaltyProvider traversalPenaltyProvider = new SharedPathPenaltyProvider();
    readonly HashSet<GraphNode> overlappingNodesBuffer = new HashSet<GraphNode>();
    int currentRerouteRetries;
    bool isReroutingDuplicatePath;

    bool grounded = true;
    public bool IsGrounded => grounded;
    public bool IsActiveForCoordination => enabled && gameObject.activeInHierarchy && enemy != null && !enemy.IsDead;
    public bool IsAttackingOrStunned => enemy != null && (enemy.IsAttacking || enemy.IsStunned);
    float dashTimer;
    float dashCooldownTimer;
    float attack1CooldownTimer;
    float attack2CooldownTimer;
    bool airAttackTriggered;
    float jumpWindupTimer;
    bool jumpAttackLaunched;

    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY     = Animator.StringToHash("VelY");

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        anim = GetComponentInChildren<Animator>();
        destSetter = GetComponent<AIDestinationSetter>();
        seeker = GetComponent<Seeker>();
        astarAI = GetComponent<IAstarAI>();
        FindTarget();
    }

    void OnEnable()
    {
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

    void OnPreProcessPath(Path p)
    {
        if (p == null) return;
        if (!isReroutingDuplicatePath)
        {
            // Normal periodic repath resets temporary reroute retries,
            // while keeping or refreshing penalties if needed.
            currentRerouteRetries = 0;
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
            samePathThresholdPercent,
            overlappingNodesBuffer);

        if (isSamePath && overlappingNodesBuffer.Count > 0 && currentRerouteRetries < maxAlternatePathRetries)
        {
            currentRerouteRetries++;
            traversalPenaltyProvider.AddPenalties(overlappingNodesBuffer, sharedPathNodePenalty * (uint)currentRerouteRetries);
            if (astarAI != null)
            {
                isReroutingDuplicatePath = true;
                astarAI.SearchPath();
                isReroutingDuplicatePath = false;
            }
        }
    }

    /// <summary>
    /// Called by <see cref="EnemyFlankCoordinator"/> when assigning or redistributing
    /// one of the 4 directional player target points (Left, Right, Top, Down).
    /// </summary>
    public void SetAssignedTarget(PlayerTargetSlot slot, Transform slotTransform)
    {
        assignedSlot = slot;
        assignedTargetTransform = slotTransform;

        if (destSetter == null) destSetter = GetComponent<AIDestinationSetter>();
        if (destSetter != null && slotTransform != null)
        {
            destSetter.target = slotTransform;
        }

        // Clear previous path penalties when target assignment changes and recalculate path
        traversalPenaltyProvider.Clear();
        currentRerouteRetries = 0;
        if (astarAI == null) astarAI = GetComponent<IAstarAI>();
        if (astarAI != null && slotTransform != null)
        {
            astarAI.destination = slotTransform.position;
            astarAI.SearchPath();
        }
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
        if (assignedTargetTransform != null && destSetter != null && destSetter.target != assignedTargetTransform)
        {
            destSetter.target = assignedTargetTransform;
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
        if (dashCooldownTimer > 0f) dashCooldownTimer -= Time.deltaTime;
        if (attack1CooldownTimer > 0f) attack1CooldownTimer -= Time.deltaTime;
        if (attack2CooldownTimer > 0f) attack2CooldownTimer -= Time.deltaTime;
        if (platformDropCooldownTimer > 0f) platformDropCooldownTimer -= Time.deltaTime;

        if (anim != null)
        {
            anim.SetBool(H_Grounded, grounded);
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

        if (assignedTargetTransform != null && destSetter != null && destSetter.target != assignedTargetTransform)
        {
            destSetter.target = assignedTargetTransform;
        }

        Vector3 activeTargetPos = assignedTargetTransform != null ? assignedTargetTransform.position : target.transform.position;
        float dxToPlayer = target.transform.position.x - transform.position.x;
        float absDxToPlayer = Mathf.Abs(dxToPlayer);
        float dy = activeTargetPos.y - transform.position.y;
        int dirToPlayer = dxToPlayer >= 0f ? 1 : -1;

        if (absDxToPlayer > aggroRange)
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
                        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
                        float launchVy = jumpVelocity;
                        if (dy > 0.5f)
                        {
                            float neededVy = Mathf.Sqrt(2f * gravity * (dy + 0.85f));
                            launchVy = Mathf.Max(launchVy, neededVy);
                        }
                        float flightTime = Mathf.Max(0.35f, (2f * launchVy) / Mathf.Max(gravity, 1f));
                        float vx = Mathf.Clamp((activeTargetPos.x - transform.position.x) / flightTime, -dashSpeed, dashSpeed);
                        rb.linearVelocity = new Vector2(vx, launchVy);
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

        enemy.SetFacing(dirToPlayer);

        bool playerExecutingTeleport = targetWarp != null && (targetWarp.IsExecuting || targetWarp.IsSlowing);

        if (!grounded)
        {
            if (mainAttackIsJumpOnPlayer) return;

            float effectiveJumpAttackRange = Mathf.Min(jumpAttackRange, 3.0f);
            if (!playerExecutingTeleport &&
                !airAttackTriggered &&
                attack2CooldownTimer <= 0f &&
                rb.linearVelocity.y <= 3.5f &&
                absDxToPlayer <= effectiveJumpAttackRange &&
                Mathf.Abs(target.transform.position.y - transform.position.y) <= 2.4f)
            {
                airAttackTriggered = true;
                attack2CooldownTimer = attack2Cooldown;
                enemy.Attack(1);
            }
            return;
        }

        // Grounded decisions
        if (mainAttackIsJumpOnPlayer)
        {
            if (absDxToPlayer <= jumpAttackMaxRange && dy >= -8.0f && dy <= maxJumpElevation)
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
            else if (dy < -minDropElevation && currentPlatform != null)
            {
                DropThroughPlatform();
            }
            else
            {
                int moveDir = (activeTargetPos.x - transform.position.x) >= 0f ? 1 : -1;
                var v = rb.linearVelocity;
                v.x = Mathf.MoveTowards(v.x, moveDir * walkSpeed, walkAccel * Time.fixedDeltaTime);
                rb.linearVelocity = v;
            }
            return;
        }

        EnemyFlankCoordinator coordinator = EnemyFlankCoordinator.Instance;
        int assignedSide = assignedSlot == PlayerTargetSlot.Left ? -1 : 1;
        int slotIndex = 0;
        float targetX = activeTargetPos.x;
        if (coordinator != null)
        {
            coordinator.TryGetSurroundTarget(this, target.transform, out assignedSide, out slotIndex, out targetX);
        }

        int currentSide = transform.position.x < target.transform.position.x ? -1 : 1;

        // Platform navigation: jump toward elevated platform/target
        if (dy > minJumpElevation && dy <= maxJumpElevation && dashCooldownTimer <= 0f && absDxToPlayer <= flankJumpRange + 5f)
        {
            JumpToPlatform(targetX, dy);
            return;
        }

        // Platform navigation: drop down through platform toward lower target
        if (dy < -minDropElevation && currentPlatform != null)
        {
            DropThroughPlatform();
            return;
        }

        if (currentSide != assignedSide)
        {
            bool canVault = absDxToPlayer <= flankJumpRange &&
                            dashCooldownTimer <= 0f &&
                            Mathf.Abs(dy) <= 2.2f &&
                            (coordinator == null || coordinator.HasSideClearance(target.transform.position, assignedSide, meleeHoldDist + 0.4f));

            if (canVault)
            {
                StartJumpDash(assignedSide);
            }
            else if (absDxToPlayer > farRange && dashCooldownTimer <= 0f)
            {
                StartJumpDash(dirToPlayer);
            }
            else if (absDxToPlayer <= meleeRange && Mathf.Abs(dy) <= 3.0f)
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

        if (slotIndex == 0 && absDxToPlayer <= meleeRange && Mathf.Abs(dy) <= 3.0f)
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
        else if (absDxToPlayer > farRange && dashCooldownTimer <= 0f)
        {
            int dashDir = distToSlot >= 0f ? 1 : -1;
            StartJumpDash(dashDir);
        }
        else if (absDistToSlot <= 0.35f && Mathf.Abs(sep) < 0.1f)
        {
            if (dy < -minDropElevation)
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

    void JumpToPlatform(float destX, float elevDy)
    {
        dashTimer = dashDuration;
        dashCooldownTimer = dashCooldown;
        airAttackTriggered = false;
        grounded = false;

        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
        float targetHeight = Mathf.Max(1.5f, elevDy + 0.85f);
        float reqVy = Mathf.Sqrt(2f * gravity * targetHeight);
        float tApex = reqVy / gravity;

        float reqVx = Mathf.Clamp((destX - transform.position.x) / tApex, -dashSpeed, dashSpeed);
        rb.linearVelocity = new Vector2(reqVx, reqVy);
    }

    void DropThroughPlatform()
    {
        if (currentPlatform != null && platformDropCooldownTimer <= 0f)
        {
            currentPlatform.DropThrough(box, 0.45f);
            platformDropCooldownTimer = 0.5f;
            dashCooldownTimer = Mathf.Max(dashCooldownTimer, 0.35f);
            grounded = false;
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
            if (p != null) p.UpdatePassThrough(box, vy);
        }
    }

    void StartJumpDash(int dashDir)
    {
        dashTimer = dashDuration;
        dashCooldownTimer = dashCooldown;
        airAttackTriggered = false;
        grounded = false;
        rb.linearVelocity = new Vector2(dashDir * dashSpeed, jumpVelocity);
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

        if (Physics.BoxCast(origin, halfExtents, Vector3.down, out RaycastHit hit, Quaternion.identity, dist, groundMask, QueryTriggerInteraction.Ignore))
        {
            bool wasGrounded = grounded;
            grounded = hit.normal.y >= minGroundNormalY && rb.linearVelocity.y <= 0.5f;
            if (grounded)
            {
                currentGroundCollider = hit.collider;
                currentPlatform = hit.collider != null ? hit.collider.GetComponent<OneWayPlatform>() : null;
                if (!wasGrounded) airAttackTriggered = false;
            }
            else
            {
                currentGroundCollider = null;
                currentPlatform = null;
            }
        }
        else
        {
            grounded = false;
            currentGroundCollider = null;
            currentPlatform = null;
        }
    }
}
