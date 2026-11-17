using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The shadow's time warp. Hold right mouse to drain a charge and slow the world; while
/// slowed, left click inside the radius either teleports you there or - if you clicked an
/// enemy - marks it, so the blow that lands once time resumes is a critical.
///
/// Charges are a pool rather than discrete uses: holding drains the pool continuously, so
/// three charges means three charges WORTH of slowed time and you can hold straight
/// through them. Run dry and time snaps back on its own.
/// </summary>
public class TimeWarp : MonoBehaviour
{
    [Header("Charges")]
    public int maxCharges = 3;
    [Tooltip("Seconds of slowed time one charge buys.")]
    public float secondsPerCharge = 1.6f;
    [Tooltip("Seconds to refill one whole charge. Deliberately slow.")]
    public float rechargeSeconds = 5f;
    [Tooltip("Pause before recharging resumes after you let go.")]
    public float rechargeDelay = 1.0f;

    [Header("Reach")]
    [Tooltip("How far from the knight you may teleport or mark, in world units.")]
    public float actionRadius = 14f;
    [Tooltip("Click this close to an enemy and you mark it instead of teleporting.")]
    public float enemyClickRadius = 2.5f;
    [Tooltip("Geometry that blocks a teleport destination.")]
    public LayerMask blockMask;

    [Header("Camera")]
    [Tooltip("How far the camera pulls back while slowed, to frame you and nearby enemies.")]
    public float zoomOutDistance = 12f;

    [Header("Execution")]
    [Tooltip("Seconds of the zip to each marked enemy. Short - this should read as a blink.")]
    public float zipTime = 0.09f;
    [Tooltip("Pause on each target after the blow lands, before moving to the next.")]
    public float strikePause = 0.11f;
    [Tooltip("How far behind the target the knight lands, in world units.")]
    public float standOff = 2.2f;
    [Tooltip("Time scale held during the execution chain, for a slow-motion flourish.")]
    [Range(0.05f, 1f)] public float executionTimeScale = 0.35f;

    [Header("Debug")]
    [Tooltip("Hold the warp without a mouse. Lets you test the slow with the Game view unfocused.")]
    public bool debugHoldWarp;

    [Header("Debug (read-only)")]
    public float charge;
    public bool slowing;
    public int markedCount;
    public bool executing;

    PlayerController controller;
    Rigidbody rb;
    BoxCollider box;
    CameraFollow cam;
    Camera mainCam;
    float rechargeDelayTimer;

    readonly List<Enemy> marked = new List<Enemy>();

    /// <summary>0..1 fill of charge slot <paramref name="index"/>, for the UI.</summary>
    public float ChargeFill(int index)
    {
        float c = charge - index;
        return Mathf.Clamp01(c);
    }
    public bool IsSlowing => slowing;
    public float ActionRadius => actionRadius;

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        mainCam = Camera.main;
        if (mainCam != null) cam = mainCam.GetComponent<CameraFollow>();
        charge = maxCharges;
    }

    void Update()
    {
        var mouse = Mouse.current;
        bool held = debugHoldWarp || (mouse != null && mouse.rightButton.isPressed);
        bool wantSlow = held && charge > 0f && !IsPlayerDead();

        if (wantSlow && !slowing) EnterSlow();
        else if (!wantSlow && slowing) ExitSlow();

        if (slowing)
        {
            // Drain, on unscaled time: the warp costs real seconds, not world seconds.
            charge -= Time.unscaledDeltaTime / Mathf.Max(secondsPerCharge, 0.01f);
            if (charge <= 0f)
            {
                charge = 0f;
                ExitSlow();
            }
            rechargeDelayTimer = rechargeDelay;

            if (mouse != null && mouse.leftButton.wasPressedThisFrame) OnWarpClick();
        }
        else
        {
            if (rechargeDelayTimer > 0f) rechargeDelayTimer -= Time.unscaledDeltaTime;
            else if (charge < maxCharges)
                charge = Mathf.Min(maxCharges, charge + Time.unscaledDeltaTime / Mathf.Max(rechargeSeconds, 0.01f));
        }
    }

    bool IsPlayerDead()
    {
        var pc = GetComponent<PlayerCombat>();
        return pc != null && pc.IsDead;
    }

    void EnterSlow()
    {
        slowing = true;
        if (TimeController.Instance != null) TimeController.Instance.RequestSlow(true);
        if (cam != null) cam.SetZoomOffset(-zoomOutDistance);
        TimeWarpFX.OnEnter(transform.position);
    }

    void ExitSlow()
    {
        slowing = false;
        if (TimeController.Instance != null) TimeController.Instance.RequestSlow(false);
        TimeWarpFX.OnExit(transform.position);

        // Marks are cashed in the moment time resumes: the knight blinks to each one in
        // turn and strikes. The camera stays pulled back until the chain is finished.
        marked.RemoveAll(e => e == null || e.IsDead);
        if (marked.Count > 0 && !executing) StartCoroutine(ExecuteMarks());
        else if (cam != null) cam.SetZoomOffset(0f);
    }

    /// <summary>
    /// Blink to every marked enemy in turn, landing behind each one and striking it.
    /// Nearest-first, chained from wherever the previous kill left us, so the route reads
    /// as one continuous flourish rather than random teleporting.
    /// </summary>
    IEnumerator ExecuteMarks()
    {
        executing = true;
        var combat = GetComponent<PlayerCombat>();

        // Kinematic for the duration: the controller writes velocity every FixedUpdate and
        // a kinematic body ignores it, so this takes the knight out of its hands cleanly.
        bool wasKinematic = rb != null && rb.isKinematic;
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.isKinematic = true; }
        if (TimeController.Instance != null) TimeController.Instance.RequestExecutionScale(executionTimeScale);

        var queue = new List<Enemy>(marked);
        while (queue.Count > 0)
        {
            // nearest to where we are now
            Enemy next = null;
            float best = float.MaxValue;
            foreach (var e in queue)
            {
                if (e == null || e.IsDead) continue;
                float d = (e.transform.position - transform.position).sqrMagnitude;
                if (d >= best) continue;
                best = d; next = e;
            }
            if (next == null) break;
            queue.Remove(next);

            // Land behind the target, so the ambush also earns the positional crit.
            int behind = -next.Facing;
            Vector3 dest = next.transform.position + new Vector3(behind * standOff, 0f, 0f);
            dest.y = transform.position.y;
            dest.z = transform.position.z;

            Vector3 from = transform.position;
            TimeWarpFX.OnBlink(from, dest);

            float t = 0f;
            while (t < 1f)
            {
                t += Time.unscaledDeltaTime / Mathf.Max(zipTime, 0.01f);
                var p = Vector3.Lerp(from, dest, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)));
                if (rb != null) rb.position = p;
                transform.position = p;
                yield return null;
            }

            if (controller != null) controller.SetFacing(-behind);   // turn to face the target
            if (combat != null) combat.ExecuteStrike(next);

            yield return new WaitForSecondsRealtime(strikePause);
        }

        if (rb != null) { rb.isKinematic = wasKinematic; rb.linearVelocity = Vector3.zero; }
        if (TimeController.Instance != null) TimeController.Instance.RequestExecutionScale(0f);
        if (cam != null) cam.SetZoomOffset(0f);

        marked.Clear();
        markedCount = 0;
        executing = false;
    }

    /// <summary>A click while slowed: mark an enemy if one is under it, otherwise blink there.</summary>
    void OnWarpClick()
    {
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        Vector3 world = ScreenToPlayerPlane(Mouse.current.position.ReadValue());

        // Out of reach? Pull the point back to the edge of the radius so a click never does nothing.
        Vector3 toPoint = world - transform.position;
        toPoint.z = 0f;
        if (toPoint.magnitude > actionRadius) world = transform.position + toPoint.normalized * actionRadius;

        var enemy = EnemyNear(world);
        if (enemy != null) { MarkEnemy(enemy); return; }

        Teleport(world);
    }

    /// <summary>Project the cursor onto the gameplay plane the knight lives on.</summary>
    Vector3 ScreenToPlayerPlane(Vector2 screen)
    {
        float z = transform.position.z;
        var ray = mainCam.ScreenPointToRay(screen);
        // plane z = player z, normal -forward
        float denom = ray.direction.z;
        if (Mathf.Abs(denom) < 0.0001f) return transform.position;
        float t = (z - ray.origin.z) / denom;
        var p = ray.origin + ray.direction * t;
        p.z = z;
        return p;
    }

    Enemy EnemyNear(Vector3 world)
    {
        Enemy best = null;
        float bestSqr = enemyClickRadius * enemyClickRadius;
        foreach (var e in Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None))
        {
            if (e.IsDead) continue;
            var d = e.transform.position - world;
            d.z = 0f;
            float sq = d.sqrMagnitude;
            if (sq > bestSqr) continue;
            bestSqr = sq;
            best = e;
        }
        return best;
    }

    void MarkEnemy(Enemy e)
    {
        if (e.marked) return;
        e.SetMarked(true);
        if (!marked.Contains(e)) marked.Add(e);
        markedCount = marked.Count;
    }

    void Teleport(Vector3 destination)
    {
        // Refuse a destination buried in geometry; step back toward the player until clear.
        Vector3 half = box != null ? Vector3.Scale(box.size, transform.lossyScale) * 0.5f : Vector3.one * 0.5f;
        half = new Vector3(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z)) * 0.95f;
        Vector3 offset = box != null ? Vector3.Scale(box.center, transform.lossyScale) : Vector3.zero;

        Vector3 from = transform.position;
        Vector3 chosen = destination;
        bool ok = false;
        for (int i = 0; i <= 8; i++)
        {
            Vector3 test = Vector3.Lerp(destination, from, i / 8f);
            if (!Physics.CheckBox(test + offset, half, Quaternion.identity, blockMask, QueryTriggerInteraction.Ignore))
            {
                chosen = test;
                ok = true;
                break;
            }
        }
        if (!ok) return;

        TimeWarpFX.OnBlink(from, chosen);
        chosen.z = transform.position.z;
        if (rb != null) { rb.position = chosen; rb.linearVelocity = Vector3.zero; }
        transform.position = chosen;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, actionRadius);
    }
}
