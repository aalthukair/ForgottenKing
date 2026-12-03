using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Places the dungeon hall artwork as a static world-space backdrop behind the Arena platforms.
/// Does not follow or track the camera — it stays fixed in the world behind the arena.
///
/// Self-bootstraps in the Arena scene with zero scene wiring required.
/// </summary>
public class ArenaBackground : MonoBehaviour
{
    public static ArenaBackground Instance { get; private set; }

    static bool sceneHookRegistered;

    [Header("Artwork")]
    [Tooltip("Optional override background texture. Auto-loads Resources/Backgrounds/ArenaBackground if left empty.")]
    public Texture2D backgroundTexture;
    [Tooltip("Color/brightness tint applied to the backdrop.")]
    public Color tint = new Color(0.86f, 0.86f, 0.90f, 1f);

    [Header("Static World Placement")]
    [Tooltip("Fixed world-space position of the backdrop behind the arena platforms.")]
    public Vector3 worldPosition = new Vector3(-0.7f, 18.6f, 3.5f);
    [Tooltip("World-space width of the backdrop quad. Height is computed from the image aspect ratio when preserveAspect is enabled.")]
    public float width = 92f;
    [Tooltip("Keep the image's exact aspect ratio (1024x576 = 16:9).")]
    public bool preserveAspect = true;
    [Tooltip("Manual world-space height used only when preserveAspect is disabled.")]
    public float manualHeight = 51.75f;

    Transform quadTransform;
    Material backdropMat;
    float texAspect = 16f / 9f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        Instance = null;
        sceneHookRegistered = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoBootstrap()
    {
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
        var existing = UnityEngine.Object.FindAnyObjectByType<ArenaBackground>();
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var activeScene = SceneManager.GetActiveScene();
        bool isArena = activeScene.IsValid() &&
                       string.Equals(activeScene.name, "Arena", StringComparison.OrdinalIgnoreCase);
        bool hasSpawner = UnityEngine.Object.FindAnyObjectByType<SpawnController>() != null;
        if (!isArena && !hasSpawner) return;

        var go = new GameObject("ArenaBackground");
        go.AddComponent<ArenaBackground>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        BuildBackdrop();
    }

    void OnValidate()
    {
        ApplyPlacement();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (backdropMat != null)
        {
            Destroy(backdropMat);
            backdropMat = null;
        }
    }

    void BuildBackdrop()
    {
        Texture2D tex = backgroundTexture != null
            ? backgroundTexture
            : Resources.Load<Texture2D>("Backgrounds/ArenaBackground");

        if (tex == null)
        {
            Debug.LogWarning("[ArenaBackground] Texture not found at Resources/Backgrounds/ArenaBackground.");
            return;
        }

        tex.wrapMode = TextureWrapMode.Clamp;
        texAspect = tex.height > 0 ? tex.width / (float)tex.height : (16f / 9f);

        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "ArenaBackdropQuad";
        quad.transform.SetParent(transform, false);

        // Remove collider so it never interferes with raycasts, spawning, or A* navigation.
        var col = quad.GetComponent<Collider>();
        if (col != null) Destroy(col);

        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default");
        backdropMat = new Material(shader) { hideFlags = HideFlags.DontSave };
        backdropMat.mainTexture = tex;
        if (backdropMat.HasProperty("_BaseMap")) backdropMat.SetTexture("_BaseMap", tex);
        if (backdropMat.HasProperty("_BaseColor")) backdropMat.SetColor("_BaseColor", tint);
        if (backdropMat.HasProperty("_Color")) backdropMat.SetColor("_Color", tint);
        if (backdropMat.HasProperty("_Surface")) backdropMat.SetFloat("_Surface", 0f);
        backdropMat.renderQueue = (int)RenderQueue.Geometry;

        var mr = quad.GetComponent<MeshRenderer>();
        mr.sharedMaterial = backdropMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

        quadTransform = quad.transform;
        ApplyPlacement();
    }

    void ApplyPlacement()
    {
        if (quadTransform == null) return;

        float w = Mathf.Max(1f, width);
        float h = preserveAspect ? (w / Mathf.Max(texAspect, 0.01f)) : Mathf.Max(1f, manualHeight);

        quadTransform.position = worldPosition;
        quadTransform.rotation = Quaternion.identity;
        quadTransform.localScale = new Vector3(w, h, 1f);

        if (backdropMat != null)
        {
            if (backdropMat.HasProperty("_BaseColor")) backdropMat.SetColor("_BaseColor", tint);
            if (backdropMat.HasProperty("_Color")) backdropMat.SetColor("_Color", tint);
        }
    }
}
