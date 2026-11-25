using UnityEngine;

/// <summary>
/// Defensive self-save push for the enemy.
/// After the player lands <see cref="hitsBeforePush"/> hits (including a teleportation strike),
/// the enemy immediately shoves the player away by <see cref="pushDistance"/> world units
/// to break the combo and save himself.
/// </summary>
[RequireComponent(typeof(Enemy))]
[DisallowMultipleComponent]
public class EnemyPush : MonoBehaviour
{
    [Header("Trigger Settings")]
    [Tooltip("Number of hits the player can land (including the hit from teleportation) before the enemy pushes the player back.")]
    [Min(1)] public int hitsBeforePush = 2;
    [Tooltip("Seconds without taking a hit before the hit counter resets to 0. Set to 0 to never reset until a push occurs.")]
    [Min(0f)] public float hitCountResetDelay = 3.0f;
    [Tooltip("Ensures the enemy survives the hit that triggers its defensive push so it can push the player to save itself.")]
    public bool surviveToPush = true;
    [Tooltip("How many times this enemy can prevent lethal damage on a push trigger (1 = saves itself on the first 2-hit combo, can die afterwards).")]
    [Min(0)] public int maxLethalSaves = 1;

    [Header("Push Distance & Motion")]
    [Tooltip("Horizontal distance (in world units) the player will be pushed away from the enemy.")]
    [Min(0.5f)] public float pushDistance = 5.5f;
    [Tooltip("Duration (in seconds) over which the player travels pushDistance.")]
    [Min(0.05f)] public float pushDuration = 0.25f;
    [Tooltip("Upward velocity applied to the player at the start of the push for a slight knockback hop.")]
    [Min(0f)] public float pushUpwardLift = 3.5f;
    [Tooltip("Extra stun time (in seconds) after the push finishes before the player regains movement control.")]
    [Min(0f)] public float postPushStun = 0.08f;
    [Tooltip("Optional damage dealt to the player by the defensive push (0 = pure push with no damage).")]
    [Min(0f)] public float pushDamage = 0f;

    [Header("Enemy Recovery & Feedback")]
    [Tooltip("Clears the enemy's hit-stun and knockback velocity when pushing so the enemy stands his ground.")]
    public bool clearEnemyStunOnPush = true;
    [Tooltip("Camera shake intensity when the push triggers.")]
    [Min(0f)] public float pushCameraShake = 0.18f;
    [Tooltip("Hitstop freeze duration when the push triggers.")]
    [Min(0f)] public float pushHitstop = 0.05f;

    [Header("Debug (read-only)")]
    public int currentHitCount;
    public int lethalSavesUsed;

    Enemy enemy;
    EnemyAudio audioFX;
    float hitResetTimer;

    /// <summary>True during TakeDamage if the current hit triggered a defensive push.</summary>
    public bool DidPushThisHit { get; private set; }

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        audioFX = GetComponent<EnemyAudio>();
    }

    void Update()
    {
        if (enemy != null && enemy.IsDead)
        {
            currentHitCount = 0;
            return;
        }

        if (currentHitCount > 0 && hitCountResetDelay > 0f)
        {
            hitResetTimer -= Time.deltaTime;
            if (hitResetTimer <= 0f)
                currentHitCount = 0;
        }
    }

    /// <summary>
    /// Called by <see cref="Enemy.TakeDamage"/> whenever a hit lands on this enemy.
    /// Counts player hits (both normal melee and teleportation strikes) and triggers the push
    /// once <see cref="hitsBeforePush"/> is reached.
    /// </summary>
    public bool ProcessHit(DamageInfo info, ref float enemyHealth)
    {
        DidPushThisHit = false;
        if (enemy == null || enemy.IsDead) return false;

        currentHitCount++;
        hitResetTimer = hitCountResetDelay;

        if (currentHitCount < Mathf.Max(1, hitsBeforePush))
            return false;

        // Reached the hit threshold (e.g., 2 hits).
        currentHitCount = 0;

        if (enemyHealth <= 0f)
        {
            if (surviveToPush && lethalSavesUsed < maxLethalSaves)
            {
                lethalSavesUsed++;
                enemyHealth = Mathf.Max(1f, Mathf.Min(10f, enemy.maxHealth * 0.34f));
            }
            else
            {
                return false;
            }
        }

        ExecutePush(info.attacker);
        DidPushThisHit = true;
        return true;
    }

    /// <summary>
    /// Pushes the player away from this enemy by <see cref="pushDistance"/> world units.
    /// </summary>
    public void ExecutePush(GameObject attackerObj = null)
    {
        PlayerCombat playerCombat = null;
        PlayerController playerController = null;

        if (attackerObj != null)
        {
            playerCombat = attackerObj.GetComponentInParent<PlayerCombat>();
            playerController = attackerObj.GetComponentInParent<PlayerController>();
        }

        if (playerController == null)
        {
            playerController = Object.FindFirstObjectByType<PlayerController>();
            if (playerController != null && playerCombat == null)
                playerCombat = playerController.GetComponent<PlayerCombat>();
        }

        if (playerController == null) return;

        float dx = playerController.transform.position.x - transform.position.x;
        int pushDir = Mathf.Abs(dx) > 0.01f ? (dx > 0f ? 1 : -1) : (enemy != null ? enemy.Facing : 1);

        if (enemy != null)
            enemy.SetFacing(pushDir);

        if (playerCombat != null)
        {
            playerCombat.OnPushedByEnemy(pushDir, pushDistance, pushDuration, pushUpwardLift, postPushStun, pushDamage, gameObject);
        }
        else
        {
            playerController.ApplyPush(pushDir, pushDistance, pushDuration, pushUpwardLift, postPushStun);
        }

        // Visual and audio feedback for the defensive shove
        Vector3 midPoint = Vector3.Lerp(transform.position, playerController.transform.position, 0.5f);
        FXKit.Swipe(midPoint, pushDir);
        FXKit.JumpPuff(midPoint);

        if (pushCameraShake > 0f) GameFeel.Shake(pushCameraShake);
        if (pushHitstop > 0f) GameFeel.Hitstop(pushHitstop);

        if (audioFX == null) audioFX = GetComponent<EnemyAudio>();
        if (audioFX != null) audioFX.PlayAttackSwing(0);
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    static void AutoAttachInEditor()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;

            const string prefabPath = "Assets/Sprites/Martial Hero/Enemy.prefab";
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null && prefab.GetComponent<EnemyPush>() == null)
            {
                prefab.AddComponent<EnemyPush>();
                UnityEditor.EditorUtility.SetDirty(prefab);
                UnityEditor.PrefabUtility.SavePrefabAsset(prefab);
            }

            var enemies = FindObjectsByType<Enemy>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            bool sceneDirty = false;
            foreach (var e in enemies)
            {
                if (e != null && e.GetComponent<EnemyPush>() == null)
                {
                    e.gameObject.AddComponent<EnemyPush>();
                    sceneDirty = true;
                }
            }
            if (sceneDirty)
            {
                UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
                UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
            }
        };
    }
#endif
}
