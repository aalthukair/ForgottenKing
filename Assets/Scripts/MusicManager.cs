using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One looping music bed per scene, carried across loads.
///
/// Self-creating and marked DontDestroyOnLoad, like the rest of this project's systems,
/// so no scene has to hold a reference. On each scene load it looks the scene up in
/// <see cref="Tracks"/> and crossfades to that bed. If the next scene wants the track
/// that is already playing, nothing restarts - walking between two Dead Forest arenas
/// keeps one continuous piece of music rather than snapping back to bar one.
///
/// The main menu has its own bed inside <see cref="GameMenuUI"/>. Rather than fight it,
/// this ducks itself to silence whenever a menu is up, so the two never overlap and
/// returning from pause fades the scene back in where it left off.
/// </summary>
[DefaultExecutionOrder(-50)]
public class MusicManager : MonoBehaviour
{
    public static MusicManager Instance { get; private set; }

    [Header("Levels")]
    [Range(0f, 1f)] public float musicVolume = 0.55f;
    [Tooltip("Seconds to fade between two different beds.")]
    public float crossfadeTime = 1.4f;
    [Tooltip("Seconds to duck away when a menu opens, and back when it closes.")]
    public float duckTime = 0.45f;
    [Tooltip("Level the bed drops to while a letter, sign or conversation is open. " +
             "Reading should feel quieter, not silent.")]
    [Range(0f, 1f)] public float readingDuck = 0.55f;

    /// <summary>
    /// Scene name to clip under Resources/Audio/Music.
    /// Dead Forest is Chapter 3's "Arena 1" and the Sunken Crypt is built over Arena 2's
    /// layout, so the bare Arena scenes borrow the bed of the chapter they belong to.
    /// </summary>
    static readonly (string scene, string clip)[] Tracks =
    {
        ("KingdomTown",      "Hometown"),
        ("ForbiddenLibrary", "Library"),
        ("CaveHub",          "CaveHub"),
        ("DeadForest",       "Forest"),
        ("SunkenCrypt",      "Sunken"),
        ("Arena 1",          "Forest"),
        ("Arena 2",          "Sunken"),
        ("Arena 3",          "Sunken"),
    };

    AudioSource a, b;          // two sources so one can fade out while the other fades in
    AudioSource active;
    string activeClipName;
    float fade = 1f;           // crossfade progress on `active`
    float duck = 1f;           // 1 = audible, 0 = ducked under a menu

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("MusicManager");
        go.AddComponent<MusicManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        a = MakeSource("MusicA");
        b = MakeSource("MusicB");
        active = a;

        SceneManager.sceneLoaded += HandleSceneLoaded;
        ApplyForScene(SceneManager.GetActiveScene().name, instant: true);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (Instance == this) Instance = null;
    }

    AudioSource MakeSource(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = true;                 // the beds are meant to run continuously
        src.spatialBlend = 0f;           // 2D: music is not in the world
        src.ignoreListenerPause = true;  // keeps playing through hitstop and pause
        src.volume = 0f;
        return src;
    }

    void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyForScene(scene.name, instant: false);
    }

    static string ClipFor(string sceneName)
    {
        foreach (var t in Tracks)
            if (t.scene == sceneName) return t.clip;
        return null;
    }

    void ApplyForScene(string sceneName, bool instant)
    {
        string want = ClipFor(sceneName);

        if (string.IsNullOrEmpty(want))
        {
            // Nothing mapped for this scene: fade the current bed out and leave silence.
            if (!string.IsNullOrEmpty(activeClipName)) StartCrossfade(null, null, instant);
            return;
        }

        // Already playing the right bed - let it run rather than restarting it.
        if (want == activeClipName && active != null && active.isPlaying) return;

        var clip = Resources.Load<AudioClip>("Audio/Music/" + want);
        if (clip == null)
        {
            Debug.LogWarning("[MusicManager] No clip at Resources/Audio/Music/" + want);
            return;
        }
        StartCrossfade(clip, want, instant);
    }

    void StartCrossfade(AudioClip clip, string clipName, bool instant)
    {
        // Whichever source is not currently active becomes the incoming one.
        AudioSource incoming = active == a ? b : a;

        incoming.clip = clip;
        incoming.time = 0f;
        incoming.volume = 0f;
        // Deliberately not started here. While the main menu is up this bed is ducked to
        // silence, and starting it now would mean the player's first taste of the scene's
        // music is thirty seconds in. Update starts it the moment it is actually audible.

        active = incoming;
        activeClipName = clipName;
        fade = instant ? 1f : 0f;

        if (instant)
        {
            var outgoing = active == a ? b : a;
            outgoing.Stop();
            outgoing.volume = 0f;
        }
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        // A real menu has its own bed, so this one gets out of the way entirely. A story
        // modal does not - reading a letter should dip the music, not kill it - so those
        // only duck part way. Checked in that order because IsGameplayBlocked covers both.
        bool readingOnly = StoryDialogueUI.IsModalOpen;
        bool menuUp = GameMenuUI.IsGameplayBlocked && !readingOnly;

        float target = menuUp ? 0f : (readingOnly ? readingDuck : 1f);
        duck = Mathf.MoveTowards(duck, target, dt / Mathf.Max(duckTime, 0.01f));

        if (fade < 1f) fade = Mathf.MoveTowards(fade, 1f, dt / Mathf.Max(crossfadeTime, 0.01f));

        float master = musicVolume * Mathf.Clamp01(GameSettings.MasterVolume) * duck;

        AudioSource outgoing = active == a ? b : a;

        if (active != null)
        {
            active.volume = master * fade;
            if (active.clip != null && !active.isPlaying && master > 0.0005f) active.Play();
        }
        if (outgoing != null && outgoing.isPlaying)
        {
            outgoing.volume = master * (1f - fade);
            if (fade >= 1f) { outgoing.Stop(); outgoing.volume = 0f; }
        }
    }
}
