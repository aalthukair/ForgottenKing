using UnityEngine;

/// <summary>
/// Standardised enemy. Every enemy type uses this same component - what differs between
/// them is the animator, the sprite set and the numbers in the Inspector, not the code.
///
/// Carries an <see cref="Element"/>. When killed the body lingers for a window during
/// which the player can absorb that element; once the window closes the body disappears.
/// Nothing consumes the element yet beyond counting it - that is the framework for later.
/// </summary>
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

    [Header("Stats")]
    public float maxHealth = 30f;
    [Tooltip("0 = shoved the full distance, 1 = immovable. Kept high so the player can combo.")]
    [Range(0f, 1f)] public float knockbackResistance = 0.7f;
    [Tooltip("Seconds of hit-stun before acting again.")]
    public float hitStunTime = 0.25f;
    [Tooltip("Horizontal speed bled per second, so knockback settles.")]
    public float groundDamping = 12f;

    [Header("Death / Absorb")]
    [Tooltip("Seconds the body stays absorbable before it disappears.")]
    public float absorbWindow = 6f;
    [Tooltip("Seconds the death animation plays before the absorb window starts counting.")]
    public float deathAnimTime = 0.6f;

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
    Animator anim;
    SpriteRenderer sr;
    SpriteFlash flash;
    EnemyAudio audioFX;
    Transform marker;
    float markerBaseY;
    float emberTimer;
    float stunTimer;
    float attackTimer;
    float deadTimer;
    float baseScaleX = 1f;
    int facing = -1;              // soldiers are authored facing right; -1 looks left
    float[] attackDurations;

    static readonly int H_Speed       = Animator.StringToHash("Speed");
    static readonly int H_Hit         = Animator.StringToHash("HitTrigger");
    static readonly int H_Attack      = Animator.StringToHash("AttackTrigger");
    static readonly int H_AttackIndex = Animator.StringToHash("AttackIndex");
    static readonly int H_IsDead      = Animator.StringToHash("IsDead");

    // --- IDamageable ---
    public bool IsDead => dead;
    public Transform Transform => transform;
    public int Facing => facing;

    /// <summary>True while the corpse can still be absorbed.</summary>
    public bool CanAbsorb => dead && deadTimer >= deathAnimTime && deadTimer < deathAnimTime + absorbWindow;
    public float AbsorbTimeRemaining => Mathf.Max(0f, deathAnimTime + absorbWindow - deadTimer);
    public bool IsStunned => stunTimer > 0f;
    public bool IsAttacking => attackTimer > 0f;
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
        audioFX = GetComponent<EnemyAudio>();
        if (audioFX == null) audioFX = gameObject.AddComponent<EnemyAudio>();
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
            attackTimer -= Time.deltaTime;
            if (attackTimer <= 0f && attackHitbox != null)
                attackHitbox.gameObject.SetActive(false);
        }

        if (dead)
        {
            deadTimer += Time.deltaTime;

            // Drain to dust across the absorb window, so the body visibly decays and you
            // can read how long is left to absorb it.
            if (flash != null)
            {
                float total = deathAnimTime + absorbWindow;
                flash.SetDeath(Mathf.Clamp01((deadTimer - deathAnimTime) / Mathf.Max(absorbWindow, 0.01f)));
                if (deadTimer >= total) Disappear();
            }
            else if (deadTimer >= deathAnimTime + absorbWindow) Disappear();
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

    void FixedUpdate()
    {
        if (dead) return;
        if (IsLocomotionControlled && !IsStunned) return;
        // Bleed off knockback so a shoved enemy settles instead of sliding away.
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, groundDamping * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    /// <summary>Flag this enemy for a critical. Set during a time warp, spent on the next blow.</summary>
    public void SetMarked(bool on)
    {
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
        if (dead) return;

        // A time-warp mark is spent on the next hit that lands, turning it into an ambush.
        bool markCrit = marked;
        if (markCrit)
        {
            info.amount *= markedCritMultiplier;
            info.isCritical = true;
            SetMarked(false);
        }

        health -= info.amount;
        stunTimer = hitStunTime;
        attackTimer = 0f;
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);

        GameFeel.Impact(gameObject, info.isCritical);

        // Face the blow, so a hit from behind turns the enemy around.
        int push = info.PushDirection(transform.position);
        facing = -push;
        ApplyFacing();

        float force = info.knockback * (1f - knockbackResistance);
        var v = rb.linearVelocity;
        v.x = push * force;
        rb.linearVelocity = v;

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
            if (anim != null) anim.SetTrigger(H_Hit);
            if (audioFX != null) audioFX.PlayTakeHit();
        }
    }

    void Die()
    {
        dead = true;
        deadTimer = 0f;
        attackTimer = 0f;
        health = 0f;
        SetMarked(false);
        GameFeel.Shake(0.2f);
        GameFeel.Hitstop(0.07f);
        FXKit.DeathDust(box != null ? box.bounds.center : transform.position,
                        box != null ? Mathf.Max(0.6f, box.bounds.size.y / 3.5f) : 1f);
        if (anim != null) anim.SetBool(H_IsDead, true);
        if (audioFX != null) audioFX.PlayDeath();
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);
        if (box != null) box.enabled = false;              // stop blocking the player
        rb.linearVelocity = Vector3.zero;
        rb.isKinematic = true;
    }

    void Disappear()
    {
        if (audioFX != null) audioFX.PlayVaporize();
        gameObject.SetActive(false);
    }

    /// <summary>Consume this body. Returns the element granted, or None if too late.</summary>
    public Element Absorb(out int value)
    {
        value = 0;
        if (!CanAbsorb) return Element.None;
        value = elementValue;
        var e = element;
        Disappear();
        return e;
    }

    /// <summary>Swing. Hitbox window lives in the attack clips.</summary>
    public void Attack(int index = -1)
    {
        if (dead || IsStunned) return;
        if (anim == null) return;
        int pick = index >= 0 ? index : Random.Range(0, Mathf.Max(1, attackCount));
        CurrentAttackIndex = pick;
        attackTimer = (attackDurations != null && pick < attackDurations.Length) ? attackDurations[pick] : 0.6f;

        if (attackHitbox != null)
        {
            attackHitbox.gameObject.SetActive(false);
            attackHitbox.damage = CurrentAttackDamage;
            attackHitbox.knockback = CurrentAttackKnockback;
        }

        anim.SetInteger(H_AttackIndex, pick);
        anim.SetTrigger(H_Attack);
        if (audioFX != null) audioFX.PlayAttackSwing(pick);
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
