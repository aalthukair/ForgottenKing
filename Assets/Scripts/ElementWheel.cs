using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// The stolen-ability wheel. Hold the wheel key (default F) and the four enemy signature
/// abilities bloom out of the centre of the screen, each showing its pixel-art emblem,
/// charge bar (0..4), and enemy origin. Hover an ability and release F (or click) to equip it
/// for casting with the Use Ability key (default Q).
///
/// Built at runtime rather than authored in the scene, reusing the colour-coded 5-state bar
/// sprites already wired on <see cref="slots"/> in the Inspector.
/// </summary>
public class ElementWheel : MonoBehaviour
{
    /// <summary>Legacy element slot kept serialized so scene assets keep their colour-coded bar art.</summary>
    [System.Serializable]
    public class Slot
    {
        public Element element = Element.Fire;
        public Sprite icon;
        [Tooltip("Bar art by amount held: index 0 = empty, index 4 = full.")]
        public Sprite[] barStates = new Sprite[5];
    }

    struct AbilityWedge
    {
        public EnemyAbilityType ability;
        public Sprite[] barStates;
        public RectTransform root;
        public Image selectedHalo;
        public Image icon;
        public Image bar;
        public Text nameLabel;
        public Text subLabel;
        public float scale;
    }

    [Header("Input")]
    public Key openKey = Key.F;

    [Header("Slots")]
    [Tooltip("Legacy element slots whose bar art is reused for matching stolen abilities.")]
    public Slot[] slots = new Slot[0];

    [Header("Layout")]
    [Tooltip("Distance from screen centre to each icon, in reference pixels.")]
    public float radius = 220f;
    public float iconSize = 96f;
    [Tooltip("Bar size. The art is 42x7, so multiples of that keep the pixels square.")]
    public Vector2 barSize = new Vector2(126f, 21f);
    [Tooltip("Gap between the bottom of an icon and its bar.")]
    public float barGap = 10f;
    [Tooltip("Unscaled seconds for the wheel to grow open or collapse.")]
    public float openTime = 0.13f;
    [Tooltip("Scale the wheel starts at when growing out of the centre.")]
    public float startScale = 0.35f;

    [Header("Hover")]
    public float hoverScale = 1.24f;
    [Tooltip("How much brighter a hovered icon gets.")]
    public float hoverGlow = 0.50f;
    [Tooltip("How quickly hover grow/glow eases.")]
    public float hoverLerp = 14f;
    [Tooltip("Dead zone around the centre where nothing is hovered.")]
    public float centreDeadZone = 62f;

    [Header("Full")]
    [Tooltip("Amount of charges that fills an ability bar.")]
    public int maxPerElement = 4;
    [Tooltip("Extra brightness pulsed onto a full ability's bar.")]
    public float fullGlow = 0.45f;
    public float fullGlowSpeed = 2.4f;

    [Header("Backdrop")]
    public Color backdropColor = new Color(0.03f, 0.03f, 0.06f, 0.62f);
    public float backdropScale = 1.95f;

    [Header("Blur")]
    [Tooltip("Blurs the world while the wheel is open.")]
    public bool blurBackground = true;
    [Range(0f, 1f)] public float blurAmount = 0.75f;
    [Tooltip("Blur strength. Gaussian depth of field is driven by this radius, NOT by the " +
             "volume weight - lowering blurAmount alone barely changes how soft it looks.")]
    [Range(0.1f, 1.5f)] public float blurRadius = 0.55f;

    [Header("Debug")]
    [Tooltip("Hold the wheel open without the keyboard, for testing with the Game view unfocused.")]
    public bool debugHoldOpen;

    [Header("Debug (read-only)")]
    public bool open;
    public Element hovered = Element.None;
    public EnemyAbilityType hoveredAbility = EnemyAbilityType.None;

    public static bool AnyWheelOpen { get; private set; }

    ElementAbsorber absorber;
    Canvas canvas;
    RectTransform root;
    Image backdrop;
    Text centerTitle;
    Text centerDesc;
    readonly List<AbilityWedge> abilityWedges = new List<AbilityWedge>();

    Volume blurVolume;
    DepthOfField dof;
    AudioSource uiSfxSource;
    AudioClip equipClip;
    AudioClip deniedClip;
    float shown;          // 0 closed, 1 open
    bool wasOpen;
    bool equippedThisOpen;

    static Sprite discSprite;
    static Sprite ringSprite;
    static Font cachedFont;

    public bool IsOpen => open;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        AnyWheelOpen = false;
        discSprite = null;
        ringSprite = null;
        cachedFont = null;
    }

    void Awake()
    {
        absorber = GetComponent<ElementAbsorber>();
        if (absorber == null) absorber = Object.FindFirstObjectByType<ElementAbsorber>();
        BuildAudio();
        Build();
        BuildBlur();
        Apply(0f);
    }

    void OnDisable()
    {
        if (open)
        {
            open = false;
            wasOpen = false;
            AnyWheelOpen = false;
        }
    }

    void OnDestroy()
    {
        AnyWheelOpen = false;
        if (canvas != null) Destroy(canvas.gameObject);
    }

    void BuildAudio()
    {
        var go = new GameObject("ElementWheel_SFX");
        go.transform.SetParent(transform, false);
        uiSfxSource = go.AddComponent<AudioSource>();
        uiSfxSource.playOnAwake = false;
        uiSfxSource.loop = false;
        uiSfxSource.spatialBlend = 0f;
        uiSfxSource.ignoreListenerPause = true;

        equipClip = Resources.Load<AudioClip>("Audio/Abilities/Equip");
        deniedClip = Resources.Load<AudioClip>("Audio/Abilities/Denied");
    }

    // ---------- construction ----------

    Sprite[] FindBarStatesFor(EnemyAbilityType ability)
    {
        Element want = EnemyAbilityCatalog.WheelBarElement(ability);
        if (slots != null)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && slots[i].element == want && slots[i].barStates != null && slots[i].barStates.Length > 0)
                    return slots[i].barStates;
            }
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && slots[i].barStates != null && slots[i].barStates.Length > 0)
                    return slots[i].barStates;
            }
        }
        return null;
    }

    void Build()
    {
        var canvasGO = new GameObject("ElementWheel Canvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(null);
        canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;              // above the HUD
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var rootGO = new GameObject("Wheel", typeof(RectTransform));
        rootGO.transform.SetParent(canvasGO.transform, false);
        root = rootGO.GetComponent<RectTransform>();
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = Vector2.one * (radius * 2f);

        // Soft disc behind everything, so the wheel reads as one object.
        var bgGO = new GameObject("Backdrop", typeof(RectTransform));
        bgGO.transform.SetParent(root, false);
        var bgRT = bgGO.GetComponent<RectTransform>();
        bgRT.anchorMin = bgRT.anchorMax = new Vector2(0.5f, 0.5f);
        bgRT.sizeDelta = Vector2.one * (radius * 2f * backdropScale);
        backdrop = bgGO.AddComponent<Image>();
        backdrop.sprite = MakeDisc(256);
        backdrop.color = backdropColor;
        backdrop.raycastTarget = false;

        // Centre info readout
        centerTitle = CreateWheelText("CenterTitle", root, new Vector2(0f, 22f), new Vector2(280f, 32f), 22, FontStyle.Bold);
        centerDesc = CreateWheelText("CenterDesc", root, new Vector2(0f, -18f), new Vector2(260f, 56f), 14, FontStyle.Normal);
        centerDesc.color = new Color(0.82f, 0.82f, 0.88f, 0.92f);

        var abilities = EnemyAbilityCatalog.AllAbilities;
        abilityWedges.Clear();

        for (int i = 0; i < abilities.Length; i++)
        {
            EnemyAbilityType ability = abilities[i];

            var wedgeGO = new GameObject("Wedge_" + ability, typeof(RectTransform));
            wedgeGO.transform.SetParent(root, false);
            var wedge = wedgeGO.GetComponent<RectTransform>();
            wedge.anchorMin = wedge.anchorMax = new Vector2(0.5f, 0.5f);
            wedge.sizeDelta = new Vector2(180f, iconSize + barGap + barSize.y + 42f);
            wedge.anchoredPosition = PositionFor(i, abilities.Length);

            // Equipped ring halo behind icon
            var haloGO = new GameObject("SelectedHalo", typeof(RectTransform), typeof(Image));
            haloGO.transform.SetParent(wedge, false);
            var haloRT = haloGO.GetComponent<RectTransform>();
            haloRT.anchorMin = haloRT.anchorMax = new Vector2(0.5f, 1f);
            haloRT.pivot = new Vector2(0.5f, 1f);
            haloRT.anchoredPosition = new Vector2(0f, 8f);
            haloRT.sizeDelta = Vector2.one * (iconSize + 16f);
            var haloImg = haloGO.GetComponent<Image>();
            haloImg.sprite = MakeRing(128);
            haloImg.color = EnemyAbilityCatalog.ColorOf(ability);
            haloImg.raycastTarget = false;
            haloImg.enabled = false;

            var iconGO = new GameObject("Icon", typeof(RectTransform));
            iconGO.transform.SetParent(wedge, false);
            var iconRT = iconGO.GetComponent<RectTransform>();
            iconRT.anchorMin = iconRT.anchorMax = new Vector2(0.5f, 1f);
            iconRT.pivot = new Vector2(0.5f, 1f);
            iconRT.anchoredPosition = Vector2.zero;
            iconRT.sizeDelta = Vector2.one * iconSize;
            var iconImg = iconGO.AddComponent<Image>();
            iconImg.sprite = EnemyAbilityCatalog.GetIcon(ability);
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            var barGO = new GameObject("Bar", typeof(RectTransform));
            barGO.transform.SetParent(wedge, false);
            var barRT = barGO.GetComponent<RectTransform>();
            barRT.anchorMin = barRT.anchorMax = new Vector2(0.5f, 1f);
            barRT.pivot = new Vector2(0.5f, 1f);
            barRT.anchoredPosition = new Vector2(0f, -(iconSize + barGap));
            barRT.sizeDelta = barSize;
            var barImg = barGO.AddComponent<Image>();
            barImg.raycastTarget = false;
            barImg.preserveAspect = true;

            var nameTxt = CreateWheelText("Name", wedge, new Vector2(0f, -(iconSize + barGap + barSize.y + 12f)), new Vector2(180f, 22f), 15, FontStyle.Bold);
            nameTxt.rectTransform.anchorMin = nameTxt.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            nameTxt.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            nameTxt.text = EnemyAbilityCatalog.DisplayName(ability);

            var subTxt = CreateWheelText("Sub", wedge, new Vector2(0f, -(iconSize + barGap + barSize.y + 30f)), new Vector2(180f, 18f), 12, FontStyle.Normal);
            subTxt.rectTransform.anchorMin = subTxt.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            subTxt.rectTransform.pivot = new Vector2(0.5f, 0.5f);

            abilityWedges.Add(new AbilityWedge
            {
                ability = ability,
                barStates = FindBarStatesFor(ability),
                root = wedge,
                selectedHalo = haloImg,
                icon = iconImg,
                bar = barImg,
                nameLabel = nameTxt,
                subLabel = subTxt,
                scale = 1f
            });
        }
    }

    Text CreateWheelText(string name, RectTransform parent, Vector2 anchoredPos, Vector2 size, int fontSize, FontStyle style)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;
        var txt = go.GetComponent<Text>();
        txt.font = GetFont();
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color = Color.white;
        txt.raycastTarget = false;
        return txt;
    }

    /// <summary>Evenly spaced clockwise from the top of the wheel.</summary>
    Vector2 PositionFor(int index, int count)
    {
        float step = 360f / Mathf.Max(1, count);
        float deg = 90f - index * step;          // start at top, go clockwise
        float rad = deg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * radius;
    }

    void BuildBlur()
    {
        if (!blurBackground) return;
        var go = new GameObject("Wheel Blur Volume");
        go.transform.SetParent(transform, false);
        blurVolume = go.AddComponent<Volume>();
        blurVolume.isGlobal = true;
        blurVolume.priority = 150f;              // above the time-warp volume
        blurVolume.weight = 0f;

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;
        blurVolume.sharedProfile = profile;

        dof = profile.Add<DepthOfField>(true);
        dof.mode.overrideState = true;
        dof.mode.value = DepthOfFieldMode.Gaussian;
        dof.gaussianStart.overrideState = true;
        dof.gaussianStart.value = 0.1f;
        dof.gaussianEnd.overrideState = true;
        dof.gaussianEnd.value = 3f;
        dof.gaussianMaxRadius.overrideState = true;
        dof.gaussianMaxRadius.value = blurRadius;
        dof.highQualitySampling.overrideState = true;
        dof.highQualitySampling.value = true;
    }

    static float Feather(float x, float edge0, float edge1)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(edge1 - edge0, 1e-5f));
        return t * t * (3f - 2f * t);
    }

    static Sprite MakeDisc(int size)
    {
        if (discSprite != null) return discSprite;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c)) / c;
            float a = 1f - Feather(d, 0.55f, 1f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        discSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        discSprite.hideFlags = HideFlags.DontSave;
        return discSprite;
    }

    static Sprite MakeRing(int size)
    {
        if (ringSprite != null) return ringSprite;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c)) / c;
            float ring = 1f - Mathf.Clamp01(Mathf.Abs(d - 0.84f) / 0.14f);
            float glow = (1f - Feather(d, 0.50f, 0.98f)) * 0.28f;
            float a = d > 1f ? 0f : Mathf.Clamp01(ring * ring + glow);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        ringSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        ringSprite.hideFlags = HideFlags.DontSave;
        return ringSprite;
    }

    static Font GetFont()
    {
        if (cachedFont != null) return cachedFont;
        cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (cachedFont == null) cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return cachedFont;
    }

    // ---------- runtime ----------

    void Update()
    {
        open = !GameMenuUI.IsGameplayBlocked && (debugHoldOpen || GameSettings.IsPressed(GameAction.ElementWheel));
        AnyWheelOpen = open;

        if (open && !wasOpen)
        {
            equippedThisOpen = false;
        }

        float dt = Time.unscaledDeltaTime;
        shown = Mathf.MoveTowards(shown, open ? 1f : 0f, dt / Mathf.Max(openTime, 0.01f));

        if (open)
        {
            UpdateHover(dt);

            // Allow clicking directly while holding F (or pressing A/Cross on controller) to equip immediately
            var mouse = Mouse.current;
            var gp = Gamepad.current;
            bool confirmClick = (mouse != null && mouse.leftButton.wasPressedThisFrame)
                                || (gp != null && gp.buttonSouth.wasPressedThisFrame);
            if (confirmClick && hoveredAbility != EnemyAbilityType.None)
            {
                TryEquipHovered();
                equippedThisOpen = true;
            }
        }
        else if (wasOpen)
        {
            // Releasing F while hovering a wedge equips that stolen ability
            if (!equippedThisOpen && hoveredAbility != EnemyAbilityType.None)
            {
                TryEquipHovered();
            }
        }

        wasOpen = open;

        Apply(shown);
        if (shown <= 0.001f)
        {
            hovered = Element.None;
            hoveredAbility = EnemyAbilityType.None;
            return;
        }

        if (!open)
        {
            UpdateHover(dt);
        }
        UpdateBars(dt);
        UpdateCenterReadout();
    }

    void TryEquipHovered()
    {
        if (absorber == null || hoveredAbility == EnemyAbilityType.None) return;

        if (absorber.SelectAbility(hoveredAbility, allowEmpty: false))
        {
            PlayWheelSfx(equipClip, 0.85f);
        }
        else
        {
            PlayWheelSfx(deniedClip, 0.72f);
        }
    }

    void PlayWheelSfx(AudioClip clip, float vol)
    {
        if (uiSfxSource == null || clip == null) return;
        uiSfxSource.pitch = 1f;
        uiSfxSource.PlayOneShot(clip, vol * GameSettings.UiVolume);
    }

    void Apply(float t)
    {
        bool visible = t > 0.001f;
        if (canvas != null && canvas.gameObject.activeSelf != visible)
            canvas.gameObject.SetActive(visible);

        if (visible && root != null)
        {
            float eased = 1f - (1f - t) * (1f - t);
            float s = Mathf.Lerp(startScale, 1f, eased);
            root.localScale = Vector3.one * s;

            var bg = backdropColor;
            bg.a *= t;
            if (backdrop != null) backdrop.color = bg;
        }

        if (blurVolume != null) blurVolume.weight = t * blurAmount;
    }

    void UpdateHover(float dt)
    {
        hovered = Element.None;
        hoveredAbility = EnemyAbilityType.None;
        int hoverIndex = -1;
        int count = abilityWedges.Count;

        if (count > 0)
        {
            var gp = Gamepad.current;
            Vector2 stick = Vector2.zero;
            if (gp != null)
            {
                stick = gp.rightStick.ReadValue();
                if (stick.sqrMagnitude < 0.16f) stick = gp.leftStick.ReadValue();
            }

            if (stick.sqrMagnitude >= 0.16f)
            {
                float deg = Mathf.Atan2(stick.y, stick.x) * Mathf.Rad2Deg;
                float step = 360f / count;
                float rel = Mathf.Repeat(90f - deg + step * 0.5f, 360f);
                hoverIndex = Mathf.Clamp((int)(rel / step), 0, count - 1);
            }
            else
            {
                var mouse = Mouse.current;
                if (mouse != null)
                {
                    Vector2 screen = mouse.position.ReadValue();
                    Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
                    Vector2 d = screen - centre;

                    float scale = Screen.height / 1080f;
                    if (d.magnitude > centreDeadZone * scale)
                    {
                        float deg = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                        float step = 360f / count;
                        float rel = Mathf.Repeat(90f - deg + step * 0.5f, 360f);
                        hoverIndex = Mathf.Clamp((int)(rel / step), 0, count - 1);
                    }
                }
            }

            if (hoverIndex >= 0)
            {
                hoveredAbility = abilityWedges[hoverIndex].ability;
                hovered = EnemyAbilityCatalog.WheelBarElement(hoveredAbility);
            }
        }

        EnemyAbilityType equipped = absorber != null ? absorber.SelectedAbility : EnemyAbilityType.None;

        for (int i = 0; i < count; i++)
        {
            var w = abilityWedges[i];
            int charges = absorber != null ? absorber.ChargesOf(w.ability) : 0;
            bool isHovered = i == hoverIndex;
            bool isEquipped = w.ability == equipped && charges > 0;

            float target = isHovered ? hoverScale : (isEquipped ? 1.08f : 1f);
            w.scale = Mathf.Lerp(w.scale, target, 1f - Mathf.Exp(-hoverLerp * dt));
            w.root.localScale = Vector3.one * w.scale;

            float baseTint = charges > 0 ? 1f : 0.42f;
            float lift = Mathf.InverseLerp(1f, hoverScale, w.scale) * hoverGlow;
            Color ic = new Color(baseTint + lift, baseTint + lift, baseTint + lift, charges > 0 ? 1f : 0.78f);
            w.icon.color = ic;

            if (w.selectedHalo != null)
            {
                w.selectedHalo.enabled = isEquipped || isHovered;
                Color hc = EnemyAbilityCatalog.ColorOf(w.ability);
                float pulse = 0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * 5f);
                hc.a = isEquipped ? pulse : (charges > 0 ? 0.45f : 0.20f);
                w.selectedHalo.color = hc;
            }

            abilityWedges[i] = w;
        }
    }

    void UpdateBars(float dt)
    {
        int cap = absorber != null ? Mathf.Max(1, absorber.maxChargesPerAbility) : Mathf.Max(1, maxPerElement);

        for (int i = 0; i < abilityWedges.Count; i++)
        {
            var w = abilityWedges[i];
            int amount = absorber != null ? absorber.ChargesOf(w.ability) : 0;
            int clamped = Mathf.Clamp(amount, 0, cap);

            if (w.barStates != null && w.barStates.Length > 0)
            {
                int idx = Mathf.Clamp(clamped, 0, w.barStates.Length - 1);
                if (w.bar.sprite != w.barStates[idx]) w.bar.sprite = w.barStates[idx];
            }

            float lift = 0f;
            if (clamped >= cap)
                lift = (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * fullGlowSpeed * Mathf.PI)) * fullGlow;

            var c = Color.white + Color.white * lift;
            c.a = 1f;
            w.bar.color = c;

            Color accent = EnemyAbilityCatalog.ColorOf(w.ability);
            w.nameLabel.color = clamped > 0 ? Color.Lerp(accent, Color.white, 0.42f) : new Color(0.55f, 0.55f, 0.62f, 0.85f);
            w.subLabel.text = $"{EnemyAbilityCatalog.SourceEnemyName(w.ability)}  •  {clamped}/{cap}";
            w.subLabel.color = clamped > 0 ? new Color(0.88f, 0.88f, 0.94f, 0.92f) : new Color(0.48f, 0.48f, 0.55f, 0.78f);
        }
    }

    void UpdateCenterReadout()
    {
        if (centerTitle == null || centerDesc == null) return;

        if (hoveredAbility != EnemyAbilityType.None)
        {
            int charges = absorber != null ? absorber.ChargesOf(hoveredAbility) : 0;
            int cap = absorber != null ? absorber.maxChargesPerAbility : maxPerElement;
            Color col = EnemyAbilityCatalog.ColorOf(hoveredAbility);

            centerTitle.text = EnemyAbilityCatalog.DisplayName(hoveredAbility);
            centerTitle.color = charges > 0 ? Color.Lerp(col, Color.white, 0.3f) : new Color(0.65f, 0.65f, 0.72f);

            string status = charges > 0
                ? $"RELEASE [{GameSettings.GetPromptLabel(GameAction.ElementWheel)}] TO EQUIP ({charges}/{cap})"
                : $"EMPTY — ABSORB {EnemyAbilityCatalog.SourceEnemyName(hoveredAbility)}";
            centerDesc.text = $"{EnemyAbilityCatalog.Description(hoveredAbility)}\n{status}";
        }
        else
        {
            centerTitle.text = "STOLEN POWERS";
            centerTitle.color = new Color(0.94f, 0.86f, 0.64f);
            string wheelKey = GameSettings.GetPromptLabel(GameAction.ElementWheel);
            string useKey = GameSettings.GetPromptLabel(GameAction.UseAbility);
            centerDesc.text = $"Hover a power & release [{wheelKey}] to equip.\nPress [{useKey}] in combat to cast.";
        }
    }
}
