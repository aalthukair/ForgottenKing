using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Gives every scene its own light and air.
///
/// This project renders sprites with unlit materials through the 3D Universal renderer,
/// so there are no 2D lights to place. Atmosphere therefore comes from three things
/// that do not need lit materials:
///
///   1. Grading. A Volume per scene with its own colour, contrast, bloom and vignette,
///      so the town reads warm and sunlit while the crypt reads cold and drowned.
///   2. Aerial perspective. Layered pixel-art backdrops look flat because the furthest
///      hill is as saturated as the nearest wall. Each named depth layer is pushed
///      toward the scene's haze colour by its distance, which is what actually creates
///      the sense of space.
///   3. Practical lights. Soft additive glows parked on braziers, windows and portals,
///      each breathing on its own rhythm, so lit things look like they emit.
///
/// Characters also get blob shadows here, since nothing else ties them to the floor.
/// Self-installing, like the other systems, so no scene has to be edited.
/// </summary>
[DefaultExecutionOrder(-40)]
public class SceneAtmosphere : MonoBehaviour
{
    public static SceneAtmosphere Instance { get; private set; }

    /// <summary>The look of one area.</summary>
    struct Look
    {
        public Color haze;          // what distance fades toward
        public Color grade;         // overall colour cast
        public float saturation;    // -100..100
        public float contrast;      // -100..100
        public float postExposure;  // stops
        public float vignette;      // 0..1
        public Color vignetteColor;
        public float bloom;         // intensity
        public float bloomThreshold;
        public float glowScale;     // multiplier on every practical light in the scene
    }

    static readonly Dictionary<string, Look> Looks = new Dictionary<string, Look>
    {
        // Warm, hazy, sunlit. Low contrast in the distance is what makes it feel open.
        ["KingdomTown"] = new Look {
            haze = new Color(0.78f, 0.80f, 0.92f), grade = new Color(1.03f, 0.99f, 0.92f),
            saturation = 6f, contrast = 8f, postExposure = 0.12f,
            vignette = 0.26f, vignetteColor = new Color(0.16f, 0.12f, 0.10f),
            bloom = 0.85f, bloomThreshold = 0.95f, glowScale = 0.28f },

        // Gold lamplight in a dim archive: strong vignette, warm cast, low saturation.
        ["ForbiddenLibrary"] = new Look {
            haze = new Color(0.22f, 0.17f, 0.13f), grade = new Color(1.06f, 0.96f, 0.80f),
            saturation = -6f, contrast = 16f, postExposure = -0.10f,
            vignette = 0.42f, vignetteColor = new Color(0.08f, 0.05f, 0.03f),
            bloom = 1.35f, bloomThreshold = 0.80f, glowScale = 1f },

        // Cold, deep, close. The hub should feel like being underground.
        ["CaveHub"] = new Look {
            haze = new Color(0.10f, 0.13f, 0.20f), grade = new Color(0.88f, 0.95f, 1.08f),
            saturation = -14f, contrast = 18f, postExposure = -0.18f,
            vignette = 0.46f, vignetteColor = new Color(0.02f, 0.03f, 0.06f),
            bloom = 1.25f, bloomThreshold = 0.85f, glowScale = 1f },

        // Drained and sickly, fog between the trunks.
        ["DeadForest"] = new Look {
            haze = new Color(0.30f, 0.38f, 0.38f), grade = new Color(0.92f, 1.0f, 0.96f),
            saturation = -22f, contrast = 12f, postExposure = -0.08f,
            vignette = 0.38f, vignetteColor = new Color(0.04f, 0.07f, 0.06f),
            bloom = 1.0f, bloomThreshold = 0.90f, glowScale = 0.85f },

        // Drowned stone: green-blue, heavy vignette, bloom on the few light sources.
        ["SunkenCrypt"] = new Look {
            haze = new Color(0.08f, 0.17f, 0.18f), grade = new Color(0.84f, 1.02f, 1.00f),
            saturation = -18f, contrast = 20f, postExposure = -0.22f,
            vignette = 0.50f, vignetteColor = new Color(0.01f, 0.05f, 0.05f),
            bloom = 1.45f, bloomThreshold = 0.78f, glowScale = 1f },
    };

    static readonly Look Default = new Look {
        haze = new Color(0.18f, 0.22f, 0.28f), grade = Color.white,
        saturation = -6f, contrast = 12f, postExposure = 0f,
        vignette = 0.34f, vignetteColor = new Color(0.03f, 0.04f, 0.06f),
        bloom = 1.0f, bloomThreshold = 0.9f, glowScale = 1f };

    [Header("Aerial perspective")]
    [Tooltip("Name prefixes treated as distance layers. The trailing number is the depth: higher = further away.")]
    public string[] depthLayerPrefixes = { "HillLayer_", "BackLayer_", "FarLayer_", "Parallax_" };
    [Tooltip("How strongly the furthest layer is pushed toward the haze colour.")]
    [Range(0f, 1f)] public float maxHaze = 0.62f;
    [Tooltip("How much the furthest layer is darkened as well as hazed.")]
    [Range(0f, 1f)] public float maxDarken = 0.18f;

    [Header("Characters")]
    [Tooltip("Objects given a blob shadow, on top of the player and every Enemy.")]
    public string[] shadowCasterNames = { "BoySprite", "GuardSprite" };

    Volume volume;
    VolumeProfile profile;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("SceneAtmosphere");
        go.AddComponent<SceneAtmosphere>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Apply(SceneManager.GetActiveScene().name);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (Instance == this) Instance = null;
    }

    void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => Apply(scene.name);

    void Apply(string sceneName)
    {
        Look look = Looks.TryGetValue(sceneName, out var l) ? l : Default;
        ApplyGrading(look);
        ApplyAerialPerspective(look);
        InstallShadows();
        InstallPracticalGlows(look);
        InstallSignStyling();
    }

    float rescanTimer;

    void Update()
    {
        // Enemies arrive mid-round from the spawner, so sweep for new ones that still
        // need a shadow. Cheap at this interval and it keeps the install in one place.
        rescanTimer -= Time.unscaledDeltaTime;
        if (rescanTimer > 0f) return;
        rescanTimer = 0.5f;

        foreach (var e in Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None))
            if (e.GetComponent<CharacterDropShadow>() == null) Ensure(e.gameObject, 1.5f, 0.40f);
    }

    // ---------- world signs ----------

    /// <summary>
    /// World signs are 3D TextMesh objects authored in the scenes, so nothing in the
    /// canvas work reached them. Styling is applied here, for every scene, rather than
    /// editing each sign by hand.
    /// </summary>
    void InstallSignStyling()
    {
        foreach (var tm in Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tm.gameObject.name.EndsWith("_Shadow")) continue;      // our own cast copy
            if (tm.GetComponent<WorldSignStyle>() != null) continue;
            tm.gameObject.AddComponent<WorldSignStyle>();
        }
    }

    // ---------- practical lights ----------

    /// <summary>Name fragment to glow colour, radius and intensity.</summary>
    static readonly (string match, Color col, float radius, float intensity)[] Practicals =
    {
        ("StreetBrazier", new Color(1.00f, 0.62f, 0.28f), 2.6f, 0.30f),
        ("Brazier",   new Color(1.00f, 0.56f, 0.20f), 6.0f, 0.62f),
        ("Torch",     new Color(1.00f, 0.60f, 0.24f), 4.5f, 0.55f),
        ("Candle",    new Color(1.00f, 0.78f, 0.42f), 2.2f, 0.40f),
        ("Window",    new Color(0.86f, 0.90f, 1.00f), 8.0f, 0.42f),
        ("DeskLight", new Color(1.00f, 0.82f, 0.48f), 4.0f, 0.52f),
        ("ChamberLight", new Color(0.62f, 0.78f, 1.00f), 7.0f, 0.38f),
        ("CryptFlame", new Color(0.52f, 1.00f, 0.82f), 5.5f, 0.50f),
        ("PortalLight", new Color(0.70f, 0.48f, 1.00f), 6.5f, 0.60f),
        ("Glow",      new Color(1.00f, 0.86f, 0.52f), 3.0f, 0.45f),
        ("RelicLight", new Color(0.80f, 0.70f, 1.00f), 4.0f, 0.48f),
    };

    void InstallPracticalGlows(Look look)
    {
        foreach (var sr in Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
        {
            var go = sr.gameObject;
            if (go.name == "Glow") continue;                       // our own halo
            if (go.GetComponent<PracticalGlow>() != null) continue;

            foreach (var p in Practicals)
            {
                if (!go.name.Contains(p.match)) continue;
                var g = go.AddComponent<PracticalGlow>();
                g.color = p.col;
                g.radius = p.radius;
                // A flame in daylight is a detail; the same flame underground is the
                // only thing you can see by.
                g.intensity = p.intensity * Mathf.Max(0.01f, look.glowScale);
                break;
            }
        }
    }

    // ---------- 1. grading ----------

    void ApplyGrading(Look look)
    {
        if (volume == null)
        {
            var go = new GameObject("Atmosphere Volume");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            // Above the scene's own global volume so this is the final word on the look,
            // but below anything transient like the time-warp drain.
            volume.priority = 120f;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            volume.sharedProfile = profile;
        }

        var ca = Get<ColorAdjustments>();
        ca.active = true;
        ca.postExposure.overrideState = true; ca.postExposure.value = look.postExposure;
        ca.contrast.overrideState = true;     ca.contrast.value = look.contrast;
        ca.saturation.overrideState = true;   ca.saturation.value = look.saturation;
        ca.colorFilter.overrideState = true;  ca.colorFilter.value = look.grade;

        var vig = Get<Vignette>();
        vig.active = true;
        vig.intensity.overrideState = true; vig.intensity.value = look.vignette;
        vig.smoothness.overrideState = true; vig.smoothness.value = 0.5f;
        vig.color.overrideState = true; vig.color.value = look.vignetteColor;

        var bl = Get<Bloom>();
        bl.active = true;
        bl.intensity.overrideState = true; bl.intensity.value = look.bloom;
        bl.threshold.overrideState = true; bl.threshold.value = look.bloomThreshold;
        bl.scatter.overrideState = true;   bl.scatter.value = 0.72f;
    }

    T Get<T>() where T : VolumeComponent
    {
        if (profile.TryGet<T>(out var c)) return c;
        return profile.Add<T>(true);
    }

    // ---------- 2. aerial perspective ----------

    void ApplyAerialPerspective(Look look)
    {
        foreach (var sr in Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
        {
            int depth = DepthIndexOf(sr.gameObject.name);
            if (depth < 0) continue;

            // Layer 0 is nearest and untouched; each step back gains haze.
            float t = Mathf.Clamp01(depth / 4f);
            float haze = maxHaze * t;

            Color baseCol = Color.white * (1f - maxDarken * t);
            Color c = Color.Lerp(baseCol, look.haze, haze);
            c.a = sr.color.a;
            sr.color = c;
        }
    }

    int DepthIndexOf(string name)
    {
        foreach (var p in depthLayerPrefixes)
        {
            if (!name.StartsWith(p)) continue;
            var tail = name.Substring(p.Length);
            int cut = 0;
            while (cut < tail.Length && char.IsDigit(tail[cut])) cut++;
            if (cut == 0) return -1;
            return int.Parse(tail.Substring(0, cut));
        }
        return -1;
    }

    // ---------- 3. characters ----------

    void InstallShadows()
    {
        var player = GameObject.Find("Player");
        if (player != null) Ensure(player, 1.7f, 0.45f);

        foreach (var e in Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None))
            Ensure(e.gameObject, 1.5f, 0.40f);

        foreach (var n in shadowCasterNames)
        {
            var go = GameObject.Find(n);
            if (go != null) Ensure(go, 1.3f, 0.38f);
        }
    }

    static void Ensure(GameObject go, float width, float opacity)
    {
        if (go.GetComponent<CharacterDropShadow>() != null) return;
        var s = go.AddComponent<CharacterDropShadow>();
        s.width = width;
        s.opacity = opacity;
    }
}
