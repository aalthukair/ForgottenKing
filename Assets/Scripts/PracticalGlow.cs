using UnityEngine;

/// <summary>
/// A soft additive halo parked on something that is supposed to be giving off light -
/// a brazier, a gothic window, a portal, a glowing relic.
///
/// With unlit sprite materials a flame is just an orange shape; nothing around it
/// brightens. This adds the bloom the eye expects, and breathes it on two detuned
/// sine waves so firelight never pulses on an obvious loop.
/// </summary>
[DisallowMultipleComponent]
public class PracticalGlow : MonoBehaviour
{
    [Tooltip("World diameter of the halo.")]
    public float radius = 4.5f;
    public Color color = new Color(1f, 0.62f, 0.26f, 1f);
    [Tooltip("Base opacity before flicker. Pushed through bloom, so it reads brighter than it looks.")]
    [Range(0f, 2f)] public float intensity = 0.55f;
    [Tooltip("How much the halo breathes, as a fraction of intensity.")]
    [Range(0f, 1f)] public float flicker = 0.22f;
    [Tooltip("Base flicker speed. Two detuned waves run off this.")]
    public float flickerSpeed = 2.3f;
    [Tooltip("Drawn behind the thing that is emitting.")]
    public int sortingOrder = -2;

    SpriteRenderer sr;
    float seed;

    static Sprite haloSprite;

    void Awake()
    {
        seed = Random.value * 100f;

        var go = new GameObject("Glow");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.zero;
        sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Halo();
        sr.sortingOrder = sortingOrder;
        go.transform.localScale = new Vector3(radius, radius, 1f);
    }

    void LateUpdate()
    {
        if (sr == null) return;
        float t = Time.unscaledTime * flickerSpeed;
        // Two incommensurate rates, so the loop never becomes audible to the eye.
        float f = 1f + flicker * (Mathf.Sin(t + seed) * 0.6f + Mathf.Sin(t * 1.73f + seed * 2f) * 0.4f);
        var c = color * intensity * f;     // past 1 on purpose: bloom picks it up
        c.a = Mathf.Clamp01(intensity * f);
        sr.color = c;
    }

    /// <summary>Radial falloff, generated once and shared.</summary>
    static Sprite Halo()
    {
        if (haloSprite != null) return haloSprite;

        const int S = 128;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = S * 0.5f;
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float dx = (x + 0.5f - c) / c;
            float dy = (y + 0.5f - c) / c;
            float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
            // Inverse-square-ish core with a long tail, which is how light actually falls.
            float a = Mathf.Pow(1f - d, 2.4f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        haloSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        haloSprite.hideFlags = HideFlags.DontSave;
        return haloSprite;
    }
}
