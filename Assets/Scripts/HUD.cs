using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Drives the corner HUD: the pulsing heart container, the red health rail and the blue
/// time-charge rail beneath it.
///
/// Both rails are Filled images, so the art is never stretched - the fill is clipped
/// horizontally, which is what the Pulsing Heart sheet is drawn for. Everything runs on
/// unscaled time so the HUD stays alive during a time warp.
/// </summary>
public class HUD : MonoBehaviour
{
    [Header("Sources")]
    public PlayerCombat player;
    public TimeWarp warp;

    [Header("Images")]
    [Tooltip("Heart + empty rails. Cycles through heartFrames to pulse.")]
    public Image container;
    [Tooltip("Red rail. Image type must be Filled / Horizontal.")]
    public Image healthFill;
    [Tooltip("Blue rail. Image type must be Filled / Horizontal.")]
    public Image timeFill;

    [Header("Heart Pulse")]
    public Sprite[] heartFrames;
    [Tooltip("Heartbeats per second at full health.")]
    public float pulseAtFullHealth = 1.1f;
    [Tooltip("Heartbeats per second at death's door - the heart races as you weaken.")]
    public float pulseAtLowHealth = 3.4f;

    [Header("Feel")]
    [Tooltip("How quickly the red rail chases the real value, so damage reads as a slide.")]
    public float healthLerp = 6f;

    float shownHealth = 1f;
    float pulseClock;
    int frame;

    void Reset()
    {
        player = Object.FindFirstObjectByType<PlayerCombat>();
        warp = Object.FindFirstObjectByType<TimeWarp>();
    }

    void Awake()
    {
        if (player == null) player = Object.FindFirstObjectByType<PlayerCombat>();
        if (warp == null) warp = Object.FindFirstObjectByType<TimeWarp>();
        shownHealth = HealthFraction();
    }

    float HealthFraction()
    {
        if (player == null || player.maxHealth <= 0f) return 1f;
        return Mathf.Clamp01(player.health / player.maxHealth);
    }

    float ChargeFraction()
    {
        if (warp == null || warp.maxCharges <= 0) return 0f;
        return Mathf.Clamp01(warp.charge / warp.maxCharges);
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        float target = HealthFraction();
        shownHealth = Mathf.MoveTowards(shownHealth, target, healthLerp * dt);

        if (healthFill != null) healthFill.fillAmount = shownHealth;
        if (timeFill != null) timeFill.fillAmount = ChargeFraction();

        // The heart beats faster the closer you are to dying - free tension, no UI text.
        if (container != null && heartFrames != null && heartFrames.Length > 0)
        {
            float bps = Mathf.Lerp(pulseAtLowHealth, pulseAtFullHealth, target);
            pulseClock += dt * bps * heartFrames.Length;
            if (pulseClock >= heartFrames.Length) pulseClock -= heartFrames.Length;
            int f = Mathf.Clamp((int)pulseClock, 0, heartFrames.Length - 1);
            if (f != frame)
            {
                frame = f;
                container.sprite = heartFrames[f];
            }
        }
    }
}
