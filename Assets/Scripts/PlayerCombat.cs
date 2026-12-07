using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Player melee. Left click swings; each click is one hit of a three-hit string
/// (Attack -> Attack2 -> AttackCombo). Let the window lapse, dash, or take a hit and the
/// string drops back to the first swing, so it is interruptible rather than a locked
/// animation chain.
///
/// The swing window itself is not timed here - the attack clips toggle the HitBox object,
/// so when a swing can connect is authored per animation.
/// </summary>
[RequireComponent(typeof(PlayerController))]
public class PlayerCombat : MonoBehaviour, IDamageable
{
    [Header("Health")]
    public float maxHealth = 100f;

    [Header("Combo")]
    [Tooltip("Swings in the string. Two: Attack then Attack2.")]
    public int comboLength = 2;
    [Tooltip("After a swing ends, click again within this long to continue the string. " +
             "Let it lapse and the next click starts from the first swing again.")]
    public float comboWindow = 0.50f;
    [Tooltip("A queued swing may start this early, so chaining does not feel laggy. " +
             "Keep small - it is a smoothing allowance, not an interrupt.")]
    public float chainLead = 0.06f;

    [Header("Taking Damage")]
    [Tooltip("Seconds of lost control after being hit.")]
    public float hitStunTime = 0.30f;
    [Tooltip("How far a hit shoves the player. Deliberately larger than what the player does to enemies.")]
    public float hitKnockback = 7f;
    [Tooltip("Seconds of invulnerability after being hit, so one enemy cannot lock you down.")]
    public float invulnTime = 0.45f;
    [Tooltip("Seconds the blood-red screen edge effect lasts when hurt.")]
    public float hurtVignetteDuration = 0.3f;

    [Header("Weapon")]
    [Tooltip("The HitBox child. Toggled by the attack animations, not by this script.")]
    public AttackHitbox attackHitbox;

    [Header("Fall Out Of Bounds")]
    [Tooltip("Kill the player immediately if they fall below the arena.")]
    public bool dieOnFallOut = true;
    [Tooltip("Automatically compute the fall-death height below the lowest ground collider in the scene.")]
    public bool autoDetectFallDeathY = true;
    [Tooltip("World units below the lowest ground collider before falling kills the player.")]
    [Min(1f)] public float fallDeathMargin = 6f;
    [Tooltip("Manual world Y threshold used when autoDetectFallDeathY is disabled (or if no ground colliders exist).")]
    public float fallDeathY = -8f;

    [Header("Debug (read-only)")]
    public float health;
    public int comboIndex;
    public bool dead;
    public float resolvedFallDeathY;

    PlayerController controller;
    PlayerAudio audioFX;
    TimeWarp warp;
    Animator anim;
    Rigidbody rb;
    float attackTimer;      // > 0 while a swing is still playing
    float comboTimer;       // grace after a swing to continue the string
    float invulnTimer;
    bool queuedSwing;       // a click made during a swing, fired when it ends
    bool isExecutionSwing;  // true while the time-warp execution swing clip is playing
    float[] swingDurations;

    /// <summary>True while a swing is playing. Plants movement and locks facing.</summary>
    public bool IsAttacking => attackTimer > 0f;

    /// <summary>Set by PlayerAbilities during invulnerable ability windows (burrow, dash-slash, slam, dive-swoop).</summary>
    public bool IsAbilityInvulnerable { get; set; }

    /// <summary>Set by PlayerAbilities while an active move consumes Attack/Ability input.</summary>
    public bool IsAbilitySuppressingAttack { get; set; }

    /// <summary>Immediately cancels an in-progress melee swing so a stolen ability takes over cleanly.</summary>
    public void CancelCurrentSwing()
    {
        attackTimer = 0f;
        queuedSwing = false;
        comboIndex = 0;
        comboTimer = 0f;
        isExecutionSwing = false;
        if (controller != null) controller.IsAttacking = false;
        if (attackHitbox != null)
        {
            attackHitbox.SetForceSuppressed(false);
            attackHitbox.gameObject.SetActive(false);
        }
    }

    static readonly int H_Attack      = Animator.StringToHash("AttackTrigger");
    static readonly int H_AttackIndex = Animator.StringToHash("AttackIndex");
    static readonly int H_Hit         = Animator.StringToHash("HitTrigger");
    static readonly int H_IsDead      = Animator.StringToHash("IsDead");

    // --- IDamageable ---
    public bool IsDead => dead;
    public Transform Transform => transform;
    public int Facing => controller != null ? controller.Facing : 1;

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        audioFX = GetComponent<PlayerAudio>();
        warp = GetComponent<TimeWarp>();
        anim = GetComponentInChildren<Animator>();
        rb = GetComponent<Rigidbody>();
        health = maxHealth;

        if (attackHitbox != null)
        {
            attackHitbox.owner = gameObject;
            attackHitbox.gameObject.SetActive(false);   // stays off until an attack clip enables it
        }

        CacheSwingDurations();
        ResolveFallDeathY();
    }

    void ResolveFallDeathY()
    {
        resolvedFallDeathY = fallDeathY;
        if (!autoDetectFallDeathY) return;

        LayerMask mask = controller != null ? controller.groundMask : (LayerMask)(~0);
        float lowestY = float.PositiveInfinity;
        bool found = false;

        foreach (var col in Object.FindObjectsByType<Collider>())
        {
            if (col == null || !col.enabled || col.isTrigger) continue;
            if (col.transform.IsChildOf(transform)) continue;
            int layerBit = 1 << col.gameObject.layer;
            if ((mask.value & layerBit) == 0) continue;

            float minY = col.bounds.min.y;
            if (minY < lowestY)
            {
                lowestY = minY;
                found = true;
            }
        }

        if (found)
        {
            resolvedFallDeathY = lowestY - Mathf.Max(1f, fallDeathMargin);
        }
    }

    /// <summary>Read each swing's real clip length, so a swing runs exactly as long as it looks.</summary>
    void CacheSwingDurations()
    {
        swingDurations = new float[Mathf.Max(1, comboLength)];
        for (int i = 0; i < swingDurations.Length; i++) swingDurations[i] = 0.4f;   // fallback

        if (anim == null || anim.runtimeAnimatorController == null) return;
        var names = new string[] { "Attack", "Attack2" };
        foreach (var clip in anim.runtimeAnimatorController.animationClips)
            for (int i = 0; i < swingDurations.Length && i < names.Length; i++)
                if (clip.name == names[i]) swingDurations[i] = clip.length;
    }

    /// <summary>Sets current health clamped to [0, maxHealth] (used when continuing a saved run).</summary>
    public void SetHealth(float value)
    {
        health = Mathf.Clamp(value, 0f, maxHealth);
    }

    void Update()
    {
        if (dead) return;
        if (GameMenuUI.IsGameplayBlocked) return;

        if (dieOnFallOut && transform.position.y < resolvedFallDeathY)
        {
            KillByFall();
            return;
        }

        if (invulnTimer > 0f) invulnTimer -= Time.deltaTime;

        if (attackTimer > 0f)
        {
            attackTimer -= Time.deltaTime;
            if (attackTimer <= 0f)
            {
                if (isExecutionSwing)
                {
                    isExecutionSwing = false;
                    if (attackHitbox != null) attackHitbox.SetForceSuppressed(false);
                }

                // Swing finished. A click made during it fires now rather than being lost.
                if (queuedSwing)
                {
                    queuedSwing = false;
                    StartSwing();
                }
                else comboTimer = comboWindow;
            }
        }
        else if (comboTimer > 0f)
        {
            comboTimer -= Time.deltaTime;
            if (comboTimer <= 0f) comboIndex = 0;   // string lapsed, back to swing one
        }

        // A dash abandons the string entirely.
        if (controller != null && controller.IsDashing)
        {
            comboIndex = 0;
            queuedSwing = false;
        }

        if (controller != null) controller.IsAttacking = IsAttacking;

        bool kbAttack = GameSettings.WasKeyboardActionPressedThisFrame(GameAction.Attack) && !GameMenuUI.IsPointerOverUI();
        bool gpAttack = GameSettings.WasGamepadActionPressedThisFrame(GameAction.Attack);
        if (kbAttack || gpAttack) OnAttackPressed();
    }

    /// <summary>
    /// A swing can never be cut short by another click. Clicking mid-swing queues the next
    /// one instead, which is what makes the two-hit string read as one deliberate chain.
    /// </summary>
    void OnAttackPressed()
    {
        if (dead) return;
        if (IsAbilitySuppressingAttack || ElementWheel.AnyWheelOpen) return;
        if (controller != null && controller.IsStunned) return;
        // Left click belongs to the warp while it is held or executing a teleport strike,
        // so it must not also start a normal swing.
        if (warp != null && (warp.IsSlowing || warp.IsExecuting)) return;

        if (attackTimer > chainLead) { queuedSwing = true; return; }
        if (attackTimer > 0f) { attackTimer = 0f; queuedSwing = false; }

        StartSwing();
    }

    void StartSwing()
    {
        if (controller != null) controller.FaceLatestMoveDirection();

        isExecutionSwing = false;
        if (attackHitbox != null)
        {
            attackHitbox.SetForceSuppressed(false);
            attackHitbox.ClearIgnoredTargets();
        }

        int currentSwing = comboIndex;
        anim.SetInteger(H_AttackIndex, currentSwing);
        anim.SetTrigger(H_Attack);

        attackTimer = swingDurations[Mathf.Clamp(currentSwing, 0, swingDurations.Length - 1)];
        comboTimer = 0f;
        comboIndex = (comboIndex + 1) % Mathf.Max(1, comboLength);

        int dir = controller != null ? controller.Facing : 1;
        // No particles on the swing itself - the impact FX fire off the enemy that is
        // actually struck (see GameFeel.HitAt), which is where the weight belongs.
        if (audioFX != null) audioFX.PlayAttackSwing(currentSwing);

        if (controller != null) controller.IsAttacking = true;
    }

    /// <summary>
    /// Called when a time-warp teleport begins/ends so no in-progress weapon hitbox can hit
    /// enemies along the teleport path.
    /// </summary>
    public void SetTeleportSuppressed(bool suppressed)
    {
        if (suppressed)
        {
            attackTimer = 0f;
            queuedSwing = false;
            isExecutionSwing = false;
            if (controller != null) controller.IsAttacking = false;
        }
        if (attackHitbox != null)
        {
            attackHitbox.SetForceSuppressed(suppressed || isExecutionSwing);
            if (suppressed) attackHitbox.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// A guaranteed strike used by the time-warp execution. Damage is applied directly
    /// rather than through the swing's hitbox window: an ambush that whiffed because the
    /// animation timing drifted would feel broken, and the player never chose the timing.
    /// </summary>
    public void ExecuteStrike(Enemy target, float damageMultiplier = 1f)
    {
        if (target == null || target.IsDead) return;

        isExecutionSwing = true;
        if (attackHitbox != null)
        {
            attackHitbox.SetForceSuppressed(true);
            attackHitbox.SuppressForSwing();
            attackHitbox.IgnoreTargetForSwing(target);
            attackHitbox.gameObject.SetActive(false);
        }

        int currentSwing = comboIndex;
        anim.SetInteger(H_AttackIndex, currentSwing);
        anim.SetTrigger(H_Attack);
        attackTimer = swingDurations[Mathf.Clamp(currentSwing, 0, swingDurations.Length - 1)];
        comboIndex = (comboIndex + 1) % Mathf.Max(1, comboLength);

        float dmg = (attackHitbox != null ? attackHitbox.damage : 10f) * damageMultiplier;
        target.TakeDamage(new DamageInfo
        {
            amount = dmg,
            sourcePoint = transform.position,
            knockback = attackHitbox != null ? attackHitbox.knockback : 4f,
            isCritical = false,
            attacker = gameObject
        });
    }

    public void TakeDamage(DamageInfo info)
    {
        if (dead || invulnTimer > 0f || IsAbilityInvulnerable) return;

        health -= info.amount;
        invulnTimer = invulnTime;

        // Taking a hit reads heavier than dealing one - bigger shake, longer freeze.
        GameFeel.Flash(gameObject);
        GameFeel.Hitstop(0.08f);
        GameFeel.Shake(0.25f);
        HurtScreenFX.Flash(hurtVignetteDuration);

        // Getting hit breaks the string and cancels the swing in progress.
        comboIndex = 0;
        attackTimer = 0f;
        queuedSwing = false;
        comboTimer = 0f;
        if (controller != null) controller.IsAttacking = false;
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);

        int push = info.PushDirection(transform.position);

        if (health <= 0f)
        {
            dead = true;
            health = 0f;
            if (anim != null) anim.SetBool(H_IsDead, true);
            if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);
            if (controller != null) controller.ApplyStun(999f, Vector2.zero);
            if (audioFX != null) audioFX.PlayDeath();
            return;
        }

        if (anim != null) anim.SetTrigger(H_Hit);
        if (audioFX != null) audioFX.PlayHurt();
        if (controller != null)
            controller.ApplyStun(hitStunTime, new Vector2(push * hitKnockback, hitKnockback * 0.35f));
    }

    /// <summary>
    /// Kills the player immediately upon falling out of the arena, bypassing post-hit
    /// invulnerability and halting the fall so the camera does not plunge into the void.
    /// </summary>
    public void KillByFall()
    {
        if (dead) return;

        dead = true;
        health = 0f;
        comboIndex = 0;
        attackTimer = 0f;
        queuedSwing = false;
        comboTimer = 0f;
        invulnTimer = 0f;

        if (controller != null)
        {
            controller.IsAttacking = false;
            controller.ApplyStun(999f, Vector2.zero);
        }
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        GameFeel.Shake(0.25f);
        HurtScreenFX.Flash(hurtVignetteDuration);
        if (anim != null) anim.SetBool(H_IsDead, true);
        if (audioFX != null) audioFX.PlayDeath();
    }

    /// <summary>
    /// Called when an enemy pushes the player away to save itself after taking hits.
    /// Cancels any active swing and pushes the player back by <paramref name="distance"/> units.
    /// </summary>
    public void OnPushedByEnemy(int pushDirection, float distance, float duration, float upwardLift, float extraStun, float damage = 0f, GameObject pusher = null)
    {
        if (dead || IsAbilityInvulnerable) return;

        // Cancel any active or queued attack swing immediately.
        comboIndex = 0;
        attackTimer = 0f;
        queuedSwing = false;
        comboTimer = 0f;
        if (controller != null) controller.IsAttacking = false;
        if (attackHitbox != null) attackHitbox.gameObject.SetActive(false);

        if (damage > 0f && invulnTimer <= 0f)
        {
            health = Mathf.Max(1f, health - damage);
            invulnTimer = invulnTime;
            GameFeel.Flash(gameObject);
            HurtScreenFX.Flash(hurtVignetteDuration);
        }

        if (anim != null) anim.SetTrigger(H_Hit);
        if (audioFX != null) audioFX.PlayHurt();
        if (controller != null)
            controller.ApplyPush(pushDirection, distance, duration, upwardLift, extraStun);
    }
}
