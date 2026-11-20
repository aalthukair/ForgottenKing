using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The shadow's time warp. Hold right mouse to drain a charge and slow the world; while
/// slowed, left click an enemy inside the radius to mark it, so when time resumes you
/// teleport behind that enemy and land a critical strike.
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
    [Tooltip("Charges restored immediately when you kill an enemy.")]
    public float killChargeReward = 1.5f;

    [Header("Reach")]
    [Tooltip("How far from the knight you may mark an enemy, in world units.")]
    public float actionRadius = 14f;
    [Tooltip("Click this close to an enemy to mark it.")]
    public float enemyClickRadius = 2.5f;
    [Tooltip("Geometry that blocks a teleport destination.")]
    public LayerMask blockMask;

    [Header("Camera")]
    [Tooltip("How far the camera pulls back while slowed, to frame you and nearby enemies.")]
    public float zoomOutDistance = 12f;

    [Header("Execution")]
    [Tooltip("Seconds of the zip to the marked enemy. Short - this should read as a blink.")]
    public float zipTime = 0.09f;
    [Tooltip("Pause on the target after the blow lands.")]
    public float strikePause = 0.11f;
    [Tooltip("How far behind the target the knight lands, in world units.")]
    public float standOff = 2.2f;
    [Tooltip("Time scale held during the execution strike, for a slow-motion flourish.")]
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
    PlayerAudio audioFX;
    Rigidbody rb;
    BoxCollider box;
    CameraFollow cam;
    Camera mainCam;
    float rechargeDelayTimer;

    Enemy markedEnemy;

    /// <summary>0..1 fill of charge slot <paramref name="index"/>, for the UI.</summary>
    public float ChargeFill(int index)
    {
        float c = charge - index;
        return Mathf.Clamp01(c);
    }
    public bool IsSlowing => slowing;
    public float ActionRadius => actionRadius;

    /// <summary>Restore time-warp charge when the player kills an enemy.</summary>
    public void OnEnemyKilled()
    {
        charge = Mathf.Min(maxCharges, charge + killChargeReward);
    }

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        audioFX = GetComponent<PlayerAudio>();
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
        if (audioFX != null) audioFX.PlayWarpEnter();
    }

    void ExitSlow()
    {
        slowing = false;
        if (TimeController.Instance != null) TimeController.Instance.RequestSlow(false);
        TimeWarpFX.OnExit(transform.position);
        if (audioFX != null) audioFX.PlayWarpExit();

        // The single mark is cashed in the moment time resumes: the knight blinks behind
        // the marked enemy and strikes. The camera stays pulled back until the strike finishes.
        if (markedEnemy != null && markedEnemy.IsDead) markedEnemy = null;
        markedCount = markedEnemy != null ? 1 : 0;

        if (markedEnemy != null && !executing) StartCoroutine(ExecuteMark());
        else if (cam != null) cam.SetZoomOffset(0f);
    }

    /// <summary>
    /// Blink behind the single marked enemy and strike it.
    /// </summary>
    IEnumerator ExecuteMark()
    {
        executing = true;
        var combat = GetComponent<PlayerCombat>();

        // Kinematic for the duration: the controller writes velocity every FixedUpdate and
        // a kinematic body ignores it, so this takes the knight out of its hands cleanly.
        bool wasKinematic = rb != null && rb.isKinematic;
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.isKinematic = true; }
        if (TimeController.Instance != null) TimeController.Instance.RequestExecutionScale(executionTimeScale);

        Enemy target = markedEnemy;
        if (target != null && !target.IsDead)
        {
            // Prefer landing behind the target at its ground level; if blocked, fall back to in front.
            var targetBox = target.GetComponent<BoxCollider>();
            float playerFeetOffset = box != null ? (transform.position.y - box.bounds.min.y) : 0f;
            float groundY = targetBox != null ? (targetBox.bounds.min.y + playerFeetOffset) : target.transform.position.y;

            int behind = -target.Facing;
            int inFront = target.Facing;
            Vector3 behindDest = new Vector3(target.transform.position.x + behind * standOff, groundY, transform.position.z);
            Vector3 frontDest = new Vector3(target.transform.position.x + inFront * standOff, groundY, transform.position.z);

            bool canLandBehind = IsDestinationClear(behindDest);
            int side = canLandBehind ? behind : inFront;
            Vector3 dest = canLandBehind ? behindDest : frontDest;

            Vector3 from = transform.position;
            TimeWarpFX.OnBlink(from, dest);
            if (audioFX != null) audioFX.PlayWarpExecutionZip();

            float t = 0f;
            while (t < 1f)
            {
                t += Time.unscaledDeltaTime / Mathf.Max(zipTime, 0.01f);
                var p = Vector3.Lerp(from, dest, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)));
                if (rb != null) rb.position = p;
                transform.position = p;
                yield return null;
            }

            if (controller != null) controller.SetFacing(-side);   // turn to face the target
            target.SetMarked(false);

            if (target.IsAttacking)
            {
                // Teleporting into an enemy mid-attack punishes the player with a counter-hit.
                if (rb != null) { rb.isKinematic = wasKinematic; rb.linearVelocity = Vector3.zero; }
                if (TimeController.Instance != null) TimeController.Instance.RequestExecutionScale(0f);
                if (cam != null) cam.SetZoomOffset(0f);

                if (combat != null)
                {
                    combat.TakeDamage(new DamageInfo
                    {
                        amount = target.CurrentAttackDamage,
                        sourcePoint = target.transform.position,
                        knockback = combat.hitKnockback,
                        isCritical = false,
                        attacker = target.gameObject
                    });
                }

                markedEnemy = null;
                markedCount = 0;
                executing = false;
                yield break;
            }

            if (audioFX != null) audioFX.PlayWarpExecutionStrike();
            if (combat != null) combat.ExecuteStrike(target);

            yield return new WaitForSecondsRealtime(strikePause);
        }

        if (rb != null) { rb.isKinematic = wasKinematic; rb.linearVelocity = Vector3.zero; }
        if (TimeController.Instance != null) TimeController.Instance.RequestExecutionScale(0f);
        if (cam != null) cam.SetZoomOffset(0f);

        markedEnemy = null;
        markedCount = 0;
        executing = false;
    }

    /// <summary>A click while slowed: mark a single enemy within range. Clicking empty space does nothing.</summary>
    void OnWarpClick()
    {
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        Vector3 world = ScreenToPlayerPlane(Mouse.current.position.ReadValue());

        var enemy = EnemyNear(world);
        if (enemy != null) MarkEnemy(enemy);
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
        float maxReachSqr = actionRadius * actionRadius;

        foreach (var e in Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None))
        {
            if (e.IsDead) continue;

            // Enemy must be within actionRadius of the player
            var toEnemy = e.transform.position - transform.position;
            toEnemy.z = 0f;
            if (toEnemy.sqrMagnitude > maxReachSqr) continue;

            // Enemy must be within enemyClickRadius of the click position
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
        if (markedEnemy == e) return;
        if (markedEnemy != null) markedEnemy.SetMarked(false);

        markedEnemy = e;
        e.SetMarked(true);
        markedCount = 1;
        if (audioFX != null) audioFX.PlayWarpMark();
    }

    bool IsDestinationClear(Vector3 candidate)
    {
        Vector3 half = box != null ? Vector3.Scale(box.size, transform.lossyScale) * 0.5f : Vector3.one * 0.5f;
        half = new Vector3(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z)) * 0.95f;
        Vector3 offset = box != null ? Vector3.Scale(box.center, transform.lossyScale) : Vector3.zero;
        return !Physics.CheckBox(candidate + offset, half, Quaternion.identity, blockMask, QueryTriggerInteraction.Ignore);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, actionRadius);
    }
}
