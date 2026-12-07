using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Generic proximity-based world interactable (portals, Scholar letters, Sealed Chamber Door,
/// Forgotten silhouettes, Key pedestals). Managed centrally by <see cref="StoryDialogueUI"/> so
/// only the closest prompt is shown and a single tap of the Interact/Absorb key (E) triggers it.
/// </summary>
public class WorldInteractable : MonoBehaviour
{
    public static readonly List<WorldInteractable> ActiveInteractables = new List<WorldInteractable>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        ActiveInteractables.Clear();
    }

    [Header("Interaction")]
    public string promptLabel = "INTERACT";
    public string secondarySubtitle = "";
    public Color accentColor = new Color(0.92f, 0.78f, 0.42f, 1f);
    public float interactRadius = 3.2f;
    public Vector3 promptOffset = new Vector3(0f, 3.0f, 0f);
    public bool interactableEnabled = true;
    public int priority = 0;

    public event Action<WorldInteractable> Interacted;

    void OnEnable()
    {
        if (!ActiveInteractables.Contains(this))
            ActiveInteractables.Add(this);
    }

    void OnDisable()
    {
        ActiveInteractables.Remove(this);
    }

    public Vector3 PromptWorldPosition => transform.position + promptOffset;

    public void TriggerInteract()
    {
        if (!interactableEnabled) return;
        if (Interacted == null)
        {
            Debug.LogWarning($"[Interact] '{name}' was triggered but nothing is listening (its controller never subscribed).", this);
            return;
        }
        Interacted.Invoke(this);
    }
}
