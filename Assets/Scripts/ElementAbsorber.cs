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
    [Tooltip("Maximum stored charges per stolen enemy ability (matches the 4-bar wheel).")]
    [Min(1)] public int maxChargesPerAbility = 4;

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
    /// <summary>Raised when a stolen enemy ability charge is gained. (ability, newChargeCount)</summary>
    public System.Action<EnemyAbilityType, int> onAbilityChargeGained;
    /// <summary>Raised when a stolen enemy ability charge is spent. (ability, remainingCharges)</summary>
    public System.Action<EnemyAbilityType, int> onAbilityChargeSpent;
    /// <summary>Raised whenever the currently equipped stolen ability changes.</summary>
    public System.Action<EnemyAbilityType> onSelectedAbilityChanged;

    float orbTimer;
    readonly Dictionary<Element, int> banked = new Dictionary<Element, int>();
    readonly HashSet<Element> unlocked = new HashSet<Element>();
    readonly Dictionary<EnemyAbilityType, int> abilityCharges = new Dictionary<EnemyAbilityType, int>();
    EnemyAbilityType selectedAbility = EnemyAbilityType.None;

    public int AmountOf(Element e) => banked.TryGetValue(e, out int v) ? v : 0;
    public bool HasUnlocked(Element e) => unlocked.Contains(e);
    public IReadOnlyDictionary<Element, int> Banked => banked;
    public IReadOnlyCollection<Element> Unlocked => unlocked;

    public int ChargesOf(EnemyAbilityType ability) =>
        ability != EnemyAbilityType.None && abilityCharges.TryGetValue(ability, out int v) ? v : 0;
    public bool HasCharges(EnemyAbilityType ability) => ChargesOf(ability) > 0;
    public IReadOnlyDictionary<EnemyAbilityType, int> AbilityCharges => abilityCharges;
    public EnemyAbilityType SelectedAbility => selectedAbility;

    /// <summary>Clears all banked elements and stolen enemy ability charges (used when starting a new run).</summary>
    public void ClearState()
    {
        banked.Clear();
        unlocked.Clear();
        abilityCharges.Clear();
        bool selectionChanged = selectedAbility != EnemyAbilityType.None;
        selectedAbility = EnemyAbilityType.None;
        holdProgress = 0f;
        orbTimer = 0f;
        if (selectionChanged) onSelectedAbilityChanged?.Invoke(selectedAbility);
    }

    /// <summary>Grants immediate charges of a stolen enemy ability (capped at maxChargesPerAbility).</summary>
    public void GrantAbilityCharge(EnemyAbilityType ability, int charges = 1)
    {
        if (ability == EnemyAbilityType.None || charges <= 0) return;

        int cap = Mathf.Max(1, maxChargesPerAbility);
        int next = Mathf.Clamp(ChargesOf(ability) + charges, 0, cap);
        abilityCharges[ability] = next;

        // Auto-equip immediately if nothing is selected or the current slot is empty.
        if (selectedAbility == EnemyAbilityType.None || ChargesOf(selectedAbility) <= 0)
        {
            SetSelectedAbilityInternal(ability);
        }

        onAbilityChargeGained?.Invoke(ability, next);
    }

    /// <summary>Equips a stolen enemy ability from the radial wheel (returns false if empty and allowEmpty is false).</summary>
    public bool SelectAbility(EnemyAbilityType ability, bool allowEmpty = false)
    {
        if (ability == EnemyAbilityType.None) return false;
        if (!allowEmpty && ChargesOf(ability) <= 0) return false;
        SetSelectedAbilityInternal(ability);
        return true;
    }

    /// <summary>Spends one charge of the given stolen ability. Auto-switches to another charged ability if depleted.</summary>
    public bool TrySpendAbilityCharge(EnemyAbilityType ability)
    {
        if (ability == EnemyAbilityType.None) return false;
        int current = ChargesOf(ability);
        if (current <= 0) return false;

        int remaining = current - 1;
        abilityCharges[ability] = remaining;
        onAbilityChargeSpent?.Invoke(ability, remaining);

        if (remaining <= 0 && selectedAbility == ability)
        {
            EnemyAbilityType fallback = FindFirstChargedAbility();
            if (fallback != EnemyAbilityType.None)
            {
                SetSelectedAbilityInternal(fallback);
            }
        }
        return true;
    }

    EnemyAbilityType FindFirstChargedAbility()
    {
        var all = EnemyAbilityCatalog.AllAbilities;
        for (int i = 0; i < all.Length; i++)
        {
            if (ChargesOf(all[i]) > 0) return all[i];
        }
        return EnemyAbilityType.None;
    }

    void SetSelectedAbilityInternal(EnemyAbilityType ability)
    {
        if (selectedAbility == ability) return;
        selectedAbility = ability;
        onSelectedAbilityChanged?.Invoke(selectedAbility);
    }

    /// <summary>Restores saved banked elements, unlocked elements, and stolen enemy ability charges.</summary>
    public void LoadState(
        IEnumerable<KeyValuePair<Element, int>> savedBanked,
        IEnumerable<Element> savedUnlocked,
        IEnumerable<KeyValuePair<EnemyAbilityType, int>> savedAbilityCharges = null,
        EnemyAbilityType savedSelected = EnemyAbilityType.None)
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
        if (savedAbilityCharges != null)
        {
            int cap = Mathf.Max(1, maxChargesPerAbility);
            foreach (var kv in savedAbilityCharges)
            {
                if (kv.Key != EnemyAbilityType.None && kv.Value > 0)
                    abilityCharges[kv.Key] = Mathf.Clamp(kv.Value, 1, cap);
            }
        }

        EnemyAbilityType pick = (savedSelected != EnemyAbilityType.None && ChargesOf(savedSelected) > 0)
            ? savedSelected
            : FindFirstChargedAbility();
        if (pick != EnemyAbilityType.None)
        {
            SetSelectedAbilityInternal(pick);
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

        // Stream ability-coloured circles out of the body while channelling. The rate
        // climbs as the siphon completes, so the pull visibly intensifies.
        var bounds = target.GetComponent<BoxCollider>();
        Vector3 source = bounds != null ? bounds.bounds.center : target.transform.position;
        Color col = target.CorpseElementColor;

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

        // A final pull of orbs as the body gives up its power.
        for (int i = 0; i < finishBurst; i++) FXKit.AbsorbOrb(source, transform, col);
        var element = target.Absorb(out int value, out EnemyAbilityType stolenAbility);
        if (element == Element.None && stolenAbility == EnemyAbilityType.None) return;

        if (element != Element.None)
        {
            banked[element] = AmountOf(element) + value;
            onAbsorbed?.Invoke(element, value);

            if (banked[element] >= unlockThreshold && unlocked.Add(element))
                onAbilityUnlocked?.Invoke(element);
        }

        if (stolenAbility != EnemyAbilityType.None)
        {
            GrantAbilityCharge(stolenAbility, 1);
        }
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
