using UnityEngine;

/// <summary>
/// Small façade over the impact effects, so call sites read as intent ("this hit was big")
/// rather than plumbing. Every entry point is null-safe: if the camera or time controller
/// is missing, the call simply does nothing instead of throwing mid-combat.
/// </summary>
public static class GameFeel
{
    static CameraFollow cachedCam;

    static CameraFollow Cam
    {
        get
        {
            if (cachedCam == null)
            {
                var c = Camera.main;
                if (c != null) cachedCam = c.GetComponent<CameraFollow>();
            }
            return cachedCam;
        }
    }

    /// <summary>Kick the camera. Amount is world units of peak displacement.</summary>
    public static void Shake(float amount)
    {
        if (Cam != null) Cam.Shake(amount);
    }

    /// <summary>Freeze the world briefly. Unscaled seconds.</summary>
    public static void Hitstop(float seconds)
    {
        if (TimeController.Instance != null) TimeController.Instance.Hitstop(seconds);
    }

    /// <summary>Flash a thing white, if it has a SpriteFlash.</summary>
    public static void Flash(GameObject go)
    {
        if (go == null) return;
        var f = go.GetComponentInChildren<SpriteFlash>();
        if (f != null) f.Flash();
    }

    /// <summary>
    /// One call for "a blow just landed". Scales the freeze and the shake together so a
    /// critical reads as heavier than a jab without every call site repeating the numbers.
    /// </summary>
    public static void Impact(GameObject victim, bool critical)
    {
        Flash(victim);
        Hitstop(critical ? 0.12f : 0.045f);
        Shake(critical ? 0.22f : 0.08f);
        if (critical && victim != null)
        {
            ImpactBurst.Play(victim.transform.position);
            FXKit.CritBurst(victim.transform.position);
        }
    }
}

/// <summary>
/// Hooks for the time-warp's screen effects. The grayscale/distortion shockwave is not
/// built yet - these are the single place it will plug in, so TimeWarp never needs to know
/// about it. For now they carry the camera kick, which already sells the transition.
/// </summary>
public static class TimeWarpFX
{
    public static void OnEnter(Vector3 origin)
    {
        GameFeel.Shake(0.15f);
        ShockwaveFX.Expand(origin);
        ShockwaveFX.Hold(true);
    }

    public static void OnExit(Vector3 origin)
    {
        GameFeel.Shake(0.12f);
        ShockwaveFX.Collapse(origin);
        ShockwaveFX.Hold(false);
    }

    public static void OnBlink(Vector3 from, Vector3 to)
    {
        GameFeel.Shake(0.06f);
        FXKit.Blink(from, to);
    }
}
