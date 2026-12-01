using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// The element wheel. Hold the open key and five elements bloom out of the centre of the
/// screen, each with a bar showing how much of it you have banked. The world behind blurs
/// so the wheel is clearly a menu rather than part of the scene.
///
/// Built at runtime rather than authored in the scene, matching how the other FX systems
/// here work - nothing to wire by hand, and the layout stays driven by the numbers below.
/// Counts are read live from <see cref="ElementAbsorber"/>.
/// </summary>
public class ElementWheel : MonoBehaviour
{
    /// <summary>One wedge of the wheel: an element, its icon, and its five bar states.</summary>
    [System.Serializable]
    public class Slot
    {
        public Element element = Element.Fire;
        public Sprite icon;
        [Tooltip("Bar art by amount held: index 0 = empty, index 4 = full.")]
        public Sprite[] barStates = new Sprite[5];
    }

    [Header("Input")]
    public Key openKey = Key.F;

    [Header("Slots")]
    [Tooltip("Drawn clockwise from the top of the wheel.")]
    public Slot[] slots = new Slot[0];

    [Header("Layout")]
    [Tooltip("Distance from screen centre to each icon, in reference pixels.")]
    public float radius = 215f;
    public float iconSize = 96f;
    [Tooltip("Bar size. The art is 42x7, so multiples of that keep the pixels square.")]
    public Vector2 barSize = new Vector2(126f, 21f);
    [Tooltip("Gap between the bottom of an icon and its bar.")]
    public float barGap = 14f;
    [Tooltip("Unscaled seconds for the wheel to grow open or collapse.")]
    public float openTime = 0.13f;
    [Tooltip("Scale the wheel starts at when growing out of the centre.")]
    public float startScale = 0.35f;

    [Header("Hover")]
    public float hoverScale = 1.25f;
    [Tooltip("How much brighter a hovered icon gets.")]
    public float hoverGlow = 0.55f;
    [Tooltip("How quickly hover grow/glow eases.")]
    public float hoverLerp = 14f;
    [Tooltip("Dead zone around the centre where nothing is hovered.")]
    public float centreDeadZone = 55f;

    [Header("Full")]
    [Tooltip("Amount of an element that fills its bar.")]
    public int maxPerElement = 4;
    [Tooltip("Extra brightness pulsed onto a full element's bar.")]
    public float fullGlow = 0.45f;
    public float fullGlowSpeed = 2.4f;

    [Header("Backdrop")]
    public Color backdropColor = new Color(0.03f, 0.03f, 0.06f, 0.55f);
    public float backdropScale = 1.75f;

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

    ElementAbsorber absorber;
    Canvas canvas;
    RectTransform root;
    Image backdrop;
    readonly List<RectTransform> wedges = new List<RectTransform>();
    readonly List<Image> icons = new List<Image>();
    readonly List<Image> bars = new List<Image>();
    readonly List<float> wedgeScale = new List<float>();

    Volume blurVolume;
    DepthOfField dof;
    float shown;          // 0 closed, 1 open

    public bool IsOpen => open;

    void Awake()
    {
        absorber = GetComponent<ElementAbsorber>();
        if (absorber == null) absorber = Object.FindFirstObjectByType<ElementAbsorber>();
        Build();
        BuildBlur();
        Apply(0f);
    }

    // ---------- construction ----------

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

        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];

            var wedgeGO = new GameObject("Wedge_" + s.element, typeof(RectTransform));
            wedgeGO.transform.SetParent(root, false);
            var wedge = wedgeGO.GetComponent<RectTransform>();
            wedge.anchorMin = wedge.anchorMax = new Vector2(0.5f, 0.5f);
            wedge.sizeDelta = new Vector2(iconSize, iconSize + barGap + barSize.y);
            wedge.anchoredPosition = PositionFor(i, slots.Length);

            var iconGO = new GameObject("Icon", typeof(RectTransform));
            iconGO.transform.SetParent(wedge, false);
            var iconRT = iconGO.GetComponent<RectTransform>();
            iconRT.anchorMin = iconRT.anchorMax = new Vector2(0.5f, 1f);
            iconRT.pivot = new Vector2(0.5f, 1f);
            iconRT.anchoredPosition = Vector2.zero;
            iconRT.sizeDelta = Vector2.one * iconSize;
            var iconImg = iconGO.AddComponent<Image>();
            iconImg.sprite = s.icon;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            var barGO = new GameObject("Bar", typeof(RectTransform));
            barGO.transform.SetParent(wedge, false);
            var barRT = barGO.GetComponent<RectTransform>();
            barRT.anchorMin = barRT.anchorMax = new Vector2(0.5f, 0f);
            barRT.pivot = new Vector2(0.5f, 0f);
            barRT.anchoredPosition = Vector2.zero;
            barRT.sizeDelta = barSize;
            var barImg = barGO.AddComponent<Image>();
            barImg.raycastTarget = false;
            barImg.preserveAspect = true;

            wedges.Add(wedge);
            icons.Add(iconImg);
            bars.Add(barImg);
            wedgeScale.Add(1f);
        }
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

        // Gaussian depth of field with the focal range pulled right in front of the camera
        // blurs essentially the whole scene, which is what a menu backdrop wants.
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

    /// <summary>
    /// Edge-based smoothstep: 0 below <paramref name="edge0"/>, 1 above <paramref name="edge1"/>.
    /// Unity's Mathf.SmoothStep(from, to, t) is a different thing - it blends from->to using t as
    /// the weight - so it cannot be used to build a radial falloff.
    /// </summary>
    static float Feather(float x, float edge0, float edge1)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(edge1 - edge0, 1e-5f));
        return t * t * (3f - 2f * t);
    }

    static Sprite discSprite;
    static Sprite MakeDisc(int size)
    {
        if (discSprite != null) return discSprite;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c)) / c;
            float a = 1f - Feather(d, 0.55f, 1f);            // soft-edged disc
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        tex.wrapMode = TextureWrapMode.Clamp;
        discSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        discSprite.hideFlags = HideFlags.DontSave;
        return discSprite;
    }

    // ---------- runtime ----------

    void Update()
    {
        open = !GameMenuUI.IsGameplayBlocked && (debugHoldOpen || GameSettings.IsPressed(GameAction.ElementWheel));

        float dt = Time.unscaledDeltaTime;
        shown = Mathf.MoveTowards(shown, open ? 1f : 0f, dt / Mathf.Max(openTime, 0.01f));

        Apply(shown);
        if (shown <= 0.001f) { hovered = Element.None; return; }

        UpdateHover(dt);
        UpdateBars(dt);
    }

    void Apply(float t)
    {
        bool visible = t > 0.001f;
        if (canvas != null && canvas.gameObject.activeSelf != visible)
            canvas.gameObject.SetActive(visible);

        if (visible && root != null)
        {
            // Grow out of the centre with a slight overshoot so it pops rather than slides.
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
        int hoverIndex = -1;

        var gp = Gamepad.current;
        Vector2 stick = Vector2.zero;
        if (gp != null)
        {
            stick = gp.rightStick.ReadValue();
            if (stick.sqrMagnitude < 0.16f) stick = gp.leftStick.ReadValue();
        }

        if (stick.sqrMagnitude >= 0.16f && slots.Length > 0)
        {
            float deg = Mathf.Atan2(stick.y, stick.x) * Mathf.Rad2Deg;
            float step = 360f / slots.Length;
            float rel = Mathf.Repeat(90f - deg + step * 0.5f, 360f);
            hoverIndex = Mathf.Clamp((int)(rel / step), 0, slots.Length - 1);
            hovered = slots[hoverIndex].element;
        }
        else
        {
            var mouse = Mouse.current;
            if (mouse != null && slots.Length > 0)
            {
                Vector2 screen = mouse.position.ReadValue();
                Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
                Vector2 d = screen - centre;

                // Scale the dead zone the same way the canvas scales, so it feels identical
                // at any resolution.
                float scale = Screen.height / 1080f;
                if (d.magnitude > centreDeadZone * scale)
                {
                    float deg = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                    float step = 360f / slots.Length;
                    // Invert the clockwise-from-top mapping used when placing the wedges.
                    float rel = Mathf.Repeat(90f - deg + step * 0.5f, 360f);
                    hoverIndex = Mathf.Clamp((int)(rel / step), 0, slots.Length - 1);
                    hovered = slots[hoverIndex].element;
                }
            }
        }

        for (int i = 0; i < wedges.Count; i++)
        {
            float target = i == hoverIndex ? hoverScale : 1f;
            wedgeScale[i] = Mathf.Lerp(wedgeScale[i], target, 1f - Mathf.Exp(-hoverLerp * dt));
            wedges[i].localScale = Vector3.one * wedgeScale[i];

            // Glow by pushing the icon past white; bloom does the rest.
            float lift = Mathf.InverseLerp(1f, hoverScale, wedgeScale[i]) * hoverGlow;
            var c = Color.white + Color.white * lift;
            c.a = 1f;
            icons[i].color = c;
        }
    }

    void UpdateBars(float dt)
    {
        for (int i = 0; i < bars.Count; i++)
        {
            var slot = slots[i];
            int amount = absorber != null ? absorber.AmountOf(slot.element) : 0;
            int clamped = Mathf.Clamp(amount, 0, maxPerElement);

            if (slot.barStates != null && slot.barStates.Length > 0)
            {
                int idx = Mathf.Clamp(clamped, 0, slot.barStates.Length - 1);
                if (bars[i].sprite != slot.barStates[idx]) bars[i].sprite = slot.barStates[idx];
            }

            // A full element keeps a gentle pulse so it reads as charged.
            float lift = 0f;
            if (clamped >= maxPerElement)
                lift = (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * fullGlowSpeed * Mathf.PI)) * fullGlow;

            var c = Color.white + Color.white * lift;
            c.a = 1f;
            bars[i].color = c;
        }
    }
}
