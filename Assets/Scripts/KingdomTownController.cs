using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Orchestrates Chapter 0 (Prologue: The Forgetting — Sunlit Town &amp; Royal Palace) and the
/// transition across the Eastern Palace Ruins to THE SHATTER (from the outside), linking
/// seamlessly into <c>ForbiddenLibrary.unity</c> and <c>CaveHub.unity</c>.
/// </summary>
public class KingdomTownController : MonoBehaviour
{
    [Header("Spawn Points")]
    public Transform townStartSpawn;
    public Transform returnFromLibrarySpawn;

    [Header("Chapter 0 & Palace Interactables")]
    public WorldInteractable motherInteractable;
    public WorldInteractable boyInteractable;
    public WorldInteractable familyDrawingInteractable;
    public WorldInteractable palaceGuardInteractable;
    public WorldInteractable libraryDoorInteractable;
    public WorldInteractable eastGateInteractable;
    public WorldInteractable outsideShatterInteractable;

    [Header("Visuals & Dynamic Atmosphere")]
    public GameObject librarySealVisual;
    public Light libraryDoorLight;
    public GameObject eastGateClosedVisual;
    public Collider eastGateBlockingCollider;
    public PortalVisualController outsideShatterVisual;
    public Transform outsideShatterCenter;
    public Light mainSunlight;
    public Camera mainCamera;

    [Header("Scene Links")]
    public string librarySceneName = "ForbiddenLibrary";
    public string caveHubSceneName = "CaveHub";

    static readonly Color DayLightColor = new Color(1.0f, 0.96f, 0.88f);
    static readonly Color RiftLightColor = new Color(0.42f, 0.50f, 0.76f);
    static readonly Color DaySkyColor = new Color(0.46f, 0.72f, 0.95f, 1f);
    static readonly Color RiftSkyColor = new Color(0.10f, 0.12f, 0.22f, 1f);

    Canvas bannerCanvas;
    Text locationText;
    Text objectiveText;
    Transform playerTransform;
    bool introWhisperShown;
    bool shatterApproachWhisperShown;
    float shatterPullTimer;

    const string MotherBody =
        "The wooden table is laid out neatly with three warm plates.\n\n" +
        "She sets down the third cup, then freezes — staring at the empty chair in quiet confusion.\n\n" +
        "\"I set three places every morning, Your Highness... I don't know why. Did I ever have another child?\"";

    const string BoyBody =
        "A young boy sits beside the sunlit cobblestones, wiping tears from his cheeks.\n\n" +
        "\"I woke up crying today, my Prince. My chest hurts like someone is gone... " +
        "but everyone in town says I've never had a brother.\"";

    const string DrawingBody =
        "Tucked into a palace alcove is a child's crayon drawing of the royal family.\n\n" +
        "One face has been scratched out completely.\n\n" +
        "For a heartbeat, a warm, familiar name rises to your tongue — then vanishes like smoke. " +
        "Only your old royal blood remembers that someone is missing.";

    void Awake()
    {
        StoryDialogueUI.EnsureInCurrentScene();
        if (mainCamera == null) mainCamera = Camera.main;
        BuildBanner();
    }

    void OnEnable()
    {
        if (motherInteractable != null) motherInteractable.Interacted += HandleMother;
        if (boyInteractable != null) boyInteractable.Interacted += HandleBoy;
        if (familyDrawingInteractable != null) familyDrawingInteractable.Interacted += HandleDrawing;
        if (palaceGuardInteractable != null) palaceGuardInteractable.Interacted += HandleGuard;
        if (libraryDoorInteractable != null) libraryDoorInteractable.Interacted += HandleLibraryDoor;
        if (eastGateInteractable != null) eastGateInteractable.Interacted += HandleEastGate;
        if (outsideShatterInteractable != null) outsideShatterInteractable.Interacted += HandleOutsideShatter;
    }

    void OnDisable()
    {
        if (motherInteractable != null) motherInteractable.Interacted -= HandleMother;
        if (boyInteractable != null) boyInteractable.Interacted -= HandleBoy;
        if (familyDrawingInteractable != null) familyDrawingInteractable.Interacted -= HandleDrawing;
        if (palaceGuardInteractable != null) palaceGuardInteractable.Interacted -= HandleGuard;
        if (libraryDoorInteractable != null) libraryDoorInteractable.Interacted -= HandleLibraryDoor;
        if (eastGateInteractable != null) eastGateInteractable.Interacted -= HandleEastGate;
        if (outsideShatterInteractable != null) outsideShatterInteractable.Interacted -= HandleOutsideShatter;
    }

    void OnDestroy()
    {
        if (bannerCanvas != null) Destroy(bannerCanvas.gameObject);
    }

    void Start()
    {
        PositionPlayer();
        RefreshWorldState();
        GameSaveData.SavedSceneName = "KingdomTown";
    }

    void PositionPlayer()
    {
        var pc = FindAnyObjectByType<PlayerController>();
        if (pc == null) return;
        playerTransform = pc.transform;

        bool returningFromLib = GameSaveData.StoryReturningFromLibrary;
        GameSaveData.StoryReturningFromLibrary = false;

        Transform sp = (returningFromLib && returnFromLibrarySpawn != null)
            ? returnFromLibrarySpawn
            : townStartSpawn;

        if (sp != null)
        {
            var rb = pc.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = sp.position;
                rb.linearVelocity = Vector3.zero;
            }
            pc.transform.position = sp.position;
            pc.SetFacing(1);
        }
    }

    void Update()
    {
        bool menuOpen = GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None;
        if (bannerCanvas != null)
        {
            bool show = !menuOpen && !StoryDialogueUI.IsModalOpen;
            if (bannerCanvas.gameObject.activeSelf != show)
                bannerCanvas.gameObject.SetActive(show);
        }

        if (!introWhisperShown && !GameMenuUI.IsGameplayBlocked)
        {
            introWhisperShown = true;
            TriggerArrivalWhisper();
        }

        UpdateShatterAtmosphere();
    }

    void TriggerArrivalWhisper()
    {
        var ui = StoryDialogueUI.Instance;
        if (ui == null) return;

        if (GameSaveData.StoryHasScholarMap)
        {
            ui.ShowWhisper(
                "THE SCHOLAR'S MAP",
                "The Eastern Palace Gate stands open! Follow the road east to the ruins and find the Shatter.",
                5.5f,
                new Color(0.68f, 0.88f, 1f));
        }
        else if (GameSaveData.StoryUnlockedLibrary)
        {
            ui.ShowWhisper(
                "THE FORBIDDEN LIBRARY",
                "The royal seal is broken. Search the Forbidden Library for the Scholar's journal.",
                5.0f,
                new Color(0.95f, 0.84f, 0.45f));
        }
        else
        {
            ui.ShowWhisper(
                "CHAPTER 0 — THE FORGETTING",
                "Across the kingdom, people are forgetting their loved ones. Walk through town toward the Royal Palace...",
                6.0f,
                new Color(1f, 0.90f, 0.62f));
        }
    }

    void UpdateShatterAtmosphere()
    {
        if (playerTransform == null)
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) playerTransform = pc.transform;
            else return;
        }

        // Smoothly shift warm daylight into cold unnatural twilight as the Prince approaches the Outside Shatter
        float shatterX = outsideShatterCenter != null ? outsideShatterCenter.position.x : 46f;
        float dist = Mathf.Abs(shatterX - playerTransform.position.x);
        float riftInfluence = Mathf.Clamp01(1f - (dist - 4f) / 18f);

        if (mainSunlight != null)
        {
            mainSunlight.color = Color.Lerp(DayLightColor, RiftLightColor, riftInfluence);
            mainSunlight.intensity = Mathf.Lerp(1.18f, 0.52f, riftInfluence);
        }
        if (mainCamera != null)
        {
            mainCamera.backgroundColor = Color.Lerp(DaySkyColor, RiftSkyColor, riftInfluence);
        }

        // Pull eerie pale glass-shards / dust motes inward toward the black tear in space!
        if (outsideShatterCenter != null && dist < 24f && !GameMenuUI.IsGameplayBlocked)
        {
            shatterPullTimer -= Time.deltaTime;
            if (shatterPullTimer <= 0f)
            {
                shatterPullTimer = 0.22f;
                Vector3 ringOffset = new Vector3(Random.Range(-4.2f, 4.2f), Random.Range(-2.2f, 3.0f), -0.25f);
                FXKit.AbsorbOrb(outsideShatterCenter.position + ringOffset, outsideShatterCenter, new Color(0.84f, 0.92f, 1f));
            }

            if (!shatterApproachWhisperShown && dist < 11f)
            {
                shatterApproachWhisperShown = true;
                StoryDialogueUI.Instance?.ShowWhisper(
                    "THE SHATTER",
                    "A fracture in the sunlit air — like broken glass in time and space. Behind it, endless darkness...",
                    5.5f,
                    new Color(0.82f, 0.92f, 1f));
            }
        }
    }

    void RefreshWorldState()
    {
        bool libUnlocked = GameSaveData.StoryUnlockedLibrary;
        bool hasMap = GameSaveData.StoryHasScholarMap;

        if (librarySealVisual != null) librarySealVisual.SetActive(!libUnlocked);
        if (libraryDoorLight != null)
        {
            libraryDoorLight.color = libUnlocked ? new Color(1f, 0.80f, 0.36f) : new Color(0.72f, 0.44f, 1f);
            libraryDoorLight.intensity = libUnlocked ? 3.4f : 2.6f;
        }

        if (libraryDoorInteractable != null)
        {
            libraryDoorInteractable.promptLabel = libUnlocked
                ? "ENTER THE FORBIDDEN LIBRARY"
                : "BREAK ROYAL SEAL WITH YOUR POWER";
            libraryDoorInteractable.secondarySubtitle = libUnlocked
                ? "Chapter 1 • Search for the Scholar's Journal"
                : "Your royal blood resonates with the ancient mark";
            libraryDoorInteractable.accentColor = libUnlocked
                ? new Color(1f, 0.86f, 0.40f)
                : new Color(0.76f, 0.50f, 1f);
        }

        if (eastGateClosedVisual != null) eastGateClosedVisual.SetActive(!hasMap);
        if (eastGateBlockingCollider != null) eastGateBlockingCollider.enabled = !hasMap;
        if (eastGateInteractable != null) eastGateInteractable.interactableEnabled = !hasMap;

        if (palaceGuardInteractable != null)
        {
            palaceGuardInteractable.secondarySubtitle = libUnlocked
                ? "\"The ancient mark answered your blood...\""
                : "Royal Palace Guard";
        }

        if (outsideShatterVisual != null)
        {
            outsideShatterVisual.SetPortalActive(true);
        }

        RefreshBannerText();
    }

    void RefreshBannerText()
    {
        if (locationText == null || objectiveText == null) return;

        if (GameSaveData.StoryHasScholarMap)
        {
            locationText.text = "CHAPTER I — THE OUTER RUINS (THE SHATTER)";
            objectiveText.text = "OBJECTIVE: Follow the Scholar's Map past the Eastern Palace Gate and step into THE SHATTER";
        }
        else if (GameSaveData.StoryUnlockedLibrary)
        {
            locationText.text = "CHAPTER I — THE ROYAL PALACE";
            objectiveText.text = "OBJECTIVE: Enter the Forbidden Library and recover the Scholar's Journal";
        }
        else
        {
            locationText.text = "CHAPTER 0 — THE KINGDOM (UPPER WORLD)";
            objectiveText.text = "OBJECTIVE: Speak with the townspeople and reach the Forbidden Library in the Royal Palace (east)";
        }
    }

    // ==================== INTERACTABLE HANDLERS ====================

    void HandleMother(WorldInteractable item)
    {
        GameSaveData.StoryMetMother = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "KINGDOM TOWN • THE MOTHER'S TABLE",
            "A Table Set for Three",
            MotherBody,
            new Color(0.95f, 0.78f, 0.42f));
    }

    void HandleBoy(WorldInteractable item)
    {
        GameSaveData.StoryMetBoy = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "KINGDOM SQUARE • THE CRYING BOY",
            "Grief Without a Name",
            BoyBody,
            new Color(0.58f, 0.82f, 1f));
    }

    void HandleDrawing(WorldInteractable item)
    {
        GameSaveData.StorySawFamilyDrawing = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "ROYAL PALACE • CHILD'S DRAWING",
            "The Scratched-Out Face",
            DrawingBody,
            new Color(0.92f, 0.68f, 0.42f));
    }

    void HandleGuard(WorldInteractable item)
    {
        GameSaveData.StoryTalkedToGuard = true;
        StoryDialogueUI.Instance?.PlayCue(true);
        if (GameSaveData.StoryHasScholarMap)
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "ROYAL GUARD",
                "\"The Eastern Gate is unlocked, Your Highness... please, whatever waits in the ruins, come back safe.\"",
                5.0f,
                new Color(0.76f, 0.88f, 1f));
        }
        else if (GameSaveData.StoryUnlockedLibrary)
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "ROYAL GUARD",
                "\"By the crowns — the ancient seal answered your royal blood! The Scholar went inside weeks ago and never came out.\"",
                5.5f,
                new Color(0.96f, 0.86f, 0.54f));
        }
        else
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "ROYAL GUARD",
                "\"The old library is forbidden by royal law, my Prince. No one may enter — not even you.\"",
                5.5f,
                new Color(0.95f, 0.78f, 0.45f));
        }
    }

    void HandleLibraryDoor(WorldInteractable item)
    {
        var ui = StoryDialogueUI.Instance;
        if (!GameSaveData.StoryUnlockedLibrary)
        {
            // First awakening of the Prince's royal power!
            GameSaveData.StoryUnlockedLibrary = true;
            GameFeel.Shake(0.38f);
            ui?.PlayCue(true);

            Vector3 p = libraryDoorInteractable.transform.position + new Vector3(0f, 3.0f, -0.3f);
            FXKit.Sparkle(p, 3.2f, new Color(0.76f, 0.54f, 1f), 18f);
            for (int i = 0; i < 18; i++)
            {
                FXKit.SoulMote(p + new Vector3(Random.Range(-2.2f, 2.2f), Random.Range(-1.5f, 2.0f), 0f),
                               new Color(0.95f, 0.84f, 0.45f), 1.0f);
            }

            RefreshWorldState();
            ui?.ShowWhisper(
                "ROYAL SEAL SHATTERED",
                "Your royal blood answers the ancient mark — the Forbidden Library stands open! Press [E] to enter.",
                5.5f,
                new Color(1f, 0.88f, 0.46f));
            return;
        }

        GameSaveData.StoryReturningFromLibrary = true;
        ui?.PlayCue(true);
        ui?.FadeAndLoadScene(
            librarySceneName,
            "CHAPTER I — THE FORBIDDEN LIBRARY",
            "Uncover the Scholar's Journal and learn the secret of the Shatter",
            preservePlayerState: true);
    }

    void HandleEastGate(WorldInteractable item)
    {
        StoryDialogueUI.Instance?.PlayCue(false);
        StoryDialogueUI.Instance?.ShowWhisper(
            "EASTERN PALACE GATE (LOCKED)",
            "The road to the old ruins is sealed. Search the Forbidden Library for the Scholar's journal and map first.",
            4.8f,
            new Color(0.92f, 0.78f, 0.48f));
    }

    void HandleOutsideShatter(WorldInteractable item)
    {
        GameSaveData.StoryEnteredShatter = true;
        GameSaveData.StoryReturningFromForest = false;
        GameSaveData.StoryReturningFromCrypt = false;
        GameFeel.Shake(0.45f);
        if (outsideShatterCenter != null)
        {
            FXKit.Sparkle(outsideShatterCenter.position, 3.8f, Color.white, 20f);
        }
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndLoadScene(
            caveHubSceneName,
            "CHAPTER II — THE SHATTER",
            "You look back at the sunlit palace one last time... and step through the fracture.",
            preservePlayerState: true);
    }

    // ==================== BANNER UI ====================

    void BuildBanner()
    {
        var canvasGO = new GameObject("KingdomTownBanner Canvas", typeof(Canvas), typeof(CanvasScaler));
        bannerCanvas = canvasGO.GetComponent<Canvas>();
        bannerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        bannerCanvas.sortingOrder = 95;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");

        locationText = CreateTopText("TownTitle", canvasGO.transform, new Vector2(0f, -24f), new Vector2(980f, 32f), 22, FontStyle.Bold, new Color(1f, 0.94f, 0.74f), f);
        objectiveText = CreateTopText("TownObj", canvasGO.transform, new Vector2(0f, -52f), new Vector2(1140f, 24f), 14, FontStyle.Normal, new Color(0.92f, 0.94f, 0.98f, 0.95f), f);
    }

    static Text CreateTopText(string name, Transform parent, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, Font font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var txt = go.GetComponent<Text>();
        txt.font = font;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color = col;
        txt.raycastTarget = false;
        var sh = go.GetComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
        sh.effectDistance = new Vector2(1.5f, -1.5f);
        return txt;
    }
}
