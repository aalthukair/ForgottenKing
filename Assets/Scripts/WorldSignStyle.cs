using UnityEngine;

/// <summary>
/// Styles a world-space <see cref="TextMesh"/> sign: project font, and a faint cast
/// copy behind it for a little relief.
///
/// These signs are 3D text, not UI text, so none of the canvas work reached them - they
/// were still sitting on Unity's default face with no depth at all. TextMesh has no
/// Shadow component either, so the shadow here is a second TextMesh placed a fraction
/// behind and below, in near-black. Kept deliberately tight: these are carved signs, not
/// floating HUD labels.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TextMesh))]
public class WorldSignStyle : MonoBehaviour
{
    [Tooltip("Offset of the cast copy, in local units. Small on purpose.")]
    public Vector2 shadowOffset = new Vector2(0.055f, -0.055f);
    [Tooltip("Pushed behind the sign so it never z-fights with it.")]
    public float shadowDepth = 0.04f;
    [Range(0f, 1f)] public float shadowOpacity = 0.5f;
    public Color shadowTint = new Color(0.03f, 0.02f, 0.05f, 1f);

    TextMesh shadowMesh;

    void Start() => Apply();

    /// <summary>Re-applies the face and rebuilds the cast copy.</summary>
    public void Apply()
    {
        var tm = GetComponent<TextMesh>();
        if (tm == null) return;

        // Signs are read in passing, at an angle, over busy art - legibility beats
        // character here, so they take the readable face at every size rather than
        // switching to the display one when they happen to be set large.
        Font face = GameFonts.Prose;
        if (face == null) return;

        ApplyFont(tm, face);

        if (shadowMesh == null) shadowMesh = BuildShadow(tm);
        if (shadowMesh == null) return;

        ApplyFont(shadowMesh, face);
        shadowMesh.text = tm.text;
        shadowMesh.fontSize = tm.fontSize;
        shadowMesh.fontStyle = tm.fontStyle;
        shadowMesh.characterSize = tm.characterSize;
        shadowMesh.anchor = tm.anchor;
        shadowMesh.alignment = tm.alignment;
        shadowMesh.lineSpacing = tm.lineSpacing;
        shadowMesh.tabSize = tm.tabSize;
        var c = shadowTint; c.a = shadowOpacity;
        shadowMesh.color = c;
    }

    /// <summary>
    /// A TextMesh draws through its renderer's material, so the font's own material has
    /// to be assigned alongside the font or the text renders as blank quads.
    /// </summary>
    static void ApplyFont(TextMesh tm, Font face)
    {
        tm.font = face;
        var mr = tm.GetComponent<MeshRenderer>();
        if (mr != null && face.material != null) mr.sharedMaterial = face.material;
    }

    TextMesh BuildShadow(TextMesh src)
    {
        var go = new GameObject(name + "_Shadow");
        go.transform.SetParent(transform, false);
        // Behind in Z and offset in XY. Local, so it follows the sign's own transform.
        go.transform.localPosition = new Vector3(shadowOffset.x, shadowOffset.y, shadowDepth);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var tm = go.AddComponent<TextMesh>();
        var mr = go.GetComponent<MeshRenderer>();
        var srcMr = src.GetComponent<MeshRenderer>();
        if (mr != null && srcMr != null)
        {
            // One order behind the sign itself.
            mr.sortingLayerID = srcMr.sortingLayerID;
            mr.sortingOrder = srcMr.sortingOrder - 1;
        }
        return tm;
    }

    void LateUpdate()
    {
        // Signs whose text is swapped at runtime keep their shadow in step.
        var tm = GetComponent<TextMesh>();
        if (tm != null && shadowMesh != null && shadowMesh.text != tm.text)
            shadowMesh.text = tm.text;
    }
}
