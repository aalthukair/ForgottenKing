using UnityEngine;

/// <summary>
/// Smooth 2.5D follow camera. Pans on X/Y only - never rotates, never changes its Z depth.
/// A dead zone plus velocity look-ahead keeps the knight off dead-centre, which reads
/// much better than a camera welded to the character.
/// </summary>
[DisallowMultipleComponent]
public class CameraFollow : MonoBehaviour
{
    [Header("Target")]
    public Transform target;
    [Tooltip("Constant offset from the target, in world units.")]
    public Vector2 offset = new Vector2(0f, 1.6f);

    [Header("Dead Zone")]
    [Tooltip("The camera does not move while the target stays inside this box (world units, half-extents).")]
    public Vector2 deadZone = new Vector2(2.2f, 1.6f);

    [Header("Smoothing")]
    [Tooltip("Approx. seconds to catch up. Higher = lazier camera.")]
    public float smoothTime = 0.22f;
    public float maxSpeed = 60f;

    [Header("Look Ahead")]
    [Tooltip("How far the camera leads the target based on horizontal velocity.")]
    public float lookAheadDistance = 2.6f;
    [Tooltip("Speed at which look-ahead reaches full extent.")]
    public float lookAheadAtSpeed = 9f;
    [Tooltip("Seconds for the look-ahead to swing across when direction changes.")]
    public float lookAheadSmooth = 0.45f;

    [Header("Vertical")]
    [Tooltip("Vertical catch-up is slower, so jumps do not yank the camera.")]
    public float verticalSmoothMult = 1.8f;

    [Header("Zoom")]
    [Tooltip("Unscaled seconds to reach a requested zoom offset.")]
    public float zoomSmooth = 0.20f;

    [Header("Shake")]
    [Tooltip("How quickly a shake dies off. Higher = snappier.")]
    public float shakeDamping = 9f;
    [Tooltip("Hard ceiling on shake displacement, so nothing can throw the camera off the player.")]
    public float maxShake = 0.35f;
    [Tooltip("How many times a second the shake snaps to a new offset. Higher = busier.")]
    public float shakeFrequency = 34f;
    [Tooltip("0 = even falloff, 1 = all the throw in the first few frames.")]
    [Range(0f, 1f)] public float shakePunch = 0.75f;
    [Tooltip("Vertical shake relative to horizontal. Under 1 keeps the horizon steadier.")]
    [Range(0f, 1f)] public float verticalShakeMult = 0.7f;

    float fixedZ;
    Vector3 currentVel;
    float lookAhead, lookAheadVel;
    Rigidbody targetBody;

    float zoomOffset, zoomTarget, zoomVel;
    float shakeAmount;
    Vector2 shakeSeed;
    Vector2 shakeStep;
    float shakeStepTimer;

    /// <summary>Push the camera back (negative) or in (positive) from its resting depth.</summary>
    public void SetZoomOffset(float offset) => zoomTarget = offset;

    /// <summary>Kick the camera. Amount is in world units of maximum displacement.</summary>
    public void Shake(float amount)
    {
        shakeAmount = Mathf.Min(Mathf.Max(shakeAmount, amount), maxShake);
        shakeSeed = new Vector2(Random.value * 100f, Random.value * 100f);
    }

    void Start()
    {
        fixedZ = transform.position.z;

        if (target == null)
        {
            var pc = FindFirstObjectByType<PlayerController>();
            if (pc != null) target = pc.transform;
        }
        if (target != null)
        {
            targetBody = target.GetComponent<Rigidbody>();
            // Start framed on the target so the first frame does not slide into place.
            transform.position = new Vector3(target.position.x + offset.x, target.position.y + offset.y, fixedZ);
        }
    }

    void LateUpdate()
    {
        if (target == null) return;

        // Everything here runs on UNSCALED time. During a time warp the world crawls, but
        // the camera still has to frame the scene responsively or the planning view is useless.
        float dt = Time.unscaledDeltaTime;

        zoomOffset = Mathf.SmoothDamp(zoomOffset, zoomTarget, ref zoomVel, zoomSmooth, Mathf.Infinity, dt);
        // Exponential decay with a hard cutoff. The previous curve crawled toward zero and
        // left a small permanent offset, which is what made the camera sit off the player.
        shakeAmount *= Mathf.Exp(-shakeDamping * dt);
        if (shakeAmount < 0.004f) shakeAmount = 0f;

        float vx = targetBody != null ? targetBody.linearVelocity.x : 0f;
        float desiredLookAhead = Mathf.Clamp(vx / Mathf.Max(lookAheadAtSpeed, 0.01f), -1f, 1f) * lookAheadDistance;
        lookAhead = Mathf.SmoothDamp(lookAhead, desiredLookAhead, ref lookAheadVel, lookAheadSmooth, Mathf.Infinity, dt);

        Vector3 cam = transform.position;
        float focusX = target.position.x + offset.x + lookAhead;
        float focusY = target.position.y + offset.y;

        // Only chase once the target has left the dead zone, then chase to the zone edge.
        float dx = focusX - cam.x;
        float dy = focusY - cam.y;
        float targetX = cam.x;
        float targetY = cam.y;

        if (Mathf.Abs(dx) > deadZone.x) targetX = focusX - Mathf.Sign(dx) * deadZone.x;
        if (Mathf.Abs(dy) > deadZone.y) targetY = focusY - Mathf.Sign(dy) * deadZone.y;

        float newX = Mathf.SmoothDamp(cam.x, targetX, ref currentVel.x, smoothTime, maxSpeed, dt);
        float newY = Mathf.SmoothDamp(cam.y, targetY, ref currentVel.y, smoothTime * verticalSmoothMult, maxSpeed, dt);

        // Shake is a pure offset layered on top, so it never fights the follow or drifts.
        //
        // Sample-and-hold rather than a sine: the offset snaps to a new random direction
        // at a fixed rate and HOLDS there until the next step. A sine sweeps smoothly
        // through every position in between, which is what read as floaty; holding each
        // position makes the camera look struck instead of swayed. Each step is mirrored
        // against the previous one so the pair averages to zero and the shake cannot
        // leave the camera sitting off the player.
        Vector2 shake = Vector2.zero;
        if (shakeAmount > 0f)
        {
            shakeStepTimer -= dt;
            if (shakeStepTimer <= 0f)
            {
                shakeStepTimer += 1f / Mathf.Max(shakeFrequency, 0.01f);
                float ang = Random.value * Mathf.PI * 2f;
                var next = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang) * verticalShakeMult);
                // Bias away from the previous step so successive holds oppose each other.
                if (Vector2.Dot(next, shakeStep) > 0f) next = -next;
                shakeStep = next;
            }
            // Sharpened falloff: the first frames carry most of the throw.
            float punch = shakeAmount * shakeAmount / Mathf.Max(maxShake, 0.0001f);
            shake = shakeStep * Mathf.Lerp(shakeAmount, punch, shakePunch);
        }
        else shakeStepTimer = 0f;

        // Rotation is never written at all; Z only ever moves by the zoom offset.
        transform.position = new Vector3(newX + shake.x, newY + shake.y, fixedZ + zoomOffset);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        Gizmos.DrawWireCube(transform.position, new Vector3(deadZone.x * 2f, deadZone.y * 2f, 0.1f));
    }
}
