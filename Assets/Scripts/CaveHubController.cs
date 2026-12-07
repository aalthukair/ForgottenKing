using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Orchestrates Chapter 2: The Shatter (Cave Hub).
/// Manages the Prince's landing point, the closed entry Shatter, the Scholar's letters
/// (before &amp; after Arena 1), the Forgotten silhouettes in the shadows, the colossal
/// Sealed Chamber Door with 3 keyholes, and the 3 Arena Portals (Dead Forest active;
/// Sunken Crypt and Ember Spire dormant).
/// </summary>
public class CaveHubController : MonoBehaviour
{
    [Header("Spawn Points")]
    public Transform entrySpawnPoint;
    public Transform returnFromForestSpawnPoint;

    [Header("Interactables")]
    public WorldInteractable closedShatterInteractable;
    public WorldInteractable scholarLetterInteractable;
    public WorldInteractable sealedDoorInteractable;
    public WorldInteractable portal1ForestInteractable;
    public WorldInteractable portal2CryptInteractable;
    public WorldInteractable portal3SpireInteractable;
    public WorldInteractable[] forgottenInteractables;

    [Header("Visuals & Lighting")]
    public PortalVisualController closedShatterVisual;
    public PortalVisualController portal1Visual;
    public PortalVisualController portal2Visual;
    public PortalVisualController portal3Visual;
    public SpriteRenderer[] keyholeRenderers;
    public SpriteRenderer scholarLetterGlow;
    public Transform[] forgottenFigures;
    public Light[] chamberLights;
    public Light[] hopeLights;

    [Header("Scene Links")]
    public string deadForestSceneName = "DeadForest";

    Canvas hubBannerCanvas;
    Text hubLocationText;
    Text hubObjectiveText;
    bool introWhisperShown;
    float hopeMoteTimer;

    const string Letter1Body =
        "\"To whoever follows me: you cannot go back the way you came. The shatter only opens one way. " +
        "This world is a lock, and we are inside it. To leave, you must solve its puzzle.\n\n" +
        "I have found three doors. Behind each one is a piece of the truth, and a key. " +
        "I am going through the first. If you find this, I am already ahead of you.\n\n" +
        "Do not trust the voice in the dark.\"\n— The Scholar";

    const string Letter2Body =
        "\"I found the same order you did. So the King is real, and he is hungry. " +
        "Every person we lost was taken to feed him.\n\n" +
        "I am going to the second door. I need to know who this King is. " +
        "Keep the keys safe. They are the only thing he fears.\"\n— The Scholar";

    void Awake()
    {
        StoryDialogueUI.EnsureInCurrentScene();
        BuildHubBanner();
    }

    void OnEnable()
    {
        if (closedShatterInteractable != null) closedShatterInteractable.Interacted += HandleClosedShatter;
        if (scholarLetterInteractable != null) scholarLetterInteractable.Interacted += HandleScholarLetter;
        if (sealedDoorInteractable != null) sealedDoorInteractable.Interacted += HandleSealedDoor;
        if (portal1ForestInteractable != null) portal1ForestInteractable.Interacted += HandlePortal1Forest;
        if (portal2CryptInteractable != null) portal2CryptInteractable.Interacted += HandlePortal2Crypt;
        if (portal3SpireInteractable != null) portal3SpireInteractable.Interacted += HandlePortal3Spire;

        if (forgottenInteractables != null)
        {
            for (int i = 0; i < forgottenInteractables.Length; i++)
            {
                if (forgottenInteractables[i] != null)
                    forgottenInteractables[i].Interacted += HandleForgotten;
            }
        }
    }

    void OnDisable()
    {
        if (closedShatterInteractable != null) closedShatterInteractable.Interacted -= HandleClosedShatter;
        if (scholarLetterInteractable != null) scholarLetterInteractable.Interacted -= HandleScholarLetter;
        if (sealedDoorInteractable != null) sealedDoorInteractable.Interacted -= HandleSealedDoor;
        if (portal1ForestInteractable != null) portal1ForestInteractable.Interacted -= HandlePortal1Forest;
        if (portal2CryptInteractable != null) portal2CryptInteractable.Interacted -= HandlePortal2Crypt;
        if (portal3SpireInteractable != null) portal3SpireInteractable.Interacted -= HandlePortal3Spire;

        if (forgottenInteractables != null)
        {
            for (int i = 0; i < forgottenInteractables.Length; i++)
            {
                if (forgottenInteractables[i] != null)
                    forgottenInteractables[i].Interacted -= HandleForgotten;
            }
        }
    }

    void OnDestroy()
    {
        if (hubBannerCanvas != null) Destroy(hubBannerCanvas.gameObject);
    }

    void Start()
    {
        PositionPlayer();
        RefreshHubVisuals();
        GameSaveData.SavedSceneName = "CaveHub";
    }

    void PositionPlayer()
    {
        var player = FindAnyObjectByType<PlayerController>();
        if (player == null) return;

        bool returning = GameSaveData.StoryReturningFromForest;
        GameSaveData.StoryReturningFromForest = false;

        Transform targetSpawn = returning && returnFromForestSpawnPoint != null
            ? returnFromForestSpawnPoint
            : entrySpawnPoint;

        if (targetSpawn != null)
        {
            var rb = player.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = targetSpawn.position;
                rb.linearVelocity = Vector3.zero;
            }
            player.transform.position = targetSpawn.position;
            player.SetFacing(returning ? -1 : 1);
        }
    }

    void Update()
    {
        bool menuOpen = GameMenuUI.Instance != null && GameMenuUI.Instance.CurrentView != GameMenuUI.MenuView.None;
        if (hubBannerCanvas != null)
        {
            bool show = !menuOpen && !StoryDialogueUI.IsModalOpen;
            if (hubBannerCanvas.gameObject.activeSelf != show)
                hubBannerCanvas.gameObject.SetActive(show);
        }

        if (!introWhisperShown && !GameMenuUI.IsGameplayBlocked)
        {
            introWhisperShown = true;
            TriggerArrivalWhisper();
        }

        // Subtle pulse on Scholar's letter glow when unread
        if (scholarLetterGlow != null)
        {
            bool hasUnread = (!GameSaveData.StoryReadCaveLetter1 && !GameSaveData.StoryHasKey1)
                             || (GameSaveData.StoryHasKey1 && !GameSaveData.StoryReadCaveLetter2);
            float pulse = hasUnread ? (0.65f + 0.35f * Mathf.Sin(Time.time * 4.5f)) : 0.25f;
            var c = hasUnread ? new Color(1f, 0.85f, 0.35f, pulse) : new Color(0.7f, 0.72f, 0.8f, pulse);
            scholarLetterGlow.color = c;
        }

        // Subtle hope motes rise around the Forgotten and Sealed Door once Key 1 is placed
        if (GameSaveData.StoryPlacedKey1 && !GameMenuUI.IsGameplayBlocked)
        {
            hopeMoteTimer -= Time.deltaTime;
            if (hopeMoteTimer <= 0f)
            {
                hopeMoteTimer = 0.55f;
                if (sealedDoorInteractable != null)
                {
                    Vector3 p = sealedDoorInteractable.transform.position + new Vector3(Random.Range(-2.5f, 2.5f), Random.Range(0.4f, 3.2f), -0.3f);
                    FXKit.SoulMote(p, new Color(1f, 0.86f, 0.42f), 0.85f);
                }
            }
        }
    }

    void TriggerArrivalWhisper()
    {
        var ui = StoryDialogueUI.Instance;
        if (ui == null) return;

        if (GameSaveData.StoryHasKey1 && !GameSaveData.StoryPlacedKey1)
        {
            ui.ShowWhisper(
                "KEY I OBTAINED",
                "Bring Key I to the Sealed Chamber Door at the center of the cave.",
                5.5f,
                new Color(1f, 0.86f, 0.38f));
        }
        else if (GameSaveData.StoryPlacedKey1 && !GameSaveData.StoryReadCaveLetter2)
        {
            ui.ShowWhisper(
                "THE CAVE STIRS",
                "Key I glows in the Royal Door. A second letter from the Scholar awaits you.",
                5.0f,
                new Color(0.55f, 0.92f, 0.82f));
        }
        else if (!GameSaveData.StoryReadCaveLetter1)
        {
            ui.ShowWhisper(
                "CHAPTER 2 — THE SHATTER",
                "You wake on cold stone. The shatter behind you has sealed. A letter is pinned ahead...",
                5.5f,
                new Color(0.68f, 0.84f, 1f));
        }
    }

    void RefreshHubVisuals()
    {
        bool hasKey1 = GameSaveData.StoryHasKey1;
        bool placedKey1 = GameSaveData.StoryPlacedKey1;

        // Keyhole sockets on the Sealed Door
        if (keyholeRenderers != null)
        {
            for (int i = 0; i < keyholeRenderers.Length; i++)
            {
                if (keyholeRenderers[i] == null) continue;
                bool lit = (i == 0 && placedKey1);
                keyholeRenderers[i].color = lit
                    ? new Color(1f, 0.88f, 0.35f, 1f)
                    : new Color(0.18f, 0.20f, 0.28f, 0.92f);
            }
        }

        // Cave lights brighten when Key 1 is placed in the Sealed Door
        if (chamberLights != null)
        {
            for (int i = 0; i < chamberLights.Length; i++)
            {
                if (chamberLights[i] == null) continue;
                chamberLights[i].intensity = placedKey1 ? 5.2f : 1.6f;
                chamberLights[i].color = placedKey1
                    ? new Color(1f, 0.82f, 0.42f)
                    : new Color(0.45f, 0.62f, 0.95f);
            }
        }

        if (hopeLights != null)
        {
            for (int i = 0; i < hopeLights.Length; i++)
            {
                if (hopeLights[i] == null) continue;
                hopeLights[i].intensity = placedKey1 ? 3.0f : 0.7f;
            }
        }

        // The Forgotten turn toward the Sealed Door once Key 1 is placed (a small sign of hope!)
        if (forgottenFigures != null && sealedDoorInteractable != null)
        {
            float doorX = sealedDoorInteractable.transform.position.x;
            for (int i = 0; i < forgottenFigures.Length; i++)
            {
                var f = forgottenFigures[i];
                if (f == null) continue;
                var s = f.localScale;
                float magX = Mathf.Abs(s.x);
                if (placedKey1)
                {
                    float dirToDoor = f.position.x <= doorX ? 1f : -1f;
                    f.localScale = new Vector3(dirToDoor * magX, s.y, s.z);
                }
            }
        }

        // Update interactable prompts dynamically
        if (scholarLetterInteractable != null)
        {
            scholarLetterInteractable.promptLabel = hasKey1 ? "READ SCHOLAR'S NEW LETTER" : "READ SCHOLAR'S LETTER";
            scholarLetterInteractable.secondarySubtitle = hasKey1
                ? (GameSaveData.StoryReadCaveLetter2 ? "Letter II • Re-read" : "New message pinned to the stone")
                : (GameSaveData.StoryReadCaveLetter1 ? "Letter I • Re-read" : "Pinned to the rock with a dagger");
        }

        if (sealedDoorInteractable != null)
        {
            if (hasKey1 && !placedKey1)
            {
                sealedDoorInteractable.promptLabel = "PLACE KEY I IN SEALED DOOR";
                sealedDoorInteractable.secondarySubtitle = "Unlock the first royal keyhole";
                sealedDoorInteractable.accentColor = new Color(1f, 0.88f, 0.35f, 1f);
            }
            else if (placedKey1)
            {
                sealedDoorInteractable.promptLabel = "INSPECT THE KING'S CHAMBER DOOR";
                sealedDoorInteractable.secondarySubtitle = "1 / 3 Keys Placed • Two Arenas remain sealed";
                sealedDoorInteractable.accentColor = new Color(0.95f, 0.80f, 0.42f, 1f);
            }
            else
            {
                sealedDoorInteractable.promptLabel = "INSPECT SEALED DOOR";
                sealedDoorInteractable.secondarySubtitle = "0 / 3 Keys Placed";
                sealedDoorInteractable.accentColor = new Color(0.65f, 0.72f, 0.90f, 1f);
            }
        }

        if (portal1ForestInteractable != null)
        {
            portal1ForestInteractable.promptLabel = "ENTER THE DEAD FOREST";
            portal1ForestInteractable.secondarySubtitle = hasKey1
                ? "Arena I • CLEARED ✓ (Key I & Clue I found)"
                : "Arena I • 5 Levels • Clue I & Key I";
        }

        if (portal1Visual != null)
        {
            portal1Visual.SetPortalActive(true);
        }
        if (portal2Visual != null) portal2Visual.SetPortalActive(false);
        if (portal3Visual != null) portal3Visual.SetPortalActive(false);

        RefreshHubBannerText();
    }

    void RefreshHubBannerText()
    {
        if (hubLocationText == null || hubObjectiveText == null) return;
        hubLocationText.text = "CHAPTER II — THE SHATTER (CAVE HUB)";

        if (!GameSaveData.StoryReadCaveLetter1 && !GameSaveData.StoryHasKey1)
        {
            hubObjectiveText.text = "OBJECTIVE: Read the Scholar's letter, then enter Arena I — The Dead Forest";
        }
        else if (!GameSaveData.StoryHasKey1)
        {
            hubObjectiveText.text = "OBJECTIVE: Enter the Dead Forest portal (right) • Clear 5 levels for Clue I & Key I";
        }
        else if (!GameSaveData.StoryPlacedKey1)
        {
            hubObjectiveText.text = "OBJECTIVE: Place Key I into the Sealed Chamber Door at the center of the cave";
        }
        else if (!GameSaveData.StoryReadCaveLetter2)
        {
            hubObjectiveText.text = "OBJECTIVE: Read the Scholar's new letter left by the campfire (1 / 3 Keys placed)";
        }
        else
        {
            hubObjectiveText.text = "KEY I PLACED (1 / 3) • Clue I recovered — Press [J] to inspect your Story Journal";
        }
    }

    // ==================== INTERACTABLE HANDLERS ====================

    void HandleClosedShatter(WorldInteractable item)
    {
        StoryDialogueUI.Instance?.PlayCue(false);
        StoryDialogueUI.Instance?.ShowWhisper(
            "THE SHATTER",
            "The rift behind you has closed. Only breaking the King's lock can open the way home.",
            4.5f,
            new Color(0.62f, 0.80f, 1f));
    }

    void HandleScholarLetter(WorldInteractable item)
    {
        var ui = StoryDialogueUI.Instance;
        if (ui == null)
        {
            Debug.LogWarning("[Interact] Scholar letter: StoryDialogueUI.Instance is null, cannot show the letter.");
            return;
        }

        if (GameSaveData.StoryHasKey1)
        {
            GameSaveData.StoryReadCaveLetter2 = true;
            ui.ShowDocument(
                "SCHOLAR'S LETTER II • AFTER THE DEAD FOREST",
                "The King Is Hungry",
                Letter2Body,
                new Color(0.35f, 0.82f, 0.65f),
                RefreshHubVisuals);
        }
        else
        {
            GameSaveData.StoryReadCaveLetter1 = true;
            ui.ShowDocument(
                "SCHOLAR'S LETTER I • THE SHATTER",
                "This World Is a Lock",
                Letter1Body,
                new Color(0.86f, 0.68f, 0.30f),
                () =>
                {
                    RefreshHubVisuals();
                    ui.ShowWhisper(
                        "ARENA I AWAITS",
                        "The Dead Forest portal glows to the east. Step through to seek the first clue and key.",
                        4.5f,
                        new Color(0.38f, 0.95f, 0.72f));
                });
        }
    }

    void HandleSealedDoor(WorldInteractable item)
    {
        var ui = StoryDialogueUI.Instance;
        if (ui == null) return;

        if (GameSaveData.StoryHasKey1 && !GameSaveData.StoryPlacedKey1)
        {
            GameSaveData.StoryPlacedKey1 = true;
            GameFeel.Shake(0.35f);
            ui.PlayCue(true);

            Vector3 doorPos = sealedDoorInteractable.transform.position;
            FXKit.Sparkle(doorPos + new Vector3(-1.35f, 3.0f, -0.4f), 2.4f, new Color(1f, 0.88f, 0.36f), 16f);
            for (int i = 0; i < 16; i++)
            {
                FXKit.SoulMote(doorPos + new Vector3(Random.Range(-3.2f, 3.2f), Random.Range(0.5f, 4.5f), -0.3f),
                               new Color(1f, 0.86f, 0.38f), 1f);
            }

            RefreshHubVisuals();

            ui.ShowWhisper(
                "VOICE IN THE DARK",
                "\"You found my order... my servants only bring me what is mine, little prince.\"  (Key I Placed — The Forgotten stir!)",
                6.5f,
                new Color(0.82f, 0.42f, 1f));
        }
        else if (GameSaveData.StoryPlacedKey1)
        {
            ui.PlayCue(true);
            ui.ShowWhisper(
                "THE KING'S CHAMBER DOOR (1 / 3 KEYS)",
                "Key I burns warmly in the left lock. Two more keys from the Sunken Crypt and Ember Spire are needed.",
                5.0f,
                new Color(1f, 0.86f, 0.42f));
        }
        else
        {
            ui.PlayCue(false);
            ui.ShowWhisper(
                "THE KING'S CHAMBER DOOR (0 / 3 KEYS)",
                "Three empty keyholes stare from the ancient royal stone. Seek Key I inside the Dead Forest.",
                4.8f,
                new Color(0.68f, 0.76f, 0.94f));
        }
    }

    void HandlePortal1Forest(WorldInteractable item)
    {
        GameSaveData.StoryReturningFromForest = true;
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndLoadScene(
            deadForestSceneName,
            "ARENA I — THE DEAD FOREST",
            "Chapter 3 • Clear all 5 levels to recover Clue I and Key I",
            preservePlayerState: true);
    }

    void HandlePortal2Crypt(WorldInteractable item)
    {
        StoryDialogueUI.Instance?.PlayCue(false);
        StoryDialogueUI.Instance?.ShowWhisper(
            "ARENA II — THE SUNKEN CRYPT",
            "This portal lies dormant in the dark. Only the Dead Forest rift is open right now.",
            4.2f,
            new Color(0.45f, 0.65f, 1f));
    }

    void HandlePortal3Spire(WorldInteractable item)
    {
        StoryDialogueUI.Instance?.PlayCue(false);
        StoryDialogueUI.Instance?.ShowWhisper(
            "ARENA III — THE EMBER SPIRE",
            "This portal lies dormant in the dark. Only the Dead Forest rift is open right now.",
            4.2f,
            new Color(1f, 0.48f, 0.25f));
    }

    void HandleForgotten(WorldInteractable item)
    {
        if (GameSaveData.StoryPlacedKey1)
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "THE FORGOTTEN",
                "Their heads have turned toward the lit Royal Door... a faint spark of memory lingers.",
                4.2f,
                new Color(0.82f, 0.92f, 1f));
        }
        else
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "THE FORGOTTEN",
                "Empty eyes stare silently into the dark. No voice answers when you call to them.",
                4.2f,
                new Color(0.66f, 0.70f, 0.80f));
        }
    }

    // ==================== TOP LOCATION BANNER ====================

    void BuildHubBanner()
    {
        var canvasGO = new GameObject("CaveHubBanner Canvas", typeof(Canvas), typeof(CanvasScaler));
        hubBannerCanvas = canvasGO.GetComponent<Canvas>();
        hubBannerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hubBannerCanvas.sortingOrder = 95;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");

        hubLocationText = CreateTopText("HubTitle", canvasGO.transform, new Vector2(0f, -24f), new Vector2(960f, 32f), 22, FontStyle.Bold, new Color(0.94f, 0.86f, 0.64f), f);
        hubObjectiveText = CreateTopText("HubObj", canvasGO.transform, new Vector2(0f, -52f), new Vector2(1060f, 24f), 14, FontStyle.Normal, new Color(0.76f, 0.82f, 0.90f, 0.94f), f);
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
