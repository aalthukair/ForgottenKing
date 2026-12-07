using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Orchestrates Chapter 1: The Forbidden Library — a safe, vertical royal archive featuring
/// an interactive 2-lever Light Puzzle to unseal the Scholar's upper desk and all 4 canon
/// Scholar's Journal pages plus the Rough Map leading to the Outside Shatter.
/// </summary>
public class ForbiddenLibraryController : MonoBehaviour
{
    [Header("Spawn & Exit")]
    public Transform libraryEntrySpawn;
    public WorldInteractable exitDoorInteractable;
    public string kingdomTownSceneName = "KingdomTown";

    [Header("Light & Lever Puzzle")]
    public WorldInteractable lever1Interactable;
    public WorldInteractable lever2Interactable;
    public SpriteRenderer lever1Renderer;
    public SpriteRenderer lever2Renderer;
    public Sprite leverOnSprite;
    public GameObject deskWardVisual;
    public Light[] archivePuzzleLights;

    [Header("Scholar's Journal Pages & Desk")]
    public WorldInteractable page1Interactable;
    public WorldInteractable page2Interactable;
    public WorldInteractable page3Interactable;
    public WorldInteractable scholarDeskInteractable;
    public SpriteRenderer[] pageGlowRenderers;

    bool lever1Pulled;
    bool lever2Pulled;
    bool introShown;

    Canvas bannerCanvas;
    Text titleText;
    Text objectiveText;

    const string Page1Body =
        "\"Families are breaking. A woman asked me today if she ever had a son.\n\n" +
        "She had one. I knew him.\n\n" +
        "He is gone, and only I remember.\"\n— Scholar's Journal, Page I";

    const string Page2Body =
        "\"I found it. A shatter in the air, like broken glass in time and space. Behind it, darkness.\n\n" +
        "I threw a stone in. When I asked my student about the stone a minute later, he said I never had one.\"\n— Scholar's Journal, Page II";

    const string Page3Body =
        "\"Whoever enters the shatter is forgotten by the world.\n\n" +
        "Not dead. Forgotten.\n\n" +
        "I think the missing people are on the other side.\"\n— Scholar's Journal, Page III";

    const string Page4Body =
        "\"I will go there.\"\n\n" +
        "— Folded beneath the Scholar's final entry is a rough map marked in faded ink:\n" +
        "Past the Eastern Palace Gate, where the cobblestone ends in ancient ruins, the Shatter hangs open in the air.\n\n" +
        "SCHOLAR'S MAP OBTAINED — Return to the Palace and head east to find the Shatter!";

    void Awake()
    {
        StoryDialogueUI.EnsureInCurrentScene();
        BuildBanner();
    }

    void OnEnable()
    {
        if (exitDoorInteractable != null) exitDoorInteractable.Interacted += HandleExitDoor;
        if (lever1Interactable != null) lever1Interactable.Interacted += HandleLever1;
        if (lever2Interactable != null) lever2Interactable.Interacted += HandleLever2;
        if (page1Interactable != null) page1Interactable.Interacted += HandlePage1;
        if (page2Interactable != null) page2Interactable.Interacted += HandlePage2;
        if (page3Interactable != null) page3Interactable.Interacted += HandlePage3;
        if (scholarDeskInteractable != null) scholarDeskInteractable.Interacted += HandleScholarDesk;
    }

    void OnDisable()
    {
        if (exitDoorInteractable != null) exitDoorInteractable.Interacted -= HandleExitDoor;
        if (lever1Interactable != null) lever1Interactable.Interacted -= HandleLever1;
        if (lever2Interactable != null) lever2Interactable.Interacted -= HandleLever2;
        if (page1Interactable != null) page1Interactable.Interacted -= HandlePage1;
        if (page2Interactable != null) page2Interactable.Interacted -= HandlePage2;
        if (page3Interactable != null) page3Interactable.Interacted -= HandlePage3;
        if (scholarDeskInteractable != null) scholarDeskInteractable.Interacted -= HandleScholarDesk;
    }

    void OnDestroy()
    {
        if (bannerCanvas != null) Destroy(bannerCanvas.gameObject);
    }

    void Start()
    {
        var pc = FindAnyObjectByType<PlayerController>();
        if (pc != null && libraryEntrySpawn != null)
        {
            var rb = pc.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = libraryEntrySpawn.position;
                rb.linearVelocity = Vector3.zero;
            }
            pc.transform.position = libraryEntrySpawn.position;
            pc.SetFacing(1);
        }

        // If player already unlocked the map earlier, start with puzzle solved
        if (GameSaveData.StoryHasScholarMap)
        {
            lever1Pulled = true;
            lever2Pulled = true;
        }

        RefreshLibraryVisuals();
        GameSaveData.SavedSceneName = "ForbiddenLibrary";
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

        if (!introShown && !GameMenuUI.IsGameplayBlocked)
        {
            introShown = true;
            StoryDialogueUI.Instance?.ShowWhisper(
                "CHAPTER I — THE FORBIDDEN LIBRARY",
                "Dust drifts through the sunbeams. Collect the Scholar's pages and pull both archive levers to unseal the upper study.",
                5.8f,
                new Color(1f, 0.88f, 0.50f));
        }

        // Gentle glow pulse on unread journal pages
        if (pageGlowRenderers != null)
        {
            bool[] read =
            {
                GameSaveData.StoryReadLibPage1,
                GameSaveData.StoryReadLibPage2,
                GameSaveData.StoryReadLibPage3,
                GameSaveData.StoryReadLibPage4
            };
            for (int i = 0; i < pageGlowRenderers.Length && i < read.Length; i++)
            {
                if (pageGlowRenderers[i] == null) continue;
                float a = read[i] ? 0.22f : (0.60f + 0.35f * Mathf.Sin(Time.time * 4.2f + i));
                pageGlowRenderers[i].color = new Color(1f, 0.88f, 0.40f, a);
            }
        }
    }

    int LeversPulledCount => (lever1Pulled ? 1 : 0) + (lever2Pulled ? 1 : 0);

    void RefreshLibraryVisuals()
    {
        bool deskUnlocked = lever1Pulled && lever2Pulled;

        if (lever1Pulled && lever1Renderer != null && leverOnSprite != null) lever1Renderer.sprite = leverOnSprite;
        if (lever2Pulled && lever2Renderer != null && leverOnSprite != null) lever2Renderer.sprite = leverOnSprite;
        if (lever1Interactable != null)
        {
            lever1Interactable.promptLabel = lever1Pulled ? "ARCHIVE LEVER I (PULLED)" : "PULL ARCHIVE LEVER I";
            lever1Interactable.secondarySubtitle = lever1Pulled ? "Light conduit active ✓" : "Ignite the western archive light";
            lever1Interactable.interactableEnabled = !lever1Pulled;
        }
        if (lever2Interactable != null)
        {
            lever2Interactable.promptLabel = lever2Pulled ? "ARCHIVE LEVER II (PULLED)" : "PULL ARCHIVE LEVER II";
            lever2Interactable.secondarySubtitle = lever2Pulled ? "Light conduit active ✓" : "Ignite the eastern archive light";
            lever2Interactable.interactableEnabled = !lever2Pulled;
        }

        if (deskWardVisual != null) deskWardVisual.SetActive(!deskUnlocked);

        if (archivePuzzleLights != null)
        {
            int count = LeversPulledCount;
            for (int i = 0; i < archivePuzzleLights.Length; i++)
            {
                if (archivePuzzleLights[i] == null) continue;
                archivePuzzleLights[i].intensity = count == 0 ? 1.5f : (count == 1 ? 3.2f : 5.0f);
                archivePuzzleLights[i].color = deskUnlocked ? new Color(1f, 0.88f, 0.48f) : new Color(0.95f, 0.72f, 0.34f);
            }
        }

        if (scholarDeskInteractable != null)
        {
            scholarDeskInteractable.promptLabel = deskUnlocked
                ? "READ SCHOLAR'S FINAL PAGE & MAP"
                : $"SCHOLAR'S DESK (SEALED — LEVERS {LeversPulledCount}/2)";
            scholarDeskInteractable.secondarySubtitle = deskUnlocked
                ? (GameSaveData.StoryHasScholarMap ? "Page IV & Rough Map claimed ✓" : "Unsealed — discover where the Scholar went")
                : "Pull both ground-floor archive levers to break the light ward";
            scholarDeskInteractable.accentColor = deskUnlocked
                ? new Color(1f, 0.88f, 0.38f)
                : new Color(0.76f, 0.56f, 1f);
        }

        if (exitDoorInteractable != null)
        {
            exitDoorInteractable.secondarySubtitle = GameSaveData.StoryHasScholarMap
                ? "Return to Palace — Eastern Gate to the Shatter is OPEN!"
                : "Return to the Royal Palace Courtyard";
        }

        if (titleText != null && objectiveText != null)
        {
            titleText.text = "CHAPTER I — THE FORBIDDEN LIBRARY";
            if (GameSaveData.StoryHasScholarMap)
            {
                objectiveText.text = "SCHOLAR'S MAP FOUND — Exit the Library (left) and head east to THE SHATTER!";
            }
            else if (!deskUnlocked)
            {
                objectiveText.text = $"OBJECTIVE: Pull Archive Levers ({LeversPulledCount}/2) to unseal the upper study • Journal Pages {GameSaveData.StoryLibPagesCount}/4";
            }
            else
            {
                objectiveText.text = $"OBJECTIVE: Climb to the Scholar's Desk (top gallery) to read the final page & map • Pages {GameSaveData.StoryLibPagesCount}/4";
            }
        }
    }

    // ==================== INTERACTABLE HANDLERS ====================

    void HandleLever1(WorldInteractable item)
    {
        if (lever1Pulled) return;
        lever1Pulled = true;
        OnLeverPulled(item.transform.position);
    }

    void HandleLever2(WorldInteractable item)
    {
        if (lever2Pulled) return;
        lever2Pulled = true;
        OnLeverPulled(item.transform.position);
    }

    void OnLeverPulled(Vector3 pos)
    {
        GameFeel.Shake(0.22f);
        StoryDialogueUI.Instance?.PlayCue(true);
        FXKit.Sparkle(pos + Vector3.up * 1.1f, 2.2f, new Color(1f, 0.86f, 0.40f), 16f);
        RefreshLibraryVisuals();

        if (lever1Pulled && lever2Pulled)
        {
            GameFeel.Shake(0.32f);
            if (scholarDeskInteractable != null)
                FXKit.Sparkle(scholarDeskInteractable.transform.position + Vector3.up * 1.4f, 3.0f, new Color(1f, 0.90f, 0.45f), 18f);
            StoryDialogueUI.Instance?.ShowWhisper(
                "UPPER STUDY UNSEALED",
                "Golden sunbeams flood the archive! Climb to the top gallery to inspect the Scholar's Desk.",
                5.2f,
                new Color(1f, 0.88f, 0.42f));
        }
        else
        {
            StoryDialogueUI.Instance?.ShowWhisper(
                "ARCHIVE LEVER ACTIVATED (1 / 2)",
                "One lantern conduit ignites. Find and pull the second lever on the opposite side of the floor.",
                4.5f,
                new Color(1f, 0.84f, 0.45f));
        }
    }

    void HandlePage1(WorldInteractable item)
    {
        GameSaveData.StoryReadLibPage1 = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "SCHOLAR'S JOURNAL • PAGE I",
            "Families Are Breaking",
            Page1Body,
            new Color(0.95f, 0.78f, 0.36f),
            RefreshLibraryVisuals);
    }

    void HandlePage2(WorldInteractable item)
    {
        GameSaveData.StoryReadLibPage2 = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "SCHOLAR'S JOURNAL • PAGE II",
            "A Shatter in Time and Space",
            Page2Body,
            new Color(0.62f, 0.84f, 1f),
            RefreshLibraryVisuals);
    }

    void HandlePage3(WorldInteractable item)
    {
        GameSaveData.StoryReadLibPage3 = true;
        StoryDialogueUI.Instance?.ShowDocument(
            "SCHOLAR'S JOURNAL • PAGE III",
            "Not Dead — Forgotten",
            Page3Body,
            new Color(0.76f, 0.58f, 1f),
            RefreshLibraryVisuals);
    }

    void HandleScholarDesk(WorldInteractable item)
    {
        if (!lever1Pulled || !lever2Pulled)
        {
            StoryDialogueUI.Instance?.PlayCue(false);
            StoryDialogueUI.Instance?.ShowWhisper(
                "STUDY WARD SEALED",
                $"Pull both archive levers on the ground floor first ({LeversPulledCount}/2 pulled) to unlock the Scholar's desk.",
                4.5f,
                new Color(0.78f, 0.56f, 1f));
            return;
        }

        GameSaveData.StoryReadLibPage4 = true;
        GameFeel.Shake(0.24f);
        StoryDialogueUI.Instance?.ShowDocument(
            "SCHOLAR'S JOURNAL • FINAL PAGE & MAP",
            "\"I Will Go There.\"",
            Page4Body,
            new Color(1f, 0.86f, 0.38f),
            () =>
            {
                RefreshLibraryVisuals();
                StoryDialogueUI.Instance?.ShowWhisper(
                    "PATH TO THE SHATTER UNLOCKED",
                    "Exit the Library (left) and walk past the open Eastern Palace Gate to find the Shatter!",
                    5.6f,
                    new Color(0.68f, 0.90f, 1f));
            });
    }

    void HandleExitDoor(WorldInteractable item)
    {
        GameSaveData.StoryReturningFromLibrary = true;
        StoryDialogueUI.Instance?.PlayCue(true);
        StoryDialogueUI.Instance?.FadeAndLoadScene(
            kingdomTownSceneName,
            "THE ROYAL PALACE — UPPER WORLD",
            GameSaveData.StoryHasScholarMap ? "Follow the Scholar's Map east to the Shatter" : "Returning to the Palace Courtyard",
            preservePlayerState: true);
    }

    void BuildBanner()
    {
        var canvasGO = new GameObject("ForbiddenLibraryBanner Canvas", typeof(Canvas), typeof(CanvasScaler));
        bannerCanvas = canvasGO.GetComponent<Canvas>();
        bannerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        bannerCanvas.sortingOrder = 95;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");

        titleText = CreateTopText("LibTitle", canvasGO.transform, new Vector2(0f, -24f), new Vector2(960f, 32f), 22, FontStyle.Bold, new Color(1f, 0.90f, 0.64f), f);
        objectiveText = CreateTopText("LibObj", canvasGO.transform, new Vector2(0f, -52f), new Vector2(1140f, 24f), 14, FontStyle.Normal, new Color(0.90f, 0.88f, 0.82f, 0.95f), f);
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
