using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Standalone AI for the Bat enemy:
/// - Does NOT use <see cref="EnemyAI"/> or <see cref="EnemyFlankCoordinator"/>.
/// - Flies freely in 2D (<c>useGravity = false</c> while alive) and passes straight through
///   interior platforms (<see cref="OneWayPlatform"/> and elevated interior platforms), while
///   remaining bounded by solid outer arena walls, ceiling, and floor.
/// - Tracks above the player's head (<see cref="PlayerTargetPoints.topTarget"/>) and performs a
///   telegraphed downward swoop attack onto the player's head before pulling back up.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class BatAI : MonoBehaviour, IEnemyPushReceiver
{
    public enum State
    {
        HoverAboveHead,
        SwoopWindup,
        SwoopDive,
        PullUpRetreat
    }

    static readonly List<BatAI> ActiveBats = new List<BatAI>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        ActiveBats.Clear();
    }

    [Header("Detection & Flight")]
    [Tooltip("Maximum distance to notice and track the player.")]
    public float aggroRange = 70f;
    [Tooltip("Maximum cruise flight speed when positioning above the player's head.")]
    public float flySpeed = 7.2f;
    [Tooltip("2D flight acceleration.")]
    public float flyAccel = 26f;
    [Tooltip("Desired hover clearance above the top of the player's head.")]
    public float hoverHeightAboveHead = 2.15f;
    [Tooltip("Gentle bobbing amplitude while hovering.")]
    public float hoverBobAmplitude = 0.28f;
    [Tooltip("Bobbing frequency in radians/sec.")]
    public float hoverBobFrequency = 3.6f;

    [Header("Multi-Bat Separation")]
    [Tooltip("Radius within which nearby Bats gently spread apart above the player.")]
    public float separationRadius = 1.65f;
    [Tooltip("Strength of 2D Bat-to-Bat repulsion.")]
    public float separationWeight = 2.8f;

    [Header("Overhead Head-Swoop Attack")]
    [Tooltip("Maximum horizontal offset from the player's head to begin a downward swoop.")]
    public float swoopAlignWidth = 1.45f;
    [Tooltip("Seconds spent rearing back above the player's head before diving (matches Attack1 windup).")]
    public float swoopWindupDuration = 0.40f;
    [Tooltip("Seconds spent diving downward through the slash frames onto the player's head.")]
    public float swoopDiveDuration = 0.32f;
    [Tooltip("Downward dive speed when striking the player's head.")]
    public float diveSpeed = 13.5f;
    [Tooltip("Seconds spent climbing back to hover height after a swoop.")]
    public float pullUpDuration = 0.65f;
    [Tooltip("Cooldown after completing a swoop before starting the next attack.")]
    public float swoopCooldown = 1.35f;

    [Header("Environment & Platform Pass-Through")]
    [Tooltip("Layers containing platforms, floors, and arena boundary walls (Ground=6, Wall=7 -> 192).")]
    public LayerMask groundMask = 192;
    [Tooltip("Minimum clearance kept below solid arena ceilings.")]
    public float ceilingClearance = 0.85f;
    [Tooltip("Minimum clearance kept above the lowest arena floor during dives.")]
    public float floorClearance = 0.85f;

    [Header("Debug (Read-Only)")]
    public State currentState = State.HoverAboveHead;

    Enemy enemy;
    Rigidbody rb;
    BoxCollider box;
    Animator anim;

    PlayerCombat target;
    BoxCollider targetBox;
    TimeWarp targetWarp;
    PlayerTargetPoints targetPoints;

    Collider arenaFloorCollider;
    readonly HashSet<Collider> ignoredPlatformColliders = new HashSet<Collider>();
    readonly List<Collider> restoredPlatformBuffer = new List<Collider>();
    bool deathCollisionsRestored;
    bool corpseColliderAdjusted;
    float platformScanTimer;
    float stateTimer;
    float attackCooldownTimer;
    float bobSeed;
    Vector3 lockedDiveTarget;

    static PhysicsMaterial sharedFrictionlessMat;
    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY = Animator.StringToHash("VelY");

    public int IgnoredPlatformCount => ignoredPlatformColliders.Count;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        anim = GetComponentInChildren<Animator>();
        bobSeed = Random.Range(0f, Mathf.PI * 2f);

        if (enemy != null)
        {
            enemy.deferDeathAnimUntilGrounded = true;
            enemy.deathGroundMask = groundMask;
            enemy.Died += OnEnemyDied;
            enemy.CorpseLanded += OnCorpseLanded;
        }

        if (rb != null)
        {
            rb.useGravity = false;
        }

        if (box != null)
        {
            if (sharedFrictionlessMat == null)
            {
                sharedFrictionlessMat = new PhysicsMaterial("BatFrictionless")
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

        FindTarget();
    }

    void OnEnable()
    {
        if (!ActiveBats.Contains(this))
            ActiveBats.Add(this);
    }

    void OnDisable()
    {
        ActiveBats.Remove(this);
    }

    void OnDestroy()
    {
        if (enemy != null)
        {
            enemy.Died -= OnEnemyDied;
            enemy.CorpseLanded -= OnCorpseLanded;
        }
    }

    void OnEnemyDied(Enemy deadEnemy)
    {
        if (rb != null)
        {
            rb.useGravity = true;
        }
        if (!deathCollisionsRestored)
        {
            RestorePlatformCollisionsForCorpse();
        }
    }

    void OnCorpseLanded(Enemy deadEnemy)
    {
        if (corpseColliderAdjusted || box == null) return;
        corpseColliderAdjusted = true;

        // Align the collider bottom with the flat death.png sprite (local Y = -0.115)
        // so the splatted Bat corpse settles flush on the floor instead of hovering above it.
        const float targetLocalMinY = -0.115f;
        float currentMinY = box.center.y - box.size.y * 0.5f;
        if (currentMinY < targetLocalMinY - 0.005f)
        {
            float newSizeY = Mathf.Max(0.16f, box.size.y - (targetLocalMinY - currentMinY));
            box.size = new Vector3(box.size.x, newSizeY, box.size.z);
            box.center = new Vector3(box.center.x, targetLocalMinY + newSizeY * 0.5f, box.center.z);
            if (rb != null && !rb.isKinematic)
            {
                rb.WakeUp();
            }
        }
    }

    void Start()
    {
        RefreshPlatformPassThrough(true);
    }

    public void OnDefensivePushTriggered()
    {
        currentState = State.PullUpRetreat;
        stateTimer = pullUpDuration;
        attackCooldownTimer = Mathf.Max(attackCooldownTimer, 0.65f);
    }

    /// <summary>
    /// Pure helper determining whether a ground/wall collider is an interior platform that the Bat
    /// should fly straight through (true) vs an outer arena floor/wall/ceiling boundary (false).
    /// </summary>
    public static bool ShouldIgnorePlatformCollider(Collider candidate, Collider lowestArenaFloor)
    {
        if (candidate == null || candidate.isTrigger) return false;
        if (lowestArenaFloor != null && candidate == lowestArenaFloor) return false;

        string lowerName = candidate.gameObject.name.ToLowerInvariant();
        if (lowerName.Contains("wall") ||
            lowerName.Contains("bottom") ||
            lowerName.Contains("floor") ||
            lowerName.Contains("ceiling") ||
            lowerName.Contains("bound"))
        {
            return false;
        }

        if (candidate.GetComponent<OneWayPlatform>() != null)
            return true;

        if (candidate.GetComponent<PlatformEntries>() != null)
            return true;

        // Fallback for unlabelled interior elevated platforms (e.g. SampleScene cubes):
        // ignore elevated surfaces that sit clearly above the main floor and are not tall boundary walls.
        if (lowestArenaFloor != null)
        {
            Bounds cb = candidate.bounds;
            Bounds fb = lowestArenaFloor.bounds;
            bool aboveFloor = cb.min.y > fb.max.y + 0.35f;
            bool notTallBoundaryWall = cb.size.y < 14f && cb.size.x >= cb.size.y * 0.75f;
            if (aboveFloor && notTallBoundaryWall)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Refreshes collision-ignore state so the living Bat passes through all interior platforms
    /// while colliding normally with outer arena boundaries.
    /// </summary>
    public void RefreshPlatformPassThrough(bool fullSceneScan)
    {
        if (box == null || enemy == null || enemy.IsDead) return;

        if (fullSceneScan || arenaFloorCollider == null)
        {
            DetectArenaFloorAndScanAllColliders();
            return;
        }

        // Fast incremental check across registered OneWayPlatforms
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            OneWayPlatform owp = OneWayPlatform.ActivePlatforms[i];
            if (owp == null || owp.Collider == null) continue;
            Collider col = owp.Collider;
            if (ignoredPlatformColliders.Add(col))
            {
                Physics.IgnoreCollision(box, col, true);
            }
        }
    }

    void DetectArenaFloorAndScanAllColliders()
    {
        var allColliders = Object.FindObjectsByType<Collider>();
        Collider lowestFloor = null;
        float lowestMinY = float.PositiveInfinity;

        for (int i = 0; i < allColliders.Length; i++)
        {
            Collider c = allColliders[i];
            if (c == null || !c.enabled || c.isTrigger || c == box) continue;
            if ((groundMask.value & (1 << c.gameObject.layer)) == 0) continue;

            string lower = c.gameObject.name.ToLowerInvariant();
            if (lower.Contains("bottom") || lower.Contains("floor"))
            {
                lowestFloor = c;
                break;
            }

            Bounds b = c.bounds;
            if (b.size.x > b.size.y && b.min.y < lowestMinY)
            {
                lowestMinY = b.min.y;
                lowestFloor = c;
            }
        }

        arenaFloorCollider = lowestFloor;

        for (int i = 0; i < allColliders.Length; i++)
        {
            Collider c = allColliders[i];
            if (c == null || c == box) continue;
            if ((groundMask.value & (1 << c.gameObject.layer)) == 0) continue;

            if (ShouldIgnorePlatformCollider(c, arenaFloorCollider))
            {
                ignoredPlatformColliders.Add(c);
                Physics.IgnoreCollision(box, c, true);
            }
        }
    }

    void RestorePlatformCollisionsForCorpse()
    {
        if (box == null) return;
        Bounds batBounds = box.bounds;
        restoredPlatformBuffer.Clear();

        foreach (Collider col in ignoredPlatformColliders)
        {
            if (col == null)
            {
                restoredPlatformBuffer.Add(col);
                continue;
            }
            // Re-enable collision once the corpse is above or clear of the platform so it lands cleanly
            if (!col.bounds.Intersects(batBounds) || batBounds.min.y >= col.bounds.max.y - 0.15f)
            {
                Physics.IgnoreCollision(box, col, false);
                restoredPlatformBuffer.Add(col);
            }
        }

        for (int i = 0; i < restoredPlatformBuffer.Count; i++)
        {
            ignoredPlatformColliders.Remove(restoredPlatformBuffer[i]);
        }
        restoredPlatformBuffer.Clear();

        if (ignoredPlatformColliders.Count == 0)
        {
            deathCollisionsRestored = true;
        }
    }

    void Update()
    {
        if (attackCooldownTimer > 0f) attackCooldownTimer -= Time.deltaTime;

        if (anim != null && (enemy == null || !enemy.IsDead))
        {
            // Keep Grounded=true while flying alive so BatController loops its wing-flap states (fly.png)
            // instead of entering Fall.anim when diving downward.
            anim.SetBool(H_Grounded, true);
            anim.SetFloat(H_VelY, 0f);
        }
    }

    void FixedUpdate()
    {
        if (enemy.IsDead)
        {
            enemy.IsLocomotionControlled = false;
            if (rb.useGravity == false) rb.useGravity = true;
            if (!deathCollisionsRestored) RestorePlatformCollisionsForCorpse();
            return;
        }

        if (rb.useGravity) rb.useGravity = false;

        platformScanTimer -= Time.fixedDeltaTime;
        if (platformScanTimer <= 0f)
        {
            platformScanTimer = 1.0f;
            RefreshPlatformPassThrough(false);
        }

        if (enemy.IsStunned)
        {
            enemy.IsLocomotionControlled = false;
            currentState = State.HoverAboveHead;
            var sv = rb.linearVelocity;
            sv.y = Mathf.MoveTowards(sv.y, 0f, 12f * Time.fixedDeltaTime);
            rb.linearVelocity = sv;
            return;
        }

        if (target == null) FindTarget();
        if (target == null || target.IsDead)
        {
            enemy.IsLocomotionControlled = true;
            SteerVelocityToward(Vector2.zero, flyAccel);
            return;
        }

        enemy.IsLocomotionControlled = true;

        Vector3 headPos = GetPlayerHeadPosition();
        Vector2 toHead = new Vector2(headPos.x - transform.position.x, headPos.y - transform.position.y);
        if (toHead.sqrMagnitude > aggroRange * aggroRange)
        {
            SteerVelocityToward(Vector2.zero, flyAccel);
            return;
        }

        switch (currentState)
        {
            case State.HoverAboveHead:
                TickHoverAboveHead(headPos, Time.fixedDeltaTime);
                break;
            case State.SwoopWindup:
                TickSwoopWindup(headPos, Time.fixedDeltaTime);
                break;
            case State.SwoopDive:
                TickSwoopDive(headPos, Time.fixedDeltaTime);
                break;
            case State.PullUpRetreat:
                TickPullUpRetreat(headPos, Time.fixedDeltaTime);
                break;
        }
    }

    void TickHoverAboveHead(Vector3 headPos, float dt)
    {
        float t = Time.time * hoverBobFrequency + bobSeed;
        float bobX = Mathf.Sin(t * 0.7f) * (hoverBobAmplitude * 1.15f);
        float bobY = Mathf.Cos(t) * hoverBobAmplitude;

        float desiredY = ClampBelowCeiling(headPos.x, headPos.y + hoverHeightAboveHead + bobY);
        Vector2 perch = new Vector2(headPos.x + bobX, desiredY);
        Vector2 delta = perch - (Vector2)transform.position;

        Vector2 desiredVel = Vector2.ClampMagnitude(delta * 3.8f, flySpeed) + ComputeBatSeparation();
        desiredVel = Vector2.ClampMagnitude(desiredVel, flySpeed);
        SteerVelocityToward(desiredVel, flyAccel);

        float dxToPlayer = headPos.x - transform.position.x;
        if (Mathf.Abs(dxToPlayer) > 0.12f)
        {
            enemy.SetFacing(dxToPlayer >= 0f ? 1 : -1);
        }
        else if (Mathf.Abs(rb.linearVelocity.x) > 0.25f)
        {
            enemy.SetFacing(rb.linearVelocity.x >= 0f ? 1 : -1);
        }

        bool playerExecutingTeleport = targetWarp != null && (targetWarp.IsExecuting || targetWarp.IsSlowing);
        float dyAboveHead = transform.position.y - headPos.y;
        bool inSwoopWindow =
            Mathf.Abs(dxToPlayer) <= swoopAlignWidth &&
            dyAboveHead >= 0.45f &&
            dyAboveHead <= hoverHeightAboveHead + 1.85f;

        if (!playerExecutingTeleport && attackCooldownTimer <= 0f && inSwoopWindow && !enemy.IsAttacking)
        {
            int faceDir = Mathf.Abs(dxToPlayer) > 0.05f ? (dxToPlayer >= 0f ? 1 : -1) : enemy.Facing;
            enemy.SetFacing(faceDir);
            enemy.Attack(0);
            currentState = State.SwoopWindup;
            stateTimer = Mathf.Max(0.1f, swoopWindupDuration);
        }
    }

    void TickSwoopWindup(Vector3 headPos, float dt)
    {
        stateTimer -= dt;

        // Rear back slightly upward while lightly tracking the player's head X
        float dx = headPos.x - transform.position.x;
        if (Mathf.Abs(dx) > 0.08f) enemy.SetFacing(dx >= 0f ? 1 : -1);

        float trackVx = Mathf.Clamp(dx * 2.5f, -flySpeed * 0.45f, flySpeed * 0.45f);
        float maxWindupY = ClampBelowCeiling(transform.position.x, transform.position.y + 1.0f);
        float riseVy = transform.position.y < maxWindupY ? 2.2f : 0f;
        SteerVelocityToward(new Vector2(trackVx, riseVy), flyAccel * 1.4f);

        if (stateTimer <= 0f)
        {
            lockedDiveTarget = ClampAboveFloor(new Vector3(headPos.x, headPos.y - 0.2f, transform.position.z));
            currentState = State.SwoopDive;
            stateTimer = Mathf.Max(0.12f, swoopDiveDuration);
        }
    }

    void TickSwoopDive(Vector3 liveHeadPos, float dt)
    {
        stateTimer -= dt;

        // Blend 65% locked dive aim with 35% live head position so it strikes the head accurately
        // while still allowing a well-timed player dash to evade.
        Vector3 aimTarget = Vector3.Lerp(lockedDiveTarget, new Vector3(liveHeadPos.x, liveHeadPos.y - 0.2f, transform.position.z), 0.35f);
        aimTarget = ClampAboveFloor(aimTarget);

        Vector2 toAim = (Vector2)(aimTarget - transform.position);
        float dist = toAim.magnitude;

        if (dist > 0.15f)
        {
            Vector2 diveVel = (toAim / dist) * diveSpeed;
            // Never push below the target head elevation once reached
            if (transform.position.y <= aimTarget.y + 0.05f && diveVel.y < 0f)
            {
                diveVel.y = 0f;
            }
            SteerVelocityToward(diveVel, flyAccel * 2.8f);
        }
        else
        {
            SteerVelocityToward(new Vector2(rb.linearVelocity.x * 0.35f, 0f), flyAccel * 2.5f);
        }

        if (stateTimer <= 0f)
        {
            currentState = State.PullUpRetreat;
            stateTimer = Mathf.Max(0.2f, pullUpDuration);
            attackCooldownTimer = swoopCooldown;
        }
    }

    void TickPullUpRetreat(Vector3 headPos, float dt)
    {
        stateTimer -= dt;

        float retreatY = ClampBelowCeiling(headPos.x, headPos.y + hoverHeightAboveHead + 0.45f);
        Vector2 retreatTarget = new Vector2(headPos.x, retreatY);
        Vector2 delta = retreatTarget - (Vector2)transform.position;
        Vector2 desiredVel = Vector2.ClampMagnitude(delta * 4.2f, flySpeed * 1.15f) + ComputeBatSeparation();
        desiredVel = Vector2.ClampMagnitude(desiredVel, flySpeed * 1.15f);
        SteerVelocityToward(desiredVel, flyAccel * 1.5f);

        float dx = headPos.x - transform.position.x;
        if (Mathf.Abs(dx) > 0.12f) enemy.SetFacing(dx >= 0f ? 1 : -1);

        if (stateTimer <= 0f)
        {
            currentState = State.HoverAboveHead;
        }
    }

    Vector2 ComputeBatSeparation()
    {
        if (separationRadius <= 0.01f || separationWeight <= 0f) return Vector2.zero;

        Vector2 myPos = transform.position;
        int myIdx = ActiveBats.IndexOf(this);
        Vector2 push = Vector2.zero;

        for (int i = 0; i < ActiveBats.Count; i++)
        {
            BatAI other = ActiveBats[i];
            if (other == null || other == this || other.enemy == null || other.enemy.IsDead) continue;

            Vector2 diff = myPos - (Vector2)other.transform.position;
            float dist = diff.magnitude;
            if (dist >= separationRadius) continue;

            Vector2 dir = dist > 0.01f ? (diff / dist) : (myIdx > i ? Vector2.right : Vector2.left);
            float strength = 1f - (dist / separationRadius);
            push += dir * (strength * separationWeight);
        }
        return push;
    }

    float ClampBelowCeiling(float worldX, float desiredY)
    {
        Vector3 origin = new Vector3(worldX, transform.position.y, transform.position.z);
        float checkDist = Mathf.Max(1.5f, desiredY - transform.position.y + ceilingClearance + 1f);
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.up, checkDist, groundMask, QueryTriggerInteraction.Ignore);
        float maxAllowedY = desiredY;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c == box || ignoredPlatformColliders.Contains(c)) continue;
            if (ShouldIgnorePlatformCollider(c, arenaFloorCollider)) continue;
            float limitY = hits[i].point.y - ceilingClearance;
            if (limitY < maxAllowedY) maxAllowedY = limitY;
        }
        return maxAllowedY;
    }

    Vector3 ClampAboveFloor(Vector3 desiredPos)
    {
        if (arenaFloorCollider != null)
        {
            float minY = arenaFloorCollider.bounds.max.y + floorClearance;
            if (desiredPos.y < minY) desiredPos.y = minY;
        }
        return desiredPos;
    }

    Vector3 GetPlayerHeadPosition()
    {
        if (targetPoints != null)
        {
            targetPoints.UpdateTargetPositions();
            if (targetPoints.topTarget != null)
                return targetPoints.topTarget.position;
        }
        if (targetBox != null)
        {
            Bounds b = targetBox.bounds;
            return new Vector3(b.center.x, b.max.y, b.center.z);
        }
        return target != null ? target.transform.position + Vector3.up * 1.85f : transform.position;
    }

    void SteerVelocityToward(Vector2 desiredVel, float accel)
    {
        Vector3 v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, desiredVel.x, accel * Time.fixedDeltaTime);
        v.y = Mathf.MoveTowards(v.y, desiredVel.y, accel * Time.fixedDeltaTime);
        v.z = 0f;
        rb.linearVelocity = v;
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
}
