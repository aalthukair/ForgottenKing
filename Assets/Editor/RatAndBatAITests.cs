using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// EditMode unit tests verifying the Rat &amp; Bat prefabs, standalone AI helpers,
/// burrowed untargetability, and interior-platform pass-through filtering.
/// </summary>
public class RatAndBatAITests
{
    readonly List<GameObject> tempObjects = new List<GameObject>();

    [TearDown]
    public void TearDown()
    {
        for (int i = tempObjects.Count - 1; i >= 0; i--)
        {
            if (tempObjects[i] != null)
            {
                Object.DestroyImmediate(tempObjects[i]);
            }
        }
        tempObjects.Clear();
    }

    GameObject CreateTempObject(string name, Vector3 pos = default)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        tempObjects.Add(go);
        return go;
    }

    [Test]
    public void RatAndBatPrefabs_HaveStandaloneAIComponentsAndHitboxCurves()
    {
        var ratPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Sprites/Enemies/Rat/Rat.prefab");
        var batPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Sprites/Enemies/Bat/Bat.prefab");

        Assert.IsNotNull(ratPrefab, "Rat.prefab should load cleanly.");
        Assert.IsNotNull(batPrefab, "Bat.prefab should load cleanly.");

        Assert.AreEqual("Enemy", ratPrefab.tag);
        Assert.AreEqual("Enemy", batPrefab.tag);

        Assert.IsNotNull(ratPrefab.GetComponent<RatAI>(), "Rat.prefab must have RatAI.");
        Assert.IsNull(ratPrefab.GetComponent<EnemyAI>(), "Rat.prefab must NOT use EnemyAI.");

        Assert.IsNotNull(batPrefab.GetComponent<BatAI>(), "Bat.prefab must have BatAI.");
        Assert.IsNull(batPrefab.GetComponent<EnemyAI>(), "Bat.prefab must NOT use EnemyAI.");

        var ratEnemy = ratPrefab.GetComponent<Enemy>();
        var batEnemy = batPrefab.GetComponent<Enemy>();
        Assert.IsNotNull(ratEnemy);
        Assert.IsNotNull(batEnemy);
        Assert.IsTrue(ratEnemy.useFullClipAttackDuration);
        Assert.IsTrue(batEnemy.useFullClipAttackDuration);
        Assert.IsNotNull(ratEnemy.attackHitbox);
        Assert.IsNotNull(batEnemy.attackHitbox);

        var batRb = batPrefab.GetComponent<Rigidbody>();
        Assert.IsNotNull(batRb);
        Assert.IsFalse(batRb.useGravity, "Bat Rigidbody should have gravity disabled on prefab.");
    }

    [Test]
    public void EnemyUntargetable_BlocksDamageAndClearsMarkUntilRestored()
    {
        var go = CreateTempObject("TestRatEnemy");
        go.AddComponent<Rigidbody>();
        go.AddComponent<BoxCollider>();
        var sr = go.AddComponent<SpriteRenderer>();
        var enemy = go.AddComponent<Enemy>();
        enemy.maxHealth = 20f;
        enemy.health = 20f;

        enemy.SetMarked(true);
        Assert.IsTrue(enemy.marked);

        enemy.SetUntargetable(true);
        Assert.IsTrue(enemy.IsUntargetable);
        Assert.IsFalse(enemy.marked, "Entering untargetable burrow state must clear active Time-Warp mark.");

        enemy.SetMarked(true);
        Assert.IsFalse(enemy.marked, "Cannot mark an untargetable burrowed enemy.");

        enemy.TakeDamage(new DamageInfo { amount = 10f, sourcePoint = Vector3.zero, knockback = 2f });
        Assert.AreEqual(20f, enemy.health, 0.001f, "Burrowed untargetable enemy must ignore damage.");

        enemy.SetUntargetable(false);
        Assert.IsFalse(enemy.IsUntargetable);
        enemy.TakeDamage(new DamageInfo { amount = 7f, sourcePoint = Vector3.zero, knockback = 2f });
        Assert.AreEqual(13f, enemy.health, 0.001f, "Surfaced enemy should take damage normally.");
        Assert.IsNotNull(sr);
    }

    [Test]
    public void RatAIHelpers_DetectSamePlatformAndClampBurrowWithinEdges()
    {
        var platA = CreateTempObject("PlatformA", new Vector3(0f, 5f, 0f)).AddComponent<BoxCollider>();
        platA.size = new Vector3(12f, 1f, 2f);

        var platB = CreateTempObject("PlatformB", new Vector3(10f, 11f, 0f)).AddComponent<BoxCollider>();
        platB.size = new Vector3(10f, 1f, 2f);

        Assert.IsTrue(RatAI.AreOnSamePlatform(platA, 5.5f, platA, 5.5f));
        Assert.IsFalse(RatAI.AreOnSamePlatform(platA, 5.5f, platB, 11.5f));

        Bounds boundsA = new Bounds(new Vector3(0f, 5f, 0f), new Vector3(12f, 1f, 2f)); // [-6, +6]
        Assert.AreEqual(0f, RatAI.ClampBurrowXToPlatform(0f, boundsA, 0.5f), 0.001f);
        Assert.AreEqual(5.5f, RatAI.ClampBurrowXToPlatform(20f, boundsA, 0.5f), 0.001f);
        Assert.AreEqual(-5.5f, RatAI.ClampBurrowXToPlatform(-20f, boundsA, 0.5f), 0.001f);
    }

    [Test]
    public void BatAIHelper_IgnoresInteriorPlatformsWhileKeepingArenaBoundariesSolid()
    {
        var bottomFloor = CreateTempObject("bottomPlatform", new Vector3(0f, 0f, 0f));
        var bottomCol = bottomFloor.AddComponent<BoxCollider>();
        bottomCol.size = new Vector3(60f, 1f, 4f);
        bottomFloor.AddComponent<PlatformEntries>();

        var leftWall = CreateTempObject("leftWall", new Vector3(-30f, 15f, 0f));
        var leftWallCol = leftWall.AddComponent<BoxCollider>();
        leftWallCol.size = new Vector3(2f, 30f, 4f);

        var topWall = CreateTempObject("topWall", new Vector3(0f, 30f, 0f));
        var topWallCol = topWall.AddComponent<BoxCollider>();
        topWallCol.size = new Vector3(60f, 2f, 4f);

        var interiorPlatform = CreateTempObject("Platform", new Vector3(8f, 7f, 0f));
        var interiorCol = interiorPlatform.AddComponent<BoxCollider>();
        interiorCol.size = new Vector3(14f, 1f, 4f);
        interiorPlatform.AddComponent<OneWayPlatform>();

        Assert.IsTrue(BatAI.ShouldIgnorePlatformCollider(interiorCol, bottomCol), "Bat must pass through interior OneWayPlatforms.");
        Assert.IsFalse(BatAI.ShouldIgnorePlatformCollider(bottomCol, bottomCol), "Bat must not pass through bottomPlatform.");
        Assert.IsFalse(BatAI.ShouldIgnorePlatformCollider(leftWallCol, bottomCol), "Bat must not pass through leftWall.");
        Assert.IsFalse(BatAI.ShouldIgnorePlatformCollider(topWallCol, bottomCol), "Bat must not pass through topWall.");
    }
}
