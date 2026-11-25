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

    [Header("Attack Pulse")]
    [Tooltip("Red telegraph pulse colour when an enemy starts an attack.")]
    public Color attackPulseColor = new Color(1f, 0.08f, 0.08f, 1f);
    [Tooltip("Seconds the attack startup pulse lasts.")]
    public float attackPulseDuration = 0.42f;
    [Tooltip("How far the attack tell tints toward attackPulseColor. 0 = none, 1 = full colour. " +
             "Keep it low: this is a wash over the sprite, not a repaint.")]
    [Range(0f, 1f)] public float attackTintStrength = 0.55f;

    [Header("Death")]
    [Tooltip("Colour a corpse drains toward before it crumbles.")]
    public Color dustColor = new Color(0.62f, 0.58f, 0.52f, 1f);

    SpriteRenderer sr;
    Material flashMat;
    Material original;
    float flashTimer;
    float attackPulseTimer;
    float attackPulseTotalDuration;
    Color activeAttackPulseColor;
    bool holdSolidRedAttack;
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

    /// <summary>Red pulse telegraph when an enemy starts an attack.</summary>
    public void PulseAttackStart() => PulseAttackStart(attackPulseColor, attackPulseDuration, false);

    public void PulseAttackStart(Color color, float duration, bool holdSolidRed = false)
    {
        if (flashMat == null || duration <= 0f) return;
        activeAttackPulseColor = color;
        attackPulseTotalDuration = duration;
        attackPulseTimer = duration;
        holdSolidRedAttack = holdSolidRed;
        if (flashTimer <= 0f)
        {
            flashMat.SetColor(P_Color, color);
            flashMat.SetFloat(P_Blend, 0f);
            sr.sharedMaterial = flashMat;
        }
    }

    public void CancelAttackPulse()
    {
        if (attackPulseTimer <= 0f) return;
        attackPulseTimer = 0f;
        holdSolidRedAttack = false;
        if (flashTimer <= 0f && !marked) Restore();
    }

    /// <summary>Burning pulse while an enemy carries a time-warp mark.</summary>
    public void SetMarked(bool on)
    {
        marked = on;
        if (!on && flashTimer <= 0f && attackPulseTimer <= 0f) Restore();
    }

    /// <summary>
    /// Drive the corpse's decay. 0 = just died (normal colours), 1 = fully crumbled.
    /// Desaturates toward dust first, then fades out, so the body visibly turns to ash
    /// rather than simply vanishing.
    /// </summary>
    public void SetDeath(float progress) => SetDeath(progress, Color.clear, 0f);

    /// <summary>
    /// Drive the corpse's decay, with an elemental glow layered on top.
    ///
    /// The glow does not ramp evenly to black: it guttters. Two incommensurate sines over
    /// a squared falloff give an irregular flicker that dies out, like a fire running out
    /// of fuel. Colour is pushed past 1 so a bloom override picks it up.
    /// </summary>
    public void SetDeath(float progress, Color glowColor, float glowIntensity)
    {
        if (flashMat == null) return;
        marked = false;
        attackPulseTimer = 0f;
        progress = Mathf.Clamp01(progress);

        // First 60% drains the colour; the last 40% fades it away.
        float drain = Mathf.Clamp01(progress / 0.6f);
        float fade = Mathf.Clamp01((progress - 0.6f) / 0.4f);

        var c = Color.Lerp(Color.white, dustColor, drain);

        if (glowIntensity > 0f)
        {
            if (glowSeed == 0f) glowSeed = Random.Range(0f, 40f);
            float decay = 1f - progress;
            decay *= decay;                                   // slow at first, then drops away

            float t = Time.unscaledTime;
            float flicker = 0.55f
                          + 0.28f * Mathf.Sin(t * 9.3f + glowSeed)
                          + 0.17f * Mathf.Sin(t * 3.1f + glowSeed * 1.7f);
            flicker = Mathf.Clamp01(flicker);

            float glow = decay * flicker * glowIntensity;
            c += glowColor * glow;                            // HDR: drives bloom
        }

        c.a = 1f - fade;
        flashMat.SetColor(P_Color, c);
        flashMat.SetFloat(P_Blend, 1f);
        if (sr.sharedMaterial != flashMat) sr.sharedMaterial = flashMat;
    }

    float glowSeed;

    void Update()
    {
        if (flashTimer > 0f)
        {
            flashTimer -= Time.unscaledDeltaTime;
            if (flashTimer > 0f) return;
            if (attackPulseTimer <= 0f && !marked) { Restore(); return; }
        }

        if (attackPulseTimer > 0f)
        {
            attackPulseTimer -= Time.deltaTime;
            if (attackPulseTimer > 0f && flashMat != null)
            {
                float progress = 1f - Mathf.Clamp01(attackPulseTimer / Mathf.Max(attackPulseTotalDuration, 0.001f));

                // A light wash of colour over the enemy's own art, rising and falling once.
                // It used to repaint the sprite flat crimson (blend 0, alpha forced to 1),
                // which read as a bright red blob rather than a tell.
                float envelope = holdSolidRedAttack
                    ? Mathf.Clamp01(progress * 6f)                      // rise, then hold
                    : Mathf.Sin(Mathf.Clamp01(progress) * Mathf.PI);    // rise and fall

                var c = Color.Lerp(Color.white, activeAttackPulseColor, envelope * attackTintStrength);
                c.a = 1f;                       // tint the sprite, never fade it out

                flashMat.SetColor(P_Color, c);
                flashMat.SetFloat(P_Blend, 1f); // keep the sprite's own texture, multiplied
                if (sr.sharedMaterial != flashMat) sr.sharedMaterial = flashMat;
                return;
            }
            attackPulseTimer = 0f;
            holdSolidRedAttack = false;
            if (!marked) { Restore(); return; }
        }

        if (!marked || flashMat == null) return;

        // Marked: keep the sprite readable but wash it in a pulsing ember colour.
        float t = (Mathf.Sin(Time.unscaledTime * markPulseSpeed * Mathf.PI * 2f) + 1f) * 0.5f;
        var c2 = markColor;
        c2.a = Mathf.Lerp(markMinAlpha, markMaxAlpha, t);
        flashMat.SetColor(P_Color, c2);
        flashMat.SetFloat(P_Blend, 1f);     // keep texture detail, tinted
        if (sr.sharedMaterial != flashMat) sr.sharedMaterial = flashMat;
    }

    void Restore()
    {
        if (sr != null && original != null) sr.sharedMaterial = original;
    }
}
