using UnityEngine;

/// <summary>
/// Which directional target axis an enemy type is eligible to target around the player.
/// </summary>
public enum EnemyTargetAxis
{
    Horizontal = 0, // Left or Right (e.g. Enemy 1)
    Vertical = 1,   // Top or Down (future vertical enemies)
    All = 2         // Top, Down, Left, or Right
}

/// <summary>
/// The 4 directional target points dividing the player.
/// </summary>
public enum PlayerTargetSlot
{
    Left = 0,
    Right = 1,
    Top = 2,
    Down = 3
}

/// <summary>
/// Divides the player into 4 directional target points (Top, Down, Left, Right).
/// Maintains world-space offsets relative to the player even when the player sprite flips localScale.x.
/// Auto-creates the 4 child target Transforms at runtime if not manually assigned in the Inspector.
/// </summary>
public class PlayerTargetPoints : MonoBehaviour
{
    [Header("Target Transforms (Auto-Created if Empty)")]
    public Transform topTarget;
    public Transform downTarget;
    public Transform leftTarget;
    public Transform rightTarget;

    [Header("World-Space Offsets from Player Center")]
    [Tooltip("World-space offset for the Left target point (-X).")]
    public Vector3 leftOffset = new Vector3(-1.35f, 0f, 0f);
    [Tooltip("World-space offset for the Right target point (+X).")]
    public Vector3 rightOffset = new Vector3(1.35f, 0f, 0f);
    [Tooltip("World-space offset for the Top target point (+Y).")]
    public Vector3 topOffset = new Vector3(0f, 1.85f, 0f);
    [Tooltip("World-space offset for the Down target point (-Y).")]
    public Vector3 downOffset = new Vector3(0f, -1.25f, 0f);

    BoxCollider playerBox;

    public static PlayerTargetPoints GetOrCreate(Transform playerTransform)
    {
        if (playerTransform == null) return null;
        var existing = playerTransform.GetComponent<PlayerTargetPoints>();
        if (existing != null)
        {
            existing.EnsureTargets();
            return existing;
        }
        var created = playerTransform.gameObject.AddComponent<PlayerTargetPoints>();
        created.EnsureTargets();
        return created;
    }

    void Awake()
    {
        playerBox = GetComponent<BoxCollider>();
        EnsureTargets();
        UpdateTargetPositions();
    }

    void LateUpdate()
    {
        UpdateTargetPositions();
    }

    public void EnsureTargets()
    {
        if (playerBox == null) playerBox = GetComponent<BoxCollider>();

        if (leftTarget == null) leftTarget = GetOrCreateChild("Target_Left");
        if (rightTarget == null) rightTarget = GetOrCreateChild("Target_Right");
        if (topTarget == null) topTarget = GetOrCreateChild("Target_Top");
        if (downTarget == null) downTarget = GetOrCreateChild("Target_Down");
    }

    Transform GetOrCreateChild(string childName)
    {
        Transform found = transform.Find(childName);
        if (found != null) return found;

        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        return go.transform;
    }

    public void UpdateTargetPositions()
    {
        EnsureTargets();
        Vector3 center = GetPlayerWorldCenter();

        // Set world positions directly so flipping localScale.x on the player never swaps Left and Right.
        if (leftTarget != null) leftTarget.position = center + leftOffset;
        if (rightTarget != null) rightTarget.position = center + rightOffset;
        if (topTarget != null) topTarget.position = center + topOffset;
        if (downTarget != null) downTarget.position = center + downOffset;
    }

    Vector3 GetPlayerWorldCenter()
    {
        if (playerBox != null)
        {
            return playerBox.bounds.center;
        }
        return transform.position;
    }

    public Transform GetTargetTransform(PlayerTargetSlot slot)
    {
        EnsureTargets();
        switch (slot)
        {
            case PlayerTargetSlot.Left:  return leftTarget;
            case PlayerTargetSlot.Right: return rightTarget;
            case PlayerTargetSlot.Top:   return topTarget;
            case PlayerTargetSlot.Down:  return downTarget;
            default:                     return leftTarget;
        }
    }

    void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying ? GetPlayerWorldCenter() : transform.position;
        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.85f);
        Gizmos.DrawWireSphere(center + leftOffset, 0.2f);
        Gizmos.DrawWireSphere(center + rightOffset, 0.2f);
        Gizmos.color = new Color(1f, 0.75f, 0.2f, 0.85f);
        Gizmos.DrawWireSphere(center + topOffset, 0.2f);
        Gizmos.DrawWireSphere(center + downOffset, 0.2f);
    }
}
