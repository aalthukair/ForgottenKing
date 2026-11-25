using UnityEngine;

/// <summary>
/// Autonomous AI for the Martial Hero enemy:
/// - Walks toward the player when near.
/// - Jumps and dashes toward the player when far away.
/// - Uses Attack1 (1 damage) in melee range, and Attack2 while jumping toward the player.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class EnemyAI : MonoBehaviour
{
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
    OneWayPlatform currentPlatform;
    Collider currentGroundCollider;
    float platformDropCooldownTimer;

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
        FindTarget();
    }

    void OnEnable()
    {
        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.Register(this);
        }
    }

    void OnDisable()
    {
        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.Unregister(this);
        }
    }

    void FindTarget()
    {
        if (target == null)
        {
            target = Object.FindFirstObjectByType<PlayerCombat>();
            if (target != null) targetWarp = target.GetComponent<TimeWarp>();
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

        float dx = target.transform.position.x - transform.position.x;
        float absDx = Mathf.Abs(dx);
        float dy = target.transform.position.y - transform.position.y;
        int dir = dx >= 0f ? 1 : -1;

        if (absDx > aggroRange)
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
                        float vx = Mathf.Clamp(dx / flightTime, -dashSpeed, dashSpeed);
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

        enemy.SetFacing(dir);

        bool playerExecutingTeleport = targetWarp != null && (targetWarp.IsExecuting || targetWarp.IsSlowing);

        if (!grounded)
        {
            if (mainAttackIsJumpOnPlayer) return;

            // Jumping alone is not an attack. Only start the jumping Attack2 slash (which begins
            // with drawing the blade + red pulse) when close to the player, descending/near apex,
            // and never in reaction to the player's time-warp slow/teleport.
            float effectiveJumpAttackRange = Mathf.Min(jumpAttackRange, 3.0f);
            if (!playerExecutingTeleport &&
                !airAttackTriggered &&
                attack2CooldownTimer <= 0f &&
                rb.linearVelocity.y <= 3.5f &&
                absDx <= effectiveJumpAttackRange &&
                Mathf.Abs(dy) <= 2.4f)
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
            if (absDx <= jumpAttackMaxRange && dy >= -8.0f && dy <= maxJumpElevation)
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
                // Slowly walk toward the player until within jump-pounce range.
                var v = rb.linearVelocity;
                v.x = Mathf.MoveTowards(v.x, dir * walkSpeed, walkAccel * Time.fixedDeltaTime);
                rb.linearVelocity = v;
            }
            return;
        }

        EnemyFlankCoordinator coordinator = EnemyFlankCoordinator.Instance;
        int assignedSide = transform.position.x < target.transform.position.x ? -1 : 1;
        int slotIndex = 0;
        float targetX = target.transform.position.x + assignedSide * meleeHoldDist;
        if (coordinator != null)
        {
            coordinator.TryGetSurroundTarget(this, target.transform, out assignedSide, out slotIndex, out targetX);
        }

        int currentSide = transform.position.x < target.transform.position.x ? -1 : 1;

        // Platform navigation: jump toward elevated platform/target
        if (dy > minJumpElevation && dy <= maxJumpElevation && dashCooldownTimer <= 0f && absDx <= flankJumpRange + 5f)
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
            // Assigned to the opposite side of the player: vault over when in range and level,
            // otherwise close distance or take an opportunistic swing if right in front.
            bool canVault = absDx <= flankJumpRange &&
                            dashCooldownTimer <= 0f &&
                            Mathf.Abs(dy) <= 2.2f &&
                            (coordinator == null || coordinator.HasSideClearance(target.transform.position, assignedSide, meleeHoldDist + 0.4f));

            if (canVault)
            {
                StartJumpDash(assignedSide);
            }
            else if (absDx > farRange && dashCooldownTimer <= 0f)
            {
                StartJumpDash(dir);
            }
            else if (absDx <= meleeRange && Mathf.Abs(dy) <= 3.0f)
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
                MoveHorizontalToward(dir * walkSpeed);
            }
            return;
        }

        float distToSlot = targetX - transform.position.x;
        float absDistToSlot = Mathf.Abs(distToSlot);
        float sep = coordinator != null ? coordinator.ComputeHorizontalSeparation(this, separationRadius, separationWeight) : 0f;

        if (slotIndex == 0 && absDx <= meleeRange && Mathf.Abs(dy) <= 3.0f)
        {
            if (absDx < minPersonalSpace)
            {
                // Too close to the player: step back toward optimal melee hold distance.
                MoveHorizontalToward(-dir * walkSpeed * 0.75f);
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
        else if (absDx > farRange && dashCooldownTimer <= 0f)
        {
            // Far away: jump and dash toward our surround slot.
            int dashDir = distToSlot >= 0f ? 1 : -1;
            StartJumpDash(dashDir);
        }
        else if (absDistToSlot <= 0.35f && Mathf.Abs(sep) < 0.1f)
        {
            // If target is far below and on a solid ledge without one-way drop-through,
            // walk towards the ledge to drop down rather than braking in place forever.
            if (dy < -minDropElevation)
            {
                MoveHorizontalToward(dir * walkSpeed);
            }
            else
            {
                BrakeHorizontal();
            }
        }
        else
        {
            // Move into assigned surround slot while maintaining ally separation.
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
