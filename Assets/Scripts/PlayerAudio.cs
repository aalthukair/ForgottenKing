using UnityEngine;

/// <summary>
/// Complete sound component for the Player GameObject.
/// Covers locomotion (footsteps, jump, soft/hard landing, air dash, ground roll, slide skid,
/// wall jump, dash-jump), combat (Attack 1 & 2 swings, hit connect, backstab crit, hurt, death),
/// and special abilities (Time Warp enter/loop/exit/blink/mark/execution, Element Siphon
/// channeling loop, absorb completion, and ability unlock).
///
/// Any AudioClip slot left empty (None) in the Inspector will simply stay silent.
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
    Animator anim;
    Rigidbody rb;

    AudioSource primarySource;
    readonly AudioSource[] voicePool = new AudioSource[4];
    int voiceCursor;

    AudioSource slideLoopSource;
    AudioSource warpLoopSource;
    AudioSource absorbLoopSource;

    int lastStepHalf = -1;
    int lastFootstepIdx = -1;

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        combat = GetComponent<PlayerCombat>();
        warp = GetComponent<TimeWarp>();
        absorber = GetComponent<ElementAbsorber>();
        anim = GetComponentInChildren<Animator>();
        rb = GetComponent<Rigidbody>();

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

    float EffectiveVolume => masterVolume * GameSettings.SfxVolume;

    void Update()
    {
        float udt = Time.unscaledDeltaTime;
        bool paused = TimeController.Instance != null && TimeController.Instance.IsPaused;
        bool dead = paused || (combat != null && combat.IsDead);

        TickFootsteps(udt, dead);
        TickSlideLoop(udt, dead);
        TickWarpLoop(udt, dead);
        TickAbsorbLoop(udt, dead);
    }

    void TickFootsteps(float udt, bool dead)
    {
        if (dead || controller == null || rb == null || anim == null || !controller.IsGrounded || controller.IsAttacking)
        {
            lastStepHalf = -1;
            return;
        }

        var st = controller.state;
        if (st != PlayerController.MoveState.Run && st != PlayerController.MoveState.CrouchWalk)
        {
            lastStepHalf = -1;
            return;
        }

        if (Mathf.Abs(rb.linearVelocity.x) < 1.0f)
        {
            lastStepHalf = -1;
            return;
        }

        var animState = anim.GetCurrentAnimatorStateInfo(0);
        bool crouching = st == PlayerController.MoveState.CrouchWalk;
        if (!animState.IsName(crouching ? "CrouchWalk" : "Run"))
        {
            lastStepHalf = -1;
            return;
        }

        // Sync footsteps to the two strides of the Run / CrouchWalk animation cycle.
        float phase = Mathf.Repeat(animState.normalizedTime, 1f);
        int stepHalf = (phase >= 0.10f && phase < 0.60f) ? 0 : 1;
        if (stepHalf != lastStepHalf)
        {
            lastStepHalf = stepHalf;
            PlayFootstep(crouching);
        }
    }

    void TickSlideLoop(float udt, bool dead)
    {
        if (slideLoopSource == null) return;

        bool sliding = !dead && slideLoopClip != null && controller != null && controller.IsGrounded &&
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
                EffectiveVolume * 0.65f * Mathf.Lerp(0.3f, 1f, speedFactor), udt * 8f);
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

        bool slowing = !dead && warpLoopClip != null && warp != null && warp.IsSlowing;
        if (slowing)
        {
            if (!warpLoopSource.isPlaying)
            {
                warpLoopSource.clip = warpLoopClip;
                warpLoopSource.Play();
            }
            warpLoopSource.volume = Mathf.MoveTowards(warpLoopSource.volume, EffectiveVolume * 0.65f, udt * 5f);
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

        bool channeling = !dead && absorbLoopClip != null && absorber != null && absorber.holdProgress > 0.005f;
        if (channeling)
        {
            if (!absorbLoopSource.isPlaying)
            {
                absorbLoopSource.clip = absorbLoopClip;
                absorbLoopSource.Play();
            }
            float progress = Mathf.Clamp01(absorber.holdProgress / Mathf.Max(absorber.holdTime, 0.05f));
            absorbLoopSource.volume = EffectiveVolume * Mathf.Lerp(0.35f, 0.85f, progress);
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
        src.PlayOneShot(clip, EffectiveVolume * volumeScale);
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
}
