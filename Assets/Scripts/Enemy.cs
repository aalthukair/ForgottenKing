using System;
using UnityEngine;

/// <summary>
/// Standardised enemy. Every enemy type uses this same component - what differs between
/// them is the animator, the sprite set and the numbers in the Inspector, not the code.
///
/// Carries an <see cref="Element"/>. When killed the body lingers for a window during
/// which the player can absorb that element; once the window closes the body disappears.
/// Nothing consumes the element yet beyond counting it - that is the framework for later.
/// </summary>
public interface IEnemyPushReceiver
{
    void OnDefensivePushTriggered();
}

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class Enemy : MonoBehaviour, IDamageable
{
    [Header("Identity")]
    public string enemyName = "Soldier";
    [Tooltip("Element granted when this body is absorbed.")]
    public Element element = Element.Shadow;
    [Tooltip("How much this one kill contributes toward unlocking the element's ability.")]
    public int elementValue = 1;
    [Tooltip("Signature enemy ability stolen when this corpse is absorbed. Leave None to auto-detect from enemy type.")]
    public EnemyAbilityType abilityOverride = EnemyAbilityType.None;

    [Header("Stats")]
    public float maxHealth = 30f;
    [Tooltip("0 = shoved the full distance, 1 = immovable. Kept high so the player can combo.")]
    [Range(0f, 1f)] public float knockbackResistance = 0.7f;
    [Tooltip("Seconds of hit-stun before acting again.")]
    public float hitStunTime = 0.25f;
    [Tooltip("When true (used by Bosses), incoming hits deal full damage without cancelling an active swing or stunlocking the boss.")]
    public bool hasHyperArmorDuringAttack = false;
    [Tooltip("Multiplier for finishing difficulty applied to this enemy (1.0 = normal).")]
    [Min(0.25f)] public float difficultyMultiplier = 1.0f;
    [Tooltip("Sideways shudder on being hit, in local units. Deliberately tiny.")]
    public float hitJoltAmount = 0.035f;
    [Tooltip("Shudder on a critical.")]
    public float hitJoltCrit = 0.06f;
    [Tooltip("Seconds the shudder lasts. Keep it to a few frames.")]
    public float hitJoltTime = 0.09f;
    [Tooltip("Horizontal speed bled per second, so knockback settles.")]
    public float groundDamping = 12f;

    [Header("Death / Absorb")]
    [Tooltip("How brightly the corpse glows in its element colour. Pushed past 1 for bloom.")]
    public float corpseGlowIntensity = 1.5f;
    [Tooltip("Seconds between rising motes just after death.")]
    public float moteIntervalStart = 0.06f;
    [Tooltip("Seconds between rising motes as the body is about to crumble.")]
    public float moteIntervalEnd = 0.35f;
    [Tooltip("Seconds the body stays absorbable before it disappears.")]
    public float absorbWindow = 6f;
    [Tooltip("Seconds the death animation plays before the absorb window starts counting.")]
    public float deathAnimTime = 0.6f;
    [Tooltip("Extra downward acceleration applied while a dead enemy falls, matching gameplay gravity.")]
    public float deathExtraGravity = 22f;
    [Tooltip("Maximum downward fall speed for a falling corpse.")]
    public float maxDeathFallSpeed = 28f;
    [Tooltip("Layers counted as solid ground for corpse landing checks (Ground=6, Wall=7 -> 192).")]
    public LayerMask deathGroundMask = 192;
    [Tooltip("When enabled (e.g. flying enemies like Bat), play Fall while dropping and trigger Death on ground impact.")]
    public bool deferDeathAnimUntilGrounded = false;
    [Tooltip("Safety fallback seconds before triggering Death animation if a deferred falling corpse never touches ground.")]
    public float maxDeferredFallTime = 1.5f;

    [Header("Weapon")]
    [Tooltip("Hitbox used by this enemy's attacks. Toggled by the attack animations.")]
    public AttackHitbox attackHitbox;
    [Tooltip("How many attack animations this enemy has (Attack1, Attack2, ...).")]
    public int attackCount = 2;
    [Tooltip("Damage dealt by Attack1 (nearby melee strike).")]
    public float attack1Damage = 1f;
    [Tooltip("Damage dealt by Attack2 (jumping strike).")]
    public float attack2Damage = 12f;
    public float attack1Knockback = 3f;
    public float attack2Knockback = 5f;

    [Header("Attack Telegraph")]
    [Tooltip("Size of the glimmer at the enemy's head, in world units.")]
    public float attackSparkleSize = 1.1f;
    public float attackSparkleFps = 14f;
    [Tooltip("Colour of the glimmer. Warm white reads as a glint off the blade or eye.")]
    public Color attackSparkleColor = new Color(1f, 0.93f, 0.78f, 1f);
    [Tooltip("How far down from the top of the collider the glimmer sits, as a fraction of height.")]
    [Range(0f, 0.5f)] public float attackSparkleHeadInset = 0.12f;
    [Tooltip("Red pulse colour shown at the start of an enemy attack.")]
    public Color attackPulseColor = new Color(1f, 0.08f, 0.08f, 0.98f);
    [Tooltip("Seconds the red attack startup pulse lasts.")]
    public float attackPulseDuration = 0.42f;
    [Tooltip("Keep the enemy solid red for the entire duration of the attack rather than only pulsing at the start.")]
    public bool stayRedDuringAttack = false;
    [Tooltip("Use the full animation clip length for attackTimer instead of clamping to 0.53s.")]
    public bool useFullClipAttackDuration = false;
    [Tooltip("Starting world diameter of the expanding red attack indicator ring.")]
    public float attackPulseStartScale = 1.6f;
    [Tooltip("Ending world diameter of the expanding red attack indicator ring.")]
    public float attackPulseEndScale = 6.2f;

    [Header("Facing")]
    public bool flipWithScale = true;

    [Header("Time Warp")]
    [Tooltip("Damage multiplier when a marked enemy is struck after time resumes.")]
    public float markedCritMultiplier = 3f;

    [Header("Debug (read-only)")]
    public float health;
    public bool dead;
    public bool marked;

    Rigidbody rb;
    BoxCollider box;

    // ---- hit jolt ----
    // A very short visual-only shudder on the frame a blow lands. Written in LateUpdate
    // and overwritten by the Rigidbody next frame, so it never fights physics.
    float joltTimer, joltDuration, joltAmount;
    int joltDir;
    Vector3 joltOffset;
    Vector3 joltAppliedPos;
    Animator anim;
    SpriteRenderer sr;
    SpriteFlash flash;
    EnemyAudio audioFX;
    EnemyPush pushDefense;
    Transform marker;
    float markerBaseY;
    SpriteRenderer attackPulseRing;
    Material attackPulseMat;
    float attackPulseTimer;
    float activePulseDuration;
    static Sprite sharedAttackPulseSprite;
    static readonly int P_FlashColor = Shader.PropertyToID("_FlashColor");
    static readonly int P_UseTexColor = Shader.PropertyToID("_UseTexColor");
    float emberTimer;
    float moteTimer;
    float stunTimer;
    float attackTimer;
    float attackElapsed;
    float deadTimer;
    float deathFallTimer;
    float lastCorpseVelY;
    bool deathLanded;
    bool deathAnimTriggered;
    bool corpseLandedNotified;
    readonly RaycastHit[] deathGroundHits = new RaycastHit[8];
    float baseScaleX = 1f;
    int facing = -1;              // soldiers are authored facing right; -1 looks left
    float[] attackDurations;

    static readonly int H_Speed       = Animator.StringToHash("Speed");
    static readonly int H_Hit         = Animator.StringToHash("HitTrigger");
    static readonly int H_Attack      = Animator.StringToHash("AttackTrigger");
    static readonly int H_AttackIndex = Animator.StringToHash("AttackIndex");
    static readonly int H_IsDead      = Animator.StringToHash("IsDead");
    static readonly int H_Grounded    = Animator.StringToHash("Grounded");
    static readonly int H_VelY        = Animator.StringToHash("VelY");
    static readonly int H_StateAttack1 = Animator.StringToHash("Attack1");
    static readonly int H_StateAttack2 = Animator.StringToHash("Attack2");
    static readonly int H_StateFall    = Animator.StringToHash("Fall");

    public event Action<Enemy> Died;
    public event Action<Enemy> CorpseLanded;
    public static event Action<Enemy> OnAnyEnemyDied;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        OnAnyEnemyDied = null;
    }

    // --- IDamageable ---
    public bool IsDead => dead;
    public bool IsUntargetable { get; private set; }
    public Transform Transform => transform;
    public int Facing => facing;

    /// <summary>
    /// Marks this enemy as temporarily untargetable (e.g. while burrowed underground),
    /// clearing any active Time-Warp mark and ignoring incoming hits until cleared.
    /// </summary>
    public void SetUntargetable(bool untargetable)
    {
        IsUntargetable = untargetable;
        if (untargetable)
        {
            if (marked) SetMarked(false);
            if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);
        }
    }

    /// <summary>True while the corpse can still be absorbed.</summary>
    public bool CanAbsorb => dead && deathAnimTriggered && deadTimer >= deathAnimTime && deadTimer < deathAnimTime + absorbWindow;
    public bool HasCorpseLanded => deathLanded;
    public float AbsorbTimeRemaining => Mathf.Max(0f, deathAnimTime + absorbWindow - deadTimer);
    public bool IsStunned => stunTimer > 0f;
    public bool IsAttacking => !dead && !IsStunned && attackTimer > 0f && IsInAttackAnimationState();
    /// <summary>
    /// True once the attack has visibly started drawing the blade and showing the red pulse,
    /// and while the attack animation is actively playing (never while merely jumping/falling/walking).
    /// </summary>
    public bool IsInActiveAttack => IsAttacking && attackElapsed >= 0.08f;
    public int CurrentAttackIndex { get; private set; }
    public float CurrentAttackDamage => CurrentAttackIndex == 0 ? attack1Damage : attack2Damage;
    public float CurrentAttackKnockback => CurrentAttackIndex == 0 ? attack1Knockback : attack2Knockback;
    /// <summary>Set by EnemyAI when it is actively driving horizontal velocity.</summary>
    public bool IsLocomotionControlled { get; set; }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        anim = GetComponentInChildren<Animator>();
        sr = GetComponentInChildren<SpriteRenderer>();
        flash = GetComponentInChildren<SpriteFlash>();
        if (flash == null && sr != null) flash = sr.gameObject.AddComponent<SpriteFlash>();
        audioFX = GetComponent<EnemyAudio>();
        pushDefense = GetComponent<EnemyPush>();
        if (pushDefense == null) pushDefense = gameObject.AddComponent<EnemyPush>();
        baseScaleX = Mathf.Abs(transform.localScale.x);
        health = maxHealth;

        rb.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionZ;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        if (attackHitbox != null)
        {
            attackHitbox.owner = gameObject;
            attackHitbox.gameObject.SetActive(false);
        }

        CacheAttackDurations();
    }

    void CacheAttackDurations()
    {
        attackDurations = new float[Mathf.Max(2, attackCount)];
        for (int i = 0; i < attackDurations.Length; i++) attackDurations[i] = 0.6f;

        if (anim == null || anim.runtimeAnimatorController == null) return;
        foreach (var clip in anim.runtimeAnimatorController.animationClips)
        {
            if (clip.name == "Attack1") attackDurations[0] = clip.length;
            else if (clip.name == "Attack2") attackDurations[1] = clip.length;
        }
    }

    void Update()
    {
        if (stunTimer > 0f) stunTimer -= Time.deltaTime;
        if (attackTimer > 0f)
        {
            attackElapsed += Time.deltaTime;
            attackTimer -= Time.deltaTime;
            if (attackTimer <= 0f)
            {
                attackElapsed = 0f;
                if (stayRedDuringAttack)
                    StopAttackPulse();
                if (attackHitbox != null)
                    attackHitbox.gameObject.SetActive(false);
            }
        }
        UpdateAttackPulse(Time.deltaTime);

        if (dead)
        {
            if (!deathAnimTriggered)
            {
                deathFallTimer += Time.deltaTime;
                if (anim != null && anim.runtimeAnimatorController != null)
                {
                    anim.SetBool(H_Grounded, false);
                    anim.SetFloat(H_VelY, rb != null ? Mathf.Min(-1f, rb.linearVelocity.y) : -5f);
                }
                if (deathFallTimer >= Mathf.Max(0.25f, maxDeferredFallTime))
                {
                    TriggerDeathAnimation();
                    NotifyCorpseLanded(false);
                }
                return;
            }

            deadTimer += Time.deltaTime;

            // Drain to dust across the absorb window, so the body visibly decays and you
            // can read how long is left to absorb it.
            Color corpseColor = CorpseElementColor;
            float decayProgress = Mathf.Clamp01((deadTimer - deathAnimTime) / Mathf.Max(absorbWindow, 0.01f));
            if (flash != null)
            {
                flash.SetDeath(decayProgress, corpseColor, corpseGlowIntensity);
                if (deadTimer >= deathAnimTime + absorbWindow) Disappear();
            }
            else if (deadTimer >= deathAnimTime + absorbWindow) Disappear();

            // Elemental motes rise off the body, thinning out as it decays - the visual
            // clock on how long is left to absorb it.
            if (CanAbsorb)
            {
                moteTimer -= Time.unscaledDeltaTime;
                if (moteTimer <= 0f)
                {
                    float remaining = 1f - decayProgress;
                    moteTimer = Mathf.Lerp(moteIntervalEnd, moteIntervalStart, remaining);
                    var b = box != null ? box.bounds : new Bounds(transform.position, Vector3.one);
                    FXKit.SoulMote(new Vector3(b.center.x, b.min.y + b.size.y * 0.25f, transform.position.z),
                                   corpseColor, remaining);
                }
            }
            return;
        }

        if (anim != null) anim.SetFloat(H_Speed, Mathf.Abs(rb.linearVelocity.x));
        ApplyFacing();

        if (marked)
        {
            // Embers and a bobbing chevron: the mark has to be obvious at a glance.
            emberTimer -= Time.unscaledDeltaTime;
            if (emberTimer <= 0f)
            {
                emberTimer = 0.055f;
                var b = box != null ? box.bounds : new Bounds(transform.position, Vector3.one);
                FXKit.Embers(b.center, Mathf.Max(b.size.x, b.size.y) * 0.45f);
            }
            if (marker != null)
            {
                var lp = marker.localPosition;
                float bob = Mathf.Sin(Time.unscaledTime * 5f) * (0.06f / Mathf.Max(transform.lossyScale.y, 0.001f) * 3f);
                marker.localPosition = new Vector3(lp.x, markerBaseY + bob, lp.z);
                // counter the parent's facing flip so the chevron never mirrors
                float sx = Mathf.Abs(marker.localScale.x) * (transform.localScale.x < 0f ? -1f : 1f);
                marker.localScale = new Vector3(sx, Mathf.Abs(marker.localScale.y), 1f);
            }
        }
    }

    /// <summary>
    /// Kick off the hit shudder. Tiny and brief by design - it should register as weight
    /// behind the blow, not as the enemy being thrown about.
    /// </summary>
    public void HitJolt(int dir, bool critical)
    {
        joltDir = dir >= 0 ? 1 : -1;
        joltAmount = (critical ? hitJoltCrit : hitJoltAmount) * Mathf.Max(0.01f, transform.localScale.x);
        joltDuration = critical ? hitJoltTime * 1.35f : hitJoltTime;
        joltTimer = joltDuration;
    }

    void LateUpdate()
    {
        // Take our own offset back off before doing anything else, but ONLY if nothing
        // else moved the transform since we applied it. With interpolation on, physics
        // rewrites the pose every frame and our offset is already gone; with it off, the
        // pose only changes on physics steps and the offset would otherwise accumulate.
        // Comparing against what we left behind covers both without guessing.
        if (joltOffset != Vector3.zero)
        {
            if ((transform.position - joltAppliedPos).sqrMagnitude < 1e-8f)
                transform.position -= joltOffset;
            joltOffset = Vector3.zero;
        }

        if (joltTimer <= 0f) return;

        joltTimer -= Time.unscaledDeltaTime;
        float u = Mathf.Clamp01(joltTimer / Mathf.Max(joltDuration, 0.0001f));
        // Several oscillations across a very short window, shrinking as it goes, so it
        // buzzes and settles rather than swinging.
        float phase = Mathf.Sin(u * Mathf.PI * 7f);
        joltOffset = new Vector3(phase * joltAmount * u * joltDir, 0f, 0f);
        transform.position += joltOffset;
        joltAppliedPos = transform.position;
    }

    void FixedUpdate()
    {
        if (dead)
        {
            // Keep dead bodies falling crisply under gameplay gravity, landing cleanly on
            // platforms/floors, and bleeding off horizontal slide so they settle where they land.
            if (rb != null && !rb.isKinematic)
            {
                UpdateDeadPlatformPassThrough();
                bool groundedNow = CheckCorpseGrounded();

                if (!groundedNow && deathExtraGravity > 0f)
                {
                    rb.AddForce(Vector3.down * deathExtraGravity, ForceMode.Acceleration);
                }

                var dv = rb.linearVelocity;
                if (!groundedNow && dv.y < lastCorpseVelY)
                {
                    lastCorpseVelY = dv.y;
                }

                float dampRate = groundedNow ? groundDamping * 1.5f : groundDamping * 0.35f;
                dv.x = Mathf.MoveTowards(dv.x, 0f, dampRate * Time.fixedDeltaTime);
                if (maxDeathFallSpeed > 0f && dv.y < -maxDeathFallSpeed)
                {
                    dv.y = -maxDeathFallSpeed;
                }
                rb.linearVelocity = dv;

                if (!deathLanded && groundedNow && dv.y <= 0.5f)
                {
                    OnCorpseLanded();
                }
            }
            return;
        }
        if (IsLocomotionControlled && !IsStunned) return;
        // Bleed off knockback so a shoved enemy settles instead of sliding away.
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, groundDamping * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void UpdateDeadPlatformPassThrough()
    {
        if (box == null || !box.enabled || rb == null) return;
        float vy = rb.linearVelocity.y;
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p != null) p.UpdatePassThrough(box, vy, false);
        }
    }

    bool CheckCorpseGrounded()
    {
        if (box == null || !box.enabled) return false;

        Bounds b = box.bounds;
        Vector3 halfExtents = new Vector3(
            Mathf.Max(0.05f, b.extents.x * 0.85f),
            0.05f,
            Mathf.Max(0.05f, b.extents.z * 0.5f));
        const float castLift = 0.10f;
        const float checkDist = 0.14f;
        Vector3 origin = new Vector3(b.center.x, b.min.y + castLift, b.center.z);

        int hitCount = Physics.BoxCastNonAlloc(
            origin, halfExtents, Vector3.down, deathGroundHits,
            Quaternion.identity, castLift + checkDist, deathGroundMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = deathGroundHits[i];
            if (hit.collider == null || hit.collider == box) continue;
            if (Physics.GetIgnoreCollision(box, hit.collider)) continue;
            if (hit.normal.y < 0.5f) continue;
            return true;
        }
        return false;
    }

    void OnCorpseLanded()
    {
        deathLanded = true;
        if (!deathAnimTriggered)
        {
            TriggerDeathAnimation();
        }
        NotifyCorpseLanded(true);
    }

    void TriggerDeathAnimation()
    {
        deathAnimTriggered = true;
        if (anim != null && anim.runtimeAnimatorController != null)
        {
            anim.ResetTrigger(H_Hit);
            anim.ResetTrigger(H_Attack);
            anim.SetBool(H_Grounded, true);
            anim.SetFloat(H_VelY, 0f);
            anim.SetBool(H_IsDead, true);
        }
    }

    void NotifyCorpseLanded(bool spawnPuff)
    {
        if (corpseLandedNotified) return;
        corpseLandedNotified = true;

        if (spawnPuff && Application.isPlaying)
        {
            float impactSpeed = Mathf.Max(6f, Mathf.Abs(lastCorpseVelY));
            Vector3 feet = box != null
                ? new Vector3(box.bounds.center.x, box.bounds.min.y, transform.position.z)
                : transform.position;
            FXKit.LandPuff(feet, impactSpeed);
        }

        CorpseLanded?.Invoke(this);
    }

    /// <summary>Flag this enemy for a critical. Set during a time warp, spent on the next blow.</summary>
    public void SetMarked(bool on)
    {
        if (on && (dead || IsUntargetable)) on = false;
        marked = on;
        if (flash != null) flash.SetMarked(on);
        EnsureMarker();
        if (marker != null) marker.gameObject.SetActive(on);
    }

    /// <summary>Floating chevron over a marked enemy, so the tag is readable at a glance.</summary>
    void EnsureMarker()
    {
        if (marker != null) return;
        var go = new GameObject("MarkIndicator");
        go.transform.SetParent(transform, false);
        var sr2 = go.AddComponent<SpriteRenderer>();
        sr2.sprite = FXKit.MarkerSprite;
        sr2.color = new Color(1f, 0.3f, 0.15f, 1f);
        sr2.sortingOrder = 45;
        marker = go.transform;
        markerBaseY = box != null ? (box.center.y + box.size.y * 0.62f) : 0.6f;
        go.transform.localPosition = new Vector3(box != null ? box.center.x : 0f, markerBaseY, -0.4f);
        float s = box != null ? 0.35f / Mathf.Max(transform.lossyScale.x, 0.001f) * 3f : 0.3f;
        go.transform.localScale = Vector3.one * s;
        go.SetActive(false);
    }

    public void TakeDamage(DamageInfo info)
    {
        if (dead || IsUntargetable) return;

        // A time-warp mark is spent on the next hit that lands, turning it into an ambush.
        bool markCrit = marked;
        if (markCrit)
        {
            info.amount *= markedCritMultiplier;
            info.isCritical = true;
            SetMarked(false);
        }

        health -= info.amount;
        bool poiseHeld = hasHyperArmorDuringAttack && IsAttacking && health > 0f;
        if (!poiseHeld)
        {
            stunTimer = hitStunTime;
            attackTimer = 0f;
            attackElapsed = 0f;
            StopAttackPulse();
            if (anim != null) anim.ResetTrigger(H_Attack);
            if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);
        }

        bool triggeredPush = pushDefense != null && pushDefense.ProcessHit(info, ref health);

        // Face the blow, so a hit from behind turns the enemy around (unless locked into a boss swing).
        int push = info.PushDirection(transform.position);

        // Impact reads from the contact point on the body, not the enemy's origin.
        var bounds = box != null ? box.bounds : new Bounds(transform.position, Vector3.one);
        Vector3 contact = new Vector3(
            bounds.center.x - push * bounds.extents.x * 0.6f,
            bounds.center.y + bounds.extents.y * 0.12f,
            bounds.center.z);
        GameFeel.HitAt(gameObject, contact, push, info.isCritical);

        if (!poiseHeld)
        {
            facing = -push;
            ApplyFacing();
        }

        if (triggeredPush && pushDefense.clearEnemyStunOnPush)
        {
            stunTimer = 0f;
            if (!poiseHeld)
            {
                var v = rb.linearVelocity;
                v.x = 0f;
                rb.linearVelocity = v;
            }
            var pushReceiver = GetComponent<IEnemyPushReceiver>();
            if (pushReceiver != null) pushReceiver.OnDefensivePushTriggered();
        }
        else if (!poiseHeld)
        {
            float force = info.knockback * (1f - knockbackResistance);
            var v = rb.linearVelocity;
            v.x = push * force;
            rb.linearVelocity = v;
        }

        if (health <= 0f)
        {
            if (info.attacker != null)
            {
                var warp = info.attacker.GetComponent<TimeWarp>();
                if (warp != null) warp.OnEnemyKilled();
            }
            Die();
        }
        else
        {
            if (!triggeredPush && !poiseHeld && anim != null) anim.SetTrigger(H_Hit);
            if (audioFX != null) audioFX.PlayTakeHit();
        }
    }

    void Die()
    {
        dead = true;
        IsUntargetable = false;
        deadTimer = 0f;
        deathFallTimer = 0f;
        deathLanded = false;
        deathAnimTriggered = false;
        corpseLandedNotified = false;
        attackTimer = 0f;
        StopAttackPulse();
        health = 0f;
        SetMarked(false);
        GameFeel.Shake(0.3f);
        GameFeel.Hitstop(0.07f);
        //FXKit.DeathDust(box != null ? box.bounds.center : transform.position, box != null ? Mathf.Max(0.6f, box.bounds.size.y / 3.5f) : 1f);
        FXKit.DeathSplatter(box != null ? box.bounds.center : transform.position);
        if (audioFX != null) audioFX.PlayDeath();
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);

        // Stay physical so a body killed in mid-air falls and lands instead of hanging
        // there. The collider stays on purely to meet the ground - PhysicsLayers stops
        // characters colliding with each other, so a corpse never blocks anyone.
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.WakeUp();
            // Keep a little of the death blow's horizontal momentum and cap any upward
            // carry so mid-air kills arc cleanly down instead of floating upward.
            float currentVy = rb.linearVelocity.y;
            float deathVy = currentVy > 0f ? Mathf.Min(currentVy * 0.25f, 2.5f) : currentVy;
            if (deferDeathAnimUntilGrounded)
            {
                deathVy = Mathf.Min(deathVy, -1.5f);
            }
            rb.linearVelocity = new Vector3(rb.linearVelocity.x * 0.35f, deathVy, 0f);
            lastCorpseVelY = deathVy;
        }

        deathLanded = CheckCorpseGrounded();
        if (deferDeathAnimUntilGrounded && !deathLanded)
        {
            if (anim != null && anim.runtimeAnimatorController != null)
            {
                anim.ResetTrigger(H_Hit);
                anim.ResetTrigger(H_Attack);
                anim.SetBool(H_Grounded, false);
                anim.SetFloat(H_VelY, Mathf.Min(-1f, lastCorpseVelY));
                if (anim.HasState(0, H_StateFall))
                {
                    anim.Play(H_StateFall, 0, 0f);
                }
            }
        }
        else
        {
            TriggerDeathAnimation();
        }

        if (Application.isPlaying)
        {
            EnemyFlankCoordinator.Instance?.OnEnemyKilled(this);
            Died?.Invoke(this);
            OnAnyEnemyDied?.Invoke(this);
            if (deathLanded)
            {
                NotifyCorpseLanded(false);
            }
        }
    }

    /// <summary>
    /// Uniformly scales this enemy (e.g. for Bosses) and refreshes <c>baseScaleX</c> so
    /// <c>ApplyFacing()</c> preserves the scaled width instead of squashing back to prefab width.
    /// </summary>
    public void SetUniformScale(float scaleMultiplier)
    {
        if (scaleMultiplier <= 0.05f) return;
        Vector3 s = transform.localScale;
        float sign = s.x < 0f ? -1f : 1f;
        float magX = Mathf.Abs(s.x) * scaleMultiplier;
        transform.localScale = new Vector3(sign * magX, s.y * scaleMultiplier, s.z * scaleMultiplier);
        baseScaleX = magX;
        ApplyFacing();
    }

    /// <summary>Scales this enemy's health and attack damage for higher rounds.</summary>
    public void ApplyRoundScaling(float healthMultiplier, float damageMultiplier)
    {
        if (healthMultiplier > 0f && !Mathf.Approximately(healthMultiplier, 1f))
        {
            maxHealth = Mathf.Max(1f, maxHealth * healthMultiplier);
            health = maxHealth;
        }
        if (damageMultiplier > 0f && !Mathf.Approximately(damageMultiplier, 1f))
        {
            attack1Damage *= damageMultiplier;
            attack2Damage *= damageMultiplier;
        }
    }

    /// <summary>
    /// Applies the finishing-difficulty parameter across HP, damage, hit-stun resistance,
    /// attack/chase cadence, and defensive combo-break resilience.
    /// </summary>
    public void ApplyDifficultyTuning(float difficulty)
    {
        float d = Mathf.Clamp(difficulty, 0.25f, 4.0f);
        difficultyMultiplier = d;

        float hpMult = GameSettings.ComputeDifficultyHealthMult(d);
        float dmgMult = GameSettings.ComputeDifficultyDamageMult(d);
        float aggro = GameSettings.ComputeDifficultyAggressionMult(d);

        ApplyRoundScaling(hpMult, dmgMult);

        // Harder enemies recover faster from hit-stun and hold poise better
        hitStunTime = Mathf.Clamp(hitStunTime / Mathf.Sqrt(aggro), 0.06f, 0.45f);
        if (d > 1.05f)
        {
            knockbackResistance = Mathf.Clamp01(knockbackResistance + (d - 1f) * 0.08f);
        }

        // Tune movement & attack cadence on whichever AI script drives this enemy
        var ai = GetComponent<EnemyAI>();
        if (ai != null)
        {
            ai.attack1Cooldown = Mathf.Clamp(ai.attack1Cooldown / aggro, 0.35f, 2.2f);
            ai.attack2Cooldown = Mathf.Clamp(ai.attack2Cooldown / aggro, 0.55f, 2.6f);
            ai.dashCooldown = Mathf.Clamp(ai.dashCooldown / aggro, 0.65f, 2.8f);
            ai.walkSpeed *= Mathf.Lerp(0.88f, 1.24f, Mathf.InverseLerp(0.5f, 3.0f, d));
        }

        var push = GetComponent<EnemyPush>();
        if (push != null)
        {
            if (d >= 1.6f)
            {
                push.maxLethalSaves = Mathf.Max(push.maxLethalSaves, 2);
                push.hitsBeforePush = Mathf.Max(1, push.hitsBeforePush);
            }
            else if (d <= 0.7f)
            {
                push.maxLethalSaves = 0;
                push.hitsBeforePush = Mathf.Max(3, push.hitsBeforePush);
            }
        }
    }

    void Disappear()
    {
        if (audioFX != null) audioFX.PlayVaporize();
        gameObject.SetActive(false);
    }

    /// <summary>Resolves which stolen enemy signature ability this enemy grants upon absorption.</summary>
    public EnemyAbilityType ResolveAbilityType()
    {
        if (abilityOverride != EnemyAbilityType.None) return abilityOverride;
        if (GetComponent<BatAI>() != null) return EnemyAbilityType.BatFlightSwoop;
        if (GetComponent<RatAI>() != null) return EnemyAbilityType.RatBurrowAmbush;

        var ai = GetComponent<EnemyAI>();
        if (ai != null && ai.mainAttackIsJumpOnPlayer) return EnemyAbilityType.SlimeLeapSlam;

        string lower = string.IsNullOrEmpty(enemyName) ? gameObject.name.ToLowerInvariant() : enemyName.ToLowerInvariant();
        if (lower.Contains("bat")) return EnemyAbilityType.BatFlightSwoop;
        if (lower.Contains("rat")) return EnemyAbilityType.RatBurrowAmbush;
        if (lower.Contains("slime")) return EnemyAbilityType.SlimeLeapSlam;
        return EnemyAbilityType.SoldierDashSlash;
    }

    /// <summary>Colour used for this corpse's glow, motes, and siphon stream so players recognize the power.</summary>
    public Color CorpseElementColor
    {
        get
        {
            EnemyAbilityType ability = ResolveAbilityType();
            return ability != EnemyAbilityType.None ? EnemyAbilityCatalog.ColorOf(ability) : ElementColors.Of(element);
        }
    }

    /// <summary>Consume this body. Returns the element granted, or None if too late.</summary>
    public Element Absorb(out int value)
    {
        return Absorb(out value, out _);
    }

    /// <summary>Consume this body. Returns both the element and the stolen enemy signature ability.</summary>
    public Element Absorb(out int value, out EnemyAbilityType grantedAbility)
    {
        value = 0;
        grantedAbility = EnemyAbilityType.None;
        if (!CanAbsorb) return Element.None;
        value = elementValue;
        grantedAbility = ResolveAbilityType();
        var e = element;
        Disappear();
        return e;
    }

    /// <summary>Swing. Hitbox window lives in the attack clips.</summary>
    public void Attack(int index = -1)
    {
        if (dead || IsStunned) return;
        if (anim == null) return;
        int pick = index >= 0 ? index : UnityEngine.Random.Range(0, Mathf.Max(1, attackCount));
        CurrentAttackIndex = pick;
        float clipLen = (attackDurations != null && pick < attackDurations.Length) ? attackDurations[pick] : 0.6f;
        // End the active attack state when the slash finishes (0.52s) rather than lingering into idle recovery,
        // unless the enemy is configured to use the full clip duration (e.g. jump-pounce attacks).
        attackTimer = (useFullClipAttackDuration || stayRedDuringAttack) ? clipLen : Mathf.Min(clipLen, 0.53f);
        attackElapsed = 0f;

        if (attackHitbox != null)
        {
            attackHitbox.gameObject.SetActive(false);
            attackHitbox.damage = CurrentAttackDamage;
            attackHitbox.knockback = CurrentAttackKnockback;
        }

        anim.ResetTrigger(H_Hit);
        anim.SetInteger(H_AttackIndex, pick);
        anim.SetTrigger(H_Attack);
        TriggerAttackPulse();
        if (audioFX != null) audioFX.PlayAttackSwing(pick);
    }

    bool IsInAttackAnimationState()
    {
        if (anim == null) return true;
        // Immediately after SetTrigger(H_Attack), allow 0.08s for the Animator to enter the transition
        if (attackElapsed < 0.08f) return true;
        var state = anim.GetCurrentAnimatorStateInfo(0);
        if (state.shortNameHash == H_StateAttack1 || state.shortNameHash == H_StateAttack2)
            return true;
        if (anim.IsInTransition(0))
        {
            var next = anim.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash == H_StateAttack1 || next.shortNameHash == H_StateAttack2)
                return true;
        }
        return false;
    }

    void TriggerAttackPulse()
    {
        float duration = stayRedDuringAttack
            ? Mathf.Max(0.38f, attackTimer)
            : Mathf.Max(0.38f, attackPulseDuration);
        activePulseDuration = duration;

        // A light wash of red, not a solid repaint - the enemy must still read as itself.
        if (flash != null)
            flash.PulseAttackStart(attackPulseColor, duration, stayRedDuringAttack);

        // The real tell is a short glimmer at the top of the sprite, roughly head height.
        Vector3 head = box != null
            ? new Vector3(box.bounds.center.x, box.bounds.max.y - box.bounds.size.y * attackSparkleHeadInset, transform.position.z)
            : transform.position;
        FXKit.Sparkle(head, attackSparkleSize, attackSparkleColor, attackSparkleFps);
    }

    void StopAttackPulse()
    {
        attackPulseTimer = 0f;
        if (flash != null)
            flash.CancelAttackPulse();
    }

    // The expanding ring indicator was removed: it read as a crosshair stamped on the
    // enemy rather than a tell. The glimmer in TriggerAttackPulse replaces it.
    void UpdateAttackPulse(float dt) { }

    void EnsureAttackPulseRing()
    {
        if (attackPulseRing != null) return;
        var go = new GameObject("AttackPulseIndicator");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(
            box != null ? box.center.x : 0f,
            box != null ? box.center.y + 0.06f : 0.1f,
            -0.45f);

        attackPulseRing = go.AddComponent<SpriteRenderer>();
        attackPulseRing.sprite = GetAttackPulseSprite();
        var shader = Shader.Find("ForgottenKing/SpriteFlash");
        if (shader != null)
        {
            attackPulseMat = new Material(shader) { hideFlags = HideFlags.DontSave };
            attackPulseMat.SetFloat(P_UseTexColor, 0f);
            attackPulseMat.SetColor(P_FlashColor, new Color(1f, 0.08f, 0.08f, 1f));
            attackPulseRing.sharedMaterial = attackPulseMat;
        }
        attackPulseRing.sortingOrder = (sr != null ? sr.sortingOrder : 0) + 50;
        go.SetActive(false);
    }

    static Sprite GetAttackPulseSprite()
    {
        if (sharedAttackPulseSprite != null) return sharedAttackPulseSprite;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f - c) / c;
            float v = (y + 0.5f - c) / c;
            float d = Mathf.Sqrt(u * u + v * v);
            // Bold outer danger ring + inner pulse ring + bright crimson core glint
            float outerRing = 1f - Mathf.Clamp01(Mathf.Abs(d - 0.80f) / 0.16f);
            outerRing *= outerRing;
            float innerRing = (1f - Mathf.Clamp01(Mathf.Abs(d - 0.46f) / 0.12f)) * 0.75f;
            float coreGlow = Mathf.Clamp01(1f - d / 0.90f) * 0.42f;
            // Cross flare along horizontal & vertical axes for a sharp anime/samurai blade-draw glint
            float flareH = Mathf.Clamp01(1f - Mathf.Abs(v) / 0.08f) * Mathf.Clamp01(1f - Mathf.Abs(u) / 0.98f) * 0.85f;
            float flareV = Mathf.Clamp01(1f - Mathf.Abs(u) / 0.08f) * Mathf.Clamp01(1f - Mathf.Abs(v) / 0.85f) * 0.65f;
            float a = d > 1f ? 0f : Mathf.Clamp01(outerRing + innerRing + coreGlow + Mathf.Max(flareH, flareV));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();

        sharedAttackPulseSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        sharedAttackPulseSprite.hideFlags = HideFlags.DontSave;
        return sharedAttackPulseSprite;
    }

    void OnDestroy()
    {
        if (attackPulseMat != null) Destroy(attackPulseMat);
    }

    public void SetFacing(int dir)
    {
        if (dir == 0) return;
        facing = dir > 0 ? 1 : -1;
        ApplyFacing();
    }

    void ApplyFacing()
    {
        if (!flipWithScale)
        {
            if (sr != null) sr.flipX = facing < 0;
            return;
        }
        var ls = transform.localScale;
        float want = facing < 0 ? -baseScaleX : baseScaleX;
        if (!Mathf.Approximately(ls.x, want))
        {
            ls.x = want;
            transform.localScale = ls;
        }
    }
}
