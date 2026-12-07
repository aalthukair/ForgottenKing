using UnityEngine;

/// <summary>
/// Plays the ImpactEffect sheet as a one-shot burst at a world position. Used for the big
/// moments - a marked ambush landing, or any critical.
///
/// Runs on UNSCALED time deliberately: a critical triggers hitstop, and an impact that
/// froze along with the world would be invisible exactly when it matters most.
/// </summary>
public class ImpactBurst : MonoBehaviour
{
    public static ImpactBurst Instance { get; private set; }

    [Header("Frames")]
    [Tooltip("Sliced frames of Assets/Sprites/ImpactEffect/spritesheet.png, in order.")]
    public Sprite[] frames;
    [Tooltip("Playback speed of the burst.")]
    public float framesPerSecond = 26f;

    [Header("Look")]
    public float scale = 4f;
    [Tooltip("Random rotation per burst, so repeats do not look stamped.")]
    public bool randomRotation = true;
    public Color tint = Color.white;
    [Tooltip("Sorting order, relative to the sprites it plays over.")]
    public int sortingOrder = 50;
    [Tooltip("Pushed toward the camera by this much so it never hides inside a sprite.")]
    public float zOffset = -0.6f;

    [Header("Pool")]
    public int poolSize = 8;

    Player[] pool;

    class Player
    {
        public GameObject go;
        public SpriteRenderer sr;
        public float t;
        public bool busy;
    }

    void Awake()
    {
        Instance = this;
        BuildPool();
    }

    // The pool is not serialized, so a script recompile during Play mode wipes it while
    // Awake never runs again. Rebuild it lazily instead of throwing every frame.
    void BuildPool()
    {
        pool = new Player[Mathf.Max(1, poolSize)];
        for (int i = 0; i < pool.Length; i++)
        {
            var go = new GameObject("ImpactBurst_" + i);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = sortingOrder;
            sr.color = tint;
            go.SetActive(false);
            pool[i] = new Player { go = go, sr = sr };
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Fire a burst at a world position. Safe to call when nothing is set up.</summary>
    public static void Play(Vector3 worldPos, float scaleMultiplier = 1f)
    {
        if (Instance != null) Instance.Spawn(worldPos, scaleMultiplier);
    }

    void Spawn(Vector3 worldPos, float scaleMultiplier)
    {
        if (frames == null || frames.Length == 0 || frames[0] == null) return;
        if (pool == null) BuildPool();

        Player p = null;
        for (int i = 0; i < pool.Length; i++)
            if (!pool[i].busy) { p = pool[i]; break; }
        if (p == null) p = pool[0];       // all busy: steal the oldest slot

        p.busy = true;
        p.t = 0f;
        p.go.transform.position = worldPos + new Vector3(0f, 0f, zOffset);
        p.go.transform.localScale = Vector3.one * (scale * scaleMultiplier);
        p.go.transform.rotation = randomRotation
            ? Quaternion.Euler(0f, 0f, Random.Range(0f, 360f))
            : Quaternion.identity;
        p.sr.sprite = frames[0];
        p.sr.color = tint;
        p.go.SetActive(true);
    }

    void Update()
    {
        if (frames == null || frames.Length == 0 || pool == null) return;
        float step = Time.unscaledDeltaTime * framesPerSecond;

        for (int i = 0; i < pool.Length; i++)
        {
            var p = pool[i];
            if (!p.busy) continue;

            p.t += step;
            int frame = Mathf.FloorToInt(p.t);
            if (frame >= frames.Length)
            {
                p.busy = false;
                p.go.SetActive(false);
                continue;
            }
            p.sr.sprite = frames[frame];
        }
    }
}
