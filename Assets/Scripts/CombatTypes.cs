using UnityEngine;

/// <summary>
/// Elements an enemy can carry. Absorbing enough of one unlocks its ability.
/// Framework only for now - nothing reads these for gameplay effects yet.
/// </summary>
public enum Element
{
    None,
    Shadow,
    Fire,
    Ice,
    Poison,
    Lightning
}

/// <summary>One instance of damage being dealt.</summary>
public struct DamageInfo
{
    public float amount;
    /// <summary>Where the blow came from, used to work out which way to knock the victim.</summary>
    public Vector3 sourcePoint;
    public float knockback;
    public bool isCritical;
    public GameObject attacker;

    /// <summary>-1 or +1: the horizontal direction the victim should be pushed.</summary>
    public int PushDirection(Vector3 victimPosition)
    {
        float dx = victimPosition.x - sourcePoint.x;
        if (Mathf.Abs(dx) < 0.001f) return 1;
        return dx > 0f ? 1 : -1;
    }
}

/// <summary>Anything an attack hitbox can hurt.</summary>
public interface IDamageable
{
    void TakeDamage(DamageInfo info);
    bool IsDead { get; }
    Transform Transform { get; }
    /// <summary>Which way this thing is facing, so attacks from behind can crit.</summary>
    int Facing { get; }
}
