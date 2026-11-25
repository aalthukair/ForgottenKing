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

/// <summary>
/// The colour each element reads as. One place, so the corpse glow, the rising motes and
/// the absorb stream always agree about what "Poison" looks like.
/// </summary>
public static class ElementColors
{
    public static Color Of(Element e)
    {
        switch (e)
        {
            case Element.Shadow:    return new Color(0.62f, 0.38f, 1.00f);
            case Element.Fire:      return new Color(1.00f, 0.45f, 0.12f);
            case Element.Ice:       return new Color(0.40f, 0.82f, 1.00f);
            case Element.Poison:    return new Color(0.52f, 0.95f, 0.26f);
            case Element.Lightning: return new Color(1.00f, 0.92f, 0.32f);
            default:                return new Color(0.85f, 0.85f, 0.90f);
        }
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
