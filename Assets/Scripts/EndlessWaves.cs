using UnityEngine;

/// <summary>
/// The rules an endless run follows, shared by every arena so they all escalate the
/// same way.
///
/// An arena's scripted chapter is five curated levels ending in its boss. An endless
/// run keeps that rhythm going forever: levels keep coming, and every fifth one is a
/// boss again, each boss tougher than the last. Enemy count and stats climb with the
/// level so round 30 is not round 3 with more patience.
/// </summary>
public static class EndlessWaves
{
    /// <summary>A boss every this many levels - the same cadence as a scripted chapter.</summary>
    public const int BossEvery = 5;

    public static bool IsBossLevel(int level) => level > 0 && level % BossEvery == 0;

    /// <summary>1 for the first boss, 2 for the second, and so on.</summary>
    public static int BossCycle(int level) => Mathf.Max(1, level / BossEvery);

    /// <summary>Health multiplier for ordinary enemies at this level.</summary>
    public static float HealthScale(int level) => 1f + 0.16f * Mathf.Max(0, level - 1);

    /// <summary>Damage multiplier for ordinary enemies at this level.</summary>
    public static float DamageScale(int level) => 1f + 0.08f * Mathf.Max(0, level - 1);

    /// <summary>
    /// How many ordinary enemies a level fields. Grows steadily then flattens, so the
    /// late game gets harder through stats rather than an unreadable crowd.
    /// </summary>
    public static int MobCount(int level, int cap = 11)
        => Mathf.Clamp(3 + Mathf.FloorToInt(level * 0.6f), 3, cap);

    /// <summary>Boss health multiplier, on top of the arena's own boss baseline.</summary>
    public static float BossHealthScale(int level) => 1f + 0.45f * (BossCycle(level) - 1);

    /// <summary>Boss size nudges up a little each cycle, so later bosses read as bigger.</summary>
    public static float BossScale(int level) => 1f + 0.06f * (BossCycle(level) - 1);

    /// <summary>Safe level name for any level, cycling the arena's own list.</summary>
    public static string NameFor(string[] names, int level)
    {
        if (names == null || names.Length == 0) return "LEVEL " + level;
        return names[(Mathf.Max(1, level) - 1) % names.Length];
    }

    /// <summary>Header line for an arena, endless-aware.</summary>
    public static string Header(string arenaTitle, int level, int chapterLevels, bool endless)
        => endless
            ? $"{arenaTitle}  —  ENDLESS  •  LEVEL {level}"
            : $"{arenaTitle}  —  LEVEL {level} / {chapterLevels}";

    /// <summary>Subtitle for the transition card into a level.</summary>
    public static string Subtitle(string arenaName, int level, bool endless, string bossLine)
        => IsBossLevel(level)
            ? bossLine
            : (endless ? arenaName + " • ENDLESS" : arenaName);
}
