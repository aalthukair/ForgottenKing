using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 2.5D knight controller: run, jump, dash/roll, crouch/slide, wall jump.
/// 3D physics (Rigidbody + BoxCollider) constrained to the XY plane.
///
/// Walls are jump-only: being airborne next to one lets you jump off it. There is no
/// wall slide or wall cling. Combat is not implemented; the animator flags and the
/// public hooks at the bottom are left open for enemies later.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class PlayerController : MonoBehaviour
{
    public enum MoveState { Idle, Run, Jump, Fall, Dash, Roll, Crouch, CrouchWalk, Slide }

    [Header("Run")]
    [Tooltip("Top horizontal speed in units/sec. Only enforced while grounded.")]
    public float maxRunSpeed = 9f;
    [Tooltip("Seconds to reach max speed from rest.")]
    public float accelTime = 0.11f;
    [Tooltip("Seconds to come to a stop from max speed.")]
    public float decelTime = 0.08f;
    [Range(0f, 1f)] public float airControl = 0.65f;
    [Tooltip("Speed bled per second in the air with NO input. Keep low: momentum is the point.")]
    public float airDrag = 1.5f;

    [Header("Jump / Gravity")]
    public float jumpHeight = 3.4f;
    public float gravity = 38f;
    [Tooltip("Extra gravity while falling, for a less floaty arc.")]
    public float fallGravityMult = 1.45f;
    [Tooltip("Gravity multiplier when jump is released early.")]
    public float lowJumpMult = 2.2f;
    public float coyoteTime = 0.10f;
    public float jumpBuffer = 0.10f;
    public float maxFallSpeed = 32f;

    [Header("Dash")]
    [Tooltip("Speed at the very start of the dash.")]
    public float dashSpeed = 22f;
    [Tooltip("How long the dash boost lasts before it has decayed to run speed.")]
    public float dashDuration = 0.22f;
    public float dashCooldown = 0.40f;
    [Tooltip("Jumping within this long after a roll/dash ends produces a dash-jump.")]
    public float dashJumpWindow = 0.22f;
    [Tooltip("Extra horizontal speed added on top of run speed for a dash-jump.")]
    public float dashJumpBoost = 7f;

    [Header("Crouch / Slide")]
    [Range(0.1f, 1f)] public float crouchSpeedMult = 0.45f;
    [Tooltip("Speed lost per second while sliding. High = short slide.")]
    public float slideFriction = 16f;
    [Tooltip("Slide ends and becomes a crouch once speed drops below this.")]
    public float slideEndSpeed = 2.0f;
    [Tooltip("Fraction of max run speed required to start a slide instead of a crouch.")]
    [Range(0.5f, 1f)] public float slideEntryThreshold = 0.95f;
    [Tooltip("Crouch-dash slide entry speed as a MULTIPLE OF maxRunSpeed.")]
    [Range(1f, 3f)] public float crouchDashSlideMult = 1.25f;

    [Header("Collision")]
    [Tooltip("Solid level geometry: everything you can stand on or be stopped by.")]
    public LayerMask groundMask = ~0;
    public float groundCheckDist = 0.08f;
    [Tooltip("Minimum surface normal.y for a hit to count as ground, so vertical faces are not floor.")]
    [Range(0f, 1f)] public float minGroundNormalY = 0.5f;
    [Tooltip("How far above the collider base the ground cast starts, so it does not begin overlapping.")]
    public float groundCastLift = 0.10f;

    [Header("Wall Jump")]
    [Tooltip("Layers you can wall-jump off.")]
    public LayerMask wallMask = ~0;
    [Tooltip("How far past the collider edge to look for a wall.")]
    public float wallCheckDist = 0.15f;
    [Tooltip("Minimum |normal.x| for a surface to count as a wall, so floors and slopes are excluded.")]
    [Range(0f, 1f)] public float minWallNormalX = 0.7f;
    public float wallJumpUp = 15f;
    public float wallJumpAway = 11f;
    [Tooltip("Horizontal input is ignored this long after a wall jump, so you actually leave the wall.")]
    public float wallJumpLockTime = 0.16f;

    [Header("Attacking")]
    [Tooltip("Horizontal speed bled per second while an attack plays, on the ground. High = planted.")]
    public float attackFriction = 30f;
    [Tooltip("Fraction of run speed you can still drift toward mid-swing. You can influence " +
             "the slide, but you cannot turn - facing is locked for the whole attack.")]
    [Range(0f, 1f)] public float attackDrift = 0.25f;

    [Header("Facing")]
    [Tooltip("Flip by negating localScale.x instead of SpriteRenderer.flipX. " +
             "Required because the custom Shader Graph material ignores flipX.")]
    public bool flipWithScale = true;

    [Header("Debug")]
    [Tooltip("Non-zero overrides horizontal input. Drives the knight without a focused Game view.")]
    [Range(-1f, 1f)] public float debugMoveX = 0f;
    [Tooltip("Holds crouch while ticked.")]
    public bool debugCrouch = false;
    [Tooltip("Fires one dash, then clears itself.")]
    public bool debugDash = false;
    [Tooltip("Fires one jump, then clears itself.")]
    public bool debugJump = false;
    public MoveState state = MoveState.Idle;

    // --- components ---
    Rigidbody rb;
    BoxCollider box;
    SpriteRenderer sr;
    Animator anim;
    PlayerAudio audioFX;

    // --- input ---
    float inputX;
    bool jumpPressed, jumpHeld, dashPressed, crouchHeld;

    // --- runtime ---
    float velX, velY;
    bool grounded;
    bool blockLeft, blockRight;
    int facing = 1;
    int lastMoveDir = 1;
    float coyoteCounter, jumpBufferCounter;
    float dashTimer, dashCdTimer, dashJumpTimer;
    float queuedSlideSpeed;
    bool dashing, dashStartedGrounded, sliding;
    float baseScaleX = 1f;
    int wallDir;                 // -1 wall on the left, +1 on the right, 0 none
    float wallLockTimer;
    float stunTimer;
    Vector2 pendingKnockback;
    bool hasPendingKnockback;
    float pushTimer;
    float pushDurationTotal;
    float pushTargetDistance;
    int pushDirection;
    float pushInitialVelY;
    bool hasPendingPush;
    readonly RaycastHit[] groundHits = new RaycastHit[8];
    readonly RaycastHit[] wallHits = new RaycastHit[8];

    // --- animator hashes ---
    static readonly int H_Speed        = Animator.StringToHash("Speed");
    static readonly int H_VerticalVel  = Animator.StringToHash("VerticalVelocity");
    static readonly int H_IsGrounded   = Animator.StringToHash("IsGrounded");
    static readonly int H_IsCrouching  = Animator.StringToHash("IsCrouching");
    static readonly int H_IsSliding    = Animator.StringToHash("IsSliding");
    static readonly int H_IsDashing    = Animator.StringToHash("IsDashing");
    static readonly int H_DashGrounded = Animator.StringToHash("DashGrounded");
    static readonly int H_Jump         = Animator.StringToHash("JumpTrigger");
    static readonly int H_Attack       = Animator.StringToHash("AttackTrigger");
    static readonly int H_Hit          = Animator.StringToHash("HitTrigger");
    static readonly int H_IsDead       = Animator.StringToHash("IsDead");

    public bool IsDashing => dashing;
    public bool IsGrounded => grounded;
    public Collider CurrentGroundCollider { get; private set; }
    public int Facing => facing;
    public int LastMoveDir => lastMoveDir;
    public bool IsStunned => stunTimer > 0f || pushTimer > 0f;
    public bool IsBeingPushed => pushTimer > 0f;

    /// <summary>Set by PlayerCombat while a swing is playing. Plants the knight and locks facing.</summary>
    public bool IsAttacking { get; set; }

    /// <summary>Set by PlayerAbilities while a stolen enemy move drives the player's motion.</summary>
    public bool IsAbilityControlled { get; set; }

    public bool IsBlockedAhead(int dir) => BlockedAhead(dir);

    /// <summary>Cancels any active dash/slide/buffer when handing locomotion to an ability.</summary>
    public void CancelDashAndSlide()
    {
        dashing = false;
        sliding = false;
        jumpBufferCounter = 0f;
        dashTimer = 0f;
    }

    /// <summary>Synchronises internal velocity state from the Rigidbody after an ability ends.</summary>
    public void SyncVelocityFromRigidbody()
    {
        if (rb != null)
        {
            velX = rb.linearVelocity.x;
            velY = rb.linearVelocity.y;
        }
        dashing = false;
        sliding = false;
        jumpBufferCounter = 0f;
    }

    /// <summary>Drives the knight's Animator directly while a stolen ability controls movement.</summary>
    public void SetAbilityAnimatorState(float speed, float verticalVel, bool isGrounded, bool isDashing = false, bool dashGrounded = false)
    {
        if (anim == null) return;
        anim.SetFloat(H_Speed, speed);
        anim.SetFloat(H_VerticalVel, verticalVel);
        anim.SetBool(H_IsGrounded, isGrounded);
        anim.SetBool(H_IsCrouching, false);
        anim.SetBool(H_IsSliding, false);
        anim.SetBool(H_IsDashing, isDashing);
        anim.SetBool(H_DashGrounded, dashGrounded);
    }

    public void TriggerJumpAnim()
    {
        if (anim != null) anim.SetTrigger(H_Jump);
    }

    /// <summary>Turn the knight to face a direction immediately (used before an attack).</summary>
    public void SetFacing(int dir)
    {
        facing = dir >= 0 ? 1 : -1;
        lastMoveDir = facing;
        ApplyFacing();
    }

    /// <summary>Turn the knight to face the latest 'a' or 'd' movement direction.</summary>
    public void FaceLatestMoveDirection()
    {
        SetFacing(lastMoveDir);
    }

    /// <summary>
    /// Take control away briefly and shove the player. Used when an enemy lands a hit.
    /// The knockback is applied on the next physics step so it is not overwritten.
    /// </summary>
    public void ApplyStun(float duration, Vector2 knockback)
    {
        stunTimer = Mathf.Max(stunTimer, duration);
        dashing = false;
        sliding = false;
        if (knockback.sqrMagnitude > 0.0001f)
        {
            pendingKnockback = knockback;
            hasPendingKnockback = true;
        }
    }

    /// <summary>
    /// Push the player horizontally by an exact world-unit distance over the given duration.
    /// Used when an enemy pushes the player back to save itself after taking hits.
    /// </summary>
    public void ApplyPush(int direction, float distance, float duration, float upwardVelocity = 0f, float extraStun = 0f)
    {
        pushDirection = direction >= 0 ? 1 : -1;
        pushTargetDistance = Mathf.Max(0f, distance);
        pushDurationTotal = Mathf.Max(0.05f, duration);
        pushTimer = pushDurationTotal;
        pushInitialVelY = upwardVelocity;
        hasPendingPush = true;
        hasPendingKnockback = false;

        stunTimer = Mathf.Max(stunTimer, pushDurationTotal + Mathf.Max(0f, extraStun));
        dashing = false;
        sliding = false;
        SetFacing(-pushDirection);
    }

    void Awake()
    {
        rb   = GetComponent<Rigidbody>();
        box  = GetComponent<BoxCollider>();
        sr   = GetComponentInChildren<SpriteRenderer>();
        anim = GetComponentInChildren<Animator>();
        audioFX = GetComponent<PlayerAudio>();
        baseScaleX = Mathf.Abs(transform.localScale.x);

        rb.useGravity = false;   // we integrate our own, so Dash can ignore it
        rb.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionZ;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;

        // PhysX default friction (0.6) cancels the velocity we write each FixedUpdate the
        // moment we rest on the floor, so the knight would not move on the ground at all.
        // Always enforce zero friction even if an unconfigured PhysicsMaterial asset was
        // assigned on the BoxCollider in the Inspector.
        box.sharedMaterial = new PhysicsMaterial("PlayerFrictionless")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
    }

    void Update()
    {
        if (dashCdTimer > 0f) dashCdTimer -= Time.deltaTime;
        if (dashJumpTimer > 0f) dashJumpTimer -= Time.deltaTime;
        if (wallLockTimer > 0f) wallLockTimer -= Time.deltaTime;
        if (stunTimer > 0f && !(rb != null && rb.isKinematic && pushTimer > 0f))
            stunTimer -= Time.deltaTime;

        if (IsAbilityControlled) return;

        ReadInput();

        if (!dashing && !sliding && !IsAttacking && Mathf.Abs(inputX) > 0.01f && wallLockTimer <= 0f)
        {
            facing = lastMoveDir;
            ApplyFacing();
        }

        if (jumpPressed) jumpBufferCounter = jumpBuffer;
        else jumpBufferCounter -= Time.deltaTime;

        if (dashPressed && dashCdTimer <= 0f && !dashing) StartDash();

        UpdateAnimator();
    }

    void ReadInput()
    {
        inputX = 0f;
        jumpPressed = false;
        dashPressed = false;
        jumpHeld = false;
        crouchHeld = false;

        if (GameMenuUI.IsGameplayBlocked)
        {
            return;
        }

        // Keyboard / Mouse (respects custom bindings in GameSettings)
        bool aPressed = GameSettings.IsKeyboardActionPressed(GameAction.MoveLeft);
        bool dPressed = GameSettings.IsKeyboardActionPressed(GameAction.MoveRight);
        bool aDown = GameSettings.WasKeyboardActionPressedThisFrame(GameAction.MoveLeft);
        bool dDown = GameSettings.WasKeyboardActionPressedThisFrame(GameAction.MoveRight);

        if (aDown) lastMoveDir = -1;
        if (dDown) lastMoveDir = 1;

        if (aPressed && dPressed)
        {
            inputX = lastMoveDir;
        }
        else if (aPressed)
        {
            inputX = -1f;
            lastMoveDir = -1;
        }
        else if (dPressed)
        {
            inputX = 1f;
            lastMoveDir = 1;
        }

        jumpPressed |= GameSettings.WasKeyboardActionPressedThisFrame(GameAction.Jump);
        jumpHeld    |= GameSettings.IsKeyboardActionPressed(GameAction.Jump);
        dashPressed |= GameSettings.WasKeyboardActionPressedThisFrame(GameAction.Dash);
        crouchHeld  |= GameSettings.IsKeyboardActionPressed(GameAction.Crouch);

        // Controller (respects custom bindings in GameSettings)
        if (Gamepad.current != null)
        {
            float gx = GameSettings.ReadGamepadHorizontal();
            if (Mathf.Abs(gx) > 0.2f)
            {
                inputX += gx;
                lastMoveDir = gx > 0f ? 1 : -1;
            }
            jumpPressed |= GameSettings.WasGamepadActionPressedThisFrame(GameAction.Jump);
            jumpHeld    |= GameSettings.IsGamepadActionPressed(GameAction.Jump);
            dashPressed |= GameSettings.WasGamepadActionPressedThisFrame(GameAction.Dash);
            crouchHeld  |= GameSettings.IsGamepadActionPressed(GameAction.Crouch);
        }

        if (Mathf.Abs(debugMoveX) > 0.01f)
        {
            inputX = debugMoveX;
            lastMoveDir = debugMoveX > 0f ? 1 : -1;
        }
        if (debugCrouch) crouchHeld = true;
        if (debugDash) { dashPressed = true; debugDash = false; }
        if (debugJump) { jumpPressed = true; jumpHeld = true; debugJump = false; }

        // Stunned: no control at all, so the knockback actually reads.
        if (IsStunned)
        {
            inputX = 0f;
            jumpPressed = jumpHeld = dashPressed = crouchHeld = false;
        }

        inputX = Mathf.Clamp(inputX, -1f, 1f);
    }

    void FixedUpdate()
    {
        if (rb.isKinematic || IsAbilityControlled) return;

        float dt = Time.fixedDeltaTime;

        var v = rb.linearVelocity;
        velX = v.x;
        velY = v.y;

        Probe();
        UpdateOneWayPlatforms();

        if (pushTimer > 0f)
        {
            if (hasPendingPush)
            {
                if (pushInitialVelY > 0f) velY = pushInitialVelY;
                hasPendingPush = false;
            }

            if (BlockedAhead(pushDirection))
            {
                velX = 0f;
                pushTimer = 0f;
            }
            else
            {
                float prevProgress = 1f - Mathf.Clamp01(pushTimer / pushDurationTotal);
                pushTimer = Mathf.Max(0f, pushTimer - dt);
                float nextProgress = 1f - Mathf.Clamp01(pushTimer / pushDurationTotal);

                // Quadratic ease-out whose discrete step differences sum to pushTargetDistance.
                float prevEase = 1f - (1f - prevProgress) * (1f - prevProgress);
                float nextEase = 1f - (1f - nextProgress) * (1f - nextProgress);
                float stepDist = pushTargetDistance * (nextEase - prevEase);

                velX = dt > 0.0001f ? pushDirection * (stepDist / dt) : 0f;
                if (pushTimer <= 0f) velX = 0f;
            }

            TickGravity(dt);
            rb.linearVelocity = new Vector3(velX, velY, 0f);
            ResolveState();
            return;
        }

        if (hasPendingKnockback)
        {
            velX = pendingKnockback.x;
            velY = pendingKnockback.y;
            hasPendingKnockback = false;
        }

        if (grounded && !dashing) coyoteCounter = coyoteTime;
        else coyoteCounter -= dt;

        // Stunned: gravity still applies, but nothing steers and the shove is preserved.
        if (IsStunned)
        {
            TickGravity(dt);
            rb.linearVelocity = new Vector3(velX, velY, 0f);
            ResolveState();
            return;
        }

        if (dashing)
        {
            TickDash(dt);
            TickJumpOutOfDash();
        }
        else
        {
            TickHorizontal(dt);
            TickJump(dt);
            TickGravity(dt);
        }

        rb.linearVelocity = new Vector3(velX, velY, 0f);

        // IsAttacking locks facing: a swing commits to the direction it started in.
        if (!dashing && !sliding && !IsAttacking && Mathf.Abs(inputX) > 0.01f && wallLockTimer <= 0f)
            facing = lastMoveDir;
        ApplyFacing();

        ResolveState();
    }

    // ---------------- checks ----------------

    void Probe()
    {
        Bounds b = box.bounds;

        // Box-cast DOWN and require a surface that actually faces up.
        //   - the normal test stops vertical faces counting as floor
        //   - the distance test rejects casts that began already overlapping, which Unity
        //     reports as distance 0 with a fabricated straight-up normal
        float castDist = groundCheckDist + groundCastLift;
        Vector3 castHalf = new Vector3(b.extents.x * 0.75f, 0.02f, b.extents.z * 0.85f);
        Vector3 castFrom = new Vector3(b.center.x, b.min.y + groundCastLift, b.center.z);

        grounded = false;
        CurrentGroundCollider = null;
        int n = Physics.BoxCastNonAlloc(castFrom, castHalf, Vector3.down, groundHits,
                                        Quaternion.identity, castDist, groundMask,
                                        QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (groundHits[i].distance <= 0f) continue;
            if (groundHits[i].normal.y < minGroundNormalY) continue;
            grounded = true;
            CurrentGroundCollider = groundHits[i].collider;
            break;
        }

        // Side probes, used to stop a dash burrowing into geometry.
        float lead = 0.15f;
        Vector3 leadHalf = new Vector3(lead * 0.5f, b.extents.y * 0.6f, b.extents.z * 0.85f);
        blockRight = Physics.CheckBox(new Vector3(b.max.x + lead * 0.5f, b.center.y, b.center.z),
                                      leadHalf, Quaternion.identity, groundMask, QueryTriggerInteraction.Ignore);
        blockLeft  = Physics.CheckBox(new Vector3(b.min.x - lead * 0.5f, b.center.y, b.center.z),
                                      leadHalf, Quaternion.identity, groundMask, QueryTriggerInteraction.Ignore);

        // Which side a wall is on. Only looked for in the air, since that is the only
        // time it matters. The side you face wins when walls flank you.
        wallDir = 0;
        if (!grounded && wallLockTimer <= 0f)
        {
            if (WallOn(facing)) wallDir = facing;
            else if (WallOn(-facing)) wallDir = -facing;
        }
    }

    bool BlockedAhead(int dir) => dir > 0 ? blockRight : blockLeft;

    /// <summary>
    /// True if a near-vertical surface sits within wallCheckDist on the given side.
    /// Requires |normal.x| so floors and slopes never register, and rejects casts that
    /// began already overlapping (Unity reports those as distance 0 with a fake normal).
    /// </summary>
    bool WallOn(int dir)
    {
        Bounds b = box.bounds;
        Vector3 half = new Vector3(0.02f, b.extents.y * 0.6f, b.extents.z * 0.85f);
        float dist = b.extents.x + wallCheckDist;

        int n = Physics.BoxCastNonAlloc(b.center, half, Vector3.right * dir, wallHits,
                                        Quaternion.identity, dist, wallMask,
                                        QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (wallHits[i].distance <= 0f) continue;
            if (Mathf.Abs(wallHits[i].normal.x) < minWallNormalX) continue;
            return true;
        }
        return false;
    }

    void ApplyFacing()
    {
        int dir = facing;

        if (flipWithScale)
        {
            var ls = transform.localScale;
            float want = dir < 0 ? -baseScaleX : baseScaleX;
            if (!Mathf.Approximately(ls.x, want))
            {
                ls.x = want;
                transform.localScale = ls;
            }
        }
        else if (sr != null)
        {
            sr.flipX = dir < 0;
        }
    }

    // ---------------- movement ----------------

    void TickHorizontal(float dt)
    {
        if (wallLockTimer > 0f) return;   // wall jump owns horizontal velocity briefly

        if (sliding)
        {
            // A crouch-dash queues its boost here, since StartDash runs in Update.
            if (Mathf.Abs(queuedSlideSpeed) > 0.01f)
            {
                velX = queuedSlideSpeed;
                queuedSlideSpeed = 0f;
            }

            velX = Mathf.MoveTowards(velX, 0f, slideFriction * dt);
            if (Mathf.Abs(velX) <= slideEndSpeed || !grounded || !crouchHeld)
                sliding = false;
            return;
        }

        // Crouching while at or above max run speed starts a slide instead.
        if (grounded && crouchHeld && Mathf.Abs(velX) >= maxRunSpeed * slideEntryThreshold)
        {
            sliding = true;
            return;
        }

        float cap = (grounded && crouchHeld) ? maxRunSpeed * crouchSpeedMult : maxRunSpeed;
        float target = inputX * cap;

        // Mid-swing on the ground: heavy friction plants the knight. Input still drifts
        // him a little, but ApplyFacing refuses to turn, so you cannot pivot out of a swing.
        if (IsAttacking && grounded)
        {
            velX = Mathf.MoveTowards(velX, inputX * maxRunSpeed * attackDrift, attackFriction * dt);
            return;
        }

        if (grounded)
        {
            // The only place speed is pulled back down to maxRunSpeed.
            bool accelerating = Mathf.Abs(target) > 0.01f;
            float rate = accelerating ? maxRunSpeed / Mathf.Max(accelTime, 0.0001f)
                                      : maxRunSpeed / Mathf.Max(decelTime, 0.0001f);
            velX = Mathf.MoveTowards(velX, target, rate * dt);
            return;
        }

        // Airborne: momentum is preserved. Speed above the cap is never bled off for
        // being fast; input only steers, and steering that would slow you in the
        // direction you are already moving is ignored.
        if (Mathf.Abs(inputX) > 0.01f)
        {
            bool sameWay = Mathf.Abs(velX) > 0.01f && Mathf.Sign(inputX) == Mathf.Sign(velX);
            if (sameWay && Mathf.Abs(velX) >= cap) return;

            float rate = (maxRunSpeed / Mathf.Max(accelTime, 0.0001f)) * airControl;
            velX = Mathf.MoveTowards(velX, target, rate * dt);
        }
        else
        {
            velX = Mathf.MoveTowards(velX, 0f, airDrag * dt);
        }
    }

    void TickJump(float dt)
    {
        if (jumpBufferCounter <= 0f) return;

        // Platform drop-through: Crouch + Jump while grounded on a OneWayPlatform
        if (grounded && crouchHeld)
        {
            OneWayPlatform plat = GetStandingOneWayPlatform();
            if (plat != null)
            {
                plat.DropThrough(box, 0.45f);
                velY = -3.5f;
                jumpBufferCounter = 0f;
                coyoteCounter = 0f;
                grounded = false;
                sliding = false;
                return;
            }
        }

        // Coyote wins over a wall: having just run off a ledge that happens to sit
        // beside a wall should still give the ordinary jump.
        if (coyoteCounter <= 0f)
        {
            TryWallJump();
            return;
        }

        velY = Mathf.Sqrt(2f * gravity * Mathf.Max(jumpHeight, 0.01f));

        // Dash-jump: jumping shortly after a roll keeps momentum and adds forward speed.
        bool isDashJump = dashJumpTimer > 0f && !BlockedAhead(facing);
        if (isDashJump)
        {
            velX = facing * (maxRunSpeed + dashJumpBoost);
            dashJumpTimer = 0f;
        }

        jumpBufferCounter = 0f;
        coyoteCounter = 0f;
        sliding = false;
        if (anim != null) anim.SetTrigger(H_Jump);
        if (audioFX != null) audioFX.PlayJump(isDashJump);
    }

    OneWayPlatform GetStandingOneWayPlatform()
    {
        for (int i = 0; i < groundHits.Length; i++)
        {
            if (groundHits[i].collider != null)
            {
                var plat = groundHits[i].collider.GetComponent<OneWayPlatform>();
                if (plat != null) return plat;
            }
        }
        if (box != null)
        {
            return OneWayPlatform.GetPlatformUnder(transform.position, 1.5f);
        }
        return null;
    }

    void UpdateOneWayPlatforms()
    {
        if (box == null) return;
        float vy = velY;
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p != null) p.UpdatePassThrough(box, vy);
        }
    }

    void TickGravity(float dt)
    {
        float g = gravity;
        if (velY < 0f) g *= fallGravityMult;
        else if (velY > 0f && !jumpHeld) g *= lowJumpMult;

        velY -= g * dt;
        if (velY < -maxFallSpeed) velY = -maxFallSpeed;

        if (grounded && velY < 0f) velY = -2f;   // keep pinned to the floor
    }

    // ---------------- dash ----------------

    void StartDash()
    {
        int dir = Mathf.Abs(inputX) > 0.1f ? (inputX > 0f ? 1 : -1) : facing;

        if (BlockedAhead(dir)) return;   // nose against something solid: refuse

        facing = dir;
        lastMoveDir = dir;
        dashCdTimer = dashCooldown;

        // Dashing out of a crouch goes straight into a boosted slide, never a roll.
        if (grounded && crouchHeld)
        {
            dashing = false;
            sliding = true;
            queuedSlideSpeed = dir * maxRunSpeed * crouchDashSlideMult;
            return;
        }

        dashing = true;
        dashStartedGrounded = grounded;
        dashTimer = dashDuration;
        sliding = false;
        if (audioFX != null) audioFX.PlayDash(dashStartedGrounded);
    }

    void TickDash(float dt)
    {
        dashTimer -= dt;

        if (BlockedAhead(facing))
        {
            velX = 0f;
            EndDash();
            return;
        }

        float t = 1f - Mathf.Clamp01(dashTimer / Mathf.Max(dashDuration, 0.0001f));
        velX = facing * Mathf.Lerp(dashSpeed, maxRunSpeed, t);

        // No gravity during the dash. A ground dash keeps a light downward pin so the
        // ground check cannot flicker, which otherwise made Roll/Dash strobe.
        velY = dashStartedGrounded ? -2f : 0f;

        if (dashTimer <= 0f) EndDash();
    }

    /// <summary>
    /// Airborne beside a wall: launch up and AWAY from it. Input is locked briefly so
    /// holding toward the wall cannot drag you straight back onto it.
    /// </summary>
    bool TryWallJump()
    {
        if (grounded || wallDir == 0) return false;

        int away = -wallDir;
        velX = away * wallJumpAway;
        velY = wallJumpUp;
        facing = away;
        lastMoveDir = away;
        wallLockTimer = wallJumpLockTime;
        jumpBufferCounter = 0f;
        coyoteCounter = 0f;
        if (anim != null) anim.SetTrigger(H_Jump);
        if (audioFX != null) audioFX.PlayWallJump();
        return true;
    }

    /// <summary>Jump straight out of a dash, keeping its horizontal momentum.</summary>
    void TickJumpOutOfDash()
    {
        if (jumpBufferCounter <= 0f) return;

        // Mid-air next to a wall, a dash can be cancelled into a wall jump too.
        if (!grounded && coyoteCounter <= 0f)
        {
            if (wallDir != 0 && TryWallJump()) EndDash();
            return;
        }

        EndDash();
        dashJumpTimer = 0f;   // momentum is already carried; no second boost on top

        velY = Mathf.Sqrt(2f * gravity * Mathf.Max(jumpHeight, 0.01f));
        jumpBufferCounter = 0f;
        coyoteCounter = 0f;
        sliding = false;
        if (anim != null) anim.SetTrigger(H_Jump);
        if (audioFX != null) audioFX.PlayJump(true);
    }

    void EndDash()
    {
        dashing = false;
        if (dashStartedGrounded) dashJumpTimer = dashJumpWindow;
    }

    // ---------------- state + animator ----------------

    void ResolveState()
    {
        if (dashing)          state = dashStartedGrounded ? MoveState.Roll : MoveState.Dash;
        else if (sliding)     state = MoveState.Slide;
        else if (!grounded)  state = velY > 0.01f ? MoveState.Jump : MoveState.Fall;
        else if (crouchHeld) state = Mathf.Abs(velX) > 0.1f ? MoveState.CrouchWalk : MoveState.Crouch;
        else                 state = Mathf.Abs(velX) > 0.1f ? MoveState.Run : MoveState.Idle;
    }

    void UpdateAnimator()
    {
        if (anim == null) return;
        anim.SetFloat(H_Speed, Mathf.Abs(velX));
        anim.SetFloat(H_VerticalVel, velY);
        anim.SetBool(H_IsGrounded, grounded);
        anim.SetBool(H_IsCrouching, crouchHeld && grounded && !sliding);
        anim.SetBool(H_IsSliding, sliding);
        anim.SetBool(H_IsDashing, dashing);
        anim.SetBool(H_DashGrounded, dashStartedGrounded);
    }

    // ---------------- hooks left open for combat / enemies later ----------------

    public void TriggerAttack() { if (anim != null) anim.SetTrigger(H_Attack); }
    public void TriggerHit()    { if (anim != null) anim.SetTrigger(H_Hit); }
    public void SetDead(bool dead) { if (anim != null) anim.SetBool(H_IsDead, dead); }

    void OnDrawGizmosSelected()
    {
        var c = GetComponent<BoxCollider>();
        if (c == null) return;
        Bounds b = c.bounds;
        // ground cast volume
        Gizmos.color = Color.green;
        Gizmos.DrawWireCube(new Vector3(b.center.x, b.min.y + groundCastLift - (groundCheckDist + groundCastLift) * 0.5f, b.center.z),
                            new Vector3(b.size.x * 0.75f, groundCheckDist + groundCastLift, b.size.z * 0.85f));

        // wall-jump reach, both sides
        Gizmos.color = Color.cyan;
        var wallSize = new Vector3(wallCheckDist, b.size.y * 0.6f, b.size.z * 0.85f);
        Gizmos.DrawWireCube(new Vector3(b.max.x + wallCheckDist * 0.5f, b.center.y, b.center.z), wallSize);
        Gizmos.DrawWireCube(new Vector3(b.min.x - wallCheckDist * 0.5f, b.center.y, b.center.z), wallSize);
    }
}
