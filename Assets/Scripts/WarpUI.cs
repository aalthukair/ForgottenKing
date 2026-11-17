using UnityEngine;

/// <summary>
/// The warp's on-screen affordances: a ring showing how far you may blink, and a crosshair
/// cursor while time is held. Both appear only during a warp.
///
/// The ring is a LineRenderer rather than a sprite so it scales with actionRadius for free,
/// and the cursor texture is generated, so neither needs art.
/// </summary>
public class WarpUI : MonoBehaviour
{
    [Header("Range Ring")]
    public int segments = 72;
    public float lineWidth = 0.12f;
    public Color ringColor = new Color(0.45f, 0.8f, 1f, 0.5f);
    [Tooltip("Seconds for the ring to sweep out to full size when the warp begins.")]
    public float openTime = 0.14f;

    [Header("Cursor")]
    public bool swapCursor = true;
    public Color cursorColor = new Color(0.6f, 0.9f, 1f, 1f);

    TimeWarp warp;
    LineRenderer ring;
    float shown;
    static Texture2D cursorTex;
    bool cursorApplied;

    void Awake()
    {
        warp = GetComponent<TimeWarp>();
        BuildRing();
    }

    void OnDisable() => RestoreCursor();
    void OnDestroy() => RestoreCursor();

    void BuildRing()
    {
        var go = new GameObject("WarpRangeRing");
        go.transform.SetParent(transform, false);
        ring = go.AddComponent<LineRenderer>();
        ring.useWorldSpace = false;
        ring.loop = true;
        ring.positionCount = segments;
        ring.widthMultiplier = lineWidth;
        ring.numCapVertices = 2;
        ring.alignment = LineAlignment.View;
        ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ring.receiveShadows = false;

        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
        mat.SetFloat("_Surface", 1f);
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        mat.SetInt("_ZWrite", 0);
        mat.renderQueue = 3100;
        ring.material = mat;
        ring.startColor = ring.endColor = ringColor;
        go.SetActive(false);
    }

    void Update()
    {
        bool active = warp != null && warp.IsSlowing;

        // Ease the radius so the ring sweeps open rather than popping.
        float target = active ? 1f : 0f;
        shown = Mathf.MoveTowards(shown, target, Time.unscaledDeltaTime / Mathf.Max(openTime, 0.01f));

        if (ring != null)
        {
            bool visible = shown > 0.01f;
            if (ring.gameObject.activeSelf != visible) ring.gameObject.SetActive(visible);

            if (visible)
            {
                // The player's transform mirrors on facing, so undo that for a round ring.
                float sx = Mathf.Abs(transform.lossyScale.x);
                float sy = Mathf.Abs(transform.lossyScale.y);
                float r = warp.ActionRadius * shown;
                for (int i = 0; i < segments; i++)
                {
                    float a = i / (float)segments * Mathf.PI * 2f;
                    ring.SetPosition(i, new Vector3(
                        Mathf.Cos(a) * r / Mathf.Max(sx, 0.0001f),
                        Mathf.Sin(a) * r / Mathf.Max(sy, 0.0001f),
                        0f));
                }
                var c = ringColor;
                c.a *= shown * (0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f));
                ring.startColor = ring.endColor = c;
                ring.widthMultiplier = lineWidth / Mathf.Max(sx, 0.0001f);
            }
        }

        if (!swapCursor) return;
        if (active && !cursorApplied) ApplyCursor();
        else if (!active && cursorApplied) RestoreCursor();
    }

    void ApplyCursor()
    {
        if (cursorTex == null) cursorTex = MakeCrosshair(32, cursorColor);
        Cursor.SetCursor(cursorTex, new Vector2(16f, 16f), CursorMode.Auto);
        cursorApplied = true;
    }

    void RestoreCursor()
    {
        if (!cursorApplied) return;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        cursorApplied = false;
    }

    static Texture2D MakeCrosshair(int size, Color col)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - c, dy = y + 0.5f - c;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            bool circle = d > size * 0.30f && d < size * 0.36f;
            bool tick = (Mathf.Abs(dx) < 1.0f && d < size * 0.22f) ||
                        (Mathf.Abs(dy) < 1.0f && d < size * 0.22f);
            float a = (circle || tick) ? 1f : 0f;
            tex.SetPixel(x, y, new Color(col.r, col.g, col.b, a * col.a));
        }
        tex.Apply();
        return tex;
    }
}
