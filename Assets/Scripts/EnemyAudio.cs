using UnityEngine;

/// <summary>
/// Complete sound component for the Enemy GameObject (Soldier / Martial Hero).
/// Covers patrol footsteps, marked state ember crackling loop, attack 1 & 2 swings with
/// exertion grunts, weapon connect impacts, taking hits, death cry & collapse, corpse ash
/// decay during the absorb window, and corpse vaporization/dispersal.
///
/// Any AudioClip slot left empty (None) in the Inspector will simply stay silent.
/// </summary>
[RequireComponent(typeof(Enemy))]
[DisallowMultipleComponent]
public class EnemyAudio : MonoBehaviour
{
    [Header("A. Locomotion & Awareness")]
    public AudioClip[] footstepClips;
    public AudioClip markedLoopClip;

    [Header("B. Attacks & Aggression")]
    public AudioClip attack1SwingClip;
    public AudioClip attack2SwingClip;
    public AudioClip weaponHitClip;

    [Header("C. Reactions & Death")]
    public AudioClip takeHitClip;
    public AudioClip deathClip;
    public AudioClip ashDecayLoopClip;
    public AudioClip vaporizeClip;

    [Header("Spatial & Tuning")]
    [Range(0f, 1f)] public float masterVolume = 0.85f;
    [Range(0f, 1f)] public float spatialBlend = 0.6f;
    public float minDistance = 4f;
    public float maxDistance = 32f;
    public float stepInterval = 0.30f;
    [Range(0f, 0.2f)] public float pitchJitter = 0.07f;

    Enemy enemy;
    EnemyAI enemyAI;
    Animator anim;
    Rigidbody rb;

    AudioSource oneShotSource;
    AudioSource secondVoiceSource;
    bool toggleVoice;
    AudioSource markedLoopSource;
    AudioSource decayLoopSource;

    int lastStepHalf = -1;
    int lastStepIdx = -1;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        enemyAI = GetComponent<EnemyAI>();
        anim = GetComponentInChildren<Animator>();
        rb = GetComponent<Rigidbody>();

        BuildSources();
    }

    void OnEnable()
    {
        if (enemy != null && enemy.attackHitbox != null)
            enemy.attackHitbox.onHit += OnWeaponHit;
    }

    void OnDisable()
    {
        if (enemy != null && enemy.attackHitbox != null)
            enemy.attackHitbox.onHit -= OnWeaponHit;
    }

    void BuildSources()
    {
        oneShotSource = GetComponent<AudioSource>();
        if (oneShotSource == null) oneShotSource = gameObject.AddComponent<AudioSource>();
        ConfigureSource(oneShotSource, false);

        var v2 = new GameObject("EnemyAudio_Voice2");
        v2.transform.SetParent(transform, false);
        secondVoiceSource = v2.AddComponent<AudioSource>();
        ConfigureSource(secondVoiceSource, false);

        markedLoopSource = CreateLoopChild("EnemyAudio_MarkedLoop", markedLoopClip);
        decayLoopSource = CreateLoopChild("EnemyAudio_DecayLoop", ashDecayLoopClip);
    }

    void ConfigureSource(AudioSource src, bool loop)
    {
        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = spatialBlend;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = minDistance;
        src.maxDistance = maxDistance;
    }

    AudioSource CreateLoopChild(string name, AudioClip clip)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        ConfigureSource(src, true);
        src.clip = clip;
        src.volume = 0f;
        return src;
    }

    float EffectiveVolume => masterVolume * GameSettings.SfxVolume;

    void Update()
    {
        if (enemy == null) return;
        float udt = Time.unscaledDeltaTime;
        bool paused = TimeController.Instance != null && TimeController.Instance.IsPaused;

        if (!paused) TickFootsteps();
        TickMarkedLoop(udt, paused);
        TickAshDecayLoop(udt, paused);
    }

    void TickFootsteps()
    {
        if (enemy.IsDead || enemy.IsStunned || enemy.IsAttacking || rb == null || anim == null)
        {
            lastStepHalf = -1;
            return;
        }

        bool grounded = enemyAI == null || enemyAI.IsGrounded;
        if (!grounded || Mathf.Abs(rb.linearVelocity.x) < 0.5f)
        {
            lastStepHalf = -1;
            return;
        }

        var st = anim.GetCurrentAnimatorStateInfo(0);
        if (!st.IsName("Run"))
        {
            lastStepHalf = -1;
            return;
        }

        // Sync footsteps to the two strides of the Run clip (0.8s loop: strides at ~0.10 and ~0.60 phase).
        float phase = Mathf.Repeat(st.normalizedTime, 1f);
        int stepHalf = (phase >= 0.10f && phase < 0.60f) ? 0 : 1;
        if (stepHalf != lastStepHalf)
        {
            lastStepHalf = stepHalf;
            PlayFootstep();
        }
    }

    void TickMarkedLoop(float udt, bool paused)
    {
        if (markedLoopSource == null) return;

        bool active = !paused && !enemy.IsDead && markedLoopClip != null && enemy.marked;
        if (active)
        {
            if (!markedLoopSource.isPlaying)
            {
                markedLoopSource.clip = markedLoopClip;
                markedLoopSource.Play();
            }
            markedLoopSource.volume = Mathf.MoveTowards(markedLoopSource.volume, EffectiveVolume * 0.55f, udt * 6f);
        }
        else if (markedLoopSource.isPlaying)
        {
            markedLoopSource.volume = Mathf.MoveTowards(markedLoopSource.volume, 0f, udt * 8f);
            if (markedLoopSource.volume <= 0.005f) markedLoopSource.Stop();
        }
    }

    void TickAshDecayLoop(float udt, bool paused)
    {
        if (decayLoopSource == null) return;

        bool decaying = !paused && ashDecayLoopClip != null && enemy.CanAbsorb;
        if (decaying)
        {
            if (!decayLoopSource.isPlaying)
            {
                decayLoopSource.clip = ashDecayLoopClip;
                decayLoopSource.Play();
            }
            float rem = Mathf.Clamp01(enemy.AbsorbTimeRemaining / Mathf.Max(enemy.absorbWindow, 0.1f));
            float targetVol = EffectiveVolume * 0.5f * Mathf.Sin(rem * Mathf.PI);
            decayLoopSource.volume = Mathf.MoveTowards(decayLoopSource.volume, Mathf.Max(0.12f * EffectiveVolume, targetVol), udt * 4f);
        }
        else if (decayLoopSource.isPlaying)
        {
            decayLoopSource.volume = Mathf.MoveTowards(decayLoopSource.volume, 0f, udt * 8f);
            if (decayLoopSource.volume <= 0.005f) decayLoopSource.Stop();
        }
    }

    void PlayOneShot(AudioClip clip, float volumeScale = 1f, float basePitch = 1f)
    {
        if (clip == null) return;
        toggleVoice = !toggleVoice;
        var src = toggleVoice ? secondVoiceSource : oneShotSource;
        if (src == null) return;

        src.pitch = Mathf.Clamp(basePitch + Random.Range(-pitchJitter, pitchJitter), 0.5f, 2f);
        src.PlayOneShot(clip, EffectiveVolume * volumeScale);
    }

    // ==================== PUBLIC TRIGGERS ====================

    public void PlayFootstep()
    {
        if (footstepClips == null || footstepClips.Length == 0) return;
        int idx = Random.Range(0, footstepClips.Length);
        if (footstepClips.Length > 1 && idx == lastStepIdx)
            idx = (idx + 1) % footstepClips.Length;
        lastStepIdx = idx;

        PlayOneShot(footstepClips[idx], 0.65f, 1f);
    }

    public void PlayAttackSwing(int attackIndex)
    {
        AudioClip clip = (attackIndex % 2 == 1 && attack2SwingClip != null) ? attack2SwingClip : attack1SwingClip;
        PlayOneShot(clip, 0.88f, 1f);
    }

    public void PlayWeaponHit()
    {
        PlayOneShot(weaponHitClip, 0.95f, 1f);
    }

    public void PlayTakeHit()
    {
        PlayOneShot(takeHitClip, 0.9f, 1f);
    }

    public void PlayDeath()
    {
        if (deathClip == null)
            deathClip = ProceduralSFX.CreateClip("Enemy_Death", ProceduralSFX.EnemyDeath());
        PlayOneShot(deathClip, 1f, 1f);
    }

    /// <summary>
    /// Plays on a detached temporary emitter at the corpse's world position because
    /// Enemy.Disappear() deactivates the Enemy GameObject immediately after.
    /// </summary>
    public void PlayVaporize()
    {
        if (vaporizeClip == null) return;

        var temp = new GameObject("EnemyAudio_VaporizeOneShot");
        temp.transform.position = transform.position;
        var src = temp.AddComponent<AudioSource>();
        ConfigureSource(src, false);
        src.pitch = Random.Range(0.94f, 1.06f);
        src.PlayOneShot(vaporizeClip, EffectiveVolume * 0.85f);
        Destroy(temp, vaporizeClip.length + 0.1f);
    }

    void OnWeaponHit(IDamageable victim, bool wasCritical) => PlayWeaponHit();
}
