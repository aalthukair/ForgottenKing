using UnityEngine;

/// <summary>
/// Lightweight frame cycler for pixel-art sprite sheets (e.g. cave braziers / torches / water).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class SpriteFrameAnimator : MonoBehaviour
{
    public Sprite[] frames;
    public float fps = 8f;
    public bool randomizeStartFrame = true;

    SpriteRenderer sr;
    float timer;
    int index;

    void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        if (frames != null && frames.Length > 0)
        {
            index = randomizeStartFrame ? Random.Range(0, frames.Length) : 0;
            sr.sprite = frames[index];
        }
    }

    void Update()
    {
        if (frames == null || frames.Length <= 1 || fps <= 0.01f || sr == null) return;
        timer += Time.deltaTime;
        float frameTime = 1f / fps;
        if (timer >= frameTime)
        {
            timer -= frameTime;
            index = (index + 1) % frames.Length;
            sr.sprite = frames[index];
        }
    }
}
