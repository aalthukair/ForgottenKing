using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Attached manually to any platform GameObject to define entry target points (typically at the edges),
/// unlimited ordered sub-entry waypoints to draw approach paths, and cross-platform links so platforms
/// can chain into each other seamlessly.
/// </summary>
[ExecuteAlways]
[AddComponentMenu("ForgottenKing/Platform Entries")]
public class PlatformEntries : MonoBehaviour
{
    /// <summary>
    /// A single sub-entry step leading into a main platform entry.
    /// Can be either a local child waypoint Transform or a link to another platform's entry / PlatformEntries.
    /// </summary>
    [System.Serializable]
    public class SubEntryLink
    {
        [Tooltip("Local waypoint Transform OR another platform's Entry_i Transform.")]
        public Transform waypoint;

        [Tooltip("Optional: directly reference another platform's PlatformEntries component. If waypoint is empty, the closest entry on that platform is chosen automatically.")]
        public PlatformEntries linkedPlatform;

        [Tooltip("When referencing another platform's entry, recursively include its sub-entries first.")]
        public bool expandLinkedSubEntries = true;

        public bool IsLocalWaypoint(PlatformEntries owner)
        {
            return waypoint != null &&
                   owner != null &&
                   linkedPlatform == null &&
                   waypoint.IsChildOf(owner.transform);
        }
    }

    /// <summary>
    /// Per-entry configuration holding the main Entry_i Transform and its ordered lead-in sub-entries
    /// (traversed Sub_0 -> Sub_1 -> ... -> entryTransform).
    /// </summary>
    [System.Serializable]
    public class PlatformEntryConfig
    {
        public Transform entryTransform;
        public List<SubEntryLink> subEntries = new List<SubEntryLink>();
    }

    /// <summary>
    /// A flattened waypoint step produced by <see cref="ResolveEntryPath"/> for <see cref="EnemyAI"/> to follow.
    /// </summary>
    public struct EntryWaypointStep
    {
        public Transform target;
        public PlatformEntries ownerPlatform;
        public bool isPlatformMainEntry;
    }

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

    [Header("Sub-Entries & Cross-Platform Links")]
    [Tooltip("Ordered lead-in sub-entries for each Entry_i (traversed Sub_0 -> Sub_1 -> ... -> Entry_i).")]
    public List<PlatformEntryConfig> entryConfigs = new List<PlatformEntryConfig>();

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
    /// Ensures the child Entry_0 .. Entry_{N-1} Transforms and <see cref="entryConfigs"/> match <see cref="entryCount"/>.
    /// Newly created entries (or all entries if <paramref name="forceRepositionAll"/> is true)
    /// are positioned along the platform's top surface / edges.
    /// </summary>
    public void SyncEntries(bool forceRepositionAll)
    {
        if (this == null || gameObject == null) return;
        if (entryCount < 1) entryCount = 1;

        if (entries == null) entries = new List<Transform>();
        if (entryConfigs == null) entryConfigs = new List<PlatformEntryConfig>();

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

        // 2. Remove extra Entry_i children beyond entryCount (destroying an Entry_i also cleans up its local SubEntry children)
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

        // 3. Keep entryConfigs synced 1:1 with entries while preserving existing subEntries
        while (entryConfigs.Count < entryCount)
        {
            entryConfigs.Add(new PlatformEntryConfig());
        }
        while (entryConfigs.Count > entryCount)
        {
            entryConfigs.RemoveAt(entryConfigs.Count - 1);
        }
        for (int i = 0; i < entryCount; i++)
        {
            if (entryConfigs[i] == null)
                entryConfigs[i] = new PlatformEntryConfig();
            if (entryConfigs[i].subEntries == null)
                entryConfigs[i].subEntries = new List<SubEntryLink>();
            entryConfigs[i].entryTransform = entries[i];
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
    /// Creates a new local child waypoint under Entry_{entryIndex} and appends it to that entry's subEntries list.
    /// </summary>
    public Transform AddLocalSubEntry(int entryIndex)
    {
        SyncEntries(false);
        if (entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return null;

        Transform parentEntry = entries[entryIndex];
        PlatformEntryConfig config = entryConfigs[entryIndex];

        int suffix = config.subEntries.Count;
        string childName = $"SubEntry_{suffix}";
        while (parentEntry.Find(childName) != null)
        {
            suffix++;
            childName = $"SubEntry_{suffix}";
        }

        var go = new GameObject(childName);
        Transform subTransform = go.transform;
        subTransform.SetParent(parentEntry, false);

        // Place slightly offset from the previous sub-entry (or from Entry_i) so it's immediately visible to drag
        Vector3 basePos = parentEntry.position;
        for (int i = config.subEntries.Count - 1; i >= 0; i--)
        {
            if (TryGetSubEntryWorldPosition(config.subEntries[i], parentEntry.position, out Vector3 prevPos))
            {
                basePos = prevPos;
                break;
            }
        }

        Bounds b = GetPlatformWorldBounds();
        float sideSign = parentEntry.position.x < b.center.x ? -1f : 1f;
        subTransform.position = basePos + new Vector3(sideSign * 1.25f, -0.75f, 0f);

        config.subEntries.Add(new SubEntryLink
        {
            waypoint = subTransform,
            linkedPlatform = null,
            expandLinkedSubEntries = true
        });

        return subTransform;
    }

    /// <summary>
    /// Appends a cross-platform link sub-entry slot to Entry_{entryIndex}.
    /// </summary>
    public SubEntryLink AddLinkedSubEntry(int entryIndex, PlatformEntries otherPlatform = null, Transform otherEntry = null)
    {
        SyncEntries(false);
        if (entryIndex < 0 || entryIndex >= entryConfigs.Count)
            return null;

        var link = new SubEntryLink
        {
            waypoint = otherEntry,
            linkedPlatform = otherPlatform,
            expandLinkedSubEntries = true
        };
        entryConfigs[entryIndex].subEntries.Add(link);
        return link;
    }

    /// <summary>
    /// Removes a sub-entry at <paramref name="subIndex"/> from Entry_{entryIndex}.
    /// Destroys the child GameObject if it was a local owned waypoint not referenced elsewhere.
    /// </summary>
    public void RemoveSubEntry(int entryIndex, int subIndex)
    {
        if (entryConfigs == null || entryIndex < 0 || entryIndex >= entryConfigs.Count) return;
        var list = entryConfigs[entryIndex]?.subEntries;
        if (list == null || subIndex < 0 || subIndex >= list.Count) return;

        SubEntryLink removed = list[subIndex];
        list.RemoveAt(subIndex);

        if (removed != null && removed.IsLocalWaypoint(this) && !IsWaypointReferencedAnywhere(removed.waypoint))
        {
            if (Application.isPlaying)
                Destroy(removed.waypoint.gameObject);
            else
                DestroyImmediate(removed.waypoint.gameObject);
        }
    }

    public bool IsWaypointReferencedAnywhere(Transform t)
    {
        if (t == null || entryConfigs == null) return false;
        for (int i = 0; i < entryConfigs.Count; i++)
        {
            var list = entryConfigs[i]?.subEntries;
            if (list == null) continue;
            for (int j = 0; j < list.Count; j++)
            {
                if (list[j] != null && list[j].waypoint == t)
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true if <paramref name="entryTransform"/> is one of this platform's main entries.
    /// </summary>
    public bool TryGetEntryIndex(Transform entryTransform, out int index)
    {
        index = -1;
        if (entryTransform == null || entries == null) return false;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] == entryTransform)
            {
                index = i;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns the index of the entry Transform closest to <paramref name="worldPos"/>.
    /// </summary>
    public int GetClosestEntryIndex(Vector3 worldPos, out float minDistance)
    {
        minDistance = float.MaxValue;
        int bestIdx = -1;
        if (entries == null) return -1;

        for (int i = 0; i < entries.Count; i++)
        {
            Transform e = entries[i];
            if (e == null) continue;
            float d = Vector2.Distance(worldPos, e.position);
            if (d < minDistance)
            {
                minDistance = d;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    /// <summary>
    /// Returns the entry Transform closest to <paramref name="worldPos"/>.
    /// </summary>
    public Transform GetClosestEntry(Vector3 worldPos, out float minDistance)
    {
        int idx = GetClosestEntryIndex(worldPos, out minDistance);
        return idx >= 0 && entries != null && idx < entries.Count ? entries[idx] : null;
    }

    /// <summary>
    /// Determines whether <paramref name="link"/> points to another platform's entry
    /// (either via <see cref="SubEntryLink.linkedPlatform"/> or by dragging another platform's Entry_i into <see cref="SubEntryLink.waypoint"/>).
    /// </summary>
    public bool TryResolveLinkedPlatformEntry(SubEntryLink link, Vector3 referencePos, out PlatformEntries targetPlatform, out int targetEntryIndex)
    {
        targetPlatform = null;
        targetEntryIndex = -1;
        if (link == null) return false;

        // 1. Explicit linkedPlatform component reference
        if (link.linkedPlatform != null && link.linkedPlatform != this)
        {
            targetPlatform = link.linkedPlatform;
            if (link.waypoint != null && targetPlatform.TryGetEntryIndex(link.waypoint, out targetEntryIndex))
            {
                return true;
            }
            targetEntryIndex = targetPlatform.GetClosestEntryIndex(referencePos, out _);
            return targetEntryIndex >= 0;
        }

        // 2. Auto-detect when another platform's Entry_i Transform is dragged into waypoint
        if (link.waypoint != null)
        {
            PlatformEntries otherPe = link.waypoint.GetComponentInParent<PlatformEntries>();
            if (otherPe != null && otherPe != this && otherPe.TryGetEntryIndex(link.waypoint, out targetEntryIndex))
            {
                targetPlatform = otherPe;
                return true;
            }
        }

        return false;
    }

    public bool TryGetSubEntryWorldPosition(SubEntryLink link, Vector3 referencePos, out Vector3 worldPos)
    {
        worldPos = Vector3.zero;
        if (link == null) return false;

        if (TryResolveLinkedPlatformEntry(link, referencePos, out PlatformEntries linkedPe, out int linkedIdx))
        {
            if (linkedPe != null && linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count && linkedPe.entries[linkedIdx] != null)
            {
                worldPos = linkedPe.entries[linkedIdx].position;
                return true;
            }
        }

        if (link.waypoint != null)
        {
            worldPos = link.waypoint.position;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the full ordered approach path (Sub_0 -> Sub_1 -> ... -> Entry_{entryIndex}),
    /// recursively expanding linked platform entries with cycle protection and skipping approach
    /// sub-entries of any linked platform the enemy is already standing on.
    /// </summary>
    public void ResolveEntryPath(int entryIndex, Vector3 enemyPos, PlatformEntries enemyCurrentPlatform, List<EntryWaypointStep> outSteps)
    {
        if (outSteps == null) return;
        outSteps.Clear();

        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return;

        var visited = new HashSet<(PlatformEntries, int)>();
        ResolveEntryPathRecursive(entryIndex, enemyPos, enemyCurrentPlatform, visited, outSteps);
    }

    void ResolveEntryPathRecursive(
        int entryIndex,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        HashSet<(PlatformEntries, int)> visited,
        List<EntryWaypointStep> outSteps)
    {
        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count) return;
        Transform mainEntry = entries[entryIndex];
        if (mainEntry == null) return;

        if (!visited.Add((this, entryIndex))) return;

        // Only expand this platform's own approach sub-entries if the enemy is not already standing on this platform
        if (this != enemyCurrentPlatform && entryConfigs != null && entryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[entryIndex]?.subEntries;
            if (subEntries != null)
            {
                for (int i = 0; i < subEntries.Count; i++)
                {
                    SubEntryLink link = subEntries[i];
                    if (link == null) continue;

                    if (TryResolveLinkedPlatformEntry(link, mainEntry.position, out PlatformEntries linkedPe, out int linkedIdx))
                    {
                        if (link.expandLinkedSubEntries && linkedPe != enemyCurrentPlatform)
                        {
                            linkedPe.ResolveEntryPathRecursive(linkedIdx, enemyPos, enemyCurrentPlatform, visited, outSteps);
                        }
                        else if (linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count)
                        {
                            Transform linkedTarget = linkedPe.entries[linkedIdx];
                            if (linkedTarget != null && !IsDuplicateConsecutiveTarget(outSteps, linkedTarget))
                            {
                                outSteps.Add(new EntryWaypointStep
                                {
                                    target = linkedTarget,
                                    ownerPlatform = linkedPe,
                                    isPlatformMainEntry = true
                                });
                            }
                        }
                    }
                    else if (link.waypoint != null && !IsDuplicateConsecutiveTarget(outSteps, link.waypoint))
                    {
                        outSteps.Add(new EntryWaypointStep
                        {
                            target = link.waypoint,
                            ownerPlatform = this,
                            isPlatformMainEntry = false
                        });
                    }
                }
            }
        }

        if (!IsDuplicateConsecutiveTarget(outSteps, mainEntry))
        {
            outSteps.Add(new EntryWaypointStep
            {
                target = mainEntry,
                ownerPlatform = this,
                isPlatformMainEntry = true
            });
        }
    }

    static bool IsDuplicateConsecutiveTarget(List<EntryWaypointStep> steps, Transform candidate)
    {
        return steps.Count > 0 && steps[steps.Count - 1].target == candidate;
    }

    /// <summary>
    /// Returns true if following cross-platform links from Entry_{entryIndex} forms a cycle.
    /// </summary>
    public bool HasCycle(int entryIndex)
    {
        var stack = new HashSet<(PlatformEntries, int)>();
        var visited = new HashSet<(PlatformEntries, int)>();
        return DetectCycleRecursive(entryIndex, stack, visited);
    }

    bool DetectCycleRecursive(int entryIndex, HashSet<(PlatformEntries, int)> stack, HashSet<(PlatformEntries, int)> visited)
    {
        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return false;

        var key = (this, entryIndex);
        if (stack.Contains(key)) return true;
        if (visited.Contains(key)) return false;

        stack.Add(key);

        if (entryConfigs != null && entryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[entryIndex]?.subEntries;
            if (subEntries != null)
            {
                Vector3 refPos = entries[entryIndex].position;
                for (int i = 0; i < subEntries.Count; i++)
                {
                    SubEntryLink link = subEntries[i];
                    if (link == null || !link.expandLinkedSubEntries) continue;
                    if (TryResolveLinkedPlatformEntry(link, refPos, out PlatformEntries linkedPe, out int linkedIdx))
                    {
                        if (linkedPe.DetectCycleRecursive(linkedIdx, stack, visited))
                            return true;
                    }
                }
            }
        }

        stack.Remove(key);
        visited.Add(key);
        return false;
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
        float topY = GetPlatformWorldBounds().max.y;

        for (int i = 0; i < entries.Count; i++)
        {
            Transform e = entries[i];
            if (e == null) continue;

            // Main entry gizmo (green)
            Gizmos.color = new Color(0.15f, 1f, 0.45f, 0.9f);
            Gizmos.DrawWireSphere(e.position, 0.35f);
            Gizmos.color = new Color(0.15f, 1f, 0.45f, 0.35f);
            Gizmos.DrawSphere(e.position, 0.2f);
            Gizmos.DrawLine(new Vector3(e.position.x, topY, e.position.z), e.position);

            // Sub-entry path gizmos (Sub_0 -> Sub_1 -> ... -> Entry_i)
            if (entryConfigs == null || i >= entryConfigs.Count) continue;
            var subEntries = entryConfigs[i]?.subEntries;
            if (subEntries == null || subEntries.Count == 0) continue;

            Vector3? prevPos = null;
            bool prevWasLink = false;

            for (int s = 0; s < subEntries.Count; s++)
            {
                SubEntryLink link = subEntries[s];
                if (link == null) continue;

                bool isLinked = TryResolveLinkedPlatformEntry(link, e.position, out PlatformEntries linkedPe, out int linkedIdx);
                Vector3 subPos;
                if (isLinked && linkedPe != null && linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count && linkedPe.entries[linkedIdx] != null)
                {
                    subPos = linkedPe.entries[linkedIdx].position;
                }
                else if (link.waypoint != null)
                {
                    subPos = link.waypoint.position;
                }
                else
                {
                    continue;
                }

                if (isLinked)
                {
                    Gizmos.color = new Color(1f, 0.62f, 0.12f, 0.95f);
                    Gizmos.DrawWireCube(subPos, Vector3.one * 0.48f);
                }
                else
                {
                    Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.95f);
                    Gizmos.DrawWireSphere(subPos, 0.24f);
                    Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.35f);
                    Gizmos.DrawSphere(subPos, 0.14f);
                }

                if (prevPos.HasValue)
                {
                    Color segColor = (prevWasLink || isLinked)
                        ? new Color(1f, 0.62f, 0.12f, 0.9f)
                        : new Color(0.15f, 0.85f, 1f, 0.9f);
                    DrawGizmoArrow(prevPos.Value, subPos, segColor);
                }

                prevPos = subPos;
                prevWasLink = isLinked;
            }

            if (prevPos.HasValue)
            {
                Color finalColor = prevWasLink
                    ? new Color(1f, 0.62f, 0.12f, 0.95f)
                    : new Color(0.15f, 1f, 0.65f, 0.95f);
                DrawGizmoArrow(prevPos.Value, e.position, finalColor);
            }
        }
    }

    static void DrawGizmoArrow(Vector3 from, Vector3 to, Color color)
    {
        Gizmos.color = color;
        Gizmos.DrawLine(from, to);

        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len < 0.05f) return;

        Vector3 fwd = dir / len;
        Vector3 perp = new Vector3(-fwd.y, fwd.x, 0f);
        if (perp.sqrMagnitude < 0.001f) perp = Vector3.up;

        float headLen = Mathf.Min(0.32f, len * 0.35f);
        Vector3 tip = Vector3.Lerp(from, to, 0.6f);
        Gizmos.DrawLine(tip, tip - fwd * headLen + perp * (headLen * 0.55f));
        Gizmos.DrawLine(tip, tip - fwd * headLen - perp * (headLen * 0.55f));
    }
}
