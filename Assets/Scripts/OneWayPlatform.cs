using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Allows characters (Player and Enemies) to jump up through this platform from below,
/// stand on it, and drop down through it on command.
/// </summary>
[RequireComponent(typeof(Collider))]
public class OneWayPlatform : MonoBehaviour
{
    public static readonly List<OneWayPlatform> ActivePlatforms = new List<OneWayPlatform>();

    [Header("Edge Pass-Through")]
    [Tooltip("Width of the left/right edge zone where eligible characters (e.g. enemies) pass through side/corner collisions instead of snagging.")]
    [Min(0f)]
    public float edgePassWidth = 0.6f;

    Collider col;
    public Collider Collider => col;
    public float TopY => col != null ? col.bounds.max.y : transform.position.y;
    public float BottomY => col != null ? col.bounds.min.y : transform.position.y;

    readonly HashSet<Collider> droppingColliders = new HashSet<Collider>();

    void Awake()
    {
        col = GetComponent<Collider>();
    }

    void OnEnable()
    {
        if (!ActivePlatforms.Contains(this))
            ActivePlatforms.Add(this);
    }

    void OnDisable()
    {
        ActivePlatforms.Remove(this);
    }

    static bool sceneHookRegistered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        ActivePlatforms.Clear();
        sceneHookRegistered = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoInitScenePlatforms()
    {
        if (!sceneHookRegistered)
        {
            SceneManager.sceneLoaded += (_, __) => InitCurrentScenePlatforms();
            sceneHookRegistered = true;
        }
        InitCurrentScenePlatforms();
    }

    static void InitCurrentScenePlatforms()
    {
        var arenaPlatformsRoot = GameObject.Find("ArenaPlatforms");
        if (arenaPlatformsRoot != null)
        {
            foreach (Transform child in arenaPlatformsRoot.transform)
            {
                if (child.name.ToLower().Contains("bottom") || child.name.ToLower().Contains("floor"))
                    continue;

                var c = child.GetComponent<Collider>();
                if (c != null && child.GetComponent<OneWayPlatform>() == null)
                {
                    child.gameObject.AddComponent<OneWayPlatform>();
                }
            }
        }
    }

    /// <summary>
    /// Check whether a character is currently in a drop-through state for this platform.
    /// </summary>
    public bool IsDropping(Collider characterCollider) => characterCollider != null && droppingColliders.Contains(characterCollider);

    /// <summary>
    /// Temporarily ignores collision between the character's collider and this platform so
    /// the character can drop down.
    /// </summary>
    public void DropThrough(Collider characterCollider, float duration = 0.45f)
    {
        if (col == null || characterCollider == null) return;
        StartCoroutine(DropRoutine(characterCollider, duration));
    }

    IEnumerator DropRoutine(Collider charCol, float duration)
    {
        if (charCol == null) yield break;
        droppingColliders.Add(charCol);
        Physics.IgnoreCollision(charCol, col, true);

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            // Early exit if the character has fully passed below the platform
            if (charCol == null) break;
            if (charCol.bounds.max.y < BottomY - 0.05f)
                break;
            yield return null;
        }

        if (charCol != null && col != null)
        {
            Physics.IgnoreCollision(charCol, col, false);
            droppingColliders.Remove(charCol);
        }
        else if (charCol != null)
        {
            droppingColliders.Remove(charCol);
        }
    }

    /// <summary>
    /// Evaluates upward pass-through for an airborne character moving up through this platform,
    /// and optional edge-zone pass-through so characters (e.g. enemies) don't snag on platform edges.
    /// </summary>
    public void UpdatePassThrough(Collider charCol, float velY, bool allowEdgePass = false)
    {
        if (col == null || charCol == null) return;
        if (droppingColliders.Contains(charCol)) return;

        Bounds pBounds = col.bounds;
        Bounds cBounds = charCol.bounds;
        float charFeetY = cBounds.min.y;
        float platformTop = pBounds.max.y;
        bool feetBelowTop = charFeetY < platformTop - 0.1f;

        // Edge-zone pass-through: ignore side/corner collisions whenever any part of the character
        // overlaps the left/right edge margins while its feet are below the top surface.
        // Checking min.x/max.x (not just center.x) prevents wide colliders like Enemy2 from snagging.
        if (allowEdgePass && edgePassWidth > 0f && feetBelowTop)
        {
            float effectiveEdge = Mathf.Min(edgePassWidth, pBounds.extents.x);
            bool inEdgeZone = cBounds.min.x < pBounds.min.x + effectiveEdge ||
                              cBounds.max.x > pBounds.max.x - effectiveEdge;
            if (inEdgeZone)
            {
                Physics.IgnoreCollision(charCol, col, true);
                return;
            }
        }

        // Standard upward one-way pass-through
        if (feetBelowTop && velY > 0.1f)
        {
            Physics.IgnoreCollision(charCol, col, true);
        }
        else if (charFeetY >= platformTop - 0.15f || !pBounds.Intersects(cBounds))
        {
            Physics.IgnoreCollision(charCol, col, false);
        }
    }

    /// <summary>
    /// Find a OneWayPlatform directly beneath the given position.
    /// </summary>
    public static OneWayPlatform GetPlatformUnder(Vector3 position, float maxDist = 2.0f)
    {
        if (Physics.Raycast(position + Vector3.up * 0.2f, Vector3.down, out RaycastHit hit, maxDist, ~0, QueryTriggerInteraction.Ignore))
        {
            return hit.collider.GetComponent<OneWayPlatform>();
        }
        return null;
    }

    /// <summary>
    /// Find a OneWayPlatform associated with the given collider.
    /// </summary>
    public static OneWayPlatform FromCollider(Collider c)
    {
        if (c == null) return null;
        return c.GetComponent<OneWayPlatform>();
    }
}
