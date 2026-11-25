using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A trigger volume that stands in for a weapon while a swing is live.
///
/// The GameObject is toggled by the attack animations themselves (an m_IsActive curve),
/// so the window a swing can connect is authored per clip in the Animation window rather
/// than hard-coded here. Size and position are likewise animated per clip, so each attack
/// can have its own reach.
///
/// Each time the object switches on, that counts as a fresh swing, so one attack can only
/// land once per target.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class AttackHitbox : MonoBehaviour
{
    [Header("Damage")]
    public float damage = 10f;
    [Tooltip("How hard this blow pushes its victim.")]
    public float knockback = 3f;
    [Tooltip("Multiplier applied when the blow lands behind the target.")]
    public float critMultiplier = 2f;
    public bool canCritFromBehind = true;

    [Header("Targets")]
    [Tooltip("Layers this hitbox can hurt. Leave wide and rely on the owner check if unsure.")]
    public LayerMask targetMask = ~0;

    [Tooltip("Root that owns this weapon. Auto-filled from the parent, and never hit by it.")]
    public GameObject owner;

    /// <summary>Raised whenever this hitbox lands a blow. (victim, wasCritical)</summary>
    public System.Action<IDamageable, bool> onHit;

    readonly HashSet<IDamageable> hitThisSwing = new HashSet<IDamageable>();
    readonly HashSet<IDamageable> ignoredNextEnable = new HashSet<IDamageable>();
    bool suppressThisSwing;
    bool suppressNextEnable;
    bool forceSuppressed;
    BoxCollider box;

    void Awake()
    {
        box = GetComponent<BoxCollider>();
        box.isTrigger = true;
        if (owner == null && transform.parent != null) owner = transform.parent.gameObject;
    }

    // Switched on by the animation: a new swing begins.
    void OnEnable()
    {
        hitThisSwing.Clear();
        suppressThisSwing = suppressNextEnable || forceSuppressed;
        suppressNextEnable = false;
        if (ignoredNextEnable.Count > 0)
        {
            foreach (var target in ignoredNextEnable)
                hitThisSwing.Add(target);
            ignoredNextEnable.Clear();
        }
    }

    /// <summary>
    /// Prevents this hitbox from hitting <paramref name="target"/> during the current or
    /// next animation-enabled swing window (used when damage was already applied directly,
    /// such as a teleportation execution strike).
    /// </summary>
    public void IgnoreTargetForSwing(IDamageable target)
    {
        if (target == null) return;
        hitThisSwing.Add(target);
        ignoredNextEnable.Add(target);
    }

    /// <summary>
    /// Suppresses all hitbox hits for the current and next animation-enabled swing window.
    /// Used when an execution strike applies damage directly to a single target.
    /// </summary>
    public void SuppressForSwing()
    {
        suppressThisSwing = true;
        suppressNextEnable = true;
    }

    /// <summary>
    /// Hard-suppresses all hitbox overlap checks while true (e.g. while zipping through enemies during a teleport).
    /// </summary>
    public void SetForceSuppressed(bool suppressed)
    {
        forceSuppressed = suppressed;
        if (suppressed)
            suppressThisSwing = true;
    }

    /// <summary>Clears any queued ignored targets before starting a normal manual swing.</summary>
    public void ClearIgnoredTargets()
    {
        ignoredNextEnable.Clear();
        suppressThisSwing = false;
        suppressNextEnable = false;
    }

    // Detection is an explicit overlap test rather than OnTrigger callbacks. Two reasons:
    // a Rigidbody resting on the floor falls asleep and stops generating trigger events,
    // and the hitbox is usually switched on while ALREADY overlapping its target, which
    // produces no Enter event at all.
    void FixedUpdate()
    {
        if (box == null || forceSuppressed || suppressThisSwing) return;

        Vector3 worldCentre = transform.TransformPoint(box.center);
        Vector3 halfExtents = Vector3.Scale(box.size, transform.lossyScale) * 0.5f;
        halfExtents = new Vector3(Mathf.Abs(halfExtents.x), Mathf.Abs(halfExtents.y), Mathf.Abs(halfExtents.z));

        var hits = Physics.OverlapBox(worldCentre, halfExtents, transform.rotation,
                                      targetMask, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++) TryHit(hits[i]);
    }

    void TryHit(Collider other)
    {
        if (other == null) return;
        if (owner != null && (other.gameObject == owner || other.transform.IsChildOf(owner.transform))) return;
        if ((targetMask.value & (1 << other.gameObject.layer)) == 0) return;

        var victim = other.GetComponentInParent<IDamageable>();
        if (victim == null || victim.IsDead) return;
        if (!hitThisSwing.Add(victim)) return;   // already hit by this swing

        bool crit = canCritFromBehind && IsBehind(victim);

        var info = new DamageInfo
        {
            amount = crit ? damage * critMultiplier : damage,
            sourcePoint = owner != null ? owner.transform.position : transform.position,
            knockback = knockback,
            isCritical = crit,
            attacker = owner
        };
        victim.TakeDamage(info);
        onHit?.Invoke(victim, crit);
    }

    /// <summary>True when the attacker is on the side the victim is facing away from.</summary>
    bool IsBehind(IDamageable victim)
    {
        if (owner == null) return false;
        float dx = victim.Transform.position.x - owner.transform.position.x;
        if (Mathf.Abs(dx) < 0.01f) return false;
        int attackerSideOfVictim = dx > 0f ? -1 : 1;   // which way victim must look to see us
        return attackerSideOfVictim != victim.Facing;
    }

    void OnDrawGizmos()
    {
        var c = GetComponent<BoxCollider>();
        if (c == null) return;
        Gizmos.color = isActiveAndEnabled ? new Color(1f, 0.2f, 0.2f, 0.9f) : new Color(1f, 0.2f, 0.2f, 0.25f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(c.center, c.size);
    }
}
