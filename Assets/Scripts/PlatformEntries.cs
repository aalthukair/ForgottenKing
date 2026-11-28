using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Attached manually to any platform GameObject to define entry target points (typically at the edges).
/// Lets you control the number of entry targets (entryCount) and their positions (via child Transforms
/// that auto-generate at the platform's edges/top surface and can be dragged freely in the Scene view).
/// </summary>
[ExecuteAlways]
[AddComponentMenu("ForgottenKing/Platform Entries")]
public class PlatformEntries : MonoBehaviour
{
    public static readonly List<PlatformEntries> ActivePlatformEntries = new List<PlatformEntries>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ResetAndPopulateRegistry()
    {
        EnsureRegistryPopulated(true);
    }

    public static void EnsureRegistryPopulated(bool forceRefresh = false)
    {
        if (!forceRefresh && ActivePlatformEntries.Count > 0)
        {
            ActivePlatformEntries.RemoveAll(pe => pe == null || !pe.isActiveAndEnabled);
            if (ActivePlatformEntries.Count > 0) return;
        }

        ActivePlatformEntries.Clear();
        var found = Object.FindObjectsByType<PlatformEntries>(FindObjectsSortMode.None);
        for (int i = 0; i < found.Length; i++)
        {
            var pe = found[i];
            if (pe != null && pe.isActiveAndEnabled && !ActivePlatformEntries.Contains(pe))
            {
                ActivePlatformEntries.Add(pe);
                pe.SyncEntries(false);
            }
        }
    }

    [Header("Entry Count & Placement")]
    [Tooltip("Number of entry target points on this platform. Changing this auto-creates or removes child Entry_i Transforms.")]
    [Min(1)]
    public int entryCount = 2;

    [Tooltip("Default world-space inward inset from the platform's left/right collider edges when generating entries.")]
    public float edgeInset = 0.4f;

    [Tooltip("Default world-space vertical offset above the platform's top surface when generating entries.")]
    public float verticalOffset = 0.5f;

    [Tooltip("Tick this in the Inspector to snap all entry Transforms back to evenly spaced positions along the platform's top surface / edges.")]
    public bool resetPositionsToEdges = false;

    [Header("Entry Transforms (Drag in Scene View to Reposition)")]
    public List<Transform> entries = new List<Transform>();

    Collider platformCollider;
    bool pendingSync;

    public Collider PlatformCollider
    {
        get
        {
            if (platformCollider == null) platformCollider = GetComponent<Collider>();
            return platformCollider;
        }
    }

    void Awake()
    {
        platformCollider = GetComponent<Collider>();
        SyncEntries(false);
    }

    void OnEnable()
    {
        if (!ActivePlatformEntries.Contains(this))
            ActivePlatformEntries.Add(this);

        platformCollider = GetComponent<Collider>();
        SyncEntries(false);
    }

    void OnDisable()
    {
        ActivePlatformEntries.Remove(this);
    }

    void OnValidate()
    {
        if (entryCount < 1) entryCount = 1;
        pendingSync = true;
    }

    void Update()
    {
        if (pendingSync || resetPositionsToEdges)
        {
            bool forceReset = resetPositionsToEdges;
            resetPositionsToEdges = false;
            pendingSync = false;
            SyncEntries(forceReset);
        }
    }

    /// <summary>
    /// Ensures the child Entry_0 .. Entry_{N-1} Transforms match <see cref="entryCount"/>.
    /// Newly created entries (or all entries if <paramref name="forceRepositionAll"/> is true)
    /// are positioned along the platform's top surface / edges.
    /// </summary>
    public void SyncEntries(bool forceRepositionAll)
    {
        if (this == null || gameObject == null) return;
        if (entryCount < 1) entryCount = 1;

        if (entries == null) entries = new List<Transform>();

        // 1. Re-link existing Entry_i children first so we don't duplicate them
        entries.Clear();
        for (int i = 0; i < entryCount; i++)
        {
            string childName = $"Entry_{i}";
            Transform child = transform.Find(childName);
            bool isNew = false;

            if (child == null)
            {
                var go = new GameObject(childName);
                child = go.transform;
                child.SetParent(transform, false);
                isNew = true;
            }

            entries.Add(child);

            if (isNew || forceRepositionAll)
            {
                PositionEntryAtDefault(child, i, entryCount);
            }
        }

        // 2. Remove or deactivate extra Entry_i children beyond entryCount
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform c = transform.GetChild(i);
            if (c == null || !c.name.StartsWith("Entry_")) continue;
            if (!entries.Contains(c))
            {
                if (Application.isPlaying)
                    Destroy(c.gameObject);
                else
                    DestroyImmediate(c.gameObject);
            }
        }
    }

    void PositionEntryAtDefault(Transform entryTransform, int index, int totalCount)
    {
        if (entryTransform == null) return;

        Bounds b = GetPlatformWorldBounds();
        float topY = b.max.y + verticalOffset;
        float minX = b.min.x + Mathf.Min(edgeInset, b.extents.x * 0.8f);
        float maxX = b.max.x - Mathf.Min(edgeInset, b.extents.x * 0.8f);

        float worldX;
        if (totalCount <= 1)
        {
            worldX = b.center.x;
        }
        else
        {
            float t = index / (float)(totalCount - 1);
            worldX = Mathf.Lerp(minX, maxX, t);
        }

        entryTransform.position = new Vector3(worldX, topY, transform.position.z);
    }

    public Bounds GetPlatformWorldBounds()
    {
        if (PlatformCollider != null)
        {
            return platformCollider.bounds;
        }
        var rend = GetComponent<Renderer>();
        if (rend != null)
        {
            return rend.bounds;
        }
        return new Bounds(transform.position, transform.lossyScale);
    }

    /// <summary>
    /// Returns the entry Transform closest to <paramref name="worldPos"/>.
    /// </summary>
    public Transform GetClosestEntry(Vector3 worldPos, out float minDistance)
    {
        minDistance = float.MaxValue;
        Transform best = null;
        if (entries == null) return null;

        for (int i = 0; i < entries.Count; i++)
        {
            Transform e = entries[i];
            if (e == null) continue;
            float d = Vector2.Distance(worldPos, e.position);
            if (d < minDistance)
            {
                minDistance = d;
                best = e;
            }
        }
        return best;
    }

    /// <summary>
    /// Finds the PlatformEntries component on or associated with the given ground Collider.
    /// </summary>
    public static PlatformEntries FromCollider(Collider col)
    {
        if (col == null) return null;
        var pe = col.GetComponent<PlatformEntries>();
        if (pe != null) return pe;
        return col.GetComponentInParent<PlatformEntries>();
    }

    void OnDrawGizmos()
    {
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            Transform e = entries[i];
            if (e == null) continue;

            Gizmos.color = new Color(0.15f, 1f, 0.45f, 0.9f);
            Gizmos.DrawWireSphere(e.position, 0.35f);
            Gizmos.color = new Color(0.15f, 1f, 0.45f, 0.35f);
            Gizmos.DrawSphere(e.position, 0.2f);
            Gizmos.DrawLine(new Vector3(e.position.x, GetPlatformWorldBounds().max.y, e.position.z), e.position);
        }
    }
}
