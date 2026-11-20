using UnityEngine;

/// <summary>
/// Complete sound component for the Player GameObject.
/// Covers locomotion (footsteps, jump, soft/hard landing, air dash, ground roll, slide skid,
/// wall jump, dash-jump), combat (Attack 1 & 2 swings, hit connect, backstab crit, hurt, death),
/// and special abilities (Time Warp enter/loop/exit/blink/mark/execution, Element Siphon
/// channeling loop, absorb completion, and ability unlock).
///
/// Auto-populates any unassigned AudioClip slots via ProceduralSFX at runtime so every
/// action always has sound even if an Inspector reference is cleared.
/// </summary>
[RequireComponent(typeof(PlayerController))]
[DisallowMultipleComponent]
public class PlayerAudio : MonoBehaviour
{
    [Header("A. Locomotion & Traversal")]
    public AudioClip[] runFootsteps;
    public AudioClip[] crouchFootsteps;
    public AudioClip jumpClip;
    public AudioClip softLandClip;
    public AudioClip hardLandClip;
    public AudioClip airDashClip;
    public AudioClip rollClip;
    public AudioClip slideLoopClip;
    public AudioClip wallJumpClip;
    public AudioClip dashJumpClip;

    [Header("B. Combat & Health")]
    public AudioClip attack1SwingClip;
    public AudioClip attack2SwingClip;
    public AudioClip attackHitClip;
    public AudioClip attackCritClip;
    public AudioClip hurtClip;
    public AudioClip deathClip;

    [Header("C. Special Abilities & Mechanics")]
    public AudioClip warpEnterClip;
    public AudioClip warpLoopClip;
    public AudioClip warpExitClip;
    public AudioClip warpBlinkClip;
    public AudioClip warpMarkClip;
    public AudioClip warpExecZipClip;
    public AudioClip warpExecSlashClip;
    public AudioClip absorbLoopClip;
    public AudioClip absorbCompleteClip;
    public AudioClip abilityUnlockClip;

    [Header("Tuning")]
    [Range(0f, 1f)] public float masterVolume = 0.85f;
    [Tooltip("Base seconds between footsteps at full run speed.")]
    public float runStepInterval = 0.25f;
    [Tooltip("Base seconds between footsteps while crouch-walking.")]
    public float crouchStepInterval = 0.36f;
    [Tooltip("Random pitch variation applied to one-shot effects.")]
    [Range(0f, 0.2f)] public float pitchJitter = 0.06f;

    PlayerController controller;
    PlayerCombat combat;
    TimeWarp warp;
    ElementAbsorber absorber;
    Rigidbody rb;

    AudioSource primarySource;
    readonly AudioSource[] voicePool = new AudioSource[4];
    int voiceCursor;

    AudioSource slideLoopSource;
    AudioSource warpLoopSource;
    AudioSource absorbLoopSource;

    float stepTimer;
    int lastFootstepIdx = -1;

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        combat = GetComponent<PlayerCombat>();
        warp = GetComponent<TimeWarp>();
        absorber = GetComponent<ElementAbsorber>();
        rb = GetComponent<Rigidbody>();

        EnsureClips();
        BuildSources();
    }

    void OnEnable()
    {
        if (combat != null && combat.attackHitbox != null)
            combat.attackHitbox.onHit += OnWeaponHit;

        if (absorber != null)
        {
            absorber.onAbsorbed += OnElementAbsorbed;
            absorber.onAbilityUnlocked += OnAbilityUnlocked;
        }
    }

    void OnDisable()
    {
        if (combat != null && combat.attackHitbox != null)
            combat.attackHitbox.onHit -= OnWeaponHit;

        if (absorber != null)
        {
            absorber.onAbsorbed -= OnElementAbsorbed;
            absorber.onAbilityUnlocked -= OnAbilityUnlocked;
        }
    }

    void EnsureClips()
    {
        if (runFootsteps == null || runFootsteps.Length == 0 || runFootsteps[0] == null)
        {
            runFootsteps = new[]
            {
                ProceduralSFX.CreateClip("Player_Footstep_Run_1", ProceduralSFX.PlayerFootstepRun(0)),
                ProceduralSFX.CreateClip("Player_Footstep_Run_2", ProceduralSFX.PlayerFootstepRun(1)),
                ProceduralSFX.CreateClip("Player_Footstep_Run_3", ProceduralSFX.PlayerFootstepRun(2))
            };
        }
        if (crouchFootsteps == null || crouchFootsteps.Length == 0 || crouchFootsteps[0] == null)
        {
            crouchFootsteps = new[]
            {
                ProceduralSFX.CreateClip("Player_Footstep_Crouch_1", ProceduralSFX.PlayerFootstepCrouch(0)),
                ProceduralSFX.CreateClip("Player_Footstep_Crouch_2", ProceduralSFX.PlayerFootstepCrouch(1))
            };
        }
        if (jumpClip == null)           jumpClip           = ProceduralSFX.CreateClip("Player_Jump", ProceduralSFX.PlayerJump());
        if (softLandClip == null)       softLandClip       = ProceduralSFX.CreateClip("Player_Land_Soft", ProceduralSFX.PlayerLandSoft());
        if (hardLandClip == null)       hardLandClip       = ProceduralSFX.CreateClip("Player_Land_Hard", ProceduralSFX.PlayerLandHard());
        if (airDashClip == null)        airDashClip        = ProceduralSFX.CreateClip("Player_Dash_Air", ProceduralSFX.PlayerDashAir());
        if (rollClip == null)           rollClip           = ProceduralSFX.CreateClip("Player_Roll", ProceduralSFX.PlayerRoll());
        if (slideLoopClip == null)      slideLoopClip      = ProceduralSFX.CreateClip("Player_Slide_Loop", ProceduralSFX.PlayerSlideLoop());
        if (wallJumpClip == null)       wallJumpClip       = ProceduralSFX.CreateClip("Player_WallJump", ProceduralSFX.PlayerWallJump());
        if (dashJumpClip == null)       dashJumpClip       = ProceduralSFX.CreateClip("Player_DashJump", ProceduralSFX.PlayerDashJump());

        if (attack1SwingClip == null)   attack1SwingClip   = ProceduralSFX.CreateClip("Player_Attack1_Swing", ProceduralSFX.PlayerAttack1Swing());
        if (attack2SwingClip == null)   attack2SwingClip   = ProceduralSFX.CreateClip("Player_Attack2_Swing", ProceduralSFX.PlayerAttack2Swing());
        if (attackHitClip == null)      attackHitClip      = ProceduralSFX.CreateClip("Player_Attack_Hit", ProceduralSFX.PlayerAttackHit());
        if (attackCritClip == null)     attackCritClip     = ProceduralSFX.CreateClip("Player_Attack_Crit", ProceduralSFX.PlayerAttackCrit());
        if (hurtClip == null)           hurtClip           = ProceduralSFX.CreateClip("Player_Hurt", ProceduralSFX.PlayerHurt());
        if (deathClip == null)          deathClip          = ProceduralSFX.CreateClip("Player_Death", ProceduralSFX.PlayerDeath());

        if (warpEnterClip == null)      warpEnterClip      = ProceduralSFX.CreateClip("Player_TimeWarp_Enter", ProceduralSFX.PlayerTimeWarpEnter());
        if (warpLoopClip == null)       warpLoopClip       = ProceduralSFX.CreateClip("Player_TimeWarp_Loop", ProceduralSFX.PlayerTimeWarpLoop());
        if (warpExitClip == null)       warpExitClip       = ProceduralSFX.CreateClip("Player_TimeWarp_Exit", ProceduralSFX.PlayerTimeWarpExit());
        if (warpBlinkClip == null)      warpBlinkClip      = ProceduralSFX.CreateClip("Player_TimeWarp_Blink", ProceduralSFX.PlayerTimeWarpBlink());
        if (warpMarkClip == null)       warpMarkClip       = ProceduralSFX.CreateClip("Player_TimeWarp_Mark", ProceduralSFX.PlayerTimeWarpMark());
        if (warpExecZipClip == null)    warpExecZipClip    = ProceduralSFX.CreateClip("Player_TimeWarp_ExecZip", ProceduralSFX.PlayerTimeWarpExecZip());
        if (warpExecSlashClip == null)  warpExecSlashClip  = ProceduralSFX.CreateClip("Player_TimeWarp_ExecSlash", ProceduralSFX.PlayerTimeWarpExecSlash());
        if (absorbLoopClip == null)     absorbLoopClip     = ProceduralSFX.CreateClip("Player_Absorb_Loop", ProceduralSFX.PlayerAbsorbLoop());
        if (absorbCompleteClip == null) absorbCompleteClip = ProceduralSFX.CreateClip("Player_Absorb_Complete", ProceduralSFX.PlayerAbsorbComplete());
        if (abilityUnlockClip == null)  abilityUnlockClip  = ProceduralSFX.CreateClip("Player_Ability_Unlock", ProceduralSFX.PlayerAbilityUnlock());
    }

    void BuildSources()
    {
        primarySource = GetComponent<AudioSource>();
        if (primarySource == null) primarySource = gameObject.AddComponent<AudioSource>();
        ConfigureOneShotSource(primarySource);
        voicePool[0] = primarySource;

        for (int i = 1; i < voicePool.Length; i++)
        {
            var go = new GameObject("PlayerAudio_Voice_" + i);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            ConfigureOneShotSource(src);
            voicePool[i] = src;
        }

        slideLoopSource = CreateLoopSource("PlayerAudio_SlideLoop", slideLoopClip);
        warpLoopSource = CreateLoopSource("PlayerAudio_WarpLoop", warpLoopClip);
        absorbLoopSource = CreateLoopSource("PlayerAudio_AbsorbLoop", absorbLoopClip);
    }

    static void ConfigureOneShotSource(AudioSource src)
    {
        src.playOnAwake = false;
        src.loop = false;
        src.spatialBlend = 0f;
        src.ignoreListenerPause = true;
    }

    AudioSource CreateLoopSource(string childName, AudioClip clip)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = true;
        src.spatialBlend = 0f;
        src.clip = clip;
        src.volume = 0f;
        return src;
    }

    void Update()
    {
        float udt = Time.unscaledDeltaTime;
        bool dead = combat != null && combat.IsDead;

        TickFootsteps(udt, dead);
        TickSlideLoop(udt, dead);
        TickWarpLoop(udt, dead);
        TickAbsorbLoop(udt, dead);
    }

    void TickFootsteps(float udt, bool dead)
    {
        if (dead || controller == null || rb == null || !controller.IsGrounded || controller.IsAttacking)
        {
            stepTimer = 0.04f;
            return;
        }

        var st = controller.state;
        if (st != PlayerController.MoveState.Run && st != PlayerController.MoveState.CrouchWalk)
        {
            stepTimer = 0.04f;
            return;
        }

        float vx = Mathf.Abs(rb.linearVelocity.x);
        if (vx < 1.2f)
        {
            stepTimer = 0.04f;
            return;
        }

        bool crouching = st == PlayerController.MoveState.CrouchWalk;
        float baseInterval = crouching ? crouchStepInterval : runStepInterval;
        float refSpeed = crouching ? controller.maxRunSpeed * controller.crouchSpeedMult : controller.maxRunSpeed;
        float speedRatio = Mathf.Clamp(vx / Mathf.Max(refSpeed, 0.5f), 0.55f, 1.4f);

        stepTimer -= Time.deltaTime * speedRatio;
        if (stepTimer <= 0f)
        {
            stepTimer = baseInterval;
            PlayFootstep(crouching);
        }
    }

    void TickSlideLoop(float udt, bool dead)
    {
        if (slideLoopSource == null) return;

        bool sliding = !dead && controller != null && controller.IsGrounded &&
                       controller.state == PlayerController.MoveState.Slide;

        if (sliding)
        {
            if (!slideLoopSource.isPlaying)
            {
                slideLoopSource.clip = slideLoopClip;
                slideLoopSource.Play();
            }
            float vx = rb != null ? Mathf.Abs(rb.linearVelocity.x) : controller.maxRunSpeed;
            float speedFactor = Mathf.Clamp01((vx - controller.slideEndSpeed) /
                                              Mathf.Max(controller.maxRunSpeed - controller.slideEndSpeed, 1f));
            slideLoopSource.volume = Mathf.MoveTowards(slideLoopSource.volume,
                masterVolume * 0.65f * Mathf.Lerp(0.3f, 1f, speedFactor), udt * 8f);
            slideLoopSource.pitch = Mathf.Lerp(0.82f, 1.12f, speedFactor);
        }
        else if (slideLoopSource.isPlaying)
        {
            slideLoopSource.volume = Mathf.MoveTowards(slideLoopSource.volume, 0f, udt * 10f);
            if (slideLoopSource.volume <= 0.005f) slideLoopSource.Stop();
        }
    }

    void TickWarpLoop(float udt, bool dead)
    {
        if (warpLoopSource == null) return;

        bool slowing = !dead && warp != null && warp.IsSlowing;
        if (slowing)
        {
            if (!warpLoopSource.isPlaying)
            {
                warpLoopSource.clip = warpLoopClip;
                warpLoopSource.Play();
            }
            warpLoopSource.volume = Mathf.MoveTowards(warpLoopSource.volume, masterVolume * 0.65f, udt * 5f);
        }
        else if (warpLoopSource.isPlaying)
        {
            warpLoopSource.volume = Mathf.MoveTowards(warpLoopSource.volume, 0f, udt * 7f);
            if (warpLoopSource.volume <= 0.005f) warpLoopSource.Stop();
        }
    }

    void TickAbsorbLoop(float udt, bool dead)
    {
        if (absorbLoopSource == null) return;

        bool channeling = !dead && absorber != null && absorber.holdProgress > 0.005f;
        if (channeling)
        {
            if (!absorbLoopSource.isPlaying)
            {
                absorbLoopSource.clip = absorbLoopClip;
                absorbLoopSource.Play();
            }
            float progress = Mathf.Clamp01(absorber.holdProgress / Mathf.Max(absorber.holdTime, 0.05f));
            absorbLoopSource.volume = masterVolume * Mathf.Lerp(0.35f, 0.85f, progress);
            absorbLoopSource.pitch = Mathf.Lerp(0.85f, 1.48f, progress);
        }
        else if (absorbLoopSource.isPlaying)
        {
            absorbLoopSource.volume = Mathf.MoveTowards(absorbLoopSource.volume, 0f, udt * 12f);
            if (absorbLoopSource.volume <= 0.005f) absorbLoopSource.Stop();
        }
    }

    void PlayOneShot(AudioClip clip, float volumeScale = 1f, float basePitch = 1f, float jitter = -1f)
    {
        if (clip == null) return;
        float j = jitter >= 0f ? jitter : pitchJitter;
        voiceCursor = (voiceCursor + 1) % voicePool.Length;
        var src = voicePool[voiceCursor];
        if (src == null) return;

        src.pitch = Mathf.Clamp(basePitch + Random.Range(-j, j), 0.5f, 2f);
        src.PlayOneShot(clip, masterVolume * volumeScale);
    }

    // ==================== PUBLIC TRIGGERS ====================

    public void PlayFootstep(bool crouching)
    {
        var arr = crouching ? crouchFootsteps : runFootsteps;
        if (arr == null || arr.Length == 0) return;

        int idx = Random.Range(0, arr.Length);
        if (arr.Length > 1 && idx == lastFootstepIdx)
            idx = (idx + 1) % arr.Length;
        lastFootstepIdx = idx;

        PlayOneShot(arr[idx], crouching ? 0.5f : 0.62f, 1f, 0.07f);
    }

    public void PlayJump(bool isDashJump = false)
    {
        if (isDashJump)
            PlayOneShot(dashJumpClip, 0.88f, 1f, 0.04f);
        else
            PlayOneShot(jumpClip, 0.78f, 1f, 0.05f);
    }

    public void PlayWallJump()
    {
        PlayOneShot(wallJumpClip, 0.86f, 1f, 0.05f);
    }

    public void PlayLand(float fallSpeed)
    {
        if (fallSpeed < 2f) return;

        if (fallSpeed >= 12f)
        {
            float intensity = Mathf.Clamp01((fallSpeed - 12f) / 22f);
            PlayOneShot(hardLandClip, Mathf.Lerp(0.7f, 1f, intensity), Mathf.Lerp(1.05f, 0.92f, intensity), 0.03f);
        }
        else
        {
            float intensity = Mathf.Clamp01((fallSpeed - 2f) / 10f);
            PlayOneShot(softLandClip, Mathf.Lerp(0.4f, 0.75f, intensity), 1f, 0.05f);
        }
    }

    public void PlayDash(bool groundedRoll)
    {
        if (groundedRoll)
            PlayOneShot(rollClip, 0.82f, 1f, 0.05f);
        else
            PlayOneShot(airDashClip, 0.85f, 1f, 0.05f);
    }

    public void PlayAttackSwing(int comboIndex)
    {
        AudioClip clip = (comboIndex % 2 == 1 && attack2SwingClip != null) ? attack2SwingClip : attack1SwingClip;
        PlayOneShot(clip, 0.85f, 1f, 0.05f);
    }

    public void PlayAttackHit(bool critical)
    {
        if (critical)
            PlayOneShot(attackCritClip, 1f, 1f, 0.03f);
        else
            PlayOneShot(attackHitClip, 0.88f, 1f, 0.05f);
    }

    public void PlayHurt()
    {
        PlayOneShot(hurtClip, 0.95f, 1f, 0.04f);
    }

    public void PlayDeath()
    {
        PlayOneShot(deathClip, 1f, 1f, 0f);
    }

    public void PlayWarpEnter()
    {
        PlayOneShot(warpEnterClip, 0.9f, 1f, 0.02f);
    }

    public void PlayWarpExit()
    {
        PlayOneShot(warpExitClip, 0.85f, 1f, 0.02f);
    }

    public void PlayWarpBlink()
    {
        PlayOneShot(warpBlinkClip, 0.88f, 1f, 0.05f);
    }

    public void PlayWarpMark()
    {
        float pitch = 1f + (warp != null ? Mathf.Min(warp.markedCount, 5) * 0.06f : 0f);
        PlayOneShot(warpMarkClip, 0.88f, pitch, 0.02f);
    }

    public void PlayWarpExecutionZip()
    {
        PlayOneShot(warpExecZipClip, 0.88f, 1f, 0.06f);
    }

    public void PlayWarpExecutionStrike()
    {
        PlayOneShot(warpExecSlashClip, 1f, 1f, 0.04f);
    }

    public void PlayAbsorbComplete()
    {
        PlayOneShot(absorbCompleteClip, 0.9f, 1f, 0.03f);
    }

    public void PlayAbilityUnlock()
    {
        PlayOneShot(abilityUnlockClip, 1f, 1f, 0f);
    }

    void OnWeaponHit(IDamageable victim, bool wasCritical) => PlayAttackHit(wasCritical);
    void OnElementAbsorbed(Element element, int amount) => PlayAbsorbComplete();
    void OnAbilityUnlocked(Element element) => PlayAbilityUnlock();

#if UNITY_EDITOR
    void Reset() => EditorAssignClips();
    void OnValidate() => EditorAssignClips();

    public bool EditorAssignClips()
    {
        bool changed = false;
        changed |= LoadArray(ref runFootsteps, new[]
        {
            "Assets/Audio/Player/Player_Footstep_Run_1.wav",
            "Assets/Audio/Player/Player_Footstep_Run_2.wav",
            "Assets/Audio/Player/Player_Footstep_Run_3.wav"
        });
        changed |= LoadArray(ref crouchFootsteps, new[]
        {
            "Assets/Audio/Player/Player_Footstep_Crouch_1.wav",
            "Assets/Audio/Player/Player_Footstep_Crouch_2.wav"
        });
        changed |= LoadClip(ref jumpClip,           "Assets/Audio/Player/Player_Jump.wav");
        changed |= LoadClip(ref softLandClip,       "Assets/Audio/Player/Player_Land_Soft.wav");
        changed |= LoadClip(ref hardLandClip,       "Assets/Audio/Player/Player_Land_Hard.wav");
        changed |= LoadClip(ref airDashClip,        "Assets/Audio/Player/Player_Dash_Air.wav");
        changed |= LoadClip(ref rollClip,           "Assets/Audio/Player/Player_Roll.wav");
        changed |= LoadClip(ref slideLoopClip,      "Assets/Audio/Player/Player_Slide_Loop.wav");
        changed |= LoadClip(ref wallJumpClip,       "Assets/Audio/Player/Player_WallJump.wav");
        changed |= LoadClip(ref dashJumpClip,       "Assets/Audio/Player/Player_DashJump.wav");

        changed |= LoadClip(ref attack1SwingClip,   "Assets/Audio/Player/Player_Attack1_Swing.wav");
        changed |= LoadClip(ref attack2SwingClip,   "Assets/Audio/Player/Player_Attack2_Swing.wav");
        changed |= LoadClip(ref attackHitClip,      "Assets/Audio/Player/Player_Attack_Hit.wav");
        changed |= LoadClip(ref attackCritClip,     "Assets/Audio/Player/Player_Attack_Crit.wav");
        changed |= LoadClip(ref hurtClip,           "Assets/Audio/Player/Player_Hurt.wav");
        changed |= LoadClip(ref deathClip,          "Assets/Audio/Player/Player_Death.wav");

        changed |= LoadClip(ref warpEnterClip,      "Assets/Audio/Player/Player_TimeWarp_Enter.wav");
        changed |= LoadClip(ref warpLoopClip,       "Assets/Audio/Player/Player_TimeWarp_Loop.wav");
        changed |= LoadClip(ref warpExitClip,       "Assets/Audio/Player/Player_TimeWarp_Exit.wav");
        changed |= LoadClip(ref warpBlinkClip,      "Assets/Audio/Player/Player_TimeWarp_Blink.wav");
        changed |= LoadClip(ref warpMarkClip,       "Assets/Audio/Player/Player_TimeWarp_Mark.wav");
        changed |= LoadClip(ref warpExecZipClip,    "Assets/Audio/Player/Player_TimeWarp_ExecZip.wav");
        changed |= LoadClip(ref warpExecSlashClip,  "Assets/Audio/Player/Player_TimeWarp_ExecSlash.wav");
        changed |= LoadClip(ref absorbLoopClip,     "Assets/Audio/Player/Player_Absorb_Loop.wav");
        changed |= LoadClip(ref absorbCompleteClip, "Assets/Audio/Player/Player_Absorb_Complete.wav");
        changed |= LoadClip(ref abilityUnlockClip,  "Assets/Audio/Player/Player_Ability_Unlock.wav");
        return changed;
    }

    static bool LoadClip(ref AudioClip slot, string path)
    {
        if (slot != null) return false;
        var loaded = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (loaded == null) return false;
        slot = loaded;
        return true;
    }

    static bool LoadArray(ref AudioClip[] arr, string[] paths)
    {
        bool needsLoad = arr == null || arr.Length != paths.Length;
        if (!needsLoad)
        {
            for (int i = 0; i < arr.Length; i++)
                if (arr[i] == null) { needsLoad = true; break; }
        }
        if (!needsLoad) return false;

        var result = new AudioClip[paths.Length];
        bool anyLoaded = false;
        for (int i = 0; i < paths.Length; i++)
        {
            result[i] = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(paths[i]);
            if (result[i] != null) anyLoaded = true;
        }
        if (!anyLoaded) return false;
        arr = result;
        return true;
    }

    [UnityEditor.InitializeOnLoadMethod]
    static void AutoAttachInEditor()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;

            var players = FindObjectsByType<PlayerController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            bool sceneDirty = false;
            foreach (var pc in players)
            {
                if (pc == null) continue;
                var go = pc.gameObject;
                if (go.GetComponent<AudioSource>() == null)
                {
                    var src = go.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    sceneDirty = true;
                }
                var pa = go.GetComponent<PlayerAudio>();
                if (pa == null)
                {
                    pa = go.AddComponent<PlayerAudio>();
                    sceneDirty = true;
                }
                if (pa.EditorAssignClips())
                {
                    UnityEditor.EditorUtility.SetDirty(pa);
                    sceneDirty = true;
                }
            }
            if (sceneDirty)
            {
                UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
                UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
            }
        };
    }
#endif
}
