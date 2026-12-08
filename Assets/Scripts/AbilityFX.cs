using UnityEngine;

/// <summary>
/// The feedback for a stolen power switching on, and the glow it leaves while it runs.
///
/// Three beats, all on unscaled time so they still read through hitstop:
///   1. A flash on the player, white core first and the ability's colour just behind it.
///   2. The ability's own icon punches in above the head, overshoots, holds for a couple
///      of frames, then lifts and fades. Deliberately brief - this is a "you are about
///      to wreck something" stab, not a pickup notification.
///   3. A faint aura in the ability's colour, held for as long as the power is active.
///      It is a copy of whatever sprite the player is showing this frame, drawn a little
///      larger and behind them, so it tracks the animation for free.
/// </summary>
[DisallowMultipleComponent]
public class AbilityFX : MonoBehaviour
{
    [Header("Icon pop")]
    [Tooltip("World units above the player's head the icon appears. Kept close so it " +
             "reads as coming off the player rather than floating in the scenery.")]
    public float iconHeight = 1.1f;
    [Tooltip("World size of the icon at rest.")]
    public float iconSize = 1.5f;
    [Tooltip("Seconds the icon takes to punch in.")]
    public float iconPopTime = 0.07f;
    [Tooltip("How far past full size it overshoots on the way in.")]
    public float iconOvershoot = 1.45f;
    [Tooltip("Seconds the icon holds at full size.")]
    public float iconHold = 0.10f;
    [Tooltip("Seconds the icon takes to lift away and fade.")]
    public float iconFade = 0.26f;
    [Tooltip("How far the icon drifts up while fading.")]
    public float iconRise = 0.7f;

    [Header("Aura")]
    [Tooltip("Opacity of the glow held while the power is active.")]
    [Range(0f, 1f)] public float auraAlpha = 0.38f;
    [Tooltip("How much larger than the player the glow is drawn.")]
    public float auraScale = 1.09f;
    [Tooltip("Breaths per second of the glow's gentle pulse.")]
    public float auraPulse = 4.5f;
    [Tooltip("Seconds for the glow to rise and to fall away.")]
    public float auraFade = 0.12f;
    [Tooltip("Pushed past 1 so the glow blooms rather than just tinting.")]
    public float auraHdrBoost = 1.9f;

    SpriteRenderer playerSr;
    BoxCollider box;

    SpriteRenderer iconSr;
    Transform iconTf;
    float iconT = -1f;          // < 0 means idle

    SpriteRenderer auraSr;
    Transform auraTf;
    Color auraColor = Color.white;
    float auraLevel;            // 0..1, eased
    bool auraWanted;

    void Awake()
    {
        playerSr = GetComponentInChildren<SpriteRenderer>();
        box = GetComponent<BoxCollider>();
        BuildAura();
        BuildIcon();
    }

    void BuildAura()
    {
        var go = new GameObject("AbilityAura");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.zero;
        auraTf = go.transform;
        auraSr = go.AddComponent<SpriteRenderer>();
        // Behind the player so it reads as a halo around the silhouette.
        auraSr.sortingOrder = (playerSr != null ? playerSr.sortingOrder : 0) - 1;
        auraSr.color = new Color(1f, 1f, 1f, 0f);
        go.SetActive(false);
    }

    void BuildIcon()
    {
        var go = new GameObject("AbilityIconPop");
        // Not parented to the player: the player mirrors localScale.x to face, which
        // would flip the icon backwards on every left-facing activation.
        iconTf = go.transform;
        iconSr = go.AddComponent<SpriteRenderer>();
        iconSr.sortingOrder = 60;
        iconSr.color = new Color(1f, 1f, 1f, 0f);
        go.SetActive(false);
    }

    Vector3 HeadPosition()
    {
        if (box != null) return new Vector3(box.bounds.center.x, box.bounds.max.y, transform.position.z);
        return transform.position + Vector3.up * 1.5f;
    }

    /// <summary>Fire the activation beat for an ability and switch its aura on.</summary>
    public void PlayActivation(Sprite icon, Color color)
    {
        auraColor = color;
        SetAura(true, color);

        FXKit.AbilityBurst(box != null ? box.bounds.center : transform.position, color);

        if (icon == null || iconSr == null) return;
        iconSr.sprite = icon;
        iconSr.color = new Color(1f, 1f, 1f, 0f);
        iconTf.gameObject.SetActive(true);
        iconTf.position = HeadPosition() + Vector3.up * iconHeight;
        iconTf.localScale = Vector3.zero;
        iconT = 0f;
    }

    /// <summary>Hold or release the glow. Called when a power starts and ends.</summary>
    public void SetAura(bool on, Color color)
    {
        auraWanted = on;
        if (on)
        {
            auraColor = color;
            if (auraSr != null) auraTf.gameObject.SetActive(true);
        }
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        TickAura(dt);
        TickIcon(dt);
    }

    void TickAura(float dt)
    {
        if (auraSr == null) return;

        auraLevel = Mathf.MoveTowards(auraLevel, auraWanted ? 1f : 0f, dt / Mathf.Max(auraFade, 0.01f));
        if (auraLevel <= 0.001f)
        {
            if (auraTf.gameObject.activeSelf) auraTf.gameObject.SetActive(false);
            return;
        }

        // Track whatever frame the player is on, so the halo matches the pose.
        if (playerSr != null)
        {
            auraSr.sprite = playerSr.sprite;
            auraSr.flipX = playerSr.flipX;
            auraSr.sortingOrder = playerSr.sortingOrder - 1;
        }

        float pulse = 0.82f + 0.18f * Mathf.Sin(Time.unscaledTime * auraPulse * Mathf.PI * 2f);
        var c = auraColor * auraHdrBoost;          // past 1 so bloom catches it
        c.a = auraAlpha * auraLevel * pulse;
        auraSr.color = c;

        // Scale is local, so it rides the player's facing flip without extra work.
        float s = Mathf.Lerp(1f, auraScale, auraLevel);
        auraTf.localScale = new Vector3(s, s, 1f);
    }

    void TickIcon(float dt)
    {
        if (iconT < 0f || iconSr == null) return;

        iconT += dt;
        float popEnd = Mathf.Max(iconPopTime, 0.001f);
        float holdEnd = popEnd + iconHold;
        float fadeEnd = holdEnd + Mathf.Max(iconFade, 0.001f);

        float scale, alpha, rise = 0f;

        if (iconT <= popEnd)
        {
            // Punch in past full size.
            float u = iconT / popEnd;
            scale = Mathf.Lerp(0f, iconOvershoot, u * u);
            alpha = u;
        }
        else if (iconT <= holdEnd)
        {
            // Settle back from the overshoot and sit still for a moment.
            float u = (iconT - popEnd) / Mathf.Max(iconHold, 0.001f);
            scale = Mathf.Lerp(iconOvershoot, 1f, u);
            alpha = 1f;
        }
        else if (iconT <= fadeEnd)
        {
            float u = (iconT - holdEnd) / Mathf.Max(iconFade, 0.001f);
            scale = Mathf.Lerp(1f, 1.18f, u);
            alpha = 1f - u * u;        // holds bright, then drops away
            rise = iconRise * u;
        }
        else
        {
            iconT = -1f;
            iconTf.gameObject.SetActive(false);
            return;
        }

        iconTf.position = HeadPosition() + Vector3.up * (iconHeight + rise);
        float world = iconSize * scale;
        var sp = iconSr.sprite;
        if (sp != null && sp.bounds.size.y > 0.0001f)
        {
            // Normalise so icons of different pixel sizes come out the same height.
            float k = world / sp.bounds.size.y;
            iconTf.localScale = new Vector3(k, k, 1f);
        }
        else iconTf.localScale = Vector3.one * world;

        iconSr.color = new Color(1f, 1f, 1f, alpha);
    }

    void OnDestroy()
    {
        if (iconTf != null) Destroy(iconTf.gameObject);
    }
}
