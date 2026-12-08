using UnityEngine;

/// <summary>
/// A soft blob shadow cast on the ground beneath a character.
///
/// Flat pixel art reads as stickers floating on a backdrop until something ties each
/// figure to the floor. This casts a ray down, parks an ellipse where it lands, and
/// shrinks and fades it the higher the character is - so a jump visibly leaves the
/// ground instead of the sprite simply sliding upward.
///
/// Deliberately not a real shadow: no lights are involved, so it costs one sprite and
/// one raycast and works with the unlit sprite materials this project uses.
/// </summary>
[DisallowMultipleComponent]
public class CharacterDropShadow : MonoBehaviour
{
    [Header("Shape")]
    [Tooltip("Width of the shadow at ground level, in world units.")]
    public float width = 1.6f;
    [Tooltip("Height of the ellipse. Small values read as a steep, overhead sun.")]
    public float height = 0.42f;
    [Tooltip("Opacity directly under the character's feet.")]
    [Range(0f, 1f)] public float opacity = 0.45f;
    public Color tint = new Color(0.04f, 0.03f, 0.08f, 1f);

    [Header("Falloff with height")]
    [Tooltip("Height above the floor at which the shadow has fully faded out.")]
    public float maxHeight = 6f;
    [Tooltip("How small the shadow gets at maxHeight, as a fraction of its ground size.")]
    [Range(0.1f, 1f)] public float minScale = 0.45f;

    [Header("Placement")]
    [Tooltip("Layers treated as floor.")]
    public LayerMask groundMask = (1 << 6) | (1 << 7);
    [Tooltip("How far down to look for a floor.")]
    public float probeDistance = 40f;
    [Tooltip("Lifts the shadow off the surface so it does not z-fight with the floor.")]
    public float surfaceLift = 0.02f;
    [Tooltip("Drawn behind the characters but in front of the scenery.")]
    public int sortingOrder = -1;

    SpriteRenderer sr;
    Transform shadowTf;
    BoxCollider box;
    SpriteRenderer ownerSr;

    static Sprite blobSprite;

    void Awake()
    {
        box = GetComponent<BoxCollider>();
        ownerSr = GetComponentInChildren<SpriteRenderer>();

        var go = new GameObject("DropShadow");
        // Unparented: the characters here mirror localScale.x to face, which would
        // squash and flip a child shadow every time they turn around.
        shadowTf = go.transform;
        sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Blob();
        sr.sortingOrder = sortingOrder;
        sr.color = new Color(tint.r, tint.g, tint.b, 0f);
    }

    void OnDestroy()
    {
        if (shadowTf != null) Destroy(shadowTf.gameObject);
    }

    /// <summary>Bottom centre of the character, in world space.</summary>
    Vector3 Feet()
    {
        if (box != null) return new Vector3(box.bounds.center.x, box.bounds.min.y, transform.position.z);
        if (ownerSr != null) return new Vector3(ownerSr.bounds.center.x, ownerSr.bounds.min.y, transform.position.z);
        return transform.position;
    }

    void LateUpdate()
    {
        if (sr == null) return;

        Vector3 feet = Feet();

        RaycastHit hit;
        // Start a little above the feet so a character resting exactly on the surface
        // still registers the floor it is standing on.
        if (!Physics.Raycast(feet + Vector3.up * 0.3f, Vector3.down, out hit,
                             probeDistance, groundMask, QueryTriggerInteraction.Ignore))
        {
            sr.color = new Color(tint.r, tint.g, tint.b, 0f);   // over a gap: no shadow
            return;
        }

        float airHeight = Mathf.Max(0f, feet.y - hit.point.y);
        float t = Mathf.Clamp01(airHeight / Mathf.Max(maxHeight, 0.01f));

        // Higher up: smaller and fainter, which is what sells the height.
        float scale = Mathf.Lerp(1f, minScale, t);
        float alpha = opacity * (1f - t) * (1f - t);

        shadowTf.position = new Vector3(feet.x, hit.point.y + surfaceLift, feet.z + 0.01f);
        shadowTf.localScale = new Vector3(width * scale, height * scale, 1f);
        sr.color = new Color(tint.r, tint.g, tint.b, alpha);
        sr.sortingOrder = sortingOrder;
    }

    /// <summary>Soft-edged ellipse, generated once and shared by every shadow.</summary>
    static Sprite Blob()
    {
        if (blobSprite != null) return blobSprite;

        const int S = 64;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = S * 0.5f;
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float dx = (x + 0.5f - c) / c;
            float dy = (y + 0.5f - c) / c;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            // Solid core with a wide feathered rim, so it never shows a hard edge.
            float e = Mathf.Clamp01((d - 0.25f) / 0.75f);
            float a = 1f - (e * e * (3f - 2f * e));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;

        // 1 pixel-per-unit so localScale maps straight to world width and height.
        blobSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        blobSprite.hideFlags = HideFlags.DontSave;
        return blobSprite;
    }
}
