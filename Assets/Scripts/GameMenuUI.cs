using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Full runtime UI suite for ForgottenKing's Arena scene:
/// - Main Menu: displays "Start Game" on the very first visit, and "Continue Game" +
///   "Start New Game" on every subsequent visit (persisted via <see cref="GameSaveData"/>).
/// - Settings: Master/SFX/UI volume sliders plus interactive Keyboard &amp; Mouse and
///   Controller button viewing, device prompt switching, and live rebinding.
/// - Pause Menu: Resume, Retry, Settings, Main Menu (triggered by Pause action or corner button).
/// - Death / Victory Screen: dramatic defeat/victory presentation with a prominent Retry
///   button, Settings access, and Main Menu return.
///
/// Self-bootstraps with zero scene wiring required, matching <see cref="RoundUI"/>,
/// <see cref="HurtScreenFX"/>, and <see cref="ElementWheel"/>.
/// </summary>
[DefaultExecutionOrder(50)]
public class GameMenuUI : MonoBehaviour
{
    public enum MenuView
    {
        None,
        MainMenu,
        IntroVideo,
        Pause,
        Settings,
        GameOver,
        Victory
    }

    public enum LaunchMode
    {
        MainMenu,
        Retry,
        NewGame,
        ContinueGame,
        SceneTransition
    }

    public static GameMenuUI Instance { get; private set; }

    static LaunchMode pendingLaunchMode = LaunchMode.MainMenu;
    static bool sceneHookRegistered;
    static float gameplayUnblockTime;

    /// <summary>
    /// True while a menu is open, a control is being rebound, or within the short grace window
    /// immediately after closing a menu (prevents a menu click/confirm from triggering an attack or jump).
    /// </summary>
    public static bool IsGameplayBlocked =>
        (Instance != null && (Instance.CurrentView != MenuView.None || Instance.rebindActive))
        || StoryDialogueUI.IsModalOpen
        || Time.unscaledTime < gameplayUnblockTime;

    /// <summary>
    /// Transitions cleanly to another gameplay scene (e.g. CaveHub &lt;-&gt; DeadForest),
    /// preserving HP, stolen enemy abilities, and story progress while skipping the Main Menu.
    /// </summary>
    public static void TransitionToScene(string sceneName, bool preservePlayerState = true)
    {
        if (string.IsNullOrEmpty(sceneName)) return;

        if (preservePlayerState)
        {
            var combat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
            var absorber = UnityEngine.Object.FindAnyObjectByType<ElementAbsorber>();
            var spawner = SpawnController.Instance ?? UnityEngine.Object.FindAnyObjectByType<SpawnController>();
            float hp = combat != null ? combat.health : -1f;
            int round = spawner != null ? Mathf.Max(1, spawner.CurrentRound) : GameSaveData.SavedRound;
            int kills = spawner != null ? spawner.TotalKills : GameSaveData.SavedTotalKills;
            GameSaveData.SaveProgress(round, kills, hp, absorber);
        }

        GameSaveData.SavedSceneName = sceneName;
        pendingLaunchMode = LaunchMode.SceneTransition;
        if (TimeController.Instance != null)
            TimeController.Instance.ResetForSceneTransition();
        else
            Time.timeScale = 1f;

        SceneManager.LoadScene(sceneName);
    }

    /// <summary>True while SpawnController should wait for GameMenuUI to start/continue the run.</summary>
    public static bool ShouldHoldInitialSpawn =>
        Instance == null
            ? pendingLaunchMode == LaunchMode.MainMenu
            : (Instance.CurrentView == MenuView.MainMenu || Instance.CurrentView == MenuView.IntroVideo || Instance.deferredLaunchPending);

    /// <summary>Returns true if the mouse pointer is hovering over an interactive UI element.</summary>
    public static bool IsPointerOverUI()
    {
        var es = EventSystem.current;
        if (es == null) return false;
        return es.IsPointerOverGameObject();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        Instance = null;
        pendingLaunchMode = LaunchMode.MainMenu;
        sceneHookRegistered = false;
        gameplayUnblockTime = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoBootstrap()
    {
        GameSettings.EnsureInitialized();
        if (!sceneHookRegistered)
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
            sceneHookRegistered = true;
        }
        EnsureInCurrentScene();
    }

    static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureInCurrentScene();
    }

    static void EnsureInCurrentScene()
    {
        if (Instance != null) return;
        var existing = UnityEngine.Object.FindAnyObjectByType<GameMenuUI>();
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        // Attach automatically in story scenes, Arenas, or any scene with a Player/SpawnController.
        var activeScene = SceneManager.GetActiveScene();
        bool isArena = activeScene.IsValid() &&
                       (string.Equals(activeScene.name, "Arena", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeScene.name, "KingdomTown", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeScene.name, "ForbiddenLibrary", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeScene.name, "CaveHub", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeScene.name, "DeadForest", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeScene.name, "SunkenCrypt", StringComparison.OrdinalIgnoreCase));
        bool hasSpawner = UnityEngine.Object.FindAnyObjectByType<SpawnController>() != null;
        bool hasPlayer = UnityEngine.Object.FindAnyObjectByType<PlayerController>() != null;
        if (!isArena && !hasSpawner && !hasPlayer) return;

        var go = new GameObject("GameMenuUI");
        go.AddComponent<GameMenuUI>();
    }

    // ==================== PALETTE ====================

    static readonly Color ColObsidianDeep   = new Color(0.035f, 0.038f, 0.062f, 0.94f);
    static readonly Color ColObsidianPanel  = new Color(0.055f, 0.060f, 0.095f, 0.94f);
    static readonly Color ColButtonIdle     = new Color(0.095f, 0.102f, 0.155f, 0.90f);
    static readonly Color ColButtonHover    = new Color(0.175f, 0.155f, 0.130f, 0.96f);
    static readonly Color ColButtonPrimary  = new Color(0.180f, 0.145f, 0.085f, 0.95f);
    static readonly Color ColButtonPrimaryH = new Color(0.290f, 0.225f, 0.115f, 0.98f);
    static readonly Color ColButtonDanger   = new Color(0.240f, 0.065f, 0.075f, 0.96f);
    static readonly Color ColButtonDangerH  = new Color(0.390f, 0.100f, 0.115f, 0.98f);
    static readonly Color ColBorderMuted    = new Color(0.45f, 0.42f, 0.36f, 0.48f);
    static readonly Color ColBorderGold     = new Color(0.84f, 0.69f, 0.35f, 0.95f);
    static readonly Color ColBorderCyan     = new Color(0.42f, 0.84f, 1.00f, 0.98f);
    static readonly Color ColBorderCrimson  = new Color(0.88f, 0.22f, 0.24f, 0.95f);
    static readonly Color ColTextPrimary    = new Color(0.96f, 0.92f, 0.82f, 1.00f);
    static readonly Color ColTextGold       = new Color(0.90f, 0.76f, 0.42f, 1.00f);
    static readonly Color ColTextMuted      = new Color(0.68f, 0.70f, 0.78f, 0.92f);
    static readonly Color ColTextCyan       = new Color(0.55f, 0.88f, 1.00f, 1.00f);
    static readonly Color ColTextCrimson    = new Color(0.94f, 0.24f, 0.24f, 1.00f);
    static readonly Color ColTextEmerald    = new Color(0.52f, 0.92f, 0.66f, 1.00f);
    static readonly Color ColVignetteDark   = new Color(0.02f, 0.02f, 0.04f, 0.76f);
    static readonly Color ColVignetteDeath  = new Color(0.14f, 0.015f, 0.02f, 0.82f);

    // ==================== REFERENCES ====================

    SpawnController spawner;
    PlayerCombat playerCombat;
    ElementAbsorber playerAbsorber;
    TimeWarp playerWarp;
    RoundUI roundUI;
    Canvas hudCanvas;

    Canvas menuCanvas;
    Image backdropImage;
    CanvasGroup backdropGroup;
    Volume blurVolume;
    DepthOfField blurDof;

    [Header("Intro Cutscene")]
    [Tooltip("Optional override clip played when starting a new game. Auto-loads Resources/Video/IntroCutscene if left empty.")]
    public VideoClip introVideoClip;

    [Header("Menu Background Portal")]
    [Tooltip("Optional override looping portal video behind the Main Menu. Auto-loads Resources/Video/MenuPortalLoop if left empty.")]
    public VideoClip menuPortalClip;
    [Tooltip("Gaussian blur radius applied to the looping portal background.")]
    [Range(0f, 0.04f)] public float portalBlurRadius = 0.015f;
    [Tooltip("Seconds to crossfade between dual pre-prepared video players so the loop never lags or snaps.")]
    [Range(0.15f, 1.50f)] public float portalCrossfadeDuration = 0.85f;
    [Tooltip("Base volume multiplier for the looping portal background ambient audio.")]
    [Range(0f, 1f)] public float portalAudioVolume = 0.70f;

    [Header("Menu Music")]
    [Tooltip("Optional override looping UI music. Auto-loads Resources/Audio/MenuMusic if left empty.")]
    public AudioClip menuMusicClip;
    [Tooltip("Base volume multiplier for the looping UI music (also scaled by Master Volume and Menu & UI Audio).")]
    [Range(0f, 1f)] public float menuMusicVolume = 0.75f;

    // Panels
    CanvasGroup portalBgGroup;
    CanvasGroup mainMenuGroup;
    CanvasGroup introVideoGroup;
    CanvasGroup pauseGroup;
    CanvasGroup settingsGroup;
    CanvasGroup endScreenGroup;
    CanvasGroup hudMenuHintGroup;

    // Seamless Dual-Player Blurred Portal Background
    RawImage portalRawImage;
    AspectRatioFitter portalAspectFitter;
    Material portalBlurMaterial;
    readonly VideoPlayer[] portalPlayers = new VideoPlayer[2];
    readonly AudioSource[] portalAudioSources = new AudioSource[2];
    readonly RenderTexture[] portalRTs = new RenderTexture[2];
    readonly bool[] portalReady = new bool[2];
    readonly float[] portalRewindTimer = new float[2];
    int portalPendingRewindSlot = -1;
    float portalRewindDelay;
    float portalCurrentBlend;
    float portalAudioFade;
    bool portalAvailable;
    float portalPrepareDeadline;      // give up on the video after this much unscaled time
    bool portalFallbackShown;
    bool portalRunning;
    int portalActiveIdx;
    bool portalWaitingNextFrame;
    bool portalCrossfading;
    float portalCrossfadeT;
    double portalClipDuration = 10.0;

    static readonly int P_SecondTex = Shader.PropertyToID("_SecondTex");
    static readonly int P_Blend = Shader.PropertyToID("_Blend");
    static readonly int P_BlurRadius = Shader.PropertyToID("_BlurRadius");
    static readonly int P_Tint = Shader.PropertyToID("_Tint");
    static readonly int P_Vignette = Shader.PropertyToID("_Vignette");

    bool ShouldShowPortalBackground =>
        portalAvailable &&
        (CurrentView == MenuView.MainMenu ||
         (CurrentView == MenuView.Settings && settingsReturnView == MenuView.MainMenu));

    // Intro Video elements
    RawImage introRawImage;
    AspectRatioFitter introAspectFitter;
    CanvasGroup introSkipGroup;
    Text introSkipLabel;
    VideoPlayer introVideoPlayer;
    AudioSource introAudioSource;
    bool introVideoPrepared;
    bool introFinishing;
    bool introContinueSaved;
    float introElapsed;

    // Main Menu dynamic elements
    Text mainSaveBadgeText;
    Button mainStartFirstTimeBtn;
    Button mainContinueBtn;
    Text mainContinueSubText;
    Button mainNewGameBtn;
    Button mainSettingsBtn;
    Button mainQuitBtn;
    Text mainFooterHintText;

    // Pause Menu dynamic elements
    Text pauseStatsText;
    Button pauseResumeBtn;

    // End Screen (Death / Victory) dynamic elements
    Text endTitleText;
    Image endDividerImage;
    Text endStatsText;
    Text endBestText;
    Button endRetryBtn;
    Text endRetryBtnLabel;
    Button endSettingsBtn;
    Button endMainMenuBtn;

    // HUD Corner Menu hint button
    Text hudMenuHintText;

    // Settings elements
    Slider masterSlider;
    Text masterPercentText;
    Slider sfxSlider;
    Text sfxPercentText;
    Slider uiSlider;
    Text uiPercentText;
    Slider difficultySlider;
    Text difficultyLabelText;

    Button tabKeyboardBtn;
    Image tabKeyboardUnderline;
    Text tabKeyboardLabel;
    Button tabControllerBtn;
    Image tabControllerUnderline;
    Text tabControllerLabel;
    Button deviceModeCycleBtn;
    Text deviceModeCycleText;
    Text controllerStatusText;
    Text rebindStatusText;
    Button settingsResetBtn;
    Button settingsBackBtn;

    readonly Dictionary<GameAction, BindingRowUI> bindingRows = new Dictionary<GameAction, BindingRowUI>();
    bool showingControllerTab;

    // Rebinding state
    bool rebindActive;
    GameAction rebindAction;
    bool rebindForController;
    int rebindSkipFrames;

    // State machine
    public MenuView CurrentView { get; private set; } = MenuView.None;
    MenuView settingsReturnView = MenuView.MainMenu;
    bool deferredLaunchPending;
    LaunchMode activeLaunchMode = LaunchMode.MainMenu;
    float deathRevealTimer = -1f;
    bool endScreenTriggered;
    bool spawnerSubscribed;
    bool absorberSubscribed;
    float lastSliderTickTime;
    bool suppressSliderCallbacks;

    // Visual & Audio resources
    Font titleFont;
    Font bodyFont;
    Sprite spriteFrame;
    Sprite spritePanel;
    Sprite spriteDivider;
    Sprite spriteSliderTrack;
    Sprite spriteSliderKnob;
    Sprite spriteVignette;

    AudioSource uiAudioSource;
    AudioSource menuMusicSource;
    AudioClip hoverClip;
    AudioClip clickClip;
    AudioClip backClip;
    float menuMusicFade;

    struct BindingRowUI
    {
        public Text actionLabel;
        public Button bindButton;
        public Image bindBg;
        public Image bindBorder;
        public Text bindLabel;
        public Button prevStepBtn;
        public Button nextStepBtn;
    }

    // ==================== LIFECYCLE ====================

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        GameSettings.EnsureInitialized();

        EnsureEventSystem();
        CacheSceneReferences();
        LoadFontsAndSprites();
        BuildUIAudio();
        BuildBlurVolume();
        BuildMenuCanvas();

        PrepareLaunchMode();
    }

    void Start()
    {
        CacheSceneReferences();
        SubscribeGameplayEvents();

        if (deferredLaunchPending)
        {
            deferredLaunchPending = false;
            if (activeLaunchMode == LaunchMode.SceneTransition)
            {
                StartSceneTransitionRun();
            }
            else if (activeLaunchMode == LaunchMode.Retry)
            {
                StartRetryRun();
            }
            else
            {
                StartRunFromFreshScene(continueSaved: activeLaunchMode == LaunchMode.ContinueGame);
            }
        }

        // Sync HUD / RoundUI visibility once all Start() hooks (including RoundUI creation) run.
        SyncGameplayHudVisibility();
    }

    void OnEnable()
    {
        GameSettings.OnSettingsChanged += HandleSettingsChanged;
        SubscribeGameplayEvents();
    }

    void OnDisable()
    {
        GameSettings.OnSettingsChanged -= HandleSettingsChanged;
        UnsubscribeGameplayEvents();
    }

    void OnDestroy()
    {
        UnsubscribeGameplayEvents();
        CleanupIntroVideoPlayer();
        CleanupPortalBackground();
        if (Instance == this) Instance = null;
    }

    void OnApplicationQuit()
    {
        TryAutoSaveActiveRun();
    }

    void PrepareLaunchMode()
    {
        activeLaunchMode = pendingLaunchMode;
        pendingLaunchMode = LaunchMode.MainMenu;

        if (activeLaunchMode == LaunchMode.MainMenu)
        {
            deferredLaunchPending = false;
            OpenView(MenuView.MainMenu, instant: true);
        }
        else
        {
            // Defer spawning until Start() so SpawnController.Start() has created and bound RoundUI first.
            deferredLaunchPending = true;
            OpenView(MenuView.None, instant: true);
        }
    }

    void StartSceneTransitionRun()
    {
        CacheSceneReferences();
        GameSaveData.RestoreElements(playerAbsorber);
        if (playerCombat != null)
        {
            float savedHp = GameSaveData.SavedHealth;
            playerCombat.SetHealth(savedHp > 0f ? Mathf.Min(playerCombat.maxHealth, savedHp) : playerCombat.maxHealth);
        }
        OpenView(MenuView.None, instant: true);
        if (spawner != null && spawner.spawnOnStart && spawner.State == RoundState.Idle)
        {
            spawner.StartRounds();
        }
        gameplayUnblockTime = Time.unscaledTime + 0.16f;
    }

    void StartRetryRun()
    {
        CacheSceneReferences();
        GameSaveData.RestoreElements(playerAbsorber);
        if (playerCombat != null)
        {
            playerCombat.SetHealth(playerCombat.maxHealth);
        }
        OpenView(MenuView.None, instant: true);
        if (spawner != null && spawner.spawnOnStart && spawner.State == RoundState.Idle)
        {
            spawner.StartRounds();
        }
        gameplayUnblockTime = Time.unscaledTime + 0.16f;
    }

    void StartRunFromFreshScene(bool continueSaved, bool instantTransition = true)
    {
        // A new game starts the story over, so the arenas are locked again and no
        // endless badge or portal should survive into it.
        if (!continueSaved) EndlessMode.ResetAll();

        CacheSceneReferences();
        string curScene = SceneManager.GetActiveScene().name;
        bool isStoryScene = string.Equals(curScene, "KingdomTown", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "ForbiddenLibrary", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "CaveHub", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "DeadForest", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "SunkenCrypt", StringComparison.OrdinalIgnoreCase);

        if (continueSaved && GameSaveData.HasSave)
        {
            GameSaveData.RestoreElements(playerAbsorber);
            if (playerCombat != null)
            {
                float savedHp = GameSaveData.SavedHealth;
                playerCombat.SetHealth(savedHp > 0f ? Mathf.Min(playerCombat.maxHealth, savedHp) : playerCombat.maxHealth);
            }
            OpenView(MenuView.None, instant: instantTransition);
            if (spawner != null && spawner.spawnOnStart)
            {
                spawner.StartFromRound(GameSaveData.SavedRound, GameSaveData.SavedTotalKills);
            }
        }
        else
        {
            float fullHp = playerCombat != null ? playerCombat.maxHealth : 100f;
            GameSaveData.MarkStartedNewRun(fullHp);
            if (isStoryScene) GameSaveData.SavedSceneName = curScene;
            if (playerAbsorber != null) playerAbsorber.ClearState();
            if (playerCombat != null) playerCombat.SetHealth(fullHp);
            OpenView(MenuView.None, instant: instantTransition);
            if (spawner != null && spawner.spawnOnStart && spawner.State == RoundState.Idle)
            {
                spawner.StartRounds();
            }
        }
        gameplayUnblockTime = Time.unscaledTime + 0.16f;
    }

    void CacheSceneReferences()
    {
        if (spawner == null) spawner = SpawnController.Instance ?? UnityEngine.Object.FindAnyObjectByType<SpawnController>();
        if (playerCombat == null) playerCombat = UnityEngine.Object.FindAnyObjectByType<PlayerCombat>();
        if (playerAbsorber == null) playerAbsorber = UnityEngine.Object.FindAnyObjectByType<ElementAbsorber>();
        if (playerWarp == null) playerWarp = UnityEngine.Object.FindAnyObjectByType<TimeWarp>();
        if (roundUI == null) roundUI = UnityEngine.Object.FindAnyObjectByType<RoundUI>();

        if (hudCanvas == null)
        {
            var hud = UnityEngine.Object.FindAnyObjectByType<HUD>();
            if (hud != null) hudCanvas = hud.GetComponentInParent<Canvas>();
        }
    }

    void SubscribeGameplayEvents()
    {
        CacheSceneReferences();
        if (!spawnerSubscribed && spawner != null)
        {
            spawner.OnRoundStarted += HandleRoundStarted;
            spawner.OnRoundCleared += HandleRoundCleared;
            spawner.OnEnemyCountChanged += HandleEnemyCountChanged;
            spawner.OnGameOver += HandleGameOver;
            spawner.OnAllRoundsCompleted += HandleVictory;
            spawnerSubscribed = true;
        }

        if (!absorberSubscribed && playerAbsorber != null)
        {
            playerAbsorber.onAbsorbed += HandleElementAbsorbed;
            absorberSubscribed = true;
        }
    }

    void UnsubscribeGameplayEvents()
    {
        if (spawnerSubscribed && spawner != null)
        {
            spawner.OnRoundStarted -= HandleRoundStarted;
            spawner.OnRoundCleared -= HandleRoundCleared;
            spawner.OnEnemyCountChanged -= HandleEnemyCountChanged;
            spawner.OnGameOver -= HandleGameOver;
            spawner.OnAllRoundsCompleted -= HandleVictory;
            spawnerSubscribed = false;
        }

        if (absorberSubscribed && playerAbsorber != null)
        {
            playerAbsorber.onAbsorbed -= HandleElementAbsorbed;
            absorberSubscribed = false;
        }
    }

    // ==================== UPDATE LOOP ====================

    void Update()
    {
        GameSettings.PollActiveDevice();
        float udt = Time.unscaledDeltaTime;

        // Keep references fresh (RoundUI may spawn in SpawnController.Start)
        if (roundUI == null)
        {
            roundUI = UnityEngine.Object.FindAnyObjectByType<RoundUI>();
            if (roundUI != null) SyncGameplayHudVisibility();
        }

        // 1. Handle active key/controller rebinding capture first
        if (rebindActive)
        {
            TickPortalBackground(udt);
            TickMenuMusic(udt);
            TickRebindCapture();
            TickVisualTransitions(udt);
            return;
        }

        // 1b. Handle active first-time intro video playback
        if (CurrentView == MenuView.IntroVideo)
        {
            TickPortalBackground(udt);
            TickMenuMusic(udt);
            TickIntroVideo(udt);
            TickVisualTransitions(udt);
            return;
        }

        // 1c. Keep the seamless dual-player portal loop and looping UI music ticking
        TickPortalBackground(udt);
        TickMenuMusic(udt);

        // 2. Watch for player death directly (in addition to SpawnController.OnGameOver)
        if (!endScreenTriggered && CurrentView != MenuView.MainMenu && CurrentView != MenuView.IntroVideo && playerCombat != null && playerCombat.IsDead)
        {
            if (deathRevealTimer < 0f)
            {
                deathRevealTimer = 0.85f;
                TryAutoSaveOnDeath();
            }
        }

        if (deathRevealTimer >= 0f && !endScreenTriggered)
        {
            deathRevealTimer -= udt;
            if (deathRevealTimer <= 0f)
            {
                deathRevealTimer = -1f;
                endScreenTriggered = true;
                ShowEndScreen(victory: false);
            }
        }

        // 3. Handle Pause / Cancel navigation keys
        HandleMenuHotkeys();

        // 4. Refresh dynamic prompts & controller status
        if (CurrentView == MenuView.Settings)
        {
            RefreshControllerStatusLabel();
        }
        else if (CurrentView == MenuView.None && hudMenuHintText != null)
        {
            string pausePrompt = GameSettings.GetPromptLabel(GameAction.Pause);
            string expected = $"[{pausePrompt}]  MENU";
            if (hudMenuHintText.text != expected) hudMenuHintText.text = expected;
        }

        // 5. Smooth alpha & blur transitions
        TickVisualTransitions(udt);
    }

    void HandleMenuHotkeys()
    {
        if (StoryDialogueUI.IsModalOpen) return;
        bool pausePressed = GameSettings.WasPressedThisFrame(GameAction.Pause);
        var kb = Keyboard.current;
        var gp = Gamepad.current;
        bool cancelPressed = (kb != null && kb.escapeKey.wasPressedThisFrame) ||
                             (gp != null && gp.buttonEast.wasPressedThisFrame);

        switch (CurrentView)
        {
            case MenuView.None:
                if (pausePressed && (playerCombat == null || !playerCombat.IsDead))
                {
                    PlayBackSound();
                    OpenView(MenuView.Pause);
                }
                break;

            case MenuView.Pause:
                if (pausePressed || cancelPressed)
                {
                    PlayClickSound();
                    ResumeGameplay();
                }
                break;

            case MenuView.Settings:
                if (cancelPressed)
                {
                    PlayBackSound();
                    CloseSettings();
                }
                break;
        }
    }

    void TickVisualTransitions(float udt)
    {
        float speed = 6.5f;
        bool anyMenu = CurrentView != MenuView.None;
        bool showPortal = ShouldShowPortalBackground;

        FadeGroup(portalBgGroup, showPortal ? 1f : 0f, udt * speed, blockRaycasts: false);
        FadeGroup(backdropGroup, anyMenu ? 1f : 0f, udt * speed, blockRaycasts: anyMenu);
        FadeGroup(mainMenuGroup, CurrentView == MenuView.MainMenu ? 1f : 0f, udt * speed, blockRaycasts: CurrentView == MenuView.MainMenu);
        FadeGroup(introVideoGroup, CurrentView == MenuView.IntroVideo ? 1f : 0f, udt * 8f, blockRaycasts: CurrentView == MenuView.IntroVideo);
        FadeGroup(pauseGroup, CurrentView == MenuView.Pause ? 1f : 0f, udt * speed, blockRaycasts: CurrentView == MenuView.Pause);
        FadeGroup(settingsGroup, CurrentView == MenuView.Settings ? 1f : 0f, udt * speed, blockRaycasts: CurrentView == MenuView.Settings && !rebindActive);
        FadeGroup(endScreenGroup, (CurrentView == MenuView.GameOver || CurrentView == MenuView.Victory) ? 1f : 0f, udt * 4.5f,
            blockRaycasts: CurrentView == MenuView.GameOver || CurrentView == MenuView.Victory);

        bool showHint = CurrentView == MenuView.None && (playerCombat == null || !playerCombat.IsDead);
        FadeGroup(hudMenuHintGroup, showHint ? 1f : 0f, udt * speed, blockRaycasts: showHint);

        if (blurVolume != null)
        {
            float targetBlur = (anyMenu && CurrentView != MenuView.IntroVideo && !showPortal) ? 0.85f : 0f;
            blurVolume.weight = Mathf.MoveTowards(blurVolume.weight, targetBlur, udt * 4.5f);
        }
    }

    static void FadeGroup(CanvasGroup cg, float target, float step, bool blockRaycasts)
    {
        if (cg == null) return;
        cg.alpha = Mathf.MoveTowards(cg.alpha, target, step);
        bool visible = cg.alpha > 0.005f || target > 0.5f;
        if (cg.gameObject.activeSelf != visible) cg.gameObject.SetActive(visible);
        cg.interactable = blockRaycasts && cg.alpha > 0.4f;
        cg.blocksRaycasts = blockRaycasts;
    }

    // ==================== STATE TRANSITIONS ====================

    void OpenView(MenuView view, bool instant = false)
    {
        CurrentView = view;
        bool paused = view == MenuView.MainMenu || view == MenuView.IntroVideo || view == MenuView.Pause ||
                      (view == MenuView.Settings && settingsReturnView != MenuView.GameOver && settingsReturnView != MenuView.Victory);

        if (view == MenuView.GameOver || view == MenuView.Victory)
        {
            paused = false; // keep corpses/particles settling behind the death overlay
        }

        if (TimeController.Instance != null)
        {
            TimeController.Instance.SetPaused(paused);
        }
        else
        {
            Time.timeScale = paused ? 0f : 1f;
        }

        if (view != MenuView.None)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }

        bool showPortal = ShouldShowPortalBackground;
        if (backdropImage != null)
        {
            if (view == MenuView.GameOver)
                backdropImage.color = ColVignetteDeath;
            else if (showPortal)
                backdropImage.color = new Color(0.02f, 0.02f, 0.04f, 0.36f);
            else
                backdropImage.color = ColVignetteDark;
        }

        if (view == MenuView.MainMenu) RefreshMainMenu();
        else if (view == MenuView.Pause) RefreshPauseMenu();
        else if (view == MenuView.Settings) RefreshSettingsPanel();

        SyncGameplayHudVisibility();

        if (instant)
        {
            SetGroupInstant(portalBgGroup, showPortal);
            SetGroupInstant(backdropGroup, view != MenuView.None);
            SetGroupInstant(mainMenuGroup, view == MenuView.MainMenu);
            SetGroupInstant(introVideoGroup, view == MenuView.IntroVideo);
            SetGroupInstant(pauseGroup, view == MenuView.Pause);
            SetGroupInstant(settingsGroup, view == MenuView.Settings);
            SetGroupInstant(endScreenGroup, view == MenuView.GameOver || view == MenuView.Victory);
            SetGroupInstant(hudMenuHintGroup, view == MenuView.None);
            if (blurVolume != null) blurVolume.weight = (view != MenuView.None && view != MenuView.IntroVideo && !showPortal) ? 0.85f : 0f;
        }

        FocusDefaultButtonFor(view);
    }

    static void SetGroupInstant(CanvasGroup cg, bool on)
    {
        if (cg == null) return;
        cg.gameObject.SetActive(on);
        cg.alpha = on ? 1f : 0f;
        cg.interactable = on;
        cg.blocksRaycasts = on;
    }

    void SyncGameplayHudVisibility()
    {
        bool hideHud = CurrentView == MenuView.MainMenu || CurrentView == MenuView.IntroVideo ||
                       (CurrentView == MenuView.Settings && settingsReturnView == MenuView.MainMenu);
        if (hudCanvas != null) hudCanvas.enabled = !hideHud;

        bool hideRoundUI = hideHud || CurrentView == MenuView.GameOver || CurrentView == MenuView.Victory ||
                           (CurrentView == MenuView.Settings && (settingsReturnView == MenuView.GameOver || settingsReturnView == MenuView.Victory));
        if (roundUI != null) roundUI.SetVisible(!hideRoundUI);
    }

    void FocusDefaultButtonFor(MenuView view)
    {
        var es = EventSystem.current;
        if (es == null) return;

        GameObject target = null;
        switch (view)
        {
            case MenuView.MainMenu:
                target = GameSaveData.HasSave
                    ? (mainContinueBtn != null ? mainContinueBtn.gameObject : null)
                    : (mainStartFirstTimeBtn != null ? mainStartFirstTimeBtn.gameObject : null);
                break;
            case MenuView.Pause:
                target = pauseResumeBtn != null ? pauseResumeBtn.gameObject : null;
                break;
            case MenuView.Settings:
                target = settingsBackBtn != null ? settingsBackBtn.gameObject : null;
                break;
            case MenuView.GameOver:
            case MenuView.Victory:
                target = endRetryBtn != null ? endRetryBtn.gameObject : null;
                break;
        }

        es.SetSelectedGameObject(target);
    }

    // ==================== BUTTON ACTIONS ====================

    void OnClickStartFirstTime()
    {
        PlayClickSound();
        if (TryStartIntroVideo(continueSaved: false))
            return;
        StartRunFromFreshScene(continueSaved: false);
    }

    void OnClickContinueGame()
    {
        PlayClickSound();
        if (TryStartIntroVideo(continueSaved: true))
            return;
        StartRunFromFreshScene(continueSaved: true);
    }

    void OnClickStartNewGame()
    {
        PlayClickSound();
        if (TryStartIntroVideo(continueSaved: false))
            return;
        StartRunFromFreshScene(continueSaved: false);
    }

    void OnClickOpenSettings(MenuView returnTo)
    {
        PlayClickSound();
        settingsReturnView = returnTo;
        // Default the Controls tab to whichever input device the player is using/preferring.
        showingControllerTab = GameSettings.PreferControllerPrompts;
        OpenView(MenuView.Settings);
    }

    void CloseSettings()
    {
        CancelRebind(silent: true);
        OpenView(settingsReturnView);
    }

    void ResumeGameplay()
    {
        gameplayUnblockTime = Time.unscaledTime + 0.16f;
        OpenView(MenuView.None);
    }

    void OnClickRetry()
    {
        PlayClickSound();
        string curScene = SceneManager.GetActiveScene().name;
        bool isStoryArena = string.Equals(curScene, "DeadForest", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "SunkenCrypt", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "KingdomTown", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(curScene, "ForbiddenLibrary", StringComparison.OrdinalIgnoreCase);
        if (!isStoryArena)
        {
            float fullHp = playerCombat != null ? playerCombat.maxHealth : 100f;
            GameSaveData.MarkStartedNewRun(fullHp);
        }
        ReloadArenaWithMode(LaunchMode.Retry);
    }

    void OnClickReturnToMainMenu()
    {
        PlayBackSound();
        if (playerCombat != null && !playerCombat.IsDead)
            TryAutoSaveActiveRun();
        else
            TryAutoSaveOnDeath();

        ReloadArenaWithMode(LaunchMode.MainMenu);
    }

    void OnClickQuit()
    {
        PlayBackSound();
        TryAutoSaveActiveRun();
#if UNITY_EDITOR
        EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void ReloadArenaWithMode(LaunchMode mode)
    {
        pendingLaunchMode = mode;
        if (TimeController.Instance != null)
            TimeController.Instance.ResetForSceneTransition();
        else
            Time.timeScale = 1f;

        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // ==================== GAMEPLAY EVENTS & AUTO-SAVE ====================

    void HandleRoundStarted(int round)
    {
        TryAutoSaveActiveRun();
    }

    void HandleRoundCleared(int round)
    {
        int nextRound = (spawner != null && spawner.maxRounds > 0 && round >= spawner.maxRounds) ? round : round + 1;
        int kills = spawner != null ? spawner.TotalKills : 0;
        float hp = playerCombat != null ? playerCombat.health : 100f;
        GameSaveData.SaveProgress(nextRound, kills, hp, playerAbsorber);
    }

    void HandleEnemyCountChanged(int remaining, int total)
    {
        if (spawner != null && spawner.State == RoundState.InProgress)
        {
            TryAutoSaveActiveRun();
        }
    }

    void HandleElementAbsorbed(Element el, int amount)
    {
        TryAutoSaveActiveRun();
    }

    void HandleGameOver(int roundReached)
    {
        TryAutoSaveOnDeath();
        if (!endScreenTriggered && deathRevealTimer < 0f)
        {
            deathRevealTimer = 0.85f;
        }
    }

    void HandleVictory(int finalRound)
    {
        TryAutoSaveActiveRun();
        if (!endScreenTriggered)
        {
            endScreenTriggered = true;
            ShowEndScreen(victory: true);
        }
    }

    void TryAutoSaveActiveRun()
    {
        if (CurrentView == MenuView.MainMenu || CurrentView == MenuView.IntroVideo) return;
        if (spawner == null || spawner.CurrentRound <= 0) return;
        if (playerCombat != null && playerCombat.IsDead) return;

        int roundToSave = spawner.State == RoundState.Intermission
            ? Mathf.Max(1, spawner.PendingRound)
            : Mathf.Max(1, spawner.CurrentRound);
        float hp = playerCombat != null ? playerCombat.health : 100f;
        GameSaveData.SaveProgress(roundToSave, spawner.TotalKills, hp, playerAbsorber);
    }

    void TryAutoSaveOnDeath()
    {
        if (spawner == null) return;
        int reached = Mathf.Max(1, spawner.CurrentRound > 0 ? spawner.CurrentRound : spawner.PendingRound);
        GameSaveData.SaveProgress(reached, spawner.TotalKills, -1f, playerAbsorber);
    }

    void ShowEndScreen(bool victory)
    {
        int round = spawner != null ? Mathf.Max(1, spawner.CurrentRound) : 1;
        int kills = spawner != null ? spawner.TotalKills : 0;
        int bestRound = Mathf.Max(round, GameSaveData.BestRound);

        if (endTitleText != null)
        {
            endTitleText.text = victory ? "VICTORY" : "YOU DIED";
            endTitleText.color = victory ? ColTextEmerald : ColTextCrimson;
        }
        if (endDividerImage != null)
        {
            endDividerImage.color = victory ? ColTextEmerald : ColBorderCrimson;
        }
        if (endStatsText != null)
        {
            endStatsText.text = victory
                ? $"ALL {round} ROUNDS CLEARED   •   {kills} ENEMIES SLAIN"
                : $"ROUND REACHED: {round}   •   ENEMIES SLAIN: {kills}";
        }
        if (endBestText != null)
        {
            endBestText.text = $"BEST RECORD: ROUND {bestRound}   •   BEST KILLS: {Mathf.Max(kills, GameSaveData.BestKills)}";
        }
        if (endRetryBtnLabel != null)
        {
            endRetryBtnLabel.text = victory ? "PLAY AGAIN" : "RETRY";
        }

        OpenView(victory ? MenuView.Victory : MenuView.GameOver);
    }

    void HandleSettingsChanged()
    {
        if (CurrentView == MenuView.Settings) RefreshSettingsPanel();
        if (CurrentView == MenuView.MainMenu) RefreshMainMenu();
    }

    // ==================== PANEL REFRESH ====================

    void RefreshMainMenu()
    {
        bool hasSave = GameSaveData.HasSave;

        if (mainStartFirstTimeBtn != null) mainStartFirstTimeBtn.gameObject.SetActive(!hasSave);
        if (mainContinueBtn != null) mainContinueBtn.gameObject.SetActive(hasSave);
        if (mainNewGameBtn != null) mainNewGameBtn.gameObject.SetActive(hasSave);

        if (mainSaveBadgeText != null)
        {
            mainSaveBadgeText.gameObject.SetActive(hasSave);
            if (hasSave)
            {
                mainSaveBadgeText.text = $"SAVED RUN  •  ROUND {GameSaveData.SavedRound}  •  {GameSaveData.SavedTotalKills} KILLS";
            }
        }

        if (mainContinueSubText != null && hasSave)
        {
            mainContinueSubText.text = $"ROUND {GameSaveData.SavedRound}";
        }

        if (mainFooterHintText != null)
        {
            mainFooterHintText.text = GameSettings.PreferControllerPrompts
                ? "D-Pad / Stick: Navigate   •   A / Cross: Select   •   B / Circle: Back"
                : "Mouse / Arrows: Navigate   •   Enter: Select   •   ESC: Back";
        }
    }

    void RefreshPauseMenu()
    {
        if (pauseStatsText != null && spawner != null)
        {
            int r = Mathf.Max(1, spawner.CurrentRound > 0 ? spawner.CurrentRound : spawner.PendingRound);
            pauseStatsText.text = $"ROUND {r}   •   {spawner.TotalKills} ENEMIES SLAIN";
        }
    }

    void RefreshSettingsPanel()
    {
        suppressSliderCallbacks = true;
        if (masterSlider != null) masterSlider.value = GameSettings.MasterVolume;
        if (sfxSlider != null) sfxSlider.value = GameSettings.SfxVolume;
        if (uiSlider != null) uiSlider.value = GameSettings.UiVolume;
        if (difficultySlider != null) difficultySlider.value = Mathf.InverseLerp(0.5f, 3.0f, GameSettings.EnemyDifficulty);
        suppressSliderCallbacks = false;

        if (masterPercentText != null) masterPercentText.text = Mathf.RoundToInt(GameSettings.MasterVolume * 100f) + "%";
        if (sfxPercentText != null) sfxPercentText.text = Mathf.RoundToInt(GameSettings.SfxVolume * 100f) + "%";
        if (uiPercentText != null) uiPercentText.text = Mathf.RoundToInt(GameSettings.UiVolume * 100f) + "%";
        if (difficultyLabelText != null) difficultyLabelText.text = GameSettings.GetDifficultyLabel(GameSettings.EnemyDifficulty);

        // Controls tab highlights
        if (tabKeyboardUnderline != null) tabKeyboardUnderline.enabled = !showingControllerTab;
        if (tabControllerUnderline != null) tabControllerUnderline.enabled = showingControllerTab;
        if (tabKeyboardLabel != null) tabKeyboardLabel.color = !showingControllerTab ? ColTextGold : ColTextMuted;
        if (tabControllerLabel != null) tabControllerLabel.color = showingControllerTab ? ColTextGold : ColTextMuted;

        if (deviceModeCycleText != null)
        {
            string modeLabel = GameSettings.DeviceMode switch
            {
                InputDeviceMode.KeyboardMouse => "PROMPTS: KEYBOARD",
                InputDeviceMode.Controller    => "PROMPTS: CONTROLLER",
                _                             => "PROMPTS: AUTO"
            };
            deviceModeCycleText.text = modeLabel;
        }

        RefreshControllerStatusLabel();
        RefreshAllBindingRows();

        if (!rebindActive && rebindStatusText != null)
        {
            // Idle hint removed: it crowded the bindings list and only restated what the
            // rows already make obvious. The text still fills in while a rebind is live.
            rebindStatusText.text = "";
        }
    }

    void RefreshControllerStatusLabel()
    {
        if (controllerStatusText == null) return;
        var gp = Gamepad.current;
        if (gp != null)
        {
            controllerStatusText.text = "● CONTROLLER CONNECTED";
            controllerStatusText.color = ColTextEmerald;
        }
        else
        {
            controllerStatusText.text = "○ NO CONTROLLER DETECTED";
            controllerStatusText.color = ColTextMuted;
        }
    }

    void RefreshAllBindingRows()
    {
        foreach (var kv in bindingRows)
        {
            var action = kv.Key;
            var row = kv.Value;
            bool isListeningThis = rebindActive && rebindAction == action && rebindForController == showingControllerTab;

            if (row.prevStepBtn != null) row.prevStepBtn.gameObject.SetActive(showingControllerTab);
            if (row.nextStepBtn != null) row.nextStepBtn.gameObject.SetActive(showingControllerTab);

            if (isListeningThis)
            {
                row.bindLabel.text = showingControllerTab ? "PRESS BTN..." : "PRESS KEY...";
                row.bindLabel.color = ColTextCyan;
                row.bindBorder.color = ColBorderCyan;
                row.bindBg.color = new Color(0.08f, 0.18f, 0.26f, 0.96f);
            }
            else
            {
                row.bindLabel.text = showingControllerTab
                    ? GameSettings.GetGamepadDisplayName(GameSettings.GetGamepadBinding(action))
                    : GameSettings.GetKeyboardBinding(action).GetDisplayName();
                row.bindLabel.color = ColTextPrimary;
                row.bindBorder.color = ColBorderMuted;
                row.bindBg.color = ColButtonIdle;
            }
        }
    }

    // ==================== INTERACTIVE REBINDING ====================

    void BeginRebind(GameAction action)
    {
        if (rebindActive) return;
        PlayClickSound();
        rebindActive = true;
        rebindAction = action;
        rebindForController = showingControllerTab;
        rebindSkipFrames = 1; // skip the click/submit frame that triggered rebinding

        // Clear UI selection and disable raycasts on settings controls while capturing so Space/Enter/A/LMB won't re-submit buttons.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        if (settingsGroup != null)
        {
            settingsGroup.interactable = false;
            settingsGroup.blocksRaycasts = false;
        }

        RefreshAllBindingRows();
        if (rebindStatusText != null)
        {
            rebindStatusText.color = ColTextCyan;
            string actName = GameSettings.GetActionLabel(action);
            rebindStatusText.text = rebindForController
                ? $"Listening for [{actName}] — Press any Controller button (or ← / → to cycle)  •  ESC to cancel"
                : $"Listening for [{actName}] — Press any Key or Mouse button  •  ESC to cancel";
        }
    }

    void FinishRebind(GameAction action)
    {
        rebindActive = false;
        if (settingsGroup != null && CurrentView == MenuView.Settings)
        {
            settingsGroup.interactable = true;
            settingsGroup.blocksRaycasts = true;
        }
        RefreshSettingsPanel();
        if (EventSystem.current != null && bindingRows.TryGetValue(action, out var row) && row.bindButton != null)
        {
            EventSystem.current.SetSelectedGameObject(row.bindButton.gameObject);
        }
    }

    void StepControllerBinding(GameAction action, int delta)
    {
        CancelRebind(silent: true);
        var current = GameSettings.GetGamepadBinding(action);
        var next = GameSettings.CycleGamepadBinding(current, delta);
        GameSettings.SetGamepadBinding(action, next);
        PlayHoverSound();
        RefreshAllBindingRows();
    }

    void TickRebindCapture()
    {
        if (rebindSkipFrames > 0)
        {
            rebindSkipFrames--;
            return;
        }

        if (rebindForController)
        {
            // Allow keyboard Left/Right arrows as a convenient cycle fallback while listening.
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame)
                {
                    StepControllerBinding(rebindAction, -1);
                    return;
                }
                if (kb.rightArrowKey.wasPressedThisFrame)
                {
                    StepControllerBinding(rebindAction, 1);
                    return;
                }
            }

            if (GameSettings.TryCaptureGamepad(out var gpCaptured, out bool gpCancelled))
            {
                if (gpCancelled)
                {
                    PlayBackSound();
                }
                else
                {
                    GameSettings.SetGamepadBinding(rebindAction, gpCaptured);
                    PlayClickSound();
                }
                FinishRebind(rebindAction);
            }
        }
        else
        {
            bool allowEsc = rebindAction == GameAction.Pause;
            if (GameSettings.TryCaptureKeyboardMouse(allowEsc, out var kbCaptured, out bool kbCancelled))
            {
                if (kbCancelled)
                {
                    PlayBackSound();
                }
                else
                {
                    GameSettings.SetKeyboardBinding(rebindAction, kbCaptured);
                    PlayClickSound();
                }
                FinishRebind(rebindAction);
            }
        }
    }

    void CancelRebind(bool silent = false)
    {
        if (!rebindActive) return;
        if (!silent) PlayBackSound();
        FinishRebind(rebindAction);
    }

    // ==================== UI CONSTRUCTION ====================

    void EnsureEventSystem()
    {
        var existing = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
        if (existing != null)
        {
            if (existing.GetComponent<InputSystemUIInputModule>() == null)
            {
                // Replace legacy module if any so New Input System drives UI cleanly.
                var legacy = existing.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);
                var mod = existing.gameObject.AddComponent<InputSystemUIInputModule>();
                if (mod.actionsAsset == null) mod.AssignDefaultActions();
            }
            return;
        }

        var esGO = new GameObject("EventSystem");
        esGO.AddComponent<EventSystem>();
        var inputMod = esGO.AddComponent<InputSystemUIInputModule>();
        if (inputMod.actionsAsset == null) inputMod.AssignDefaultActions();
    }

    void LoadFontsAndSprites()
    {
        // Buttons and labels take the caps heading face; the logo and the big end-card
        // titles take the Display face, which is the one with real lowercase.
        bodyFont = GameFonts.Heading;
        if (bodyFont == null) bodyFont = GameFonts.Fallback;

        titleFont = GameFonts.Display;
        if (titleFont == null) titleFont = bodyFont;

        spritePanel       = MakeSlicedFrameSprite(32, 3, new Color(1f, 1f, 1f, 1f), new Color(1f, 1f, 1f, 0f));
        spriteFrame       = MakeSlicedOutlineSprite(32, 2);
        spriteDivider     = MakeTaperedDividerSprite(256, 6);
        spriteSliderTrack = MakePillSprite(32, 12);
        spriteSliderKnob  = MakeDiamondKnobSprite(28);
        spriteVignette    = MakeVignetteSprite(128);
    }

    void BuildUIAudio()
    {
        uiAudioSource = gameObject.AddComponent<AudioSource>();
        uiAudioSource.playOnAwake = false;
        uiAudioSource.loop = false;
        uiAudioSource.spatialBlend = 0f;
        uiAudioSource.ignoreListenerPause = true;

        hoverClip = ProceduralSFX.CreateClip("UI_Hover", SynthTone(0.045f, 740f, 920f, 0.35f));
        clickClip = ProceduralSFX.CreateClip("UI_Click", SynthChime(0.14f, 520f, 780f, 0.55f));
        backClip  = ProceduralSFX.CreateClip("UI_Back",  SynthTone(0.09f, 420f, 240f, 0.45f));

        // HomeScreen is the authored menu bed; the old Audio/MenuMusic stays as a fallback
        // so the menu is never silent if the new track is missing.
        AudioClip music = menuMusicClip;
        if (music == null) music = Resources.Load<AudioClip>("Audio/Music/HomeScreen");
        if (music == null) music = Resources.Load<AudioClip>("Audio/MenuMusic");
        if (music != null)
        {
            var musicGO = new GameObject("MenuMusicSource");
            musicGO.transform.SetParent(transform, false);
            menuMusicSource = musicGO.AddComponent<AudioSource>();
            menuMusicSource.clip = music;
            menuMusicSource.playOnAwake = false;
            menuMusicSource.loop = true;
            menuMusicSource.spatialBlend = 0f;
            menuMusicSource.ignoreListenerPause = true;
            menuMusicSource.volume = 0f;
        }
    }

    void TickMenuMusic(float udt)
    {
        if (menuMusicSource == null || menuMusicSource.clip == null) return;

        bool wantMusic = CurrentView == MenuView.MainMenu ||
                         CurrentView == MenuView.Pause ||
                         CurrentView == MenuView.Settings ||
                         CurrentView == MenuView.GameOver ||
                         CurrentView == MenuView.Victory;

        float fadeSpeed = wantMusic ? 1.5f : (CurrentView == MenuView.IntroVideo ? 3.5f : 2.2f);
        menuMusicFade = Mathf.MoveTowards(menuMusicFade, wantMusic ? 1f : 0f, udt * fadeSpeed);

        float targetVol = menuMusicFade * menuMusicVolume * GameSettings.UiVolume;
        if (wantMusic && !menuMusicSource.isPlaying)
        {
            menuMusicSource.volume = targetVol;
            menuMusicSource.Play();
        }
        else if (menuMusicSource.isPlaying)
        {
            menuMusicSource.volume = targetVol;
            if (!wantMusic && menuMusicFade <= 0.002f)
            {
                menuMusicSource.Pause();
            }
        }
    }

    static float[] SynthTone(float dur, float fStart, float fEnd, float peak)
    {
        int sr = ProceduralSFX.SampleRate;
        int len = Mathf.Max(64, Mathf.RoundToInt(dur * sr));
        float[] data = new float[len];
        float phase = 0f;
        for (int i = 0; i < len; i++)
        {
            float u = i / (float)len;
            float env = Mathf.Sin(Mathf.Min(1f, u * 6f) * Mathf.PI * 0.5f) * Mathf.Pow(1f - u, 2.2f);
            float f = Mathf.Lerp(fStart, fEnd, u);
            phase += f / sr;
            data[i] = (Mathf.Sin(phase * Mathf.PI * 2f) + 0.25f * Mathf.Sin(phase * Mathf.PI * 4f)) * env * peak;
        }
        return data;
    }

    static float[] SynthChime(float dur, float f1, float f2, float peak)
    {
        int sr = ProceduralSFX.SampleRate;
        int len = Mathf.Max(64, Mathf.RoundToInt(dur * sr));
        float[] data = new float[len];
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float u = i / (float)len;
            float env = Mathf.Min(1f, u * 18f) * Mathf.Pow(1f - u, 2.4f);
            float s = Mathf.Sin(t * f1 * Mathf.PI * 2f) * 0.65f
                    + Mathf.Sin(t * f2 * Mathf.PI * 2f) * 0.45f
                    + Mathf.Sin(t * (f2 * 1.5f) * Mathf.PI * 2f) * 0.20f;
            data[i] = s * env * peak;
        }
        return data;
    }

    internal void PlayHoverSound()
    {
        if (uiAudioSource != null && hoverClip != null && GameSettings.UiVolume > 0.001f)
        {
            uiAudioSource.pitch = UnityEngine.Random.Range(0.97f, 1.03f);
            uiAudioSource.PlayOneShot(hoverClip, GameSettings.UiVolume * 0.55f);
        }
    }

    internal void PlayClickSound()
    {
        if (uiAudioSource != null && clickClip != null && GameSettings.UiVolume > 0.001f)
        {
            uiAudioSource.pitch = 1f;
            uiAudioSource.PlayOneShot(clickClip, GameSettings.UiVolume * 0.72f);
        }
    }

    internal void PlayBackSound()
    {
        if (uiAudioSource != null && backClip != null && GameSettings.UiVolume > 0.001f)
        {
            uiAudioSource.pitch = 1f;
            uiAudioSource.PlayOneShot(backClip, GameSettings.UiVolume * 0.68f);
        }
    }

    void BuildBlurVolume()
    {
        var go = new GameObject("GameMenu Blur Volume");
        go.transform.SetParent(transform, false);
        blurVolume = go.AddComponent<Volume>();
        blurVolume.isGlobal = true;
        blurVolume.priority = 250f;
        blurVolume.weight = 0f;

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;
        blurVolume.sharedProfile = profile;

        blurDof = profile.Add<DepthOfField>(true);
        blurDof.mode.overrideState = true;
        blurDof.mode.value = DepthOfFieldMode.Gaussian;
        blurDof.gaussianStart.overrideState = true;
        blurDof.gaussianStart.value = 0.1f;
        blurDof.gaussianEnd.overrideState = true;
        blurDof.gaussianEnd.value = 3.0f;
        blurDof.gaussianMaxRadius.overrideState = true;
        blurDof.gaussianMaxRadius.value = 0.65f;
        blurDof.highQualitySampling.overrideState = true;
        blurDof.highQualitySampling.value = true;
    }

    void BuildMenuCanvas()
    {
        var canvasGO = new GameObject("GameMenu Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);

        menuCanvas = canvasGO.GetComponent<Canvas>();
        menuCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        menuCanvas.sortingOrder = 300; // Above HUD (100), RoundUI (110), ElementWheel (200)

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Bottom-most layer: blurred seamless-looping portal background behind Main Menu
        BuildPortalBackgroundPanel(canvasGO.transform);

        // Fullscreen atmospheric vignette backdrop
        var bgGO = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        bgGO.transform.SetParent(canvasGO.transform, false);
        StretchFull(bgGO.GetComponent<RectTransform>());
        backdropGroup = bgGO.GetComponent<CanvasGroup>();
        backdropImage = bgGO.GetComponent<Image>();
        backdropImage.sprite = spriteVignette;
        backdropImage.color = ColVignetteDark;
        backdropImage.raycastTarget = true;

        BuildMainMenuPanel(canvasGO.transform);
        BuildPausePanel(canvasGO.transform);
        BuildSettingsPanel(canvasGO.transform);
        BuildEndScreenPanel(canvasGO.transform);
        BuildHudCornerMenuButton(canvasGO.transform);
        BuildIntroVideoPanel(canvasGO.transform);
    }

    // ---------- BLURRED SEAMLESS PORTAL BACKGROUND ----------

    void BuildPortalBackgroundPanel(Transform root)
    {
        var panelGO = new GameObject("PortalBackgroundPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(Image), typeof(RectMask2D));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        portalBgGroup = panelGO.GetComponent<CanvasGroup>();

        var baseBg = panelGO.GetComponent<Image>();
        baseBg.color = new Color(0.02f, 0.02f, 0.035f, 1f);
        baseBg.raycastTarget = false;

        var vidGO = new GameObject("PortalVideoDisplay", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        vidGO.transform.SetParent(panelGO.transform, false);
        StretchFull(vidGO.GetComponent<RectTransform>());

        portalRawImage = vidGO.GetComponent<RawImage>();
        portalRawImage.color = Color.clear; // fades to white once first frame is decoded
        portalRawImage.raycastTarget = false;

        portalAspectFitter = vidGO.GetComponent<AspectRatioFitter>();
        portalAspectFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        portalAspectFitter.aspectRatio = 16f / 9f;

        InitPortalVideoPlayers();
        SetGroupInstant(portalBgGroup, false);
    }

void InitPortalVideoPlayers()
    {
        VideoClip clip = null;
        string fallbackUrl = null;

#if UNITY_WEBGL && !UNITY_EDITOR
        // WebGL requires URL streaming and cannot use File.Exists() or VideoClip assets
        fallbackUrl = Application.streamingAssetsPath + "/MenuPortalLoop.mp4";
#else
        clip = menuPortalClip != null ? menuPortalClip : Resources.Load<VideoClip>("Video/MenuPortalLoop");

        if (clip == null)
        {
            string streamingPath = Path.Combine(Application.streamingAssetsPath, "MenuPortalLoop.mp4");
            if (File.Exists(streamingPath))
            {
                fallbackUrl = new Uri(streamingPath).AbsoluteUri;
            }
#if UNITY_EDITOR
            else
            {
                string editorPath = Path.Combine(Application.dataPath, "Resources/Video/MenuPortalLoop.mp4");
                if (File.Exists(editorPath))
                    fallbackUrl = new Uri(editorPath).AbsoluteUri;
            }
#endif
        }
#endif

        if (clip == null && string.IsNullOrEmpty(fallbackUrl))
        {
            portalAvailable = false;
            return;
        }

        int rtW = (clip != null && clip.width > 0) ? (int)clip.width : 1280;
        int rtH = (clip != null && clip.height > 0) ? (int)clip.height : 720;
        if (clip != null && clip.length > 0.2) portalClipDuration = clip.length;
        if (portalAspectFitter != null && rtH > 0) portalAspectFitter.aspectRatio = rtW / (float)rtH;

        for (int i = 0; i < 2; i++)
        {
            var rt = new RenderTexture(rtW, rtH, 0, RenderTextureFormat.ARGB32)
            {
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            rt.Create();
            ClearRenderTextureBlack(rt);
            portalRTs[i] = rt;

            var vpGO = new GameObject("MenuPortalPlayer_" + i);
            vpGO.transform.SetParent(transform, false);

            var audioSrc = vpGO.AddComponent<AudioSource>();
            audioSrc.playOnAwake = false;
            audioSrc.loop = false;
            audioSrc.spatialBlend = 0f;
            audioSrc.ignoreListenerPause = true;
            audioSrc.volume = 0f;
            portalAudioSources[i] = audioSrc;

            var vp = vpGO.AddComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.isLooping = false; // managed via dual-player zero-lag crossfade
            vp.waitForFirstFrame = true;
            vp.skipOnDrop = true;
            vp.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            vp.renderMode = VideoRenderMode.RenderTexture;
            vp.targetTexture = rt;

            if (clip != null)
            {
                vp.source = VideoSource.VideoClip;
                vp.clip = clip;
                if (clip.audioTrackCount > 0)
                {
                    vp.audioOutputMode = VideoAudioOutputMode.AudioSource;
                    vp.EnableAudioTrack(0, true);
                    vp.SetTargetAudioSource(0, audioSrc);
                }
                else
                {
                    vp.audioOutputMode = VideoAudioOutputMode.None;
                }
            }
            else
            {
                vp.source = VideoSource.Url;
                vp.url = fallbackUrl;

#if UNITY_WEBGL && !UNITY_EDITOR
                // WebGL does not support VideoAudioOutputMode.AudioSource.
                // Direct output + muted audio allows browser autoplay without user interaction.
                vp.audioOutputMode = VideoAudioOutputMode.Direct;
                vp.SetDirectAudioMute(0, true);
                vp.SetDirectAudioVolume(0, 0f);
#else
                vp.audioOutputMode = VideoAudioOutputMode.AudioSource;
                vp.controlledAudioTrackCount = 1;
                vp.EnableAudioTrack(0, true);
                vp.SetTargetAudioSource(0, audioSrc);
#endif
            }

            int slotIndex = i;
            vp.prepareCompleted += player =>
            {
                // Update duration once URL metadata loads (since clip is null on WebGL)
                if (player.length > 0.2) portalClipDuration = player.length;
                OnPortalPrepared(slotIndex, player);
            };
            vp.seekCompleted += player => OnPortalSeekCompleted(slotIndex, player);
            vp.loopPointReached += player => OnPortalLoopPointReached(slotIndex, player);
            // Nothing was listening for failure, so a video that never loads left the
            // menu on its flat backdrop with no way to know why. Most often this is a
            // 404 on WebGL, where the clip has to stream from StreamingAssets and some
            // hosts do not serve that folder at all.
            vp.errorReceived += (player, message) =>
            {
                Debug.LogWarning("[GameMenuUI] Portal video failed: " + message);
                FailPortalBackground();
            };

            portalPlayers[i] = vp;
            portalReady[i] = false;
            portalRewindTimer[i] = 0f;
            vp.Prepare();
        }

        Shader blurShader = Resources.Load<Shader>("Shaders/MenuPortalBlur") ?? Shader.Find("ForgottenKing/MenuPortalBlur");
        if (blurShader != null)
        {
            portalBlurMaterial = new Material(blurShader) { hideFlags = HideFlags.DontSave };
            portalBlurMaterial.SetTexture(P_SecondTex, portalRTs[1]);
            portalBlurMaterial.SetFloat(P_Blend, 0f);
            portalBlurMaterial.SetFloat(P_BlurRadius, portalBlurRadius);
            portalBlurMaterial.SetColor(P_Tint, new Color(0.76f, 0.76f, 0.85f, 1f));
            portalBlurMaterial.SetFloat(P_Vignette, 0.48f);
            portalRawImage.material = portalBlurMaterial;
        }

        // If neither player has produced a frame by now, treat the video as unavailable.
        portalPrepareDeadline = Time.unscaledTime + 6f;

        portalRawImage.texture = portalRTs[0];
        portalActiveIdx = 0;
        portalWaitingNextFrame = false;
        portalCrossfading = false;
        portalCrossfadeT = 0f;
        portalAvailable = true;
    }

    static void ClearRenderTextureBlack(RenderTexture rt)
    {
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(true, true, Color.black);
        RenderTexture.active = prev;
    }

    /// <summary>
    /// Called when the portal video cannot be shown - a 404, a codec the browser will
    /// not take, or a fetch that never completes.
    ///
    /// Rather than leaving the menu on its flat backdrop, this hides the whole portal
    /// panel so the live scene rendering behind the menu shows through instead. That
    /// needs no asset, cannot fail, and reads as a deliberate vista.
    /// </summary>
    void FailPortalBackground()
    {
        if (portalFallbackShown) return;
        portalFallbackShown = true;
        portalAvailable = false;
        portalPrepareDeadline = 0f;

        if (portalRawImage != null) portalRawImage.enabled = false;
        if (portalBgGroup != null) SetGroupInstant(portalBgGroup, false);

        // Stop the players so a late-arriving frame cannot pop the dead panel back on.
        for (int i = 0; i < portalPlayers.Length; i++)
            if (portalPlayers[i] != null) portalPlayers[i].Stop();
    }

    void OnPortalPrepared(int slot, VideoPlayer vp)
    {
        if (vp == null) return;
        if (vp.length > 0.2) portalClipDuration = vp.length;
        if (vp.width > 0 && vp.height > 0 && portalAspectFitter != null)
            portalAspectFitter.aspectRatio = vp.width / (float)vp.height;

        portalReady[slot] = true;

        if (portalRunning && slot == portalActiveIdx && !vp.isPlaying)
        {
            vp.Play();
            portalCurrentBlend = portalActiveIdx == 0 ? 0f : 1f;
            if (portalBlurMaterial != null)
                portalBlurMaterial.SetFloat(P_Blend, portalCurrentBlend);
            UpdatePortalAudioVolumes();
        }
    }

    void OnPortalSeekCompleted(int slot, VideoPlayer vp)
    {
        portalReady[slot] = true;
    }

    void OnPortalLoopPointReached(int slot, VideoPlayer vp)
    {
        if (!portalRunning || slot != portalActiveIdx) return;

        // Safety fallback: if the active player hits EOF before the crossfade finishes, hand off immediately.
        int nextIdx = 1 - portalActiveIdx;
        var next = portalPlayers[nextIdx];
        if (next != null && !next.isPlaying && next.isPrepared)
            next.Play();
        CompletePortalSwap();
    }

    void TickPortalBackground(float udt)
    {
        if (!portalAvailable) return;

        // A fetch that stalls or 404s does not always raise errorReceived on WebGL, so
        // fall back on a deadline too rather than sitting on an empty texture forever.
        if (portalPrepareDeadline > 0f && Time.unscaledTime > portalPrepareDeadline)
        {
            bool anyReady = false;
            for (int i = 0; i < portalPlayers.Length; i++)
                if (portalPlayers[i] != null && portalPlayers[i].isPrepared) { anyReady = true; break; }

            if (!anyReady)
            {
                Debug.LogWarning("[GameMenuUI] Portal video never prepared; using the generated backdrop.");
                FailPortalBackground();
                return;
            }
            portalPrepareDeadline = 0f;   // prepared in time; stop checking
        }

        bool wantRun = ShouldShowPortalBackground;
        if (!wantRun)
        {
            if (portalAudioFade > 0.002f)
            {
                portalAudioFade = Mathf.MoveTowards(portalAudioFade, 0f, udt * 4.5f);
                UpdatePortalAudioVolumes();
                if (portalAudioFade <= 0.002f && portalRunning) PausePortalBackground();
            }
            else if (portalRunning)
            {
                PausePortalBackground();
            }
            return;
        }

        if (!portalRunning)
        {
            portalRunning = true;
            var cur = portalPlayers[portalActiveIdx];
            if (cur != null && cur.isPrepared && !cur.isPlaying)
                cur.Play();
        }

        portalAudioFade = Mathf.MoveTowards(portalAudioFade, 1f, udt * 2.0f);

        if (portalBlurMaterial != null)
            portalBlurMaterial.SetFloat(P_BlurRadius, portalBlurRadius);

        var active = portalPlayers[portalActiveIdx];
        int nextIdx = 1 - portalActiveIdx;
        var next = portalPlayers[nextIdx];
        if (active == null || next == null) return;

        // Start playback once initial prepare completes
        if (!active.isPlaying && portalReady[portalActiveIdx] && active.isPrepared)
        {
            active.Play();
            portalCurrentBlend = portalActiveIdx == 0 ? 0f : 1f;
            if (portalBlurMaterial != null)
                portalBlurMaterial.SetFloat(P_Blend, portalCurrentBlend);
        }

        // Fade the video RawImage in cleanly once the active player has actually decoded its first frame
        if (portalRawImage != null && active.isPlaying && active.frame >= 0 && portalRawImage.color.a < 0.99f)
        {
            float a = Mathf.MoveTowards(portalRawImage.color.a, 1f, udt * 5f);
            portalRawImage.color = new Color(1f, 1f, 1f, a);
        }

        // Execute deferred off-screen rewind once the handoff has settled
        if (portalPendingRewindSlot >= 0)
        {
            portalRewindDelay -= udt;
            if (portalRewindDelay <= 0f)
            {
                int slot = portalPendingRewindSlot;
                portalPendingRewindSlot = -1;
                var oldPlayer = portalPlayers[slot];
                if (oldPlayer != null)
                {
                    portalReady[slot] = false;
                    portalRewindTimer[slot] = 0f;
                    if (oldPlayer.canSetTime)
                    {
                        oldPlayer.Pause();
                        oldPlayer.time = 0.0;
                    }
                    else
                    {
                        oldPlayer.Stop();
                        oldPlayer.Prepare();
                    }
                }
            }
        }

        // Safety completion for off-screen standby rewind in case seekCompleted is skipped
        if (portalPendingRewindSlot != nextIdx && !portalReady[nextIdx] && !portalCrossfading && !portalWaitingNextFrame)
        {
            portalRewindTimer[nextIdx] += udt;
            if (next.isPrepared && (next.time < 0.08 || portalRewindTimer[nextIdx] > 0.65f))
                portalReady[nextIdx] = true;
        }

        double dur = active.length > 0.2 ? active.length : portalClipDuration;
        double remaining = dur - active.time;
        float fadeDur = Mathf.Clamp(portalCrossfadeDuration, 0.15f, (float)(dur * 0.35));
        float warmupLead = Mathf.Min(0.25f, (float)(dur * 0.10));
        float triggerLead = fadeDur + warmupLead;

        // Pre-start the warm standby player well before the active clip finishes (zero seek lag!)
        if (!portalCrossfading && !portalWaitingNextFrame && active.isPlaying && active.frame > 4 && remaining <= triggerLead)
        {
            if (portalReady[nextIdx] || next.isPrepared)
            {
                next.Play();
                portalWaitingNextFrame = true;
                portalCrossfadeT = 0f;
            }
        }

        // Wait until standby has decoded a few smooth frames before blending it in
        if (portalWaitingNextFrame)
        {
            if (next.isPlaying && (next.frame >= 3 || next.time > 0.10 || remaining <= fadeDur * 0.9))
            {
                portalWaitingNextFrame = false;
                portalCrossfading = true;
                portalCrossfadeT = 0f;
            }
        }

        // Smooth GPU + equal-power audio crossfade from active -> standby so rotation and sound are completely seamless
        if (portalCrossfading)
        {
            portalCrossfadeT += udt / Mathf.Max(fadeDur, 0.05f);
            float smooth = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(portalCrossfadeT));
            portalCurrentBlend = portalActiveIdx == 0 ? smooth : (1f - smooth);
            if (portalBlurMaterial != null)
                portalBlurMaterial.SetFloat(P_Blend, portalCurrentBlend);

            if (portalCrossfadeT >= 1f)
            {
                CompletePortalSwap();
            }
        }
        else
        {
            portalCurrentBlend = portalActiveIdx == 0 ? 0f : 1f;
        }

        UpdatePortalAudioVolumes();
    }

    void UpdatePortalAudioVolumes()
    {
        float baseVol = portalAudioFade * portalAudioVolume * GameSettings.UiVolume;
        float angle = Mathf.Clamp01(portalCurrentBlend) * (Mathf.PI * 0.5f);
        if (portalAudioSources[0] != null) portalAudioSources[0].volume = Mathf.Cos(angle) * baseVol;
        if (portalAudioSources[1] != null) portalAudioSources[1].volume = Mathf.Sin(angle) * baseVol;
    }

    void CompletePortalSwap()
    {
        int oldIdx = portalActiveIdx;
        portalActiveIdx = 1 - portalActiveIdx;
        portalWaitingNextFrame = false;
        portalCrossfading = false;
        portalCrossfadeT = 0f;
        portalCurrentBlend = portalActiveIdx == 0 ? 0f : 1f;

        if (portalBlurMaterial != null)
            portalBlurMaterial.SetFloat(P_Blend, portalCurrentBlend);
        else if (portalRawImage != null)
            portalRawImage.texture = portalRTs[portalActiveIdx];

        UpdatePortalAudioVolumes();

        // Pause immediately and schedule the async off-screen rewind shortly after the swap settles
        var oldPlayer = portalPlayers[oldIdx];
        if (oldPlayer != null)
        {
            oldPlayer.Pause();
            portalReady[oldIdx] = false;
            portalRewindTimer[oldIdx] = 0f;
            portalPendingRewindSlot = oldIdx;
            portalRewindDelay = 0.25f;
        }
    }

    void PausePortalBackground()
    {
        portalRunning = false;
        portalWaitingNextFrame = false;
        portalCrossfading = false;
        portalCrossfadeT = 0f;
        portalAudioFade = 0f;
        UpdatePortalAudioVolumes();

        for (int i = 0; i < 2; i++)
        {
            if (portalPlayers[i] != null && portalPlayers[i].isPlaying)
                portalPlayers[i].Pause();
            if (portalAudioSources[i] != null)
                portalAudioSources[i].volume = 0f;
        }
    }

    void CleanupPortalBackground()
    {
        portalRunning = false;
        for (int i = 0; i < 2; i++)
        {
            if (portalPlayers[i] != null)
            {
                portalPlayers[i].Stop();
                portalPlayers[i].targetTexture = null;
            }
            if (portalRTs[i] != null)
            {
                portalRTs[i].Release();
                Destroy(portalRTs[i]);
                portalRTs[i] = null;
            }
        }
        if (portalBlurMaterial != null)
        {
            Destroy(portalBlurMaterial);
            portalBlurMaterial = null;
        }
    }

    // ---------- FIRST-TIME INTRO VIDEO ----------

    void BuildIntroVideoPanel(Transform root)
    {
        var panelGO = new GameObject("IntroVideoPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        introVideoGroup = panelGO.GetComponent<CanvasGroup>();

        var blackBg = panelGO.GetComponent<Image>();
        blackBg.color = Color.black;
        blackBg.raycastTarget = true;

        var vidGO = new GameObject("VideoDisplay", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        vidGO.transform.SetParent(panelGO.transform, false);
        StretchFull(vidGO.GetComponent<RectTransform>());
        introRawImage = vidGO.GetComponent<RawImage>();
        introRawImage.color = Color.clear;
        introRawImage.raycastTarget = false;

        introAspectFitter = vidGO.GetComponent<AspectRatioFitter>();
        introAspectFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        introAspectFitter.aspectRatio = 16f / 9f;

        // Subtle bottom-right Skip button (fades in gently after a brief moment)
        var skipGO = new GameObject("SkipButton", typeof(RectTransform), typeof(CanvasGroup), typeof(Image), typeof(Button));
        skipGO.transform.SetParent(panelGO.transform, false);
        var skipRT = skipGO.GetComponent<RectTransform>();
        skipRT.anchorMin = skipRT.anchorMax = new Vector2(1f, 0f);
        skipRT.pivot = new Vector2(1f, 0f);
        skipRT.anchoredPosition = new Vector2(-36f, 28f);
        skipRT.sizeDelta = new Vector2(210f, 44f);

        introSkipGroup = skipGO.GetComponent<CanvasGroup>();
        introSkipGroup.alpha = 0f;

        var skipBg = skipGO.GetComponent<Image>();
        skipBg.sprite = spritePanel;
        skipBg.type = Image.Type.Sliced;
        skipBg.color = new Color(0.06f, 0.065f, 0.10f, 0.72f);

        var skipBorder = CreateBorderOverlay(skipRT, new Color(0.84f, 0.69f, 0.35f, 0.55f));
        introSkipLabel = CreateText("Label", skipRT, "SKIP  [SPACE]", 17, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        StretchFull(introSkipLabel.rectTransform);

        var skipBtn = skipGO.GetComponent<Button>();
        skipBtn.transition = Selectable.Transition.None;
        skipBtn.onClick.AddListener(() =>
        {
            if (CurrentView == MenuView.IntroVideo && introElapsed >= 0.35f)
            {
                PlayClickSound();
                FinishIntroVideo();
            }
        });

        var fx = skipGO.AddComponent<MenuButtonFX>();
        fx.Init(this, skipBg, skipBorder, introSkipLabel,
            new Color(0.06f, 0.065f, 0.10f, 0.72f),
            ColButtonHover,
            new Color(0.84f, 0.69f, 0.35f, 0.55f),
            ColBorderGold,
            ColTextPrimary,
            ColTextGold,
            hoverScale: 1.04f);

        SetGroupInstant(introVideoGroup, false);
    }

    bool TryStartIntroVideo(bool continueSaved)
    {
        introContinueSaved = continueSaved;

        VideoClip clip = null;
        string fallbackUrl = null;

#if UNITY_WEBGL && !UNITY_EDITOR
        // WebGL has no VideoClip decoder: clips imported into the project cannot be
        // played at all, and Resources.Load happily returns one, which is how this ends
        // up as a black screen rather than an error. The browser can only stream a URL,
        // and File.Exists cannot be used to check for it either.
        fallbackUrl = Application.streamingAssetsPath + "/IntroCutscene.mp4";
#else
        clip = introVideoClip != null ? introVideoClip : Resources.Load<VideoClip>("Video/IntroCutscene");

        if (clip == null)
        {
            string streamingPath = Path.Combine(Application.streamingAssetsPath, "IntroCutscene.mp4");
            if (File.Exists(streamingPath))
            {
                fallbackUrl = new Uri(streamingPath).AbsoluteUri;
            }
#if UNITY_EDITOR
            else
            {
                string editorPath = Path.Combine(Application.dataPath, "Resources/Video/IntroCutscene.mp4");
                if (File.Exists(editorPath))
                    fallbackUrl = new Uri(editorPath).AbsoluteUri;
            }
#endif
        }
#endif

        if (clip == null && string.IsNullOrEmpty(fallbackUrl))
        {
            Debug.LogWarning("[GameMenuUI] Intro cutscene video not found at Resources/Video/IntroCutscene.mp4; starting Arena directly.");
            return false;
        }

        EnsureIntroVideoPlayer();

        introVideoPrepared = false;
        introFinishing = false;
        introElapsed = 0f;

        if (introRawImage != null)
        {
            introRawImage.texture = null;
            introRawImage.color = Color.clear;
        }
        if (introSkipGroup != null) introSkipGroup.alpha = 0f;

        introVideoPlayer.Stop();
        if (clip != null)
        {
            introVideoPlayer.source = VideoSource.VideoClip;
            introVideoPlayer.clip = clip;
            if (clip.audioTrackCount > 0)
            {
                introVideoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
                introVideoPlayer.EnableAudioTrack(0, true);
                introVideoPlayer.SetTargetAudioSource(0, introAudioSource);
            }
        }
        else
        {
            introVideoPlayer.source = VideoSource.Url;
            introVideoPlayer.url = fallbackUrl;
            introVideoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
            introVideoPlayer.controlledAudioTrackCount = 1;
            introVideoPlayer.EnableAudioTrack(0, true);
            introVideoPlayer.SetTargetAudioSource(0, introAudioSource);
        }

        introAudioSource.volume = 1f; // AudioListener.volume handles Master Volume

        OpenView(MenuView.IntroVideo);
        introVideoPlayer.Prepare();
        return true;
    }

    void EnsureIntroVideoPlayer()
    {
        if (introVideoPlayer != null) return;

        var vpGO = new GameObject("IntroVideoPlayer");
        vpGO.transform.SetParent(transform, false);

        introAudioSource = vpGO.AddComponent<AudioSource>();
        introAudioSource.playOnAwake = false;
        introAudioSource.loop = false;
        introAudioSource.spatialBlend = 0f;
        introAudioSource.ignoreListenerPause = true;

        introVideoPlayer = vpGO.AddComponent<VideoPlayer>();
        introVideoPlayer.playOnAwake = false;
        introVideoPlayer.isLooping = false;
        introVideoPlayer.waitForFirstFrame = true;
        introVideoPlayer.skipOnDrop = true;
        introVideoPlayer.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
        introVideoPlayer.renderMode = VideoRenderMode.APIOnly;
        introVideoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;

        introVideoPlayer.prepareCompleted += OnIntroPrepared;
        introVideoPlayer.loopPointReached += OnIntroLoopPointReached;
        introVideoPlayer.errorReceived += OnIntroError;
    }

    void CleanupIntroVideoPlayer()
    {
        if (introVideoPlayer == null) return;
        introVideoPlayer.prepareCompleted -= OnIntroPrepared;
        introVideoPlayer.loopPointReached -= OnIntroLoopPointReached;
        introVideoPlayer.errorReceived -= OnIntroError;
        introVideoPlayer.Stop();
    }

    void OnIntroPrepared(VideoPlayer vp)
    {
        if (CurrentView != MenuView.IntroVideo || introFinishing) return;
        introVideoPrepared = true;
        if (vp.width > 0 && vp.height > 0 && introAspectFitter != null)
        {
            introAspectFitter.aspectRatio = vp.width / (float)vp.height;
        }
        vp.Play();
    }

    void OnIntroLoopPointReached(VideoPlayer vp)
    {
        if (CurrentView == MenuView.IntroVideo)
            FinishIntroVideo();
    }

    void OnIntroError(VideoPlayer vp, string message)
    {
        Debug.LogWarning($"[GameMenuUI] Intro video playback error: {message}");
        if (CurrentView == MenuView.IntroVideo)
            FinishIntroVideo();
    }

    void TickIntroVideo(float udt)
    {
        introElapsed += udt;

        if (introVideoPlayer != null && introVideoPlayer.texture != null && introRawImage != null)
        {
            if (introRawImage.texture != introVideoPlayer.texture)
                introRawImage.texture = introVideoPlayer.texture;
            if (introRawImage.color.a < 0.99f)
                introRawImage.color = Color.white;

            if (introAspectFitter != null && introVideoPlayer.texture.height > 0)
            {
                float ratio = introVideoPlayer.texture.width / (float)introVideoPlayer.texture.height;
                if (!Mathf.Approximately(introAspectFitter.aspectRatio, ratio))
                    introAspectFitter.aspectRatio = ratio;
            }
        }

        // Gently reveal the Skip prompt after a brief moment
        if (introSkipGroup != null)
        {
            float skipTarget = introElapsed >= 0.65f ? 0.85f : 0f;
            introSkipGroup.alpha = Mathf.MoveTowards(introSkipGroup.alpha, skipTarget, udt * 2.5f);
            introSkipGroup.interactable = introSkipGroup.alpha > 0.3f;
            introSkipGroup.blocksRaycasts = introSkipGroup.alpha > 0.3f;
        }

        if (introSkipLabel != null)
        {
            string expected = GameSettings.PreferControllerPrompts ? "SKIP  [A / START]" : "SKIP  [SPACE]";
            if (introSkipLabel.text != expected) introSkipLabel.text = expected;
        }

        // Allow skipping with keyboard/gamepad after a short grace period so clicking Start doesn't auto-skip
        if (introElapsed >= 0.35f)
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            bool skipPressed =
                (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) ||
                (gp != null && (gp.buttonSouth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame || gp.startButton.wasPressedThisFrame));

            if (skipPressed)
            {
                PlayClickSound();
                FinishIntroVideo();
                return;
            }
        }

        // Failsafe in case video preparation stalls on an unsupported platform
        if (!introVideoPrepared && introElapsed > 5.0f)
        {
            Debug.LogWarning("[GameMenuUI] Intro video prepare timed out; proceeding to Arena.");
            FinishIntroVideo();
        }
    }

    void FinishIntroVideo()
    {
        if (introFinishing) return;
        introFinishing = true;

        if (introVideoPlayer != null) introVideoPlayer.Stop();
        if (introAudioSource != null) introAudioSource.Stop();
        if (introRawImage != null)
        {
            introRawImage.texture = null;
            introRawImage.color = Color.clear;
        }

        GameSaveData.MarkIntroWatched();
        StartRunFromFreshScene(continueSaved: introContinueSaved, instantTransition: false);
    }

    // ---------- MAIN MENU ----------

    void BuildMainMenuPanel(Transform root)
    {
        var panelGO = new GameObject("MainMenuPanel", typeof(RectTransform), typeof(CanvasGroup));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        mainMenuGroup = panelGO.GetComponent<CanvasGroup>();

        // Centered vertical stack container
        var stackGO = new GameObject("MainStack", typeof(RectTransform), typeof(VerticalLayoutGroup));
        stackGO.transform.SetParent(panelGO.transform, false);
        var stackRT = stackGO.GetComponent<RectTransform>();
        stackRT.anchorMin = stackRT.anchorMax = new Vector2(0.5f, 0.52f);
        stackRT.pivot = new Vector2(0.5f, 0.5f);
        stackRT.sizeDelta = new Vector2(760f, 760f);

        var vlg = stackGO.GetComponent<VerticalLayoutGroup>();
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = false;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;
        vlg.spacing = 16f;

        // Eyebrow
        var eyebrow = CreateText("Eyebrow", stackRT, "—  SHADOW ARENA  —", 22, GameFonts.Heading, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
        eyebrow.rectTransform.sizeDelta = new Vector2(640f, 34f);

        // Main Title
        var title = CreateText("Title", stackRT, "FORGOTTEN KING", 86, titleFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        title.rectTransform.sizeDelta = new Vector2(920f, 108f);

        // Ornamental Divider
        CreateDivider("TitleDivider", stackRT, 540f, 6f, ColBorderGold);

        // Spacer
        CreateSpacer("Spacer1", stackRT, 10f);

        // Save status badge (shown only on 2nd+ time when HasSave is true)
        mainSaveBadgeText = CreateText("SaveBadge", stackRT, "", 20, bodyFont, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
        mainSaveBadgeText.rectTransform.sizeDelta = new Vector2(620f, 32f);

        // First-time button: START GAME
        mainStartFirstTimeBtn = CreateMenuButton("StartGameBtn", stackRT, "START GAME", 430f, 70f, ButtonStyle.Primary, OnClickStartFirstTime);

        // Returning-player buttons: CONTINUE GAME + START NEW GAME
        mainContinueBtn = CreateMenuButton("ContinueGameBtn", stackRT, "CONTINUE GAME", 430f, 70f, ButtonStyle.Primary, OnClickContinueGame, out mainContinueSubText);
        mainNewGameBtn = CreateMenuButton("StartNewGameBtn", stackRT, "START NEW GAME", 430f, 62f, ButtonStyle.Secondary, OnClickStartNewGame);

        // Common buttons
        mainSettingsBtn = CreateMenuButton("SettingsBtn", stackRT, "SETTINGS", 430f, 62f, ButtonStyle.Secondary, () => OnClickOpenSettings(MenuView.MainMenu));
        mainQuitBtn = CreateMenuButton("QuitBtn", stackRT, "QUIT", 430f, 58f, ButtonStyle.Subtle, OnClickQuit);

        // Bottom controls hint
        mainFooterHintText = CreateText("FooterHint", panelGO.transform as RectTransform,
            "Mouse / Arrows: Navigate   •   Enter: Select", 18, bodyFont, TextAnchor.MiddleCenter, ColTextMuted, FontStyle.Normal);
        var hintRT = mainFooterHintText.rectTransform;
        hintRT.anchorMin = new Vector2(0.5f, 0f);
        hintRT.anchorMax = new Vector2(0.5f, 0f);
        hintRT.pivot = new Vector2(0.5f, 0f);
        hintRT.anchoredPosition = new Vector2(0f, 34f);
        hintRT.sizeDelta = new Vector2(900f, 32f);
    }

    // ---------- PAUSE MENU ----------

    void BuildPausePanel(Transform root)
    {
        var panelGO = new GameObject("PausePanel", typeof(RectTransform), typeof(CanvasGroup));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        pauseGroup = panelGO.GetComponent<CanvasGroup>();

        var box = CreateFramedCard("PauseCard", panelGO.transform, new Vector2(560f, 530f), ColObsidianPanel, ColBorderGold);
        var vlg = box.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(40, 40, 42, 42);
        vlg.spacing = 16f;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = false;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;

        var title = CreateText("PauseTitle", box, "PAUSED", 56, titleFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        title.rectTransform.sizeDelta = new Vector2(460f, 68f);

        CreateDivider("PauseDivider", box, 340f, 5f, ColBorderGold);

        pauseStatsText = CreateText("PauseStats", box, "ROUND 1   •   0 ENEMIES SLAIN", 20, bodyFont, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
        pauseStatsText.rectTransform.sizeDelta = new Vector2(460f, 32f);

        CreateSpacer("PauseSpacer", box, 6f);

        pauseResumeBtn = CreateMenuButton("ResumeBtn", box, "RESUME", 380f, 60f, ButtonStyle.Primary, () => { PlayClickSound(); ResumeGameplay(); });
        CreateMenuButton("PauseRetryBtn", box, "RETRY", 380f, 56f, ButtonStyle.Secondary, OnClickRetry);
        CreateMenuButton("PauseSettingsBtn", box, "SETTINGS", 380f, 56f, ButtonStyle.Secondary, () => OnClickOpenSettings(MenuView.Pause));
        CreateMenuButton("PauseMainMenuBtn", box, "MAIN MENU", 380f, 54f, ButtonStyle.Subtle, OnClickReturnToMainMenu);
    }

    // ---------- DEATH / VICTORY SCREEN ----------

    void BuildEndScreenPanel(Transform root)
    {
        var panelGO = new GameObject("EndScreenPanel", typeof(RectTransform), typeof(CanvasGroup));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        endScreenGroup = panelGO.GetComponent<CanvasGroup>();

        var stackGO = new GameObject("EndStack", typeof(RectTransform), typeof(VerticalLayoutGroup));
        stackGO.transform.SetParent(panelGO.transform, false);
        var stackRT = stackGO.GetComponent<RectTransform>();
        stackRT.anchorMin = stackRT.anchorMax = new Vector2(0.5f, 0.52f);
        stackRT.pivot = new Vector2(0.5f, 0.5f);
        stackRT.sizeDelta = new Vector2(780f, 620f);

        var vlg = stackGO.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 16f;
        vlg.childAlignment = TextAnchor.MiddleCenter;
        vlg.childControlWidth = false;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;

        endTitleText = CreateText("EndTitle", stackRT, "YOU DIED", 92, titleFont, TextAnchor.MiddleCenter, ColTextCrimson, FontStyle.Bold);
        endTitleText.rectTransform.sizeDelta = new Vector2(820f, 114f);

        endDividerImage = CreateDivider("EndDivider", stackRT, 520f, 6f, ColBorderCrimson);

        endStatsText = CreateText("EndStats", stackRT, "ROUND REACHED: 1   •   ENEMIES SLAIN: 0", 26, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        endStatsText.rectTransform.sizeDelta = new Vector2(760f, 40f);

        endBestText = CreateText("EndBest", stackRT, "BEST RECORD: ROUND 1", 19, bodyFont, TextAnchor.MiddleCenter, ColTextMuted, FontStyle.Normal);
        endBestText.rectTransform.sizeDelta = new Vector2(760f, 30f);

        CreateSpacer("EndSpacer", stackRT, 14f);

        endRetryBtn = CreateMenuButton("RetryBtn", stackRT, "RETRY", 420f, 72f, ButtonStyle.Danger, OnClickRetry, out _, out endRetryBtnLabel);
        endSettingsBtn = CreateMenuButton("EndSettingsBtn", stackRT, "SETTINGS", 420f, 58f, ButtonStyle.Secondary, () => OnClickOpenSettings(CurrentView));
        endMainMenuBtn = CreateMenuButton("EndMainMenuBtn", stackRT, "MAIN MENU", 420f, 58f, ButtonStyle.Subtle, OnClickReturnToMainMenu);
    }

    // ---------- SETTINGS PANEL ----------

    void BuildSettingsPanel(Transform root)
    {
        var panelGO = new GameObject("SettingsPanel", typeof(RectTransform), typeof(CanvasGroup));
        panelGO.transform.SetParent(root, false);
        StretchFull(panelGO.GetComponent<RectTransform>());
        settingsGroup = panelGO.GetComponent<CanvasGroup>();

        var card = CreateFramedCard("SettingsCard", panelGO.transform, new Vector2(1160f, 860f), ColObsidianPanel, ColBorderGold);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(46, 46, 30, 28);
        vlg.spacing = 12f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Title
        var title = CreateText("SettingsTitle", card, "SETTINGS", 46, titleFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        title.rectTransform.sizeDelta = new Vector2(0f, 54f);
        CreateDivider("SettingsDivider", card, 480f, 4f, ColBorderGold);

        // ---- SECTION 1: AUDIO / VOLUME ----
        var volHeader = CreateText("VolumeHeader", card, "AUDIO  •  VOLUME", 19, bodyFont, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);
        volHeader.rectTransform.sizeDelta = new Vector2(0f, 28f);

        CreateVolumeRow(card, "Master Volume", out masterSlider, out masterPercentText, val =>
        {
            if (suppressSliderCallbacks) return;
            GameSettings.MasterVolume = val;
            if (masterPercentText != null) masterPercentText.text = Mathf.RoundToInt(val * 100f) + "%";
            PlaySliderTick();
        });

        CreateVolumeRow(card, "Sound Effects (SFX)", out sfxSlider, out sfxPercentText, val =>
        {
            if (suppressSliderCallbacks) return;
            GameSettings.SfxVolume = val;
            if (sfxPercentText != null) sfxPercentText.text = Mathf.RoundToInt(val * 100f) + "%";
            PlaySliderTick();
        });

        CreateVolumeRow(card, "Menu & UI Audio", out uiSlider, out uiPercentText, val =>
        {
            if (suppressSliderCallbacks) return;
            GameSettings.UiVolume = val;
            if (uiPercentText != null) uiPercentText.text = Mathf.RoundToInt(val * 100f) + "%";
            PlaySliderTick();
        });

        CreateVolumeRow(card, "Enemy Finish Difficulty", out difficultySlider, out difficultyLabelText, val =>
        {
            if (suppressSliderCallbacks) return;
            float snapped = Mathf.Round(Mathf.Lerp(0.5f, 3.0f, val) * 10f) / 10f;
            GameSettings.EnemyDifficulty = snapped;
            if (difficultyLabelText != null) difficultyLabelText.text = GameSettings.GetDifficultyLabel(snapped);
            PlaySliderTick();
        });
        if (difficultyLabelText != null)
        {
            difficultyLabelText.fontSize = 15;
            difficultyLabelText.rectTransform.sizeDelta = new Vector2(165f, 38f);
        }

        CreateDivider("MidDivider", card, 960f, 3f, ColBorderMuted);

        // ---- SECTION 2: CONTROLS (KEYBOARD & CONTROLLER) ----
        var ctrlHeaderRow = new GameObject("ControlsHeaderRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        ctrlHeaderRow.transform.SetParent(card, false);
        ctrlHeaderRow.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 48f);
        var ctrlHLG = ctrlHeaderRow.GetComponent<HorizontalLayoutGroup>();
        ctrlHLG.spacing = 12f;
        ctrlHLG.childAlignment = TextAnchor.MiddleLeft;
        ctrlHLG.childControlWidth = false;
        ctrlHLG.childControlHeight = false;
        ctrlHLG.childForceExpandWidth = false;
        ctrlHLG.childForceExpandHeight = false;

        var ctrlTitle = CreateText("CtrlTitle", ctrlHeaderRow.transform as RectTransform, "CONTROLS", 19, bodyFont, TextAnchor.MiddleLeft, ColTextGold, FontStyle.Bold);
        ctrlTitle.rectTransform.sizeDelta = new Vector2(118f, 44f);

        tabKeyboardBtn = CreateTabButton("TabKeyboard", ctrlHeaderRow.transform, "KEYBOARD & MOUSE", 214f, 44f,
            out tabKeyboardLabel, out tabKeyboardUnderline, () =>
            {
                PlayClickSound();
                CancelRebind(silent: true);
                showingControllerTab = false;
                RefreshSettingsPanel();
            });

        tabControllerBtn = CreateTabButton("TabController", ctrlHeaderRow.transform, "CONTROLLER", 172f, 44f,
            out tabControllerLabel, out tabControllerUnderline, () =>
            {
                PlayClickSound();
                CancelRebind(silent: true);
                showingControllerTab = true;
                RefreshSettingsPanel();
            });

        // Flexible spacer
        var flex = new GameObject("Flex", typeof(RectTransform), typeof(LayoutElement));
        flex.transform.SetParent(ctrlHeaderRow.transform, false);
        flex.GetComponent<LayoutElement>().flexibleWidth = 1f;

        // Active Input Prompt Mode cycle button
        deviceModeCycleBtn = CreateCompactButton("DeviceModeBtn", ctrlHeaderRow.transform, "PROMPTS: AUTO", 214f, 38f, out deviceModeCycleText, () =>
        {
            PlayClickSound();
            int next = ((int)GameSettings.DeviceMode + 1) % 3;
            GameSettings.DeviceMode = (InputDeviceMode)next;
            if (GameSettings.DeviceMode == InputDeviceMode.Controller) showingControllerTab = true;
            else if (GameSettings.DeviceMode == InputDeviceMode.KeyboardMouse) showingControllerTab = false;
            RefreshSettingsPanel();
        });

        // Controller connection indicator
        controllerStatusText = CreateText("ControllerStatus", ctrlHeaderRow.transform as RectTransform,
            "○ NO CONTROLLER DETECTED", 14, bodyFont, TextAnchor.MiddleRight, ColTextMuted, FontStyle.Bold);
        controllerStatusText.rectTransform.sizeDelta = new Vector2(230f, 38f);

        // Two-column bindings grid (all 10 actions visible at once, zero scrolling needed!)
        var columnsGO = new GameObject("BindingsColumns", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        columnsGO.transform.SetParent(card, false);
        columnsGO.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 290f);
        var colsHLG = columnsGO.GetComponent<HorizontalLayoutGroup>();
        colsHLG.spacing = 28f;
        colsHLG.childControlWidth = true;
        colsHLG.childControlHeight = true;
        colsHLG.childForceExpandWidth = true;
        colsHLG.childForceExpandHeight = true;

        var leftCol = CreateColumnContainer("LeftBindings", columnsGO.transform);
        var rightCol = CreateColumnContainer("RightBindings", columnsGO.transform);

        var actions = GameSettings.AllActions;
        int split = (actions.Length + 1) / 2;
        for (int i = 0; i < actions.Length; i++)
        {
            var parentCol = i < split ? leftCol : rightCol;
            CreateBindingRow(parentCol, actions[i]);
        }

        // Rebind guidance / status banner
        rebindStatusText = CreateText("RebindStatus", card, "", 18, bodyFont, TextAnchor.MiddleCenter, ColTextMuted, FontStyle.Normal);
        rebindStatusText.rectTransform.sizeDelta = new Vector2(0f, 34f);

        // Footer buttons
        var footerGO = new GameObject("SettingsFooter", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        footerGO.transform.SetParent(card, false);
        footerGO.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 60f);
        var footHLG = footerGO.GetComponent<HorizontalLayoutGroup>();
        footHLG.spacing = 24f;
        footHLG.childAlignment = TextAnchor.MiddleCenter;
        footHLG.childControlWidth = false;
        footHLG.childControlHeight = false;
        footHLG.childForceExpandWidth = false;
        footHLG.childForceExpandHeight = false;

        settingsResetBtn = CreateMenuButton("ResetDefaultsBtn", footerGO.transform, "RESET DEFAULTS", 290f, 54f, ButtonStyle.Subtle, () =>
        {
            PlayClickSound();
            CancelRebind(silent: true);
            GameSettings.ResetAllDefaults();
            RefreshSettingsPanel();
        });

        settingsBackBtn = CreateMenuButton("SettingsBackBtn", footerGO.transform, "BACK", 290f, 54f, ButtonStyle.Primary, () =>
        {
            PlayBackSound();
            CloseSettings();
        });
    }

    // ---------- IN-GAME SUBTLE MENU HINT BUTTON ----------

    void BuildHudCornerMenuButton(Transform root)
    {
        var go = new GameObject("HudMenuHint", typeof(RectTransform), typeof(CanvasGroup), typeof(Image), typeof(Button));
        go.transform.SetParent(root, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-28f, 24f);
        rt.sizeDelta = new Vector2(176f, 40f);

        hudMenuHintGroup = go.GetComponent<CanvasGroup>();
        var img = go.GetComponent<Image>();
        img.sprite = spritePanel;
        img.type = Image.Type.Sliced;
        img.color = new Color(0.06f, 0.065f, 0.10f, 0.62f);

        var border = CreateBorderOverlay(rt, new Color(0.84f, 0.69f, 0.35f, 0.38f));

        hudMenuHintText = CreateText("Label", rt, "[ESC]  MENU", 16, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        StretchFull(hudMenuHintText.rectTransform);

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.onClick.AddListener(() =>
        {
            if (CurrentView == MenuView.None && (playerCombat == null || !playerCombat.IsDead))
            {
                PlayClickSound();
                OpenView(MenuView.Pause);
            }
        });

        var fx = go.AddComponent<MenuButtonFX>();
        fx.Init(this, img, border, hudMenuHintText,
            new Color(0.06f, 0.065f, 0.10f, 0.62f),
            new Color(0.16f, 0.14f, 0.12f, 0.90f),
            new Color(0.84f, 0.69f, 0.35f, 0.38f),
            ColBorderGold,
            new Color(0.85f, 0.85f, 0.88f, 0.85f),
            ColTextGold,
            hoverScale: 1.04f);
    }

    // ==================== UI WIDGET FACTORIES ====================

    RectTransform CreateColumnContainer(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
        go.transform.SetParent(parent, false);
        var vlg = go.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 8f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        return go.GetComponent<RectTransform>();
    }

    void CreateVolumeRow(Transform parent, string label, out Slider slider, out Text percentText, Action<float> onChanged)
    {
        var rowGO = new GameObject("VolRow_" + label, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        rowGO.transform.SetParent(parent, false);
        rowGO.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 40f);
        var hlg = rowGO.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 18f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        var lbl = CreateText("Label", rowGO.transform as RectTransform, label, 21, bodyFont, TextAnchor.MiddleLeft, ColTextPrimary, FontStyle.Normal);
        lbl.rectTransform.sizeDelta = new Vector2(250f, 36f);

        // Slider root
        var sliderGO = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
        sliderGO.transform.SetParent(rowGO.transform, false);
        var sliderRT = sliderGO.GetComponent<RectTransform>();
        sliderRT.sizeDelta = new Vector2(690f, 32f);

        // Track background
        var bgGO = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bgGO.transform.SetParent(sliderRT, false);
        var bgRT = bgGO.GetComponent<RectTransform>();
        bgRT.anchorMin = new Vector2(0f, 0.5f);
        bgRT.anchorMax = new Vector2(1f, 0.5f);
        bgRT.sizeDelta = new Vector2(0f, 10f);
        var bgImg = bgGO.GetComponent<Image>();
        bgImg.sprite = spriteSliderTrack;
        bgImg.type = Image.Type.Sliced;
        bgImg.color = new Color(0.16f, 0.17f, 0.24f, 0.95f);

        // Fill area
        var fillArea = new GameObject("FillArea", typeof(RectTransform));
        fillArea.transform.SetParent(sliderRT, false);
        var faRT = fillArea.GetComponent<RectTransform>();
        faRT.anchorMin = new Vector2(0f, 0.5f);
        faRT.anchorMax = new Vector2(1f, 0.5f);
        faRT.offsetMin = new Vector2(2f, -5f);
        faRT.offsetMax = new Vector2(-2f, 5f);

        var fillGO = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGO.transform.SetParent(faRT, false);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = Vector2.one;
        fillRT.sizeDelta = Vector2.zero;
        var fillImg = fillGO.GetComponent<Image>();
        fillImg.sprite = spriteSliderTrack;
        fillImg.type = Image.Type.Sliced;
        fillImg.color = ColBorderGold;

        // Handle slide area
        var handleArea = new GameObject("HandleSlideArea", typeof(RectTransform));
        handleArea.transform.SetParent(sliderRT, false);
        var haRT = handleArea.GetComponent<RectTransform>();
        haRT.anchorMin = Vector2.zero;
        haRT.anchorMax = Vector2.one;
        haRT.offsetMin = new Vector2(10f, 0f);
        haRT.offsetMax = new Vector2(-10f, 0f);

        var handleGO = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handleGO.transform.SetParent(haRT, false);
        var handleRT = handleGO.GetComponent<RectTransform>();
        handleRT.sizeDelta = new Vector2(24f, 24f);
        var handleImg = handleGO.GetComponent<Image>();
        handleImg.sprite = spriteSliderKnob;
        handleImg.color = ColTextPrimary;

        slider = sliderGO.GetComponent<Slider>();
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.fillRect = fillRT;
        slider.handleRect = handleRT;
        slider.targetGraphic = handleImg;
        var cb = slider.colors;
        cb.normalColor = ColTextPrimary;
        cb.highlightedColor = ColTextGold;
        cb.selectedColor = ColTextCyan;
        cb.pressedColor = ColTextGold;
        slider.colors = cb;
        slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));

        percentText = CreateText("Percent", rowGO.transform as RectTransform, "100%", 20, bodyFont, TextAnchor.MiddleRight, ColTextGold, FontStyle.Bold);
        percentText.rectTransform.sizeDelta = new Vector2(72f, 36f);
    }

    void CreateBindingRow(RectTransform parent, GameAction action)
    {
        var rowGO = new GameObject("BindRow_" + action, typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
        rowGO.transform.SetParent(parent, false);
        rowGO.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 50f);

        var rowBg = rowGO.GetComponent<Image>();
        rowBg.color = new Color(0.08f, 0.085f, 0.13f, 0.55f);
        rowBg.raycastTarget = false;

        var hlg = rowGO.GetComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(14, 10, 5, 5);
        hlg.spacing = 8f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        var actText = CreateText("Action", rowGO.transform as RectTransform, GameSettings.GetActionLabel(action),
            18, bodyFont, TextAnchor.MiddleLeft, ColTextPrimary, FontStyle.Normal);
        actText.rectTransform.sizeDelta = new Vector2(205f, 38f);

        var flex = new GameObject("Flex", typeof(RectTransform), typeof(LayoutElement));
        flex.transform.SetParent(rowGO.transform, false);
        flex.GetComponent<LayoutElement>().flexibleWidth = 1f;

        // Previous step button (shown on Controller tab so bindings can be changed even without gamepad plugged in)
        var prevBtn = CreateCompactButton("Prev", rowGO.transform, "<", 30f, 36f, out _, () => StepControllerBinding(action, -1));

        // Main binding display / rebind trigger button
        var btnGO = new GameObject("BindBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGO.transform.SetParent(rowGO.transform, false);
        var btnRT = btnGO.GetComponent<RectTransform>();
        btnRT.sizeDelta = new Vector2(180f, 38f);

        var btnImg = btnGO.GetComponent<Image>();
        btnImg.sprite = spritePanel;
        btnImg.type = Image.Type.Sliced;
        btnImg.color = ColButtonIdle;

        var btnBorder = CreateBorderOverlay(btnRT, ColBorderMuted);

        var btnLabel = CreateText("BindLabel", btnRT, "", 16, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        StretchFull(btnLabel.rectTransform);

        var btn = btnGO.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => BeginRebind(action));

        var fx = btnGO.AddComponent<MenuButtonFX>();
        fx.Init(this, btnImg, btnBorder, btnLabel, ColButtonIdle, ColButtonHover, ColBorderMuted, ColBorderGold, ColTextPrimary, ColTextGold, hoverScale: 1.03f);

        // Next step button (shown on Controller tab)
        var nextBtn = CreateCompactButton("Next", rowGO.transform, ">", 30f, 36f, out _, () => StepControllerBinding(action, 1));

        bindingRows[action] = new BindingRowUI
        {
            actionLabel = actText,
            bindButton = btn,
            bindBg = btnImg,
            bindBorder = btnBorder,
            bindLabel = btnLabel,
            prevStepBtn = prevBtn,
            nextStepBtn = nextBtn
        };
    }

    Button CreateTabButton(string name, Transform parent, string label, float width, float height,
        out Text textComp, out Image underlineImg, Action onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(width, height);

        var bg = go.GetComponent<Image>();
        bg.sprite = spritePanel;
        bg.type = Image.Type.Sliced;
        bg.color = ColButtonIdle;

        var border = CreateBorderOverlay(rt, ColBorderMuted);

        textComp = CreateText("Label", rt, label, 17, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        StretchFull(textComp.rectTransform);

        var ulGO = new GameObject("Underline", typeof(RectTransform), typeof(Image));
        ulGO.transform.SetParent(rt, false);
        var ulRT = ulGO.GetComponent<RectTransform>();
        ulRT.anchorMin = new Vector2(0.08f, 0f);
        ulRT.anchorMax = new Vector2(0.92f, 0f);
        ulRT.pivot = new Vector2(0.5f, 0f);
        ulRT.anchoredPosition = new Vector2(0f, 2f);
        ulRT.sizeDelta = new Vector2(0f, 3f);
        underlineImg = ulGO.GetComponent<Image>();
        underlineImg.color = ColBorderGold;
        underlineImg.raycastTarget = false;

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => onClick?.Invoke());

        var fx = go.AddComponent<MenuButtonFX>();
        fx.Init(this, bg, border, null, ColButtonIdle, ColButtonHover, ColBorderMuted, ColBorderGold, ColTextPrimary, ColTextGold, hoverScale: 1.02f);

        return btn;
    }

    Button CreateCompactButton(string name, Transform parent, string label, float width, float height, out Text textComp, Action onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(width, height);

        var bg = go.GetComponent<Image>();
        bg.sprite = spritePanel;
        bg.type = Image.Type.Sliced;
        bg.color = ColButtonIdle;

        var border = CreateBorderOverlay(rt, ColBorderMuted);

        textComp = CreateText("Label", rt, label, 15, bodyFont, TextAnchor.MiddleCenter, ColTextPrimary, FontStyle.Bold);
        StretchFull(textComp.rectTransform);

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => onClick?.Invoke());

        var fx = go.AddComponent<MenuButtonFX>();
        fx.Init(this, bg, border, textComp, ColButtonIdle, ColButtonHover, ColBorderMuted, ColBorderGold, ColTextPrimary, ColTextGold, hoverScale: 1.04f);
        return btn;
    }

    enum ButtonStyle { Primary, Secondary, Subtle, Danger }

    Button CreateMenuButton(string name, Transform parent, string label, float width, float height, ButtonStyle style, Action onClick)
    {
        return CreateMenuButton(name, parent, label, width, height, style, onClick, out _, out _);
    }

    Button CreateMenuButton(string name, Transform parent, string label, float width, float height, ButtonStyle style, Action onClick, out Text subBadgeText)
    {
        return CreateMenuButton(name, parent, label, width, height, style, onClick, out subBadgeText, out _);
    }

    Button CreateMenuButton(string name, Transform parent, string label, float width, float height, ButtonStyle style, Action onClick,
        out Text subBadgeText, out Text mainLabelText)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(width, height);

        Color bgIdle, bgHover, borderIdle, borderHover, txtIdle, txtHover;
        switch (style)
        {
            case ButtonStyle.Primary:
                bgIdle = ColButtonPrimary;
                bgHover = ColButtonPrimaryH;
                borderIdle = ColBorderGold;
                borderHover = new Color(1f, 0.88f, 0.55f, 1f);
                txtIdle = ColTextPrimary;
                txtHover = new Color(1f, 0.96f, 0.84f, 1f);
                break;
            case ButtonStyle.Danger:
                bgIdle = ColButtonDanger;
                bgHover = ColButtonDangerH;
                borderIdle = ColBorderCrimson;
                borderHover = new Color(1f, 0.48f, 0.42f, 1f);
                txtIdle = ColTextPrimary;
                txtHover = Color.white;
                break;
            case ButtonStyle.Subtle:
                bgIdle = new Color(0.07f, 0.075f, 0.115f, 0.78f);
                bgHover = ColButtonHover;
                borderIdle = new Color(0.45f, 0.45f, 0.50f, 0.35f);
                borderHover = ColBorderGold;
                txtIdle = ColTextMuted;
                txtHover = ColTextPrimary;
                break;
            default:
                bgIdle = ColButtonIdle;
                bgHover = ColButtonHover;
                borderIdle = ColBorderMuted;
                borderHover = ColBorderGold;
                txtIdle = ColTextPrimary;
                txtHover = ColTextGold;
                break;
        }

        var bg = go.GetComponent<Image>();
        bg.sprite = spritePanel;
        bg.type = Image.Type.Sliced;
        bg.color = bgIdle;

        var border = CreateBorderOverlay(rt, borderIdle);

        int fontSize = height >= 68f ? 28 : 23;
        // Button labels sit well under headline size, where the display face turns to
        // mush, so they take the heading face instead.
        // The badge and the label used to share the whole button rect - one centred, one
        // right-aligned - so a long label ran straight under the badge. They now each own
        // a slice of the width: the label keeps the left, the badge the right. Whatever
        // either says, there is no overlap, and both stay inside the button.
        const float BadgeWidth = 104f;

        mainLabelText = CreateText("Label", rt, label, fontSize, GameFonts.ForSize(fontSize),
                                   TextAnchor.MiddleCenter, txtIdle, FontStyle.Bold);
        var labRT = mainLabelText.rectTransform;
        labRT.anchorMin = Vector2.zero;
        labRT.anchorMax = Vector2.one;
        labRT.offsetMin = new Vector2(14f, 0f);
        labRT.offsetMax = new Vector2(-BadgeWidth, 0f);

        subBadgeText = CreateText("SubBadge", rt, "", 14, GameFonts.Label, TextAnchor.MiddleRight, ColTextGold, FontStyle.Normal);
        var subRT = subBadgeText.rectTransform;
        subRT.anchorMin = new Vector2(1f, 0f);
        subRT.anchorMax = new Vector2(1f, 1f);
        subRT.pivot = new Vector2(1f, 0.5f);
        subRT.sizeDelta = new Vector2(BadgeWidth - 16f, 0f);
        subRT.anchoredPosition = new Vector2(-14f, 0f);

        var btn = go.GetComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(() => onClick?.Invoke());

        var fx = go.AddComponent<MenuButtonFX>();
        fx.Init(this, bg, border, mainLabelText, bgIdle, bgHover, borderIdle, borderHover, txtIdle, txtHover, hoverScale: 1.035f);

        return btn;
    }

    RectTransform CreateFramedCard(string name, Transform parent, Vector2 size, Color bgColor, Color borderColor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = size;

        var bg = go.GetComponent<Image>();
        bg.sprite = spritePanel;
        bg.type = Image.Type.Sliced;
        bg.color = bgColor;

        CreateBorderOverlay(rt, borderColor);
        return rt;
    }

    Image CreateBorderOverlay(RectTransform parent, Color color)
    {
        var go = new GameObject("Border", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        StretchFull(go.GetComponent<RectTransform>());
        var le = go.AddComponent<LayoutElement>();
        le.ignoreLayout = true;

        var img = go.GetComponent<Image>();
        img.sprite = spriteFrame;
        img.type = Image.Type.Sliced;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    Image CreateDivider(string name, Transform parent, float width, float height, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(width, height);
        var img = go.GetComponent<Image>();
        img.sprite = spriteDivider;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void CreateSpacer(string name, Transform parent, float height)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(10f, height);
    }

    Text CreateText(string name, RectTransform parent, string content, int fontSize, Font font,
        TextAnchor alignment, Color color, FontStyle style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var txt = go.AddComponent<Text>();
        txt.font = font != null ? font : bodyFont;
        txt.text = content;
        txt.fontSize = fontSize;
        txt.alignment = alignment;
        txt.color = color;
        txt.fontStyle = style;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;

        var shadow = go.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.82f);
        shadow.effectDistance = new Vector2(2f, -2f);

        return txt;
    }

    static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    void PlaySliderTick()
    {
        if (Time.unscaledTime - lastSliderTickTime > 0.085f)
        {
            lastSliderTickTime = Time.unscaledTime;
            PlayHoverSound();
        }
    }

    // ==================== PROCEDURAL 9-SLICE SPRITES ====================

    static Sprite MakeSlicedFrameSprite(int size, int corner, Color fill, Color unused)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // Subtle bevelled corner trim
            int dx = Mathf.Min(x, size - 1 - x);
            int dy = Mathf.Min(y, size - 1 - y);
            bool clipped = (dx + dy) < corner;
            float vShade = Mathf.Lerp(0.86f, 1.06f, y / (float)(size - 1));
            var c = new Color(fill.r * vShade, fill.g * vShade, fill.b * vShade, clipped ? 0f : fill.a);
            tex.SetPixel(x, y, c);
        }
        tex.Apply();
        int b = Mathf.Max(corner + 3, 8);
        var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite MakeSlicedOutlineSprite(int size, int thickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        int corner = 3;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int dx = Mathf.Min(x, size - 1 - x);
            int dy = Mathf.Min(y, size - 1 - y);
            int diag = dx + dy;
            bool outside = diag < corner;
            bool edge = !outside && (dx < thickness || dy < thickness || diag < corner + thickness);
            tex.SetPixel(x, y, edge ? Color.white : Color.clear);
        }
        tex.Apply();
        int b = Mathf.Max(corner + thickness + 3, 8);
        var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite MakeTaperedDividerSprite(int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };

        float midX = (w - 1) * 0.5f;
        float midY = (h - 1) * 0.5f;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float nx = Mathf.Abs(x - midX) / Mathf.Max(midX, 1f);
            float ny = Mathf.Abs(y - midY) / Mathf.Max(midY, 1f);

            // Center diamond accent + tapering horizontal line
            float diamond = Mathf.Clamp01(1f - (Mathf.Abs(x - midX) / 8f + ny));
            float lineFade = Mathf.Pow(Mathf.Clamp01(1f - nx), 1.35f);
            float lineBand = ny < 0.38f ? lineFade : 0f;
            float a = Mathf.Clamp01(Mathf.Max(lineBand, diamond));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite MakePillSprite(int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };
        float r = h * 0.5f;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float cx = Mathf.Clamp(x + 0.5f, r, w - r);
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, r));
            float a = Mathf.Clamp01(r - d + 0.5f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        int cap = Mathf.CeilToInt(r) + 1;
        var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(cap, 2, cap, 2));
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite MakeDiamondKnobSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float manhattan = (Mathf.Abs(x + 0.5f - half) + Mathf.Abs(y + 0.5f - half)) / (half - 1.5f);
            float a = Mathf.Clamp01((1f - manhattan) * 4.5f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    static Sprite MakeVignetteSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.DontSave,
            wrapMode = TextureWrapMode.Clamp
        };
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float nx = (x + 0.5f - half) / half;
            float ny = (y + 0.5f - half) / half;
            float d = Mathf.Sqrt(nx * nx + ny * ny);
            float a = Mathf.Lerp(0.76f, 1.0f, Mathf.Clamp01(d * 0.85f));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }

    // ==================== HOVER / SELECTION ANIMATOR ====================

    /// <summary>Smoothly animates button background, border, text color, and hover scale using unscaled time.</summary>
    class MenuButtonFX : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        GameMenuUI owner;
        Image bg;
        Image border;
        Text label;
        Color bgIdle, bgHover;
        Color borderIdle, borderHover;
        Color txtIdle, txtHover;
        float hoverScale = 1.03f;

        bool hovered;
        bool selected;
        float blend;

        public void Init(GameMenuUI menuOwner, Image bgImg, Image borderImg, Text labelTxt,
            Color idleBg, Color hovBg, Color idleBorder, Color hovBorder, Color idleTxt, Color hovTxt, float hoverScale = 1.03f)
        {
            owner = menuOwner;
            bg = bgImg;
            border = borderImg;
            label = labelTxt;
            bgIdle = idleBg;
            bgHover = hovBg;
            borderIdle = idleBorder;
            borderHover = hovBorder;
            txtIdle = idleTxt;
            txtHover = hovTxt;
            this.hoverScale = hoverScale;
        }

        void OnDisable()
        {
            hovered = false;
            selected = false;
            blend = 0f;
            transform.localScale = Vector3.one;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            hovered = true;
            if (owner != null) owner.PlayHoverSound();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovered = false;
        }

        public void OnSelect(BaseEventData eventData)
        {
            selected = true;
            if (!hovered && owner != null) owner.PlayHoverSound();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            selected = false;
        }

        void Update()
        {
            // Keep rebind listening highlight intact while rebinding this button
            if (owner != null && owner.rebindActive) return;

            float target = (hovered || selected) ? 1f : 0f;
            blend = Mathf.MoveTowards(blend, target, Time.unscaledDeltaTime * 11f);

            if (bg != null) bg.color = Color.Lerp(bgIdle, bgHover, blend);
            if (border != null) border.color = Color.Lerp(borderIdle, borderHover, blend);
            if (label != null) label.color = Color.Lerp(txtIdle, txtHover, blend);

            float s = Mathf.Lerp(1f, hoverScale, blend);
            transform.localScale = new Vector3(s, s, 1f);
        }
    }
}
