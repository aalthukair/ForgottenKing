using UnityEditor;
using UnityEngine;

/// <summary>
/// Convenience Unity Editor menu commands for testing ForgottenKing's save state
/// (first-time "Start Game" vs returning "Continue Game / Start New Game") and settings.
/// </summary>
public static class GameMenuTools
{
    [MenuItem("ForgottenKing/Reset Save Data (Test First-Time Start Menu & Intro Video)")]
    public static void ResetSaveData()
    {
        GameSaveData.ClearAllSaveData();
        Debug.Log("[ForgottenKing] Save data & intro flag cleared. Next Play session will show 'START GAME' and play the first-time intro video.");
    }

    [MenuItem("ForgottenKing/Reset Settings to Defaults")]
    public static void ResetSettings()
    {
        GameSettings.ResetAllDefaults();
        Debug.Log("[ForgottenKing] Volume and Keyboard/Controller bindings reset to defaults.");
    }
}
