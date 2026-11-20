using UnityEngine;

/// <summary>
/// Autonomous AI for the Martial Hero enemy:
/// - Walks toward the player when near.
/// - Jumps and dashes toward the player when far away.
/// - Uses Attack1 (1 damage) in melee range, and Attack2 while jumping toward the player.
/// </summary>
[RequireComponent(typeof(Enemy))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BoxCollider))]
public class EnemyAI : MonoBehaviour
{
    [Header("Detection")]
    [Tooltip("Maximum horizontal distance to notice and chase the player.")]
    public float aggroRange = 24f;
    [Tooltip("Beyond this horizontal distance, the enemy jumps and dashes to close the gap.")]
    public float farRange = 7.5f;
    [Tooltip("Horizontal distance to stop walking and perform Attack1.")]
    public float meleeRange = 2.6f;

    [Header("Walk")]
    public float walkSpeed = 4.2f;
    public float walkAccel = 28f;

    [Header("Jump & Dash")]
    public float jumpVelocity = 12.5f;
    public float dashSpeed = 14f;
    public float dashDuration = 0.42f;
    public float dashCooldown = 1.6f;
    [Tooltip("Extra downward acceleration so jumps feel crisp rather than floaty.")]
    public float extraGravity = 22f;

    [Header("Attacks")]
    public float attack1Cooldown = 1.1f;
    public float attack2Cooldown = 1.5f;
    [Tooltip("Horizontal distance while airborne to trigger the jumping Attack2 slash.")]
    public float jumpAttackRange = 4.8f;

    [Header("Ground Check")]
    [Tooltip("Layers counted as solid ground (layers 6 and 7 in SampleScene = 192).")]
    public LayerMask groundMask = 192;
    public float groundCheckDist = 0.12f;
    public float groundCastLift = 0.10f;
    [Range(0f, 1f)] public float minGroundNormalY = 0.5f;

    Enemy enemy;
    Rigidbody rb;
    BoxCollider box;
    Animator anim;
    PlayerCombat target;

    bool grounded = true;
    float dashTimer;
    float dashCooldownTimer;
    float attack1CooldownTimer;
    float attack2CooldownTimer;
    bool airAttackTriggered;

    static readonly int H_Grounded = Animator.StringToHash("Grounded");
    static readonly int H_VelY     = Animator.StringToHash("VelY");

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
        anim = GetComponentInChildren<Animator>();
        FindTarget();
    }

    void FindTarget()
    {
        if (target == null) target = Object.FindFirstObjectByType<PlayerCombat>();
    }

    void Update()
    {
        if (dashCooldownTimer > 0f) dashCooldownTimer -= Time.deltaTime;
        if (attack1CooldownTimer > 0f) attack1CooldownTimer -= Time.deltaTime;
        if (attack2CooldownTimer > 0f) attack2CooldownTimer -= Time.deltaTime;

        if (anim != null)
        {
            anim.SetBool(H_Grounded, grounded);
            anim.SetFloat(H_VelY, rb.linearVelocity.y);
        }
    }

    void FixedUpdate()
    {
        if (enemy.IsDead || enemy.IsStunned)
        {
            enemy.IsLocomotionControlled = false;
            dashTimer = 0f;
            return;
        }

        UpdateGrounded();

        if (!grounded && extraGravity > 0f)
        {
            rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
        }

        if (target == null) FindTarget();

        if (target == null || target.IsDead)
        {
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        float dx = target.transform.position.x - transform.position.x;
        float absDx = Mathf.Abs(dx);
        float dy = target.transform.position.y - transform.position.y;
        int dir = dx >= 0f ? 1 : -1;

        if (absDx > aggroRange)
        {
            enemy.IsLocomotionControlled = true;
            BrakeHorizontal();
            return;
        }

        enemy.IsLocomotionControlled = true;

        if (dashTimer > 0f)
        {
            dashTimer -= Time.fixedDeltaTime;
        }

        // While swinging: Attack1 plants feet on the ground; Attack2 keeps airborne momentum.
        if (enemy.IsAttacking)
        {
            if (enemy.CurrentAttackIndex == 0 && grounded)
                BrakeHorizontal();
            return;
        }

        enemy.SetFacing(dir);

        if (!grounded)
        {
            // Second attack: done while jumping toward the player.
            if (!airAttackTriggered && attack2CooldownTimer <= 0f && absDx <= jumpAttackRange && Mathf.Abs(dy) <= 4.5f)
            {
                airAttackTriggered = true;
                attack2CooldownTimer = attack2Cooldown;
                enemy.Attack(1);
            }
            return;
        }

        // Grounded decisions
        if (absDx <= meleeRange && Mathf.Abs(dy) <= 3.0f)
        {
            BrakeHorizontal();
            if (attack1CooldownTimer <= 0f)
            {
                attack1CooldownTimer = attack1Cooldown;
                enemy.Attack(0);
            }
        }
        else if (absDx > farRange && dashCooldownTimer <= 0f)
        {
            // Far away: jump and dash toward the player.
            dashTimer = dashDuration;
            dashCooldownTimer = dashCooldown;
            airAttackTriggered = false;
            grounded = false;
            rb.linearVelocity = new Vector2(dir * dashSpeed, jumpVelocity);
        }
        else
        {
            // Near/mid range: walk toward the player.
            var v = rb.linearVelocity;
            v.x = Mathf.MoveTowards(v.x, dir * walkSpeed, walkAccel * Time.fixedDeltaTime);
            rb.linearVelocity = v;
        }
    }

    void BrakeHorizontal()
    {
        var v = rb.linearVelocity;
        v.x = Mathf.MoveTowards(v.x, 0f, walkAccel * Time.fixedDeltaTime);
        rb.linearVelocity = v;
    }

    void UpdateGrounded()
    {
        if (box == null)
        {
            grounded = false;
            return;
        }

        Bounds b = box.bounds;
        Vector3 halfExtents = new Vector3(Mathf.Max(0.05f, b.extents.x * 0.85f), 0.05f, Mathf.Max(0.05f, b.extents.z * 0.5f));
        Vector3 origin = new Vector3(b.center.x, b.min.y + groundCastLift, b.center.z);
        float dist = groundCastLift + groundCheckDist;

        if (Physics.BoxCast(origin, halfExtents, Vector3.down, out RaycastHit hit, Quaternion.identity, dist, groundMask, QueryTriggerInteraction.Ignore))
        {
            bool wasGrounded = grounded;
            grounded = hit.normal.y >= minGroundNormalY && rb.linearVelocity.y <= 0.5f;
            if (grounded && !wasGrounded) airAttackTriggered = false;
        }
        else
        {
            grounded = false;
        }
    }
}
