using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Brief blood-red vignette around the screen edges when the player takes damage.
/// Auto-creates a ScreenSpaceOverlay Canvas and procedural radial texture on first use,
/// so no scene wiring is required. Runs on unscaled time so it still animates during hitstop.
/// </summary>
public class HurtScreenFX : MonoBehaviour
{
    public static HurtScreenFX Instance { get; private set; }

    [Header("Effect")]
    [Tooltip("Default seconds the blood-red edge effect lasts when no duration is passed.")]
    public float defaultDuration = 0.3f;
    public Color vignetteColor = new Color(0.65f, 0.02f, 0.02f, 0.75f);
    [Tooltip("Normalized distance from screen center where the red edge begins (0 = center, 1 = edge).")]
    [Range(0f, 0.95f)] public float edgeStart = 0.42f;

    RawImage overlay;
    Texture2D vignetteTex;
    float timer;
    float activeDuration;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        BuildOverlay();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (vignetteTex != null) Destroy(vignetteTex);
    }

    void BuildOverlay()
    {
        var canvasGo = new GameObject("HurtScreenCanvas");
        canvasGo.transform.SetParent(transform, false);

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50; // below HUD Canvas (100), above the game world

        var imageGo = new GameObject("HurtVignette");
        imageGo.transform.SetParent(canvasGo.transform, false);

        var rect = imageGo.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        vignetteTex = MakeVignetteTexture(128, edgeStart);

        overlay = imageGo.AddComponent<RawImage>();
        overlay.texture = vignetteTex;
        overlay.color = new Color(vignetteColor.r, vignetteColor.g, vignetteColor.b, 0f);
        overlay.raycastTarget = false;
        overlay.enabled = false;
    }

    static Texture2D MakeVignetteTexture(int size, float start)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };

        float half = size * 0.5f;
        float span = Mathf.Max(1f - start, 0.01f);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // Normalized [-1, 1] coordinates so edges are at 1.0 and corners at sqrt(2).
            float nx = (x + 0.5f - half) / half;
            float ny = (y + 0.5f - half) / half;
            float d = Mathf.Sqrt(nx * nx + ny * ny);
            float t = Mathf.Clamp01((d - start) / span);
            float a = t * t; // soft quadratic ramp toward the screen edges
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }

        tex.Apply();
        return tex;
    }

    /// <summary>Trigger the blood-red edge flash using the default duration.</summary>
    public static void Flash() => Flash(-1f);

    /// <summary>Trigger the blood-red edge flash for <paramref name="duration"/> seconds.</summary>
    public static void Flash(float duration)
    {
        if (Instance == null)
        {
            var go = new GameObject("HurtScreenFX");
            go.AddComponent<HurtScreenFX>();
        }
        Instance.Trigger(duration);
    }

    void Trigger(float duration)
    {
        float d = duration < 0f ? defaultDuration : duration;
        if (d <= 0f) return;

        activeDuration = d;
        timer = d;
        if (overlay != null)
        {
            overlay.color = vignetteColor;
            overlay.enabled = true;
        }
    }

    void Update()
    {
        if (timer <= 0f || overlay == null) return;

        timer -= Time.unscaledDeltaTime;
        if (timer <= 0f)
        {
            timer = 0f;
            overlay.enabled = false;
            return;
        }

        float k = Mathf.Clamp01(timer / Mathf.Max(activeDuration, 0.0001f));
        overlay.color = new Color(vignetteColor.r, vignetteColor.g, vignetteColor.b, vignetteColor.a * k);
    }
}
