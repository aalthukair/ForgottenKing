using UnityEngine;

/// <summary>
/// Customises an instance of <c>Procedural Portal Effect.prefab</c> at runtime with distinct
/// colours, active/dormant intensity, optional point light, and subtle breathing pulse.
/// </summary>
public class PortalVisualController : MonoBehaviour
{
    [Header("Colours")]
    public Color outerColor = new Color(0.35f, 0.95f, 0.72f, 1f);
    public Color innerColorA = new Color(0.02f, 0.14f, 0.14f, 1f);
    public Color innerColorB = new Color(0.12f, 0.78f, 0.58f, 1f);
    public Color sparkColor = new Color(0.85f, 1f, 0.92f, 1f);

    [Header("State")]
    public bool isActivePortal = true;
    public float activeIntensity = 3.0f;
    public float dormantIntensity = 0.65f;
    public float activeInnerIntensity = 1.7f;
    public float activeHaloIntensity = 1.6f;
    public float activeOpacity = 0.96f;
    public float dormantOpacity = 0.42f;
    public float pulseSpeed = 2.4f;
    public float pulseAmount = 0.14f;

    [Header("Optional Light")]
    public Light portalLight;
    public float activeLightIntensity = 3.2f;
    public float dormantLightIntensity = 0.45f;

    Renderer quadRenderer;
    Material runtimeMat;
    Vector3 baseScale;

    static readonly int P_OuterColor     = Shader.PropertyToID("_OuterColor");
    static readonly int P_OuterGlowColor = Shader.PropertyToID("_OuterGlowColor");
    static readonly int P_InnerFrameCol  = Shader.PropertyToID("_InnerFrameColor");
    static readonly int P_InnerColorA    = Shader.PropertyToID("_InnerColorA");
    static readonly int P_InnerColorB    = Shader.PropertyToID("_InnerColorB");
    static readonly int P_SparkColor     = Shader.PropertyToID("_SparkColor");
    static readonly int P_OuterIntensity = Shader.PropertyToID("_OuterIntensity");
    static readonly int P_InnerIntensity = Shader.PropertyToID("_InnerIntensity");
    static readonly int P_HaloIntensity  = Shader.PropertyToID("_HaloIntensity");
    static readonly int P_Opacity        = Shader.PropertyToID("_Opacity");
    static readonly int P_SwirlSpeed     = Shader.PropertyToID("_SwirlSpeed");
    static readonly int P_SparkIntensity = Shader.PropertyToID("_SparkIntensity");

    void Awake()
    {
        baseScale = transform.localScale;
        quadRenderer = GetComponentInChildren<Renderer>();
        if (portalLight == null) portalLight = GetComponentInChildren<Light>();
        EnsureRuntimeMaterial();
        ApplyVisualState(0f);
    }

    void OnDestroy()
    {
        if (runtimeMat != null) Destroy(runtimeMat);
    }

    void EnsureRuntimeMaterial()
    {
        if (quadRenderer == null) quadRenderer = GetComponentInChildren<Renderer>();
        if (quadRenderer == null) return;
        if (runtimeMat != null) return;

        Shader urpPortalShader = Resources.Load<Shader>("Shaders/URPProceduralPortal")
                                 ?? Shader.Find("ForgottenKing/URPProceduralPortal");

        if (quadRenderer.sharedMaterial != null)
        {
            runtimeMat = new Material(quadRenderer.sharedMaterial) { hideFlags = HideFlags.DontSave };
            if (urpPortalShader != null && (runtimeMat.shader == null || runtimeMat.shader.name != "ForgottenKing/URPProceduralPortal"))
            {
                runtimeMat.shader = urpPortalShader;
            }
            quadRenderer.sharedMaterial = runtimeMat;
        }
        else if (urpPortalShader != null)
        {
            runtimeMat = new Material(urpPortalShader) { hideFlags = HideFlags.DontSave };
            quadRenderer.sharedMaterial = runtimeMat;
        }
    }

    public static void ApplyPaletteToMaterial(
        Material mat,
        Color outer,
        Color innerA,
        Color innerB,
        Color spark,
        bool active,
        float activeIntensity = 3.0f,
        float dormantIntensity = 0.65f,
        float activeOpacity = 0.96f,
        float dormantOpacity = 0.42f,
        float intensityMult = 1f,
        float activeInnerIntensity = 1.7f,
        float activeHaloIntensity = 1.6f)
    {
        if (mat == null) return;
        float baseInt = active ? activeIntensity : dormantIntensity;
        mat.SetColor(P_OuterColor, outer);
        mat.SetColor(P_OuterGlowColor, outer * 0.85f);
        mat.SetColor(P_InnerFrameCol, Color.Lerp(outer, Color.white, 0.35f));
        mat.SetColor(P_InnerColorA, innerA);
        mat.SetColor(P_InnerColorB, innerB);
        mat.SetColor(P_SparkColor, spark);

        mat.SetFloat(P_OuterIntensity, baseInt * intensityMult);
        mat.SetFloat(P_InnerIntensity, (active ? activeInnerIntensity : 0.45f) * intensityMult);
        mat.SetFloat(P_HaloIntensity, (active ? activeHaloIntensity : 0.35f) * intensityMult);
        mat.SetFloat(P_Opacity, active ? activeOpacity : dormantOpacity);
        mat.SetFloat(P_SwirlSpeed, active ? 2.1f : 0.45f);
        mat.SetFloat(P_SparkIntensity, active ? 2.4f : 0.25f);
    }

    public void Configure(Color outer, Color innerA, Color innerB, Color spark, bool active)
    {
        outerColor = outer;
        innerColorA = innerA;
        innerColorB = innerB;
        sparkColor = spark;
        isActivePortal = active;
        EnsureRuntimeMaterial();
        ApplyVisualState(0f);
    }

    public void SetPortalActive(bool active)
    {
        isActivePortal = active;
        ApplyVisualState(0f);
    }

    void Update()
    {
        float wave = Mathf.Sin(Time.unscaledTime * pulseSpeed);
        ApplyVisualState(wave);
    }

    void ApplyVisualState(float wave)
    {
        float intensityMult = 1f + wave * pulseAmount;
        if (runtimeMat != null)
        {
            ApplyPaletteToMaterial(
                runtimeMat,
                outerColor,
                innerColorA,
                innerColorB,
                sparkColor,
                isActivePortal,
                activeIntensity,
                dormantIntensity,
                activeOpacity,
                dormantOpacity,
                intensityMult,
                activeInnerIntensity,
                activeHaloIntensity);
        }

        if (portalLight != null)
        {
            portalLight.color = outerColor;
            float targetLight = isActivePortal ? activeLightIntensity : dormantLightIntensity;
            portalLight.intensity = targetLight * (1f + wave * 0.12f);
        }
    }
}
