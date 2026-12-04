using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// EditMode unit tests verifying the player-originated pathfinding &amp; multi-sequence distribution rules:
/// 1. Flanking 2-nearest main entry selection on multi-entry platforms.
/// 2. Loopless multi-entry sequence enumeration across multi-tier platform graphs (including overpasses).
/// 3. Trunk-line hitbox intersection rule (only enemies whose hitbox is crossed by Player -> MainEntry before
///    reaching the entry go directly to the player; all others use the entries graph).
/// 4. Two-level even distribution across both the 2 main entries AND each main entry's distinct entry sequences.
/// 5. Multi-step sequence stitching and reversal.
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

        PlatformEntries.SelectNearestMainEntriesFromPositions(entries, new Vector3(-2f, 1.5f, 0f), 2, result);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(1, result[0]);
        Assert.AreEqual(2, result[1]);

        PlatformEntries.SelectNearestMainEntriesFromPositions(entries, new Vector3(-35f, 1.5f, 0f), 2, result);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(0, result[0]);
        Assert.AreEqual(1, result[1]);
    }

    [Test]
    public void DoesLineToEntryCrossHitboxBeforeEntry_DistinguishesInsideOutsideAndOtherPlatform()
    {
        Vector3 playerCenter = new Vector3(0f, 1.45f, 0f);
        float playerFeetY = 0.45f;
        // Elevated entry pin (like Platform.prefab Entry_0 sitting well above surface)
        Vector3 leftEntryPos = new Vector3(-17f, 4.0f, 0f);

        // 1. Short Slime on same platform BETWEEN player (0) and entry (-17) at x = -9 -> TRUE (direct to player)
        Bounds slimeInside = new Bounds(new Vector3(-9f, 1.3f, 0f), new Vector3(3.4f, 1.7f, 1f));
        Assert.IsTrue(PlayerPathfinder.DoesLineToEntryCrossHitboxBeforeEntry(
            playerCenter, playerFeetY, leftEntryPos, slimeInside, true));

        // 2. Wide Slime on same platform OUTSIDE entry (-17) at x = -18 -> FALSE (must go through entries graph)
        Bounds slimeOutside = new Bounds(new Vector3(-18f, 1.3f, 0f), new Vector3(3.4f, 1.7f, 1f));
        Assert.IsFalse(PlayerPathfinder.DoesLineToEntryCrossHitboxBeforeEntry(
            playerCenter, playerFeetY, leftEntryPos, slimeOutside, true));

        // 3. Enemy on an UPPER platform (y = 7.5) at x = -9 -> FALSE (must go through entries graph)
        Bounds enemyOnUpper = new Bounds(new Vector3(-9f, 8.5f, 0f), new Vector3(2.0f, 3.8f, 1f));
        Assert.IsFalse(PlayerPathfinder.DoesLineToEntryCrossHitboxBeforeEntry(
            playerCenter, playerFeetY, new Vector3(-17f, 2.0f, 0f), enemyOnUpper, false));
    }

    [Test]
    public void EnumerateOutwardEntrySequences_PyramidGraph_FindsMultipleDistinctRoutesAndOverpasses()
    {
        // Build Arena 2-style 3-tier pyramid: Bottom <-> Mid <-> Top
        var bottomGo = CreateTempObject("BottomPlatform", new Vector3(0f, 0f, 0f));
        bottomGo.AddComponent<BoxCollider>().size = new Vector3(70f, 1f, 4f);
        var bottomPe = bottomGo.AddComponent<PlatformEntries>();
        bottomPe.entryCount = 2;
        bottomPe.SyncEntries(true);
        bottomPe.entries[0].position = new Vector3(-17f, 2f, 0f);
        bottomPe.entries[1].position = new Vector3( 17f, 2f, 0f);

        var midGo = CreateTempObject("MidPlatform", new Vector3(0f, 6f, 0f));
        midGo.AddComponent<BoxCollider>().size = new Vector3(28f, 1f, 4f);
        var midPe = midGo.AddComponent<PlatformEntries>();
        midPe.entryCount = 2;
        midPe.SyncEntries(true);

        var topGo = CreateTempObject("TopPlatform", new Vector3(0f, 12f, 0f));
        topGo.AddComponent<BoxCollider>().size = new Vector3(14f, 1f, 4f);
        var topPe = topGo.AddComponent<PlatformEntries>();
        topPe.entryCount = 2;
        topPe.SyncEntries(true);

        bottomPe.AddLinkedSubEntry(0, midPe, midPe.entries[0]);
        bottomPe.AddLinkedSubEntry(1, midPe, midPe.entries[1]);
        midPe.AddLinkedSubEntry(0, topPe, topPe.entries[0]);
        midPe.AddLinkedSubEntry(1, topPe, topPe.entries[1]);
        PlatformEntries.EnsureRegistryPopulated(true);

        var sequences = new List<List<PlatformEntries.EntryWaypointStep>>();
        bottomPe.EnumerateOutwardEntrySequences(1, 24, 8, sequences);

        // Expect both the Mid overpass (Bottom.E1 -> Mid.E1 -> Mid.E0 -> Bottom.E0)
        // AND the Top overpass (Bottom.E1 -> Mid.E1 -> Top.E1 -> Top.E0 -> Mid.E0 -> Bottom.E0)
        int overpassCountToLeftEntry = 0;
        for (int i = 0; i < sequences.Count; i++)
        {
            var seq = sequences[i];
            if (seq.Count > 1 && seq[seq.Count - 1].target == bottomPe.entries[0])
            {
                overpassCountToLeftEntry++;
            }
        }

        Assert.GreaterOrEqual(overpassCountToLeftEntry, 2, "Expected at least 2 distinct overpass sequences (Mid & Top) between Bottom entries.");
    }

    [Test]
    public void AssignEnemiesEvenly_DistributesAcrossMainEntriesAndSubSequences()
    {
        // Suppose 4 enemies are assigned to Main Entry 1 which has 3 sequences (Seq 0 unreachable/hitbox-blocked,
        // Seq 1 = Mid overpass cost ~55, Seq 2 = Top overpass cost ~72). Expect 2 on Seq 1 and 2 on Seq 2!
        float[,] seqCosts =
        {
            { float.MaxValue, 52f, 70f },
            { float.MaxValue, 54f, 72f },
            { float.MaxValue, 56f, 74f },
            { float.MaxValue, 58f, 76f }
        };
        int[] order = { 0, 1, 2, 3 };
        int[] assignedSeq = new int[4];

        PlayerPathfinder.AssignEnemiesEvenlyToMainEntries(3, 4, seqCosts, order, null, false, assignedSeq);

        int countSeq0 = 0, countSeq1 = 0, countSeq2 = 0;
        for (int i = 0; i < 4; i++)
        {
            if (assignedSeq[i] == 0) countSeq0++;
            else if (assignedSeq[i] == 1) countSeq1++;
            else if (assignedSeq[i] == 2) countSeq2++;
        }

        Assert.AreEqual(0, countSeq0, "Blocked sequence must receive 0 enemies.");
        Assert.AreEqual(2, countSeq1, "Reachable Sequence 1 should receive half (2) of the enemies.");
        Assert.AreEqual(2, countSeq2, "Reachable Sequence 2 should receive half (2) of the enemies.");
    }

    [Test]
    public void ReverseAndStitchMultiStepSequence_HandlesFourEntryOverpass()
    {
        var trunk = new List<Vector3> { new Vector3(0f, 1f, 0f), new Vector3(17f, 2f, 0f) };
        var edges = new List<IReadOnlyList<Vector3>>
        {
            new List<Vector3> { new Vector3(17f, 2f, 0f), new Vector3(13f, 8f, 0f) },
            new List<Vector3> { new Vector3(13f, 8f, 0f), new Vector3(-13f, 8f, 0f) },
            new List<Vector3> { new Vector3(-13f, 8f, 0f), new Vector3(-17f, 2f, 0f) }
        };
        var leaf = new List<Vector3> { new Vector3(-17f, 2f, 0f), new Vector3(-28f, 1f, 0f) };

        var fwd = new List<Vector3>();
        var revSteps = new List<List<Vector3>>();
        var revFinal = new List<Vector3>();
        var fullRev = new List<Vector3>();

        PlayerPathfinder.ReverseAndStitchMultiStepSequence(
            trunk, null, edges, null, leaf, null,
            fwd, revSteps, revFinal, fullRev, null);

        // 4 entry steps in reverse: Enemy(-28)->(-17), (-17)->(-13), (-13)->(+13), (+13)->(+17)
        Assert.AreEqual(4, revSteps.Count);
        Assert.AreEqual(new Vector3(-28f, 1f, 0f), revSteps[0][0]);
        Assert.AreEqual(new Vector3(-17f, 2f, 0f), revSteps[0][1]);
        Assert.AreEqual(new Vector3(17f, 2f, 0f), revSteps[3][1]);
        Assert.AreEqual(new Vector3(-28f, 1f, 0f), fullRev[0]);
        Assert.AreEqual(new Vector3(0f, 1f, 0f), fullRev[fullRev.Count - 1]);
    }
}
