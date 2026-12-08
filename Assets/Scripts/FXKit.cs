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

    [Header("Sprite Strips")]
    [Tooltip("SmokeFX Lite SpriteSheet 1A-12 - the running kick-up.")]
    public Sprite[] walkSmokeFrames;
    [Tooltip("SmokeFX Lite SpriteSheet 1A-1 - the dash / roll burst.")]
    public Sprite[] dashSmokeFrames;
    [Tooltip("DUST/Landing FX052_01..04 - the landing impact.")]
    public Sprite[] landFrames;
    [Tooltip("spr_effect_sparkle_little_strip3 - the enemy attack glimmer.")]
    public Sprite[] sparkleFrames;
    [Tooltip("burst_splatter_001_large_red - sprayed when an enemy dies.")]
    public Sprite[] deathSplatterFrames;
    public float deathSplatterSize = 5.5f;
    public float deathSplatterFps = 20f;

    [Header("Element Motes")]
    [Tooltip("Upward rod length. Stretch billboards elongate along velocity.")]
    public float moteLength = 5.5f;
    public float moteRiseSpeed = 3.2f;
    public float moteSize = 0.16f;
    public float moteLife = 1.1f;
    [Tooltip("Multiplier pushing mote colour above 1 so bloom catches it.")]
    public float moteHdrBoost = 2.2f;

    [Header("Absorb Stream")]
    public float orbTravelTime = 0.55f;
    public float orbSizeMin = 0.25f;
    public float orbSizeMax = 0.7f;
    [Tooltip("Multiplier pushing orb colour above 1 so bloom catches it.")]
    public float orbHdrBoost = 2.0f;
    public int orbPoolSize = 48;

    [Header("Smoke Look")]
    [Tooltip("Tint for all the smoke strips. White keeps the art as drawn.")]
    public Color smokeTint = Color.white;
    public float walkSmokeSize = 3.3f;
    public float walkSmokeFps = 22f;
    public float walkSmokeRise = 0f;
    public float dashSmokeSize = 8f;
    public float dashSmokeFps = 20f;
    public float dashSmokeRise = 0.3f;
    public float landSizeMin = 2.0f;
    public float landSizeMax = 4.2f;
    public float landFps = 16f;
    public float landRise = 0.2f;
    [Tooltip("How many sprite effects can play at once.")]
    public int spritePoolSize = 24;

    [Header("Blink Trail")]
    [Tooltip("How far each shard stretches along its own travel.")]
    public float blinkShardLength = 3.2f;
    [Tooltip("Shards dropped along the blink path.")]
    public int blinkShardsPerStep = 3;
    [Tooltip("Sample points between the two ends of the blink.")]
    public int blinkSteps = 10;
    public float blinkShardSize = 0.22f;
    public float blinkShardLife = 0.26f;
    public Color blinkShardColor = new Color(0.72f, 0.52f, 1f, 1f);
    [Tooltip("Height of the streak relative to the blink endpoints. The player's sprite " +
             "pivot is its centre, so 0 runs the trail straight through the body.")]
    public float blinkTrailHeight = 0.15f;
    [Tooltip("Vertical spread of the shards around the trail line.")]
    public float blinkTrailSpread = 1.1f;

    [Header("Ghost (blink afterimage)")]
    [Tooltip("How many afterimages can fade at once.")]
    public int ghostPoolSize = 6;
    [Tooltip("Starting opacity of the smoky double left behind.")]
    [Range(0f, 1f)] public float ghostAlpha = 0.34f;
    [Tooltip("Seconds for the afterimage to dust away.")]
    public float ghostFade = 0.42f;
    public Color ghostTint = new Color(0.46f, 0.38f, 0.66f, 1f);
    [Tooltip("How far the afterimage drifts up as it dissolves.")]
    public float ghostRise = 0.5f;
    [Tooltip("Smoke puffs released while the afterimage dissolves.")]
    public int ghostSmokePuffs = 10;

    [Header("Hit Impact - instant spray")]
    [Tooltip("Fast bright specks that sell the moment of contact and vanish.")]
    public int hitSparkCount = 10;
    public float hitSparkSpeed = 12f;
    public float hitSparkSize = 0.2f;
    [Tooltip("Short on purpose - this layer is the hit registering, not the aftermath.")]
    public float hitSparkLife = 0.16f;

    [Header("Hit Impact - falling debris")]
    [Tooltip("Chunks thrown off the body in the enemy's element colour. These arc, " +
             "land behind the enemy and fade out.")]
    public int hitDebrisCount = 12;
    public float hitDebrisSpeed = 7f;
    [Tooltip("Noticeably chunkier than the specks, so the hit reads clearly.")]
    public float hitDebrisSize = 0.5f;
    [Tooltip("Long enough to arc, hit the floor and settle before fading.")]
    public float hitDebrisLife = 1.15f;
    [Tooltip("How hard the debris is pulled down. Higher lands it sooner.")]
    public float hitDebrisGravity = 1.6f;
    [Tooltip("How far behind the enemy the spray is thrown, relative to upward kick.")]
    public float hitDebrisBackBias = 1.7f;

    [Header("Hit Impact - flash")]
    [Tooltip("Size of the soft flash at the contact point.")]
    public float hitFlashSize = 1.9f;
    [Tooltip("Seconds the contact flash is visible. A few frames only.")]
    public float hitFlashLife = 0.085f;
    [Range(0f, 1f)] public float hitFlashAlpha = 0.6f;

    [Header("Slide Dust")]
    public int slideDustCount = 5;
    public float slideDustSize = 0.42f;
    public float slideDustLife = 0.42f;
    [Range(0f, 1f)] public float slideDustAlpha = 0.42f;
    public float slideDustSpeed = 2.4f;
    public float slideDustRise = -1f;

    [Header("Scale")]
    [Tooltip("The knight is ~3.7 units tall, so particles are sized against that.")]
    public float worldScale = 1f;

    ParticleSystem dust, sparks, embers, motes, shards;

    void Awake()
    {
        Instance = this;
        dust = Build("FX_Dust", MakeDot(32, 0.55f), false, 600);
        sparks = Build("FX_Sparks", MakeDot(32, 0.15f), true, 400);
        embers = Build("FX_Embers", MakeDot(32, 0.95f), true, 400);

        // Dust is matter, so it should land on the floor rather than sink through it.
        EnableWorldCollision(dust, 0.45f, 0.35f);
        // Hit debris rides the ember system and has to come to rest on the floor, so it
        // loses most of its speed on contact and barely bounces.
        EnableWorldCollision(embers, 0.75f, 0.12f);
        // The shared curves shrink and fade a particle almost immediately, which is right
        // for a 0.2s spark but leaves second-long debris invisible by the time it lands.
        // Embers hold their size and opacity until near the end, then go.
        HoldThenFade(embers);
        BuildSpritePool(Mathf.Max(8, spritePoolSize));
        BuildOrbPool(Mathf.Max(8, orbPoolSize));

        // Element motes: stretched billboards so each particle draws as a long rod along
        // its own velocity. Rising straight up turns them into vertical shafts of light.
        motes = Build("FX_Motes", MakeDot(32, 0.08f), true, 600);
        var moteRenderer = motes.GetComponent<ParticleSystemRenderer>();
        moteRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        moteRenderer.lengthScale = moteLength;
        moteRenderer.velocityScale = 0f;
        moteRenderer.cameraVelocityScale = 0f;
        moteRenderer.sortingOrder = 44;

        // Blink shards: four-pointed slivers, stretched along travel. These draw the
        // streak the teleport leaves behind.
        shards = Build("FX_Shards", MakeShard(48), true, 400);
        var shardRenderer = shards.GetComponent<ParticleSystemRenderer>();
        shardRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        shardRenderer.lengthScale = blinkShardLength;
        shardRenderer.velocityScale = 0f;
        shardRenderer.cameraVelocityScale = 0f;
        shardRenderer.sortingOrder = 45;

        BuildGhostPool(Mathf.Max(4, ghostPoolSize));
    }

    /// <summary>
    /// Turns on the built-in collision module so particles bounce off level geometry
    /// instead of passing through it. Ground (6) and Wall (7) only - characters are
    /// deliberately excluded so dust never reacts to bodies.
    /// </summary>
    /// <summary>
    /// Keeps a particle at near full size and opacity for most of its life, then drops
    /// it off at the end. Long-lived debris needs this; the default curves fade out far
    /// too early for anything meant to travel and land before it disappears.
    /// </summary>
    static void HoldThenFade(ParticleSystem ps)
    {
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        var sizeCurve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.70f, 0.92f),
            new Keyframe(1f, 0.45f));
        size.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.72f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(grad);
    }

    static void EnableWorldCollision(ParticleSystem ps, float dampen, float bounce)
    {
        var col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.collidesWith = (1 << 6) | (1 << 7);
        col.dampen = dampen;
        col.bounce = bounce;
        col.lifetimeLoss = 0.12f;
        // High is the only quality that raycasts per particle against real colliders.
        // Medium and Low approximate the world with a few cached planes and miss the
        // floor entirely here, which let every piece of debris fall straight through.
        col.quality = ParticleSystemCollisionQuality.High;
        col.enableDynamicColliders = false;
        col.maxCollisionShapes = 64;
        // Keep the collision radius at full size: shrinking it lets fast debris slip
        // between frames and fall through the floor.
        col.radiusScale = 1f;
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
            float t = Mathf.Clamp01((d - core) / Mathf.Max(1f - core, 1e-5f));
            float a = 1f - t * t * (3f - 2f * t);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        return tex;
    }

    /// <summary>
    /// A four-pointed sliver - bright core, points tapering along both axes. Stretched
    /// along travel it reads as a shard of displaced air rather than a round puff.
    /// </summary>
    static Texture2D MakeShard(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = Mathf.Abs(x + 0.5f - c) / c;
            float dy = Mathf.Abs(y + 0.5f - c) / c;
            // Astroid-ish falloff: sharp points on both axes, hollow in the diagonals.
            float d = Mathf.Pow(dx, 0.62f) + Mathf.Pow(dy, 0.62f);
            float a = Mathf.Clamp01(1f - d);
            a = a * a;                        // tighten the core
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

        // A material built in code from "Universal Render Pipeline/Particles/Unlit"
        // never sampled its _BaseMap - that shader expects the setup its material
        // inspector performs - so every generated particle drew as a plain white quad.
        // These two shaders sample _MainTex directly and work from a bare constructor.
        // Additive reads as light (sparks, embers); alpha reads as matter (dust).
        Shader shader = additive
            ? (Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Mobile/Particles/Additive"))
            : null;
        if (shader == null) shader = Shader.Find("Sprites/Default");

        var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
        mat.mainTexture = tex;
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        // The legacy additive shader multiplies by _TintColor on top of the particle's
        // own colour, so it has to be white or every effect comes out dimmed.
        if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        if (additive) mat.renderQueue = 3000;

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

    // ---------- sprite-animation effects ----------
    //
    // Run/dash/land and the enemy attack glimmer use authored sprite strips rather than
    // the generated dot particles. A pooled one-shot sprite player keeps that simple:
    // each puff is one short animation rather than a particle system per effect.

    class SpriteFx
    {
        public GameObject go;
        public SpriteRenderer sr;
        public Sprite[] frames;
        public float fps, t;
        public bool busy, fade;
        public Color tint;
    }

    SpriteFx[] spritePool;

    void BuildSpritePool(int count)
    {
        spritePool = new SpriteFx[count];
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("FX_Sprite_" + i);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 42;
            go.SetActive(false);
            spritePool[i] = new SpriteFx { go = go, sr = sr };
        }
    }

    /// <summary>Play a sprite strip once at a world position.</summary>
    void PlaySprite(Sprite[] frames, Vector3 pos, float worldSize, Color tint,
                    float fps, bool flipX = false, bool fade = true, float rotation = 0f)
    {
        // frames[0] == null also catches sprites whose asset was deleted (Unity fake-null),
        // which would otherwise throw MissingReferenceException on .bounds below.
        if (frames == null || frames.Length == 0 || frames[0] == null || spritePool == null) return;

        SpriteFx fx = null;
        for (int i = 0; i < spritePool.Length; i++)
            if (!spritePool[i].busy) { fx = spritePool[i]; break; }
        if (fx == null) fx = spritePool[0];

        fx.busy = true;
        fx.t = 0f;
        fx.frames = frames;
        fx.fps = fps;
        fx.tint = tint;
        fx.fade = fade;
        fx.sr.sprite = frames[0];
        fx.sr.color = tint;
        fx.sr.flipX = flipX;

        // Frames are authored at wildly different pixel sizes, so scale by the sprite's
        // own world height to make `worldSize` mean the same thing for every strip.
        float native = Mathf.Max(0.0001f, frames[0].bounds.size.y);
        float k = worldSize / native;
        fx.go.transform.position = new Vector3(pos.x, pos.y, pos.z - 0.35f);
        fx.go.transform.rotation = Quaternion.Euler(0f, 0f, rotation);
        fx.go.transform.localScale = new Vector3(k, k, 1f);
        fx.go.SetActive(true);
    }

    void UpdateSpritePool()
    {
        if (spritePool == null) return;
        float dt = Time.unscaledDeltaTime;

        for (int i = 0; i < spritePool.Length; i++)
        {
            var fx = spritePool[i];
            if (!fx.busy) continue;

            fx.t += dt * fx.fps;
            int frame = Mathf.FloorToInt(fx.t);
            if (frame >= fx.frames.Length)
            {
                fx.busy = false;
                fx.go.SetActive(false);
                continue;
            }
            fx.sr.sprite = fx.frames[frame];
            if (fx.fade)
            {
                float k = 1f - (fx.t / fx.frames.Length);
                var c = fx.tint;
                c.a = fx.tint.a * Mathf.Clamp01(k * 1.6f);
                fx.sr.color = c;
            }
        }
    }

    // ---------- absorb orbs ----------
    //
    // Circles that leave the corpse and home onto the player. Pooled sprites rather than a
    // particle system, because they must converge on a target that keeps moving.

    class Orb
    {
        public GameObject go;
        public SpriteRenderer sr;
        public Transform target;
        public Vector3 from, ctrl;
        public float t, life, size;
        public Color tint;
        public bool busy;
    }

    Orb[] orbPool;
    static Sprite orbSprite;

    void BuildOrbPool(int count)
    {
        if (orbSprite == null)
        {
            var tex = MakeDot(48, 0.25f);
            orbSprite = Sprite.Create(tex, new Rect(0, 0, 48, 48), new Vector2(0.5f, 0.5f), 48);
            orbSprite.hideFlags = HideFlags.DontSave;
        }

        orbPool = new Orb[count];
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("FX_Orb_" + i);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = orbSprite;
            sr.sortingOrder = 48;
            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            mat.SetFloat("_Surface", 1f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);   // additive: reads as light
            mat.SetInt("_ZWrite", 0);
            mat.renderQueue = 3100;
            sr.sharedMaterial = mat;
            go.SetActive(false);
            orbPool[i] = new Orb { go = go, sr = sr };
        }
    }

    void SpawnOrb(Vector3 from, Transform target, Color tint, float size, float life)
    {
        if (orbPool == null || target == null) return;

        Orb o = null;
        for (int i = 0; i < orbPool.Length; i++)
            if (!orbPool[i].busy) { o = orbPool[i]; break; }
        if (o == null) return;        // all busy: drop it rather than popping one mid-flight

        o.busy = true;
        o.t = 0f;
        o.life = life;
        o.size = size;
        o.tint = tint;
        o.target = target;
        o.from = from + Random.insideUnitSphere * 0.5f;
        o.from.z = from.z;
        // Bow the path sideways so the stream curves instead of marching in a straight line.
        Vector3 mid = (o.from + target.position) * 0.5f;
        o.ctrl = mid + new Vector3(Random.Range(-1.6f, 1.6f), Random.Range(0.4f, 2.2f), 0f);
        o.go.transform.position = o.from;
        o.go.transform.localScale = Vector3.one * size;
        o.sr.color = tint;
        o.go.SetActive(true);
    }

    void UpdateOrbs()
    {
        if (orbPool == null) return;
        float dt = Time.unscaledDeltaTime;

        for (int i = 0; i < orbPool.Length; i++)
        {
            var o = orbPool[i];
            if (!o.busy) continue;

            o.t += dt / Mathf.Max(o.life, 0.01f);
            if (o.t >= 1f || o.target == null)
            {
                o.busy = false;
                o.go.SetActive(false);
                continue;
            }

            // Quadratic bezier toward wherever the player is right now.
            float k = o.t;
            Vector3 to = o.target.position;
            Vector3 a = Vector3.Lerp(o.from, o.ctrl, k);
            Vector3 b = Vector3.Lerp(o.ctrl, to, k);
            o.go.transform.position = Vector3.Lerp(a, b, k);

            // Shrink and brighten as it is drawn in.
            float shrink = Mathf.Lerp(1f, 0.25f, k * k);
            o.go.transform.localScale = Vector3.one * o.size * shrink;
            var c = o.tint;
            c.a = Mathf.Clamp01((1f - k) * 1.8f);
            o.sr.color = c;
        }
    }

    void Update()
    {
        UpdateSpritePool();
        UpdateOrbs();
        UpdateGhosts();
    }

    // ---------- blink afterimage ----------
    //
    // A faint copy of whatever the player looked like at the moment they left, fading
    // and drifting up while shedding smoke, so the old position visibly dissolves
    // instead of simply vanishing.

    class Ghost
    {
        public GameObject go;
        public SpriteRenderer sr;
        public float t, life;
        public Vector3 origin;
        public Color tint;
        public int puffsLeft;
        public float nextPuff;
    }

    Ghost[] ghostPool;

    void BuildGhostPool(int count)
    {
        ghostPool = new Ghost[count];
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("FX_Ghost" + i);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 38;
            go.SetActive(false);
            ghostPool[i] = new Ghost { go = go, sr = sr };
        }
    }

    void UpdateGhosts()
    {
        if (ghostPool == null) return;
        float dt = Time.unscaledDeltaTime;

        for (int i = 0; i < ghostPool.Length; i++)
        {
            var g = ghostPool[i];
            if (!g.go.activeSelf) continue;

            g.t += dt;
            float u = Mathf.Clamp01(g.t / Mathf.Max(g.life, 0.01f));
            if (u >= 1f) { g.go.SetActive(false); continue; }

            // Fade out on a curve that holds briefly then drops, so the shape is
            // readable for an instant before it goes.
            float a = (1f - u) * (1f - u);
            var c = g.tint;
            c.a = ghostAlpha * a;
            g.sr.color = c;
            g.go.transform.position = g.origin + Vector3.up * (ghostRise * u * worldScale);

            // Shed smoke as it dissolves.
            g.nextPuff -= dt;
            if (g.puffsLeft > 0 && g.nextPuff <= 0f)
            {
                g.puffsLeft--;
                g.nextPuff = g.life / Mathf.Max(1, ghostSmokePuffs);
                var p = g.origin + new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(-0.1f, 1.5f), 0f) * worldScale;
                Burst(dust, p, new Color(ghostTint.r, ghostTint.g, ghostTint.b, 0.5f), 1,
                      1.1f, 1f, Vector3.up * 0.6f, 0.4f, 0.5f, -0.18f);
            }
        }
    }

    void SpawnGhost(Sprite sprite, Vector3 pos, Vector3 scale, bool flipX, Color tint)
    {
        if (ghostPool == null || sprite == null) return;
        for (int i = 0; i < ghostPool.Length; i++)
        {
            var g = ghostPool[i];
            if (g.go.activeSelf) continue;
            g.sr.sprite = sprite;
            g.sr.flipX = flipX;
            g.go.transform.position = pos;
            g.go.transform.localScale = scale;
            g.origin = pos;
            g.tint = tint;
            g.t = 0f;
            g.life = ghostFade;
            g.puffsLeft = ghostSmokePuffs;
            g.nextPuff = 0f;
            var c = tint; c.a = ghostAlpha;
            g.sr.color = c;
            g.go.SetActive(true);
            return;
        }
    }

    // ---------- public effects ----------

    public static void RunDust(Vector3 feet, int dir)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.walkSmokeFrames != null && k.walkSmokeFrames.Length > 0)
        {
            // Kicked out behind the foot, mirrored to match travel direction.
            k.PlaySprite(k.walkSmokeFrames,
                         feet + new Vector3(-dir * 0.35f, k.walkSmokeRise, 0f),
                         k.walkSmokeSize, k.smokeTint, k.walkSmokeFps, dir < 0);
            return;
        }
        k.Burst(k.dust, feet, k.dustColor, 2,
                2.2f, 0.5f, new Vector3(-dir * 0.8f, 0.7f, 0f), 0.30f, 0.42f, -0.4f);
    }

    /// <summary>Bigger smoke kick for a dash or roll.</summary>
    public static void DashPuff(Vector3 feet, int dir)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.dashSmokeFrames != null && k.dashSmokeFrames.Length > 0)
        {
            k.PlaySprite(k.dashSmokeFrames,
                         feet + new Vector3(-dir * 0.6f, k.dashSmokeRise, 0f),
                         k.dashSmokeSize, k.smokeTint, k.dashSmokeFps, dir < 0);
            return;
        }
        k.Burst(k.dust, feet, k.dustColor, 12, 3.4f, 1f, new Vector3(-dir * 0.8f, 0.4f, 0f), 0.4f, 0.45f, -0.3f);
    }

    public static void JumpPuff(Vector3 feet)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.dashSmokeFrames != null && k.dashSmokeFrames.Length > 0)
        {
            k.PlaySprite(k.dashSmokeFrames, feet + new Vector3(0f, k.walkSmokeRise, 0f),
                         k.walkSmokeSize * 1.3f, k.smokeTint, k.dashSmokeFps);
            return;
        }
        k.Burst(k.dust, feet, k.dustColor, 14,
                4.0f, 1f, new Vector3(0f, -0.25f, 0f), 0.38f, 0.5f, -0.5f);
    }

    public static void LandPuff(Vector3 feet, float strength)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.landFrames != null && k.landFrames.Length > 0)
        {
            float size = Mathf.Lerp(k.landSizeMin, k.landSizeMax, Mathf.Clamp01(strength / 25f));
            k.PlaySprite(k.landFrames, feet + new Vector3(0f, k.landRise, 0f),
                         size, k.smokeTint, k.landFps);
            return;
        }
        int n = Mathf.Clamp(Mathf.RoundToInt(6f + strength * 1.2f), 6, 28);
        k.Burst(k.dust, feet, k.dustColor, n,
                3.2f + strength * 0.25f, 1f, new Vector3(0f, 0.15f, 0f), 0.42f, 0.55f, -0.3f);
    }

    /// <summary>Blood burst when an enemy dies.</summary>
    public static void DeathSplatter(Vector3 centre)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.deathSplatterFrames == null || k.deathSplatterFrames.Length == 0) return;
        k.PlaySprite(k.deathSplatterFrames, centre, k.deathSplatterSize, Color.white,
                     k.deathSplatterFps, Random.value > 0.5f, false,
                     Random.Range(-12f, 12f));
    }

    /// <summary>
    /// One rising rod of elemental light off a corpse. Colour is pushed past 1 so a bloom
    /// override in the volume picks it up as a glow rather than a flat sprite.
    /// </summary>
    public static void SoulMote(Vector3 pos, Color element, float strength = 1f)
    {
        if (Instance == null) return;
        var k = Instance;
        Color hdr = element * k.moteHdrBoost * Mathf.Max(0.05f, strength);
        hdr.a = 1f;

        var main = k.motes.main;
        main.gravityModifier = -0.15f;        // drift upward, slowly accelerating
        var ep = new ParticleSystem.EmitParams
        {
            position = pos + new Vector3(Random.Range(-0.55f, 0.55f), Random.Range(-0.3f, 0.3f), 0f),
            velocity = new Vector3(Random.Range(-0.35f, 0.35f), k.moteRiseSpeed * Random.Range(0.7f, 1.4f), 0f),
            startColor = hdr,
            startSize = k.moteSize * Random.Range(0.6f, 1.5f),
            startLifetime = k.moteLife * Random.Range(0.7f, 1.3f)
        };
        k.motes.Emit(ep, 1);
    }

    /// <summary>One circle drawn from a corpse into the player.</summary>
    public static void AbsorbOrb(Vector3 from, Transform target, Color element)
    {
        if (Instance == null) return;
        var k = Instance;
        Color hdr = element * k.orbHdrBoost;
        hdr.a = 1f;
        k.SpawnOrb(from, target, hdr,
                   Random.Range(k.orbSizeMin, k.orbSizeMax),
                   k.orbTravelTime * Random.Range(0.75f, 1.25f));
    }

    /// <summary>Tiny glimmer, used as the enemy's attack tell.</summary>
    public static void Sparkle(Vector3 pos, float size, Color tint, float fps)
    {
        if (Instance == null) return;
        var k = Instance;
        if (k.sparkleFrames == null || k.sparkleFrames.Length == 0) return;
        k.PlaySprite(k.sparkleFrames, pos, size, tint, fps, false, false);
    }

    public static void Swipe(Vector3 at, int dir)
    {
        if (Instance == null) return;
        Instance.Burst(Instance.sparks, at, Instance.sparkColor, 16,
                       9f, 0.55f, new Vector3(dir * 1.6f, 0.15f, 0f), 0.30f, 0.17f, 0f);
    }

    /// <summary>
    /// The streak a teleport leaves: shards strung along the path, angled along travel,
    /// plus a shove of dust at both ends. Short-lived on purpose.
    /// </summary>
    public static void BlinkTrail(Vector3 from, Vector3 to, Sprite ghostSprite,
                                  Vector3 ghostScale, bool ghostFlip)
    {
        var k = Instance;
        if (k == null) return;

        Vector3 delta = to - from;
        Vector3 dir = delta.sqrMagnitude > 0.0001f ? delta.normalized : Vector3.right;

        // The afterimage stays where the player was and dusts away.
        k.SpawnGhost(ghostSprite, from, ghostScale, ghostFlip, k.ghostTint);

        // Shards along the path. Each one flies along the direction of travel, so the
        // stretched renderer draws them as slivers pointing the way the player went.
        int steps = Mathf.Max(2, k.blinkSteps);
        for (int i = 0; i <= steps; i++)
        {
            float f = i / (float)steps;
            Vector3 p = Vector3.Lerp(from, to, f) + Vector3.up * (k.blinkTrailHeight * k.worldScale);

            for (int s = 0; s < k.blinkShardsPerStep; s++)
            {
                Vector3 jitter = new Vector3(
                    Random.Range(-0.3f, 0.3f),
                    Random.Range(-k.blinkTrailSpread, k.blinkTrailSpread), 0f) * k.worldScale;
                var ep = new ParticleSystem.EmitParams
                {
                    position = p + jitter,
                    velocity = dir * Random.Range(4f, 11f) + Vector3.up * Random.Range(-0.6f, 0.9f),
                    startColor = k.blinkShardColor,
                    startSize = k.blinkShardSize * Random.Range(0.55f, 1.5f) * k.worldScale,
                    startLifetime = k.blinkShardLife * Random.Range(0.6f, 1.25f)
                };
                k.shards.Emit(ep, 1);
            }
        }

        // Air shoved aside at the departure point, and a clap of it on arrival.
        Vector3 lift = Vector3.up * (k.blinkTrailHeight * k.worldScale);
        k.Burst(k.dust, from + lift, k.shadowColor, 14,
                2.4f, 1f, -dir * 0.5f + Vector3.up * 0.3f, 0.5f, 0.45f, -0.15f);
        k.Burst(k.dust, to + lift, k.shadowColor, 10,
                3.2f, 1f, -dir * 0.8f, 0.42f, 0.34f, -0.1f);
        k.Burst(k.sparks, to + lift, k.blinkShardColor, 10,
                7f, 1f, Vector3.zero, 0.2f, 0.16f, 0f);
    }

    /// <summary>
    /// Impact on a struck enemy, in three layers:
    ///   1. a soft flash at the contact point, gone in a few frames,
    ///   2. fast white-hot specks that sell the moment of contact,
    ///   3. chunkier debris in <paramref name="element"/>'s colour that arcs away from
    ///      the blow, lands on the floor behind the enemy and fades out there.
    /// The first two keep the hit snappy; the third is what leaves evidence behind.
    /// </summary>
    public static void HitImpact(Vector3 at, int dir, Color element, bool critical)
    {
        var k = Instance;
        if (k == null) return;

        float scale = critical ? 1.45f : 1f;

        // The flash: one soft additive dot, big and brief.
        var flash = new ParticleSystem.EmitParams
        {
            position = at,
            velocity = Vector3.zero,
            startColor = new Color(1f, 0.97f, 0.9f, k.hitFlashAlpha),
            startSize = k.hitFlashSize * scale * k.worldScale,
            startLifetime = k.hitFlashLife
        };
        k.sparks.Emit(flash, 1);

        // Instant spray: hot and quick, tinted a little toward the element so the two
        // layers read as one hit rather than two effects.
        Color hot = Color.Lerp(new Color(1f, 0.95f, 0.85f, 1f), element, 0.45f);
        Vector3 fast = new Vector3(dir * 1.5f, 0.6f, 0f);
        k.Burst(k.sparks, at, hot, Mathf.RoundToInt(k.hitSparkCount * scale),
                k.hitSparkSpeed * scale, 0.8f, fast,
                k.hitSparkSize, k.hitSparkLife, 1.2f);

        // Falling debris, in the element's own colour. Thrown up and behind the enemy
        // so it clears the body before gravity brings it down; collision on the ember
        // system is what actually stops it at the floor.
        Vector3 back = new Vector3(dir * k.hitDebrisBackBias, 1f, 0f);
        int count = Mathf.RoundToInt(k.hitDebrisCount * scale);
        var em = k.embers.main;
        em.gravityModifier = k.hitDebrisGravity;
        for (int i = 0; i < count; i++)
        {
            Vector3 d = (Random.insideUnitSphere * 0.7f + back).normalized;
            d.z *= 0.12f;
            var ep = new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 0.25f * k.worldScale,
                velocity = d * k.hitDebrisSpeed * Random.Range(0.55f, 1.3f) * scale,
                startColor = element,
                startSize = k.hitDebrisSize * Random.Range(0.6f, 1.4f) * k.worldScale,
                // Vary the life so they do not all wink out on the same frame.
                startLifetime = k.hitDebrisLife * Random.Range(0.75f, 1.2f)
            };
            k.embers.Emit(ep, 1);
        }
    }

    /// <summary>
    /// One soft additive flash at a point: big, bright, and gone in a few frames.
    /// The blunt instrument behind every "that just happened" moment.
    /// </summary>
    public static void Flash(Vector3 at, Color tint, float size, float life, float alpha)
    {
        var k = Instance;
        if (k == null) return;
        var ep = new ParticleSystem.EmitParams
        {
            position = at,
            velocity = Vector3.zero,
            startColor = new Color(tint.r, tint.g, tint.b, alpha),
            startSize = size * k.worldScale,
            startLifetime = life
        };
        k.sparks.Emit(ep, 1);
    }

    /// <summary>
    /// The moment a stolen power comes on: a hard white core, a wider ring of the
    /// ability's own colour, and a shell of embers thrown outward. Front-loaded so it
    /// hits on frame one and clears immediately.
    /// </summary>
    public static void AbilityBurst(Vector3 centre, Color tint)
    {
        var k = Instance;
        if (k == null) return;

        // White core first, then the coloured bloom just behind it.
        Flash(centre, new Color(1f, 0.98f, 0.94f), 2.6f, 0.07f, 0.85f);
        Flash(centre, tint, 4.4f, 0.13f, 0.6f);

        // Outward shell - no gravity, so it reads as a shockwave rather than debris.
        k.Burst(k.sparks, centre, tint, 22, 13f, 1f, Vector3.zero, 0.2f, 0.2f, 0f);
        k.Burst(k.embers, centre, tint, 10, 7f, 1f, Vector3.up * 0.4f, 0.34f, 0.45f, -0.3f);
    }

    /// <summary>Low, wide, translucent dust kicked out behind a slide.</summary>
    public static void SlideDust(Vector3 feet, int dir)
    {
        var k = Instance;
        if (k == null) return;
        var col = k.dustColor;
        col.a = k.slideDustAlpha;
        // Thrown backwards along the slide and hugging the floor.
        k.Burst(k.dust, feet + new Vector3(-dir * 0.3f, k.slideDustRise, 0f) * k.worldScale, col,
                k.slideDustCount, k.slideDustSpeed, 0.85f,
                new Vector3(-dir * 1.4f, 0.75f, 0f),
                k.slideDustSize, k.slideDustLife, -0.12f);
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
        // Deliberately empty. The attack tell is now a small glimmer at the enemy's head
        // (see Enemy.TriggerAttackPulse) instead of a red particle explosion.
    }
}
