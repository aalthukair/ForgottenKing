using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The time warp's screen effects, in two halves.
///
/// The colour drain and the lens warp are driven through a URP Volume (ColorAdjustments +
/// LensDistortion). A hand-written fullscreen renderer feature was tried first and silently
/// never executed, so this uses the pipeline's own post stack instead - fewer moving parts
/// and it cannot be bypassed by renderer setup.
///
/// The visible shockwave is a real world-space ring that expands from the knight, so the
/// effect genuinely originates at the player rather than being a flat screen fade.
/// </summary>
[DefaultExecutionOrder(-50)]
public class ShockwaveFX : MonoBehaviour
{
    public static ShockwaveFX Instance { get; private set; }

    [Header("Colour Drain")]
    [Tooltip("Saturation while the warp is held. -100 is fully grey.")]
    [Range(-100f, 0f)] public float heldSaturation = -82f;
    [Tooltip("Unscaled seconds to drain the colour out.")]
    public float drainIn = 0.12f;
    [Tooltip("Unscaled seconds to bring it back.")]
    public float drainOut = 0.28f;

    [Header("Lens Punch")]
    [Tooltip("Peak lens distortion at the moment time bends.")]
    [Range(-1f, 1f)] public float punchDistortion = -0.45f;
    [Tooltip("Unscaled seconds for the punch to settle.")]
    public float punchDecay = 0.45f;
    [Tooltip("Distortion held for the duration of the warp.")]
    [Range(-1f, 1f)] public float heldDistortion = -0.12f;

    [Header("Shockwave Ring")]
    public float ringTravelTime = 0.5f;
    [Tooltip("World radius the ring reaches before it fades.")]
    public float ringMaxRadius = 34f;
    public float ringThickness = 0.16f;
    public Color ringColor = new Color(0.55f, 0.85f, 1f, 1f);

    Volume volume;
    ColorAdjustments color;
    LensDistortion lens;

    float sat, satTarget;
    float punch;
    bool held;

    // ring state
    SpriteRenderer ring;
    float ringT = -1f;
    bool ringReverse;

    void Awake()
    {
        Instance = this;
        BuildVolume();
        BuildRing();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void BuildVolume()
    {
        var go = new GameObject("TimeWarp Volume");
        go.transform.SetParent(transform, false);
        volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100f;            // above the scene's own volume

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;
        volume.sharedProfile = profile;

        color = profile.Add<ColorAdjustments>(true);
        color.saturation.overrideState = true;
        color.saturation.value = 0f;

        lens = profile.Add<LensDistortion>(true);
        lens.intensity.overrideState = true;
        lens.intensity.value = 0f;
        lens.scale.overrideState = true;
        lens.scale.value = 1f;
    }

    void BuildRing()
    {
        var go = new GameObject("ShockwaveRing");
        go.transform.SetParent(transform, false);
        ring = go.AddComponent<SpriteRenderer>();
        ring.sprite = MakeRingSprite(256);
        ring.color = new Color(ringColor.r, ringColor.g, ringColor.b, 0f);
        ring.sortingOrder = 60;
        go.SetActive(false);
    }

    /// <summary>Annulus with a soft edge, drawn once and reused.</summary>
    static Sprite MakeRingSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c)) / c;
            // band centred at 0.82 of the radius
            float a = 1f - Mathf.Clamp01(Mathf.Abs(d - 0.82f) / 0.16f);
            a *= a;
            if (d > 1f) a = 0f;
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        var s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        s.hideFlags = HideFlags.DontSave;
        return s;
    }

    // ---------- public API ----------

    public static void Expand(Vector3 worldOrigin)
    {
        if (Instance != null) Instance.Begin(worldOrigin, false);
    }

    public static void Collapse(Vector3 worldOrigin)
    {
        if (Instance != null) Instance.Begin(worldOrigin, true);
    }

    public static void Hold(bool on)
    {
        if (Instance == null) return;
        Instance.held = on;
        Instance.satTarget = on ? Instance.heldSaturation : 0f;
    }

    void Begin(Vector3 origin, bool reverse)
    {
        punch = 1f;
        ringReverse = reverse;
        ringT = 0f;
        if (ring != null)
        {
            ring.transform.position = new Vector3(origin.x, origin.y, origin.z + 0.5f);
            ring.gameObject.SetActive(true);
        }
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        // colour drain
        float rate = satTarget < sat ? drainIn : drainOut;
        sat = Mathf.MoveTowards(sat, satTarget, Mathf.Abs(heldSaturation) * dt / Mathf.Max(rate, 0.01f));
        if (color != null) color.saturation.value = sat;

        // lens: a punch that decays, over a baseline held while warping
        punch = Mathf.MoveTowards(punch, 0f, dt / Mathf.Max(punchDecay, 0.01f));
        if (lens != null)
        {
            float baseline = held ? heldDistortion : 0f;
            lens.intensity.value = Mathf.Clamp(baseline + punchDistortion * punch, -1f, 1f);
        }

        UpdateRing(dt);
    }

    void UpdateRing(float dt)
    {
        if (ring == null || ringT < 0f) return;

        ringT += dt / Mathf.Max(ringTravelTime, 0.01f);
        float k = Mathf.Clamp01(ringT);
        float eased = ringReverse ? 1f - k : k;

        float radius = Mathf.Lerp(0.5f, ringMaxRadius, eased * eased * 0.7f + eased * 0.3f);
        ring.transform.localScale = Vector3.one * radius * 2f;

        // fade in fast, out slow, so the wavefront reads as energy leaving the knight
        float alpha = (1f - k) * Mathf.Clamp01(k * 6f);
        ring.color = new Color(ringColor.r, ringColor.g, ringColor.b, alpha * ringColor.a);

        if (ringT >= 1f)
        {
            ringT = -1f;
            ring.gameObject.SetActive(false);
        }
    }
}
