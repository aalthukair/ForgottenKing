using UnityEngine;

/// <summary>
/// The single owner of <see cref="Time.timeScale"/>.
///
/// Two systems want to bend time - the time-warp slow and combat hitstop - and if they
/// both wrote timeScale directly they would overwrite each other. Everything goes through
/// here instead, and hitstop always wins while it lasts.
///
/// Anything that must stay responsive while time is bent (camera, UI, input buffers)
/// should read <see cref="Time.unscaledDeltaTime"/>.
/// </summary>
[DefaultExecutionOrder(-100)]
public class TimeController : MonoBehaviour
{
    public static TimeController Instance { get; private set; }

    [Header("Slow")]
    [Tooltip("Time scale while the warp is held. Very small = barely moving, but never frozen.")]
    [Range(0.005f, 0.5f)] public float slowScale = 0.04f;
    [Tooltip("Unscaled seconds to ease into the slow.")]
    public float enterBlend = 0.06f;
    [Tooltip("Unscaled seconds to ease back out.")]
    public float exitBlend = 0.18f;

    [Header("Hitstop")]
    [Tooltip("Time scale during a hit freeze. 0 is a hard stop.")]
    [Range(0f, 0.2f)] public float hitstopScale = 0f;

    [Header("Debug (read-only)")]
    public bool slowRequested;
    public float currentScale = 1f;

    float hitstopTimer;
    float baseFixedDelta;
    float executionScale;   // 0 = not executing
    bool paused;

    /// <summary>
    /// Hold a slow-motion scale for a scripted flourish (the mark execution chain).
    /// Pass 0 to release. Sits between the warp and hitstop in priority.
    /// </summary>
    public void RequestExecutionScale(float scale) => executionScale = scale;

    public bool IsPaused => paused;
    public bool IsSlowed => slowRequested;
    public bool InHitstop => hitstopTimer > 0f;

    /// <summary>Hard-pause or resume gameplay time (highest priority, used by menus).</summary>
    public void SetPaused(bool on)
    {
        if (paused == on) return;
        paused = on;
        if (paused)
        {
            currentScale = 0f;
            Time.timeScale = 0f;
            Time.fixedDeltaTime = baseFixedDelta;
        }
        else
        {
            currentScale = 1f;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = baseFixedDelta;
        }
    }

    /// <summary>Cleanly restores normal time scale and fixed delta before loading a scene.</summary>
    public void ResetForSceneTransition()
    {
        paused = false;
        slowRequested = false;
        executionScale = 0f;
        hitstopTimer = 0f;
        currentScale = 1f;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta > 0.005f ? baseFixedDelta : 0.02f;
    }

    void Awake()
    {
        Instance = this;
        baseFixedDelta = Time.fixedDeltaTime >= 0.005f ? Time.fixedDeltaTime : 0.02f;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta > 0.005f ? baseFixedDelta : 0.02f;
    }

    /// <summary>Hold time in the slow state. Call every frame the warp is held.</summary>
    public void RequestSlow(bool on) => slowRequested = on;

    /// <summary>
    /// Freeze briefly for impact. Measured in unscaled seconds so it lands the same whether
    /// or not the world is already slowed.
    /// </summary>
    public void Hitstop(float unscaledSeconds)
    {
        hitstopTimer = Mathf.Max(hitstopTimer, unscaledSeconds);
    }

    void Update()
    {
        if (paused)
        {
            currentScale = 0f;
            Time.timeScale = 0f;
            Time.fixedDeltaTime = baseFixedDelta;
            return;
        }

        float target;
        float blend;

        if (hitstopTimer > 0f)
        {
            hitstopTimer -= Time.unscaledDeltaTime;
            target = hitstopScale;
            blend = 0f;                     // hitstop snaps, it does not ease
        }
        else if (slowRequested)
        {
            target = slowScale;
            blend = enterBlend;
        }
        else if (executionScale > 0f)
        {
            target = executionScale;
            blend = enterBlend;
        }
        else
        {
            target = 1f;
            blend = exitBlend;
        }

        currentScale = blend <= 0f
            ? target
            : Mathf.MoveTowards(currentScale, target, Time.unscaledDeltaTime / Mathf.Max(blend, 0.0001f));

        Time.timeScale = currentScale;
        // Keep physics steps proportional, so slowed physics stays smooth rather than chunky.
        Time.fixedDeltaTime = baseFixedDelta * Mathf.Max(currentScale, 0.005f);
    }
}
