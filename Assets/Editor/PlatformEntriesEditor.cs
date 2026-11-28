using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlatformEntries))]
public class PlatformEntriesEditor : Editor
{
    readonly Dictionary<int, bool> entryFoldouts = new Dictionary<int, bool>();

    public override void OnInspectorGUI()
    {
        PlatformEntries pe = (PlatformEntries)target;
        serializedObject.Update();

        EditorGUILayout.LabelField("Entry Count & Placement", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("entryCount"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("edgeInset"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("verticalOffset"));
        bool placementChanged = EditorGUI.EndChangeCheck();

        if (placementChanged)
        {
            serializedObject.ApplyModifiedProperties();
            pe.SyncEntries(false);
            EditorUtility.SetDirty(pe);
        }

        if (GUILayout.Button("Reset Entry Positions to Edges"))
        {
            Undo.RecordObject(pe, "Reset Platform Entry Positions");
            if (pe.entries != null)
            {
                for (int i = 0; i < pe.entries.Count; i++)
                {
                    if (pe.entries[i] != null)
                        Undo.RecordObject(pe.entries[i], "Reset Platform Entry Positions");
                }
            }
            pe.SyncEntries(true);
            EditorUtility.SetDirty(pe);
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Entries & Approach Paths (Priority 0 → Priority 1 → ... → Entry)", EditorStyles.boldLabel);

        if (pe.entries == null || pe.entryConfigs == null || pe.entries.Count != pe.entryCount || pe.entryConfigs.Count != pe.entryCount)
        {
            pe.SyncEntries(false);
        }

        for (int i = 0; i < pe.entries.Count; i++)
        {
            DrawEntrySection(pe, i);
        }

        serializedObject.ApplyModifiedProperties();
    }

    void DrawEntrySection(PlatformEntries pe, int entryIndex)
    {
        Transform entryTransform = pe.entries[entryIndex];
        PlatformEntries.PlatformEntryConfig config = pe.entryConfigs[entryIndex];
        if (config == null)
        {
            config = new PlatformEntries.PlatformEntryConfig { entryTransform = entryTransform };
            pe.entryConfigs[entryIndex] = config;
        }
        if (config.subEntries == null)
            config.subEntries = new List<PlatformEntries.SubEntryLink>();

        if (!entryFoldouts.TryGetValue(entryIndex, out bool expanded))
            expanded = true;

        var priorityCounts = new Dictionary<int, int>();
        for (int s = 0; s < config.subEntries.Count; s++)
        {
            var l = config.subEntries[s];
            if (l == null) continue;
            if (priorityCounts.TryGetValue(l.priority, out int c))
                priorityCounts[l.priority] = c + 1;
            else
                priorityCounts[l.priority] = 1;
        }

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string stepSuffix = config.subEntries.Count > 1 && priorityCounts.Count < config.subEntries.Count
                    ? $" · {priorityCounts.Count} priority {(priorityCounts.Count == 1 ? "step" : "steps")}"
                    : "";
                string title = $"Entry {entryIndex}  ({config.subEntries.Count} sub-{(config.subEntries.Count == 1 ? "entry" : "entries")}{stepSuffix})";
                expanded = EditorGUILayout.Foldout(expanded, title, true, EditorStyles.foldoutHeader);
                entryFoldouts[entryIndex] = expanded;

                GUILayout.FlexibleSpace();
                if (!pe.IsSubEntriesSortedByPriority(entryIndex) && GUILayout.Button("Sort by Priority", GUILayout.Width(104)))
                {
                    Undo.RecordObject(pe, "Sort Sub-Entries by Priority");
                    pe.SortSubEntriesByPriority(entryIndex);
                    EditorUtility.SetDirty(pe);
                    SceneView.RepaintAll();
                }

                if (entryTransform != null && GUILayout.Button("Select", GUILayout.Width(54)))
                {
                    Selection.activeTransform = entryTransform;
                    SceneView.FrameLastActiveSceneView();
                }
            }

            if (!expanded) return;

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Main Entry", entryTransform, typeof(Transform), true);
            }

            if (pe.HasCycle(entryIndex))
            {
                EditorGUILayout.HelpBox(
                    "Circular forward platform link detected in this entry's path. Note: links are now bidirectional by default, so you only need to define a link on one side (cycle protection prevents infinite loops at runtime).",
                    MessageType.Info);
            }

            EditorGUILayout.Space(3);

            int removeAt = -1;
            int swapA = -1;
            int swapB = -1;

            for (int s = 0; s < config.subEntries.Count; s++)
            {
                PlatformEntries.SubEntryLink link = config.subEntries[s];
                if (link == null)
                {
                    link = new PlatformEntries.SubEntryLink();
                    config.subEntries[s] = link;
                }

                Vector3 refPos = entryTransform != null ? entryTransform.position : pe.transform.position;
                bool isLinked = pe.TryResolveLinkedPlatformEntry(link, refPos, out PlatformEntries resolvedPe, out int resolvedIdx);
                bool isLocal = link.IsLocalWaypoint(pe);

                string dirGlyph = link.oneDirectional ? "→" : "↔";
                string oneWayTag = link.oneDirectional ? " (1-Way)" : "";
                string badge = isLinked
                    ? $"[Link {dirGlyph} {resolvedPe.gameObject.name}: Entry {resolvedIdx}{oneWayTag}]"
                    : (isLocal ? $"[Local{oneWayTag}]" : (link.waypoint != null ? $"[Waypoint{oneWayTag}]" : "[Unassigned]"));

                int samePrioCount = priorityCounts.TryGetValue(link.priority, out int cnt) ? cnt : 1;
                string altSuffix = samePrioCount > 1 ? $"  [OR · {samePrioCount} ways]" : "";

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"P{link.priority}  {badge}{altSuffix}", EditorStyles.miniBoldLabel);

                        GUI.enabled = s > 0;
                        if (GUILayout.Button("▲", GUILayout.Width(24)))
                        {
                            swapA = s;
                            swapB = s - 1;
                        }
                        GUI.enabled = s < config.subEntries.Count - 1;
                        if (GUILayout.Button("▼", GUILayout.Width(24)))
                        {
                            swapA = s;
                            swapB = s + 1;
                        }
                        GUI.enabled = true;

                        Transform focusTarget = isLinked && resolvedPe != null && resolvedIdx >= 0 && resolvedIdx < resolvedPe.entries.Count
                            ? resolvedPe.entries[resolvedIdx]
                            : link.waypoint;

                        GUI.enabled = focusTarget != null;
                        if (GUILayout.Button("◎", GUILayout.Width(24)))
                        {
                            Selection.activeTransform = focusTarget;
                            EditorGUIUtility.PingObject(focusTarget);
                        }
                        GUI.enabled = true;

                        if (GUILayout.Button("✕", GUILayout.Width(24)))
                        {
                            removeAt = s;
                        }
                    }

                    EditorGUI.BeginChangeCheck();
                    int newPriority = link.priority;
                    bool priorityButtonClicked = false;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        newPriority = Mathf.Max(0, EditorGUILayout.IntField(
                            new GUIContent("Priority", "Lower priority is visited first. Matching priorities act as alternative routes to the same point."),
                            link.priority));

                        if (s > 0 && config.subEntries[s - 1] != null)
                        {
                            int prevPrio = config.subEntries[s - 1].priority;
                            using (new EditorGUI.DisabledScope(link.priority == prevPrio))
                            {
                                if (GUILayout.Button(
                                    new GUIContent("= Prev", $"Match previous sub-entry's priority (P{prevPrio}) so both act as alternative routes."),
                                    GUILayout.Width(52)))
                                {
                                    newPriority = prevPrio;
                                    priorityButtonClicked = true;
                                }
                            }
                        }
                    }

                    Transform newWaypoint = (Transform)EditorGUILayout.ObjectField(
                        new GUIContent("Waypoint / Entry", "Drag a local SubEntry or another platform's Entry_i Transform here."),
                        link.waypoint,
                        typeof(Transform),
                        true);
                    PlatformEntries newLinkedPlatform = (PlatformEntries)EditorGUILayout.ObjectField(
                        new GUIContent("Linked Platform", "Optional: drag another platform's PlatformEntries component here to link it directly."),
                        link.linkedPlatform,
                        typeof(PlatformEntries),
                        true);

                    bool newExpand = link.expandLinkedSubEntries;
                    if (isLinked || newLinkedPlatform != null)
                    {
                        newExpand = EditorGUILayout.Toggle(
                            new GUIContent("Expand Linked Path", "Include the linked platform entry's own sub-entries first."),
                            link.expandLinkedSubEntries);
                    }

                    bool newOneDirectional = EditorGUILayout.Toggle(
                        new GUIContent("One-Directional", "Unchecked = bidirectional (default). Check to allow traversal only in the arrow direction (Sub-Entry -> Entry)."),
                        link.oneDirectional);

                    if (EditorGUI.EndChangeCheck() || priorityButtonClicked)
                    {
                        Undo.RecordObject(pe, "Edit Sub-Entry Link");
                        link.priority = newPriority;
                        link.waypoint = newWaypoint;
                        link.linkedPlatform = newLinkedPlatform == pe ? null : newLinkedPlatform;
                        link.expandLinkedSubEntries = newExpand;
                        link.oneDirectional = newOneDirectional;
                        EditorUtility.SetDirty(pe);
                        SceneView.RepaintAll();
                    }
                }
            }

            if (swapA >= 0 && swapB >= 0)
            {
                Undo.RecordObject(pe, "Reorder Sub-Entries");
                var temp = config.subEntries[swapA];
                config.subEntries[swapA] = config.subEntries[swapB];
                config.subEntries[swapB] = temp;
                EditorUtility.SetDirty(pe);
                SceneView.RepaintAll();
            }

            if (removeAt >= 0)
            {
                var toRemove = config.subEntries[removeAt];
                Undo.RecordObject(pe, "Remove Sub-Entry");
                config.subEntries.RemoveAt(removeAt);

                if (toRemove != null && toRemove.IsLocalWaypoint(pe) && !pe.IsWaypointReferencedAnywhere(toRemove.waypoint))
                {
                    Undo.DestroyObjectImmediate(toRemove.waypoint.gameObject);
                }

                EditorUtility.SetDirty(pe);
                SceneView.RepaintAll();
            }

            EditorGUILayout.Space(3);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ Add Sub-Entry"))
                {
                    Undo.RecordObject(pe, "Add Local Sub-Entry");
                    Transform created = pe.AddLocalSubEntry(entryIndex);
                    if (created != null)
                    {
                        Undo.RegisterCreatedObjectUndo(created.gameObject, "Add Local Sub-Entry");
                        Selection.activeTransform = created;
                    }
                    EditorUtility.SetDirty(pe);
                    SceneView.RepaintAll();
                }

                if (GUILayout.Button("+ Link Platform Entry"))
                {
                    Undo.RecordObject(pe, "Add Linked Platform Sub-Entry");
                    pe.AddLinkedSubEntry(entryIndex);
                    EditorUtility.SetDirty(pe);
                    SceneView.RepaintAll();
                }
            }
        }
    }

    void OnSceneGUI()
    {
        PlatformEntries pe = (PlatformEntries)target;
        if (pe == null || pe.entries == null) return;

        GUIStyle labelStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleCenter
        };

        for (int i = 0; i < pe.entries.Count; i++)
        {
            Transform e = pe.entries[i];
            if (e == null) continue;

            labelStyle.normal.textColor = new Color(0.2f, 1f, 0.5f, 1f);
            Handles.Label(e.position + Vector3.up * 0.55f, $"Entry {i}", labelStyle);

            if (pe.entryConfigs == null || i >= pe.entryConfigs.Count) continue;
            var subEntries = pe.entryConfigs[i]?.subEntries;
            if (subEntries == null) continue;

            var priorityTotals = new Dictionary<int, int>();
            var prioritySeen = new Dictionary<int, int>();
            for (int s = 0; s < subEntries.Count; s++)
            {
                var l = subEntries[s];
                if (l == null) continue;
                if (priorityTotals.TryGetValue(l.priority, out int total))
                    priorityTotals[l.priority] = total + 1;
                else
                    priorityTotals[l.priority] = 1;
            }

            for (int s = 0; s < subEntries.Count; s++)
            {
                var link = subEntries[s];
                if (link == null) continue;

                int totalInPrio = priorityTotals.TryGetValue(link.priority, out int t) ? t : 1;
                int altIdx = prioritySeen.TryGetValue(link.priority, out int seen) ? seen + 1 : 1;
                prioritySeen[link.priority] = altIdx;

                bool isLinked = pe.TryResolveLinkedPlatformEntry(link, e.position, out PlatformEntries linkedPe, out int linkedIdx);
                if (!pe.TryGetSubEntryWorldPosition(link, e.position, out Vector3 subPos))
                    continue;

                string altTag = totalInPrio > 1 ? $" (Alt {altIdx}/{totalInPrio})" : "";
                string sceneDirGlyph = link.oneDirectional ? "→" : "↔";
                string sceneOneWay = link.oneDirectional ? " (1-Way)" : "";
                if (isLinked)
                {
                    labelStyle.normal.textColor = new Color(1f, 0.7f, 0.2f, 1f);
                    Handles.Label(subPos + Vector3.up * 0.5f, $"E{i}.P{link.priority}{altTag} {sceneDirGlyph} {linkedPe.gameObject.name}:E{linkedIdx}{sceneOneWay}", labelStyle);
                }
                else
                {
                    labelStyle.normal.textColor = new Color(0.25f, 0.9f, 1f, 1f);
                    Handles.Label(subPos + Vector3.up * 0.42f, $"E{i}.P{link.priority}{altTag} Sub{sceneOneWay}", labelStyle);
                }
            }
        }
    }
}
