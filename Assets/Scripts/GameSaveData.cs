using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Persistent save data for ForgottenKing stored in <see cref="PlayerPrefs"/>.
/// Tracks whether the player has played before (so the Main Menu shows "Start Game"
/// on the first launch and "Continue Game" / "Start New Game" on subsequent launches),
/// along with run progress (round reached, kills, player health, and banked elements).
/// </summary>
public static class GameSaveData
{
    const string KeyHasPlayed = "FK_HasPlayedBefore";
    const string KeyIntroWatched = "FK_IntroWatched";
    const string KeySavedRound = "FK_SavedRound";
    const string KeySavedTotalKills = "FK_SavedTotalKills";
    const string KeySavedHealth = "FK_SavedHealth";
    const string KeySavedElements = "FK_SavedElements";
    const string KeySavedUnlocked = "FK_SavedUnlocked";
    const string KeySavedAbilityCharges = "FK_SavedAbilityCharges";
    const string KeySavedSelectedAbility = "FK_SavedSelectedAbility";
    const string KeyBestRound = "FK_BestRound";
    const string KeyBestKills = "FK_BestKills";
    const string KeySavedScene = "FK_SavedScene";
    const string KeyStoryHasKey1 = "FK_Story_HasKey1";
    const string KeyStoryHasClue1 = "FK_Story_HasClue1";
    const string KeyStoryPlacedKey1 = "FK_Story_PlacedKey1";
    const string KeyStoryReadLetter1 = "FK_Story_ReadLetter1";
    const string KeyStoryReadLetter2 = "FK_Story_ReadLetter2";
    const string KeyStoryReadTornPage = "FK_Story_ReadTornPage";
    const string KeyStoryReturningFromForest = "FK_Story_ReturningFromForest";
    const string KeyStoryHasKey2 = "FK_Story_HasKey2";
    const string KeyStoryHasClue2 = "FK_Story_HasClue2";
    const string KeyStoryPlacedKey2 = "FK_Story_PlacedKey2";
    const string KeyStoryReadLetter3 = "FK_Story_ReadLetter3";
    const string KeyStoryReadCryptPortrait = "FK_Story_ReadCryptPortrait";
    const string KeyStoryReadCryptMark = "FK_Story_ReadCryptMark";
    const string KeyStoryReturningFromCrypt = "FK_Story_ReturningFromCrypt";
    const string KeyStoryMetMother = "FK_Story_MetMother";
    const string KeyStoryMetBoy = "FK_Story_MetBoy";
    const string KeyStorySawDrawing = "FK_Story_SawDrawing";
    const string KeyStoryTalkedGuard = "FK_Story_TalkedGuard";
    const string KeyStoryUnlockedLibrary = "FK_Story_UnlockedLibrary";
    const string KeyStoryLibPage1 = "FK_Story_LibPage1";
    const string KeyStoryLibPage2 = "FK_Story_LibPage2";
    const string KeyStoryLibPage3 = "FK_Story_LibPage3";
    const string KeyStoryLibPage4 = "FK_Story_LibPage4";
    const string KeyStoryEnteredShatter = "FK_Story_EnteredShatter";
    const string KeyStoryReturningFromLibrary = "FK_Story_ReturningFromLibrary";

    /// <summary>True once the player has started a run at least once.</summary>
    public static bool HasSave => PlayerPrefs.GetInt(KeyHasPlayed, 0) == 1;

    /// <summary>True once the first-time intro video has been shown.</summary>
    public static bool HasWatchedIntro => PlayerPrefs.GetInt(KeyIntroWatched, 0) == 1;

    /// <summary>Records that the first-time intro video has been watched or skipped.</summary>
    public static void MarkIntroWatched()
    {
        PlayerPrefs.SetInt(KeyIntroWatched, 1);
        PlayerPrefs.Save();
    }

    /// <summary>Last saved 1-based arena round.</summary>
    public static int SavedRound => Mathf.Max(1, PlayerPrefs.GetInt(KeySavedRound, 1));

    /// <summary>Last saved cumulative kills in the active run.</summary>
    public static int SavedTotalKills => Mathf.Max(0, PlayerPrefs.GetInt(KeySavedTotalKills, 0));

    /// <summary>Last saved player health (-1 means restore full health).</summary>
    public static float SavedHealth => PlayerPrefs.GetFloat(KeySavedHealth, -1f);

    /// <summary>Highest round reached across all runs.</summary>
    public static int BestRound => Mathf.Max(0, PlayerPrefs.GetInt(KeyBestRound, 0));

    /// <summary>Highest kill count achieved in a single run.</summary>
    public static int BestKills => Mathf.Max(0, PlayerPrefs.GetInt(KeyBestKills, 0));

    // ---- Story Progression (Cave Hub & Dead Forest) ----
    public static string SavedSceneName
    {
        get => PlayerPrefs.GetString(KeySavedScene, string.Empty);
        set { PlayerPrefs.SetString(KeySavedScene, value ?? string.Empty); PlayerPrefs.Save(); }
    }
    public static bool StoryHasKey1
    {
        get => PlayerPrefs.GetInt(KeyStoryHasKey1, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryHasKey1, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryHasClue1
    {
        get => PlayerPrefs.GetInt(KeyStoryHasClue1, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryHasClue1, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryPlacedKey1
    {
        get => PlayerPrefs.GetInt(KeyStoryPlacedKey1, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryPlacedKey1, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadCaveLetter1
    {
        get => PlayerPrefs.GetInt(KeyStoryReadLetter1, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadLetter1, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadCaveLetter2
    {
        get => PlayerPrefs.GetInt(KeyStoryReadLetter2, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadLetter2, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadTornPage
    {
        get => PlayerPrefs.GetInt(KeyStoryReadTornPage, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadTornPage, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReturningFromForest
    {
        get => PlayerPrefs.GetInt(KeyStoryReturningFromForest, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReturningFromForest, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryHasKey2
    {
        get => PlayerPrefs.GetInt(KeyStoryHasKey2, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryHasKey2, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryHasClue2
    {
        get => PlayerPrefs.GetInt(KeyStoryHasClue2, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryHasClue2, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryPlacedKey2
    {
        get => PlayerPrefs.GetInt(KeyStoryPlacedKey2, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryPlacedKey2, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadCaveLetter3
    {
        get => PlayerPrefs.GetInt(KeyStoryReadLetter3, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadLetter3, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadCryptPortrait
    {
        get => PlayerPrefs.GetInt(KeyStoryReadCryptPortrait, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadCryptPortrait, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadCryptMark
    {
        get => PlayerPrefs.GetInt(KeyStoryReadCryptMark, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReadCryptMark, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReturningFromCrypt
    {
        get => PlayerPrefs.GetInt(KeyStoryReturningFromCrypt, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReturningFromCrypt, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryMetMother
    {
        get => PlayerPrefs.GetInt(KeyStoryMetMother, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryMetMother, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryMetBoy
    {
        get => PlayerPrefs.GetInt(KeyStoryMetBoy, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryMetBoy, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StorySawFamilyDrawing
    {
        get => PlayerPrefs.GetInt(KeyStorySawDrawing, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStorySawDrawing, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryTalkedToGuard
    {
        get => PlayerPrefs.GetInt(KeyStoryTalkedGuard, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryTalkedGuard, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryUnlockedLibrary
    {
        get => PlayerPrefs.GetInt(KeyStoryUnlockedLibrary, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryUnlockedLibrary, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadLibPage1
    {
        get => PlayerPrefs.GetInt(KeyStoryLibPage1, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryLibPage1, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadLibPage2
    {
        get => PlayerPrefs.GetInt(KeyStoryLibPage2, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryLibPage2, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadLibPage3
    {
        get => PlayerPrefs.GetInt(KeyStoryLibPage3, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryLibPage3, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReadLibPage4
    {
        get => PlayerPrefs.GetInt(KeyStoryLibPage4, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryLibPage4, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryHasScholarMap => StoryReadLibPage4;
    public static int StoryLibPagesCount =>
        (StoryReadLibPage1 ? 1 : 0) + (StoryReadLibPage2 ? 1 : 0) + (StoryReadLibPage3 ? 1 : 0) + (StoryReadLibPage4 ? 1 : 0);
    public static bool StoryEnteredShatter
    {
        get => PlayerPrefs.GetInt(KeyStoryEnteredShatter, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryEnteredShatter, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool StoryReturningFromLibrary
    {
        get => PlayerPrefs.GetInt(KeyStoryReturningFromLibrary, 0) == 1;
        set { PlayerPrefs.SetInt(KeyStoryReturningFromLibrary, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static int StoryKeyCount => (StoryHasKey1 ? 1 : 0) + (StoryHasKey2 ? 1 : 0);
    public static int StoryPlacedKeyCount => (StoryPlacedKey1 ? 1 : 0) + (StoryPlacedKey2 ? 1 : 0);

    /// <summary>
    /// Marks that the player has started a fresh run from Round 1.
    /// Immediately persists <see cref="HasSave"/> so the next time the menu is shown
    /// it offers "Continue Game" and "Start New Game".
    /// </summary>
    public static void MarkStartedNewRun(float fullHealth = 100f)
    {
        PlayerPrefs.SetInt(KeyHasPlayed, 1);
        PlayerPrefs.SetInt(KeySavedRound, 1);
        PlayerPrefs.SetInt(KeySavedTotalKills, 0);
        PlayerPrefs.SetFloat(KeySavedHealth, fullHealth);
        PlayerPrefs.SetString(KeySavedElements, string.Empty);
        PlayerPrefs.SetString(KeySavedUnlocked, string.Empty);
        PlayerPrefs.SetString(KeySavedAbilityCharges, string.Empty);
        PlayerPrefs.SetInt(KeySavedSelectedAbility, 0);
        PlayerPrefs.SetInt(KeyStoryHasKey1, 0);
        PlayerPrefs.SetInt(KeyStoryHasClue1, 0);
        PlayerPrefs.SetInt(KeyStoryPlacedKey1, 0);
        PlayerPrefs.SetInt(KeyStoryReadLetter1, 0);
        PlayerPrefs.SetInt(KeyStoryReadLetter2, 0);
        PlayerPrefs.SetInt(KeyStoryReadTornPage, 0);
        PlayerPrefs.SetInt(KeyStoryReturningFromForest, 0);
        PlayerPrefs.SetInt(KeyStoryHasKey2, 0);
        PlayerPrefs.SetInt(KeyStoryHasClue2, 0);
        PlayerPrefs.SetInt(KeyStoryPlacedKey2, 0);
        PlayerPrefs.SetInt(KeyStoryReadLetter3, 0);
        PlayerPrefs.SetInt(KeyStoryReadCryptPortrait, 0);
        PlayerPrefs.SetInt(KeyStoryReadCryptMark, 0);
        PlayerPrefs.SetInt(KeyStoryReturningFromCrypt, 0);
        PlayerPrefs.SetInt(KeyStoryMetMother, 0);
        PlayerPrefs.SetInt(KeyStoryMetBoy, 0);
        PlayerPrefs.SetInt(KeyStorySawDrawing, 0);
        PlayerPrefs.SetInt(KeyStoryTalkedGuard, 0);
        PlayerPrefs.SetInt(KeyStoryUnlockedLibrary, 0);
        PlayerPrefs.SetInt(KeyStoryLibPage1, 0);
        PlayerPrefs.SetInt(KeyStoryLibPage2, 0);
        PlayerPrefs.SetInt(KeyStoryLibPage3, 0);
        PlayerPrefs.SetInt(KeyStoryLibPage4, 0);
        PlayerPrefs.SetInt(KeyStoryEnteredShatter, 0);
        PlayerPrefs.SetInt(KeyStoryReturningFromLibrary, 0);
        if (BestRound < 1) PlayerPrefs.SetInt(KeyBestRound, 1);
        PlayerPrefs.Save();
    }

    /// <summary>Saves the current arena run state and updates all-time bests.</summary>
    public static void SaveProgress(int round, int totalKills, float health, ElementAbsorber absorber)
    {
        int clampedRound = Mathf.Max(1, round);
        int clampedKills = Mathf.Max(0, totalKills);

        PlayerPrefs.SetInt(KeyHasPlayed, 1);
        PlayerPrefs.SetInt(KeySavedRound, clampedRound);
        PlayerPrefs.SetInt(KeySavedTotalKills, clampedKills);
        // If saving after death (health <= 0), store -1 so Continue resumes at full HP.
        PlayerPrefs.SetFloat(KeySavedHealth, health > 0f ? health : -1f);

        if (clampedRound > BestRound) PlayerPrefs.SetInt(KeyBestRound, clampedRound);
        if (clampedKills > BestKills) PlayerPrefs.SetInt(KeyBestKills, clampedKills);

        if (absorber != null)
        {
            var sbBanked = new StringBuilder();
            foreach (var kv in absorber.Banked)
            {
                if (kv.Key == Element.None || kv.Value <= 0) continue;
                if (sbBanked.Length > 0) sbBanked.Append(';');
                sbBanked.Append((int)kv.Key).Append(':').Append(kv.Value);
            }
            PlayerPrefs.SetString(KeySavedElements, sbBanked.ToString());

            var sbUnlocked = new StringBuilder();
            foreach (var el in absorber.Unlocked)
            {
                if (el == Element.None) continue;
                if (sbUnlocked.Length > 0) sbUnlocked.Append(';');
                sbUnlocked.Append((int)el);
            }
            PlayerPrefs.SetString(KeySavedUnlocked, sbUnlocked.ToString());

            var sbCharges = new StringBuilder();
            foreach (var kv in absorber.AbilityCharges)
            {
                if (kv.Key == EnemyAbilityType.None || kv.Value <= 0) continue;
                if (sbCharges.Length > 0) sbCharges.Append(';');
                sbCharges.Append((int)kv.Key).Append(':').Append(kv.Value);
            }
            PlayerPrefs.SetString(KeySavedAbilityCharges, sbCharges.ToString());
            PlayerPrefs.SetInt(KeySavedSelectedAbility, (int)absorber.SelectedAbility);
        }

        PlayerPrefs.Save();
    }

    /// <summary>Restores saved banked and unlocked elements onto the player's absorber.</summary>
    public static void RestoreElements(ElementAbsorber absorber)
    {
        if (absorber == null) return;

        var banked = new List<KeyValuePair<Element, int>>();
        string rawBanked = PlayerPrefs.GetString(KeySavedElements, string.Empty);
        if (!string.IsNullOrEmpty(rawBanked))
        {
            string[] pairs = rawBanked.Split(';');
            for (int i = 0; i < pairs.Length; i++)
            {
                string[] parts = pairs[i].Split(':');
                if (parts.Length != 2) continue;
                if (int.TryParse(parts[0], out int elemInt) && int.TryParse(parts[1], out int amount))
                {
                    if (Enum.IsDefined(typeof(Element), elemInt) && amount > 0)
                        banked.Add(new KeyValuePair<Element, int>((Element)elemInt, amount));
                }
            }
        }

        var unlocked = new List<Element>();
        string rawUnlocked = PlayerPrefs.GetString(KeySavedUnlocked, string.Empty);
        if (!string.IsNullOrEmpty(rawUnlocked))
        {
            string[] items = rawUnlocked.Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                if (int.TryParse(items[i], out int elemInt) && Enum.IsDefined(typeof(Element), elemInt))
                    unlocked.Add((Element)elemInt);
            }
        }

        var abilityCharges = new List<KeyValuePair<EnemyAbilityType, int>>();
        string rawCharges = PlayerPrefs.GetString(KeySavedAbilityCharges, string.Empty);
        if (!string.IsNullOrEmpty(rawCharges))
        {
            string[] pairs = rawCharges.Split(';');
            for (int i = 0; i < pairs.Length; i++)
            {
                string[] parts = pairs[i].Split(':');
                if (parts.Length != 2) continue;
                if (int.TryParse(parts[0], out int abInt) && int.TryParse(parts[1], out int count))
                {
                    if (Enum.IsDefined(typeof(EnemyAbilityType), abInt) && count > 0)
                        abilityCharges.Add(new KeyValuePair<EnemyAbilityType, int>((EnemyAbilityType)abInt, count));
                }
            }
        }

        int rawSel = PlayerPrefs.GetInt(KeySavedSelectedAbility, 0);
        EnemyAbilityType savedSelected = Enum.IsDefined(typeof(EnemyAbilityType), rawSel)
            ? (EnemyAbilityType)rawSel
            : EnemyAbilityType.None;

        absorber.LoadState(banked, unlocked, abilityCharges, savedSelected);
    }

    /// <summary>Clears all saved run data, returning the Main Menu to first-time "Start Game" and intro video state.</summary>
    public static void ClearAllSaveData()
    {
        // Endless records are arena progress, so a fresh game clears them too.
        EndlessMode.ResetAll();

        PlayerPrefs.DeleteKey(KeyHasPlayed);
        PlayerPrefs.DeleteKey(KeyIntroWatched);
        PlayerPrefs.DeleteKey(KeySavedRound);
        PlayerPrefs.DeleteKey(KeySavedTotalKills);
        PlayerPrefs.DeleteKey(KeySavedHealth);
        PlayerPrefs.DeleteKey(KeySavedElements);
        PlayerPrefs.DeleteKey(KeySavedUnlocked);
        PlayerPrefs.DeleteKey(KeySavedAbilityCharges);
        PlayerPrefs.DeleteKey(KeySavedSelectedAbility);
        PlayerPrefs.DeleteKey(KeySavedScene);
        PlayerPrefs.DeleteKey(KeyStoryHasKey1);
        PlayerPrefs.DeleteKey(KeyStoryHasClue1);
        PlayerPrefs.DeleteKey(KeyStoryPlacedKey1);
        PlayerPrefs.DeleteKey(KeyStoryReadLetter1);
        PlayerPrefs.DeleteKey(KeyStoryReadLetter2);
        PlayerPrefs.DeleteKey(KeyStoryReadTornPage);
        PlayerPrefs.DeleteKey(KeyStoryReturningFromForest);
        PlayerPrefs.DeleteKey(KeyStoryHasKey2);
        PlayerPrefs.DeleteKey(KeyStoryHasClue2);
        PlayerPrefs.DeleteKey(KeyStoryPlacedKey2);
        PlayerPrefs.DeleteKey(KeyStoryReadLetter3);
        PlayerPrefs.DeleteKey(KeyStoryReadCryptPortrait);
        PlayerPrefs.DeleteKey(KeyStoryReadCryptMark);
        PlayerPrefs.DeleteKey(KeyStoryReturningFromCrypt);
        PlayerPrefs.DeleteKey(KeyStoryMetMother);
        PlayerPrefs.DeleteKey(KeyStoryMetBoy);
        PlayerPrefs.DeleteKey(KeyStorySawDrawing);
        PlayerPrefs.DeleteKey(KeyStoryTalkedGuard);
        PlayerPrefs.DeleteKey(KeyStoryUnlockedLibrary);
        PlayerPrefs.DeleteKey(KeyStoryLibPage1);
        PlayerPrefs.DeleteKey(KeyStoryLibPage2);
        PlayerPrefs.DeleteKey(KeyStoryLibPage3);
        PlayerPrefs.DeleteKey(KeyStoryLibPage4);
        PlayerPrefs.DeleteKey(KeyStoryEnteredShatter);
        PlayerPrefs.DeleteKey(KeyStoryReturningFromLibrary);
        PlayerPrefs.DeleteKey(KeyBestRound);
        PlayerPrefs.DeleteKey(KeyBestKills);
        PlayerPrefs.Save();
    }
}
