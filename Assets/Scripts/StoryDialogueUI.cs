using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Shared story UI layer for ForgottenKing's narrative scenes (Cave Hub &amp; Dead Forest):
/// - Parchment scroll reader for Scholar's Letters, Clue Messages, and Torn Journal Pages
///   (uses <c>Resources/UI/ParchmentBoard</c>).
/// - Toggleable Story Journal (<c>J</c> key) showing collected Keys, Clues, and Letters.
/// - Atmospheric bottom-centre whisper / story-beat subtitle banner.
/// - Floating proximity interaction prompt for <see cref="WorldInteractable"/> landmarks
///   (portals, letters, Sealed Door, Forgotten figures, Key pedestals).
/// - Smooth black fade transitions between scenes and levels.
/// </summary>
[DefaultExecutionOrder(45)]
public class StoryDialogueUI : MonoBehaviour
{
    public static StoryDialogueUI Instance { get; private set; }

    static bool bootstrapHooked;

    public static bool IsModalOpen => Instance != null && (Instance.documentOpen || Instance.journalOpen || Instance.transitioning);

    Canvas uiCanvas;
    Sprite parchmentSprite;
    Sprite whiteSprite;
    Font bodyFont;

    // World interact prompt
    RectTransform promptRoot;
    Image promptBorder;
    Text promptKeyText;
    Text promptMainText;
    Text promptSubText;
    WorldInteractable currentNearest;

    // Whisper / story beat banner
    RectTransform whisperRoot;
    CanvasGroup whisperGroup;
    Text whisperSpeaker;
    Text whisperLine;
    float whisperTimer;
    float whisperFadeIn;

    // Parchment document reader modal
    GameObject docModalRoot;
    CanvasGroup docModalGroup;
    [Header("Paper animation")]
    [Tooltip("Seconds for a paper to rise into place.")]
    public float docOpenTime = 0.20f;
    [Tooltip("Seconds for it to drop away again. A touch faster, so dismissing feels brisk.")]
    public float docCloseTime = 0.15f;
    [Tooltip("How far below its resting place the paper starts, in canvas units.")]
    public float docRise = 110f;

    RectTransform docCardRT;      // the parchment itself, slid in and out
    float docAnim;                // 0 = away, 1 = fully presented
    bool docClosing;              // playing the exit before the modal is switched off
    Action pendingDocClosed;
    Text docHeaderTag;
    Text docTitleText;
    Text docBodyText;
    Text docFooterHint;
    Image docAccentLine;
    Action onDocClosed;
    bool documentOpen;
    float modalInputLockUntil;

    // Story Journal modal (J key)
    GameObject journalModalRoot;
    Text journalKeysText;
    Text journalCluesText;
    Text journalLettersText;
    bool journalOpen;

    // Top-right / bottom-right journal hint + fade overlay
    RectTransform journalHintRoot;
    Text journalHintText;
    Image fadeOverlay;
    Text fadeTitleText;
    Text fadeSubText;
    bool transitioning;

    AudioSource sfxSource;
    AudioClip equipClip;
    AudioClip deniedClip;

    Transform playerTransform;
    Collider playerCollider;
    ElementAbsorber playerAbsorber;
    PlayerCombat playerCombat;
    Camera mainCam;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        Instance = null;
        bootstrapHooked = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoBootstrap()
    {
        if (!bootstrapHooked)
        {
            SceneManager.sceneLoaded += (_, __) => EnsureInCurrentScene();
            bootstrapHooked = true;
        }
        EnsureInCurrentScene();
    }

    public static StoryDialogueUI EnsureInCurrentScene()
    {
        if (Instance != null) return Instance;
        var existing = UnityEngine.Object.FindAnyObjectByType<StoryDialogueUI>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }

        if (UnityEngine.Object.FindAnyObjectByType<PlayerController>() == null) return null;

        var go = new GameObject("StoryDialogueUI");
        return go.AddComponent<StoryDialogueUI>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        parchmentSprite = Resources.Load<Sprite>("UI/ParchmentBoard");
        // The story is told on parchment, so it is set in the Display face - the only
        // one here with real lowercase, and the only one readable at paragraph length.
        bodyFont = GameFonts.Prose;
        whiteSprite = CreateWhiteSprite();

        BuildAudio();
        BuildCanvas();
        CacheSceneRefs();

        // Fade smoothly in when entering a scene
        if (fadeOverlay != null)
        {
            StartCoroutine(FadeInRoutine());
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (uiCanvas != null) Destroy(uiCanvas.gameObject);
    }

    void CacheSceneRefs()
    {
        if (playerTransform == null)
        {
            var pc = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            if (pc != null)
            {
                playerTransform = pc.transform;
                playerCollider = pc.GetComponent<Collider>();
                playerAbsorber = pc.GetComponent<ElementAbsorber>();
                playerCombat = pc.GetComponent<PlayerCombat>();
            }
        }
        if (mainCam == null) mainCam = Camera.main;
    }

    void BuildAudio()
    {
        var go = new GameObject("StoryDialogueUI_SFX");
        go.transform.SetParent(transform, false);
        sfxSource = go.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = 0f;
        sfxSource.ignoreListenerPause = true;

        equipClip = Resources.Load<AudioClip>("Audio/Abilities/Equip");
        deniedClip = Resources.Load<AudioClip>("Audio/Abilities/Denied");
    }

    public void PlayCue(bool positive = true)
    {
        if (sfxSource == null) return;
        AudioClip clip = positive ? equipClip : deniedClip;
        if (clip == null) return;
        sfxSource.pitch = positive ? 1.0f : 0.92f;
        sfxSource.PlayOneShot(clip, 0.78f * GameSettings.UiVolume);
    }

    // ==================== PUBLIC API ====================

    public void ShowDocument(string headerTag, string title, string body, Color accent, Action onClosed = null)
    {
        if (docModalRoot == null)
        {
            Debug.LogWarning("[Interact] ShowDocument aborted: the document UI was never built (docModalRoot is null).");
            return;
        }
        Debug.Log($"[Interact] Opening document '{title}'");
        journalOpen = false;
        if (journalModalRoot != null) journalModalRoot.SetActive(false);

        documentOpen = true;
        onDocClosed = onClosed;
        modalInputLockUntil = Time.unscaledTime + 0.22f;

        docHeaderTag.text = headerTag.ToUpperInvariant();
        docHeaderTag.color = Color.Lerp(accent, new Color(0.28f, 0.14f, 0.06f), 0.35f);
        docTitleText.text = title;
        docBodyText.text = body;
        docAccentLine.color = accent;

        string closeKey = GameSettings.GetPromptLabel(GameAction.Absorb);
        docFooterHint.text = $"PRESS [{closeKey}] / [SPACE] / [ESC] OR CLICK TO CONTINUE";

        docModalRoot.SetActive(true);
        docAnim = 0f;             // rises into place in TickDocumentAnim
        docClosing = false;
        if (uiCanvas != null) uiCanvas.sortingOrder = 320; // above the menu canvas (300) while reading
        if (TimeController.Instance != null) TimeController.Instance.SetPaused(true);
        PlayCue(true);
    }

    public void CloseDocument()
    {
        if (!documentOpen || docClosing) return;

        // Hand the exit to the animation. documentOpen stays true until it finishes, so
        // input stays captured and the paper is not yanked away mid-slide.
        docClosing = true;
        pendingDocClosed = onDocClosed;
        onDocClosed = null;
        PlayCue(true);
    }

    /// <summary>Runs once the close animation has played out.</summary>
    void FinishCloseDocument()
    {
        documentOpen = false;
        docClosing = false;
        if (docModalRoot != null) docModalRoot.SetActive(false);
        if (uiCanvas != null) uiCanvas.sortingOrder = 240;
        if (TimeController.Instance != null && (GameMenuUI.Instance == null || GameMenuUI.Instance.CurrentView == GameMenuUI.MenuView.None))
        {
            TimeController.Instance.SetPaused(false);
        }

        var cb = pendingDocClosed;
        pendingDocClosed = null;
        cb?.Invoke();
    }

    /// <summary>Slides and fades the paper in and out. Unscaled, since the world is paused.</summary>
    void TickDocumentAnim()
    {
        if (docModalRoot == null || !docModalRoot.activeSelf) return;

        float dt = Time.unscaledDeltaTime;
        if (docClosing)
        {
            docAnim = Mathf.MoveTowards(docAnim, 0f, dt / Mathf.Max(docCloseTime, 0.01f));
            if (docAnim <= 0.0001f) { FinishCloseDocument(); return; }
        }
        else
        {
            docAnim = Mathf.MoveTowards(docAnim, 1f, dt / Mathf.Max(docOpenTime, 0.01f));
        }

        // Ease out on the way in, so it settles rather than arriving at full speed.
        float e = 1f - (1f - docAnim) * (1f - docAnim);
        if (docModalGroup != null) docModalGroup.alpha = e;
        if (docCardRT != null)
            docCardRT.anchoredPosition = new Vector2(docCardRT.anchoredPosition.x, (e - 1f) * docRise);
    }

    public void ToggleJournal()
    {
        if (documentOpen || transitioning) return;
        if (GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None) return;

        journalOpen = !journalOpen;
        if (journalOpen)
        {
            modalInputLockUntil = Time.unscaledTime + 0.18f;
            RefreshJournalContents();
            if (journalModalRoot != null) journalModalRoot.SetActive(true);
            if (TimeController.Instance != null) TimeController.Instance.SetPaused(true);
            PlayCue(true);
        }
        else
        {
            CloseJournal();
        }
    }

    public void CloseJournal()
    {
        if (!journalOpen) return;
        journalOpen = false;
        if (journalModalRoot != null) journalModalRoot.SetActive(false);
        if (TimeController.Instance != null && (GameMenuUI.Instance == null || GameMenuUI.Instance.CurrentView == GameMenuUI.MenuView.None))
        {
            TimeController.Instance.SetPaused(false);
        }
        PlayCue(true);
    }

    public void ShowWhisper(string speaker, string message, float duration = 4.5f, Color? accent = null)
    {
        if (whisperRoot == null) return;
        Color col = accent ?? new Color(0.84f, 0.74f, 0.48f, 1f);
        whisperSpeaker.text = string.IsNullOrEmpty(speaker) ? string.Empty : speaker.ToUpperInvariant();
        whisperSpeaker.color = col;
        whisperLine.text = message;
        whisperTimer = Mathf.Max(1.5f, duration);
        whisperFadeIn = 0f;
        whisperRoot.gameObject.SetActive(true);
    }

    public void FadeAndRun(string title, string subtitle, Action midFadeAction, float holdSeconds = 0.55f)
    {
        if (transitioning) return;
        StartCoroutine(FadeRunRoutine(title, subtitle, midFadeAction, holdSeconds));
    }

    public void FadeAndLoadScene(string sceneName, string title, string subtitle, bool preservePlayerState = true)
    {
        if (transitioning) return;
        StartCoroutine(FadeSceneRoutine(sceneName, title, subtitle, preservePlayerState));
    }

    // ==================== UPDATE ====================

    void Update()
    {
        TickDocumentAnim();
        CacheSceneRefs();
        float udt = Time.unscaledDeltaTime;
        SampleInteractInput();

        bool menuBlocking = GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None;
        bool dead = playerCombat != null && playerCombat.IsDead;

        // Journal hint pill visibility
        if (journalHintRoot != null)
        {
            bool showHint = !menuBlocking && !dead && !documentOpen && !journalOpen && !transitioning;
            if (journalHintRoot.gameObject.activeSelf != showHint)
                journalHintRoot.gameObject.SetActive(showHint);
            if (showHint && journalHintText != null)
            {
                string scName = SceneManager.GetActiveScene().name;
                if (string.Equals(scName, "KingdomTown", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(scName, "ForbiddenLibrary", StringComparison.OrdinalIgnoreCase))
                {
                    journalHintText.text = $"[J] JOURNAL  •  PAGES {GameSaveData.StoryLibPagesCount}/4";
                }
                else
                {
                    int keys = GameSaveData.StoryKeyCount;
                    journalHintText.text = $"[J] JOURNAL  •  KEYS {keys}/3";
                }
            }
        }

        // Tick whisper banner
        UpdateWhisper(udt);

        if (transitioning)
        {
            HidePrompt();
            return;
        }

        // Document reader modal controls
        if (documentOpen)
        {
            HidePrompt();
            if (Time.unscaledTime >= modalInputLockUntil)
            {
                var kb = Keyboard.current;
                var gp = Gamepad.current;
                bool close = interactPressedThisFrame
                             || (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
                             || (gp != null && (gp.buttonSouth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame));
                if (close) CloseDocument();
            }
            return;
        }

        // Journal modal controls
        if (journalOpen)
        {
            HidePrompt();
            if (Time.unscaledTime >= modalInputLockUntil)
            {
                var kb = Keyboard.current;
                var gp = Gamepad.current;
                bool close = (kb != null && (kb.jKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame))
                             || (gp != null && (gp.buttonEast.wasPressedThisFrame || gp.selectButton.wasPressedThisFrame));
                if (close) CloseJournal();
            }
            return;
        }

        if (menuBlocking || dead || ElementWheel.AnyWheelOpen)
        {
            HidePrompt();
            return;
        }

        // Open Journal with J key (or Select/Back on controller)
        var kbNow = Keyboard.current;
        var gpNow = Gamepad.current;
        if ((kbNow != null && kbNow.jKey.wasPressedThisFrame) || (gpNow != null && gpNow.selectButton.wasPressedThisFrame))
        {
            ToggleJournal();
            return;
        }

        // Proximity interactables
        UpdateInteractables();
    }

    void UpdateWhisper(float udt)
    {
        if (whisperRoot == null || !whisperRoot.gameObject.activeSelf) return;

        whisperFadeIn = Mathf.MoveTowards(whisperFadeIn, 1f, udt * 4.5f);
        whisperTimer -= udt;
        float fadeOut = Mathf.Clamp01(whisperTimer / 0.55f);
        if (whisperGroup != null) whisperGroup.alpha = Mathf.Min(whisperFadeIn, fadeOut);
        if (whisperTimer <= 0f) whisperRoot.gameObject.SetActive(false);
    }

    void UpdateInteractables()
    {
        if (playerTransform == null || mainCam == null)
        {
            HidePrompt();
            return;
        }

        // If player is deliberately channeling corpse absorption, defer low-priority world prompts
        bool channelingCorpse = playerAbsorber != null && playerAbsorber.holdProgress > 0.18f;

        WorldInteractable best = null;
        float bestDistSqr = float.MaxValue;
        int bestPriority = int.MinValue;
        Vector3 pPos = playerTransform.position;
        bool hasPlayerBounds = playerCollider != null;
        Bounds playerBounds = hasPlayerBounds ? playerCollider.bounds : default;

        for (int i = 0; i < WorldInteractable.ActiveInteractables.Count; i++)
        {
            var item = WorldInteractable.ActiveInteractables[i];
            if (item == null || !item.interactableEnabled || !item.gameObject.activeInHierarchy) continue;

            // Measure from the closest point on the player's body collider in XY rather than raw
            // transform.position (whose pivot sits ~4 units above the knight's feet).
            Vector3 itemPos = item.transform.position;
            Vector3 refPt = hasPlayerBounds
                ? new Vector3(
                    Mathf.Clamp(itemPos.x, playerBounds.min.x, playerBounds.max.x),
                    Mathf.Clamp(itemPos.y, playerBounds.min.y, playerBounds.max.y),
                    0f)
                : new Vector3(pPos.x, pPos.y, 0f);

            float dx = itemPos.x - refPt.x;
            float dy = itemPos.y - refPt.y;
            float sq = dx * dx + dy * dy;
            float rSq = item.interactRadius * item.interactRadius;
            if (sq > rSq) continue;

            if (item.priority > bestPriority || (item.priority == bestPriority && sq < bestDistSqr))
            {
                best = item;
                bestDistSqr = sq;
                bestPriority = item.priority;
            }
        }

        currentNearest = best;
        if (currentNearest == null || (channelingCorpse && currentNearest.priority < 2))
        {
            HidePrompt();
            return;
        }

        Vector3 screenPos = mainCam.WorldToScreenPoint(currentNearest.PromptWorldPosition);
        if (screenPos.z < 0f)
        {
            HidePrompt();
            return;
        }

        if (!promptRoot.gameObject.activeSelf) promptRoot.gameObject.SetActive(true);

        var canvasRT = uiCanvas != null ? uiCanvas.transform as RectTransform : null;
        if (canvasRT != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRT, screenPos, null, out Vector2 localPt))
        {
            Vector2 half = canvasRT.rect.size * 0.5f;
            promptRoot.anchorMin = promptRoot.anchorMax = new Vector2(0.5f, 0.5f);
            promptRoot.anchoredPosition = new Vector2(
                Mathf.Clamp(localPt.x, -half.x + 190f, half.x - 190f),
                Mathf.Clamp(localPt.y, -half.y + 80f, half.y - 110f));
        }
        else
        {
            float scaleX = 1920f / Mathf.Max(1f, Screen.width);
            float scaleY = 1080f / Mathf.Max(1f, Screen.height);
            promptRoot.anchorMin = promptRoot.anchorMax = Vector2.zero;
            promptRoot.anchoredPosition = new Vector2(
                Mathf.Clamp(screenPos.x * scaleX, 170f, 1750f),
                Mathf.Clamp(screenPos.y * scaleY, 90f, 990f));
        }

        promptBorder.color = currentNearest.accentColor;
        string keyLabel = GameSettings.GetPromptLabel(GameAction.Absorb);
        promptKeyText.text = keyLabel;
        promptMainText.text = $"PRESS {keyLabel} \u2014 {currentNearest.promptLabel}";
        promptSubText.text = currentNearest.secondarySubtitle;
        promptSubText.gameObject.SetActive(!string.IsNullOrEmpty(currentNearest.secondarySubtitle));

        // Story items (letters, keys, altars, portals: priority >= 2) always win over a nearby corpse.
        // Lower-priority items yield so absorbing a body next to them still works.
        bool hasCorpseAtFeet = playerAbsorber != null && !string.IsNullOrEmpty(playerAbsorber.nearestBody) && playerAbsorber.nearestBody != "none";
        bool corpseBlocks = hasCorpseAtFeet && currentNearest.priority < 2;

        if (interactPressedThisFrame && !corpseBlocks)
        {
            interactPressedThisFrame = false;
            currentNearest.TriggerInteract();
        }
    }

    bool interactHeldLastFrame;
    bool interactPressedThisFrame;

    // Combine New Input System wasPressedThisFrame (catches sub-frame quick taps) with our own
    // rising-edge held detector so pressing E (or the rebound Absorb control) is never missed.
    void SampleInteractInput()
    {
        var kb = Keyboard.current;
        bool pressedNow = GameSettings.WasPressedThisFrame(GameAction.Absorb)
                          || (kb != null && kb.eKey.wasPressedThisFrame);
        bool held = GameSettings.IsPressed(GameAction.Absorb)
                    || (kb != null && kb.eKey.isPressed);
        interactPressedThisFrame = pressedNow || (held && !interactHeldLastFrame);
        interactHeldLastFrame = held;
    }

    void HidePrompt()
    {
        currentNearest = null;
        if (promptRoot != null && promptRoot.gameObject.activeSelf)
            promptRoot.gameObject.SetActive(false);
    }

    // ==================== FADES ====================

    IEnumerator FadeInRoutine()
    {
        transitioning = false;
        fadeOverlay.gameObject.SetActive(true);
        fadeOverlay.color = new Color(0.02f, 0.02f, 0.04f, 1f);
        fadeTitleText.text = string.Empty;
        fadeSubText.text = string.Empty;

        float t = 0f;
        const float dur = 0.45f;
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float a = 1f - Mathf.Clamp01(t / dur);
            fadeOverlay.color = new Color(0.02f, 0.02f, 0.04f, a);
            yield return null;
        }
        fadeOverlay.color = new Color(0.02f, 0.02f, 0.04f, 0f);
        fadeOverlay.gameObject.SetActive(false);
    }

    IEnumerator FadeRunRoutine(string title, string subtitle, Action midFadeAction, float holdSeconds)
    {
        transitioning = true;
        fadeOverlay.gameObject.SetActive(true);
        fadeTitleText.text = title ?? string.Empty;
        fadeSubText.text = subtitle ?? string.Empty;

        float t = 0f;
        const float inDur = 0.35f;
        while (t < inDur)
        {
            t += Time.unscaledDeltaTime;
            float a = Mathf.Clamp01(t / inDur);
            SetFadeAlpha(a);
            yield return null;
        }
        SetFadeAlpha(1f);

        midFadeAction?.Invoke();

        float held = 0f;
        while (held < holdSeconds)
        {
            held += Time.unscaledDeltaTime;
            yield return null;
        }

        t = 0f;
        const float outDur = 0.40f;
        while (t < outDur)
        {
            t += Time.unscaledDeltaTime;
            SetFadeAlpha(1f - Mathf.Clamp01(t / outDur));
            yield return null;
        }
        SetFadeAlpha(0f);
        fadeOverlay.gameObject.SetActive(false);
        transitioning = false;
    }

    IEnumerator FadeSceneRoutine(string sceneName, string title, string subtitle, bool preservePlayerState)
    {
        transitioning = true;
        fadeOverlay.gameObject.SetActive(true);
        fadeTitleText.text = title ?? string.Empty;
        fadeSubText.text = subtitle ?? string.Empty;

        float t = 0f;
        const float inDur = 0.40f;
        while (t < inDur)
        {
            t += Time.unscaledDeltaTime;
            SetFadeAlpha(Mathf.Clamp01(t / inDur));
            yield return null;
        }
        SetFadeAlpha(1f);

        yield return new WaitForSecondsRealtime(0.45f);
        GameMenuUI.TransitionToScene(sceneName, preservePlayerState);
    }

    void SetFadeAlpha(float a)
    {
        fadeOverlay.color = new Color(0.02f, 0.02f, 0.04f, a);
        var tc = new Color(0.95f, 0.88f, 0.68f, a);
        var sc = new Color(0.75f, 0.80f, 0.86f, a * 0.9f);
        fadeTitleText.color = tc;
        fadeSubText.color = sc;
    }

    // ==================== JOURNAL CONTENT ====================

    void RefreshJournalContents()
    {
        if (journalKeysText == null) return;

        string k1 = GameSaveData.StoryHasKey1
            ? (GameSaveData.StoryPlacedKey1 ? "[PLACED]    KEY I — THE DEAD FOREST" : "[CARRYING]  KEY I — THE DEAD FOREST (Place at Sealed Door)")
            : "[MISSING]   KEY I — THE DEAD FOREST";
        string k2 = GameSaveData.StoryHasKey2
            ? (GameSaveData.StoryPlacedKey2 ? "[PLACED]    KEY II — THE SUNKEN CRYPT" : "[CARRYING]  KEY II — THE SUNKEN CRYPT (Place at Sealed Door)")
            : "[MISSING]   KEY II — THE SUNKEN CRYPT";
        string k3 = "[SEALED]    KEY III — THE EMBER SPIRE";
        journalKeysText.text = $"{k1}\n{k2}\n{k3}";

        string clues = "";
        if (GameSaveData.StoryHasClue1)
        {
            clues += "CLUE I — THE KING'S ORDER (Dead Forest):\n" +
                     "\"From your King: you need to go to the Upper World and bring some humans to charge my power.\"\n\n";
        }
        if (GameSaveData.StoryHasClue2)
        {
            clues += "CLUE II — THE EMPTY TOMB (Sunken Crypt):\n" +
                     "\"I feared death more than any enemy. So I called a sorcerer, and he gave me a life without end. Your blood is my blood, little prince.\"";
        }
        if (string.IsNullOrEmpty(clues))
        {
            clues = "No clues recovered yet.\nExplore Arena I (The Dead Forest) and Arena II (The Sunken Crypt) to uncover the King's secrets.";
        }
        journalCluesText.text = clues.TrimEnd();

        string letters = "";
        if (GameSaveData.StoryLibPagesCount > 0)
        {
            letters += $"FORBIDDEN LIBRARY JOURNAL ({GameSaveData.StoryLibPagesCount}/4): ";
            if (GameSaveData.StoryReadLibPage4)
                letters += "\"Whoever enters the shatter is forgotten by the world. I will go there.\" (Map Found)\n";
            else
                letters += "\"Families are breaking... behind the shatter lies darkness.\"\n";
        }
        if (GameSaveData.StoryReadCaveLetter1)
        {
            letters += "LETTER I: \"You cannot go back the way you came. Three doors hold three pieces of the truth, and three keys. Do not trust the voice in the dark.\"\n";
        }
        if (GameSaveData.StoryReadCaveLetter2)
        {
            letters += "LETTER II: \"Every person we lost was taken to feed him. I am going to the second door. Keep the keys safe.\"\n";
        }
        if (GameSaveData.StoryReadCaveLetter3)
        {
            letters += "LETTER III: \"He cannot be killed... But what is made can be unmade. The answer is behind the last door. If I do not come back, finish it for me.\"";
        }
        if (string.IsNullOrEmpty(letters))
        {
            letters = "Explore the Kingdom Palace and Forbidden Library to recover the Scholar's Journal.";
        }
        journalLettersText.text = letters.TrimEnd();
    }

    // ==================== UI CONSTRUCTION ====================

    void BuildCanvas()
    {
        var canvasGO = new GameObject("StoryDialogueUI Canvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        uiCanvas = canvasGO.GetComponent<Canvas>();
        uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        uiCanvas.sortingOrder = 240;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        BuildInteractPrompt(canvasGO.transform);
        BuildWhisperBanner(canvasGO.transform);
        BuildJournalHint(canvasGO.transform);
        BuildDocumentModal(canvasGO.transform);
        BuildJournalModal(canvasGO.transform);
        BuildFadeOverlay(canvasGO.transform);
    }

    void BuildInteractPrompt(Transform parent)
    {
        var go = new GameObject("InteractPrompt", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        promptRoot = go.GetComponent<RectTransform>();
        promptRoot.anchorMin = promptRoot.anchorMax = Vector2.zero;
        promptRoot.pivot = new Vector2(0.5f, 0f);
        promptRoot.sizeDelta = new Vector2(340f, 62f);

        promptBorder = go.GetComponent<Image>();
        promptBorder.sprite = whiteSprite;
        promptBorder.color = new Color(0.92f, 0.78f, 0.42f, 0.95f);
        promptBorder.raycastTarget = false;

        var inner = CreatePanel("Inner", promptRoot, Vector2.zero, Vector2.zero, new Color(0.05f, 0.05f, 0.09f, 0.92f));
        inner.anchorMin = Vector2.zero;
        inner.anchorMax = Vector2.one;
        inner.offsetMin = new Vector2(2f, 2f);
        inner.offsetMax = new Vector2(-2f, -2f);

        var keyBadge = CreatePanel("KeyBadge", inner, new Vector2(10f, 0f), new Vector2(40f, 38f), new Color(0.18f, 0.15f, 0.09f, 1f));
        keyBadge.anchorMin = keyBadge.anchorMax = new Vector2(0f, 0.5f);
        keyBadge.pivot = new Vector2(0f, 0.5f);
        promptKeyText = CreateText("KeyText", keyBadge, Vector2.zero, new Vector2(40f, 38f), 17, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.90f, 0.58f));

        promptMainText = CreateText("Main", inner, new Vector2(60f, 11f), new Vector2(268f, 26f), 16, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
        promptMainText.rectTransform.anchorMin = promptMainText.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        promptMainText.rectTransform.pivot = new Vector2(0f, 0.5f);

        promptSubText = CreateText("Sub", inner, new Vector2(60f, -14f), new Vector2(268f, 18f), 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.78f, 0.85f));
        promptSubText.rectTransform.anchorMin = promptSubText.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        promptSubText.rectTransform.pivot = new Vector2(0f, 0.5f);

        go.SetActive(false);
    }

    void BuildWhisperBanner(Transform parent)
    {
        var go = new GameObject("WhisperBanner", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        go.transform.SetParent(parent, false);
        whisperRoot = go.GetComponent<RectTransform>();
        whisperRoot.anchorMin = whisperRoot.anchorMax = new Vector2(0.5f, 0f);
        whisperRoot.pivot = new Vector2(0.5f, 0f);
        whisperRoot.anchoredPosition = new Vector2(0f, 118f);
        whisperRoot.sizeDelta = new Vector2(920f, 82f);

        var bg = go.GetComponent<Image>();
        bg.sprite = whiteSprite;
        bg.color = new Color(0.03f, 0.03f, 0.06f, 0.84f);
        bg.raycastTarget = false;
        whisperGroup = go.GetComponent<CanvasGroup>();
        whisperGroup.blocksRaycasts = false;

        whisperSpeaker = CreateText("Speaker", whisperRoot, new Vector2(0f, 19f), new Vector2(860f, 22f), 13, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.78f, 0.42f));
        whisperLine = CreateText("Line", whisperRoot, new Vector2(0f, -10f), new Vector2(860f, 44f), 18, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.95f, 0.94f, 0.90f));
        go.SetActive(false);
    }

    void BuildJournalHint(Transform parent)
    {
        var go = new GameObject("JournalHint", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        journalHintRoot = go.GetComponent<RectTransform>();
        journalHintRoot.anchorMin = journalHintRoot.anchorMax = new Vector2(1f, 0f);
        journalHintRoot.pivot = new Vector2(1f, 0f);
        journalHintRoot.anchoredPosition = new Vector2(-190f, 26f);
        journalHintRoot.sizeDelta = new Vector2(236f, 36f);

        var bg = go.GetComponent<Image>();
        bg.sprite = whiteSprite;
        bg.color = new Color(0.06f, 0.06f, 0.10f, 0.84f);
        var btn = go.GetComponent<Button>();
        btn.onClick.AddListener(ToggleJournal);

        journalHintText = CreateText("Text", journalHintRoot, Vector2.zero, new Vector2(228f, 34f), 13, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.90f, 0.80f, 0.52f));
    }

    void BuildDocumentModal(Transform parent)
    {
        docModalRoot = new GameObject("DocumentModal", typeof(RectTransform), typeof(Image), typeof(CanvasGroup), typeof(Button));
        docModalRoot.transform.SetParent(parent, false);
        var bgRT = docModalRoot.GetComponent<RectTransform>();
        bgRT.anchorMin = Vector2.zero;
        bgRT.anchorMax = Vector2.one;
        bgRT.offsetMin = bgRT.offsetMax = Vector2.zero;

        var backdrop = docModalRoot.GetComponent<Image>();
        backdrop.sprite = whiteSprite;
        backdrop.color = new Color(0.02f, 0.02f, 0.04f, 0.78f);
        docModalGroup = docModalRoot.GetComponent<CanvasGroup>();
        docModalRoot.GetComponent<Button>().onClick.AddListener(() => { if (Time.unscaledTime >= modalInputLockUntil) CloseDocument(); });

        var cardGO = new GameObject("ParchmentCard", typeof(RectTransform), typeof(Image));
        cardGO.transform.SetParent(docModalRoot.transform, false);
        var cardRT = cardGO.GetComponent<RectTransform>();
        cardRT.anchorMin = cardRT.anchorMax = new Vector2(0.5f, 0.5f);
        cardRT.pivot = new Vector2(0.5f, 0.5f);
        cardRT.sizeDelta = new Vector2(820f, 540f);
        docCardRT = cardRT;
        var cardImg = cardGO.GetComponent<Image>();
        cardImg.sprite = parchmentSprite != null ? parchmentSprite : whiteSprite;
        cardImg.color = parchmentSprite != null ? Color.white : new Color(0.84f, 0.76f, 0.60f, 1f);

        docHeaderTag = CreateText("HeaderTag", cardRT, new Vector2(0f, 198f), new Vector2(680f, 26f), 15, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.36f, 0.16f, 0.08f), shadow: false);
        docTitleText = CreateText("Title", cardRT, new Vector2(0f, 158f), new Vector2(680f, 44f), 30, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.14f, 0.09f, 0.06f), shadow: false);

        var divGO = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divGO.transform.SetParent(cardRT, false);
        var divRT = divGO.GetComponent<RectTransform>();
        divRT.anchorMin = divRT.anchorMax = new Vector2(0.5f, 0.5f);
        divRT.anchoredPosition = new Vector2(0f, 126f);
        divRT.sizeDelta = new Vector2(540f, 3f);
        docAccentLine = divGO.GetComponent<Image>();
        docAccentLine.sprite = whiteSprite;
        docAccentLine.color = new Color(0.52f, 0.34f, 0.16f, 0.9f);
        docAccentLine.raycastTarget = false;

        docBodyText = CreateText("Body", cardRT, new Vector2(0f, -12f), new Vector2(660f, 250f), 21, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.16f, 0.11f, 0.07f), shadow: false);
        docBodyText.lineSpacing = 1.24f;

        docFooterHint = CreateText("Footer", cardRT, new Vector2(0f, -192f), new Vector2(680f, 28f), 14, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.34f, 0.22f, 0.12f, 0.92f), shadow: false);

        docModalRoot.SetActive(false);
    }

    void BuildJournalModal(Transform parent)
    {
        journalModalRoot = new GameObject("JournalModal", typeof(RectTransform), typeof(Image), typeof(Button));
        journalModalRoot.transform.SetParent(parent, false);
        var bgRT = journalModalRoot.GetComponent<RectTransform>();
        bgRT.anchorMin = Vector2.zero;
        bgRT.anchorMax = Vector2.one;
        bgRT.offsetMin = bgRT.offsetMax = Vector2.zero;
        var backdrop = journalModalRoot.GetComponent<Image>();
        backdrop.sprite = whiteSprite;
        backdrop.color = new Color(0.02f, 0.02f, 0.04f, 0.80f);
        journalModalRoot.GetComponent<Button>().onClick.AddListener(() => { if (Time.unscaledTime >= modalInputLockUntil) CloseJournal(); });

        var cardGO = new GameObject("JournalCard", typeof(RectTransform), typeof(Image));
        cardGO.transform.SetParent(journalModalRoot.transform, false);
        var cardRT = cardGO.GetComponent<RectTransform>();
        cardRT.anchorMin = cardRT.anchorMax = new Vector2(0.5f, 0.5f);
        cardRT.sizeDelta = new Vector2(920f, 640f);
        var cardImg = cardGO.GetComponent<Image>();
        cardImg.sprite = parchmentSprite != null ? parchmentSprite : whiteSprite;
        cardImg.color = parchmentSprite != null ? Color.white : new Color(0.84f, 0.76f, 0.60f, 1f);

        CreateText("JTitle", cardRT, new Vector2(0f, 250f), new Vector2(760f, 40f), 28, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.14f, 0.09f, 0.06f)).text = "THE SHATTER — STORY JOURNAL";

        CreateText("KeysHdr", cardRT, new Vector2(0f, 195f), new Vector2(760f, 24f), 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.22f, 0.08f)).text = "ROYAL CHAMBER KEYS";
        journalKeysText = CreateText("KeysBody", cardRT, new Vector2(0f, 140f), new Vector2(760f, 82f), 16, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.18f, 0.12f, 0.07f), shadow: false);

        CreateText("CluesHdr", cardRT, new Vector2(0f, 70f), new Vector2(760f, 24f), 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.22f, 0.08f)).text = "RECOVERED CLUES";
        journalCluesText = CreateText("CluesBody", cardRT, new Vector2(0f, 6f), new Vector2(760f, 102f), 16, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.18f, 0.12f, 0.07f), shadow: false);

        CreateText("LettersHdr", cardRT, new Vector2(0f, -68f), new Vector2(760f, 24f), 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.22f, 0.08f)).text = "SCHOLAR'S LETTERS";
        journalLettersText = CreateText("LettersBody", cardRT, new Vector2(0f, -158f), new Vector2(760f, 150f), 15, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.18f, 0.12f, 0.07f), shadow: false);

        CreateText("JFooter", cardRT, new Vector2(0f, -256f), new Vector2(760f, 26f), 14, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.35f, 0.22f, 0.12f)).text = "PRESS [J] / [ESC] OR CLICK TO CLOSE";

        journalModalRoot.SetActive(false);
    }

    void BuildFadeOverlay(Transform parent)
    {
        var go = new GameObject("SceneFadeOverlay", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        fadeOverlay = go.GetComponent<Image>();
        fadeOverlay.sprite = whiteSprite;
        fadeOverlay.color = new Color(0.02f, 0.02f, 0.04f, 0f);

        fadeTitleText = CreateText("FadeTitle", rt, new Vector2(0f, 26f), new Vector2(1100f, 56f), 38, FontStyle.Bold, TextAnchor.MiddleCenter, Color.clear);
        fadeSubText = CreateText("FadeSub", rt, new Vector2(0f, -26f), new Vector2(1100f, 34f), 20, FontStyle.Italic, TextAnchor.MiddleCenter, Color.clear);
        go.SetActive(false);
    }

    RectTransform CreatePanel(string name, Transform parent, Vector2 pos, Vector2 size, Color col)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.sprite = whiteSprite;
        img.color = col;
        img.raycastTarget = false;
        return rt;
    }

    Text CreateText(string name, Transform parent, Vector2 pos, Vector2 size, int fontSize, FontStyle style, TextAnchor align, Color color, bool shadow = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var txt = go.GetComponent<Text>();
        // Big enough to be a title takes the display face; everything smaller takes the
        // readable one. Keeps headline character without making prompts hard to read.
        txt.font = fontSize >= GameFonts.DisplayMinSize ? GameFonts.Display : GameFonts.Prose;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.alignment = align;
        txt.color = color;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;

        // Prompts and banners sit over busy pixel art and need lifting off it. Text on
        // the parchment does not: the page is already high contrast, and a shadow there
        // just makes it look smudged.
        if (!shadow) return txt;

        var deep = go.AddComponent<Shadow>();
        deep.effectColor = new Color(0f, 0f, 0f, 0.45f);
        deep.effectDistance = new Vector2(2f, -2f);
        var tight = go.AddComponent<Shadow>();
        tight.effectColor = new Color(0f, 0f, 0f, 0.85f);
        tight.effectDistance = new Vector2(1f, -1f);

        return txt;
    }

    static Sprite CreateWhiteSprite()
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2);
        sp.hideFlags = HideFlags.DontSave;
        return sp;
    }
}
