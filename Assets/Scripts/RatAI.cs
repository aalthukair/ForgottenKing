using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Standalone AI for the Rat enemy:
/// - Does NOT use <see cref="EnemyAI"/> or <see cref="EnemyFlankCoordinator"/>.
/// - Moves across and between platforms (via <see cref="PlatformEntries"/>, upward jumps, gap jumps,
///   and <see cref="OneWayPlatform"/> drop-throughs) whenever on a different platform than the player.
/// - Once grounded on the same platform as the player, burrows into the ground, travels underground
///   beneath the player's feet with surface dust tells, and erupts upward to bite the player from below.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class RatAI : MonoBehaviour, IEnemyPushReceiver
{
    public enum State
    {
        SurfaceNavigate,
        BurrowEnter,
        BurrowTravel,
        EmergeTelegraph,
        EmergeAttack,
        SurfaceRecovery
    }

    [Header("Detection & Surface Movement")]
    [Tooltip("Maximum horizontal distance to notice and pursue the player.")]
    public float aggroRange = 60f;
    [Tooltip("Horizontal run speed while moving above ground across platforms.")]
    public float surfaceRunSpeed = 5.4f;
    [Tooltip("Horizontal acceleration while moving on the surface.")]
    public float surfaceAccel = 34f;
    [Tooltip("Extra downward gravity so platform jumps feel snappy.")]
    public float extraGravity = 22f;

    [Header("Platform Navigation")]
    [Tooltip("Distance to consider a PlatformEntries waypoint reached.")]
    public float entryReachDistance = 1.25f;
    [Tooltip("Minimum elevation difference to jump upward to a higher platform.")]
    public float minJumpElevation = 1.1f;
    [Tooltip("Maximum elevation difference the Rat can jump to reach a platform.")]
    public float maxJumpElevation = 16f;
    [Tooltip("Maximum horizontal distance to initiate an upward platform jump.")]
    public float maxJumpHorizontalRange = 11f;
    [Tooltip("Horizontal speed cap while jumping between platforms.")]
    public float jumpHorizontalSpeed = 11.5f;
    [Tooltip("Minimum vertical drop to drop down through a OneWayPlatform.")]
    public float minDropElevation = 1.4f;
    [Tooltip("Cooldown between consecutive platform jumps.")]
    public float jumpCooldown = 0.65f;
    [Tooltip("Allow passing through left/right OneWayPlatform edges when feet are below top surface.")]
    public bool allowPlatformEdgePassThrough = true;

    [Header("Ground Burrow & Under-Attack")]
    [Tooltip("Seconds it takes to dive into the ground.")]
    public float burrowEnterDuration = 0.22f;
    [Tooltip("Horizontal travel speed while burrowed underground.")]
    public float burrowSpeed = 8.4f;
    [Tooltip("Maximum seconds spent underground before surfacing automatically.")]
    public float maxBurrowDuration = 3.5f;
    [Tooltip("Horizontal distance from the player's center to trigger the upward ambush.")]
    public float emergeTriggerWidth = 0.8f;
    [Tooltip("Seconds of dust/sparkle warning right beneath the player's feet before erupting.")]
    public float emergeTelegraphDuration = 0.26f;
    [Tooltip("Upward velocity when bursting out of the ground to bite the player from below.")]
    public float emergeJumpVelocity = 10.5f;
    [Tooltip("Seconds the Rat stays above ground recovering after landing from an emerge attack.")]
    public float postAttackRecoveryTime = 0.85f;
    [Tooltip("Minimum cooldown on the surface before burrowing again.")]
    public float burrowCooldown = 1.35f;
    [Tooltip("Inward horizontal margin from platform edges while burrowed.")]
    public float platformEdgeMargin = 0.45f;

    [Header("Ground Check")]
    [Tooltip("Layers counted as solid ground (Ground=6, Wall=7 -> 192).")]
    public LayerMask groundMask = 192;
    public float groundCheckDist = 0.12f;
    public float groundCastLift = 0.10f;
    [Range(0f, 1f)] public float minGroundNormalY = 0.5f;
    public float airborneAnimGrace = 0.08f;

    [Header("Debug (Read-Only)")]
    public State currentState = State.SurfaceNavigate;

    Enemy enemy;
    Rigidbody rb;
    BoxCollider box;
    SpriteRenderer sr;
    Animator anim;

    PlayerCombat target;
    BoxCollider targetBox;
    TimeWarp targetWarp;
    PlayerTargetPoints targetPoints;

    Collider currentGroundCollider;
    Collider lastGroundCollider;
    OneWayPlatform currentPlatform;
    Collider playerGroundCollider;

    Collider burrowPlatformCollider;
    float burrowSurfaceY;
    float cachedPivotToFeetOffset = 0.7f;
    float baseScaleX = 1f;
    float baseScaleY = 1f;
    float baseScaleZ = 1f;

    PlatformEntries trackedTargetPlatform;
    readonly List<PlatformEntries.EntryWaypointStep> entryPath = new List<PlatformEntries.EntryWaypointStep>(4);
    int entryStepIndex;

    bool grounded;
    float ungroundedTimer;
    float stateTimer;
    float burrowCooldownTimer;
    float jumpCooldownTimer;
    float dropCooldownTimer;
    float dustTrailTimer;
    float playerOffBurrowPlatformTimer;
    float emergeElapsed;

    static PhysicsMaterial sharedFrictionlessMat;
    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY = Animator.StringToHash("VelY");
    readonly RaycastHit[] groundHits = new RaycastHit[8];

    public bool IsGrounded => grounded;
    public bool IsBurrowed => currentState == State.BurrowEnter || currentState == State.BurrowTravel || currentState == State.EmergeTelegraph;
    public Collider CurrentGroundCollider => currentGroundCollider;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        sr = GetComponentInChildren<SpriteRenderer>();
        anim = GetComponentInChildren<Animator>();

        baseScaleX = Mathf.Abs(transform.localScale.x);
        baseScaleY = Mathf.Abs(transform.localScale.y);
        baseScaleZ = transform.localScale.z;

        if (box != null)
        {
            if (sharedFrictionlessMat == null)
            {
                sharedFrictionlessMat = new PhysicsMaterial("RatFrictionless")
                {
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Minimum
                };
            }
            box.sharedMaterial = sharedFrictionlessMat;
            cachedPivotToFeetOffset = Mathf.Max(0.05f, (box.size.y * 0.5f - box.center.y) * baseScaleY);
        }

        FindTarget();
    }

    void Start()
    {
        UpdateGrounded();
    }

    void OnDisable()
    {
        ForceRestoreSurfaceState();
    }

    public void OnDefensivePushTriggered()
    {
        ForceRestoreSurfaceState();
        currentState = State.SurfaceRecovery;
        stateTimer = 0.45f;
        burrowCooldownTimer = Mathf.Max(burrowCooldownTimer, 0.75f);
    }

    /// <summary>
    /// Pure helper used to evaluate whether the Rat and the Player occupy the same platform/surface.
    /// </summary>
    public static bool AreOnSamePlatform(Collider ratGround, float ratFeetY, Collider playerGround, float playerFeetY)
    {
        if (ratGround != null && playerGround != null)
        {
            return ratGround == playerGround;
        }
        return Mathf.Abs(ratFeetY - playerFeetY) <= 1.35f;
    }

    /// <summary>
    /// Pure helper that clamps an underground target X coordinate inside the given platform's world bounds.
    /// </summary>
    public static float ClampBurrowXToPlatform(float desiredX, Bounds platformBounds, float edgeMargin)
    {
        float margin = Mathf.Min(Mathf.Max(0f, edgeMargin), platformBounds.extents.x * 0.8f);
        float minX = platformBounds.min.x + margin;
        float maxX = platformBounds.max.x - margin;
        if (minX > maxX) return platformBounds.center.x;
        return Mathf.Clamp(desiredX, minX, maxX);
    }

    void Update()
    {
        if (burrowCooldownTimer > 0f) burrowCooldownTimer -= Time.deltaTime;
        if (jumpCooldownTimer > 0f) jumpCooldownTimer -= Time.deltaTime;
        if (dropCooldownTimer > 0f) dropCooldownTimer -= Time.deltaTime;

        if (anim != null && !IsBurrowed && (enemy == null || !enemy.IsDead))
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
            ForceRestoreSurfaceState();
            enemy.IsLocomotionControlled = false;
            return;
        }

        if (target == null) FindTarget();
        if (target == null || target.IsDead)
        {
            ForceRestoreSurfaceState();
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        UpdatePlayerGroundCollider();

        if (IsBurrowed)
        {
            enemy.IsLocomotionControlled = true;
            TickBurrowedStates(Time.fixedDeltaTime);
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

        enemy.IsLocomotionControlled = true;

        if (currentState == State.EmergeAttack)
        {
            TickEmergeAttack(Time.fixedDeltaTime);
            return;
        }

        if (currentState == State.SurfaceRecovery)
        {
            stateTimer -= Time.fixedDeltaTime;
            if (grounded) BrakeHorizontal();
            int dir = (target.transform.position.x - transform.position.x) >= 0f ? 1 : -1;
            enemy.SetFacing(dir);
            if (stateTimer <= 0f)
            {
                currentState = State.SurfaceNavigate;
            }
            return;
        }

        TickSurfaceNavigate();
    }

    void TickSurfaceNavigate()
    {
        Vector3 playerPos = target.transform.position;
        float dxToPlayer = playerPos.x - transform.position.x;
        float absDxToPlayer = Mathf.Abs(dxToPlayer);

        if (absDxToPlayer > aggroRange)
        {
            BrakeHorizontal();
            return;
        }

        float ratFeetY = GetFeetY();
        float playerFeetY = GetPlayerFeetY();
        Collider ratRefCol = currentGroundCollider != null ? currentGroundCollider : lastGroundCollider;
        bool samePlatform = AreOnSamePlatform(ratRefCol, ratFeetY, playerGroundCollider, playerFeetY);

        bool playerExecutingTeleport = targetWarp != null && (targetWarp.IsExecuting || targetWarp.IsSlowing);

        // Once grounded on the same platform as the player, dive into the ground to attack from below!
        if (grounded && samePlatform && currentGroundCollider != null)
        {
            ClearPlatformRoute();
            if (burrowCooldownTimer <= 0f && !playerExecutingTeleport && !enemy.IsAttacking)
            {
                StartBurrow(currentGroundCollider);
                return;
            }

            // While waiting briefly for burrow cooldown on the player's platform, keep a small skirmish spacing
            int faceDir = dxToPlayer >= 0f ? 1 : -1;
            enemy.SetFacing(faceDir);
            if (absDxToPlayer < 1.8f)
            {
                MoveHorizontalToward(-faceDir * surfaceRunSpeed * 0.7f);
            }
            else if (absDxToPlayer > 4.2f)
            {
                MoveHorizontalToward(faceDir * surfaceRunSpeed * 0.8f);
            }
            else
            {
                BrakeHorizontal();
            }
            return;
        }

        if (!grounded)
        {
            return;
        }

        // Different platform: navigate between platforms toward the player's platform
        Vector3 navTarget = ResolvePlatformNavigationTarget(ratRefCol, playerPos);
        float dx = navTarget.x - transform.position.x;
        float absDx = Mathf.Abs(dx);
        float dy = navTarget.y - transform.position.y;
        int moveDir = dx >= 0f ? 1 : -1;
        enemy.SetFacing(moveDir);

        if (dy > minJumpElevation && dy <= maxJumpElevation && jumpCooldownTimer <= 0f && absDx <= maxJumpHorizontalRange)
        {
            JumpToPoint(navTarget.x, dy);
            return;
        }

        if (dy < -minDropElevation && currentPlatform != null && absDx <= 2.75f)
        {
            DropThroughCurrentPlatform();
            return;
        }

        if (NeedsHorizontalGapJump(navTarget.x, dy, moveDir))
        {
            JumpToPoint(navTarget.x, Mathf.Max(0f, dy));
            return;
        }

        if (absDx <= 0.3f)
        {
            BrakeHorizontal();
        }
        else
        {
            MoveHorizontalToward(moveDir * surfaceRunSpeed);
        }
    }

    Vector3 ResolvePlatformNavigationTarget(Collider ratCol, Vector3 fallbackPlayerPos)
    {
        PlatformEntries.EnsureRegistryPopulated(false);
        PlatformEntries playerPe = PlatformEntries.FromCollider(playerGroundCollider);
        PlatformEntries ratPe = PlatformEntries.FromCollider(ratCol);

        if (playerPe == null || playerPe == ratPe || playerPe.entries == null || playerPe.entries.Count == 0)
        {
            ClearPlatformRoute();
            return fallbackPlayerPos;
        }

        if (trackedTargetPlatform != playerPe || entryPath.Count == 0 || entryStepIndex >= entryPath.Count)
        {
            trackedTargetPlatform = playerPe;
            entryStepIndex = 0;
            int closestEntryIdx = playerPe.GetClosestEntryIndex(transform.position, out _);
            if (closestEntryIdx >= 0)
            {
                playerPe.ResolveEntryPath(closestEntryIdx, transform.position, ratPe, entryPath);
            }
            else
            {
                entryPath.Clear();
            }
        }

        while (entryStepIndex < entryPath.Count)
        {
            PlatformEntries.EntryWaypointStep step = entryPath[entryStepIndex];
            if (step.target == null)
            {
                entryStepIndex++;
                continue;
            }

            float dist = Vector2.Distance(transform.position, step.target.position);
            bool reached;
            if (step.isPlatformMainEntry && step.ownerPlatform != null)
            {
                float topY = step.ownerPlatform.GetPlatformWorldBounds().max.y;
                bool reachedHeight = GetFeetY() >= topY - 0.65f || currentGroundCollider == step.ownerPlatform.PlatformCollider;
                reached = dist <= entryReachDistance && reachedHeight;
            }
            else
            {
                reached = dist <= entryReachDistance;
            }

            if (reached)
            {
                entryStepIndex++;
                continue;
            }

            return step.target.position;
        }

        return fallbackPlayerPos;
    }

    void ClearPlatformRoute()
    {
        trackedTargetPlatform = null;
        entryPath.Clear();
        entryStepIndex = 0;
    }

    void StartBurrow(Collider groundCol)
    {
        burrowPlatformCollider = groundCol;
        burrowSurfaceY = groundCol.bounds.max.y;
        cachedPivotToFeetOffset = box != null
            ? Mathf.Max(0.05f, (box.size.y * 0.5f - box.center.y) * baseScaleY)
            : 0.7f;

        currentState = State.BurrowEnter;
        stateTimer = Mathf.Max(0.08f, burrowEnterDuration);
        playerOffBurrowPlatformTimer = 0f;
        dustTrailTimer = 0f;

        rb.linearVelocity = Vector3.zero;
        rb.isKinematic = true;

        Vector3 feetPos = new Vector3(transform.position.x, burrowSurfaceY + 0.05f, transform.position.z);
        FXKit.JumpPuff(feetPos);
        FXKit.SlideDust(feetPos, enemy.Facing);
    }

    void TickBurrowedStates(float dt)
    {
        if (burrowPlatformCollider == null || !burrowPlatformCollider.enabled)
        {
            ExitBurrowToSurface(false);
            return;
        }

        Bounds platBounds = burrowPlatformCollider.bounds;
        burrowSurfaceY = platBounds.max.y;

        if (currentState == State.BurrowEnter)
        {
            stateTimer -= dt;
            float t = 1f - Mathf.Clamp01(stateTimer / Mathf.Max(0.01f, burrowEnterDuration));

            // Visually sink and squash into the platform top surface
            float sinkY = Mathf.Lerp(burrowSurfaceY + cachedPivotToFeetOffset, burrowSurfaceY - 0.15f, t);
            transform.position = new Vector3(transform.position.x, sinkY, transform.position.z);
            float scaleY = Mathf.Lerp(baseScaleY, baseScaleY * 0.25f, t);
            float signX = enemy.Facing < 0 ? -1f : 1f;
            transform.localScale = new Vector3(signX * baseScaleX, scaleY, baseScaleZ);

            if (stateTimer <= 0f)
            {
                enemy.SetUntargetable(true);
                if (sr != null) sr.enabled = false;
                if (box != null) box.enabled = false;
                transform.localScale = new Vector3(signX * baseScaleX, baseScaleY, baseScaleZ);
                transform.position = new Vector3(
                    ClampBurrowXToPlatform(transform.position.x, platBounds, platformEdgeMargin),
                    burrowSurfaceY + cachedPivotToFeetOffset,
                    transform.position.z);

                currentState = State.BurrowTravel;
                stateTimer = Mathf.Max(0.5f, maxBurrowDuration);
            }
            return;
        }

        if (currentState == State.BurrowTravel)
        {
            stateTimer -= dt;

            float playerFeetY = GetPlayerFeetY();
            bool playerStillNearPlatform =
                (playerGroundCollider == null || playerGroundCollider == burrowPlatformCollider) &&
                playerFeetY >= burrowSurfaceY - 1.5f &&
                playerFeetY <= burrowSurfaceY + 3.2f &&
                target.transform.position.x >= platBounds.min.x - 1.5f &&
                target.transform.position.x <= platBounds.max.x + 1.5f;

            if (!playerStillNearPlatform)
            {
                playerOffBurrowPlatformTimer += dt;
                if (playerOffBurrowPlatformTimer >= 0.4f)
                {
                    ExitBurrowToSurface(false);
                    return;
                }
            }
            else
            {
                playerOffBurrowPlatformTimer = 0f;
            }

            Vector3 underPoint = targetPoints != null && targetPoints.downTarget != null
                ? targetPoints.downTarget.position
                : target.transform.position;

            float desiredX = ClampBurrowXToPlatform(underPoint.x, platBounds, platformEdgeMargin);
            float dx = desiredX - transform.position.x;
            int dir = dx >= 0f ? 1 : -1;
            if (Mathf.Abs(dx) > 0.05f) enemy.SetFacing(dir);

            float nextX = Mathf.MoveTowards(transform.position.x, desiredX, burrowSpeed * dt);
            transform.position = new Vector3(nextX, burrowSurfaceY + cachedPivotToFeetOffset, transform.position.z);

            dustTrailTimer -= dt;
            if (dustTrailTimer <= 0f)
            {
                dustTrailTimer = 0.11f;
                Vector3 surfacePos = new Vector3(nextX, burrowSurfaceY + 0.04f, transform.position.z);
                FXKit.SlideDust(surfacePos, dir);
            }

            float distToPlayerX = Mathf.Abs(target.transform.position.x - nextX);
            bool alignedUnderPlayer = distToPlayerX <= emergeTriggerWidth && Mathf.Abs(playerFeetY - burrowSurfaceY) <= 2.5f;

            if (alignedUnderPlayer)
            {
                currentState = State.EmergeTelegraph;
                stateTimer = Mathf.Max(0.1f, emergeTelegraphDuration);

                Vector3 warnPos = new Vector3(nextX, burrowSurfaceY + 0.05f, transform.position.z);
                FXKit.LandPuff(warnPos, 18f);
                FXKit.Sparkle(warnPos + Vector3.up * 0.35f, 1.05f, enemy.attackSparkleColor, 16f);
                return;
            }

            if (stateTimer <= 0f)
            {
                ExitBurrowToSurface(false);
            }
            return;
        }

        if (currentState == State.EmergeTelegraph)
        {
            stateTimer -= dt;
            if (stateTimer <= 0f)
            {
                LaunchEmergeAttackFromBelow();
            }
        }
    }

    void LaunchEmergeAttackFromBelow()
    {
        float surfaceY = burrowSurfaceY;
        ForceRestoreSurfaceState();

        transform.position = new Vector3(transform.position.x, surfaceY + cachedPivotToFeetOffset + 0.05f, transform.position.z);

        float dxToPlayer = target != null ? (target.transform.position.x - transform.position.x) : 0f;
        int faceDir = Mathf.Abs(dxToPlayer) > 0.05f ? (dxToPlayer >= 0f ? 1 : -1) : enemy.Facing;
        enemy.SetFacing(faceDir);

        Vector3 surfaceFeet = new Vector3(transform.position.x, surfaceY + 0.05f, transform.position.z);
        FXKit.JumpPuff(surfaceFeet);
        FXKit.LandPuff(surfaceFeet, 22f);

        grounded = false;
        ungroundedTimer = airborneAnimGrace;
        emergeElapsed = 0f;
        currentState = State.EmergeAttack;

        float lungeVx = Mathf.Clamp(dxToPlayer * 2.2f, -3.5f, 3.5f);
        rb.linearVelocity = new Vector3(lungeVx, emergeJumpVelocity, 0f);
        UpdatePlatformPassThrough();

        enemy.Attack(0);
    }

    void TickEmergeAttack(float dt)
    {
        emergeElapsed += dt;
        if (emergeElapsed >= 0.2f && grounded && !enemy.IsAttacking && rb.linearVelocity.y <= 0.2f)
        {
            BrakeHorizontal();
            currentState = State.SurfaceRecovery;
            stateTimer = postAttackRecoveryTime;
            burrowCooldownTimer = burrowCooldown;
        }
    }

    void ExitBurrowToSurface(bool withSmallHop)
    {
        float surfaceY = burrowSurfaceY;
        ForceRestoreSurfaceState();

        transform.position = new Vector3(transform.position.x, surfaceY + cachedPivotToFeetOffset + 0.05f, transform.position.z);
        Vector3 feetPos = new Vector3(transform.position.x, surfaceY + 0.05f, transform.position.z);
        FXKit.JumpPuff(feetPos);

        if (withSmallHop)
        {
            rb.linearVelocity = new Vector3(0f, 5.5f, 0f);
        }
        else
        {
            rb.linearVelocity = Vector3.zero;
        }

        currentState = State.SurfaceNavigate;
        burrowCooldownTimer = Mathf.Max(burrowCooldownTimer, 0.7f);
    }

    void ForceRestoreSurfaceState()
    {
        if (enemy != null && enemy.IsUntargetable)
        {
            enemy.SetUntargetable(false);
        }
        if (sr != null && !sr.enabled)
        {
            sr.enabled = true;
        }
        if (box != null && !box.enabled)
        {
            box.enabled = true;
        }
        if (rb != null && rb.isKinematic && (enemy == null || !enemy.IsDead))
        {
            rb.isKinematic = false;
        }

        float signX = (enemy != null && enemy.Facing < 0) ? -1f : 1f;
        if (baseScaleX > 0.001f && baseScaleY > 0.001f)
        {
            transform.localScale = new Vector3(signX * baseScaleX, baseScaleY, baseScaleZ);
        }

        if (IsBurrowed)
        {
            currentState = State.SurfaceNavigate;
        }
    }

    void FindTarget()
    {
        if (target == null)
        {
            target = Object.FindAnyObjectByType<PlayerCombat>();
            if (target != null)
            {
                targetBox = target.GetComponent<BoxCollider>();
                targetWarp = target.GetComponent<TimeWarp>();
                targetPoints = PlayerTargetPoints.GetOrCreate(target.transform);
            }
        }
    }

    void UpdatePlayerGroundCollider()
    {
        if (target == null) return;
        if (targetBox == null) targetBox = target.GetComponent<BoxCollider>();

        Collider detected = null;
        if (targetBox != null)
        {
            Bounds b = targetBox.bounds;
            Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.85f), 0.04f, Mathf.Max(0.05f, b.extents.z * 0.85f));
            Vector3 castFrom = new Vector3(b.center.x, b.min.y + 0.15f, b.center.z);
            float castDist = playerGroundCollider == null ? 6.0f : 0.65f;
            if (Physics.BoxCast(castFrom, halfExtents, Vector3.down, out RaycastHit hit, Quaternion.identity, castDist, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y >= 0.5f) detected = hit.collider;
            }
        }
        else
        {
            if (Physics.Raycast(target.transform.position + Vector3.up * 0.25f, Vector3.down, out RaycastHit hit, 6.0f, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y >= 0.5f) detected = hit.collider;
            }
        }

        if (detected != null)
        {
            playerGroundCollider = detected;
        }
    }

    float GetFeetY()
    {
        if (box != null && box.enabled) return box.bounds.min.y;
        return transform.position.y - cachedPivotToFeetOffset;
    }

    float GetPlayerFeetY()
    {
        if (targetBox != null) return targetBox.bounds.min.y;
        return target != null ? target.transform.position.y : 0f;
    }

    bool NeedsHorizontalGapJump(float targetPosX, float dyToTarget, int moveDir)
    {
        if (currentGroundCollider == null || jumpCooldownTimer > 0f || moveDir == 0) return false;
        if (dyToTarget < -minDropElevation || dyToTarget > maxJumpElevation) return false;

        Bounds groundBounds = currentGroundCollider.bounds;
        float edgeX = moveDir > 0 ? groundBounds.max.x : groundBounds.min.x;
        bool targetPastEdge = (targetPosX - edgeX) * moveDir > 0.35f;
        if (!targetPastEdge) return false;

        float distToEdge = (edgeX - transform.position.x) * moveDir;
        return distToEdge <= 1.1f;
    }

    void JumpToPoint(float destX, float elevDy)
    {
        jumpCooldownTimer = jumpCooldown;
        grounded = false;
        ungroundedTimer = airborneAnimGrace;

        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
        float targetHeight = Mathf.Max(1.6f, elevDy + 0.9f);
        float reqVy = Mathf.Sqrt(2f * gravity * targetHeight);
        float tApex = Mathf.Max(0.2f, reqVy / gravity);

        float reqVx = Mathf.Clamp((destX - transform.position.x) / tApex, -jumpHorizontalSpeed, jumpHorizontalSpeed);
        rb.linearVelocity = new Vector3(reqVx, reqVy, 0f);
        UpdatePlatformPassThrough();
    }

    void DropThroughCurrentPlatform()
    {
        if (currentPlatform != null && dropCooldownTimer <= 0f)
        {
            currentPlatform.DropThrough(box, 0.45f);
            dropCooldownTimer = 0.5f;
            jumpCooldownTimer = Mathf.Max(jumpCooldownTimer, 0.35f);
            grounded = false;
            ungroundedTimer = airborneAnimGrace;
            var v = rb.linearVelocity;
            v.y = -2.5f;
            rb.linearVelocity = v;
        }
    }

    void UpdatePlatformPassThrough()
    {
        if (box == null || !box.enabled) return;
        float vy = rb.linearVelocity.y;
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p != null) p.UpdatePassThrough(box, vy, allowPlatformEdgePassThrough);
        }
    }

    void MoveHorizontalToward(float targetVx)
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, targetVx, surfaceAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void BrakeHorizontal()
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, surfaceAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void UpdateGrounded()
    {
        if (box == null || !box.enabled)
        {
            grounded = false;
            currentGroundCollider = null;
            currentPlatform = null;
            return;
        }

        Bounds b = box.bounds;
        Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.85f), 0.05f, Mathf.Max(0.05f, b.extents.z * 0.5f));
        Vector3 origin = new Vector3(b.center.x, b.min.y + groundCastLift, b.center.z);
        float dist = groundCastLift + groundCheckDist;

        int hitCount = Physics.BoxCastNonAlloc(origin, halfExtents, Vector3.down, groundHits, Quaternion.identity, dist, groundMask, QueryTriggerInteraction.Ignore);
        bool found = false;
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
                found = true;
            }
        }

        if (found && rb.linearVelocity.y <= 0.5f)
        {
            grounded = true;
            currentGroundCollider = bestCol;
            lastGroundCollider = bestCol;
            currentPlatform = bestCol != null ? bestCol.GetComponent<OneWayPlatform>() : null;
        }
        else
        {
            grounded = false;
            currentGroundCollider = null;
            currentPlatform = null;
        }
    }
}
