using UnityEngine;

/// <summary>
/// Watches the controller and emits the movement particles: dust kicked up while running,
/// a puff on take-off, and a landing puff whose size scales with how hard you hit.
///
/// Kept separate from PlayerController so the movement code stays about movement.
/// </summary>
[RequireComponent(typeof(PlayerController))]
public class PlayerFX : MonoBehaviour
{
    [Header("Run Dust")]
    [Tooltip("Minimum speed before the knight kicks up dust.")]
    public float runDustMinSpeed = 3.5f;
    [Tooltip("Seconds between dust puffs while running.")]
    public float runDustInterval = 0.085f;

    [Header("Landing")]
    [Tooltip("Minimum downward speed to raise a landing puff.")]
    public float landMinSpeed = 6f;

    PlayerController controller;
    PlayerAudio audioFX;
    Rigidbody rb;
    BoxCollider box;

    bool wasGrounded = true;
    bool wasDashing;
    float lastFallSpeed;
    float dustTimer;

    void Awake()
    {
        controller = GetComponent<PlayerController>();
        audioFX = GetComponent<PlayerAudio>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
    }

    [Header("Spawn height")]
    [Tooltip("Lifts every ground effect off the collider floor. The collider bottom sits " +
             "below where the boots actually read, so dust spawned there looks like it is " +
             "coming out of the floor rather than off the player.")]
    public float feetLift = 0.85f;
    [Tooltip("Extra lift for the landing puff, which reads better a little higher still.")]
    public float landLift = 0.5f;

    Vector3 Feet()
    {
        if (box == null) return transform.position + Vector3.up * feetLift;
        var b = box.bounds;
        return new Vector3(b.center.x, b.min.y + feetLift, b.center.z);
    }

    void Update()
    {
        if (rb == null) return;

        float vx = rb.linearVelocity.x;
        float vy = rb.linearVelocity.y;
        bool grounded = controller.IsGrounded;

        // Remember the worst fall speed so the landing puff can be sized by the impact.
        if (!grounded && vy < 0f) lastFallSpeed = Mathf.Max(lastFallSpeed, -vy);

        if (grounded && !wasGrounded)
        {
            if (lastFallSpeed >= landMinSpeed) FXKit.LandPuff(Feet() + Vector3.up * landLift, lastFallSpeed);
            if (audioFX != null) audioFX.PlayLand(lastFallSpeed);
            lastFallSpeed = 0f;
        }
        else if (!grounded && wasGrounded && vy > 0.5f)
        {
            FXKit.JumpPuff(Feet());
        }
        wasGrounded = grounded;

        // One bigger smoke kick on the frame a dash or roll starts.
        bool dashing = controller.IsDashing;
        if (dashing && !wasDashing) FXKit.DashPuff(Feet(), controller.Facing);
        wasDashing = dashing;

        // Running dust, including the skid of a slide.
        bool skidding = controller.state == PlayerController.MoveState.Slide;
        if (grounded && (Mathf.Abs(vx) >= runDustMinSpeed || skidding))
        {
            dustTimer -= Time.unscaledDeltaTime;
            if (dustTimer <= 0f)
            {
                dustTimer = skidding ? runDustInterval * 0.45f : runDustInterval;
                int moveDir = vx >= 0f ? 1 : -1;
                // A slide drags a low sheet of dust behind the boots; a run just kicks
                // up the usual smoke puff.
                if (skidding) FXKit.SlideDust(Feet(), moveDir);
                else FXKit.RunDust(Feet(), moveDir);
            }
        }
        else dustTimer = 0f;
    }
}
