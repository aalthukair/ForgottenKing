using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Endless challenge runs in an arena the player has already beaten.
///
/// Clearing an arena the first time is the story beat. After that, walking back through
/// its portal starts an endless run instead: rounds never stop, each one sends more
/// enemies with more health, and the furthest round reached is kept per arena and shown
/// above that arena's portal in the Cave Hub.
///
/// The scaling itself is not new - <see cref="SpawnController"/> already grows the count
/// and the stats every round. Endless just removes the round cap and records how far you
/// got.
/// </summary>
public static class EndlessMode
{
    const string KeyCleared = "FK_ArenaCleared_";
    const string KeyBest    = "FK_EndlessBest_";

    /// <summary>Arenas that can be replayed endlessly, and the name shown for each.</summary>
    public static readonly Dictionary<string, string> Arenas = new Dictionary<string, string>
    {
        ["DeadForest"]  = "THE DEAD FOREST",
        ["SunkenCrypt"] = "THE SUNKEN CRYPT",
        ["Arena 1"]     = "ARENA I",
        ["Arena 2"]     = "ARENA II",
        ["Arena 3"]     = "ARENA III",
    };

    public static bool IsArena(string scene) => !string.IsNullOrEmpty(scene) && Arenas.ContainsKey(scene);

    /// <summary>True once the player has finished this arena's scripted run.</summary>
    public static bool IsCleared(string scene) =>
        !string.IsNullOrEmpty(scene) && PlayerPrefs.GetInt(KeyCleared + scene, 0) == 1;

    public static void MarkCleared(string scene)
    {
        if (string.IsNullOrEmpty(scene)) return;
        PlayerPrefs.SetInt(KeyCleared + scene, 1);
        PlayerPrefs.Save();
    }

    /// <summary>Furthest round reached in this arena's endless runs. 0 if never run.</summary>
    public static int BestRound(string scene) =>
        string.IsNullOrEmpty(scene) ? 0 : Mathf.Max(0, PlayerPrefs.GetInt(KeyBest + scene, 0));

    /// <summary>Records a round if it beats the stored best. Returns true on a new record.</summary>
    public static bool SubmitRound(string scene, int round)
    {
        if (string.IsNullOrEmpty(scene) || round <= BestRound(scene)) return false;
        PlayerPrefs.SetInt(KeyBest + scene, round);
        PlayerPrefs.Save();
        return true;
    }

    /// <summary>True while the current scene is being played as an endless run.</summary>
    public static bool Active { get; internal set; }

    /// <summary>Clears every endless record. Used by "start new game".</summary>
    public static void ResetAll()
    {
        foreach (var scene in Arenas.Keys)
        {
            PlayerPrefs.DeleteKey(KeyCleared + scene);
            PlayerPrefs.DeleteKey(KeyBest + scene);
        }
        PlayerPrefs.Save();
        Active = false;
    }
}

/// <summary>
/// Drives endless runs: switches an arena into endless when the player returns to one
/// they have already cleared, keeps the record up to date, and paints the best-round
/// badges above the Cave Hub portals.
/// </summary>
[DefaultExecutionOrder(-30)]
public class EndlessRunner : MonoBehaviour
{
    public static EndlessRunner Instance { get; private set; }

    [Header("Endless tuning")]
    [Tooltip("Extra enemies added per round during an endless run, on top of the arena's own ramp.")]
    public int extraEnemiesPerRound = 1;
    [Tooltip("Extra health per round during an endless run, as a fraction. Adds to the arena's own scaling.")]
    public float extraHealthPerRound = 0.06f;
    [Tooltip("Enemies in a single endless round never exceed this.")]
    public int endlessEnemyCap = 40;

    SpawnController spawner;
    string sceneName;

    // Cave Hub badges
    Canvas badgeCanvas;
    readonly List<(WorldInteractable target, Text label)> badges = new List<(WorldInteractable, Text)>();
    Camera cam;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("EndlessRunner");
        go.AddComponent<EndlessRunner>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Configure(SceneManager.GetActiveScene().name);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (Instance == this) Instance = null;
    }

    void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => Configure(scene.name);

    void Configure(string scene)
    {
        sceneName = scene;
        ClearBadges();
        spawner = null;

        // Returning to an arena already beaten means an endless run.
        EndlessMode.Active = EndlessMode.IsArena(scene) && EndlessMode.IsCleared(scene);

        spawner = Object.FindAnyObjectByType<SpawnController>();
        if (spawner != null && EndlessMode.IsArena(scene))
        {
            spawner.OnAllRoundsCompleted -= HandleCleared;
            spawner.OnAllRoundsCompleted += HandleCleared;
            spawner.OnGameOver -= HandleGameOver;
            spawner.OnGameOver += HandleGameOver;

            if (EndlessMode.Active) ApplyEndlessRules();
        }

        if (scene == "CaveHub") BuildBadges();
    }

    void ApplyEndlessRules()
    {
        // No cap: the run ends when the player does.
        spawner.maxRounds = 0;
        spawner.autoAdvanceRounds = true;
        spawner.roundCountOverrides = null;          // the curated script does not apply here
        spawner.enemiesAddedPerRound = Mathf.Max(1, spawner.enemiesAddedPerRound + extraEnemiesPerRound);
        spawner.maxEnemiesPerRound = Mathf.Max(spawner.maxEnemiesPerRound, endlessEnemyCap);
        spawner.healthScalePerRound += extraHealthPerRound;

        Debug.Log($"[Endless] {sceneName}: endless run armed. +{spawner.enemiesAddedPerRound} enemies/round, "
                + $"+{spawner.healthScalePerRound:P0} health/round, best so far {EndlessMode.BestRound(sceneName)}.");
    }

    void HandleCleared(int round)
    {
        // Finishing the scripted run is what unlocks the endless version.
        if (!EndlessMode.Active) EndlessMode.MarkCleared(sceneName);
    }

    void HandleGameOver(int round)
    {
        if (EndlessMode.Active) EndlessMode.SubmitRound(sceneName, Mathf.Max(1, round));
    }

    void Update()
    {
        // Record as the player goes, so quitting mid-run still keeps the progress.
        if (EndlessMode.Active && spawner != null && spawner.currentRound > 0)
            EndlessMode.SubmitRound(sceneName, spawner.currentRound);

        TickBadges();
    }

    // ---------- Cave Hub badges ----------

    void ClearBadges()
    {
        badges.Clear();
        if (badgeCanvas != null) Destroy(badgeCanvas.gameObject);
        badgeCanvas = null;
    }

    /// <summary>Which arena each hub portal leads to, matched on its prompt text.</summary>
    static string ArenaForPrompt(string prompt)
    {
        if (string.IsNullOrEmpty(prompt)) return null;
        string p = prompt.ToUpperInvariant();
        if (p.Contains("FOREST")) return "DeadForest";
        if (p.Contains("CRYPT")) return "SunkenCrypt";
        return null;
    }

    void BuildBadges()
    {
        var go = new GameObject("EndlessBadges", typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        badgeCanvas = go.GetComponent<Canvas>();
        badgeCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        badgeCanvas.sortingOrder = 210;                 // under the menus, over the world
        var sc = go.GetComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080);

        foreach (var wi in WorldInteractable.ActiveInteractables)
        {
            string arena = ArenaForPrompt(wi.promptLabel);
            if (arena == null || !EndlessMode.IsCleared(arena)) continue;

            var lblGO = new GameObject("Badge_" + arena, typeof(RectTransform));
            lblGO.transform.SetParent(badgeCanvas.transform, false);
            var rt = lblGO.GetComponent<RectTransform>();
            // Anchored bottom-left so anchoredPosition can take a screen point directly.
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(420f, 46f);

            var txt = lblGO.AddComponent<Text>();
            txt.font = GameFonts.Heading;
            txt.fontSize = 20;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            txt.color = new Color(1f, 0.86f, 0.52f, 1f);

            int best = EndlessMode.BestRound(arena);
            txt.text = best > 0
                ? "ENDLESS  •  BEST: ROUND " + best
                : "ENDLESS UNLOCKED";

            // Same two-shadow treatment the signs use, so it reads over the cave.
            var deep = lblGO.AddComponent<Shadow>();
            deep.effectColor = new Color(0f, 0f, 0f, 0.5f);
            deep.effectDistance = new Vector2(3f, -3f);
            var tight = lblGO.AddComponent<Shadow>();
            tight.effectColor = new Color(0f, 0f, 0f, 0.9f);
            tight.effectDistance = new Vector2(1f, -1f);

            badges.Add((wi, txt));
        }
    }

    void TickBadges()
    {
        if (badgeCanvas == null || badges.Count == 0) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        float scale = badgeCanvas.scaleFactor <= 0f ? 1f : badgeCanvas.scaleFactor;
        foreach (var (target, label) in badges)
        {
            if (target == null || label == null) continue;
            // Sit above the portal's own prompt anchor so the two never stack.
            Vector3 world = target.PromptWorldPosition + Vector3.up * 1.6f;
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool visible = sp.z > 0f;
            if (label.enabled != visible) label.enabled = visible;
            if (!visible) continue;
            label.rectTransform.anchoredPosition = new Vector2(sp.x / scale, sp.y / scale);
        }
    }
}
