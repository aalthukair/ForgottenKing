using UnityEngine;

/// <summary>
/// Complete sound component for the Enemy GameObject (Soldier / Martial Hero).
/// Covers patrol footsteps, marked state ember crackling loop, attack 1 & 2 swings with
/// exertion grunts, weapon connect impacts, taking hits, death cry & collapse, corpse ash
/// decay during the absorb window, and corpse vaporization/dispersal.
///
/// Auto-populates any unassigned AudioClip slots via ProceduralSFX at runtime.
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
    Rigidbody rb;

    AudioSource oneShotSource;
    AudioSource secondVoiceSource;
    bool toggleVoice;
    AudioSource markedLoopSource;
    AudioSource decayLoopSource;

    float stepTimer;
    int lastStepIdx = -1;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();

        EnsureClips();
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

    void EnsureClips()
    {
        if (footstepClips == null || footstepClips.Length == 0 || footstepClips[0] == null)
        {
            footstepClips = new[]
            {
                ProceduralSFX.CreateClip("Enemy_Footstep_1", ProceduralSFX.EnemyFootstep(0)),
                ProceduralSFX.CreateClip("Enemy_Footstep_2", ProceduralSFX.EnemyFootstep(1))
            };
        }
        if (markedLoopClip == null)   markedLoopClip   = ProceduralSFX.CreateClip("Enemy_Marked_Loop", ProceduralSFX.EnemyMarkedLoop());
        if (attack1SwingClip == null) attack1SwingClip = ProceduralSFX.CreateClip("Enemy_Attack1_Swing", ProceduralSFX.EnemyAttackSwing(0));
        if (attack2SwingClip == null) attack2SwingClip = ProceduralSFX.CreateClip("Enemy_Attack2_Swing", ProceduralSFX.EnemyAttackSwing(1));
        if (weaponHitClip == null)    weaponHitClip    = ProceduralSFX.CreateClip("Enemy_Weapon_Hit", ProceduralSFX.EnemyWeaponHit());
        if (takeHitClip == null)      takeHitClip      = ProceduralSFX.CreateClip("Enemy_TakeHit", ProceduralSFX.EnemyTakeHit());
        if (deathClip == null)        deathClip        = ProceduralSFX.CreateClip("Enemy_Death", ProceduralSFX.EnemyDeath());
        if (ashDecayLoopClip == null) ashDecayLoopClip = ProceduralSFX.CreateClip("Enemy_AshDecay_Loop", ProceduralSFX.EnemyAshDecayLoop());
        if (vaporizeClip == null)     vaporizeClip     = ProceduralSFX.CreateClip("Enemy_Vaporize", ProceduralSFX.EnemyVaporize());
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

    void Update()
    {
        if (enemy == null) return;
        float udt = Time.unscaledDeltaTime;

        TickFootsteps();
        TickMarkedLoop(udt);
        TickAshDecayLoop(udt);
    }

    void TickFootsteps()
    {
        if (enemy.IsDead || enemy.IsStunned || rb == null)
        {
            stepTimer = 0.05f;
            return;
        }

        float vx = Mathf.Abs(rb.linearVelocity.x);
        if (vx < 0.75f)
        {
            stepTimer = 0.05f;
            return;
        }

        float speedRatio = Mathf.Clamp(vx / 6f, 0.6f, 1.5f);
        stepTimer -= Time.deltaTime * speedRatio;
        if (stepTimer <= 0f)
        {
            stepTimer = stepInterval;
            PlayFootstep();
        }
    }

    void TickMarkedLoop(float udt)
    {
        if (markedLoopSource == null) return;

        bool active = !enemy.IsDead && enemy.marked;
        if (active)
        {
            if (!markedLoopSource.isPlaying)
            {
                markedLoopSource.clip = markedLoopClip;
                markedLoopSource.Play();
            }
            markedLoopSource.volume = Mathf.MoveTowards(markedLoopSource.volume, masterVolume * 0.55f, udt * 6f);
        }
        else if (markedLoopSource.isPlaying)
        {
            markedLoopSource.volume = Mathf.MoveTowards(markedLoopSource.volume, 0f, udt * 8f);
            if (markedLoopSource.volume <= 0.005f) markedLoopSource.Stop();
        }
    }

    void TickAshDecayLoop(float udt)
    {
        if (decayLoopSource == null) return;

        bool decaying = enemy.CanAbsorb;
        if (decaying)
        {
            if (!decayLoopSource.isPlaying)
            {
                decayLoopSource.clip = ashDecayLoopClip;
                decayLoopSource.Play();
            }
            float rem = Mathf.Clamp01(enemy.AbsorbTimeRemaining / Mathf.Max(enemy.absorbWindow, 0.1f));
            float targetVol = masterVolume * 0.5f * Mathf.Sin(rem * Mathf.PI);
            decayLoopSource.volume = Mathf.MoveTowards(decayLoopSource.volume, Mathf.Max(0.12f * masterVolume, targetVol), udt * 4f);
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
        src.PlayOneShot(clip, masterVolume * volumeScale);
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
        src.PlayOneShot(vaporizeClip, masterVolume * 0.85f);
        Destroy(temp, vaporizeClip.length + 0.1f);
    }

    void OnWeaponHit(IDamageable victim, bool wasCritical) => PlayWeaponHit();

#if UNITY_EDITOR
    void Reset() => EditorAssignClips();
    void OnValidate() => EditorAssignClips();

    public bool EditorAssignClips()
    {
        bool changed = false;
        changed |= LoadArray(ref footstepClips, new[]
        {
            "Assets/Audio/Enemy/Enemy_Footstep_1.wav",
            "Assets/Audio/Enemy/Enemy_Footstep_2.wav"
        });
        changed |= LoadClip(ref markedLoopClip,   "Assets/Audio/Enemy/Enemy_Marked_Loop.wav");
        changed |= LoadClip(ref attack1SwingClip, "Assets/Audio/Enemy/Enemy_Attack1_Swing.wav");
        changed |= LoadClip(ref attack2SwingClip, "Assets/Audio/Enemy/Enemy_Attack2_Swing.wav");
        changed |= LoadClip(ref weaponHitClip,    "Assets/Audio/Enemy/Enemy_Weapon_Hit.wav");
        changed |= LoadClip(ref takeHitClip,      "Assets/Audio/Enemy/Enemy_TakeHit.wav");
        changed |= LoadClip(ref deathClip,        "Assets/Audio/Enemy/Enemy_Death.wav");
        changed |= LoadClip(ref ashDecayLoopClip, "Assets/Audio/Enemy/Enemy_AshDecay_Loop.wav");
        changed |= LoadClip(ref vaporizeClip,     "Assets/Audio/Enemy/Enemy_Vaporize.wav");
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

            // 1. Ensure Enemy.prefab has AudioSource + EnemyAudio with all clips assigned
            const string prefabPath = "Assets/Sprites/Martial Hero/Enemy.prefab";
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null)
            {
                bool prefabChanged = false;
                if (prefab.GetComponent<AudioSource>() == null)
                {
                    var src = prefab.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.spatialBlend = 0.6f;
                    prefabChanged = true;
                }
                var ea = prefab.GetComponent<EnemyAudio>();
                if (ea == null)
                {
                    ea = prefab.AddComponent<EnemyAudio>();
                    prefabChanged = true;
                }
                if (ea.EditorAssignClips())
                    prefabChanged = true;

                if (prefabChanged)
                {
                    UnityEditor.EditorUtility.SetDirty(prefab);
                    UnityEditor.PrefabUtility.SavePrefabAsset(prefab);
                }
            }

            // 2. Ensure all Enemy instances in the currently open scene also have AudioSource + EnemyAudio
            var enemies = FindObjectsByType<Enemy>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            bool sceneDirty = false;
            foreach (var e in enemies)
            {
                if (e == null) continue;
                var go = e.gameObject;
                if (go.GetComponent<AudioSource>() == null)
                {
                    var src = go.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.spatialBlend = 0.6f;
                    sceneDirty = true;
                }
                var ea = go.GetComponent<EnemyAudio>();
                if (ea == null)
                {
                    ea = go.AddComponent<EnemyAudio>();
                    sceneDirty = true;
                }
                if (ea.EditorAssignClips())
                {
                    UnityEditor.EditorUtility.SetDirty(ea);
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
