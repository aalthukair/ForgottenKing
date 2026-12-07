using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Holds serialized references to the sliced Woods TileBase assets in
/// Assets/IMPORTED/karsiori/TileMap/Tiles/ so <see cref="ArenaPlatformTilemap"/>
/// can paint crisp pixel-art platforms in both Edit Mode and standalone builds
/// without duplicating any art assets.
/// </summary>
[CreateAssetMenu(fileName = "WoodsPlatformPalette", menuName = "ForgottenKing/Woods Platform Palette")]
public class WoodsPlatformPalette : ScriptableObject
{
    [Header("Floating Platforms (1-tile tall)")]
    public TileBase floatingLeft;
    public TileBase[] floatingMiddle;
    public TileBase floatingRight;
    public TileBase floatingSingle;

    [Header("Bottom Ground (Grass Top + Earth Below)")]
    public TileBase groundTopLeft;
    public TileBase[] groundTopMiddle;
    public TileBase groundTopAccent;
    public TileBase groundTopRight;
    public TileBase groundLeftEdge;
    public TileBase groundFill;
    public TileBase groundRightEdge;
    public TileBase groundBottomLeft;
    public TileBase groundBottomMiddle;
    public TileBase groundBottomRight;

    [Header("Side Walls & Ceiling")]
    [Tooltip("Cobble edge on the right side (for left arena wall facing inward).")]
    public TileBase leftWallInner;
    [Tooltip("Cobble edge on the left side (for right arena wall facing inward).")]
    public TileBase rightWallInner;
    [Tooltip("Free-standing 1-tile-wide rocky vertical column.")]
    public TileBase thinWallColumn;
    [Tooltip("Solid dark earth fill behind outer walls and above ceiling.")]
    public TileBase solidEarthFill;
    public TileBase ceilingLeft;
    public TileBase ceilingMiddle;
    public TileBase ceilingRight;

    public bool HasAnyTiles =>
        floatingLeft != null || groundTopLeft != null || groundFill != null || solidEarthFill != null;
}
