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
    const string KeyBestRound = "FK_BestRound";
    const string KeyBestKills = "FK_BestKills";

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

        absorber.LoadState(banked, unlocked);
    }

    /// <summary>Clears all saved run data, returning the Main Menu to first-time "Start Game" and intro video state.</summary>
    public static void ClearAllSaveData()
    {
        PlayerPrefs.DeleteKey(KeyHasPlayed);
        PlayerPrefs.DeleteKey(KeyIntroWatched);
        PlayerPrefs.DeleteKey(KeySavedRound);
        PlayerPrefs.DeleteKey(KeySavedTotalKills);
        PlayerPrefs.DeleteKey(KeySavedHealth);
        PlayerPrefs.DeleteKey(KeySavedElements);
        PlayerPrefs.DeleteKey(KeySavedUnlocked);
        PlayerPrefs.DeleteKey(KeyBestRound);
        PlayerPrefs.DeleteKey(KeyBestKills);
        PlayerPrefs.Save();
    }
}
