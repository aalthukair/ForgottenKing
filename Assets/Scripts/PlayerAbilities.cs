using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Executes stolen signature enemy abilities once the player absorbs a fallen enemy's power:
/// - Soldier (Martial Hero): Dash Slash — high-speed shadow dash-cleave through enemies.
/// - Slime: Leap Slam — aggressive aerial pounce into a heavy venom shockwave slam.
/// - Rat: Burrow Ambush — invulnerable underground tunneling with an explosive emerge uppercut.
/// - Bat: Flight Swoop — temporary free 2D flight through platforms with a dive-swoop finisher.
///
/// Self-bootstraps onto the Player in every scene with zero scene wiring, and builds a compact
/// bottom-left HUD badge showing the equipped power, charges (0..4), active timer, and keybinds.
/// </summary>
[DefaultExecutionOrder(20)]
public class PlayerAbilities : MonoBehaviour
{
    enum AbilityState
    {
        None,
        DashSlash,
        SlimeRise,
        SlimeDive,
        RatSink,
        RatTunnel,
        BatFly,
        BatSwoop
    }

    [Header("Soldier — Dash Slash")]
    public float dashSlashSpeed = 24f;
    public float dashSlashDuration = 0.24f;
    public float dashSlashDamage = 34f;
    public float dashSlashKnockback = 9f;

    [Header("Slime — Leap Slam")]
    public float slimeLeapUpSpeed = 16.5f;
    public float slimeLeapForwardSpeed = 11.5f;
    public float slimeRiseDuration = 0.22f;
    public float slimeDiveSpeed = 28f;
    public float slimeMaxDiveTime = 1.35f;
    public float slimeSlamDamage = 38f;
    public float slimeSlamKnockback = 12f;
    public float slimeSlamRadiusX = 4.8f;

    [Header("Rat — Burrow Ambush")]
    public float ratSinkDuration = 0.14f;
    public float ratMaxTunnelDuration = 2.2f;
    public float ratTunnelSpeed = 15.5f;
    public float ratEmergeJumpSpeed = 15.5f;
    public float ratAmbushDamage = 36f;
    public float ratAmbushKnockback = 10f;

    [Header("Bat — Flight Swoop")]
    public float batFlightDuration = 2.8f;
    public float batFlySpeedX = 13.5f;
    public float batFlySpeedY = 11.5f;
    public float batSwoopSpeed = 24f;
    public float batSwoopDuration = 0.42f;
    public float batSwoopDamage = 35f;
    public float batSwoopKnockback = 9.5f;

    [Header("General")]
    [Tooltip("Layers counted as solid world geometry (Ground=6, Wall=7 -> 192).")]
    public LayerMask solidMask = 192;

    PlayerController controller;
    PlayerCombat combat;
    TimeWarp warp;
    ElementAbsorber absorber;
    PlayerAudio playerAudio;
    Rigidbody rb;
    BoxCollider box;
    SpriteRenderer sr;
    AudioSource sfxSource;

    AudioClip clipDashSlash;
    AudioClip clipSlimeLaunch;
    AudioClip clipGroundSlam;
    AudioClip clipBatSwoop;
    AudioClip clipEquip;
    AudioClip clipDenied;

    AbilityState state = AbilityState.None;
    EnemyAbilityType activeAbility = EnemyAbilityType.None;
    AudioClip clipAbilityOn;
    AbilityFX abilityFX;
    float stateTimer;
    float stateDuration;
    float graceInvulnTimer;
    float trailTimer;
    int moveDir = 1;
    Vector3 moveStartPos;
    Vector3 baseScale = Vector3.one;
    bool scaleCaptured;

    // Slime dive
    float slimeLeapVx;

    // Rat burrow
    Collider burrowPlatform;
    float burrowSurfaceY;
    float burrowFeetOffset;
    GameObject burrowBeaconGO;
    SpriteRenderer burrowBeaconSR;

    // Bat flight & swoop
    Collider arenaFloorCollider;
    readonly HashSet<Collider> ignoredFlightPlatforms = new HashSet<Collider>();
    readonly List<Collider> restoredPlatformBuffer = new List<Collider>();
    Vector2 swoopDir;
    bool swoopHitConnected;
    float swoopPostHitTimer;

    // Deterministic hit deduplication
    readonly HashSet<Enemy> hitTargets = new HashSet<Enemy>();
    readonly Collider[] overlapBuffer = new Collider[24];
    readonly RaycastHit[] castBuffer = new RaycastHit[8];

    // Runtime HUD badge
    Canvas hudCanvas;
    RectTransform cardRoot;
    Image cardBorder;
    Image iconImage;
    Text titleText;
    Text subText;
    Text promptText;
    readonly Image[] pipImages = new Image[4];
    Image activeBarFill;
    GameObject activeBarRoot;
    RectTransform toastRoot;
    Image toastBg;
    Text toastText;
    float toastTimer;
    float popAnimTimer;
    EnemyAbilityType lastDisplayedAbility = (EnemyAbilityType)(-1);
    int lastDisplayedCharges = -1;
    bool lastControllerMode;

    static bool bootstrapHooked;
    static Sprite whiteSprite;
    static Sprite beaconSprite;
    static Font cachedFont;

    public bool IsAbilityActive => state != AbilityState.None;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        bootstrapHooked = false;
        whiteSprite = null;
        beaconSprite = null;
        cachedFont = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (!bootstrapHooked)
        {
            SceneManager.sceneLoaded += (_, __) => AttachToScenePlayer();
            bootstrapHooked = true;
        }
        AttachToScenePlayer();
    }

    static void AttachToScenePlayer()
    {
        var pc = Object.FindAnyObjectByType<PlayerController>();
        if (pc != null && pc.GetComponent<PlayerAbilities>() == null)
        {
            pc.gameObject.AddComponent<PlayerAbilities>();
        }
    }

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        combat = GetComponent<PlayerCombat>();
        warp = GetComponent<TimeWarp>();
        absorber = GetComponent<ElementAbsorber>();
        playerAudio = GetComponent<PlayerAudio>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        sr = GetComponentInChildren<SpriteRenderer>();

        if (controller != null && controller.groundMask.value != 0)
        {
            solidMask = controller.groundMask;
        }

        CaptureBaseScale();
        BuildAudio();
        BuildBurrowBeacon();
        BuildAbilityHud();
    }

    void OnEnable()
    {
        if (absorber == null) absorber = GetComponent<ElementAbsorber>();
        if (absorber != null)
        {
            absorber.onAbilityChargeGained += HandleChargeGained;
            absorber.onAbilityChargeSpent += HandleChargeSpent;
            absorber.onSelectedAbilityChanged += HandleSelectedChanged;
        }
        GameSettings.OnSettingsChanged += RefreshHudTexts;
        RefreshHud(true);
    }

    void OnDisable()
    {
        ForceAbortAbility();
        if (absorber != null)
        {
            absorber.onAbilityChargeGained -= HandleChargeGained;
            absorber.onAbilityChargeSpent -= HandleChargeSpent;
            absorber.onSelectedAbilityChanged -= HandleSelectedChanged;
        }
        GameSettings.OnSettingsChanged -= RefreshHudTexts;
    }

    void OnDestroy()
    {
        ForceAbortAbility();
        if (hudCanvas != null) Destroy(hudCanvas.gameObject);
        if (burrowBeaconGO != null) Destroy(burrowBeaconGO);
    }

    void CaptureBaseScale()
    {
        Vector3 s = transform.localScale;
        baseScale = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        scaleCaptured = baseScale.x > 0.001f && baseScale.y > 0.001f;
    }

    void BuildAudio()
    {
        var go = new GameObject("PlayerAbilities_SFX");
        go.transform.SetParent(transform, false);
        sfxSource = go.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = 0f;
        sfxSource.ignoreListenerPause = true;

        clipDashSlash = Resources.Load<AudioClip>("Audio/Abilities/DashSlash");
        clipSlimeLaunch = Resources.Load<AudioClip>("Audio/Abilities/SlimeLaunch");
        clipGroundSlam = Resources.Load<AudioClip>("Audio/Abilities/GroundSlam");
        clipBatSwoop = Resources.Load<AudioClip>("Audio/Abilities/BatSwoop");
        clipEquip = Resources.Load<AudioClip>("Audio/Abilities/Equip");
        clipDenied = Resources.Load<AudioClip>("Audio/Abilities/Denied");
        clipAbilityOn = Resources.Load<AudioClip>("Audio/Abilities/AbilityOn");

        abilityFX = GetComponent<AbilityFX>();
        if (abilityFX == null) abilityFX = gameObject.AddComponent<AbilityFX>();
    }

    void PlaySfx(AudioClip clip, float vol = 0.85f, float pitch = 1f)
    {
        if (sfxSource == null || clip == null) return;
        sfxSource.pitch = Mathf.Clamp(pitch + Random.Range(-0.04f, 0.04f), 0.6f, 1.6f);
        sfxSource.PlayOneShot(clip, vol * GameSettings.SfxVolume);
    }

    void BuildBurrowBeacon()
    {
        burrowBeaconGO = new GameObject("BurrowSurfaceBeacon");
        burrowBeaconSR = burrowBeaconGO.AddComponent<SpriteRenderer>();
        burrowBeaconSR.sprite = GetBeaconSprite();
        burrowBeaconSR.color = EnemyAbilityCatalog.ColorOf(EnemyAbilityType.RatBurrowAmbush);
        burrowBeaconSR.sortingOrder = 30;
        burrowBeaconGO.transform.localScale = new Vector3(2.2f, 0.7f, 1f);
        burrowBeaconGO.SetActive(false);
    }

    // ==================== UPDATE / INPUT ====================

    void Update()
    {
        UpdateHudVisuals(Time.unscaledDeltaTime);

        if (combat != null && combat.IsDead)
        {
            if (state != AbilityState.None) ForceAbortAbility();
            return;
        }

        if (graceInvulnTimer > 0f)
        {
            graceInvulnTimer -= Time.deltaTime;
            if (graceInvulnTimer <= 0f && state == AbilityState.None && combat != null)
            {
                combat.IsAbilityInvulnerable = false;
            }
        }

        if (GameMenuUI.IsGameplayBlocked) return;
        if (ElementWheel.AnyWheelOpen) return;

        bool abilityPressed = GameSettings.WasPressedThisFrame(GameAction.UseAbility);
        bool attackPressed = (GameSettings.WasKeyboardActionPressedThisFrame(GameAction.Attack) && !GameMenuUI.IsPointerOverUI())
                             || GameSettings.WasGamepadActionPressedThisFrame(GameAction.Attack);
        bool jumpPressed = GameSettings.WasPressedThisFrame(GameAction.Jump);

        if (state == AbilityState.RatTunnel)
        {
            if (abilityPressed || attackPressed || jumpPressed)
            {
                ExecuteRatEmergeAmbush();
            }
            return;
        }

        if (state == AbilityState.BatFly)
        {
            if (abilityPressed || attackPressed)
            {
                BeginBatSwoop();
            }
            return;
        }

        if (state != AbilityState.None) return;

        if (warp != null && (warp.IsSlowing || warp.IsExecuting)) return;
        if (controller != null && controller.IsStunned) return;

        if (abilityPressed)
        {
            TryActivateSelectedAbility();
        }
    }

    void FixedUpdate()
    {
        // Always finish restoring any previously ignored flight platforms once clear.
        if (state != AbilityState.BatFly && state != AbilityState.BatSwoop && ignoredFlightPlatforms.Count > 0)
        {
            RestoreFlightPlatformCollisions(false);
        }

        if (state == AbilityState.None) return;
        if (combat != null && combat.IsDead)
        {
            ForceAbortAbility();
            return;
        }

        float dt = Time.fixedDeltaTime;
        switch (state)
        {
            case AbilityState.DashSlash: TickDashSlash(dt); break;
            case AbilityState.SlimeRise: TickSlimeRise(dt); break;
            case AbilityState.SlimeDive: TickSlimeDive(dt); break;
            case AbilityState.RatSink:   TickRatSink(dt);   break;
            case AbilityState.RatTunnel: TickRatTunnel(dt); break;
            case AbilityState.BatFly:    TickBatFly(dt);    break;
            case AbilityState.BatSwoop:  TickBatSwoop(dt);  break;
        }
    }

    // ==================== ACTIVATION ====================

    void TryActivateSelectedAbility()
    {
        if (absorber == null) absorber = GetComponent<ElementAbsorber>();
        if (absorber == null) return;

        EnemyAbilityType ability = absorber.SelectedAbility;
        if (ability == EnemyAbilityType.None || !absorber.HasCharges(ability))
        {
            PlaySfx(clipDenied, 0.7f);
            ShowToast("NO POWER — HOLD " + GameSettings.GetPromptLabel(GameAction.Absorb) + " ON A FALLEN ENEMY", new Color(0.95f, 0.45f, 0.35f));
            return;
        }

        activeAbility = ability;

        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash:
                if (absorber.TrySpendAbilityCharge(ability)) StartDashSlash();
                break;

            case EnemyAbilityType.SlimeLeapSlam:
                if (absorber.TrySpendAbilityCharge(ability)) StartSlimeLeapSlam();
                break;

            case EnemyAbilityType.RatBurrowAmbush:
                TryStartRatBurrow(ability);
                break;

            case EnemyAbilityType.BatFlightSwoop:
                if (absorber.TrySpendAbilityCharge(ability)) StartBatFlight();
                break;
        }
    }

    void BeginAbilityControl(bool invulnerable, bool suppressAttack)
    {
        // Every power comes through here, so the activation beat lives here rather than
        // being repeated in each Start* method.
        PlaySfx(clipAbilityOn, 0.95f);
        if (abilityFX != null && activeAbility != EnemyAbilityType.None)
            abilityFX.PlayActivation(EnemyAbilityCatalog.GetIcon(activeAbility),
                                     EnemyAbilityCatalog.ColorOf(activeAbility));
        GameFeel.Shake(0.10f);

        if (!scaleCaptured) CaptureBaseScale();
        hitTargets.Clear();
        trailTimer = 0f;

        if (combat != null)
        {
            combat.CancelCurrentSwing();
            combat.IsAbilityInvulnerable = invulnerable;
            combat.IsAbilitySuppressingAttack = suppressAttack;
        }
        if (controller != null)
        {
            controller.CancelDashAndSlide();
            controller.IsAbilityControlled = true;
        }
    }

    void EndAbilityControl(float postGraceInvuln = 0.12f)
    {
        if (abilityFX != null) abilityFX.SetAura(false, Color.white);
        activeAbility = EnemyAbilityType.None;
        state = AbilityState.None;
        stateTimer = 0f;
        stateDuration = 0f;

        if (burrowBeaconGO != null) burrowBeaconGO.SetActive(false);

        if (combat != null)
        {
            combat.IsAbilitySuppressingAttack = false;
            if (postGraceInvuln > 0f)
            {
                combat.IsAbilityInvulnerable = true;
                graceInvulnTimer = Mathf.Max(graceInvulnTimer, postGraceInvuln);
            }
            else
            {
                combat.IsAbilityInvulnerable = false;
            }
        }

        if (controller != null)
        {
            controller.IsAbilityControlled = false;
            controller.SyncVelocityFromRigidbody();
        }

        RefreshHud(true);
    }

    void ForceAbortAbility()
    {
        if (sr != null && !sr.enabled) sr.enabled = true;
        if (box != null && !box.enabled) box.enabled = true;
        if (rb != null && rb.isKinematic) rb.isKinematic = false;
        if (scaleCaptured)
        {
            float sign = (controller != null && controller.Facing < 0) ? -1f : 1f;
            transform.localScale = new Vector3(sign * baseScale.x, baseScale.y, baseScale.z);
        }
        if (burrowBeaconGO != null) burrowBeaconGO.SetActive(false);
        RestoreFlightPlatformCollisions(true);

        graceInvulnTimer = 0f;
        EndAbilityControl(0f);
    }

    // ==================== 1. SOLDIER — DASH SLASH ====================

    void StartDashSlash()
    {
        BeginAbilityControl(invulnerable: true, suppressAttack: true);

        float mx = ReadMoveX();
        moveDir = Mathf.Abs(mx) > 0.1f ? (mx > 0f ? 1 : -1) : (controller != null ? controller.Facing : 1);
        if (controller != null)
        {
            controller.SetFacing(moveDir);
            controller.TriggerAttack();
        }

        moveStartPos = transform.position;
        state = AbilityState.DashSlash;
        stateDuration = Mathf.Max(0.10f, dashSlashDuration);
        stateTimer = stateDuration;

        Vector3 feet = GetFeetPosition();
        FXKit.JumpPuff(feet);
        FXKit.Sparkle(GetCenterPosition() + Vector3.right * moveDir * 0.9f, 1.4f, EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SoldierDashSlash), 18f);
        PlaySfx(clipDashSlash, 0.92f, 1.05f);
        if (playerAudio != null) playerAudio.PlayWarpExecutionZip();

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(moveDir * dashSlashSpeed, 0f, 0f);
        }
    }

    void TickDashSlash(float dt)
    {
        stateTimer -= dt;

        if (IsSolidWallAhead(moveDir))
        {
            FinishDashSlash(true);
            return;
        }

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(moveDir * dashSlashSpeed, 0f, 0f);
        }

        if (controller != null)
        {
            controller.SetAbilityAnimatorState(dashSlashSpeed, 0f, false, true, false);
        }

        // Sweep damage hitbox along the dash
        Vector3 sweepCenter = GetCenterPosition() + Vector3.right * moveDir * 0.85f;
        int hits = HitEnemiesInBox(
            sweepCenter,
            new Vector3(1.55f, 1.35f, 2.0f),
            dashSlashDamage,
            dashSlashKnockback,
            transform.position - Vector3.right * moveDir * 1.2f,
            critical: true,
            upwardPop: 2.5f);

        if (hits > 0 && hitTargets.Count == hits)
        {
            GameFeel.Shake(0.22f);
            GameFeel.Hitstop(0.055f);
            if (playerAudio != null) playerAudio.PlayWarpExecutionStrike();
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.035f;
            FXKit.SoulMote(GetCenterPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SoldierDashSlash), 1f);
        }

        if (stateTimer <= 0f)
        {
            FinishDashSlash(false);
        }
    }

    void FinishDashSlash(bool hitWall)
    {
        FXKit.BlinkTrail(moveStartPos, transform.position, sr != null ? sr.sprite : null, transform.lossyScale, sr != null && sr.flipX);
        if (rb != null)
        {
            float exitVx = hitWall ? 0f : moveDir * (controller != null ? controller.maxRunSpeed * 0.65f : 5.5f);
            rb.linearVelocity = new Vector3(exitVx, 0f, 0f);
        }
        EndAbilityControl(0.12f);
    }

    // ==================== 2. SLIME — LEAP SLAM ====================

    void StartSlimeLeapSlam()
    {
        BeginAbilityControl(invulnerable: true, suppressAttack: true);

        float mx = ReadMoveX();
        moveDir = Mathf.Abs(mx) > 0.1f ? (mx > 0f ? 1 : -1) : (controller != null ? controller.Facing : 1);
        if (controller != null) controller.SetFacing(moveDir);

        // Softly aim horizontal pounce toward a nearby enemy ahead, mirroring Slime's jump-pounce.
        slimeLeapVx = moveDir * slimeLeapForwardSpeed;
        Enemy ahead = FindBestEnemyTarget(11f, preferBelow: false, dirBias: moveDir);
        if (ahead != null)
        {
            float dx = ahead.transform.position.x - transform.position.x;
            slimeLeapVx = Mathf.Clamp(dx * 2.1f, -14f, 14f);
            if (Mathf.Abs(dx) > 0.25f)
            {
                moveDir = dx > 0f ? 1 : -1;
                if (controller != null) controller.SetFacing(moveDir);
            }
        }

        bool alreadyHighInAir = !CheckSolidGroundBelow(2.2f, out _, out _);
        if (alreadyHighInAir && rb != null && rb.linearVelocity.y <= 1.0f)
        {
            BeginSlimeDive();
            return;
        }

        state = AbilityState.SlimeRise;
        stateDuration = Mathf.Max(0.10f, slimeRiseDuration);
        stateTimer = stateDuration;

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(slimeLeapVx, slimeLeapUpSpeed, 0f);
        }

        if (controller != null) controller.TriggerJumpAnim();
        FXKit.JumpPuff(GetFeetPosition());
        SpawnColoredBurst(GetFeetPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SlimeLeapSlam), 6);
        PlaySfx(clipSlimeLaunch, 0.88f, 1.05f);
    }

    void TickSlimeRise(float dt)
    {
        stateTimer -= dt;
        UpdateOneWayPassThroughForAbility(false);

        if (rb != null)
        {
            Vector3 v = rb.linearVelocity;
            float g = controller != null ? controller.gravity : 38f;
            v.y -= g * dt;
            if (IsSolidWallAhead(v.x >= 0f ? 1 : -1)) v.x = 0f;
            rb.linearVelocity = v;
            if (controller != null) controller.SetAbilityAnimatorState(Mathf.Abs(v.x), v.y, false);
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.045f;
            FXKit.SoulMote(GetFeetPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SlimeLeapSlam), 0.9f);
        }

        if (stateTimer <= 0f || (rb != null && rb.linearVelocity.y <= 0.5f))
        {
            BeginSlimeDive();
        }
    }

    void BeginSlimeDive()
    {
        state = AbilityState.SlimeDive;
        stateDuration = Mathf.Max(0.4f, slimeMaxDiveTime);
        stateTimer = stateDuration;

        if (rb != null)
        {
            float vx = Mathf.Clamp(rb.linearVelocity.x * 0.5f, -7f, 7f);
            rb.linearVelocity = new Vector3(vx, -slimeDiveSpeed, 0f);
        }

        FXKit.Sparkle(GetCenterPosition(), 1.35f, EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SlimeLeapSlam), 18f);
        PlaySfx(clipDashSlash, 0.78f, 0.82f);
    }

    void TickSlimeDive(float dt)
    {
        stateTimer -= dt;
        bool dropThroughPlatforms = GameSettings.IsPressed(GameAction.Crouch);
        UpdateOneWayPassThroughForAbility(dropThroughPlatforms);

        if (rb != null)
        {
            float mx = ReadMoveX();
            float vx = Mathf.MoveTowards(rb.linearVelocity.x, mx * 6.5f, 24f * dt);
            if (Mathf.Abs(vx) > 0.1f && IsSolidWallAhead(vx > 0f ? 1 : -1)) vx = 0f;
            rb.linearVelocity = new Vector3(vx, -slimeDiveSpeed, 0f);
            if (controller != null) controller.SetAbilityAnimatorState(Mathf.Abs(vx), -slimeDiveSpeed, false);
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.035f;
            FXKit.SoulMote(GetCenterPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SlimeLeapSlam), 1f);
        }

        float elapsed = stateDuration - stateTimer;
        if (elapsed >= 0.03f && CheckSolidGroundBelow(0.18f, out _, out _))
        {
            ExecuteSlimeImpact();
            return;
        }

        if (stateTimer <= 0f)
        {
            EndAbilityControl(0.10f);
        }
    }

    void ExecuteSlimeImpact()
    {
        Vector3 feet = GetFeetPosition();
        Color venom = EnemyAbilityCatalog.ColorOf(EnemyAbilityType.SlimeLeapSlam);

        FXKit.LandPuff(feet, 32f);
        FXKit.LandPuff(feet + Vector3.right * 1.4f, 22f);
        FXKit.LandPuff(feet + Vector3.left * 1.4f, 22f);
        SpawnColoredBurst(feet + Vector3.up * 0.4f, venom, 14);
        FXKit.HitImpact(feet + Vector3.up * 0.35f, 1, venom, true);
        FXKit.HitImpact(feet + Vector3.up * 0.35f, -1, venom, true);

        GameFeel.Shake(0.35f);
        PlaySfx(clipGroundSlam, 0.98f, 0.95f);

        int hits = HitEnemiesInBox(
            feet + Vector3.up * 1.15f,
            new Vector3(slimeSlamRadiusX, 1.85f, 2.0f),
            slimeSlamDamage,
            slimeSlamKnockback,
            feet,
            critical: true,
            upwardPop: 6.5f);

        if (hits > 0)
        {
            GameFeel.Hitstop(0.065f);
            if (playerAudio != null) playerAudio.PlayAttackHit(true);
        }

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(rb.linearVelocity.x * 0.2f, 0f, 0f);
        }

        EndAbilityControl(0.18f);
    }

    // ==================== 3. RAT — BURROW AMBUSH ====================

    void TryStartRatBurrow(EnemyAbilityType ability)
    {
        Collider groundCol = controller != null ? controller.CurrentGroundCollider : null;
        float surfaceY = 0f;
        if (groundCol != null && groundCol.enabled)
        {
            surfaceY = groundCol.bounds.max.y;
        }
        else if (!CheckSolidGroundBelow(2.5f, out groundCol, out surfaceY))
        {
            PlaySfx(clipDenied, 0.72f);
            ShowToast("STAND ON GROUND TO BURROW", EnemyAbilityCatalog.ColorOf(EnemyAbilityType.RatBurrowAmbush));
            return;
        }

        if (!absorber.TrySpendAbilityCharge(ability)) return;

        BeginAbilityControl(invulnerable: true, suppressAttack: true);

        burrowPlatform = groundCol;
        burrowSurfaceY = surfaceY;
        burrowFeetOffset = box != null ? Mathf.Max(0.2f, transform.position.y - box.bounds.min.y) : 1.0f;

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        state = AbilityState.RatSink;
        stateDuration = Mathf.Max(0.08f, ratSinkDuration);
        stateTimer = stateDuration;

        Vector3 feet = new Vector3(transform.position.x, burrowSurfaceY + 0.05f, transform.position.z);
        FXKit.JumpPuff(feet);
        FXKit.SlideDust(feet, controller != null ? controller.Facing : 1);
        PlaySfx(clipGroundSlam, 0.78f, 1.28f);
    }

    void TickRatSink(float dt)
    {
        if (burrowPlatform == null || !burrowPlatform.enabled)
        {
            ExecuteRatEmergeAmbush();
            return;
        }

        stateTimer -= dt;
        float t = 1f - Mathf.Clamp01(stateTimer / Mathf.Max(0.01f, stateDuration));
        float sinkY = Mathf.Lerp(burrowSurfaceY + burrowFeetOffset, burrowSurfaceY - 0.15f, t);
        transform.position = new Vector3(transform.position.x, sinkY, transform.position.z);

        float signX = (controller != null && controller.Facing < 0) ? -1f : 1f;
        float sy = Mathf.Lerp(baseScale.y, baseScale.y * 0.22f, t);
        transform.localScale = new Vector3(signX * baseScale.x, sy, baseScale.z);

        if (stateTimer <= 0f)
        {
            if (sr != null) sr.enabled = false;
            if (box != null) box.enabled = false;
            transform.localScale = new Vector3(signX * baseScale.x, baseScale.y, baseScale.z);

            Bounds pb = burrowPlatform.bounds;
            float clampedX = ClampXInsidePlatform(transform.position.x, pb, 0.65f);
            transform.position = new Vector3(clampedX, burrowSurfaceY + burrowFeetOffset, transform.position.z);

            if (burrowBeaconGO != null)
            {
                burrowBeaconGO.SetActive(true);
                burrowBeaconGO.transform.position = new Vector3(clampedX, burrowSurfaceY + 0.12f, transform.position.z - 0.15f);
            }

            state = AbilityState.RatTunnel;
            stateDuration = Mathf.Max(0.5f, ratMaxTunnelDuration);
            stateTimer = stateDuration;
        }
    }

    void TickRatTunnel(float dt)
    {
        if (burrowPlatform == null || !burrowPlatform.enabled)
        {
            ExecuteRatEmergeAmbush();
            return;
        }

        stateTimer -= dt;
        Bounds pb = burrowPlatform.bounds;
        burrowSurfaceY = pb.max.y;

        float mx = ReadMoveX();
        int dir = Mathf.Abs(mx) > 0.05f ? (mx > 0f ? 1 : -1) : (controller != null ? controller.Facing : 1);
        if (Mathf.Abs(mx) > 0.05f && controller != null) controller.SetFacing(dir);

        float desiredX = transform.position.x + mx * ratTunnelSpeed * dt;
        float clampedX = ClampXInsidePlatform(desiredX, pb, 0.65f);

        // Keep clear of outer arena walls on wide floors like bottomPlatform
        clampedX = ClampXAgainstOuterWalls(transform.position.x, clampedX, burrowSurfaceY + 0.8f);

        transform.position = new Vector3(clampedX, burrowSurfaceY + burrowFeetOffset, transform.position.z);

        if (burrowBeaconGO != null)
        {
            float pulse = 0.85f + 0.25f * Mathf.Sin(Time.unscaledTime * 16f);
            burrowBeaconGO.transform.position = new Vector3(clampedX, burrowSurfaceY + 0.12f, transform.position.z - 0.15f);
            burrowBeaconGO.transform.localScale = new Vector3(2.1f * pulse, 0.65f * pulse, 1f);
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.085f;
            Vector3 surfacePos = new Vector3(clampedX, burrowSurfaceY + 0.05f, transform.position.z);
            FXKit.SlideDust(surfacePos, dir);
            FXKit.SoulMote(surfacePos, EnemyAbilityCatalog.ColorOf(EnemyAbilityType.RatBurrowAmbush), 0.9f);
        }

        if (stateTimer <= 0f)
        {
            ExecuteRatEmergeAmbush();
        }
    }

    void ExecuteRatEmergeAmbush()
    {
        float surfaceY = burrowSurfaceY;
        float signX = (controller != null && controller.Facing < 0) ? -1f : 1f;

        if (burrowBeaconGO != null) burrowBeaconGO.SetActive(false);
        if (sr != null) sr.enabled = true;
        if (box != null) box.enabled = true;
        if (scaleCaptured) transform.localScale = new Vector3(signX * baseScale.x, baseScale.y, baseScale.z);

        Vector3 emergePos = new Vector3(transform.position.x, surfaceY + burrowFeetOffset + 0.06f, transform.position.z);
        transform.position = emergePos;

        if (rb != null)
        {
            rb.isKinematic = false;
            float mx = ReadMoveX();
            float lungeVx = Mathf.Abs(mx) > 0.1f ? mx * 6.0f : signX * 2.5f;
            rb.linearVelocity = new Vector3(lungeVx, ratEmergeJumpSpeed, 0f);
        }

        if (controller != null) controller.TriggerAttack();

        Vector3 surfaceFeet = new Vector3(emergePos.x, surfaceY + 0.05f, emergePos.z);
        Color amber = EnemyAbilityCatalog.ColorOf(EnemyAbilityType.RatBurrowAmbush);
        FXKit.JumpPuff(surfaceFeet);
        FXKit.LandPuff(surfaceFeet, 28f);
        SpawnColoredBurst(surfaceFeet + Vector3.up * 0.6f, amber, 12);
        FXKit.Sparkle(surfaceFeet + Vector3.up * 1.1f, 1.5f, amber, 18f);

        PlaySfx(clipGroundSlam, 0.95f, 1.12f);
        PlaySfx(clipDashSlash, 0.72f, 1.15f);

        int hits = HitEnemiesInBox(
            surfaceFeet + Vector3.up * 1.9f,
            new Vector3(3.4f, 2.3f, 2.0f),
            ratAmbushDamage,
            ratAmbushKnockback,
            surfaceFeet,
            critical: true,
            upwardPop: 7.5f);

        if (hits > 0)
        {
            GameFeel.Shake(0.30f);
            GameFeel.Hitstop(0.06f);
            if (playerAudio != null) playerAudio.PlayAttackHit(true);
        }
        else
        {
            GameFeel.Shake(0.18f);
        }

        EndAbilityControl(0.25f);
    }

    // ==================== 4. BAT — FLIGHT SWOOP ====================

    void StartBatFlight()
    {
        BeginAbilityControl(invulnerable: false, suppressAttack: true);
        EnableFlightPlatformPassThrough();

        state = AbilityState.BatFly;
        stateDuration = Mathf.Max(0.5f, batFlightDuration);
        stateTimer = stateDuration;

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(rb.linearVelocity.x * 0.6f, 8.5f, 0f);
        }

        if (controller != null) controller.TriggerJumpAnim();
        FXKit.JumpPuff(GetFeetPosition());
        SpawnColoredBurst(GetCenterPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.BatFlightSwoop), 10);
        PlaySfx(clipDashSlash, 0.85f, 1.25f);
    }

    void TickBatFly(float dt)
    {
        stateTimer -= dt;

        float mx = ReadMoveX();
        float my = ReadMoveY();
        if (Mathf.Abs(mx) > 0.1f && controller != null)
        {
            controller.SetFacing(mx > 0f ? 1 : -1);
        }

        float desiredVx = mx * batFlySpeedX;
        float desiredVy = Mathf.Abs(my) > 0.05f
            ? my * batFlySpeedY
            : Mathf.Sin(Time.time * 5.2f) * 1.1f;

        if (rb != null)
        {
            Vector3 v = rb.linearVelocity;
            v.x = Mathf.MoveTowards(v.x, desiredVx, 42f * dt);
            v.y = Mathf.MoveTowards(v.y, desiredVy, 38f * dt);
            v.z = 0f;
            rb.linearVelocity = v;

            if (controller != null)
            {
                controller.SetAbilityAnimatorState(Mathf.Abs(v.x), Mathf.Max(v.y, 0.2f), false);
            }
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.065f;
            Color gold = EnemyAbilityCatalog.ColorOf(EnemyAbilityType.BatFlightSwoop);
            FXKit.SoulMote(GetCenterPosition() + Vector3.left * 0.6f, gold, 0.85f);
            FXKit.SoulMote(GetCenterPosition() + Vector3.right * 0.6f, gold, 0.85f);
        }

        if (stateTimer <= 0f)
        {
            RestoreFlightPlatformCollisions(false);
            EndAbilityControl(0.08f);
        }
    }

    void BeginBatSwoop()
    {
        hitTargets.Clear();
        swoopHitConnected = false;
        swoopPostHitTimer = 0f;
        moveStartPos = transform.position;

        if (combat != null) combat.IsAbilityInvulnerable = true;

        float mx = ReadMoveX();
        int fallbackDir = Mathf.Abs(mx) > 0.1f ? (mx > 0f ? 1 : -1) : (controller != null ? controller.Facing : 1);
        Enemy target = FindBestEnemyTarget(16f, preferBelow: true, dirBias: fallbackDir);

        if (target != null)
        {
            Vector2 delta = (Vector2)(target.transform.position - transform.position);
            swoopDir = delta.sqrMagnitude > 0.04f ? delta.normalized : new Vector2(fallbackDir * 0.78f, -0.62f);
            if (Mathf.Abs(delta.x) > 0.15f && controller != null)
            {
                controller.SetFacing(delta.x > 0f ? 1 : -1);
            }
        }
        else
        {
            swoopDir = new Vector2(fallbackDir * 0.78f, -0.62f).normalized;
            if (controller != null) controller.SetFacing(fallbackDir);
        }

        state = AbilityState.BatSwoop;
        stateDuration = Mathf.Max(0.15f, batSwoopDuration);
        stateTimer = stateDuration;

        if (controller != null) controller.TriggerAttack();
        if (rb != null)
        {
            rb.linearVelocity = new Vector3(swoopDir.x * batSwoopSpeed, swoopDir.y * batSwoopSpeed, 0f);
        }

        Color gold = EnemyAbilityCatalog.ColorOf(EnemyAbilityType.BatFlightSwoop);
        FXKit.Sparkle(GetCenterPosition(), 1.6f, gold, 20f);
        PlaySfx(clipBatSwoop, 0.92f, 1.05f);
    }

    void TickBatSwoop(float dt)
    {
        stateTimer -= dt;

        if (rb != null)
        {
            rb.linearVelocity = new Vector3(swoopDir.x * batSwoopSpeed, swoopDir.y * batSwoopSpeed, 0f);
        }
        if (controller != null)
        {
            controller.SetAbilityAnimatorState(batSwoopSpeed, swoopDir.y * batSwoopSpeed, false, true, false);
        }

        int hits = HitEnemiesInBox(
            GetCenterPosition(),
            new Vector3(1.85f, 1.65f, 2.0f),
            batSwoopDamage,
            batSwoopKnockback,
            transform.position - (Vector3)(swoopDir * 1.2f),
            critical: true,
            upwardPop: 4.0f);

        if (hits > 0 && !swoopHitConnected)
        {
            swoopHitConnected = true;
            swoopPostHitTimer = 0.06f;
            GameFeel.Shake(0.28f);
            GameFeel.Hitstop(0.06f);
            if (playerAudio != null) playerAudio.PlayWarpExecutionStrike();
        }

        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.03f;
            FXKit.SoulMote(GetCenterPosition(), EnemyAbilityCatalog.ColorOf(EnemyAbilityType.BatFlightSwoop), 1f);
        }

        if (swoopHitConnected)
        {
            swoopPostHitTimer -= dt;
            if (swoopPostHitTimer <= 0f)
            {
                FinishBatSwoop(pullUp: true);
                return;
            }
        }

        // Stop on hitting outer arena floor/wall
        bool hitFloor = swoopDir.y < -0.1f && arenaFloorCollider != null && box != null &&
                        box.bounds.min.y <= arenaFloorCollider.bounds.max.y + 0.16f;
        bool hitWall = Mathf.Abs(swoopDir.x) > 0.25f && IsSolidWallAhead(swoopDir.x > 0f ? 1 : -1);

        if (hitFloor || hitWall || stateTimer <= 0f)
        {
            if (hitFloor) FXKit.LandPuff(GetFeetPosition(), 20f);
            FinishBatSwoop(pullUp: swoopHitConnected || hitFloor);
        }
    }

    void FinishBatSwoop(bool pullUp)
    {
        FXKit.BlinkTrail(moveStartPos, transform.position, sr != null ? sr.sprite : null, transform.lossyScale, sr != null && sr.flipX);
        RestoreFlightPlatformCollisions(false);

        if (rb != null)
        {
            int dir = controller != null ? controller.Facing : 1;
            rb.linearVelocity = pullUp
                ? new Vector3(dir * 5.0f, 10.5f, 0f)
                : new Vector3(rb.linearVelocity.x * 0.45f, Mathf.Max(rb.linearVelocity.y * 0.4f, -4f), 0f);
        }

        EndAbilityControl(0.20f);
    }

    void EnableFlightPlatformPassThrough()
    {
        if (box == null) return;
        var allColliders = Object.FindObjectsByType<Collider>();
        Collider lowestFloor = null;
        float lowestMinY = float.PositiveInfinity;

        for (int i = 0; i < allColliders.Length; i++)
        {
            Collider c = allColliders[i];
            if (c == null || !c.enabled || c.isTrigger || c == box) continue;
            if ((solidMask.value & (1 << c.gameObject.layer)) == 0) continue;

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
            if (c == null || !c.enabled || c.isTrigger || c == box) continue;
            if ((solidMask.value & (1 << c.gameObject.layer)) == 0) continue;

            if (BatAI.ShouldIgnorePlatformCollider(c, arenaFloorCollider))
            {
                if (ignoredFlightPlatforms.Add(c))
                {
                    Physics.IgnoreCollision(box, c, true);
                }
            }
        }
    }

    void RestoreFlightPlatformCollisions(bool forceImmediate)
    {
        if (box == null || ignoredFlightPlatforms.Count == 0)
        {
            ignoredFlightPlatforms.Clear();
            return;
        }

        Bounds b = box.bounds;
        restoredPlatformBuffer.Clear();

        foreach (Collider col in ignoredFlightPlatforms)
        {
            if (col == null)
            {
                restoredPlatformBuffer.Add(col);
                continue;
            }

            if (forceImmediate || !col.bounds.Intersects(b) || b.min.y >= col.bounds.max.y - 0.15f)
            {
                Physics.IgnoreCollision(box, col, false);
                restoredPlatformBuffer.Add(col);
            }
        }

        for (int i = 0; i < restoredPlatformBuffer.Count; i++)
        {
            ignoredFlightPlatforms.Remove(restoredPlatformBuffer[i]);
        }
        restoredPlatformBuffer.Clear();
    }

    // ==================== COMBAT & PHYSICS HELPERS ====================

    int HitEnemiesInBox(Vector3 center, Vector3 halfExtents, float damage, float knockback, Vector3 sourcePoint, bool critical, float upwardPop)
    {
        int count = Physics.OverlapBoxNonAlloc(center, halfExtents, overlapBuffer, Quaternion.identity, ~0, QueryTriggerInteraction.Collide);
        int newlyHit = 0;

        for (int i = 0; i < count; i++)
        {
            Collider c = overlapBuffer[i];
            if (c == null || c.transform.IsChildOf(transform)) continue;

            Enemy e = c.GetComponentInParent<Enemy>();
            if (e == null || e.IsDead || e.IsUntargetable) continue;
            if (!hitTargets.Add(e)) continue;

            e.TakeDamage(new DamageInfo
            {
                amount = damage,
                sourcePoint = sourcePoint,
                knockback = knockback,
                isCritical = critical,
                attacker = gameObject
            });

            if (upwardPop > 0f && !e.IsDead)
            {
                var erb = e.GetComponent<Rigidbody>();
                if (erb != null && !erb.isKinematic)
                {
                    var ev = erb.linearVelocity;
                    ev.y = Mathf.Max(ev.y, upwardPop);
                    erb.linearVelocity = ev;
                }
            }

            newlyHit++;
        }

        return newlyHit;
    }

    Enemy FindBestEnemyTarget(float maxRange, bool preferBelow, int dirBias)
    {
        Enemy best = null;
        float bestScore = float.MaxValue;
        float maxSqr = maxRange * maxRange;
        Vector3 myPos = transform.position;

        foreach (var e in Object.FindObjectsByType<Enemy>())
        {
            if (e == null || e.IsDead || e.IsUntargetable) continue;
            Vector3 diff = e.transform.position - myPos;
            diff.z = 0f;
            float sq = diff.sqrMagnitude;
            if (sq > maxSqr || sq < 0.01f) continue;

            float dist = Mathf.Sqrt(sq);
            float score = dist;

            if (preferBelow)
            {
                // Strongly prefer enemies beneath the flying player for Bat dive-swoop
                if (diff.y > 1.2f) score += 8f;
            }
            else if (dirBias != 0)
            {
                if (diff.x * dirBias < -0.5f) score += 10f;
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = e;
            }
        }

        return best;
    }

    bool CheckSolidGroundBelow(float maxDist, out Collider hitCol, out float surfaceY)
    {
        hitCol = null;
        surfaceY = 0f;
        if (box == null || !box.enabled) return false;

        Bounds b = box.bounds;
        const float lift = 0.12f;
        Vector3 half = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.78f), 0.03f, Mathf.Max(0.05f, b.extents.z * 0.8f));
        Vector3 origin = new Vector3(b.center.x, b.min.y + lift, b.center.z);

        int n = Physics.BoxCastNonAlloc(origin, half, Vector3.down, castBuffer, Quaternion.identity, lift + maxDist, solidMask, QueryTriggerInteraction.Ignore);
        float bestDist = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            RaycastHit hit = castBuffer[i];
            if (hit.collider == null || hit.collider == box) continue;
            if (Physics.GetIgnoreCollision(box, hit.collider)) continue;
            if (hit.normal.y < 0.5f) continue;
            if (hit.distance < bestDist)
            {
                bestDist = hit.distance;
                hitCol = hit.collider;
                surfaceY = hit.collider.bounds.max.y;
            }
        }

        return hitCol != null;
    }

    bool IsSolidWallAhead(int dir)
    {
        if (box == null || !box.enabled) return false;
        Bounds b = box.bounds;
        const float dist = 0.25f;
        Vector3 half = new Vector3(0.08f, b.extents.y * 0.65f, b.extents.z * 0.8f);
        Vector3 origin = new Vector3(b.center.x, b.center.y, b.center.z);

        int n = Physics.BoxCastNonAlloc(origin, half, Vector3.right * dir, castBuffer, Quaternion.identity, b.extents.x + dist, solidMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            RaycastHit hit = castBuffer[i];
            if (hit.collider == null || hit.collider == box) continue;
            if (Physics.GetIgnoreCollision(box, hit.collider)) continue;
            if (hit.collider.GetComponent<OneWayPlatform>() != null) continue;
            if (Mathf.Abs(hit.normal.x) >= 0.7f) return true;
        }
        return false;
    }

    void UpdateOneWayPassThroughForAbility(bool forceDropThrough)
    {
        if (box == null || !box.enabled || rb == null) return;
        float vy = rb.linearVelocity.y;

        for (int i = 0; i < OneWayPlatform.ActivePlatforms.Count; i++)
        {
            var p = OneWayPlatform.ActivePlatforms[i];
            if (p == null || p.Collider == null) continue;
            if (forceDropThrough)
            {
                if (!p.IsDropping(box)) p.DropThrough(box, 0.35f);
            }
            else
            {
                p.UpdatePassThrough(box, vy, false);
            }
        }
    }

    float ClampXInsidePlatform(float x, Bounds pb, float margin)
    {
        float eff = Mathf.Min(margin, pb.extents.x * 0.8f);
        float minX = pb.min.x + eff;
        float maxX = pb.max.x - eff;
        return minX > maxX ? pb.center.x : Mathf.Clamp(x, minX, maxX);
    }

    float ClampXAgainstOuterWalls(float fromX, float toX, float sampleY)
    {
        float delta = toX - fromX;
        if (Mathf.Abs(delta) < 0.001f) return toX;

        int dir = delta > 0f ? 1 : -1;
        Vector3 origin = new Vector3(fromX, sampleY, transform.position.z);
        float dist = Mathf.Abs(delta) + 0.65f;
        if (Physics.Raycast(origin, Vector3.right * dir, out RaycastHit hit, dist, solidMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider != burrowPlatform && hit.collider.GetComponent<OneWayPlatform>() == null && Mathf.Abs(hit.normal.x) >= 0.7f)
            {
                return hit.point.x - dir * 0.65f;
            }
        }
        return toX;
    }

    float ReadMoveX()
    {
        float x = 0f;
        if (GameSettings.IsKeyboardActionPressed(GameAction.MoveLeft)) x -= 1f;
        if (GameSettings.IsKeyboardActionPressed(GameAction.MoveRight)) x += 1f;
        if (Gamepad.current != null)
        {
            float gx = GameSettings.ReadGamepadHorizontal();
            if (Mathf.Abs(gx) > 0.2f) x += gx;
        }
        return Mathf.Clamp(x, -1f, 1f);
    }

    float ReadMoveY()
    {
        float y = 0f;
        var kb = Keyboard.current;
        if ((kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed)) || GameSettings.IsPressed(GameAction.Jump))
            y += 1f;
        if ((kb != null && (kb.sKey.isPressed || kb.downArrowKey.isPressed)) || GameSettings.IsPressed(GameAction.Crouch))
            y -= 1f;

        var gp = Gamepad.current;
        if (gp != null)
        {
            float gy = gp.leftStick.ReadValue().y;
            if (Mathf.Abs(gy) > 0.2f) y += gy;
            if (gp.dpad.up.isPressed) y += 1f;
            if (gp.dpad.down.isPressed) y -= 1f;
        }
        return Mathf.Clamp(y, -1f, 1f);
    }

    Vector3 GetFeetPosition()
    {
        if (box != null && box.enabled)
            return new Vector3(box.bounds.center.x, box.bounds.min.y + 0.04f, transform.position.z);
        return transform.position;
    }

    Vector3 GetCenterPosition()
    {
        if (box != null && box.enabled)
            return new Vector3(box.bounds.center.x, box.bounds.center.y, transform.position.z);
        return transform.position + Vector3.up * 0.8f;
    }

    static void SpawnColoredBurst(Vector3 pos, Color color, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 offset = new Vector3(Random.Range(-0.9f, 0.9f), Random.Range(-0.2f, 0.7f), 0f);
            FXKit.SoulMote(pos + offset, color, 1f);
        }
    }

    // ==================== EVENTS & HUD ====================

    void HandleChargeGained(EnemyAbilityType ability, int newCount)
    {
        popAnimTimer = 0.28f;
        Color col = EnemyAbilityCatalog.ColorOf(ability);
        string title = EnemyAbilityCatalog.DisplayName(ability);
        string msg = absorber != null && absorber.SelectedAbility == ability
            ? $"STOLEN: {title} ({newCount}/{absorber.maxChargesPerAbility})"
            : $"STORED: {title} ({newCount}/{absorber.maxChargesPerAbility}) — HOLD {GameSettings.GetPromptLabel(GameAction.ElementWheel)}";
        ShowToast(msg, col);
        RefreshHud(true);
    }

    void HandleChargeSpent(EnemyAbilityType ability, int remaining)
    {
        popAnimTimer = 0.20f;
        RefreshHud(true);
    }

    void HandleSelectedChanged(EnemyAbilityType ability)
    {
        popAnimTimer = 0.22f;
        RefreshHud(true);
    }

    void ShowToast(string message, Color accent)
    {
        if (toastRoot == null || toastText == null) return;
        toastText.text = message;
        toastText.color = Color.Lerp(accent, Color.white, 0.35f);
        toastTimer = 2.4f;
        toastRoot.gameObject.SetActive(true);
    }

    void BuildAbilityHud()
    {
        var canvasGO = new GameObject("PlayerAbilityHUD Canvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        hudCanvas = canvasGO.GetComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 110;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Compact obsidian card in bottom-left corner
        var cardGO = new GameObject("AbilityCard", typeof(RectTransform), typeof(Image));
        cardGO.transform.SetParent(canvasGO.transform, false);
        cardRoot = cardGO.GetComponent<RectTransform>();
        cardRoot.anchorMin = cardRoot.anchorMax = new Vector2(0f, 0f);
        cardRoot.pivot = new Vector2(0f, 0f);
        cardRoot.anchoredPosition = new Vector2(28f, 26f);
        cardRoot.sizeDelta = new Vector2(330f, 96f);

        cardBorder = cardGO.GetComponent<Image>();
        cardBorder.sprite = GetWhiteSprite();
        cardBorder.color = new Color(0.55f, 0.45f, 0.28f, 0.85f);
        cardBorder.raycastTarget = false;

        var innerGO = new GameObject("Inner", typeof(RectTransform), typeof(Image));
        innerGO.transform.SetParent(cardRoot, false);
        var innerRT = innerGO.GetComponent<RectTransform>();
        innerRT.anchorMin = Vector2.zero;
        innerRT.anchorMax = Vector2.one;
        innerRT.offsetMin = new Vector2(2f, 2f);
        innerRT.offsetMax = new Vector2(-2f, -2f);
        var innerImg = innerGO.GetComponent<Image>();
        innerImg.sprite = GetWhiteSprite();
        innerImg.color = new Color(0.05f, 0.05f, 0.09f, 0.88f);
        innerImg.raycastTarget = false;

        // Icon frame
        var iconBgGO = new GameObject("IconFrame", typeof(RectTransform), typeof(Image));
        iconBgGO.transform.SetParent(innerRT, false);
        var iconBgRT = iconBgGO.GetComponent<RectTransform>();
        iconBgRT.anchorMin = iconBgRT.anchorMax = new Vector2(0f, 0.5f);
        iconBgRT.pivot = new Vector2(0f, 0.5f);
        iconBgRT.anchoredPosition = new Vector2(12f, 2f);
        iconBgRT.sizeDelta = new Vector2(68f, 68f);
        var iconBgImg = iconBgGO.GetComponent<Image>();
        iconBgImg.sprite = GetWhiteSprite();
        iconBgImg.color = new Color(0.11f, 0.11f, 0.17f, 0.95f);
        iconBgImg.raycastTarget = false;

        var iconGO = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGO.transform.SetParent(iconBgRT, false);
        var iconRT = iconGO.GetComponent<RectTransform>();
        iconRT.anchorMin = Vector2.zero;
        iconRT.anchorMax = Vector2.one;
        iconRT.offsetMin = new Vector2(6f, 6f);
        iconRT.offsetMax = new Vector2(-6f, -6f);
        iconImage = iconGO.GetComponent<Image>();
        iconImage.preserveAspect = true;
        iconImage.raycastTarget = false;

        // Title + Enemy source
        titleText = CreateHudText("Title", innerRT, new Vector2(92f, -10f), new Vector2(226f, 26f), 19, FontStyle.Bold, TextAnchor.UpperLeft);
        subText = CreateHudText("Sub", innerRT, new Vector2(92f, -31f), new Vector2(226f, 18f), 12, FontStyle.Normal, TextAnchor.UpperLeft);
        subText.color = new Color(0.72f, 0.72f, 0.78f, 0.9f);

        // 4 charge pips
        for (int i = 0; i < pipImages.Length; i++)
        {
            var pipGO = new GameObject("Pip_" + i, typeof(RectTransform), typeof(Image));
            pipGO.transform.SetParent(innerRT, false);
            var pipRT = pipGO.GetComponent<RectTransform>();
            pipRT.anchorMin = pipRT.anchorMax = new Vector2(0f, 1f);
            pipRT.pivot = new Vector2(0f, 1f);
            pipRT.anchoredPosition = new Vector2(92f + i * 54f, -51f);
            pipRT.sizeDelta = new Vector2(46f, 10f);
            var img = pipGO.GetComponent<Image>();
            img.sprite = GetWhiteSprite();
            img.color = new Color(0.20f, 0.20f, 0.26f, 0.85f);
            img.raycastTarget = false;
            pipImages[i] = img;
        }

        // Keybind prompt line
        promptText = CreateHudText("Prompt", innerRT, new Vector2(92f, -66f), new Vector2(228f, 20f), 12, FontStyle.Bold, TextAnchor.UpperLeft);
        promptText.color = new Color(0.90f, 0.84f, 0.66f, 0.95f);

        // Active duration progress bar along bottom edge (visible during Flight / Burrow)
        activeBarRoot = new GameObject("ActiveBarBg", typeof(RectTransform), typeof(Image));
        activeBarRoot.transform.SetParent(innerRT, false);
        var abRT = activeBarRoot.GetComponent<RectTransform>();
        abRT.anchorMin = new Vector2(0f, 0f);
        abRT.anchorMax = new Vector2(1f, 0f);
        abRT.pivot = new Vector2(0.5f, 0f);
        abRT.anchoredPosition = Vector2.zero;
        abRT.sizeDelta = new Vector2(0f, 5f);
        var abBg = activeBarRoot.GetComponent<Image>();
        abBg.sprite = GetWhiteSprite();
        abBg.color = new Color(0.12f, 0.12f, 0.16f, 0.95f);
        abBg.raycastTarget = false;

        var fillGO = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGO.transform.SetParent(abRT, false);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = Vector2.one;
        fillRT.offsetMin = Vector2.zero;
        fillRT.offsetMax = Vector2.zero;
        activeBarFill = fillGO.GetComponent<Image>();
        activeBarFill.sprite = GetWhiteSprite();
        activeBarFill.type = Image.Type.Filled;
        activeBarFill.fillMethod = Image.FillMethod.Horizontal;
        activeBarFill.raycastTarget = false;
        activeBarRoot.SetActive(false);

        // Floating toast right above the ability card
        var toastGO = new GameObject("AbilityToast", typeof(RectTransform), typeof(Image));
        toastGO.transform.SetParent(canvasGO.transform, false);
        toastRoot = toastGO.GetComponent<RectTransform>();
        toastRoot.anchorMin = toastRoot.anchorMax = new Vector2(0f, 0f);
        toastRoot.pivot = new Vector2(0f, 0f);
        toastRoot.anchoredPosition = new Vector2(28f, 130f);
        toastRoot.sizeDelta = new Vector2(430f, 32f);
        toastBg = toastGO.GetComponent<Image>();
        toastBg.sprite = GetWhiteSprite();
        toastBg.color = new Color(0.05f, 0.05f, 0.09f, 0.85f);
        toastBg.raycastTarget = false;

        toastText = CreateHudText("ToastText", toastRoot, new Vector2(12f, -5f), new Vector2(406f, 22f), 14, FontStyle.Bold, TextAnchor.MiddleLeft);
        toastRoot.gameObject.SetActive(false);
    }

    Text CreateHudText(string name, RectTransform parent, Vector2 pos, Vector2 size, int fontSize, FontStyle style, TextAnchor align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var txt = go.GetComponent<Text>();
        txt.font = GetFont();
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.alignment = align;
        txt.color = Color.white;
        txt.raycastTarget = false;
        return txt;
    }

    void UpdateHudVisuals(float udt)
    {
        if (hudCanvas == null) return;

        bool visible = !GameMenuUI.IsGameplayBlocked && (combat == null || !combat.IsDead);
        if (hudCanvas.gameObject.activeSelf != visible)
            hudCanvas.gameObject.SetActive(visible);
        if (!visible) return;

        RefreshHud(false);

        if (popAnimTimer > 0f && cardRoot != null)
        {
            popAnimTimer = Mathf.Max(0f, popAnimTimer - udt);
            float t = popAnimTimer / 0.25f;
            float s = 1f + Mathf.Sin(t * Mathf.PI) * 0.07f;
            cardRoot.localScale = Vector3.one * s;
        }
        else if (cardRoot != null)
        {
            cardRoot.localScale = Vector3.one;
        }

        if (activeBarRoot != null)
        {
            bool showBar = (state == AbilityState.BatFly || state == AbilityState.RatTunnel) && stateDuration > 0.01f;
            if (activeBarRoot.activeSelf != showBar) activeBarRoot.SetActive(showBar);
            if (showBar && activeBarFill != null)
            {
                activeBarFill.fillAmount = Mathf.Clamp01(stateTimer / stateDuration);
                activeBarFill.color = state == AbilityState.BatFly
                    ? EnemyAbilityCatalog.ColorOf(EnemyAbilityType.BatFlightSwoop)
                    : EnemyAbilityCatalog.ColorOf(EnemyAbilityType.RatBurrowAmbush);
            }
        }

        if (toastTimer > 0f && toastRoot != null)
        {
            toastTimer -= udt;
            float alpha = Mathf.Clamp01(toastTimer / 0.35f);
            if (toastBg != null) toastBg.color = new Color(0.05f, 0.05f, 0.09f, 0.85f * alpha);
            if (toastText != null)
            {
                var c = toastText.color;
                c.a = alpha;
                toastText.color = c;
            }
            if (toastTimer <= 0f) toastRoot.gameObject.SetActive(false);
        }
    }

    void RefreshHudTexts() => RefreshHud(true);

    void RefreshHud(bool force)
    {
        if (titleText == null) return;

        EnemyAbilityType sel = absorber != null ? absorber.SelectedAbility : EnemyAbilityType.None;
        int charges = absorber != null ? absorber.ChargesOf(sel) : 0;
        bool ctrlMode = GameSettings.PreferControllerPrompts;

        if (!force && sel == lastDisplayedAbility && charges == lastDisplayedCharges && ctrlMode == lastControllerMode && state == AbilityState.None)
            return;

        lastDisplayedAbility = sel;
        lastDisplayedCharges = charges;
        lastControllerMode = ctrlMode;

        string useKey = GameSettings.GetPromptLabel(GameAction.UseAbility);
        string wheelKey = GameSettings.GetPromptLabel(GameAction.ElementWheel);
        string absorbKey = GameSettings.GetPromptLabel(GameAction.Absorb);
        string atkKey = GameSettings.GetPromptLabel(GameAction.Attack);

        if (sel == EnemyAbilityType.None)
        {
            cardBorder.color = new Color(0.32f, 0.30f, 0.36f, 0.72f);
            iconImage.enabled = false;
            titleText.text = "NO POWER";
            titleText.color = new Color(0.68f, 0.68f, 0.74f);
            subText.text = $"HOLD [{absorbKey}] ON FALLEN ENEMY";
            promptText.text = $"[{wheelKey}] ABILITY WHEEL";
            for (int i = 0; i < pipImages.Length; i++)
                pipImages[i].color = new Color(0.18f, 0.18f, 0.24f, 0.75f);
            return;
        }

        Color col = EnemyAbilityCatalog.ColorOf(sel);
        bool ready = charges > 0;
        cardBorder.color = ready ? col : new Color(0.35f, 0.33f, 0.40f, 0.78f);

        iconImage.enabled = true;
        iconImage.sprite = EnemyAbilityCatalog.GetIcon(sel);
        iconImage.color = ready ? Color.white : new Color(0.45f, 0.45f, 0.50f, 0.75f);

        titleText.text = EnemyAbilityCatalog.DisplayName(sel);
        titleText.color = ready ? Color.Lerp(col, Color.white, 0.35f) : new Color(0.60f, 0.60f, 0.66f);
        subText.text = $"FROM {EnemyAbilityCatalog.SourceEnemyName(sel)}  •  {charges}/4 CHARGES";

        if (state == AbilityState.RatTunnel)
            promptText.text = $"[{useKey}] / [{atkKey}] EMERGE AMBUSH";
        else if (state == AbilityState.BatFly)
            promptText.text = $"[{useKey}] / [{atkKey}] DIVE SWOOP";
        else
            promptText.text = ready ? $"[{useKey}] USE   •   HOLD [{wheelKey}] WHEEL" : $"EMPTY — HOLD [{absorbKey}] OR [{wheelKey}]";

        for (int i = 0; i < pipImages.Length; i++)
        {
            pipImages[i].color = i < charges ? col : new Color(0.18f, 0.18f, 0.24f, 0.85f);
        }
    }

    static Sprite GetWhiteSprite()
    {
        if (whiteSprite != null) return whiteSprite;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        whiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2);
        whiteSprite.hideFlags = HideFlags.DontSave;
        return whiteSprite;
    }

    static Sprite GetBeaconSprite()
    {
        if (beaconSprite != null) return beaconSprite;
        const int w = 64, h = 24;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };
        float cx = w * 0.5f, cy = h * 0.5f;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float dx = (x + 0.5f - cx) / cx;
            float dy = (y + 0.5f - cy) / cy;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            float core = Mathf.Clamp01(1f - d);
            float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.72f) / 0.22f);
            float a = d > 1f ? 0f : Mathf.Clamp01(core * 0.45f + ring * 0.9f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        beaconSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 32);
        beaconSprite.hideFlags = HideFlags.DontSave;
        return beaconSprite;
    }

    static Font GetFont()
    {
        if (cachedFont != null) return cachedFont;
        cachedFont = GameFonts.Heading;
        return cachedFont;
    }
}
