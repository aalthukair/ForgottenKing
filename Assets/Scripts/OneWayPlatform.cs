using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Allows characters (Player and Enemies) to jump up through this platform from below,
/// stand on it, and drop down through it on command.
/// </summary>
[RequireComponent(typeof(Collider))]
public class OneWayPlatform : MonoBehaviour
{
    public static readonly List<OneWayPlatform> ActivePlatforms = new List<OneWayPlatform>();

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

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoInitScenePlatforms()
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
    /// Evaluates upward pass-through for an airborne character moving up through this platform.
    /// </summary>
    public void UpdatePassThrough(Collider charCol, float velY)
    {
        if (col == null || charCol == null) return;
        if (droppingColliders.Contains(charCol)) return;

        float charFeetY = charCol.bounds.min.y;
        float platformTop = TopY;

        // If character's feet are below the platform top and character is moving upward, ignore collision
        if (charFeetY < platformTop - 0.1f && velY > 0.1f)
        {
            Physics.IgnoreCollision(charCol, col, true);
        }
        else if (charFeetY >= platformTop - 0.15f)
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
