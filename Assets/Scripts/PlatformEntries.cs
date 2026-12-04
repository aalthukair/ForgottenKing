using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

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
    /// Sub-entries with the same <see cref="priority"/> act as separate alternative routes to the same point.
    /// </summary>
    [System.Serializable]
    public class SubEntryLink
    {
        [Tooltip("Traversal step priority. Lower values are visited first. Sub-entries with the same priority act as alternative routes to the same point.")]
        [Min(0)]
        public int priority = 0;

        [Tooltip("Local waypoint Transform OR another platform's Entry_i Transform.")]
        public Transform waypoint;

        [Tooltip("Optional: directly reference another platform's PlatformEntries component. If waypoint is empty, the closest entry on that platform is chosen automatically.")]
        public PlatformEntries linkedPlatform;

        [Tooltip("When referencing another platform's entry, recursively include its sub-entries first.")]
        public bool expandLinkedSubEntries = true;

        [Tooltip("When unchecked (default), this link is bidirectional and can be traversed in both directions. Check to restrict traversal to one direction only (Sub-Entry -> Entry).")]
        public bool oneDirectional = false;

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

    /// <summary>
    /// A candidate multi-platform or sub-entry route to a platform entry, ordered by total travel cost.
    /// </summary>
    public class CandidatePlatformPath
    {
        public PlatformEntries targetPlatform;
        public int targetEntryIndex;
        public List<EntryWaypointStep> steps = new List<EntryWaypointStep>();
        public float totalCost;
    }

    public static readonly List<PlatformEntries> ActivePlatformEntries = new List<PlatformEntries>();
    static bool sceneHookRegistered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticRegistry()
    {
        ActivePlatformEntries.Clear();
        sceneHookRegistered = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ResetAndPopulateRegistry()
    {
        if (!sceneHookRegistered)
        {
            SceneManager.sceneLoaded += (_, __) => EnsureRegistryPopulated(true);
            sceneHookRegistered = true;
        }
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
    [Tooltip("Lead-in sub-entries for each Entry_i (traversed Priority 0 -> Priority 1 -> ... -> Entry_i; matching priorities act as alternative routes).")]
    public List<PlatformEntryConfig> entryConfigs = new List<PlatformEntryConfig>();

    [SerializeField, HideInInspector]
    int subEntryPrioritySchemaVersion = 0;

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

    public float PlatformWidth => GetPlatformWorldBounds().size.x;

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

        MigrateSubEntryPrioritiesIfNeeded();
    }

    void MigrateSubEntryPrioritiesIfNeeded()
    {
        if (entryConfigs != null)
        {
            if (subEntryPrioritySchemaVersion < 1)
            {
                for (int i = 0; i < entryConfigs.Count; i++)
                {
                    var list = entryConfigs[i]?.subEntries;
                    if (list == null || list.Count <= 1) continue;

                    bool allZero = true;
                    for (int s = 0; s < list.Count; s++)
                    {
                        if (list[s] != null && list[s].priority != 0)
                        {
                            allZero = false;
                            break;
                        }
                    }

                    if (allZero)
                    {
                        for (int s = 0; s < list.Count; s++)
                        {
                            if (list[s] != null)
                                list[s].priority = s;
                        }
                    }
                }
            }

            for (int i = 0; i < entryConfigs.Count; i++)
            {
                var list = entryConfigs[i]?.subEntries;
                if (list == null) continue;
                for (int s = 0; s < list.Count; s++)
                {
                    if (list[s] != null && list[s].priority < 0)
                        list[s].priority = 0;
                }
            }
        }

        subEntryPrioritySchemaVersion = 1;
    }

    static int GetNextSubEntryPriority(PlatformEntryConfig config)
    {
        if (config == null || config.subEntries == null || config.subEntries.Count == 0)
            return 0;

        int maxPriority = -1;
        for (int i = 0; i < config.subEntries.Count; i++)
        {
            if (config.subEntries[i] != null && config.subEntries[i].priority > maxPriority)
                maxPriority = config.subEntries[i].priority;
        }
        return maxPriority + 1;
    }

    /// <summary>
    /// Returns true if the sub-entries for Entry_{entryIndex} are in non-decreasing priority order.
    /// </summary>
    public bool IsSubEntriesSortedByPriority(int entryIndex)
    {
        if (entryConfigs == null || entryIndex < 0 || entryIndex >= entryConfigs.Count)
            return true;
        var list = entryConfigs[entryIndex]?.subEntries;
        if (list == null || list.Count <= 1) return true;

        int prev = int.MinValue;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == null) continue;
            if (list[i].priority < prev) return false;
            prev = list[i].priority;
        }
        return true;
    }

    /// <summary>
    /// Stably sorts the sub-entries for Entry_{entryIndex} in ascending priority order.
    /// </summary>
    public void SortSubEntriesByPriority(int entryIndex)
    {
        if (entryConfigs == null || entryIndex < 0 || entryIndex >= entryConfigs.Count)
            return;
        var list = entryConfigs[entryIndex]?.subEntries;
        if (list == null || list.Count <= 1) return;

        for (int i = 1; i < list.Count; i++)
        {
            SubEntryLink key = list[i];
            int keyPrio = key != null ? key.priority : int.MaxValue;
            int j = i - 1;
            while (j >= 0)
            {
                int prevPrio = list[j] != null ? list[j].priority : int.MaxValue;
                if (prevPrio <= keyPrio) break;
                list[j + 1] = list[j];
                j--;
            }
            list[j + 1] = key;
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
            priority = GetNextSubEntryPriority(config),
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

        var config = entryConfigs[entryIndex];
        var link = new SubEntryLink
        {
            priority = GetNextSubEntryPriority(config),
            waypoint = otherEntry,
            linkedPlatform = otherPlatform,
            expandLinkedSubEntries = true
        };
        config.subEntries.Add(link);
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
    /// Selects up to <paramref name="maxMainEntries"/> main entry indices on this platform for the player at
    /// <paramref name="playerPos"/>. When <paramref name="maxMainEntries"/> &gt;= 2 and entries exist on both sides
    /// of <paramref name="playerPos"/>.x, picks the nearest entry on the left (&lt;= x) and nearest on the right (&gt; x)
    /// so outward paths naturally flank without crossing the player's hitbox; otherwise falls back to the closest
    /// valid entries overall.
    /// </summary>
    public void SelectNearestMainEntriesForPlayer(Vector3 playerPos, int maxMainEntries, List<int> outEntryIndices)
    {
        if (outEntryIndices == null) return;
        outEntryIndices.Clear();
        if (entries == null || entries.Count == 0 || maxMainEntries <= 0) return;

        var positions = new List<(int index, Vector3 pos)>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] != null)
            {
                positions.Add((i, entries[i].position));
            }
        }

        SelectNearestMainEntriesFromPositions(positions, playerPos, maxMainEntries, outEntryIndices);
    }

    /// <summary>
    /// Pure helper used by <see cref="SelectNearestMainEntriesForPlayer"/> (and unit tests) to pick up to
    /// <paramref name="maxMainEntries"/> flanking/closest entry indices around <paramref name="playerPos"/>.
    /// </summary>
    public static void SelectNearestMainEntriesFromPositions(
        IReadOnlyList<(int index, Vector3 pos)> validEntries,
        Vector3 playerPos,
        int maxMainEntries,
        List<int> outEntryIndices)
    {
        if (outEntryIndices == null) return;
        outEntryIndices.Clear();
        if (validEntries == null || validEntries.Count == 0 || maxMainEntries <= 0) return;

        var scored = new List<(int index, Vector3 pos, float dist)>(validEntries.Count);
        for (int i = 0; i < validEntries.Count; i++)
        {
            var item = validEntries[i];
            scored.Add((item.index, item.pos, Vector2.Distance(playerPos, item.pos)));
        }

        scored.Sort((a, b) =>
        {
            int cmp = a.dist.CompareTo(b.dist);
            return cmp != 0 ? cmp : a.index.CompareTo(b.index);
        });

        if (scored.Count <= maxMainEntries || maxMainEntries == 1)
        {
            int count = Mathf.Min(maxMainEntries, scored.Count);
            for (int i = 0; i < count; i++)
            {
                outEntryIndices.Add(scored[i].index);
            }
            return;
        }

        int bestLeftSlot = -1;
        int bestRightSlot = -1;
        for (int i = 0; i < scored.Count; i++)
        {
            if (scored[i].pos.x <= playerPos.x)
            {
                if (bestLeftSlot < 0) bestLeftSlot = i;
            }
            else
            {
                if (bestRightSlot < 0) bestRightSlot = i;
            }

            if (bestLeftSlot >= 0 && bestRightSlot >= 0)
                break;
        }

        if (bestLeftSlot >= 0 && bestRightSlot >= 0)
        {
            if (bestLeftSlot <= bestRightSlot)
            {
                outEntryIndices.Add(scored[bestLeftSlot].index);
                outEntryIndices.Add(scored[bestRightSlot].index);
            }
            else
            {
                outEntryIndices.Add(scored[bestRightSlot].index);
                outEntryIndices.Add(scored[bestLeftSlot].index);
            }

            for (int i = 0; i < scored.Count && outEntryIndices.Count < maxMainEntries; i++)
            {
                if (i == bestLeftSlot || i == bestRightSlot) continue;
                outEntryIndices.Add(scored[i].index);
            }
            return;
        }

        int fallbackCount = Mathf.Min(maxMainEntries, scored.Count);
        for (int i = 0; i < fallbackCount; i++)
        {
            outEntryIndices.Add(scored[i].index);
        }
    }

    /// <summary>
    /// Collects all unique 1-hop approach waypoints/entries reachable outward from <c>(this, mainEntryIndex)</c>
    /// such that an enemy can validly traverse <c>Candidate -&gt; entries[mainEntryIndex]</c>.
    /// Used by player-originated pathfinding to cap paths at a maximum of 2 platform entries total
    /// (<c>MainEntry</c> on the player's platform + at most 1 <c>Candidate</c> entry/sub-entry).
    /// </summary>
    public void CollectOneHopApproachCandidates(int mainEntryIndex, List<EntryWaypointStep> outCandidates)
    {
        if (outCandidates == null) return;
        outCandidates.Clear();

        if (entries == null || mainEntryIndex < 0 || mainEntryIndex >= entries.Count || entries[mainEntryIndex] == null)
            return;

        EnsureRegistryPopulated(false);
        Vector3 mainPos = entries[mainEntryIndex].position;

        // Exclude all main entries on this platform so a path never hops from one main entry of the player's platform to another
        var seenTransforms = new HashSet<Transform>();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] != null)
                seenTransforms.Add(entries[i]);
        }

        var sharedBidirectionalWaypoints = new HashSet<Transform>();

        // 1. Direct SubEntryLinks configured on (this, mainEntryIndex) — enemy approach is SubEntry -> MainEntry
        if (entryConfigs != null && mainEntryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[mainEntryIndex]?.subEntries;
            if (subEntries != null)
            {
                for (int i = 0; i < subEntries.Count; i++)
                {
                    SubEntryLink link = subEntries[i];
                    if (link == null) continue;

                    if (!link.oneDirectional && link.waypoint != null)
                    {
                        sharedBidirectionalWaypoints.Add(link.waypoint);
                    }

                    if (TryResolveLinkedPlatformEntry(link, mainPos, out PlatformEntries linkedPe, out int linkedIdx))
                    {
                        if (linkedPe != null && linkedPe != this &&
                            linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count)
                        {
                            Transform linkedTf = linkedPe.entries[linkedIdx];
                            if (linkedTf != null && seenTransforms.Add(linkedTf))
                            {
                                outCandidates.Add(new EntryWaypointStep
                                {
                                    target = linkedTf,
                                    ownerPlatform = linkedPe,
                                    isPlatformMainEntry = true
                                });
                            }
                        }
                    }
                    else if (link.waypoint != null)
                    {
                        PlatformEntries waypointOwner = link.waypoint.GetComponentInParent<PlatformEntries>();
                        if (waypointOwner == null) waypointOwner = this;

                        if (seenTransforms.Add(link.waypoint))
                        {
                            outCandidates.Add(new EntryWaypointStep
                            {
                                target = link.waypoint,
                                ownerPlatform = waypointOwner,
                                isPlatformMainEntry = false
                            });
                        }

                        // If this bidirectional waypoint is a child SubEntry under another platform's Entry_j,
                        // also expose that parent Entry_j so enemies standing on that platform route via Entry_j directly.
                        if (!link.oneDirectional &&
                            waypointOwner != this &&
                            link.waypoint.parent != null &&
                            waypointOwner.TryGetEntryIndex(link.waypoint.parent, out int parentEntryIdx) &&
                            waypointOwner.entries != null &&
                            parentEntryIdx >= 0 &&
                            parentEntryIdx < waypointOwner.entries.Count)
                        {
                            Transform parentEntryTf = waypointOwner.entries[parentEntryIdx];
                            if (parentEntryTf != null && seenTransforms.Add(parentEntryTf))
                            {
                                outCandidates.Add(new EntryWaypointStep
                                {
                                    target = parentEntryTf,
                                    ownerPlatform = waypointOwner,
                                    isPlatformMainEntry = true
                                });
                            }
                        }
                    }
                }
            }
        }

        // 2. Bidirectional SubEntryLinks on other active platforms that point into (this, mainEntryIndex)
        //    or share a bidirectional SubEntry waypoint with (this, mainEntryIndex)
        for (int p = 0; p < ActivePlatformEntries.Count; p++)
        {
            PlatformEntries other = ActivePlatformEntries[p];
            if (other == null || other == this || other.entries == null || other.entryConfigs == null)
                continue;

            int cfgCount = Mathf.Min(other.entries.Count, other.entryConfigs.Count);
            for (int j = 0; j < cfgCount; j++)
            {
                Transform otherEntry = other.entries[j];
                if (otherEntry == null) continue;

                var otherSubs = other.entryConfigs[j]?.subEntries;
                if (otherSubs == null || otherSubs.Count == 0) continue;

                Vector3 otherPos = otherEntry.position;
                for (int s = 0; s < otherSubs.Count; s++)
                {
                    SubEntryLink link = otherSubs[s];
                    if (link == null || link.oneDirectional) continue;

                    bool linksToMain =
                        other.TryResolveLinkedPlatformEntry(link, otherPos, out PlatformEntries resolvedPe, out int resolvedIdx) &&
                        resolvedPe == this &&
                        resolvedIdx == mainEntryIndex;

                    bool sharesSubWaypoint =
                        !linksToMain &&
                        link.waypoint != null &&
                        sharedBidirectionalWaypoints.Contains(link.waypoint);

                    if ((linksToMain || sharesSubWaypoint) && seenTransforms.Add(otherEntry))
                    {
                        outCandidates.Add(new EntryWaypointStep
                        {
                            target = otherEntry,
                            ownerPlatform = other,
                            isPlatformMainEntry = true
                        });
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Enumerates all distinct, loopless outward entry sequences starting at <c>(this, mainEntryIndex)</c>
    /// across the <see cref="PlatformEntries"/> graph so the player can distribute enemies evenly across
    /// every available route/sequence of entries (not just a single shortest chain).
    /// Each returned sequence is ordered outward from the player: <c>[MainEntry_on_this, Step_1, ..., TerminalStep]</c>.
    /// </summary>
    public void EnumerateOutwardEntrySequences(
        int mainEntryIndex,
        int maxSequences,
        int maxDepth,
        List<List<EntryWaypointStep>> outSequences)
    {
        if (outSequences == null) return;
        outSequences.Clear();

        if (entries == null || mainEntryIndex < 0 || mainEntryIndex >= entries.Count) return;
        Transform rootEntryTf = entries[mainEntryIndex];
        if (rootEntryTf == null) return;

        EnsureRegistryPopulated(false);

        int cappedMaxSeq = Mathf.Max(1, maxSequences);
        int cappedMaxDepth = Mathf.Clamp(maxDepth, 1, 12);

        var rootStep = new EntryWaypointStep
        {
            target = rootEntryTf,
            ownerPlatform = this,
            isPlatformMainEntry = true
        };

        var currentChain = new List<EntryWaypointStep>(cappedMaxDepth) { rootStep };
        var visitedTransforms = new HashSet<Transform> { rootEntryTf };
        var collected = new List<(List<EntryWaypointStep> steps, float length)>();

        // Sequence 0: the 1-entry route [MainEntry] itself
        collected.Add((new List<EntryWaypointStep> { rootStep }, 0f));

        if (cappedMaxDepth > 1)
        {
            ExpandOutwardSequencesRecursive(
                this,
                this,
                mainEntryIndex,
                false,
                false,
                0f,
                cappedMaxDepth,
                cappedMaxSeq * 3,
                currentChain,
                visitedTransforms,
                collected);
        }

        collected.Sort((a, b) =>
        {
            int lenCmp = a.length.CompareTo(b.length);
            return lenCmp != 0 ? lenCmp : a.steps.Count.CompareTo(b.steps.Count);
        });

        int take = Mathf.Min(cappedMaxSeq, collected.Count);
        for (int i = 0; i < take; i++)
        {
            outSequences.Add(collected[i].steps);
        }
    }

    static void ExpandOutwardSequencesRecursive(
        PlatformEntries rootPlatform,
        PlatformEntries currPe,
        int currEntryIdx,
        bool hasLeftRootPlatform,
        bool justWalkedSamePlatform,
        float currentLength,
        int maxDepth,
        int maxRawCollect,
        List<EntryWaypointStep> currentChain,
        HashSet<Transform> visitedTransforms,
        List<(List<EntryWaypointStep> steps, float length)> collected)
    {
        if (collected.Count >= maxRawCollect || currentChain.Count >= maxDepth)
            return;
        if (currPe == null || currPe.entries == null || currEntryIdx < 0 || currEntryIdx >= currPe.entries.Count)
            return;

        Transform currTf = currPe.entries[currEntryIdx];
        if (currTf == null) return;
        Vector3 currPos = currTf.position;

        var candidates = new List<EntryWaypointStep>();
        currPe.CollectOneHopApproachCandidates(currEntryIdx, candidates);

        // On intermediate platforms (not the player's own platform), also allow at most one consecutive
        // intra-platform walk between entries on that same platform (e.g. upperPlatform.Entry_0 -> upperPlatform.Entry_1).
        if (currPe != rootPlatform && !justWalkedSamePlatform && currPe.entries != null)
        {
            for (int k = 0; k < currPe.entries.Count; k++)
            {
                if (k == currEntryIdx || currPe.entries[k] == null) continue;
                Transform siblingTf = currPe.entries[k];
                bool alreadyListed = false;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (candidates[c].target == siblingTf)
                    {
                        alreadyListed = true;
                        break;
                    }
                }
                if (!alreadyListed)
                {
                    candidates.Add(new EntryWaypointStep
                    {
                        target = siblingTf,
                        ownerPlatform = currPe,
                        isPlatformMainEntry = true
                    });
                }
            }
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            if (collected.Count >= maxRawCollect) break;

            EntryWaypointStep cand = candidates[i];
            if (cand.target == null || visitedTransforms.Contains(cand.target))
                continue;

            bool candIsRootMainEntry =
                cand.ownerPlatform == rootPlatform &&
                cand.isPlatformMainEntry;

            // Never hop directly from one main entry of rootPlatform to another without first traversing an intermediate platform
            if (candIsRootMainEntry && !hasLeftRootPlatform)
                continue;

            float stepDist = Vector2.Distance(currPos, cand.target.position);
            float nextLen = currentLength + stepDist;

            visitedTransforms.Add(cand.target);
            currentChain.Add(cand);

            if (!ContainsIdenticalSequence(collected, currentChain))
            {
                collected.Add((new List<EntryWaypointStep>(currentChain), nextLen));
            }

            // Continue expanding only if:
            // - We haven't returned to rootPlatform as an overpass endpoint, AND
            // - cand is a main entry on an intermediate platform (local SubEntries are terminal approach points).
            if (!candIsRootMainEntry &&
                cand.isPlatformMainEntry &&
                cand.ownerPlatform != null &&
                cand.ownerPlatform.TryGetEntryIndex(cand.target, out int nextEntryIdx))
            {
                bool nextLeftRoot = hasLeftRootPlatform || cand.ownerPlatform != rootPlatform;
                bool nextSamePlatWalk = cand.ownerPlatform == currPe;

                ExpandOutwardSequencesRecursive(
                    rootPlatform,
                    cand.ownerPlatform,
                    nextEntryIdx,
                    nextLeftRoot,
                    nextSamePlatWalk,
                    nextLen,
                    maxDepth,
                    maxRawCollect,
                    currentChain,
                    visitedTransforms,
                    collected);
            }

            currentChain.RemoveAt(currentChain.Count - 1);
            visitedTransforms.Remove(cand.target);
        }
    }

    static bool ContainsIdenticalSequence(
        List<(List<EntryWaypointStep> steps, float length)> list,
        List<EntryWaypointStep> candidate)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var existing = list[i].steps;
            if (existing.Count != candidate.Count) continue;
            bool match = true;
            for (int j = 0; j < existing.Count; j++)
            {
                if (existing[j].target != candidate[j].target)
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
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

    public struct PlatformGraphEdge
    {
        public PlatformEntries targetPlatform;
        public int targetEntryIndex;
        public List<Transform> intermediateWaypoints;
        public PlatformEntries intermediateOwner;
        public float cost;
    }

    /// <summary>
    /// Collects all outgoing cross-platform edges from (this, entryIndex), including:
    /// 1. Forward edges where another platform's entry links to (this, entryIndex).
    /// 2. Reverse edges where (this, entryIndex) links to another platform and the link is bidirectional (!oneDirectional).
    /// </summary>
    public void CollectOutgoingEdges(int entryIndex, List<PlatformGraphEdge> outEdges)
    {
        if (outEdges == null) return;
        outEdges.Clear();

        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return;

        EnsureRegistryPopulated(false);
        Vector3 fromPos = entries[entryIndex].position;

        // 1. Reverse edges from this entry's own bidirectional SubEntryLinks
        if (entryConfigs != null && entryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[entryIndex]?.subEntries;
            if (subEntries != null)
            {
                for (int i = 0; i < subEntries.Count; i++)
                {
                    SubEntryLink link = subEntries[i];
                    if (link == null || link.oneDirectional) continue;

                    if (TryResolveLinkedPlatformEntry(link, fromPos, out PlatformEntries linkedPe, out int linkedIdx) &&
                        linkedPe != null && linkedPe != this &&
                        linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count &&
                        linkedPe.entries[linkedIdx] != null)
                    {
                        if (!TryCollectInterveningLocalWaypoints(this, entryIndex, link.priority, true, true, out List<Transform> intermediates))
                            continue;

                        float cost = ComputeSegmentCost(fromPos, intermediates, linkedPe.entries[linkedIdx].position);
                        outEdges.Add(new PlatformGraphEdge
                        {
                            targetPlatform = linkedPe,
                            targetEntryIndex = linkedIdx,
                            intermediateWaypoints = intermediates,
                            intermediateOwner = this,
                            cost = cost
                        });
                    }
                }
            }
        }

        // 2. Forward edges where another active platform's entry links to (this, entryIndex)
        for (int p = 0; p < ActivePlatformEntries.Count; p++)
        {
            PlatformEntries other = ActivePlatformEntries[p];
            if (other == null || other == this || other.entries == null || other.entryConfigs == null)
                continue;

            int cfgCount = Mathf.Min(other.entries.Count, other.entryConfigs.Count);
            for (int j = 0; j < cfgCount; j++)
            {
                Transform otherEntry = other.entries[j];
                if (otherEntry == null) continue;

                var otherSubs = other.entryConfigs[j]?.subEntries;
                if (otherSubs == null || otherSubs.Count == 0) continue;

                Vector3 otherEntryPos = otherEntry.position;
                for (int s = 0; s < otherSubs.Count; s++)
                {
                    SubEntryLink link = otherSubs[s];
                    if (link == null) continue;

                    if (other.TryResolveLinkedPlatformEntry(link, otherEntryPos, out PlatformEntries resolvedPe, out int resolvedIdx) &&
                        resolvedPe == this && resolvedIdx == entryIndex)
                    {
                        TryCollectInterveningLocalWaypoints(other, j, link.priority, false, false, out List<Transform> intermediates);
                        float cost = ComputeSegmentCost(fromPos, intermediates, otherEntryPos);
                        outEdges.Add(new PlatformGraphEdge
                        {
                            targetPlatform = other,
                            targetEntryIndex = j,
                            intermediateWaypoints = intermediates,
                            intermediateOwner = other,
                            cost = cost
                        });
                    }
                }
            }
        }
    }

    static bool TryCollectInterveningLocalWaypoints(
        PlatformEntries owner,
        int entryIndex,
        int afterPriority,
        bool reverseOrder,
        bool rejectIfOneDirectional,
        out List<Transform> waypoints)
    {
        waypoints = null;
        if (owner == null || owner.entryConfigs == null || entryIndex < 0 || entryIndex >= owner.entryConfigs.Count)
            return true;
        if (owner.entries == null || entryIndex >= owner.entries.Count || owner.entries[entryIndex] == null)
            return true;

        var subEntries = owner.entryConfigs[entryIndex]?.subEntries;
        if (subEntries == null || subEntries.Count == 0) return true;

        Vector3 refPos = owner.entries[entryIndex].position;
        var priorities = new List<int>();
        for (int i = 0; i < subEntries.Count; i++)
        {
            SubEntryLink link = subEntries[i];
            if (link == null || link.priority <= afterPriority) continue;
            if (owner.TryResolveLinkedPlatformEntry(link, refPos, out _, out _)) continue;
            if (link.waypoint == null) continue;

            if (rejectIfOneDirectional && link.oneDirectional)
                return false;

            if (!priorities.Contains(link.priority))
                priorities.Add(link.priority);
        }

        if (priorities.Count == 0) return true;

        priorities.Sort();
        if (reverseOrder) priorities.Reverse();

        waypoints = new List<Transform>(priorities.Count);
        for (int p = 0; p < priorities.Count; p++)
        {
            int prio = priorities[p];
            for (int i = 0; i < subEntries.Count; i++)
            {
                SubEntryLink link = subEntries[i];
                if (link == null || link.priority != prio || link.waypoint == null) continue;
                if (owner.TryResolveLinkedPlatformEntry(link, refPos, out _, out _)) continue;
                waypoints.Add(link.waypoint);
                break;
            }
        }

        return true;
    }

    static float ComputeSegmentCost(Vector3 fromPos, List<Transform> intermediates, Vector3 toPos)
    {
        float total = 0f;
        Vector3 cursor = fromPos;
        if (intermediates != null)
        {
            for (int i = 0; i < intermediates.Count; i++)
            {
                if (intermediates[i] == null) continue;
                total += Vector2.Distance(cursor, intermediates[i].position);
                cursor = intermediates[i].position;
            }
        }
        total += Vector2.Distance(cursor, toPos);
        return total;
    }

    /// <summary>
    /// Returns true if there is a valid path (following forward links and bidirectional reverse links)
    /// from this platform to <paramref name="targetPlatform"/>, optionally avoiding <paramref name="avoidIntermediatePlatform"/>
    /// and excluding <paramref name="forbiddenTargetEntryIndex"/> as a valid entry on <paramref name="targetPlatform"/>.
    /// </summary>
    public bool HasPathTo(
        PlatformEntries targetPlatform,
        PlatformEntries avoidIntermediatePlatform = null,
        int forbiddenTargetEntryIndex = -1)
    {
        if (targetPlatform == null) return false;
        if (targetPlatform == this) return true;
        if (entries == null || entries.Count == 0) return false;

        EnsureRegistryPopulated(false);

        var visited = new HashSet<(PlatformEntries, int)>();
        var queue = new Queue<(PlatformEntries, int)>();
        var edgeBuffer = new List<PlatformGraphEdge>();

        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] == null) continue;
            var startNode = (this, i);
            if (visited.Add(startNode))
                queue.Enqueue(startNode);
        }

        while (queue.Count > 0)
        {
            var (currPe, currIdx) = queue.Dequeue();

            // Intra-platform hops to other entries on the same platform
            if (currPe.entries != null)
            {
                for (int k = 0; k < currPe.entries.Count; k++)
                {
                    if (k == currIdx || currPe.entries[k] == null) continue;
                    var samePlatNode = (currPe, k);
                    if (visited.Add(samePlatNode))
                        queue.Enqueue(samePlatNode);
                }
            }

            currPe.CollectOutgoingEdges(currIdx, edgeBuffer);
            for (int e = 0; e < edgeBuffer.Count; e++)
            {
                PlatformGraphEdge edge = edgeBuffer[e];
                if (edge.targetPlatform == null) continue;
                if (edge.targetPlatform == targetPlatform)
                {
                    if (forbiddenTargetEntryIndex < 0 || edge.targetEntryIndex != forbiddenTargetEntryIndex)
                        return true;
                    // Never enter or traverse through targetPlatform via the forbidden entry
                    continue;
                }
                if (avoidIntermediatePlatform != null && edge.targetPlatform == avoidIntermediatePlatform)
                    continue;

                var nextNode = (edge.targetPlatform, edge.targetEntryIndex);
                if (visited.Add(nextNode))
                    queue.Enqueue(nextNode);
            }
        }

        return false;
    }

    /// <summary>
    /// Extracts the entry index of the last main entry belonging to <paramref name="platform"/>
    /// in <paramref name="steps"/> (used to identify which entry an enemy uses to exit a platform).
    /// </summary>
    public static bool TryGetLastMainEntryIndex(
        PlatformEntries platform,
        IReadOnlyList<EntryWaypointStep> steps,
        out int entryIndex)
    {
        entryIndex = -1;
        if (platform == null || steps == null || steps.Count == 0)
            return false;

        for (int i = steps.Count - 1; i >= 0; i--)
        {
            EntryWaypointStep step = steps[i];
            if (step.target == null) continue;
            if (step.ownerPlatform == platform && step.isPlatformMainEntry &&
                platform.TryGetEntryIndex(step.target, out entryIndex))
            {
                return true;
            }
        }

        return false;
    }

    bool TryResolveGraphPath(
        int targetEntryIndex,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        List<EntryWaypointStep> outSteps,
        PlatformEntries avoidIntermediatePlatform = null)
    {
        if (enemyCurrentPlatform == null || enemyCurrentPlatform == this) return false;
        if (enemyCurrentPlatform.entries == null || enemyCurrentPlatform.entries.Count == 0) return false;
        if (entries == null || targetEntryIndex < 0 || targetEntryIndex >= entries.Count || entries[targetEntryIndex] == null)
            return false;

        EnsureRegistryPopulated(false);

        var goal = (this, targetEntryIndex);
        var dist = new Dictionary<(PlatformEntries, int), float>();
        var prev = new Dictionary<(PlatformEntries, int), (PlatformEntries, int)>();
        var prevEdge = new Dictionary<(PlatformEntries, int), PlatformGraphEdge?>();
        var open = new List<(PlatformEntries, int)>();
        var closed = new HashSet<(PlatformEntries, int)>();
        var edgeBuffer = new List<PlatformGraphEdge>();

        for (int i = 0; i < enemyCurrentPlatform.entries.Count; i++)
        {
            Transform e = enemyCurrentPlatform.entries[i];
            if (e == null) continue;
            var startNode = (enemyCurrentPlatform, i);
            float startCost = Vector2.Distance(enemyPos, e.position);
            dist[startNode] = startCost;
            open.Add(startNode);
        }

        bool found = false;
        while (open.Count > 0)
        {
            int bestOpenIdx = 0;
            float bestDist = dist[open[0]];
            for (int i = 1; i < open.Count; i++)
            {
                float d = dist[open[i]];
                if (d < bestDist)
                {
                    bestDist = d;
                    bestOpenIdx = i;
                }
            }

            var current = open[bestOpenIdx];
            open.RemoveAt(bestOpenIdx);

            if (!closed.Add(current)) continue;
            if (current.Equals(goal))
            {
                found = true;
                break;
            }

            PlatformEntries currPe = current.Item1;
            int currIdx = current.Item2;
            Vector3 currPos = currPe.entries[currIdx].position;

            // Never traverse out of or across another entry of the targeted platform (an entry of the targeted platform is only valid as the final step)
            if (currPe == this)
                continue;

            // Intra-platform walking transitions
            if (currPe.entries != null)
            {
                for (int k = 0; k < currPe.entries.Count; k++)
                {
                    if (k == currIdx || currPe.entries[k] == null) continue;
                    var neighbor = (currPe, k);
                    if (closed.Contains(neighbor)) continue;

                    float alt = bestDist + Vector2.Distance(currPos, currPe.entries[k].position);
                    if (!dist.TryGetValue(neighbor, out float existing) || alt < existing)
                    {
                        dist[neighbor] = alt;
                        prev[neighbor] = current;
                        prevEdge[neighbor] = null;
                        if (!open.Contains(neighbor)) open.Add(neighbor);
                    }
                }
            }

            // Cross-platform transitions (forward + bidirectional reverse)
            currPe.CollectOutgoingEdges(currIdx, edgeBuffer);
            for (int e = 0; e < edgeBuffer.Count; e++)
            {
                PlatformGraphEdge edge = edgeBuffer[e];
                if (edge.targetPlatform == null || edge.targetPlatform.entries == null) continue;
                if (edge.targetEntryIndex < 0 || edge.targetEntryIndex >= edge.targetPlatform.entries.Count) continue;
                if (edge.targetPlatform.entries[edge.targetEntryIndex] == null) continue;

                // Never enter another entry of the targeted platform in the middle of the path
                if (edge.targetPlatform == this && edge.targetEntryIndex != targetEntryIndex)
                    continue;

                // Never traverse through avoidIntermediatePlatform as an intermediate stop
                if (avoidIntermediatePlatform != null &&
                    edge.targetPlatform == avoidIntermediatePlatform &&
                    edge.targetPlatform != this)
                {
                    continue;
                }

                var neighbor = (edge.targetPlatform, edge.targetEntryIndex);
                if (closed.Contains(neighbor)) continue;

                float alt = bestDist + edge.cost;
                if (!dist.TryGetValue(neighbor, out float existing) || alt < existing)
                {
                    dist[neighbor] = alt;
                    prev[neighbor] = current;
                    prevEdge[neighbor] = edge;
                    if (!open.Contains(neighbor)) open.Add(neighbor);
                }
            }
        }

        if (!found) return false;

        var chain = new List<(PlatformEntries pe, int idx)>();
        var cursor = goal;
        chain.Add(cursor);
        while (prev.TryGetValue(cursor, out var parent))
        {
            chain.Add(parent);
            cursor = parent;
        }
        chain.Reverse();

        for (int i = 0; i < chain.Count; i++)
        {
            var node = chain[i];
            if (i > 0 && prevEdge.TryGetValue(node, out PlatformGraphEdge? usedEdge) && usedEdge.HasValue)
            {
                var intermediates = usedEdge.Value.intermediateWaypoints;
                if (intermediates != null)
                {
                    for (int w = 0; w < intermediates.Count; w++)
                    {
                        Transform wp = intermediates[w];
                        if (wp != null && !IsDuplicateConsecutiveTarget(outSteps, wp))
                        {
                            outSteps.Add(new EntryWaypointStep
                            {
                                target = wp,
                                ownerPlatform = usedEdge.Value.intermediateOwner,
                                isPlatformMainEntry = false
                            });
                        }
                    }
                }
            }

            Transform entryTf = node.pe.entries[node.idx];
            if (entryTf != null && !IsDuplicateConsecutiveTarget(outSteps, entryTf))
            {
                outSteps.Add(new EntryWaypointStep
                {
                    target = entryTf,
                    ownerPlatform = node.pe,
                    isPlatformMainEntry = true
                });
            }
        }

        if (ContainsTargetPlatformEntryBeforeEnd(this, outSteps))
        {
            outSteps.Clear();
            return false;
        }

        return outSteps.Count > 0;
    }

    /// <summary>
    /// Returns true if any step before the final step in <paramref name="steps"/> is an entry of <paramref name="targetPlatform"/>.
    /// Entries of the targeted platform are only valid as the final element in the queue.
    /// </summary>
    public static bool ContainsTargetPlatformEntryBeforeEnd(
        PlatformEntries targetPlatform,
        IReadOnlyList<EntryWaypointStep> steps)
    {
        if (targetPlatform == null || steps == null || steps.Count <= 1)
            return false;

        for (int i = 0; i < steps.Count - 1; i++)
        {
            EntryWaypointStep step = steps[i];
            if (step.target == null) continue;
            if (step.isPlatformMainEntry && step.ownerPlatform == targetPlatform)
                return true;
            if (targetPlatform.TryGetEntryIndex(step.target, out _))
                return true;
        }
        return false;
    }

    struct GraphChainStep
    {
        public PlatformEntries pe;
        public int idx;
        public PlatformGraphEdge? incomingEdge;
        public float stepCost;
    }

    /// <summary>
    /// Computes the percentage of waypoint overlap between two resolved platform paths:
    /// shared unique waypoints divided by the smaller path's unique waypoint count * 100.
    /// </summary>
    public static float ComputeWaypointPathSimilarityPercent(
        IReadOnlyList<EntryWaypointStep> pathA,
        IReadOnlyList<EntryWaypointStep> pathB)
    {
        if (pathA == null || pathB == null || pathA.Count == 0 || pathB.Count == 0)
            return 0f;

        var setA = new HashSet<Transform>();
        for (int i = 0; i < pathA.Count; i++)
        {
            if (pathA[i].target != null)
                setA.Add(pathA[i].target);
        }

        var setB = new HashSet<Transform>();
        for (int i = 0; i < pathB.Count; i++)
        {
            if (pathB[i].target != null)
                setB.Add(pathB[i].target);
        }

        int minLen = Mathf.Min(setA.Count, setB.Count);
        if (minLen <= 0) return 0f;

        int sharedCount = 0;
        foreach (Transform t in setA)
        {
            if (setB.Contains(t))
                sharedCount++;
        }

        return (sharedCount / (float)minLen) * 100f;
    }

    /// <summary>
    /// Computes total Euclidean 2D distance from <paramref name="fromPos"/> through remaining
    /// <paramref name="steps"/> starting at <paramref name="startIndex"/> and ending at <paramref name="endPos"/>.
    /// </summary>
    public static float ComputeRemainingPathCost(
        Vector3 fromPos,
        IReadOnlyList<EntryWaypointStep> steps,
        int startIndex,
        Vector3 endPos)
    {
        float total = 0f;
        Vector3 cursor = fromPos;
        if (steps != null)
        {
            int start = Mathf.Max(0, startIndex);
            for (int i = start; i < steps.Count; i++)
            {
                Transform t = steps[i].target;
                if (t == null) continue;
                total += Vector2.Distance(cursor, t.position);
                cursor = t.position;
            }
        }
        total += Vector2.Distance(cursor, endPos);
        return total;
    }

    /// <summary>
    /// Finds up to <paramref name="maxPaths"/> loopless candidate paths from <paramref name="enemyPos"/>
    /// (optionally on <paramref name="enemyCurrentPlatform"/>) to an entry on this platform (or specifically
    /// <paramref name="requiredTargetEntryIndex"/> when &gt;= 0) and onward to <paramref name="playerGoalPos"/>,
    /// sorted in ascending order of total distance cost.
    /// </summary>
    public void FindKShortestPathsToPlatform(
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        Vector3 playerGoalPos,
        int maxPaths,
        List<CandidatePlatformPath> outPaths,
        PlatformEntries avoidIntermediatePlatform = null,
        int requiredTargetEntryIndex = -1)
    {
        if (outPaths == null) return;
        outPaths.Clear();

        if (maxPaths <= 0 || entries == null || entries.Count == 0)
            return;
        if (requiredTargetEntryIndex >= 0 &&
            (requiredTargetEntryIndex >= entries.Count || entries[requiredTargetEntryIndex] == null))
            return;

        EnsureRegistryPopulated(false);

        if (enemyCurrentPlatform != null &&
            enemyCurrentPlatform != this &&
            enemyCurrentPlatform.entries != null &&
            enemyCurrentPlatform.entries.Count > 0)
        {
            FindKShortestGraphPaths(
                enemyPos,
                enemyCurrentPlatform,
                playerGoalPos,
                maxPaths,
                outPaths,
                avoidIntermediatePlatform,
                requiredTargetEntryIndex);
        }

        if (outPaths.Count == 0)
        {
            FindKShortestRecursiveFallbackPaths(
                enemyPos,
                enemyCurrentPlatform,
                playerGoalPos,
                maxPaths,
                outPaths,
                avoidIntermediatePlatform,
                requiredTargetEntryIndex);
        }
    }

    void FindKShortestGraphPaths(
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        Vector3 playerGoalPos,
        int maxPaths,
        List<CandidatePlatformPath> outPaths,
        PlatformEntries avoidIntermediatePlatform,
        int requiredTargetEntryIndex)
    {
        var startNode = ((PlatformEntries)null, -1);
        var goalNode = ((PlatformEntries)null, -2);

        var acceptedChains = new List<(List<GraphChainStep> chain, float cost)>();
        var candidatePool = new List<(List<GraphChainStep> chain, float cost)>();
        var bannedNodes = new HashSet<(PlatformEntries, int)>();
        var bannedEdges = new HashSet<((PlatformEntries, int), (PlatformEntries, int))>();
        var edgeBuffer = new List<PlatformGraphEdge>();

        if (!TryFindShortestGraphChain(
                startNode,
                startNode,
                goalNode,
                enemyPos,
                enemyCurrentPlatform,
                playerGoalPos,
                avoidIntermediatePlatform,
                requiredTargetEntryIndex,
                null,
                null,
                edgeBuffer,
                out List<GraphChainStep> shortestChain,
                out float shortestCost))
        {
            return;
        }

        acceptedChains.Add((shortestChain, shortestCost));

        for (int k = 1; k < maxPaths; k++)
        {
            List<GraphChainStep> prevChain = acceptedChains[k - 1].chain;

            for (int spurIdx = 0; spurIdx < prevChain.Count - 1; spurIdx++)
            {
                var spurNode = (prevChain[spurIdx].pe, prevChain[spurIdx].idx);

                bannedNodes.Clear();
                for (int i = 0; i < spurIdx; i++)
                {
                    bannedNodes.Add((prevChain[i].pe, prevChain[i].idx));
                }

                bannedEdges.Clear();
                for (int a = 0; a < acceptedChains.Count; a++)
                {
                    List<GraphChainStep> otherChain = acceptedChains[a].chain;
                    if (otherChain.Count > spurIdx + 1 && ChainsSharePrefix(prevChain, otherChain, spurIdx))
                    {
                        var nextKey = (otherChain[spurIdx + 1].pe, otherChain[spurIdx + 1].idx);
                        bannedEdges.Add((spurNode, nextKey));
                    }
                }

                if (TryFindShortestGraphChain(
                        spurNode,
                        startNode,
                        goalNode,
                        enemyPos,
                        enemyCurrentPlatform,
                        playerGoalPos,
                        avoidIntermediatePlatform,
                        requiredTargetEntryIndex,
                        bannedNodes,
                        bannedEdges,
                        edgeBuffer,
                        out List<GraphChainStep> spurChain,
                        out float spurCost))
                {
                    var totalChain = new List<GraphChainStep>(spurIdx + spurChain.Count);
                    float rootCost = 0f;
                    for (int i = 0; i <= spurIdx; i++)
                    {
                        totalChain.Add(prevChain[i]);
                        rootCost += prevChain[i].stepCost;
                    }
                    for (int i = 1; i < spurChain.Count; i++)
                    {
                        totalChain.Add(spurChain[i]);
                    }

                    float totalCost = rootCost + spurCost;
                    if (!ContainsMatchingChain(acceptedChains, totalChain) &&
                        !ContainsMatchingChain(candidatePool, totalChain))
                    {
                        candidatePool.Add((totalChain, totalCost));
                    }
                }
            }

            if (candidatePool.Count == 0) break;

            int bestIdx = 0;
            for (int i = 1; i < candidatePool.Count; i++)
            {
                if (candidatePool[i].cost < candidatePool[bestIdx].cost)
                {
                    bestIdx = i;
                }
            }

            acceptedChains.Add(candidatePool[bestIdx]);
            candidatePool.RemoveAt(bestIdx);
        }

        for (int a = 0; a < acceptedChains.Count; a++)
        {
            List<GraphChainStep> chain = acceptedChains[a].chain;
            var steps = new List<EntryWaypointStep>();
            int finalEntryIdx = -1;

            for (int i = 0; i < chain.Count; i++)
            {
                GraphChainStep node = chain[i];
                if (node.pe == null) continue;

                if (node.incomingEdge.HasValue)
                {
                    List<Transform> intermediates = node.incomingEdge.Value.intermediateWaypoints;
                    if (intermediates != null)
                    {
                        for (int w = 0; w < intermediates.Count; w++)
                        {
                            Transform wp = intermediates[w];
                            if (wp != null && !IsDuplicateConsecutiveTarget(steps, wp))
                            {
                                steps.Add(new EntryWaypointStep
                                {
                                    target = wp,
                                    ownerPlatform = node.incomingEdge.Value.intermediateOwner,
                                    isPlatformMainEntry = false
                                });
                            }
                        }
                    }
                }

                if (node.pe.entries != null && node.idx >= 0 && node.idx < node.pe.entries.Count)
                {
                    Transform entryTf = node.pe.entries[node.idx];
                    if (entryTf != null && !IsDuplicateConsecutiveTarget(steps, entryTf))
                    {
                        steps.Add(new EntryWaypointStep
                        {
                            target = entryTf,
                            ownerPlatform = node.pe,
                            isPlatformMainEntry = true
                        });
                    }
                }

                if (node.pe == this)
                {
                    finalEntryIdx = node.idx;
                }
            }

            if (steps.Count > 0 &&
                finalEntryIdx >= 0 &&
                !ContainsTargetPlatformEntryBeforeEnd(this, steps) &&
                !ContainsMatchingSteps(outPaths, steps))
            {
                outPaths.Add(new CandidatePlatformPath
                {
                    targetPlatform = this,
                    targetEntryIndex = finalEntryIdx,
                    steps = steps,
                    totalCost = acceptedChains[a].cost
                });
            }
        }
    }

    bool TryFindShortestGraphChain(
        (PlatformEntries pe, int idx) sourceNode,
        (PlatformEntries pe, int idx) virtualStart,
        (PlatformEntries pe, int idx) virtualGoal,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        Vector3 playerGoalPos,
        PlatformEntries avoidIntermediatePlatform,
        int requiredTargetEntryIndex,
        HashSet<(PlatformEntries, int)> bannedNodes,
        HashSet<((PlatformEntries, int), (PlatformEntries, int))> bannedEdges,
        List<PlatformGraphEdge> edgeBuffer,
        out List<GraphChainStep> outChain,
        out float outCost)
    {
        outChain = null;
        outCost = float.MaxValue;

        var dist = new Dictionary<(PlatformEntries, int), float>();
        var prev = new Dictionary<(PlatformEntries, int), (PlatformEntries, int)>();
        var prevEdge = new Dictionary<(PlatformEntries, int), PlatformGraphEdge?>();
        var prevStepCost = new Dictionary<(PlatformEntries, int), float>();
        var open = new List<(PlatformEntries, int)>();
        var closed = new HashSet<(PlatformEntries, int)>();

        dist[sourceNode] = 0f;
        open.Add(sourceNode);

        bool found = false;
        while (open.Count > 0)
        {
            int bestOpenIdx = 0;
            float bestDist = dist[open[0]];
            for (int i = 1; i < open.Count; i++)
            {
                float d = dist[open[i]];
                if (d < bestDist)
                {
                    bestDist = d;
                    bestOpenIdx = i;
                }
            }

            var current = open[bestOpenIdx];
            open.RemoveAt(bestOpenIdx);

            if (!closed.Add(current)) continue;
            if (current.Equals(virtualGoal))
            {
                found = true;
                outCost = bestDist;
                break;
            }

            if (current.Equals(virtualStart))
            {
                for (int i = 0; i < enemyCurrentPlatform.entries.Count; i++)
                {
                    Transform e = enemyCurrentPlatform.entries[i];
                    if (e == null) continue;
                    var neighbor = (enemyCurrentPlatform, i);
                    float edgeCost = Vector2.Distance(enemyPos, e.position);
                    RelaxGraphNeighbor(current, neighbor, edgeCost, null, bestDist, bannedNodes, bannedEdges, closed, dist, prev, prevEdge, prevStepCost, open);
                }
                continue;
            }

            PlatformEntries currPe = current.Item1;
            int currIdx = current.Item2;
            if (currPe == null || currPe.entries == null || currIdx < 0 || currIdx >= currPe.entries.Count || currPe.entries[currIdx] == null)
                continue;

            Vector3 currPos = currPe.entries[currIdx].position;

            // Once on the destination platform, transition directly to virtualGoal so paths don't wander across destination entries
            if (currPe == this)
            {
                if (requiredTargetEntryIndex < 0 || currIdx == requiredTargetEntryIndex)
                {
                    float goalEdgeCost = Vector2.Distance(currPos, playerGoalPos);
                    RelaxGraphNeighbor(current, virtualGoal, goalEdgeCost, null, bestDist, bannedNodes, bannedEdges, closed, dist, prev, prevEdge, prevStepCost, open);
                }
                continue;
            }

            // Intra-platform walking transitions
            for (int k = 0; k < currPe.entries.Count; k++)
            {
                if (k == currIdx || currPe.entries[k] == null) continue;
                var neighbor = (currPe, k);
                float edgeCost = Vector2.Distance(currPos, currPe.entries[k].position);
                RelaxGraphNeighbor(current, neighbor, edgeCost, null, bestDist, bannedNodes, bannedEdges, closed, dist, prev, prevEdge, prevStepCost, open);
            }

            // Cross-platform transitions (forward + bidirectional reverse)
            currPe.CollectOutgoingEdges(currIdx, edgeBuffer);
            for (int e = 0; e < edgeBuffer.Count; e++)
            {
                PlatformGraphEdge edge = edgeBuffer[e];
                if (edge.targetPlatform == null || edge.targetPlatform.entries == null) continue;
                if (edge.targetEntryIndex < 0 || edge.targetEntryIndex >= edge.targetPlatform.entries.Count) continue;
                if (edge.targetPlatform.entries[edge.targetEntryIndex] == null) continue;

                if (edge.targetPlatform == this &&
                    requiredTargetEntryIndex >= 0 &&
                    edge.targetEntryIndex != requiredTargetEntryIndex)
                {
                    continue;
                }

                if (avoidIntermediatePlatform != null &&
                    edge.targetPlatform == avoidIntermediatePlatform &&
                    edge.targetPlatform != this)
                {
                    continue;
                }

                var neighbor = (edge.targetPlatform, edge.targetEntryIndex);
                RelaxGraphNeighbor(current, neighbor, edge.cost, edge, bestDist, bannedNodes, bannedEdges, closed, dist, prev, prevEdge, prevStepCost, open);
            }
        }

        if (!found) return false;

        outChain = new List<GraphChainStep>();
        var cursor = virtualGoal;
        while (true)
        {
            prevEdge.TryGetValue(cursor, out PlatformGraphEdge? incEdge);
            prevStepCost.TryGetValue(cursor, out float sCost);
            outChain.Add(new GraphChainStep
            {
                pe = cursor.Item1,
                idx = cursor.Item2,
                incomingEdge = incEdge,
                stepCost = sCost
            });

            if (cursor.Equals(sourceNode)) break;
            if (!prev.TryGetValue(cursor, out cursor)) return false;
        }
        outChain.Reverse();
        return true;
    }

    static void RelaxGraphNeighbor(
        (PlatformEntries, int) current,
        (PlatformEntries, int) neighbor,
        float edgeCost,
        PlatformGraphEdge? edgeData,
        float currentDist,
        HashSet<(PlatformEntries, int)> bannedNodes,
        HashSet<((PlatformEntries, int), (PlatformEntries, int))> bannedEdges,
        HashSet<(PlatformEntries, int)> closed,
        Dictionary<(PlatformEntries, int), float> dist,
        Dictionary<(PlatformEntries, int), (PlatformEntries, int)> prev,
        Dictionary<(PlatformEntries, int), PlatformGraphEdge?> prevEdge,
        Dictionary<(PlatformEntries, int), float> prevStepCost,
        List<(PlatformEntries, int)> open)
    {
        if (closed.Contains(neighbor)) return;
        if (bannedNodes != null && bannedNodes.Contains(neighbor)) return;
        if (bannedEdges != null && bannedEdges.Contains((current, neighbor))) return;

        float alt = currentDist + edgeCost;
        if (!dist.TryGetValue(neighbor, out float existing) || alt < existing)
        {
            dist[neighbor] = alt;
            prev[neighbor] = current;
            prevEdge[neighbor] = edgeData;
            prevStepCost[neighbor] = edgeCost;
            if (!open.Contains(neighbor)) open.Add(neighbor);
        }
    }

    static bool ChainsSharePrefix(List<GraphChainStep> a, List<GraphChainStep> b, int lastIdx)
    {
        if (a.Count <= lastIdx || b.Count <= lastIdx) return false;
        for (int i = 0; i <= lastIdx; i++)
        {
            if (a[i].pe != b[i].pe || a[i].idx != b[i].idx)
                return false;
        }
        return true;
    }

    static bool ContainsMatchingChain(List<(List<GraphChainStep> chain, float cost)> list, List<GraphChainStep> candidate)
    {
        for (int i = 0; i < list.Count; i++)
        {
            List<GraphChainStep> existing = list[i].chain;
            if (existing.Count != candidate.Count) continue;
            bool match = true;
            for (int j = 0; j < existing.Count; j++)
            {
                if (existing[j].pe != candidate[j].pe || existing[j].idx != candidate[j].idx)
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
    }

    static bool ContainsMatchingSteps(List<CandidatePlatformPath> paths, List<EntryWaypointStep> candidateSteps)
    {
        for (int i = 0; i < paths.Count; i++)
        {
            List<EntryWaypointStep> existing = paths[i].steps;
            if (existing == null || existing.Count != candidateSteps.Count) continue;
            bool match = true;
            for (int j = 0; j < existing.Count; j++)
            {
                if (existing[j].target != candidateSteps[j].target)
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
    }

    void FindKShortestRecursiveFallbackPaths(
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        Vector3 playerGoalPos,
        int maxPaths,
        List<CandidatePlatformPath> outPaths,
        PlatformEntries avoidIntermediatePlatform,
        int requiredTargetEntryIndex)
    {
        var allCandidates = new List<CandidatePlatformPath>();
        int perEntryLimit = Mathf.Max(4, maxPaths * 2);

        int startEntry = requiredTargetEntryIndex >= 0 ? requiredTargetEntryIndex : 0;
        int endEntry = requiredTargetEntryIndex >= 0 ? requiredTargetEntryIndex + 1 : entries.Count;

        for (int entryIdx = startEntry; entryIdx < endEntry; entryIdx++)
        {
            if (entryIdx < 0 || entryIdx >= entries.Count || entries[entryIdx] == null) continue;

            var visited = new HashSet<(PlatformEntries, int)>();
            var enumeratedBranches = new List<List<EntryWaypointStep>>();
            EnumerateRecursiveEntryPaths(
                entryIdx,
                enemyCurrentPlatform,
                visited,
                enumeratedBranches,
                perEntryLimit,
                avoidIntermediatePlatform,
                this);

            for (int b = 0; b < enumeratedBranches.Count; b++)
            {
                List<EntryWaypointStep> branchSteps = enumeratedBranches[b];
                if (branchSteps == null || branchSteps.Count == 0) continue;
                if (ContainsTargetPlatformEntryBeforeEnd(this, branchSteps)) continue;

                float totalCost = ComputeRemainingPathCost(enemyPos, branchSteps, 0, playerGoalPos);
                if (!ContainsMatchingSteps(allCandidates, branchSteps))
                {
                    allCandidates.Add(new CandidatePlatformPath
                    {
                        targetPlatform = this,
                        targetEntryIndex = entryIdx,
                        steps = branchSteps,
                        totalCost = totalCost
                    });
                }
            }
        }

        allCandidates.Sort((a, b) => a.totalCost.CompareTo(b.totalCost));
        int count = Mathf.Min(maxPaths, allCandidates.Count);
        for (int i = 0; i < count; i++)
        {
            outPaths.Add(allCandidates[i]);
        }
    }

    void EnumerateRecursiveEntryPaths(
        int entryIndex,
        PlatformEntries enemyCurrentPlatform,
        HashSet<(PlatformEntries, int)> visited,
        List<List<EntryWaypointStep>> outStepLists,
        int maxBranchResults,
        PlatformEntries avoidIntermediatePlatform,
        PlatformEntries rootTargetPlatform)
    {
        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count) return;
        Transform mainEntry = entries[entryIndex];
        if (mainEntry == null) return;
        if (!visited.Add((this, entryIndex))) return;

        var activePrefixes = new List<(List<EntryWaypointStep> steps, HashSet<(PlatformEntries, int)> vis)>
        {
            (new List<EntryWaypointStep>(), new HashSet<(PlatformEntries, int)>(visited))
        };

        if (this != enemyCurrentPlatform && entryConfigs != null && entryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[entryIndex]?.subEntries;
            if (subEntries != null && subEntries.Count > 0)
            {
                List<int> distinctPriorities = CollectDistinctPriorities(subEntries);
                var groupLinks = new List<SubEntryLink>();

                for (int pIdx = 0; pIdx < distinctPriorities.Count; pIdx++)
                {
                    int prio = distinctPriorities[pIdx];
                    groupLinks.Clear();
                    bool hadAnyValidLinkInGroup = false;

                    for (int i = 0; i < subEntries.Count; i++)
                    {
                        SubEntryLink link = subEntries[i];
                        if (link == null || link.priority != prio) continue;
                        if (!IsSubEntryValid(link, mainEntry.position)) continue;
                        hadAnyValidLinkInGroup = true;

                        if (TryResolveLinkedPlatformEntry(link, mainEntry.position, out PlatformEntries linkedPe, out _))
                        {
                            if ((avoidIntermediatePlatform != null && linkedPe == avoidIntermediatePlatform) ||
                                (rootTargetPlatform != null && linkedPe == rootTargetPlatform))
                            {
                                continue;
                            }
                        }
                        else if (rootTargetPlatform != null && link.waypoint != null && rootTargetPlatform.TryGetEntryIndex(link.waypoint, out _))
                        {
                            continue;
                        }

                        groupLinks.Add(link);
                    }

                    // If a required priority group only had links routing through the targeted platform, this branch is invalid
                    if (hadAnyValidLinkInGroup && groupLinks.Count == 0)
                        return;
                    if (groupLinks.Count == 0) continue;

                    var nextPrefixes = new List<(List<EntryWaypointStep> steps, HashSet<(PlatformEntries, int)> vis)>();
                    for (int p = 0; p < activePrefixes.Count; p++)
                    {
                        var prefix = activePrefixes[p];
                        for (int g = 0; g < groupLinks.Count; g++)
                        {
                            SubEntryLink link = groupLinks[g];
                            var branchBranches = new List<List<EntryWaypointStep>>();
                            var linkVisited = new HashSet<(PlatformEntries, int)>(prefix.vis);

                            if (TryResolveLinkedPlatformEntry(link, mainEntry.position, out PlatformEntries linkedPe, out int linkedIdx))
                            {
                                if ((avoidIntermediatePlatform != null && linkedPe == avoidIntermediatePlatform) ||
                                    (rootTargetPlatform != null && linkedPe == rootTargetPlatform))
                                    continue;

                                if (link.expandLinkedSubEntries && linkedPe != enemyCurrentPlatform)
                                {
                                    linkedPe.EnumerateRecursiveEntryPaths(
                                        linkedIdx,
                                        enemyCurrentPlatform,
                                        linkVisited,
                                        branchBranches,
                                        maxBranchResults,
                                        avoidIntermediatePlatform,
                                        rootTargetPlatform);
                                }
                                else if (linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count)
                                {
                                    Transform linkedTarget = linkedPe.entries[linkedIdx];
                                    if (linkedTarget != null)
                                    {
                                        branchBranches.Add(new List<EntryWaypointStep>
                                        {
                                            new EntryWaypointStep
                                            {
                                                target = linkedTarget,
                                                ownerPlatform = linkedPe,
                                                isPlatformMainEntry = true
                                            }
                                        });
                                    }
                                }
                            }
                            else if (link.waypoint != null)
                            {
                                if (rootTargetPlatform != null && rootTargetPlatform.TryGetEntryIndex(link.waypoint, out _))
                                    continue;

                                branchBranches.Add(new List<EntryWaypointStep>
                                {
                                    new EntryWaypointStep
                                    {
                                        target = link.waypoint,
                                        ownerPlatform = this,
                                        isPlatformMainEntry = false
                                    }
                                });
                            }

                            for (int b = 0; b < branchBranches.Count; b++)
                            {
                                var combined = new List<EntryWaypointStep>(prefix.steps.Count + branchBranches[b].Count);
                                combined.AddRange(prefix.steps);
                                for (int s = 0; s < branchBranches[b].Count; s++)
                                {
                                    if (branchBranches[b][s].target != null && !IsDuplicateConsecutiveTarget(combined, branchBranches[b][s].target))
                                    {
                                        combined.Add(branchBranches[b][s]);
                                    }
                                }
                                nextPrefixes.Add((combined, linkVisited));
                                if (nextPrefixes.Count >= maxBranchResults) break;
                            }

                            if (nextPrefixes.Count >= maxBranchResults) break;
                        }

                        if (nextPrefixes.Count >= maxBranchResults) break;
                    }

                    if (nextPrefixes.Count == 0)
                        return;

                    activePrefixes = nextPrefixes;
                }
            }
        }

        for (int p = 0; p < activePrefixes.Count; p++)
        {
            List<EntryWaypointStep> list = activePrefixes[p].steps;
            if (!IsDuplicateConsecutiveTarget(list, mainEntry))
            {
                list.Add(new EntryWaypointStep
                {
                    target = mainEntry,
                    ownerPlatform = this,
                    isPlatformMainEntry = true
                });
            }
            outStepLists.Add(list);
            if (outStepLists.Count >= maxBranchResults) break;
        }
    }

    /// <summary>
    /// Resolves the full ordered approach path (Priority 0 -> Priority 1 -> ... -> Entry_{entryIndex}),
    /// using the bidirectional platform graph when the enemy is on a known platform and falling back to
    /// recursive sub-entry expansion otherwise. When <paramref name="avoidIntermediatePlatform"/> is set,
    /// that platform is excluded from being used as an intermediate stop along the path.
    /// </summary>
    public void ResolveEntryPath(
        int entryIndex,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        List<EntryWaypointStep> outSteps,
        PlatformEntries avoidIntermediatePlatform = null)
    {
        if (outSteps == null) return;
        outSteps.Clear();

        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return;

        if (enemyCurrentPlatform != null && enemyCurrentPlatform != this &&
            TryResolveGraphPath(entryIndex, enemyPos, enemyCurrentPlatform, outSteps, avoidIntermediatePlatform))
        {
            return;
        }

        var visited = new HashSet<(PlatformEntries, int)>();
        ResolveEntryPathRecursive(entryIndex, enemyPos, enemyCurrentPlatform, visited, outSteps, avoidIntermediatePlatform, this);
        if (ContainsTargetPlatformEntryBeforeEnd(this, outSteps))
        {
            outSteps.Clear();
        }
    }

    void ResolveEntryPathRecursive(
        int entryIndex,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        HashSet<(PlatformEntries, int)> visited,
        List<EntryWaypointStep> outSteps,
        PlatformEntries avoidIntermediatePlatform = null,
        PlatformEntries rootTargetPlatform = null)
    {
        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count) return;
        Transform mainEntry = entries[entryIndex];
        if (mainEntry == null) return;

        if (!visited.Add((this, entryIndex))) return;

        // Only expand this platform's own approach sub-entries if the enemy is not already standing on this platform
        if (this != enemyCurrentPlatform && entryConfigs != null && entryIndex < entryConfigs.Count)
        {
            var subEntries = entryConfigs[entryIndex]?.subEntries;
            if (subEntries != null && subEntries.Count > 0)
            {
                List<int> distinctPriorities = CollectDistinctPriorities(subEntries);
                var groupLinks = new List<SubEntryLink>();

                for (int pIdx = 0; pIdx < distinctPriorities.Count; pIdx++)
                {
                    int prio = distinctPriorities[pIdx];
                    groupLinks.Clear();

                    for (int i = 0; i < subEntries.Count; i++)
                    {
                        SubEntryLink link = subEntries[i];
                        if (link == null || link.priority != prio) continue;
                        if (TryResolveLinkedPlatformEntry(link, mainEntry.position, out PlatformEntries linkedPe, out _))
                        {
                            if ((avoidIntermediatePlatform != null && linkedPe == avoidIntermediatePlatform) ||
                                (rootTargetPlatform != null && linkedPe == rootTargetPlatform))
                            {
                                continue;
                            }
                        }
                        else if (rootTargetPlatform != null && link.waypoint != null && rootTargetPlatform.TryGetEntryIndex(link.waypoint, out _))
                        {
                            continue;
                        }
                        if (IsSubEntryValid(link, mainEntry.position))
                            groupLinks.Add(link);
                    }

                    if (groupLinks.Count == 0) continue;

                    if (groupLinks.Count == 1)
                    {
                        ResolveSingleSubEntryLink(groupLinks[0], mainEntry.position, enemyPos, enemyCurrentPlatform, visited, outSteps, avoidIntermediatePlatform, rootTargetPlatform);
                    }
                    else
                    {
                        Vector3 fromPos = outSteps.Count > 0 && outSteps[outSteps.Count - 1].target != null
                            ? outSteps[outSteps.Count - 1].target.position
                            : enemyPos;

                        ResolveBestAlternativeInGroup(groupLinks, mainEntry.position, fromPos, enemyPos, enemyCurrentPlatform, visited, outSteps, avoidIntermediatePlatform, rootTargetPlatform);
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

    bool IsSubEntryValid(SubEntryLink link, Vector3 referencePos)
    {
        if (link == null) return false;
        if (TryResolveLinkedPlatformEntry(link, referencePos, out PlatformEntries linkedPe, out int linkedIdx))
        {
            return linkedPe != null && linkedPe.entries != null && linkedIdx >= 0 && linkedIdx < linkedPe.entries.Count && linkedPe.entries[linkedIdx] != null;
        }
        return link.waypoint != null;
    }

    static List<int> CollectDistinctPriorities(List<SubEntryLink> subEntries)
    {
        var priorities = new List<int>();
        if (subEntries == null) return priorities;

        for (int i = 0; i < subEntries.Count; i++)
        {
            SubEntryLink link = subEntries[i];
            if (link == null) continue;
            if (!priorities.Contains(link.priority))
                priorities.Add(link.priority);
        }

        priorities.Sort();
        return priorities;
    }

    void ResolveSingleSubEntryLink(
        SubEntryLink link,
        Vector3 mainEntryPos,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        HashSet<(PlatformEntries, int)> visited,
        List<EntryWaypointStep> outSteps,
        PlatformEntries avoidIntermediatePlatform = null,
        PlatformEntries rootTargetPlatform = null)
    {
        if (link == null) return;

        if (TryResolveLinkedPlatformEntry(link, mainEntryPos, out PlatformEntries linkedPe, out int linkedIdx))
        {
            if ((avoidIntermediatePlatform != null && linkedPe == avoidIntermediatePlatform) ||
                (rootTargetPlatform != null && linkedPe == rootTargetPlatform))
                return;

            if (link.expandLinkedSubEntries && linkedPe != enemyCurrentPlatform)
            {
                linkedPe.ResolveEntryPathRecursive(linkedIdx, enemyPos, enemyCurrentPlatform, visited, outSteps, avoidIntermediatePlatform, rootTargetPlatform);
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
            if (rootTargetPlatform != null && rootTargetPlatform.TryGetEntryIndex(link.waypoint, out _))
                return;

            outSteps.Add(new EntryWaypointStep
            {
                target = link.waypoint,
                ownerPlatform = this,
                isPlatformMainEntry = false
            });
        }
    }

    void ResolveBestAlternativeInGroup(
        List<SubEntryLink> groupLinks,
        Vector3 mainEntryPos,
        Vector3 fromPos,
        Vector3 enemyPos,
        PlatformEntries enemyCurrentPlatform,
        HashSet<(PlatformEntries, int)> visited,
        List<EntryWaypointStep> outSteps,
        PlatformEntries avoidIntermediatePlatform = null,
        PlatformEntries rootTargetPlatform = null)
    {
        List<EntryWaypointStep> bestSteps = null;
        HashSet<(PlatformEntries, int)> bestVisited = null;
        int bestTier = int.MaxValue;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < groupLinks.Count; i++)
        {
            SubEntryLink candidate = groupLinks[i];
            var candidateVisited = new HashSet<(PlatformEntries, int)>(visited);
            var candidateSteps = new List<EntryWaypointStep>();

            ResolveSingleSubEntryLink(candidate, mainEntryPos, enemyPos, enemyCurrentPlatform, candidateVisited, candidateSteps, avoidIntermediatePlatform, rootTargetPlatform);
            if (candidateSteps.Count == 0) continue;

            int tier = 2;
            if (enemyCurrentPlatform != null)
            {
                if (TryResolveLinkedPlatformEntry(candidate, mainEntryPos, out PlatformEntries linkedPe, out _) &&
                    linkedPe == enemyCurrentPlatform)
                {
                    tier = 0;
                }
                else
                {
                    for (int s = 0; s < candidateSteps.Count; s++)
                    {
                        if (candidateSteps[s].ownerPlatform == enemyCurrentPlatform)
                        {
                            tier = 1;
                            break;
                        }
                    }
                }
            }

            float totalDistance = ComputePathDistance(fromPos, candidateSteps, mainEntryPos);

            if (tier < bestTier || (tier == bestTier && totalDistance < bestDistance))
            {
                bestTier = tier;
                bestDistance = totalDistance;
                bestSteps = candidateSteps;
                bestVisited = candidateVisited;
            }
        }

        if (bestSteps != null)
        {
            for (int i = 0; i < bestSteps.Count; i++)
            {
                if (bestSteps[i].target != null && !IsDuplicateConsecutiveTarget(outSteps, bestSteps[i].target))
                {
                    outSteps.Add(bestSteps[i]);
                }
            }

            if (bestVisited != null)
            {
                visited.UnionWith(bestVisited);
            }
        }
    }

    static float ComputePathDistance(Vector3 fromPos, List<EntryWaypointStep> steps, Vector3 endPos)
    {
        float total = 0f;
        Vector3 cursor = fromPos;
        for (int i = 0; i < steps.Count; i++)
        {
            Transform t = steps[i].target;
            if (t == null) continue;
            total += Vector2.Distance(cursor, t.position);
            cursor = t.position;
        }
        total += Vector2.Distance(cursor, endPos);
        return total;
    }

    /// <summary>
    /// Returns true if <paramref name="targetPlatform"/> appears as a linked platform anywhere
    /// within Entry_{entryIndex}'s sub-entry graph (including same-priority alternative branches).
    /// </summary>
    public bool ContainsLinkedPlatformInEntry(int entryIndex, PlatformEntries targetPlatform)
    {
        if (targetPlatform == null) return false;
        var visited = new HashSet<(PlatformEntries, int)>();
        if (ContainsLinkedPlatformRecursive(entryIndex, targetPlatform, visited))
            return true;
        return targetPlatform.HasPathTo(this);
    }

    bool ContainsLinkedPlatformRecursive(int entryIndex, PlatformEntries targetPlatform, HashSet<(PlatformEntries, int)> visited)
    {
        if (entries == null || entryIndex < 0 || entryIndex >= entries.Count || entries[entryIndex] == null)
            return false;

        if (!visited.Add((this, entryIndex))) return false;

        if (entryConfigs == null || entryIndex >= entryConfigs.Count) return false;
        var subEntries = entryConfigs[entryIndex]?.subEntries;
        if (subEntries == null) return false;

        Vector3 refPos = entries[entryIndex].position;
        for (int i = 0; i < subEntries.Count; i++)
        {
            SubEntryLink link = subEntries[i];
            if (link == null) continue;
            if (TryResolveLinkedPlatformEntry(link, refPos, out PlatformEntries linkedPe, out int linkedIdx))
            {
                if (linkedPe == targetPlatform) return true;
                if (link.expandLinkedSubEntries && linkedPe.ContainsLinkedPlatformRecursive(linkedIdx, targetPlatform, visited))
                    return true;
            }
        }

        return false;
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

            // Sub-entry path gizmos grouped by ascending priority (P0 -> P1 -> ... -> Entry_i)
            if (entryConfigs == null || i >= entryConfigs.Count) continue;
            var subEntries = entryConfigs[i]?.subEntries;
            if (subEntries == null || subEntries.Count == 0) continue;

            List<int> distinctPriorities = CollectDistinctPriorities(subEntries);
            var prevGroupNodes = new List<(Vector3 pos, bool isLinked, bool oneDirectional)>();
            var currGroupNodes = new List<(Vector3 pos, bool isLinked, bool oneDirectional)>();

            for (int pIdx = 0; pIdx < distinctPriorities.Count; pIdx++)
            {
                int prio = distinctPriorities[pIdx];
                currGroupNodes.Clear();

                for (int s = 0; s < subEntries.Count; s++)
                {
                    SubEntryLink link = subEntries[s];
                    if (link == null || link.priority != prio) continue;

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

                    currGroupNodes.Add((subPos, isLinked, link.oneDirectional));
                }

                if (currGroupNodes.Count == 0) continue;

                if (prevGroupNodes.Count > 0)
                {
                    for (int a = 0; a < prevGroupNodes.Count; a++)
                    {
                        for (int b = 0; b < currGroupNodes.Count; b++)
                        {
                            Color segColor = (prevGroupNodes[a].isLinked || currGroupNodes[b].isLinked)
                                ? new Color(1f, 0.62f, 0.12f, 0.9f)
                                : new Color(0.15f, 0.85f, 1f, 0.9f);
                            bool isOneWay = prevGroupNodes[a].oneDirectional || currGroupNodes[b].oneDirectional;
                            if (isOneWay)
                                DrawGizmoArrow(prevGroupNodes[a].pos, currGroupNodes[b].pos, segColor);
                            else
                                DrawGizmoBidirectionalArrow(prevGroupNodes[a].pos, currGroupNodes[b].pos, segColor);
                        }
                    }
                }

                prevGroupNodes.Clear();
                prevGroupNodes.AddRange(currGroupNodes);
            }

            if (prevGroupNodes.Count > 0)
            {
                for (int a = 0; a < prevGroupNodes.Count; a++)
                {
                    Color finalColor = prevGroupNodes[a].isLinked
                        ? new Color(1f, 0.62f, 0.12f, 0.95f)
                        : new Color(0.15f, 1f, 0.65f, 0.95f);
                    if (prevGroupNodes[a].oneDirectional)
                        DrawGizmoArrow(prevGroupNodes[a].pos, e.position, finalColor);
                    else
                        DrawGizmoBidirectionalArrow(prevGroupNodes[a].pos, e.position, finalColor);
                }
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

    static void DrawGizmoBidirectionalArrow(Vector3 from, Vector3 to, Color color)
    {
        Gizmos.color = color;
        Gizmos.DrawLine(from, to);

        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len < 0.05f) return;

        Vector3 fwd = dir / len;
        Vector3 perp = new Vector3(-fwd.y, fwd.x, 0f);
        if (perp.sqrMagnitude < 0.001f) perp = Vector3.up;

        float headLen = Mathf.Min(0.28f, len * 0.25f);
        Vector3 tipFwd = Vector3.Lerp(from, to, 0.68f);
        Gizmos.DrawLine(tipFwd, tipFwd - fwd * headLen + perp * (headLen * 0.55f));
        Gizmos.DrawLine(tipFwd, tipFwd - fwd * headLen - perp * (headLen * 0.55f));

        Vector3 tipBack = Vector3.Lerp(from, to, 0.32f);
        Gizmos.DrawLine(tipBack, tipBack + fwd * headLen + perp * (headLen * 0.55f));
        Gizmos.DrawLine(tipBack, tipBack + fwd * headLen - perp * (headLen * 0.55f));
    }
}
