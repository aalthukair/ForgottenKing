using UnityEngine;

/// <summary>
/// Swaps a sprite to a flat-colour silhouette for a moment. Used for hit flashes, the
/// marked/burning pulse, and the desaturated fade when an enemy dies.
///
/// It swaps the MATERIAL rather than tinting SpriteRenderer.color, because the project's
/// own sprite shader is a Shader Graph that ignores sprite vertex data (the same reason
/// flipX does not work on it). Swapping is shader-agnostic.
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class SpriteFlash : MonoBehaviour
{
    [Header("Hit Flash")]
    public Color hitColor = Color.white;
    [Tooltip("Unscaled seconds the white hit flash lasts.")]
    public float hitDuration = 0.09f;

    [Header("Marked")]
    [Tooltip("Colour pulsed over a marked enemy, as if burning.")]
    public Color markColor = new Color(1f, 0.25f, 0.1f, 1f);
    [Tooltip("Pulses per second while marked.")]
    public float markPulseSpeed = 3.2f;
    [Range(0f, 1f)] public float markMinAlpha = 0.25f;
    [Range(0f, 1f)] public float markMaxAlpha = 0.75f;

    [Header("Death")]
    [Tooltip("Colour a corpse drains toward before it crumbles.")]
    public Color dustColor = new Color(0.62f, 0.58f, 0.52f, 1f);

    SpriteRenderer sr;
    Material flashMat;
    Material original;
    float flashTimer;
    bool marked;

    static readonly int P_Color = Shader.PropertyToID("_FlashColor");
    static readonly int P_Blend = Shader.PropertyToID("_UseTexColor");

    void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        original = sr.sharedMaterial;

        var shader = Shader.Find("ForgottenKing/SpriteFlash");
        if (shader != null) flashMat = new Material(shader) { hideFlags = HideFlags.DontSave };
    }

    void OnDestroy()
    {
        if (flashMat != null) Destroy(flashMat);
    }

    /// <summary>White pop on taking a hit.</summary>
    public void Flash() => Flash(hitColor, hitDuration);

    public void Flash(Color color, float unscaledSeconds)
    {
        if (flashMat == null) return;
        flashMat.SetColor(P_Color, color);
        flashMat.SetFloat(P_Blend, 0f);
        flashTimer = Mathf.Max(flashTimer, unscaledSeconds);
        sr.sharedMaterial = flashMat;
    }

    /// <summary>Burning pulse while an enemy carries a time-warp mark.</summary>
    public void SetMarked(bool on)
    {
        marked = on;
        if (!on && flashTimer <= 0f) Restore();
    }

    /// <summary>
    /// Drive the corpse's decay. 0 = just died (normal colours), 1 = fully crumbled.
    /// Desaturates toward dust first, then fades out, so the body visibly turns to ash
    /// rather than simply vanishing.
    /// </summary>
    public void SetDeath(float progress)
    {
        if (flashMat == null) return;
        marked = false;
        progress = Mathf.Clamp01(progress);

        // First 60% drains the colour; the last 40% fades it away.
        float drain = Mathf.Clamp01(progress / 0.6f);
        float fade = Mathf.Clamp01((progress - 0.6f) / 0.4f);

        var c = Color.Lerp(Color.white, dustColor, drain);
        c.a = 1f - fade;
        flashMat.SetColor(P_Color, c);
        flashMat.SetFloat(P_Blend, 1f);
        if (sr.sharedMaterial != flashMat) sr.sharedMaterial = flashMat;
    }

    void Update()
    {
        if (flashTimer > 0f)
        {
            flashTimer -= Time.unscaledDeltaTime;
            if (flashTimer > 0f) return;
            if (!marked) { Restore(); return; }
        }

        if (!marked || flashMat == null) return;

        // Marked: keep the sprite readable but wash it in a pulsing ember colour.
        float t = (Mathf.Sin(Time.unscaledTime * markPulseSpeed * Mathf.PI * 2f) + 1f) * 0.5f;
        var c = markColor;
        c.a = Mathf.Lerp(markMinAlpha, markMaxAlpha, t);
        flashMat.SetColor(P_Color, c);
        flashMat.SetFloat(P_Blend, 1f);     // keep texture detail, tinted
        if (sr.sharedMaterial != flashMat) sr.sharedMaterial = flashMat;
    }

    void Restore()
    {
        if (sr != null && original != null) sr.sharedMaterial = original;
    }
}
