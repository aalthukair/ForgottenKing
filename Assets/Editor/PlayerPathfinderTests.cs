using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// EditMode unit tests verifying the player-originated pathfinding rules:
/// 1. Flanking 2-nearest main entry selection on multi-entry platforms (e.g. 4-entry bottomPlatform).
/// 2. Maximum of 2 platform entries per path (MainEntry + at most 1 linked/sub-entry).
/// 3. Strictly even distribution order across the 2 active main entries (|count_A - count_B| <= 1).
/// 4. Accurate stitching and reversal of Player -> Entries -> Enemy A* vector paths.
/// </summary>
public class PlayerPathfinderTests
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

    GameObject CreateTempObject(string name, Vector3 pos)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        tempObjects.Add(go);
        return go;
    }

    [Test]
    public void SelectNearestMainEntries_FourEntryPlatform_PicksNearestLeftAndRight()
    {
        var entries = new List<(int index, Vector3 pos)>
        {
            (0, new Vector3(-30f, 1f, 0f)),
            (1, new Vector3(-10f, 1f, 0f)),
            (2, new Vector3( 10f, 1f, 0f)),
            (3, new Vector3( 30f, 1f, 0f))
        };

        var result = new List<int>();

        // Player at x = -2 -> nearest left is Entry 1 (-10, dist 8), nearest right is Entry 2 (+10, dist 12)
        PlatformEntries.SelectNearestMainEntriesFromPositions(entries, new Vector3(-2f, 1.5f, 0f), 2, result);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(1, result[0]);
        Assert.AreEqual(2, result[1]);

        // Player at x = -12 -> nearest left is Entry 0 (-30, dist 18), nearest right is Entry 1 (-10, dist 2)
        PlatformEntries.SelectNearestMainEntriesFromPositions(entries, new Vector3(-12f, 1.5f, 0f), 2, result);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(1, result[0]);
        Assert.AreEqual(0, result[1]);

        // Player past all entries on the far left (x = -35) -> falls back to 2 closest overall (Entry 0 and Entry 1)
        PlatformEntries.SelectNearestMainEntriesFromPositions(entries, new Vector3(-35f, 1.5f, 0f), 2, result);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(0, result[0]);
        Assert.AreEqual(1, result[1]);
    }

    [Test]
    public void MaxTwoEntriesPerPath_ThreeTierPlatformChain_NeverExceedsTwoEntries()
    {
        // Bottom <-> Mid <-> Top chain; when Player is on Bottom, paths from Bottom may only include
        // Bottom's MainEntry + at most 1 hop (Mid's Entry), never chaining a 3rd entry onto Top.
        var bottomGo = CreateTempObject("BottomPlatform", new Vector3(0f, 0f, 0f));
        bottomGo.AddComponent<BoxCollider>().size = new Vector3(40f, 1f, 4f);
        var bottomPe = bottomGo.AddComponent<PlatformEntries>();
        bottomPe.entryCount = 2;
        bottomPe.SyncEntries(true);

        var midGo = CreateTempObject("MidPlatform", new Vector3(-12f, 6f, 0f));
        midGo.AddComponent<BoxCollider>().size = new Vector3(12f, 1f, 4f);
        var midPe = midGo.AddComponent<PlatformEntries>();
        midPe.entryCount = 2;
        midPe.SyncEntries(true);

        var topGo = CreateTempObject("TopPlatform", new Vector3(-18f, 12f, 0f));
        topGo.AddComponent<BoxCollider>().size = new Vector3(10f, 1f, 4f);
        var topPe = topGo.AddComponent<PlatformEntries>();
        topPe.entryCount = 2;
        topPe.SyncEntries(true);

        midPe.AddLinkedSubEntry(0, bottomPe, bottomPe.entries[0]);
        topPe.AddLinkedSubEntry(0, midPe, midPe.entries[0]);
        PlatformEntries.EnsureRegistryPopulated(true);

        var playerGo = CreateTempObject("TestPlayer", new Vector3(0f, 1.5f, 0f));
        playerGo.AddComponent<BoxCollider>().size = new Vector3(1f, 2f, 1f);
        var pathfinder = PlayerPathfinder.GetOrCreate(playerGo.transform);

        var enemyGo = CreateTempObject("TestEnemyOnTop", new Vector3(-18f, 13.5f, 0f));
        enemyGo.AddComponent<Rigidbody>();
        enemyGo.AddComponent<BoxCollider>();
        enemyGo.AddComponent<Enemy>();
        var enemyAi = enemyGo.AddComponent<EnemyAI>();

        pathfinder.RefreshMainEntriesForPlatform(bottomPe);
        float cost = pathfinder.EvaluateBestRouteOption(
            bottomPe,
            0,
            enemyAi,
            topPe,
            out bool useSecond,
            out PlatformEntries.EntryWaypointStep secondStep);

        Assert.Less(cost, float.MaxValue);
        pathfinder.BuildAndApplyRouteForEnemy(enemyAi, bottomPe, 0, 0, useSecond, secondStep);

        Assert.LessOrEqual(enemyAi.ActiveEntryPath.Count, 2, "Assigned route must never exceed 2 platform entries.");
        Assert.GreaterOrEqual(enemyAi.ActiveEntryPath.Count, 1);
        Assert.AreEqual(bottomPe.entries[0], enemyAi.ActiveEntryPath[enemyAi.ActiveEntryPath.Count - 1].target);
    }

    [Test]
    public void AssignEnemiesEvenlyToMainEntries_MaintainsFiftyFiftyBalanceAcrossAllCounts()
    {
        for (int enemyCount = 1; enemyCount <= 7; enemyCount++)
        {
            var costs = new float[enemyCount, 2];
            var order = new int[enemyCount];
            var assigned = new int[enemyCount];

            // Even if all enemies are closer to Entry 0 than Entry 1, even distribution must split them 50/50!
            for (int i = 0; i < enemyCount; i++)
            {
                costs[i, 0] = 5f + i * 2f;
                costs[i, 1] = 25f + i * 2f;
                order[i] = i;
            }

            PlayerPathfinder.AssignEnemiesEvenlyToMainEntries(2, enemyCount, costs, order, null, false, assigned);

            int count0 = 0;
            int count1 = 0;
            for (int i = 0; i < enemyCount; i++)
            {
                Assert.That(assigned[i], Is.EqualTo(0).Or.EqualTo(1));
                if (assigned[i] == 0) count0++;
                else count1++;
            }

            Assert.LessOrEqual(Mathf.Abs(count0 - count1), 1, $"Expected <= 1 count difference for N={enemyCount}, got {count0} vs {count1}");
        }
    }

    [Test]
    public void AssignEnemiesEvenlyToMainEntries_RebalancesWhenKillCreatesImbalance()
    {
        // Suppose 3 remaining enemies previously had [0, 0, 0] after two Entry-1 enemies died -> must rebalance to 2 vs 1
        float[,] costs =
        {
            { 4f, 20f },
            { 8f, 18f },
            { 12f, 14f }
        };
        int[] order = { 0, 1, 2 };
        int[] existing = { 0, 0, 0 };
        int[] assigned = new int[3];

        PlayerPathfinder.AssignEnemiesEvenlyToMainEntries(2, 3, costs, order, existing, true, assigned);

        int count0 = 0;
        int count1 = 0;
        for (int i = 0; i < 3; i++)
        {
            if (assigned[i] == 0) count0++;
            else count1++;
        }

        Assert.AreEqual(2, count0);
        Assert.AreEqual(1, count1);
        // Closest two keep Entry 0; the 3rd (furthest from Entry 0 / closest to Entry 1) shifts to Entry 1
        Assert.AreEqual(0, assigned[0]);
        Assert.AreEqual(0, assigned[1]);
        Assert.AreEqual(1, assigned[2]);
    }

    [Test]
    public void ReverseAndStitchSegments_ProducesAccurateForwardAndReversedVectorPaths()
    {
        var trunk = new List<Vector3> { new Vector3(0f, 1f, 0f), new Vector3(-4f, 1f, 0f), new Vector3(-8f, 1f, 0f) };
        var branch = new List<Vector3> { new Vector3(-8f, 1f, 0f), new Vector3(-10f, 4f, 0f), new Vector3(-12f, 7f, 0f) };
        var leaf = new List<Vector3> { new Vector3(-12f, 7f, 0f), new Vector3(-16f, 7f, 0f), new Vector3(-20f, 7f, 0f) };

        var forward = new List<Vector3>();
        var reversedSteps = new List<List<Vector3>>();
        var reversedFinal = new List<Vector3>();
        var fullReversed = new List<Vector3>();

        PlayerPathfinder.ReverseAndStitchSegments(
            trunk, null,
            branch, null,
            leaf, null,
            true,
            forward,
            reversedSteps,
            reversedFinal,
            fullReversed,
            null);

        // Forward starts at Player (0,1,0) and ends at Enemy (-20,7,0) with deduplicated joints (7 unique points)
        Assert.AreEqual(7, forward.Count);
        Assert.AreEqual(new Vector3(0f, 1f, 0f), forward[0]);
        Assert.AreEqual(new Vector3(-20f, 7f, 0f), forward[forward.Count - 1]);

        // Reversed has 2 entry step segments: [Enemy -> SecondEntry], [SecondEntry -> MainEntry]
        Assert.AreEqual(2, reversedSteps.Count);
        Assert.AreEqual(new Vector3(-20f, 7f, 0f), reversedSteps[0][0]);
        Assert.AreEqual(new Vector3(-12f, 7f, 0f), reversedSteps[0][reversedSteps[0].Count - 1]);
        Assert.AreEqual(new Vector3(-12f, 7f, 0f), reversedSteps[1][0]);
        Assert.AreEqual(new Vector3(-8f, 1f, 0f), reversedSteps[1][reversedSteps[1].Count - 1]);

        // Full reversed starts at Enemy (-20,7,0) and ends at Player (0,1,0)
        Assert.AreEqual(7, fullReversed.Count);
        Assert.AreEqual(new Vector3(-20f, 7f, 0f), fullReversed[0]);
        Assert.AreEqual(new Vector3(0f, 1f, 0f), fullReversed[fullReversed.Count - 1]);
    }
}
