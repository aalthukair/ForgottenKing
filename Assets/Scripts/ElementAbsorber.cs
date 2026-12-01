using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Framework for draining a dead enemy's element. Stand near a body inside its absorb
/// window, hold the key, and its element is banked. Collect enough of one element and
/// its ability unlocks.
///
/// Deliberately inert: it counts elements and raises an event on unlock. Nothing grants
/// a real ability yet - that arrives with the abilities themselves.
/// </summary>
public class ElementAbsorber : MonoBehaviour
{
    [Header("Absorbing")]
    public float absorbRange = 3.0f;
    [Tooltip("Seconds the key must be held to drain a body.")]
    public float holdTime = 0.8f;
    public Key absorbKey = Key.E;

    [Header("Unlocks")]
    [Tooltip("How much of one element must be banked before its ability unlocks.")]
    public int unlockThreshold = 3;

    [Header("Siphon Stream")]
    [Tooltip("Seconds between orb bursts when the channel starts.")]
    public float orbIntervalStart = 0.085f;
    [Tooltip("Seconds between orb bursts as the channel completes - faster, so it builds.")]
    public float orbIntervalEnd = 0.03f;
    [Tooltip("Orbs per burst once the channel is nearly done.")]
    public float orbsPerBurstAtEnd = 3f;
    [Tooltip("Orbs released the moment the body is drained.")]
    public int finishBurst = 18;

    [Header("Debug (read-only)")]
    public float holdProgress;
    public string nearestBody = "none";

    /// <summary>Raised the first time an element crosses the unlock threshold.</summary>
    public System.Action<Element> onAbilityUnlocked;
    /// <summary>Raised on every successful absorb. (element, amount)</summary>
    public System.Action<Element, int> onAbsorbed;

    float orbTimer;
    readonly Dictionary<Element, int> banked = new Dictionary<Element, int>();
    readonly HashSet<Element> unlocked = new HashSet<Element>();

    public int AmountOf(Element e) => banked.TryGetValue(e, out int v) ? v : 0;
    public bool HasUnlocked(Element e) => unlocked.Contains(e);
    public IReadOnlyDictionary<Element, int> Banked => banked;
    public IReadOnlyCollection<Element> Unlocked => unlocked;

    /// <summary>Clears all banked and unlocked elements (used when starting a new run).</summary>
    public void ClearState()
    {
        banked.Clear();
        unlocked.Clear();
        holdProgress = 0f;
        orbTimer = 0f;
    }

    /// <summary>Restores saved banked and unlocked elements (used when continuing a run).</summary>
    public void LoadState(IEnumerable<KeyValuePair<Element, int>> savedBanked, IEnumerable<Element> savedUnlocked)
    {
        ClearState();
        if (savedBanked != null)
        {
            foreach (var kv in savedBanked)
            {
                if (kv.Key != Element.None && kv.Value > 0)
                    banked[kv.Key] = kv.Value;
            }
        }
        if (savedUnlocked != null)
        {
            foreach (var el in savedUnlocked)
            {
                if (el != Element.None)
                    unlocked.Add(el);
            }
        }
    }

    void Update()
    {
        if (GameMenuUI.IsGameplayBlocked)
        {
            holdProgress = 0f;
            orbTimer = 0f;
            return;
        }

        var target = FindAbsorbable();
        nearestBody = target != null ? target.enemyName : "none";

        bool holding = target != null && GameSettings.IsPressed(GameAction.Absorb);

        if (!holding)
        {
            holdProgress = 0f;
            orbTimer = 0f;
            return;
        }

        holdProgress += Time.deltaTime;

        // Stream element-coloured circles out of the body while channelling. The rate
        // climbs as the siphon completes, so the pull visibly intensifies.
        var bounds = target.GetComponent<BoxCollider>();
        Vector3 source = bounds != null ? bounds.bounds.center : target.transform.position;
        Color col = ElementColors.Of(target.element);

        orbTimer -= Time.unscaledDeltaTime;
        if (orbTimer <= 0f)
        {
            float t = Mathf.Clamp01(holdProgress / Mathf.Max(holdTime, 0.01f));
            orbTimer = Mathf.Lerp(orbIntervalStart, orbIntervalEnd, t);
            int burst = Mathf.RoundToInt(Mathf.Lerp(1f, orbsPerBurstAtEnd, t));
            for (int i = 0; i < burst; i++) FXKit.AbsorbOrb(source, transform, col);
        }

        if (holdProgress < holdTime) return;

        holdProgress = 0f;
        orbTimer = 0f;

        // A final pull of orbs as the body gives up its element.
        for (int i = 0; i < finishBurst; i++) FXKit.AbsorbOrb(source, transform, col);
        var element = target.Absorb(out int value);
        if (element == Element.None) return;

        banked[element] = AmountOf(element) + value;
        onAbsorbed?.Invoke(element, value);

        if (banked[element] >= unlockThreshold && unlocked.Add(element))
            onAbilityUnlocked?.Invoke(element);
    }

    /// <summary>Nearest corpse still inside its absorb window.</summary>
    Enemy FindAbsorbable()
    {
        Enemy best = null;
        float bestSqr = absorbRange * absorbRange;

        foreach (var e in Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None))
        {
            if (!e.CanAbsorb) continue;
            float d = (e.transform.position - transform.position).sqrMagnitude;
            if (d > bestSqr) continue;
            bestSqr = d;
            best = e;
        }
        return best;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.6f, 0.3f, 1f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, absorbRange);
    }
}
