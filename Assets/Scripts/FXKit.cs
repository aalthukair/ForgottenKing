using UnityEngine;

/// <summary>
/// One place that owns the game's particles. Three pooled systems cover everything -
/// dust, sparks and embers - and callers vary the emit parameters rather than each effect
/// needing its own prefab. Textures are generated in code, so this needs no art.
///
/// Everything simulates in world space and on unscaled time, so effects keep playing
/// during hitstop and read correctly during a time warp.
/// </summary>
[DefaultExecutionOrder(-60)]
public class FXKit : MonoBehaviour
{
    public static FXKit Instance { get; private set; }

    [Header("Colours")]
    public Color dustColor = new Color(0.68f, 0.66f, 0.62f, 1f);
    public Color shadowColor = new Color(0.16f, 0.14f, 0.22f, 1f);
    public Color sparkColor = new Color(0.85f, 0.93f, 1f, 1f);
    public Color emberColor = new Color(1f, 0.42f, 0.12f, 1f);

    [Header("Scale")]
    [Tooltip("The knight is ~3.7 units tall, so particles are sized against that.")]
    public float worldScale = 1f;

    ParticleSystem dust, sparks, embers;

    void Awake()
    {
        Instance = this;
        dust = Build("FX_Dust", MakeDot(32, 0.55f), false, 600);
        sparks = Build("FX_Sparks", MakeDot(32, 0.15f), true, 400);
        embers = Build("FX_Embers", MakeDot(32, 0.35f), true, 400);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------- construction ----------

    /// <summary>Soft radial dot. `core` controls how hard the centre is.</summary>
    static Texture2D MakeDot(int size, float core)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
            float a = Mathf.Clamp01(1f - Mathf.SmoothStep(core, 1f, d));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        return tex;
    }

    ParticleSystem Build(string name, Texture2D tex, bool additive, int capacity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();

        var main = ps.main;
        // Looping with emission disabled: the system runs forever emitting nothing of its
        // own, which is what lets explicit Emit() calls simulate. A stopped system silently
        // swallows them.
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = true;          // keep playing through hitstop
        main.maxParticles = capacity;
        main.startLifetime = 0.5f;
        main.startSpeed = 0f;
        main.startSize = 0.2f;
        main.gravityModifier = 0f;

        var emission = ps.emission;
        emission.enabled = false;             // everything is emitted explicitly

        var shape = ps.shape;
        shape.enabled = false;

        var colorOverLife = ps.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.55f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(grad);

        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
        mat.mainTexture = tex;
        if (additive)
        {
            // Additive reads as light (sparks, embers); alpha reads as matter (dust).
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 1f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.renderQueue = 3000;
        }
        renderer.material = mat;
        renderer.sortingOrder = 40;
        renderer.alignment = ParticleSystemRenderSpace.View;
        ps.Play();
        return ps;
    }

    static Sprite markerSprite;

    /// <summary>Small downward chevron used to tag a marked enemy. Generated, not imported.</summary>
    public static Sprite MarkerSprite
    {
        get
        {
            if (markerSprite != null) return markerSprite;
            const int S = 24;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = (x + 0.5f) / S, v = (y + 0.5f) / S;
                float dx = Mathf.Abs(u - 0.5f) * 2f;
                // chevron: filled where the row is wide enough, hollowed in the middle
                bool outer = v > dx * 0.85f && v < 0.95f;
                bool inner = v > dx * 0.85f + 0.26f && v < 0.72f;
                float a = outer && !inner ? 1f : 0f;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            markerSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
            markerSprite.hideFlags = HideFlags.DontSave;
            return markerSprite;
        }
    }

    // ---------- emit helpers ----------

    void Burst(ParticleSystem ps, Vector3 pos, Color col, int count,
               float speed, float spread, Vector3 bias, float size, float life, float gravity)
    {
        if (ps == null) return;
        var main = ps.main;
        main.gravityModifier = gravity;

        for (int i = 0; i < count; i++)
        {
            Vector3 dir = (Random.insideUnitSphere * spread + bias).normalized;
            dir.z *= 0.15f;                   // keep the spray near the gameplay plane
            var ep = new ParticleSystem.EmitParams
            {
                position = pos + Random.insideUnitSphere * 0.15f * worldScale,
                velocity = dir * speed * Random.Range(0.6f, 1.4f),
                startColor = col,
                startSize = size * Random.Range(0.6f, 1.35f) * worldScale,
                startLifetime = life * Random.Range(0.7f, 1.3f)
            };
            ps.Emit(ep, 1);
        }
    }

    // ---------- public effects ----------

    public static void RunDust(Vector3 feet, int dir)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.dust, feet, Instance.dustColor, 2,
                       2.2f, 0.5f, new Vector3(-dir * 0.8f, 0.7f, 0f), 0.30f, 0.42f, -0.4f);
    }

    public static void JumpPuff(Vector3 feet)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.dust, feet, Instance.dustColor, 14,
                       4.0f, 1f, new Vector3(0f, -0.25f, 0f), 0.38f, 0.5f, -0.5f);
    }

    public static void LandPuff(Vector3 feet, float strength)
    {
        if (Instance == null) return;
        int n = Mathf.Clamp(Mathf.RoundToInt(6f + strength * 1.2f), 6, 28);
        Instance.Burst(Instance.dust, feet, Instance.dustColor, n,
                       3.2f + strength * 0.25f, 1f, new Vector3(0f, 0.15f, 0f), 0.42f, 0.55f, -0.3f);
    }

    public static void Swipe(Vector3 at, int dir)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.sparks, at, Instance.sparkColor, 16,
                       9f, 0.55f, new Vector3(dir * 1.6f, 0.15f, 0f), 0.30f, 0.17f, 0f);
    }

    public static void Blink(Vector3 from, Vector3 to)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.dust, from, Instance.shadowColor, 16,
                       2.0f, 1f, Vector3.up * 0.3f, 0.5f, 0.42f, -0.2f);
        int steps = 7;
        for (int i = 1; i < steps; i++)
        {
            Vector3 p = Vector3.Lerp(from, to, i / (float)steps);
            Instance.Burst(Instance.dust, p, Instance.shadowColor, 2, 0.6f, 1f, Vector3.up, 0.42f, 0.3f, 0f);
        }
        Instance.Burst(Instance.sparks, to, Instance.sparkColor, 12,
                       6f, 1f, Vector3.zero, 0.26f, 0.22f, 0f);
    }

    public static void DeathDust(Vector3 centre, float size)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.dust, centre, Instance.dustColor, 40,
                       2.6f, 1f, Vector3.up * 0.35f, 0.55f * size, 1.1f, -0.25f);
        Instance.Burst(Instance.sparks, centre, Instance.sparkColor, 10,
                       5f, 1f, Vector3.up * 0.5f, 0.22f, 0.4f, 0f);
    }

    public static void Embers(Vector3 centre, float radius)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.embers, centre + Random.insideUnitSphere * radius * 0.5f,
                       Instance.emberColor, 1, 1.4f, 0.4f, Vector3.up, 0.22f, 0.7f, -0.35f);
    }

    public static void CritBurst(Vector3 centre)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.sparks, centre, Instance.sparkColor, 26,
                       11f, 1f, Vector3.zero, 0.32f, 0.3f, 0f);
        Instance.Burst(Instance.embers, centre, Instance.emberColor, 14,
                       7f, 1f, Vector3.up * 0.3f, 0.28f, 0.5f, -0.4f);
    }

    /// <summary>Crimson radial pulse emitted when an enemy begins an attack.</summary>
    public static void EnemyAttackPulse(Vector3 centre, Color color)
    {
        if (Instance == null) return;
        Color bright = new Color(1f, 0.15f, 0.15f, 1f);
        Color core = new Color(1f, 0.35f, 0.25f, 1f);
        Instance.Burst(Instance.sparks, centre, bright, 30,
                       8.5f, 1f, Vector3.zero, 0.46f, 0.30f, 0f);
        Instance.Burst(Instance.embers, centre, core, 18,
                       5.0f, 1f, Vector3.up * 0.15f, 0.52f, 0.34f, 0f);
    }
}
