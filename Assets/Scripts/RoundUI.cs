using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Runtime HUD overlay for the rounds system: displays the current round and remaining
/// enemy counter in the top-right corner, plus a center-screen banner for round starts,
/// round clears / intermission countdowns, victory, and game over.
///
/// Built at runtime with zero scene wiring required, matching <see cref="HurtScreenFX"/>
/// and <see cref="ElementWheel"/>. Runs on unscaled time so it stays responsive during
/// time warp and hitstop.
/// </summary>
public class RoundUI : MonoBehaviour
{
    [Header("Source")]
    public SpawnController spawner;

    [Header("Banner Timing")]
    [Tooltip("Seconds a round-start banner stays visible before fading out.")]
    public float roundStartBannerDuration = 2.0f;
    [Tooltip("Fade-in / fade-out speed for the center banner.")]
    public float bannerFadeSpeed = 4f;

    [Header("Colors")]
    public Color roundTextColor = new Color(0.96f, 0.92f, 0.84f, 1f);
    public Color enemyCountColor = new Color(0.95f, 0.42f, 0.35f, 1f);
    public Color bannerTitleColor = new Color(0.98f, 0.93f, 0.82f, 1f);
    public Color bannerClearedColor = new Color(0.65f, 0.95f, 0.72f, 1f);
    public Color bannerDefeatColor = new Color(0.92f, 0.22f, 0.22f, 1f);
    public Color bannerSubColor = new Color(0.85f, 0.85f, 0.90f, 0.92f);

    Canvas canvas;
    Text cornerRoundText;
    Text cornerEnemiesText;
    CanvasGroup bannerGroup;
    Text bannerTitle;
    Text bannerSubtitle;

    Font uiFont;
    Font bannerFont;
    float bannerHoldTimer;
    bool bannerPersistent;
    float bannerAlpha;
    bool subscribed;

    void Awake()
    {
        BuildUI();
        if (spawner == null) spawner = SpawnController.Instance ?? Object.FindAnyObjectByType<SpawnController>();
        Subscribe();
        RefreshCorner();
    }

    void OnEnable()
    {
        Subscribe();
    }

    void OnDisable()
    {
        Unsubscribe();
    }

    void OnDestroy()
    {
        Unsubscribe();
    }

    public void Bind(SpawnController controller)
    {
        if (spawner == controller && subscribed) return;
        Unsubscribe();
        spawner = controller;
        Subscribe();
        RefreshCorner();
    }

    /// <summary>Shows or hides the round HUD overlay (used while the main menu or end screen is active).</summary>
    public void SetVisible(bool visible)
    {
        if (canvas != null) canvas.enabled = visible;
    }

    void Subscribe()
    {
        if (subscribed || spawner == null) return;
        spawner.OnRoundStarted += HandleRoundStarted;
        spawner.OnRoundCleared += HandleRoundCleared;
        spawner.OnEnemyCountChanged += HandleEnemyCountChanged;
        spawner.OnAllRoundsCompleted += HandleAllRoundsCompleted;
        spawner.OnGameOver += HandleGameOver;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed || spawner == null) return;
        spawner.OnRoundStarted -= HandleRoundStarted;
        spawner.OnRoundCleared -= HandleRoundCleared;
        spawner.OnEnemyCountChanged -= HandleEnemyCountChanged;
        spawner.OnAllRoundsCompleted -= HandleAllRoundsCompleted;
        spawner.OnGameOver -= HandleGameOver;
        subscribed = false;
    }

    void BuildUI()
    {
        // Counters and small labels are caps; the centre banners are set in the Display
        // face by CreateText, which picks on size.
        uiFont = GameFonts.Heading;
        bannerFont = GameFonts.Display;
        if (uiFont == null) uiFont = GameFonts.Fallback;
        if (bannerFont == null) bannerFont = uiFont;

        var canvasGO = new GameObject("RoundUI Canvas", typeof(Canvas), typeof(CanvasScaler));
        canvasGO.transform.SetParent(transform, false);
        canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 110; // above HUD Canvas (100), below ElementWheel (200)

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Top-right corner HUD counter
        var cornerGO = new GameObject("CornerCounter", typeof(RectTransform));
        cornerGO.transform.SetParent(canvasGO.transform, false);
        var cornerRT = cornerGO.GetComponent<RectTransform>();
        cornerRT.anchorMin = cornerRT.anchorMax = new Vector2(1f, 1f);
        cornerRT.pivot = new Vector2(1f, 1f);
        cornerRT.anchoredPosition = new Vector2(-36f, -28f);
        cornerRT.sizeDelta = new Vector2(360f, 96f);

        cornerRoundText = CreateText("RoundLabel", cornerRT, 38, TextAnchor.UpperRight, roundTextColor, FontStyle.Bold);
        var roundRT = cornerRoundText.rectTransform;
        roundRT.anchorMin = new Vector2(0f, 0.5f);
        roundRT.anchorMax = new Vector2(1f, 1f);
        roundRT.offsetMin = Vector2.zero;
        roundRT.offsetMax = Vector2.zero;

        cornerEnemiesText = CreateText("EnemiesLabel", cornerRT, 24, TextAnchor.LowerRight, enemyCountColor, FontStyle.Bold);
        var enemiesRT = cornerEnemiesText.rectTransform;
        enemiesRT.anchorMin = new Vector2(0f, 0f);
        enemiesRT.anchorMax = new Vector2(1f, 0.5f);
        enemiesRT.offsetMin = Vector2.zero;
        enemiesRT.offsetMax = Vector2.zero;

        // Center-upper announcement banner
        var bannerGO = new GameObject("RoundBanner", typeof(RectTransform), typeof(CanvasGroup));
        bannerGO.transform.SetParent(canvasGO.transform, false);
        var bannerRT = bannerGO.GetComponent<RectTransform>();
        bannerRT.anchorMin = bannerRT.anchorMax = new Vector2(0.5f, 0.72f);
        bannerRT.pivot = new Vector2(0.5f, 0.5f);
        bannerRT.anchoredPosition = Vector2.zero;
        bannerRT.sizeDelta = new Vector2(900f, 150f);

        bannerGroup = bannerGO.GetComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;
        bannerGroup.interactable = false;

        bannerTitle = CreateText("BannerTitle", bannerRT, 64, TextAnchor.MiddleCenter, bannerTitleColor, FontStyle.Bold);
        var titleRT = bannerTitle.rectTransform;
        titleRT.anchorMin = new Vector2(0f, 0.38f);
        titleRT.anchorMax = new Vector2(1f, 1f);
        titleRT.offsetMin = Vector2.zero;
        titleRT.offsetMax = Vector2.zero;

        bannerSubtitle = CreateText("BannerSubtitle", bannerRT, 28, TextAnchor.UpperCenter, bannerSubColor, FontStyle.Normal);
        var subRT = bannerSubtitle.rectTransform;
        subRT.anchorMin = new Vector2(0f, 0f);
        subRT.anchorMax = new Vector2(1f, 0.38f);
        subRT.offsetMin = Vector2.zero;
        subRT.offsetMax = Vector2.zero;
    }

    Text CreateText(string name, RectTransform parent, int fontSize, TextAnchor alignment, Color color, FontStyle style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var txt = go.AddComponent<Text>();
        // Anything set this large is a banner, not a label, so it gets the Display face.
        txt.font = fontSize >= 40 && bannerFont != null ? bannerFont : uiFont;
        txt.fontSize = fontSize;
        txt.alignment = alignment;
        txt.color = color;
        txt.fontStyle = style;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;

        var shadow = go.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        shadow.effectDistance = new Vector2(2f, -2f);

        var outline = go.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.65f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);

        return txt;
    }

    void Update()
    {
        if (spawner == null) return;

        if (spawner.IsIntermission)
        {
            int secs = Mathf.CeilToInt(spawner.NextRoundCountdown);
            int nextRound = Mathf.Max(1, spawner.PendingRound);
            if (spawner.CurrentRound == 0)
            {
                bannerTitle.text = $"ROUND {nextRound}";
                bannerTitle.color = bannerTitleColor;
                bannerSubtitle.text = secs > 0 ? $"STARTING IN {secs}..." : "GET READY";
            }
            else
            {
                bannerTitle.text = $"ROUND {spawner.CurrentRound} CLEARED";
                bannerTitle.color = bannerClearedColor;
                bannerSubtitle.text = secs > 0 ? $"NEXT ROUND IN {secs}..." : $"ROUND {nextRound} INCOMING";
            }
            bannerPersistent = true;
            RefreshCorner();
        }

        float dt = Time.unscaledDeltaTime;
        float targetAlpha = 0f;
        if (bannerPersistent)
        {
            targetAlpha = 1f;
        }
        else if (bannerHoldTimer > 0f)
        {
            bannerHoldTimer -= dt;
            targetAlpha = 1f;
        }

        bannerAlpha = Mathf.MoveTowards(bannerAlpha, targetAlpha, bannerFadeSpeed * dt);
        if (bannerGroup != null) bannerGroup.alpha = bannerAlpha;
    }

    void HandleRoundStarted(int round)
    {
        ShowBanner($"ROUND {round}", $"{spawner.TotalEnemiesInRound} ENEMIES", bannerTitleColor, roundStartBannerDuration, false);
        RefreshCorner();
    }

    void HandleRoundCleared(int round)
    {
        if (spawner.maxRounds > 0 && round >= spawner.maxRounds) return;
        ShowBanner($"ROUND {round} CLEARED", "PREPARE FOR THE NEXT WAVE", bannerClearedColor, 0f, true);
        RefreshCorner();
    }

    void HandleEnemyCountChanged(int remaining, int total)
    {
        RefreshCorner();
    }

    void HandleAllRoundsCompleted(int finalRound)
    {
        if (GameMenuUI.Instance == null)
            ShowBanner("VICTORY", $"ALL {finalRound} ROUNDS CLEARED  •  {spawner.TotalKills} KILLS", bannerClearedColor, 0f, true);
        RefreshCorner();
    }

    void HandleGameOver(int roundReached)
    {
        if (GameMenuUI.Instance == null)
            ShowBanner("DEFEATED", $"REACHED ROUND {Mathf.Max(1, roundReached)}  •  {spawner.TotalKills} KILLS", bannerDefeatColor, 0f, true);
        RefreshCorner();
    }

    void ShowBanner(string title, string subtitle, Color titleColor, float duration, bool persistent)
    {
        if (bannerTitle != null)
        {
            bannerTitle.text = title;
            bannerTitle.color = titleColor;
        }
        if (bannerSubtitle != null)
        {
            bannerSubtitle.text = subtitle;
        }
        bannerPersistent = persistent;
        bannerHoldTimer = duration;
    }

    void RefreshCorner()
    {
        if (spawner == null || cornerRoundText == null || cornerEnemiesText == null) return;

        int displayRound = spawner.CurrentRound > 0 ? spawner.CurrentRound : Mathf.Max(1, spawner.PendingRound);
        cornerRoundText.text = spawner.maxRounds > 0
            ? $"ROUND {displayRound} / {spawner.maxRounds}"
            : $"ROUND {displayRound}";

        switch (spawner.State)
        {
            case RoundState.Intermission:
                cornerEnemiesText.text = $"NEXT WAVE IN {Mathf.CeilToInt(spawner.NextRoundCountdown)}s";
                cornerEnemiesText.color = bannerClearedColor;
                break;
            case RoundState.Victory:
                cornerEnemiesText.text = "ALL WAVES CLEARED";
                cornerEnemiesText.color = bannerClearedColor;
                break;
            case RoundState.GameOver:
                cornerEnemiesText.text = "DEFEATED";
                cornerEnemiesText.color = bannerDefeatColor;
                break;
            default:
                cornerEnemiesText.text = $"ENEMIES: {spawner.EnemiesRemaining}";
                cornerEnemiesText.color = enemyCountColor;
                break;
        }
    }
}
