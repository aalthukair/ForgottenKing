using UnityEngine;

/// <summary>
/// Turns off character-vs-character physics collision.
///
/// Without this, a player or enemy can come to rest on top of another one. Their ground
/// check only accepts the Ground/Wall layers, so standing on another character reads as
/// "not grounded" - the controller keeps applying gravity and plays the fall animation
/// forever while physically supported. That is the infinite-falling bug.
///
/// Disabling the collision outright is the honest fix: characters were never meant to be
/// standable surfaces. Spacing between enemies is already handled by EnemyAI's separation
/// steering, and knockback by EnemyPush, so neither relies on bodies physically colliding.
///
/// Attack hitboxes are unaffected: they detect with Physics.OverlapBox, which is a query
/// and ignores the layer collision matrix entirely.
/// </summary>
[DefaultExecutionOrder(-200)]
public class PhysicsLayers : MonoBehaviour
{
    [Tooltip("Players and enemies pass through each other instead of stacking.")]
    public bool ignorePlayerVsEnemy = true;
    [Tooltip("Enemies pass through each other instead of forming towers.")]
    public bool ignoreEnemyVsEnemy = true;

    void Awake() => Apply();

    void OnValidate()
    {
        if (Application.isPlaying) Apply();
    }

    void Apply()
    {
        int player = LayerMask.NameToLayer("Player");
        int enemy = LayerMask.NameToLayer("Enemy");

        if (player >= 0 && enemy >= 0)
            Physics.IgnoreLayerCollision(player, enemy, ignorePlayerVsEnemy);

        if (enemy >= 0)
            Physics.IgnoreLayerCollision(enemy, enemy, ignoreEnemyVsEnemy);
    }
}
