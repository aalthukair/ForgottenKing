using UnityEngine;

/// <summary>
/// Forces this GameObject's position to snap to integer coordinates in the Scene view,
/// Inspector, and (optionally) at runtime.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("ForgottenKing/Snap To Integer Position")]
public class SnapToIntegerPosition : MonoBehaviour
{
    [Header("Axes")]
    public bool snapX = true;
    public bool snapY = true;
    public bool snapZ = true;

    [Header("Space & Runtime")]
    [Tooltip("Snap localPosition instead of world position.")]
    public bool useLocalPosition = false;

    [Tooltip("Snap once on Awake when entering Play Mode or instantiating at runtime.")]
    public bool snapOnAwake = true;

    [Tooltip("Continuously snap every frame during Play Mode (leave off for static platforms).")]
    public bool snapInPlayMode = false;

    void Awake()
    {
        if (Application.isPlaying && snapOnAwake)
        {
            SnapNow();
        }
    }

    void OnEnable()
    {
        if (!Application.isPlaying)
        {
            SnapNow();
        }
    }

    void OnValidate()
    {
        if (!Application.isPlaying)
        {
            SnapNow();
        }
    }

    void LateUpdate()
    {
        if (!Application.isPlaying)
        {
            if (transform.hasChanged)
            {
                SnapNow();
            }
        }
        else if (snapInPlayMode && transform.hasChanged)
        {
            SnapNow();
        }
    }

    [ContextMenu("Snap Now")]
    public void SnapNow()
    {
        if (this == null || gameObject == null) return;

#if UNITY_EDITOR
        // Skip unopened prefab assets on disk; still runs in Scenes and Prefab Mode.
        if (!Application.isPlaying && !gameObject.scene.IsValid())
            return;
#endif

        Vector3 current = useLocalPosition ? transform.localPosition : transform.position;
        Vector3 snapped = new Vector3(
            snapX ? Mathf.Round(current.x) + 0f : current.x,
            snapY ? Mathf.Round(current.y) + 0f : current.y,
            snapZ ? Mathf.Round(current.z) + 0f : current.z
        );

        if (!Mathf.Approximately(current.x, snapped.x) ||
            !Mathf.Approximately(current.y, snapped.y) ||
            !Mathf.Approximately(current.z, snapped.z))
        {
            if (useLocalPosition)
                transform.localPosition = snapped;
            else
                transform.position = snapped;

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.EditorUtility.SetDirty(transform);
            }
#endif
        }

        transform.hasChanged = false;
    }
}
