using UnityEngine;

/// <summary>
/// Dedicated multi-phase Boss AI brain for <see cref="Enemy"/> bosses (The Warden in Dead Forest,
/// The Royal Guard in Sunken Crypt).
///
/// Replaces the generic mook flanking <see cref="EnemyAI"/> on bosses so scaled bosses:
/// - Never get stuck waiting for flank slots or missing attacks due to pivot/hitbox scale offsets.
/// - Actively pursue the player across platforms (leaping up or dropping through one-way ledges).
/// - Unleash 4 readable, telegraphed moves: Heavy Cleave, Shadow Dash-Slash, Leaping Shockwave Slam,
///   and Ranged Energy Wave, plus a dramatic Phase 2 Enrage below 50% HP.
/// - Scale cleanly with the enemy finishing-difficulty multiplier.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class BossCombatBrain : MonoBehaviour, IEnemyPushReceiver
{
    enum BossState
    {
        Chase,
        MeleeTelegraph,
        MeleeSwing,
        DashTelegraph,
        DashLunge,
        LeapTelegraph,
        LeapAirborne,
        WaveTelegraph,
        WaveCast,
        Recover
    }

    [Header("Identity & Visuals")]
    public Color themeColor = new Color(0.32f, 0.96f, 0.60f, 1f);
    public string enrageWhisperSpeaker = "BOSS ENRAGED";
    public string enrageWhisperMessage = "Power surges through the guardian — its strikes grow faster and deadlier!";

    [Header("Difficulty & Scaling")]
    [Range(0.25f, 4.0f)] public float difficultyMultiplier = 1.0f;

    [Header("Movement")]
    public float walkSpeed = 6.2f;
    public float walkAccel = 36f;
    public float dashSpeed = 19.5f;
    public float extraGravity = 24f;
    public LayerMask groundMask = 192;

    [Header("Combat Tuning")]
    public float meleeReach = 2.6f;          // edge-to-edge gap from boss collider to player collider
    public float meleeDamage = 14f;
    public float dashDamage = 18f;
    public float slamDamage = 20f;
    public float waveDamage = 15f;
    public float slamRadius = 5.0f;
    public float baseAttackCooldown = 0.78f;

    Enemy enemy;
    Rigidbody rb;
    BoxCollider box;
    Animator anim;
    EnemyAudio audioFX;
    PlayerCombat player;
    Collider playerCol;
    TimeWarp playerWarp;

    BossState state = BossState.Chase;
    float stateTimer;
    bool stateHitApplied;
    bool comboFollowUpQueued;
    bool phase2Triggered;

    float attackCooldownTimer = 0.65f;
    float dashMoveCooldown = 2.4f;
    float slamMoveCooldown = 4.2f;
    float waveMoveCooldown = 3.5f;
    float platformJumpCooldown = 0.6f;
    float platformDropCooldown;
    float lungeDir = 1f;
    float leapTargetX;

    bool grounded;
    float ungroundedTimer;
    OneWayPlatform currentOneWay;
    readonly RaycastHit[] groundHits = new RaycastHit[8];

    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY     = Animator.StringToHash("VelY");
    static Sprite sharedWaveSprite;

    public bool IsPhase2 => phase2Triggered;

    /// <summary>Configures a spawned Soldier enemy as a full multi-phase Boss.</summary>
    public static BossCombatBrain AttachToBoss(
        Enemy bossEnemy,
        string bossName,
        float scaleMultiplier,
        float baseHpMultiplier,
        float difficulty,
        Color bossColor,
        string enrageSpeaker,
        string enrageLine)
    {
        if (bossEnemy == null) return null;

        float d = Mathf.Clamp(difficulty, 0.25f, 4.0f);
        bossEnemy.enemyName = bossName;
        bossEnemy.SetUniformScale(scaleMultiplier);
        bossEnemy.hasHyperArmorDuringAttack = true;
        bossEnemy.knockbackResistance = 0.90f;
        bossEnemy.hitStunTime = 0.08f;
        bossEnemy.element = Element.Shadow;
        bossEnemy.elementValue = 3;
        bossEnemy.corpseGlowIntensity = 2.6f;

        // Ensure Attack1 / Attack2 base damages are real boss values (not Soldier's default 1f!)
        float dmgMult = GameSettings.ComputeDifficultyDamageMult(d);
        bossEnemy.attack1Damage = 14f * dmgMult;
        bossEnemy.attack2Damage = 20f * dmgMult;
        bossEnemy.attack1Knockback = 5.5f;
        bossEnemy.attack2Knockback = 7.5f;

        // Scale Boss HP cleanly once (baseHpMultiplier * difficulty)
        float targetHp = Mathf.Max(80f, 30f * baseHpMultiplier * GameSettings.ComputeDifficultyHealthMult(d));
        bossEnemy.maxHealth = targetHp;
        bossEnemy.health = targetHp;

        // Tune defensive push so the boss breaks endless player spam cleanly
        var push = bossEnemy.GetComponent<EnemyPush>();
        if (push != null)
        {
            push.hitsBeforePush = d >= 1.5f ? 3 : 4;
            push.maxLethalSaves = 0; // Boss dies fairly when HP hits 0
            push.pushDistance = 5.8f;
            push.pushDamage = 0f;
        }

        // Disable the mook flanking AI so BossCombatBrain has full clean control
        var mookAi = bossEnemy.GetComponent<EnemyAI>();
        if (mookAi != null) mookAi.enabled = false;

        var brain = bossEnemy.GetComponent<BossCombatBrain>();
        if (brain == null) brain = bossEnemy.gameObject.AddComponent<BossCombatBrain>();
        brain.difficultyMultiplier = d;
        brain.themeColor = bossColor;
        brain.enrageWhisperSpeaker = enrageSpeaker;
        brain.enrageWhisperMessage = enrageLine;
        brain.meleeDamage = 14f * dmgMult;
        brain.dashDamage = 18f * dmgMult;
        brain.slamDamage = 20f * dmgMult;
        brain.waveDamage = 15f * dmgMult;

        float aggro = GameSettings.ComputeDifficultyAggressionMult(d);
        brain.walkSpeed = 6.2f * Mathf.Lerp(0.90f, 1.22f, Mathf.InverseLerp(0.5f, 3.0f, d));
        brain.dashSpeed = 19.5f * Mathf.Lerp(0.92f, 1.18f, Mathf.InverseLerp(0.5f, 3.0f, d));
        brain.baseAttackCooldown = Mathf.Clamp(0.82f / aggro, 0.42f, 1.35f);

        return brain;
    }

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        anim = GetComponentInChildren<Animator>();
        audioFX = GetComponent<EnemyAudio>();
        CachePlayer();
    }

    void CachePlayer()
    {
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerCombat>();
            if (player != null)
            {
                playerCol = player.GetComponent<Collider>();
                playerWarp = player.GetComponent<TimeWarp>();
            }
        }
    }

    public void OnDefensivePushTriggered()
    {
        // After shoving the player back, immediately follow up with a lunge or wave rather than standing idle!
        if (state == BossState.Chase || state == BossState.Recover)
        {
            attackCooldownTimer = Mathf.Min(attackCooldownTimer, 0.35f);
        }
    }

    void Update()
    {
        if (enemy == null || enemy.IsDead) return;

        float dt = Time.deltaTime;
        if (attackCooldownTimer > 0f) attackCooldownTimer -= dt;
        if (dashMoveCooldown > 0f) dashMoveCooldown -= dt;
        if (slamMoveCooldown > 0f) slamMoveCooldown -= dt;
        if (waveMoveCooldown > 0f) waveMoveCooldown -= dt;
        if (platformJumpCooldown > 0f) platformJumpCooldown -= dt;
        if (platformDropCooldown > 0f) platformDropCooldown -= dt;

        // Check Phase 2 Enrage (< 50% HP)
        if (!phase2Triggered && enemy.maxHealth > 0f && enemy.health <= enemy.maxHealth * 0.5f)
        {
            TriggerPhase2Enrage();
        }

        if (anim != null)
        {
            bool animGrounded = grounded || (ungroundedTimer < 0.08f && rb.linearVelocity.y <= 1.0f);
            anim.SetBool(H_Grounded, animGrounded);
            anim.SetFloat(H_VelY, rb.linearVelocity.y);
        }
    }

    void TriggerPhase2Enrage()
    {
        phase2Triggered = true;
        GameFeel.Shake(0.45f);
        Vector3 center = box != null ? box.bounds.center : transform.position;
        FXKit.Sparkle(center, 3.4f, themeColor, 20f);
        for (int i = 0; i < 18; i++)
        {
            FXKit.SoulMote(center + new Vector3(Random.Range(-1.8f, 1.8f), Random.Range(-0.8f, 2.2f), 0f), themeColor, 1.1f);
        }
        if (audioFX != null) audioFX.PlayAttackSwing(1);

        StoryDialogueUI.Instance?.ShowWhisper(
            enrageWhisperSpeaker,
            enrageWhisperMessage,
            4.2f,
            themeColor);

        // Immediately become more aggressive
        attackCooldownTimer = 0.25f;
        dashMoveCooldown = 0.8f;
        waveMoveCooldown = 1.2f;
    }

    void FixedUpdate()
    {
        if (enemy == null || enemy.IsDead)
        {
            if (enemy != null) enemy.IsLocomotionControlled = false;
            return;
        }

        UpdatePlatformPassThrough();
        UpdateGrounded();

        if (grounded) ungroundedTimer = 0f;
        else ungroundedTimer += Time.fixedDeltaTime;

        if (!grounded && extraGravity > 0f)
        {
            rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
        }

        CachePlayer();
        if (player == null || player.IsDead || GameMenuUI.IsGameplayBlocked)
        {
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        // Respect TimeWarp execution freeze cleanly
        bool playerExecuting = playerWarp != null && playerWarp.IsExecuting;
        if (playerExecuting || (enemy.IsStunned && !enemy.hasHyperArmorDuringAttack))
        {
            enemy.IsLocomotionControlled = false;
            return;
        }

        enemy.IsLocomotionControlled = true;

        Bounds bb = box != null ? box.bounds : new Bounds(transform.position, new Vector3(1.5f, 3f, 1f));
        Bounds pb = playerCol != null ? playerCol.bounds : new Bounds(player.transform.position, new Vector3(1.2f, 3f, 1f));

        float dx = pb.center.x - bb.center.x;
        float absDx = Mathf.Abs(dx);
        float gapX = Mathf.Max(0f, absDx - bb.extents.x - pb.extents.x);
        float dyFeet = pb.min.y - bb.min.y;
        int dirToPlayer = dx >= 0f ? 1 : -1;

        float phaseSpeedMult = phase2Triggered ? 1.24f : 1.0f;
        float phaseCdMult = phase2Triggered ? 0.72f : 1.0f;

        switch (state)
        {
            case BossState.Chase:
                TickChase(bb, pb, dx, gapX, dyFeet, dirToPlayer, phaseSpeedMult, phaseCdMult);
                break;

            case BossState.MeleeTelegraph:
                enemy.SetFacing(dirToPlayer);
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    state = BossState.MeleeSwing;
                    stateTimer = 0.42f;
                    stateHitApplied = false;
                    enemy.Attack(0);
                    // Step forward slightly into the cleave for weighty boss presence
                    rb.linearVelocity = new Vector3(dirToPlayer * 5.2f, rb.linearVelocity.y, 0f);
                }
                break;

            case BossState.MeleeSwing:
                stateTimer -= Time.fixedDeltaTime;
                BrakeHorizontal(walkAccel * 0.55f);
                if (!stateHitApplied && stateTimer <= 0.28f)
                {
                    stateHitApplied = true;
                    TryDealBossBoxDamage(
                        new Vector3(bb.center.x + enemy.Facing * (bb.extents.x + 1.55f), bb.center.y, 0f),
                        new Vector3(3.8f, Mathf.Max(3.6f, bb.size.y * 1.15f), 2.5f),
                        meleeDamage,
                        5.8f);
                    FXKit.Swipe(bb.center + new Vector3(enemy.Facing * (bb.extents.x + 1.1f), 0.1f, -0.2f), enemy.Facing);
                }
                if (stateTimer <= 0f)
                {
                    if (comboFollowUpQueued)
                    {
                        comboFollowUpQueued = false;
                        enemy.SetFacing(dirToPlayer);
                        BeginMeleeTelegraph(dirToPlayer, 0.16f, allowCombo: false);
                    }
                    else
                    {
                        EnterRecover(baseAttackCooldown * phaseCdMult);
                    }
                }
                break;

            case BossState.DashTelegraph:
                enemy.SetFacing(dirToPlayer);
                lungeDir = dirToPlayer;
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    state = BossState.DashLunge;
                    stateTimer = 0.36f;
                    stateHitApplied = false;
                    dashMoveCooldown = (phase2Triggered ? 3.2f : 4.6f) / GameSettings.ComputeDifficultyAggressionMult(difficultyMultiplier);
                    enemy.Attack(1);
                    if (audioFX != null) audioFX.PlayAttackSwing(1);
                    FXKit.JumpPuff(new Vector3(bb.center.x, bb.min.y + 0.2f, 0f));
                }
                break;

            case BossState.DashLunge:
                stateTimer -= Time.fixedDeltaTime;
                rb.linearVelocity = new Vector3(lungeDir * dashSpeed * phaseSpeedMult, Mathf.Min(rb.linearVelocity.y, 0f), 0f);
                if (Random.value < 0.65f)
                {
                    FXKit.SoulMote(bb.center + new Vector3(-lungeDir * 0.8f, Random.Range(-0.8f, 0.8f), 0f), themeColor, 0.7f);
                }
                if (!stateHitApplied)
                {
                    if (TryDealBossBoxDamage(
                        new Vector3(bb.center.x + lungeDir * (bb.extents.x + 0.9f), bb.center.y, 0f),
                        new Vector3(3.4f, Mathf.Max(3.4f, bb.size.y), 2.5f),
                        dashDamage,
                        7.2f))
                    {
                        stateHitApplied = true;
                        FXKit.Swipe(bb.center + new Vector3(lungeDir * 1.4f, 0f, -0.2f), (int)lungeDir);
                    }
                }
                if (stateTimer <= 0f)
                {
                    EnterRecover(baseAttackCooldown * 1.05f * phaseCdMult);
                }
                break;

            case BossState.LeapTelegraph:
                enemy.SetFacing(dirToPlayer);
                leapTargetX = pb.center.x;
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    state = BossState.LeapAirborne;
                    stateTimer = 2.2f;
                    slamMoveCooldown = (phase2Triggered ? 4.8f : 6.8f) / GameSettings.ComputeDifficultyAggressionMult(difficultyMultiplier);
                    LaunchLeapToward(leapTargetX, Mathf.Max(2.6f, dyFeet + 3.2f));
                    enemy.Attack(1);
                    FXKit.JumpPuff(new Vector3(bb.center.x, bb.min.y + 0.2f, 0f));
                }
                break;

            case BossState.LeapAirborne:
                stateTimer -= Time.fixedDeltaTime;
                // Accelerate slam downward past apex for dramatic impact
                if (rb.linearVelocity.y < 1.5f)
                {
                    rb.AddForce(Vector3.down * 28f, ForceMode.Acceleration);
                }
                if ((grounded && stateTimer < 2.02f) || stateTimer <= 0f)
                {
                    ExecuteShockwaveSlam(bb, pb);
                    EnterRecover(baseAttackCooldown * 1.15f * phaseCdMult);
                }
                break;

            case BossState.WaveTelegraph:
                enemy.SetFacing(dirToPlayer);
                lungeDir = dirToPlayer;
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    state = BossState.WaveCast;
                    stateTimer = 0.28f;
                    waveMoveCooldown = (phase2Triggered ? 3.8f : 5.8f) / GameSettings.ComputeDifficultyAggressionMult(difficultyMultiplier);
                    enemy.Attack(0);
                    SpawnEnergyWave(bb, (int)lungeDir, phase2Triggered ? 19.5f : 16.0f);
                }
                break;

            case BossState.WaveCast:
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    EnterRecover(baseAttackCooldown * 0.9f * phaseCdMult);
                }
                break;

            case BossState.Recover:
                enemy.SetFacing(dirToPlayer);
                BrakeHorizontal();
                stateTimer -= Time.fixedDeltaTime;
                if (stateTimer <= 0f)
                {
                    state = BossState.Chase;
                }
                break;
        }
    }

    void TickChase(Bounds bb, Bounds pb, float dx, float gapX, float dyFeet, int dirToPlayer, float phaseSpeedMult, float phaseCdMult)
    {
        enemy.SetFacing(dirToPlayer);

        // 1. Platform pursuit when player climbs high above or drops below the Boss
        if (grounded)
        {
            if (dyFeet > 2.2f && platformJumpCooldown <= 0f && Mathf.Abs(dx) <= 18f)
            {
                platformJumpCooldown = 1.15f;
                if (slamMoveCooldown <= 0f && Mathf.Abs(dx) <= 13f)
                {
                    BeginLeapTelegraph(pb.center.x);
                }
                else
                {
                    LaunchLeapToward(pb.center.x, dyFeet + 1.8f);
                }
                return;
            }

            if (dyFeet < -2.2f && currentOneWay != null && platformDropCooldown <= 0f)
            {
                currentOneWay.DropThrough(box, 0.45f);
                platformDropCooldown = 0.65f;
                grounded = false;
                rb.linearVelocity = new Vector3(rb.linearVelocity.x, -3.5f, 0f);
                return;
            }
        }

        // 2. Attack selection when grounded & cooldown ready
        if (grounded && attackCooldownTimer <= 0f)
        {
            // Close range: Heavy Melee Cleave!
            if (gapX <= meleeReach && Mathf.Abs(dyFeet) <= 3.2f)
            {
                bool chainCombo = phase2Triggered && Random.value < 0.55f;
                BeginMeleeTelegraph(dirToPlayer, phase2Triggered ? 0.21f : 0.27f, chainCombo);
                return;
            }

            // Mid range: Shadow Dash-Slash OR Leaping Shockwave Slam!
            if (Mathf.Abs(dyFeet) <= 3.4f && gapX >= 2.8f && gapX <= 13.5f && dashMoveCooldown <= 0f)
            {
                BeginDashTelegraph(bb, dirToPlayer);
                return;
            }

            if (gapX <= 11.5f && slamMoveCooldown <= 0f)
            {
                BeginLeapTelegraph(pb.center.x);
                return;
            }

            // Far range (or Phase 2 mid-far pressure): Energy Wave Slash!
            if (gapX >= 6.5f && Mathf.Abs(dyFeet) <= 4.0f && waveMoveCooldown <= 0f)
            {
                BeginWaveTelegraph(bb, dirToPlayer);
                return;
            }
        }

        // 3. Relentless pursuit walk toward the player
        float desiredVx = gapX > 0.65f ? dirToPlayer * walkSpeed * phaseSpeedMult : 0f;
        MoveHorizontalToward(desiredVx);
    }

    void BeginMeleeTelegraph(int dir, float windup, bool allowCombo)
    {
        state = BossState.MeleeTelegraph;
        stateTimer = windup;
        comboFollowUpQueued = allowCombo;
        enemy.SetFacing(dir);
        Bounds bb = box != null ? box.bounds : new Bounds(transform.position, Vector3.one);
        FXKit.Sparkle(new Vector3(bb.center.x + dir * 0.5f, bb.max.y - 0.3f, -0.2f), 1.6f, new Color(1f, 0.88f, 0.42f), 16f);
    }

    void BeginDashTelegraph(Bounds bb, int dir)
    {
        state = BossState.DashTelegraph;
        stateTimer = phase2Triggered ? 0.26f : 0.34f;
        lungeDir = dir;
        enemy.SetFacing(dir);
        FXKit.Sparkle(new Vector3(bb.center.x, bb.max.y - 0.2f, -0.2f), 2.1f, themeColor, 18f);
    }

    void BeginLeapTelegraph(float targetX)
    {
        state = BossState.LeapTelegraph;
        stateTimer = phase2Triggered ? 0.22f : 0.28f;
        leapTargetX = targetX;
        Bounds bb = box != null ? box.bounds : new Bounds(transform.position, Vector3.one);
        FXKit.Sparkle(new Vector3(bb.center.x, bb.min.y + 0.4f, -0.2f), 2.2f, themeColor, 16f);
    }

    void BeginWaveTelegraph(Bounds bb, int dir)
    {
        state = BossState.WaveTelegraph;
        stateTimer = phase2Triggered ? 0.28f : 0.36f;
        lungeDir = dir;
        enemy.SetFacing(dir);
        FXKit.Sparkle(new Vector3(bb.center.x + dir * 1.1f, bb.center.y + 0.3f, -0.2f), 2.2f, themeColor, 18f);
    }

    void EnterRecover(float duration)
    {
        state = BossState.Recover;
        stateTimer = Mathf.Clamp(duration * 0.45f, 0.14f, 0.55f);
        attackCooldownTimer = Mathf.Clamp(duration, 0.28f, 1.4f);
    }

    void LaunchLeapToward(float destX, float targetHeight)
    {
        grounded = false;
        ungroundedTimer = 0.12f;
        float gravity = Mathf.Abs(Physics.gravity.y) + Mathf.Max(0f, extraGravity);
        float h = Mathf.Clamp(targetHeight, 2.2f, 13.5f);
        float reqVy = Mathf.Sqrt(2f * gravity * h);
        float flightTime = Mathf.Max(0.45f, (2f * reqVy) / Mathf.Max(gravity, 1f));
        float reqVx = Mathf.Clamp((destX - transform.position.x) / (flightTime * 0.75f), -dashSpeed * 0.9f, dashSpeed * 0.9f);
        rb.linearVelocity = new Vector3(reqVx, reqVy, 0f);
        UpdatePlatformPassThrough();
    }

    void ExecuteShockwaveSlam(Bounds bb, Bounds pb)
    {
        GameFeel.Shake(0.38f);
        Vector3 impactPoint = new Vector3(bb.center.x, bb.min.y + 0.25f, -0.2f);
        FXKit.Sparkle(impactPoint, 3.6f, themeColor, 18f);
        FXKit.JumpPuff(impactPoint);
        for (int i = 0; i < 12; i++)
        {
            FXKit.SoulMote(impactPoint + new Vector3(Random.Range(-slamRadius * 0.7f, slamRadius * 0.7f), Random.Range(0f, 1.2f), 0f), themeColor, 0.95f);
        }
        if (audioFX != null) audioFX.PlayAttackSwing(1);

        // Ground shockwave hits within slamRadius if player did not jump above the shockwave height!
        float distX = Mathf.Abs(pb.center.x - bb.center.x);
        float playerHeightAboveGround = pb.min.y - bb.min.y;
        if (distX <= slamRadius && playerHeightAboveGround <= 2.35f && playerHeightAboveGround >= -2.5f)
        {
            DealDamageToPlayer(slamDamage, 8.2f, bb.center);
        }
    }

    bool TryDealBossBoxDamage(Vector3 center, Vector3 size, float dmg, float knockback)
    {
        if (player == null || player.IsDead || playerCol == null) return false;
        Bounds attackBounds = new Bounds(center, size);
        Bounds pb = playerCol.bounds;
        // Zero Z comparison so slight Z depth differences never prevent a hit
        attackBounds.center = new Vector3(attackBounds.center.x, attackBounds.center.y, pb.center.z);
        if (!attackBounds.Intersects(pb)) return false;

        DealDamageToPlayer(dmg, knockback, box != null ? box.bounds.center : transform.position);
        return true;
    }

    void DealDamageToPlayer(float dmg, float knockback, Vector3 sourcePoint)
    {
        if (player == null || player.IsDead) return;
        var info = new DamageInfo
        {
            amount = dmg,
            sourcePoint = sourcePoint,
            knockback = knockback,
            isCritical = false,
            attacker = gameObject
        };
        player.TakeDamage(info);
    }

    void SpawnEnergyWave(Bounds bb, int dir, float speed)
    {
        if (audioFX != null) audioFX.PlayAttackSwing(0);
        var go = new GameObject("BossEnergyWave");
        go.transform.position = new Vector3(bb.center.x + dir * (bb.extents.x + 1.0f), bb.min.y + 1.45f, -0.15f);
        go.transform.localScale = new Vector3(dir * 1.4f, 2.3f, 1f);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetWaveSprite();
        sr.color = themeColor;
        sr.sortingOrder = 15;

        var proj = go.AddComponent<BossWaveProjectile>();
        proj.Init(gameObject, player, playerCol, dir, speed, waveDamage, themeColor);
    }

    static Sprite GetWaveSprite()
    {
        if (sharedWaveSprite != null) return sharedWaveSprite;
        const int w = 24, h = 48;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float ny = (y / (float)(h - 1)) * 2f - 1f;       // -1..+1
            float nx = x / (float)(w - 1);                   // 0..1 (leading edge at right)
            float curve = 1f - ny * ny;                      // parabolic crescent spine
            float lead = 0.25f + 0.72f * curve;
            float tail = lead - 0.42f * curve;
            float a = (nx >= tail && nx <= lead) ? Mathf.Clamp01((nx - tail) / Mathf.Max(0.05f, lead - tail)) : 0f;
            float bright = Mathf.Lerp(0.65f, 1.35f, a);
            tex.SetPixel(x, y, new Color(bright, bright, bright, a * Mathf.Sqrt(Mathf.Max(0f, curve))));
        }
        tex.Apply();
        sharedWaveSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 24f);
        sharedWaveSprite.hideFlags = HideFlags.DontSave;
        return sharedWaveSprite;
    }

    void MoveHorizontalToward(float targetVelX)
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, targetVelX, walkAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void BrakeHorizontal(float decel = -1f)
    {
        float rate = decel > 0f ? decel : walkAccel;
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, rate * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void UpdatePlatformPassThrough()
    {
        if (box == null) return;
        float vy = rb.linearVelocity.y;
        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p != null) p.UpdatePassThrough(box, vy, true);
        }
    }

    void UpdateGrounded()
    {
        if (box == null) { grounded = false; currentOneWay = null; return; }
        Bounds b = box.bounds;
        Vector3 halfExtents = new Vector3(Mathf.Max(0.08f, b.extents.x * 0.85f), 0.06f, Mathf.Max(0.05f, b.extents.z * 0.5f));
        Vector3 origin = new Vector3(b.center.x, b.min.y + 0.16f, b.center.z);
        float dist = 0.32f;

        int hitCount = Physics.BoxCastNonAlloc(origin, halfExtents, Vector3.down, groundHits, Quaternion.identity, dist, groundMask, QueryTriggerInteraction.Ignore);
        bool found = false;
        Collider bestCol = null;
        float bestDist = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            var h = groundHits[i];
            if (h.collider == null || h.collider == box) continue;
            if (Physics.GetIgnoreCollision(box, h.collider)) continue;
            if (h.normal.y < 0.5f) continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                bestCol = h.collider;
                found = true;
            }
        }

        if (found && rb.linearVelocity.y <= 0.6f)
        {
            grounded = true;
            currentOneWay = bestCol != null ? bestCol.GetComponent<OneWayPlatform>() : null;
        }
        else
        {
            grounded = false;
            currentOneWay = null;
        }
    }
}

/// <summary>Crescent energy slash projectile fired by Bosses at range or during Phase 2.</summary>
public class BossWaveProjectile : MonoBehaviour
{
    GameObject owner;
    PlayerCombat target;
    Collider targetCol;
    int dir;
    float speed;
    float damage;
    Color trailColor;
    float life = 2.4f;
    float moteTimer;
    bool hit;

    public void Init(GameObject bossOwner, PlayerCombat player, Collider playerCollider, int direction, float moveSpeed, float dmg, Color col)
    {
        owner = bossOwner;
        target = player;
        targetCol = playerCollider;
        dir = direction >= 0 ? 1 : -1;
        speed = moveSpeed;
        damage = dmg;
        trailColor = col;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        life -= dt;
        if (life <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position += Vector3.right * (dir * speed * dt);

        moteTimer -= dt;
        if (moteTimer <= 0f)
        {
            moteTimer = 0.05f;
            FXKit.SoulMote(transform.position + new Vector3(0f, Random.Range(-0.7f, 0.7f), 0f), trailColor, 0.7f);
        }

        if (!hit && target != null && !target.IsDead && targetCol != null)
        {
            Bounds pb = targetCol.bounds;
            Bounds wb = new Bounds(new Vector3(transform.position.x, transform.position.y, pb.center.z), new Vector3(1.25f, 2.2f, 2.0f));
            if (wb.Intersects(pb))
            {
                hit = true;
                var info = new DamageInfo
                {
                    amount = damage,
                    sourcePoint = transform.position - Vector3.right * dir,
                    knockback = 5.5f,
                    isCritical = false,
                    attacker = owner
                };
                target.TakeDamage(info);
                FXKit.Sparkle(transform.position, 2.0f, trailColor, 18f);
                Destroy(gameObject);
            }
        }
    }
}
