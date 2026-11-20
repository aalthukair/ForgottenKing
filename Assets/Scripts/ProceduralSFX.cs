using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Procedural sound synthesizer that generates all Player and Enemy sound effects
/// using layered physical/subtractive synthesis (modal metal resonators, formant vocal
/// grunts, filtered noise sweeps, sub-bass impacts, and granular ember crackles).
///
/// Used both to generate the project's .wav assets on disk and as an instant runtime
/// fallback if any AudioClip field is left unassigned in the Inspector.
/// </summary>
public static class ProceduralSFX
{
    public const int SampleRate = 44100;

    public static AudioClip CreateClip(string name, float[] samples)
    {
        if (samples == null || samples.Length == 0)
            samples = new float[1024];

        var clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    public static void WriteWavFile(string path, float[] samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            int dataSize = samples.Length * 2;
            bw.Write(new char[] { 'R', 'I', 'F', 'F' });
            bw.Write(36 + dataSize);
            bw.Write(new char[] { 'W', 'A', 'V', 'E' });
            bw.Write(new char[] { 'f', 'm', 't', ' ' });
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)1); // Mono
            bw.Write(SampleRate);
            bw.Write(SampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(new char[] { 'd', 'a', 't', 'a' });
            bw.Write(dataSize);

            for (int i = 0; i < samples.Length; i++)
            {
                float s = Mathf.Clamp(samples[i], -1f, 1f);
                short pcm = (short)Mathf.RoundToInt(s * 32767f);
                bw.Write(pcm);
            }
        }
    }

    // ==================== DSP HELPERS ====================

    struct Rng
    {
        uint state;
        public Rng(uint seed) { state = seed == 0 ? 1u : seed; }
        public float NextFloat()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFF) / (float)0x01000000;
        }
        public float Noise() { return NextFloat() * 2f - 1f; }
    }

    struct SvFilter
    {
        float low, band;
        public void Step(float input, float cutoffHz, float q, out float lp, out float bp, out float hp)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * Mathf.Clamp(cutoffHz, 20f, SampleRate * 0.45f) / SampleRate);
            float damp = Mathf.Clamp(1f / Mathf.Max(q, 0.5f), 0.02f, 2f);
            low += f * band;
            hp = input - low - damp * band;
            band += f * hp;
            lp = low;
            bp = band;
        }
    }

    static float EnvAD(float t, float attack, float decay, float curve = 2f)
    {
        if (t < 0f) return 0f;
        if (t < attack) return t / Mathf.Max(attack, 0.0001f);
        float d = (t - attack) / Mathf.Max(decay, 0.0001f);
        if (d >= 1f) return 0f;
        return Mathf.Pow(1f - d, curve);
    }

    static float VocalGrunt(float t, float dur, float f0Start, float f0End, float f1, float f2, ref float phase, ref Rng rng)
    {
        if (t < 0f || t > dur) return 0f;
        float u = t / dur;
        float env = Mathf.Sin(u * Mathf.PI) * Mathf.Pow(1f - u, 0.6f);
        float f0 = Mathf.Lerp(f0Start, f0End, u);
        phase += f0 / SampleRate;
        if (phase >= 1f) phase -= 1f;

        // Glottal pulse + formant resonances + aspiration noise
        float glottal = Mathf.Sin(phase * Mathf.PI * 2f) + 0.55f * Mathf.Sin(phase * Mathf.PI * 4f) + 0.25f * Mathf.Sin(phase * Mathf.PI * 6f);
        float form1 = Mathf.Sin(t * f1 * Mathf.PI * 2f) * Mathf.Exp(-phase * 3.2f);
        float form2 = Mathf.Sin(t * f2 * Mathf.PI * 2f) * Mathf.Exp(-phase * 5.0f);
        float breath = rng.Noise() * 0.22f;
        return (glottal * 0.45f + form1 * 0.35f + form2 * 0.2f + breath) * env;
    }

    static void NormalizeAndFade(float[] buf, float peak = 0.88f, float fadeInSec = 0.002f, float fadeOutSec = 0.015f)
    {
        float max = 0.001f;
        for (int i = 0; i < buf.Length; i++)
        {
            float a = Mathf.Abs(buf[i]);
            if (a > max) max = a;
        }
        float scale = peak / max;
        int fi = Mathf.Min(buf.Length, Mathf.RoundToInt(fadeInSec * SampleRate));
        int fo = Mathf.Min(buf.Length, Mathf.RoundToInt(fadeOutSec * SampleRate));

        for (int i = 0; i < buf.Length; i++)
        {
            float g = scale;
            if (i < fi) g *= i / (float)Mathf.Max(1, fi);
            if (i >= buf.Length - fo) g *= (buf.Length - 1 - i) / (float)Mathf.Max(1, fo);
            buf[i] = Mathf.Clamp(buf[i] * g, -0.98f, 0.98f);
        }
    }

    static void MakeSeamlessLoop(float[] buf, float peak = 0.75f, float crossfadeSec = 0.08f)
    {
        int xf = Mathf.Clamp(Mathf.RoundToInt(crossfadeSec * SampleRate), 64, buf.Length / 4);
        for (int i = 0; i < xf; i++)
        {
            float a = i / (float)xf;
            float sStart = buf[i];
            float sEnd = buf[buf.Length - xf + i];
            float blended = sStart * a + sEnd * (1f - a);
            buf[i] = blended;
            buf[buf.Length - xf + i] = sEnd * a + sStart * (1f - a);
        }
        float max = 0.001f;
        for (int i = 0; i < buf.Length; i++)
        {
            float v = Mathf.Abs(buf[i]);
            if (v > max) max = v;
        }
        float scale = peak / max;
        for (int i = 0; i < buf.Length; i++)
            buf[i] = Mathf.Clamp(buf[i] * scale, -0.98f, 0.98f);
    }

    // ==================== PLAYER SOUNDS ====================

    public static float[] PlayerFootstepRun(int variant)
    {
        int len = Mathf.RoundToInt(0.14f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng((uint)(101 + variant * 73));
        var svf = new SvFilter();
        float pitchMult = 1f + (variant - 1) * 0.09f;
        float thudPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float bp, lp, hp;
            // Boot thud
            float freq = Mathf.Lerp(120f * pitchMult, 42f * pitchMult, Mathf.Clamp01(t / 0.055f));
            thudPhase += freq / SampleRate;
            float thud = Mathf.Sin(thudPhase * Mathf.PI * 2f) * EnvAD(t, 0.002f, 0.065f, 2.2f);

            // Dirt/gravel crunch
            svf.Step(rng.Noise(), Mathf.Lerp(1900f, 650f, t / 0.14f) * pitchMult, 1.6f, out lp, out bp, out hp);
            float grit = bp * EnvAD(t, 0.003f, 0.095f, 1.8f);

            // Subtle chainmail clink
            float clink = (Mathf.Sin(t * 2850f * pitchMult * Mathf.PI * 2f) + 0.6f * Mathf.Sin(t * 4120f * pitchMult * Mathf.PI * 2f))
                          * EnvAD(t - 0.008f, 0.001f, 0.045f, 3.0f) * 0.15f;

            b[i] = thud * 0.65f + grit * 0.55f + clink;
        }
        NormalizeAndFade(b, 0.82f);
        return b;
    }

    public static float[] PlayerFootstepCrouch(int variant)
    {
        int len = Mathf.RoundToInt(0.12f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng((uint)(307 + variant * 97));
        var svf = new SvFilter();
        float pitchMult = 1f + variant * 0.08f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            svf.Step(rng.Noise(), 680f * pitchMult, 1.1f, out lp, out bp, out hp);
            float scuff = (lp * 0.6f + bp * 0.4f) * EnvAD(t, 0.01f, 0.095f, 1.7f);
            float softThud = Mathf.Sin(t * 68f * pitchMult * Mathf.PI * 2f) * EnvAD(t, 0.004f, 0.045f, 2.5f);
            b[i] = scuff * 0.65f + softThud * 0.35f;
        }
        NormalizeAndFade(b, 0.55f);
        return b;
    }

    public static float[] PlayerJump()
    {
        int len = Mathf.RoundToInt(0.24f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(555u);
        var svf = new SvFilter();
        float phase = 0f, vPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Boot push-off
            float f = Mathf.Lerp(85f, 210f, Mathf.Clamp01(t / 0.12f));
            phase += f / SampleRate;
            float push = Mathf.Sin(phase * Mathf.PI * 2f) * EnvAD(t, 0.004f, 0.11f, 2.0f);

            // Cloth / upward air whoosh
            float cut = Mathf.Lerp(350f, 1750f, Mathf.Clamp01(t / 0.18f));
            svf.Step(rng.Noise(), cut, 2.1f, out lp, out bp, out hp);
            float whoosh = bp * EnvAD(t, 0.018f, 0.19f, 1.6f);

            // Subtle effort breath
            float grunt = VocalGrunt(t - 0.01f, 0.11f, 145f, 175f, 650f, 1350f, ref vPhase, ref rng) * 0.25f;

            b[i] = push * 0.55f + whoosh * 0.65f + grunt;
        }
        NormalizeAndFade(b, 0.85f);
        return b;
    }

    public static float[] PlayerLandSoft()
    {
        int len = Mathf.RoundToInt(0.18f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(777u);
        var svf = new SvFilter();
        float p1 = 0f, p2 = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            p1 += Mathf.Lerp(115f, 45f, Mathf.Clamp01(t / 0.06f)) / SampleRate;
            float heel = Mathf.Sin(p1 * Mathf.PI * 2f) * EnvAD(t, 0.002f, 0.07f, 2.2f);

            float t2 = t - 0.028f;
            float toe = 0f;
            if (t2 > 0f)
            {
                p2 += Mathf.Lerp(130f, 52f, Mathf.Clamp01(t2 / 0.06f)) / SampleRate;
                toe = Mathf.Sin(p2 * Mathf.PI * 2f) * EnvAD(t2, 0.002f, 0.075f, 2.2f) * 0.8f;
            }

            svf.Step(rng.Noise(), 900f, 1.3f, out lp, out bp, out hp);
            float dust = bp * EnvAD(t, 0.005f, 0.13f, 1.9f);

            b[i] = (heel + toe) * 0.55f + dust * 0.45f;
        }
        NormalizeAndFade(b, 0.78f);
        return b;
    }

    public static float[] PlayerLandHard()
    {
        int len = Mathf.RoundToInt(0.34f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(888u);
        var svf = new SvFilter();
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Heavy ground thud
            float f = Mathf.Lerp(155f, 30f, Mathf.Clamp01(t / 0.14f));
            p += f / SampleRate;
            float thud = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.002f, 0.22f, 2.0f);

            // Gravel crunch burst
            svf.Step(rng.Noise(), Mathf.Lerp(2600f, 480f, t / 0.30f), 1.4f, out lp, out bp, out hp);
            float crunch = bp * EnvAD(t, 0.003f, 0.26f, 1.7f);

            // Armor plate rattle
            float armor = (Mathf.Sin(t * 2150f * Mathf.PI * 2f) + 0.7f * Mathf.Sin(t * 3280f * Mathf.PI * 2f) + 0.4f * Mathf.Sin(t * 4710f * Mathf.PI * 2f))
                          * (EnvAD(t - 0.005f, 0.002f, 0.09f, 2.5f) + 0.5f * EnvAD(t - 0.045f, 0.002f, 0.08f, 2.8f)) * 0.18f;

            b[i] = thud * 0.75f + crunch * 0.65f + armor;
        }
        NormalizeAndFade(b, 0.92f);
        return b;
    }

    public static float[] PlayerDashAir()
    {
        int len = Mathf.RoundToInt(0.28f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(999u);
        var svf = new SvFilter();
        float subP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.28f;
            float lp, bp, hp;
            // Fast air displacement burst
            float cutoff = Mathf.Lerp(2400f, 280f, Mathf.Pow(u, 0.65f));
            svf.Step(rng.Noise(), cutoff, 2.8f, out lp, out bp, out hp);
            float wind = (bp * 0.8f + hp * 0.25f) * EnvAD(t, 0.012f, 0.25f, 1.6f);

            // Shadow sub-whoosh
            subP += Mathf.Lerp(190f, 55f, u) / SampleRate;
            float sub = Mathf.Sin(subP * Mathf.PI * 2f) * EnvAD(t, 0.005f, 0.18f, 2.0f);

            b[i] = wind * 0.75f + sub * 0.45f;
        }
        NormalizeAndFade(b, 0.86f);
        return b;
    }

    public static float[] PlayerRoll()
    {
        int len = Mathf.RoundToInt(0.35f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1111u);
        var svf = new SvFilter();
        float p1 = 0f, p2 = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Shoulder tuck thud
            p1 += Mathf.Lerp(110f, 45f, Mathf.Clamp01(t / 0.09f)) / SampleRate;
            float shoulder = Mathf.Sin(p1 * Mathf.PI * 2f) * EnvAD(t, 0.005f, 0.12f, 2.0f);

            // Recovery foot plant at 0.22s
            float foot = 0f;
            if (t > 0.20f)
            {
                float tf = t - 0.20f;
                p2 += Mathf.Lerp(125f, 50f, Mathf.Clamp01(tf / 0.07f)) / SampleRate;
                foot = Mathf.Sin(p2 * Mathf.PI * 2f) * EnvAD(tf, 0.003f, 0.10f, 2.2f) * 0.7f;
            }

            // Rolling dirt friction scrape
            float scrapeCut = 550f + 950f * Mathf.Sin(Mathf.Clamp01(t / 0.30f) * Mathf.PI);
            svf.Step(rng.Noise(), scrapeCut, 1.7f, out lp, out bp, out hp);
            float scrape = bp * EnvAD(t, 0.025f, 0.29f, 1.4f);

            // Armor clink mid-roll
            float clink = Mathf.Sin(t * 3100f * Mathf.PI * 2f) * EnvAD(t - 0.08f, 0.002f, 0.06f, 2.8f) * 0.14f;

            b[i] = (shoulder + foot) * 0.5f + scrape * 0.65f + clink;
        }
        NormalizeAndFade(b, 0.84f);
        return b;
    }

    public static float[] PlayerSlideLoop()
    {
        int len = Mathf.RoundToInt(0.65f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1212u);
        var svf1 = new SvFilter();
        var svf2 = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp1, bp2, hp;
            float n = rng.Noise();
            // Granular modulation for gravel friction
            float mod = 0.75f + 0.25f * Mathf.Sin(t * 28f * Mathf.PI * 2f) * Mathf.Cos(t * 43f * Mathf.PI * 2f);
            svf1.Step(n, 950f + 250f * mod, 1.9f, out lp, out bp1, out hp);
            svf2.Step(n, 2400f, 2.2f, out lp, out bp2, out hp);
            b[i] = (bp1 * 0.65f + bp2 * 0.35f) * mod;
        }
        MakeSeamlessLoop(b, 0.72f, 0.08f);
        return b;
    }

    public static float[] PlayerWallJump()
    {
        int len = Mathf.RoundToInt(0.28f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1313u);
        var svf = new SvFilter();
        float kickP = 0f, vPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Hard wall boot kick
            kickP += Mathf.Lerp(195f, 52f, Mathf.Clamp01(t / 0.065f)) / SampleRate;
            float kick = Mathf.Sin(kickP * Mathf.PI * 2f) * EnvAD(t, 0.001f, 0.08f, 2.3f);

            // Stone grit click + upward spring whoosh
            float cut = t < 0.03f ? 2800f : Mathf.Lerp(450f, 2100f, Mathf.Clamp01((t - 0.03f) / 0.20f));
            svf.Step(rng.Noise(), cut, 2.3f, out lp, out bp, out hp);
            float whoosh = bp * (EnvAD(t, 0.001f, 0.04f, 2.0f) * 0.7f + EnvAD(t - 0.02f, 0.015f, 0.22f, 1.5f));

            float grunt = VocalGrunt(t - 0.015f, 0.12f, 160f, 195f, 700f, 1450f, ref vPhase, ref rng) * 0.28f;
            b[i] = kick * 0.65f + whoosh * 0.6f + grunt;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] PlayerDashJump()
    {
        int len = Mathf.RoundToInt(0.32f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1414u);
        var svf = new SvFilter();
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.32f;
            float lp, bp, hp;
            // Explosive momentum launch punch
            p += Mathf.Lerp(105f, 240f, Mathf.Pow(u, 0.6f)) / SampleRate;
            float launch = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.005f, 0.22f, 1.8f);

            // High-velocity wind burst
            float cut = Mathf.Lerp(500f, 2650f, Mathf.Sin(u * Mathf.PI));
            svf.Step(rng.Noise(), cut, 2.6f, out lp, out bp, out hp);
            float rush = bp * EnvAD(t, 0.012f, 0.28f, 1.5f);

            // Speed shimmer harmonic
            float shimmer = Mathf.Sin(t * 1320f * Mathf.PI * 2f) * EnvAD(t - 0.02f, 0.02f, 0.20f, 2.2f) * 0.16f;
            b[i] = launch * 0.55f + rush * 0.7f + shimmer;
        }
        NormalizeAndFade(b, 0.90f);
        return b;
    }

    public static float[] PlayerAttack1Swing()
    {
        int len = Mathf.RoundToInt(0.24f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1515u);
        var svf = new SvFilter();
        float whistleP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.24f;
            float lp, bp, hp;
            // Fast blade arc cutting air
            float arc = Mathf.Sin(Mathf.Pow(u, 0.7f) * Mathf.PI);
            float cutoff = 320f + 1650f * arc;
            svf.Step(rng.Noise(), cutoff, 3.4f, out lp, out bp, out hp);
            float whoosh = bp * EnvAD(t, 0.018f, 0.20f, 1.7f);

            // Metallic blade edge whistle
            whistleP += (1650f + 750f * arc) / SampleRate;
            float edge = Mathf.Sin(whistleP * Mathf.PI * 2f) * EnvAD(t, 0.02f, 0.16f, 2.4f) * 0.16f;

            b[i] = whoosh * 0.85f + edge;
        }
        NormalizeAndFade(b, 0.86f);
        return b;
    }

    public static float[] PlayerAttack2Swing()
    {
        int len = Mathf.RoundToInt(0.32f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1616u);
        var svf = new SvFilter();
        float whistleP = 0f, subP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.32f;
            float lp, bp, hp;
            // Deeper, wider, heavier blade slash
            float arc = Mathf.Sin(Mathf.Pow(u, 0.65f) * Mathf.PI);
            float cutoff = 220f + 1250f * arc;
            svf.Step(rng.Noise(), cutoff, 3.0f, out lp, out bp, out hp);
            float whoosh = bp * EnvAD(t, 0.025f, 0.27f, 1.5f);

            subP += (150f + 90f * arc) / SampleRate;
            float weight = Mathf.Sin(subP * Mathf.PI * 2f) * EnvAD(t, 0.02f, 0.22f, 1.8f) * 0.38f;

            whistleP += (1280f + 620f * arc) / SampleRate;
            float edge = Mathf.Sin(whistleP * Mathf.PI * 2f) * EnvAD(t, 0.025f, 0.22f, 2.2f) * 0.18f;

            b[i] = whoosh * 0.82f + weight + edge;
        }
        NormalizeAndFade(b, 0.90f);
        return b;
    }

    public static float[] PlayerAttackHit()
    {
        int len = Mathf.RoundToInt(0.32f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1717u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;

            // Sharp metallic clink transient
            svf.Step(rng.Noise(), Mathf.Lerp(5400f, 1900f, Mathf.Clamp01(t / 0.05f)), 2.2f, out lp, out bp, out hp);
            float clink = (bp * 0.7f + hp * 0.5f) * EnvAD(t, 0.0005f, 0.045f, 2.8f);

            // Inharmonic steel-on-steel partials with slight detuning for sword-clash shimmer
            float clang = (Mathf.Sin(t * 920f * Mathf.PI * 2f) * 0.55f +
                           Mathf.Sin(t * 1385f * Mathf.PI * 2f) * 0.75f +
                           Mathf.Sin(t * 1403f * Mathf.PI * 2f) * 0.55f +
                           Mathf.Sin(t * 2240f * Mathf.PI * 2f) * 0.65f +
                           Mathf.Sin(t * 2267f * Mathf.PI * 2f) * 0.45f +
                           Mathf.Sin(t * 3560f * Mathf.PI * 2f) * 0.45f +
                           Mathf.Sin(t * 4980f * Mathf.PI * 2f) * 0.28f)
                          * EnvAD(t, 0.0008f, 0.30f, 2.3f);

            b[i] = clink * 0.75f + clang * 0.42f;
        }
        NormalizeAndFade(b, 0.92f);
        return b;
    }

    public static float[] PlayerAttackCrit()
    {
        int len = Mathf.RoundToInt(0.45f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1818u);
        var svf = new SvFilter();
        float subP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Massive sub-bass thump
            subP += Mathf.Lerp(210f, 28f, Mathf.Clamp01(t / 0.16f)) / SampleRate;
            float sub = Mathf.Sin(subP * Mathf.PI * 2f) * EnvAD(t, 0.001f, 0.32f, 1.8f);

            // Heavy devastating slash cleave
            svf.Step(rng.Noise(), Mathf.Lerp(4200f, 550f, t / 0.28f), 2.5f, out lp, out bp, out hp);
            float cleave = (bp * 0.75f + hp * 0.35f) * EnvAD(t, 0.001f, 0.24f, 1.7f);

            // Ringing metal accent (incommensurate modal frequencies)
            float ring = (Mathf.Sin(t * 1860f * Mathf.PI * 2f)
                        + 0.75f * Mathf.Sin(t * 2795f * Mathf.PI * 2f)
                        + 0.50f * Mathf.Sin(t * 4110f * Mathf.PI * 2f))
                        * EnvAD(t, 0.001f, 0.42f, 2.4f) * 0.28f;

            b[i] = Mathf.Atan((sub * 0.85f + cleave * 0.7f + ring) * 1.3f);
        }
        NormalizeAndFade(b, 0.96f);
        return b;
    }

    public static float[] PlayerHurt()
    {
        int len = Mathf.RoundToInt(0.32f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(1919u);
        var svf = new SvFilter();
        float p = 0f, vPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Blunt armor/flesh thud
            p += Mathf.Lerp(160f, 38f, Mathf.Clamp01(t / 0.10f)) / SampleRate;
            float thud = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.001f, 0.15f, 2.0f);

            // Armor hit crunch
            svf.Step(rng.Noise(), Mathf.Lerp(2200f, 500f, t / 0.20f), 1.8f, out lp, out bp, out hp);
            float armorHit = bp * EnvAD(t, 0.002f, 0.14f, 2.0f);

            // Knight pain grunt
            float grunt = VocalGrunt(t - 0.02f, 0.22f, 155f, 112f, 580f, 1180f, ref vPhase, ref rng);

            b[i] = thud * 0.65f + armorHit * 0.45f + grunt * 0.65f;
        }
        NormalizeAndFade(b, 0.92f);
        return b;
    }

    public static float[] PlayerDeath()
    {
        int len = Mathf.RoundToInt(1.05f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2020u);
        var svf = new SvFilter();
        float p1 = 0f, p2 = 0f, vPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Lethal strike impact at t=0
            p1 += Mathf.Lerp(180f, 32f, Mathf.Clamp01(t / 0.14f)) / SampleRate;
            float strike = Mathf.Sin(p1 * Mathf.PI * 2f) * EnvAD(t, 0.001f, 0.25f, 2.0f);

            // Final defeat groan (0.06s - 0.58s)
            float groan = VocalGrunt(t - 0.06f, 0.52f, 142f, 76f, 520f, 1050f, ref vPhase, ref rng);

            // Heavy body and armor collapse onto ground at t=0.48s
            float collapse = 0f;
            if (t > 0.48f)
            {
                float tc = t - 0.48f;
                p2 += Mathf.Lerp(115f, 28f, Mathf.Clamp01(tc / 0.15f)) / SampleRate;
                float bodyThud = Mathf.Sin(p2 * Mathf.PI * 2f) * EnvAD(tc, 0.004f, 0.32f, 2.0f);
                svf.Step(rng.Noise(), Mathf.Lerp(1800f, 400f, tc / 0.45f), 1.5f, out lp, out bp, out hp);
                float clatter = (Mathf.Sin(tc * 2100f * Mathf.PI * 2f) + 0.7f * Mathf.Sin(tc * 3190f * Mathf.PI * 2f))
                                * EnvAD(tc, 0.003f, 0.22f, 2.4f) * 0.25f;
                collapse = bodyThud * 0.75f + bp * EnvAD(tc, 0.005f, 0.35f, 1.8f) * 0.55f + clatter;
            }

            b[i] = strike * 0.7f + groan * 0.65f + collapse * 0.8f;
        }
        NormalizeAndFade(b, 0.94f);
        return b;
    }

    public static float[] PlayerTimeWarpEnter()
    {
        int len = Mathf.RoundToInt(0.55f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2121u);
        var svf = new SvFilter();
        float subP = 0f, bellP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.55f;
            float lp, bp, hp;
            // Time dilation pitch-drop sub-bass
            float f = Mathf.Lerp(260f, 34f, Mathf.Pow(u, 0.45f));
            subP += f / SampleRate;
            float sub = Mathf.Sin(subP * Mathf.PI * 2f) * EnvAD(t, 0.008f, 0.50f, 1.5f);

            // Vacuum downward filter sweep
            float cut = Mathf.Lerp(3200f, 140f, Mathf.Pow(u, 0.5f));
            svf.Step(rng.Noise(), cut, 3.8f, out lp, out bp, out hp);
            float vacuum = bp * EnvAD(t, 0.015f, 0.46f, 1.6f);

            // Eerie shadow resonance
            bellP += Mathf.Lerp(620f, 290f, u) / SampleRate;
            float eerie = Mathf.Sin(bellP * Mathf.PI * 2f) * EnvAD(t, 0.02f, 0.48f, 2.0f) * 0.25f;

            b[i] = sub * 0.75f + vacuum * 0.65f + eerie;
        }
        NormalizeAndFade(b, 0.90f);
        return b;
    }

    public static float[] PlayerTimeWarpLoop()
    {
        int len = Mathf.RoundToInt(1.6f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2222u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Muffled low-frequency atmospheric drone (exact integer cycles over 1.6s: 50Hz = 80 cycles, 75Hz = 120 cycles)
            float drone = Mathf.Sin(t * 50f * Mathf.PI * 2f) * 0.45f
                        + Mathf.Sin(t * 75f * Mathf.PI * 2f) * 0.25f
                        + Mathf.Sin(t * 100f * Mathf.PI * 2f + Mathf.Sin(t * 1.25f * Mathf.PI * 2f)) * 0.15f;

            // Slow, exaggerated double heartbeat motif once per 1.6s loop
            float hb1 = Mathf.Sin(t * 45f * Mathf.PI * 2f) * EnvAD(t - 0.15f, 0.012f, 0.18f, 2.2f);
            float hb2 = Mathf.Sin(t * 52f * Mathf.PI * 2f) * EnvAD(t - 0.42f, 0.010f, 0.15f, 2.4f) * 0.75f;

            // Muffled dark air texture
            svf.Step(rng.Noise(), 220f + 60f * Mathf.Sin(t * 1.25f * Mathf.PI * 2f), 2.0f, out lp, out bp, out hp);

            b[i] = drone * 0.55f + (hb1 + hb2) * 0.6f + lp * 0.18f;
        }
        MakeSeamlessLoop(b, 0.72f, 0.12f);
        return b;
    }

    public static float[] PlayerTimeWarpExit()
    {
        int len = Mathf.RoundToInt(0.38f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2323u);
        var svf = new SvFilter();
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.38f;
            float lp, bp, hp;
            // Upward pitch-shift snap back
            float f = Mathf.Lerp(38f, 340f, Mathf.Pow(u, 1.7f));
            p += f / SampleRate;
            float snap = Mathf.Sin(p * Mathf.PI * 2f) * Mathf.Sin(u * Mathf.PI);

            // Air release whoosh
            float cut = Mathf.Lerp(180f, 2800f, Mathf.Pow(u, 1.4f));
            svf.Step(rng.Noise(), cut, 2.8f, out lp, out bp, out hp);
            float release = bp * EnvAD(t, 0.12f, 0.24f, 1.6f);

            b[i] = snap * 0.65f + release * 0.7f;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] PlayerTimeWarpBlink()
    {
        int len = Mathf.RoundToInt(0.22f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2424u);
        var svf = new SvFilter();
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.22f;
            float lp, bp, hp;
            // Ethereal "bamf" shadow displacement
            p += Mathf.Lerp(240f, 55f, Mathf.Pow(u, 0.5f)) / SampleRate;
            float bamf = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.003f, 0.16f, 2.1f);

            svf.Step(rng.Noise(), Mathf.Lerp(2600f, 350f, u), 3.2f, out lp, out bp, out hp);
            float zip = bp * EnvAD(t, 0.008f, 0.19f, 1.8f);

            b[i] = bamf * 0.7f + zip * 0.7f;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] PlayerTimeWarpMark()
    {
        int len = Mathf.RoundToInt(0.36f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2525u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Spectral dagger etch transient
            svf.Step(rng.Noise(), Mathf.Lerp(3800f, 1200f, t / 0.12f), 4.0f, out lp, out bp, out hp);
            float etch = bp * EnvAD(t, 0.001f, 0.09f, 2.2f);

            // Ominous resonant brand chime
            float chime = (Mathf.Sin(t * 987f * Mathf.PI * 2f)
                         + 0.7f * Mathf.Sin(t * 1046.5f * Mathf.PI * 2f) // tension interval
                         + 0.5f * Mathf.Sin(t * 1480f * Mathf.PI * 2f))
                         * EnvAD(t, 0.002f, 0.34f, 2.3f);

            b[i] = etch * 0.65f + chime * 0.55f;
        }
        NormalizeAndFade(b, 0.86f);
        return b;
    }

    public static float[] PlayerTimeWarpExecZip()
    {
        int len = Mathf.RoundToInt(0.14f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2626u);
        var svf = new SvFilter();
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.14f;
            float lp, bp, hp;
            p += Mathf.Lerp(320f, 1200f, u) / SampleRate;
            float streak = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.005f, 0.12f, 1.8f);

            svf.Step(rng.Noise(), Mathf.Lerp(800f, 3400f, u), 3.5f, out lp, out bp, out hp);
            b[i] = streak * 0.45f + bp * EnvAD(t, 0.004f, 0.13f, 1.6f) * 0.75f;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] PlayerTimeWarpExecSlash()
    {
        int len = Mathf.RoundToInt(0.42f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2727u);
        var svf = new SvFilter();
        float subP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            subP += Mathf.Lerp(240f, 30f, Mathf.Clamp01(t / 0.14f)) / SampleRate;
            float sub = Mathf.Sin(subP * Mathf.PI * 2f) * EnvAD(t, 0.001f, 0.30f, 1.9f);

            svf.Step(rng.Noise(), Mathf.Lerp(4800f, 600f, t / 0.22f), 3.0f, out lp, out bp, out hp);
            float slice = (bp * 0.7f + hp * 0.4f) * EnvAD(t, 0.001f, 0.18f, 2.0f);

            float steel = (Mathf.Sin(t * 2120f * Mathf.PI * 2f)
                         + 0.8f * Mathf.Sin(t * 3180f * Mathf.PI * 2f)
                         + 0.5f * Mathf.Sin(t * 4770f * Mathf.PI * 2f))
                         * EnvAD(t, 0.001f, 0.40f, 2.5f) * 0.32f;

            b[i] = Mathf.Atan((sub * 0.85f + slice * 0.75f + steel) * 1.35f);
        }
        NormalizeAndFade(b, 0.96f);
        return b;
    }

    public static float[] PlayerAbsorbLoop()
    {
        int len = Mathf.RoundToInt(1.0f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2828u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Ethereal soul vortex hum (integer cycles over 1.0s: 110Hz, 165Hz, 220Hz)
            float mod = Mathf.Sin(t * 3f * Mathf.PI * 2f);
            float hum = Mathf.Sin(t * 110f * Mathf.PI * 2f) * 0.45f
                      + Mathf.Sin(t * 165f * Mathf.PI * 2f + mod * 0.5f) * 0.35f
                      + Mathf.Sin(t * 220f * Mathf.PI * 2f - mod * 0.4f) * 0.25f;

            svf.Step(rng.Noise(), 650f + 220f * mod, 3.2f, out lp, out bp, out hp);
            b[i] = hum * 0.6f + bp * 0.4f;
        }
        MakeSeamlessLoop(b, 0.75f, 0.09f);
        return b;
    }

    public static float[] PlayerAbsorbComplete()
    {
        int len = Mathf.RoundToInt(0.55f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(2929u);
        var svf = new SvFilter();
        float popP = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Magical intake burst pop
            popP += Mathf.Lerp(95f, 420f, Mathf.Clamp01(t / 0.10f)) / SampleRate;
            float pop = Mathf.Sin(popP * Mathf.PI * 2f) * EnvAD(t, 0.004f, 0.14f, 2.0f);

            // Shimmering fifth chime
            float chime = (Mathf.Sin(t * 528f * Mathf.PI * 2f)
                         + 0.75f * Mathf.Sin(t * 792f * Mathf.PI * 2f)
                         + 0.50f * Mathf.Sin(t * 1056f * Mathf.PI * 2f))
                         * EnvAD(t - 0.02f, 0.01f, 0.50f, 2.1f);

            svf.Step(rng.Noise(), Mathf.Lerp(800f, 3200f, t / 0.25f), 2.8f, out lp, out bp, out hp);
            float rush = bp * EnvAD(t, 0.01f, 0.22f, 1.8f);

            b[i] = pop * 0.55f + chime * 0.55f + rush * 0.4f;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] PlayerAbilityUnlock()
    {
        int len = Mathf.RoundToInt(0.95f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(3030u);
        var svf = new SvFilter();

        float[] notes = { 440f, 554.37f, 659.25f, 880f };
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Deep mystical power surge
            float sub = Mathf.Sin(t * 110f * Mathf.PI * 2f) * EnvAD(t, 0.03f, 0.85f, 1.5f) * 0.4f;

            // Ascending arcane resonance
            float chord = 0f;
            for (int n = 0; n < notes.Length; n++)
            {
                float nt = t - n * 0.075f;
                if (nt > 0f)
                {
                    float f = notes[n];
                    chord += (Mathf.Sin(nt * f * Mathf.PI * 2f) + 0.4f * Mathf.Sin(nt * f * 2f * Mathf.PI * 2f))
                             * EnvAD(nt, 0.012f, 0.75f - n * 0.08f, 1.9f) * 0.25f;
                }
            }

            svf.Step(rng.Noise(), Mathf.Lerp(600f, 3600f, Mathf.Clamp01(t / 0.6f)), 3.0f, out lp, out bp, out hp);
            float shimmer = bp * EnvAD(t, 0.05f, 0.65f, 1.7f) * 0.3f;

            b[i] = sub + chord + shimmer;
        }
        NormalizeAndFade(b, 0.92f);
        return b;
    }

    // ==================== ENEMY SOUNDS ====================

    public static float[] EnemyFootstep(int variant)
    {
        int len = Mathf.RoundToInt(0.16f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng((uint)(4001 + variant * 113));
        var svf = new SvFilter();
        float pitchMult = 0.88f + variant * 0.08f;
        float p = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Heavy soldier boot step
            p += Mathf.Lerp(105f * pitchMult, 36f * pitchMult, Mathf.Clamp01(t / 0.07f)) / SampleRate;
            float boot = Mathf.Sin(p * Mathf.PI * 2f) * EnvAD(t, 0.002f, 0.09f, 2.1f);

            svf.Step(rng.Noise(), 1200f * pitchMult, 1.5f, out lp, out bp, out hp);
            float dirt = bp * EnvAD(t, 0.003f, 0.11f, 1.9f);

            float armor = Mathf.Sin(t * 2450f * pitchMult * Mathf.PI * 2f) * EnvAD(t - 0.01f, 0.002f, 0.05f, 2.8f) * 0.16f;
            b[i] = boot * 0.7f + dirt * 0.5f + armor;
        }
        NormalizeAndFade(b, 0.80f);
        return b;
    }

    public static float[] EnemyMarkedLoop()
    {
        int len = Mathf.RoundToInt(0.90f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(4242u);
        var svf = new SvFilter();
        float popEnv = 0f;
        float popFreq = 1800f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Random ember crackle pops
            if (rng.NextFloat() < 0.0035f)
            {
                popEnv = 0.6f + rng.NextFloat() * 0.4f;
                popFreq = 1400f + rng.NextFloat() * 2400f;
            }
            popEnv *= 0.985f;
            float crackle = Mathf.Sin(t * popFreq * Mathf.PI * 2f) * popEnv;

            // Low burning sizzle + ominous dark hum (integer cycles over 0.9s: 60Hz = 54 cycles)
            svf.Step(rng.Noise(), 1650f + 450f * Mathf.Sin(t * 4.444f * Mathf.PI * 2f), 2.2f, out lp, out bp, out hp);
            float hum = Mathf.Sin(t * 60f * Mathf.PI * 2f) * 0.25f;

            b[i] = crackle * 0.55f + bp * 0.35f + hum;
        }
        MakeSeamlessLoop(b, 0.68f, 0.08f);
        return b;
    }

    public static float[] EnemyAttackSwing(int attackIndex)
    {
        float dur = attackIndex == 0 ? 0.28f : 0.36f;
        int len = Mathf.RoundToInt(dur * SampleRate);
        float[] b = new float[len];
        var rng = new Rng((uint)(4343 + attackIndex * 199));
        var svf = new SvFilter();
        float pitch = attackIndex == 0 ? 1.0f : 0.88f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / dur;
            float lp, bp, hp;
            float arc = Mathf.Sin(Mathf.Pow(u, 0.68f) * Mathf.PI);

            // Crisp metallic scrape + blade swoosh
            svf.Step(rng.Noise(), (1200f + 2600f * arc) * pitch, 3.6f, out lp, out bp, out hp);
            float scrape = (bp * 0.65f + hp * 0.35f) * EnvAD(t, 0.004f, dur - 0.02f, 1.8f);

            // Sharp steel-on-steel clash transient & ring
            float clashT = t - 0.03f;
            float clang = 0f;
            if (clashT >= 0f)
            {
                clang = (Mathf.Sin(clashT * 960f * pitch * Mathf.PI * 2f) * 0.55f +
                         Mathf.Sin(clashT * 1470f * pitch * Mathf.PI * 2f) * 0.75f +
                         Mathf.Sin(clashT * 1492f * pitch * Mathf.PI * 2f) * 0.55f +
                         Mathf.Sin(clashT * 2390f * pitch * Mathf.PI * 2f) * 0.65f +
                         Mathf.Sin(clashT * 3720f * pitch * Mathf.PI * 2f) * 0.45f)
                        * EnvAD(clashT, 0.001f, dur - 0.04f, 2.2f);
            }

            b[i] = scrape * 0.45f + clang * 0.55f;
        }
        NormalizeAndFade(b, 0.90f);
        return b;
    }

    public static float[] EnemyWeaponHit()
    {
        int len = Mathf.RoundToInt(0.36f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(4545u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;

            // Sharp metallic impact strike
            svf.Step(rng.Noise(), Mathf.Lerp(5800f, 1700f, Mathf.Clamp01(t / 0.06f)), 2.0f, out lp, out bp, out hp);
            float strike = (bp * 0.65f + hp * 0.55f) * EnvAD(t, 0.0005f, 0.055f, 2.6f);

            // Resonant steel-on-steel sword clang (inharmonic partials + beating)
            float clang = (Mathf.Sin(t * 840f * Mathf.PI * 2f) * 0.55f +
                           Mathf.Sin(t * 1275f * Mathf.PI * 2f) * 0.80f +
                           Mathf.Sin(t * 1293f * Mathf.PI * 2f) * 0.60f +
                           Mathf.Sin(t * 2090f * Mathf.PI * 2f) * 0.70f +
                           Mathf.Sin(t * 2116f * Mathf.PI * 2f) * 0.50f +
                           Mathf.Sin(t * 3310f * Mathf.PI * 2f) * 0.48f +
                           Mathf.Sin(t * 4680f * Mathf.PI * 2f) * 0.30f)
                          * EnvAD(t, 0.0008f, 0.34f, 2.1f);

            b[i] = strike * 0.72f + clang * 0.45f;
        }
        NormalizeAndFade(b, 0.94f);
        return b;
    }

    public static float[] EnemyTakeHit()
    {
        int len = Mathf.RoundToInt(0.28f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(4646u);
        var svf = new SvFilter();
        float vPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            // Soldier pain grunt / gasp
            float grunt = VocalGrunt(t, 0.21f, 140f, 96f, 540f, 1150f, ref vPhase, ref rng);

            // Knockback boot skid across dirt
            svf.Step(rng.Noise(), Mathf.Lerp(1600f, 550f, t / 0.26f), 1.8f, out lp, out bp, out hp);
            float skid = bp * EnvAD(t - 0.025f, 0.015f, 0.22f, 1.7f);

            b[i] = grunt * 0.72f + skid * 0.48f;
        }
        NormalizeAndFade(b, 0.88f);
        return b;
    }

    public static float[] EnemyDeath()
    {
        // Visceral lethal execution: sharp razor blade cleave, violent bone fracture & crunch,
        // wet tissue tearing, squelch pop, and arterial mist dissipation.
        int len = Mathf.RoundToInt(0.72f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(7391u);

        var svfCleave = new SvFilter();
        var svfBone = new SvFilter();
        var svfFlesh = new SvFilter();
        var svfSpray = new SvFilter();

        float subPhase = 0f;
        float squelchPhase = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float n = rng.Noise();

            // 1. Heavy Sub-Bass Kill Punch (0.00s - 0.28s)
            float subPitch = Mathf.Lerp(190f, 36f, Mathf.Clamp01(t / 0.12f));
            subPhase += subPitch / SampleRate;
            float sub = Mathf.Sin(subPhase * Mathf.PI * 2f) * EnvAD(t, 0.0006f, 0.26f, 1.9f);

            // 2. Razor Blade Cleave & High-Speed Slice Transient (0.00s - 0.18s)
            float cleaveCut = Mathf.Lerp(5400f, 1200f, Mathf.Clamp01(t / 0.18f));
            svfCleave.Step(n, cleaveCut, 2.6f, out _, out float bpC, out float hpC);
            float cleaveNoise = (bpC * 0.70f + hpC * 0.45f) * EnvAD(t, 0.0008f, 0.15f, 1.8f);

            // Metallic blade edge bite ring (instant high friction)
            float bladeBite = (Mathf.Sin(t * 3180f * Mathf.PI * 2f) * 0.6f +
                               Mathf.Sin(t * 4750f * Mathf.PI * 2f) * 0.4f)
                              * EnvAD(t, 0.0004f, 0.045f, 2.5f) * 0.22f;

            // 3. Brutal Bone Fracture Snaps & Crunchy Marrow Breakage
            // Snap 1: Primary structural bone fracture at t = 0.004s
            float tSnap1 = t - 0.004f;
            float snap1 = 0f;
            if (tSnap1 >= 0f)
            {
                float env1 = EnvAD(tSnap1, 0.0002f, 0.018f, 3.0f);
                snap1 = (Mathf.Sin(tSnap1 * 1680f * Mathf.PI * 2f) * 0.65f +
                         Mathf.Sin(tSnap1 * 2450f * Mathf.PI * 2f) * 0.85f +
                         Mathf.Sin(tSnap1 * 3720f * Mathf.PI * 2f) * 0.70f +
                         Mathf.Sin(tSnap1 * 5100f * Mathf.PI * 2f) * 0.45f) * env1;
            }

            // Snap 2: Deep bone / vertebrae snap at t = 0.022s
            float tSnap2 = t - 0.022f;
            float snap2 = 0f;
            if (tSnap2 >= 0f)
            {
                float env2 = EnvAD(tSnap2, 0.0003f, 0.026f, 2.8f);
                snap2 = (Mathf.Sin(tSnap2 * 1380f * Mathf.PI * 2f) * 0.75f +
                         Mathf.Sin(tSnap2 * 2150f * Mathf.PI * 2f) * 0.80f +
                         Mathf.Sin(tSnap2 * 3420f * Mathf.PI * 2f) * 0.60f) * env2;
            }

            // Snap 3: Final rib/bone splinter crack at t = 0.046s
            float tSnap3 = t - 0.046f;
            float snap3 = 0f;
            if (tSnap3 >= 0f)
            {
                float env3 = EnvAD(tSnap3, 0.0004f, 0.024f, 3.2f);
                snap3 = (Mathf.Sin(tSnap3 * 1890f * Mathf.PI * 2f) * 0.70f +
                         Mathf.Sin(tSnap3 * 3080f * Mathf.PI * 2f) * 0.65f) * env3;
            }

            // Low-Mid Dense Bone Crunch & Marrow Grate (0.005s - 0.15s)
            float boneCut = Mathf.Lerp(950f, 240f, Mathf.Clamp01((t - 0.005f) / 0.14f));
            svfBone.Step(n, boneCut, 3.0f, out _, out float bpB, out _);
            float crunchGrate = 1.0f + 0.65f * Mathf.Sin(t * 135f * Mathf.PI * 2f);
            float boneCrunch = bpB * crunchGrate * EnvAD(t - 0.005f, 0.002f, 0.13f, 1.9f);

            // 4. Visceral Wet Flesh Shearing & Gore Squelch (0.01s - 0.35s)
            float fleshCut = Mathf.Lerp(1600f, 400f, Mathf.Clamp01(t / 0.24f));
            svfFlesh.Step(n, fleshCut, 2.0f, out float lpF, out float bpF, out _);
            float wetFlutter = 1.0f + 0.5f * Mathf.Sin(t * 190f * Mathf.PI * 2f) * Mathf.Cos(t * 53f * Mathf.PI * 2f);
            float fleshTear = (bpF * 0.75f + lpF * 0.35f) * wetFlutter * EnvAD(t, 0.004f, 0.22f, 1.7f);

            // Viscous Gore Squelch Pop
            float squelch = 0f;
            if (t >= 0.015f)
            {
                float squelchPitch = Mathf.Lerp(380f, 90f, Mathf.Clamp01((t - 0.015f) / 0.10f));
                squelchPhase += squelchPitch / SampleRate;
                float rawSquelch = Mathf.Sin(squelchPhase * Mathf.PI * 2f) * EnvAD(t - 0.015f, 0.002f, 0.16f, 2.1f);
                squelch = Mathf.Atan(rawSquelch * 2.8f) * 0.55f;
            }

            // Visceral Micro-Droplets / Wet Spatter
            float droplets = 0f;
            float[] dTimes = { 0.038f, 0.078f, 0.135f, 0.195f };
            float[] dPitches = { 950f, 720f, 860f, 620f };
            for (int k = 0; k < dTimes.Length; k++)
            {
                float td = t - dTimes[k];
                if (td >= 0f && td < 0.025f)
                {
                    float dPitch = Mathf.Lerp(dPitches[k], 300f, td / 0.025f);
                    droplets += Mathf.Sin(td * dPitch * Mathf.PI * 2f) * EnvAD(td, 0.0005f, 0.020f, 2.5f) * 0.35f;
                }
            }

            // 5. Arterial Spray / Blood Mist Dissipation (0.08s - 0.65s)
            float sprayCut = Mathf.Lerp(3400f, 1800f, Mathf.Clamp01((t - 0.08f) / 0.50f));
            svfSpray.Step(n, sprayCut, 1.5f, out _, out float bpS, out float hpS);
            float spray = (bpS * 0.65f + hpS * 0.45f) * EnvAD(t - 0.08f, 0.025f, 0.42f, 2.2f);

            // Master Sum & Soft Saturation
            float sum = sub * 0.80f +
                        (cleaveNoise * 0.75f + bladeBite * 0.45f) +
                        (snap1 + snap2 + snap3) * 0.78f +
                        boneCrunch * 0.85f +
                        fleshTear * 0.72f +
                        squelch * 0.65f +
                        droplets * 0.45f +
                        spray * 0.38f;

            b[i] = Mathf.Atan(sum * 1.4f) / 1.15f;
        }

        NormalizeAndFade(b, 0.94f, 0.0015f, 0.035f);
        return b;
    }

    public static float[] EnemyAshDecayLoop()
    {
        int len = Mathf.RoundToInt(0.80f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(4848u);
        var svf = new SvFilter();
        float grain = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float lp, bp, hp;
            if (rng.NextFloat() < 0.006f) grain = 0.5f + rng.NextFloat() * 0.5f;
            grain *= 0.99f;

            // Dissolving ash hiss
            float mod = Mathf.Sin(t * 2.5f * Mathf.PI * 2f);
            svf.Step(rng.Noise(), 2200f + 700f * mod, 2.4f, out lp, out bp, out hp);
            b[i] = (bp * 0.65f + hp * 0.25f) * (0.6f + 0.4f * grain);
        }
        MakeSeamlessLoop(b, 0.55f, 0.08f);
        return b;
    }

    public static float[] EnemyVaporize()
    {
        int len = Mathf.RoundToInt(0.42f * SampleRate);
        float[] b = new float[len];
        var rng = new Rng(4949u);
        var svf = new SvFilter();

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / 0.42f;
            float lp, bp, hp;
            // Soft puff of wind/ash dispersal + whispering soul release
            float cut = Mathf.Lerp(1800f, 320f, Mathf.Pow(u, 0.75f));
            svf.Step(rng.Noise(), cut, 2.2f, out lp, out bp, out hp);
            float puff = (bp * 0.7f + lp * 0.3f) * EnvAD(t, 0.015f, 0.38f, 1.7f);

            float whisper = (Mathf.Sin(t * 392f * Mathf.PI * 2f) + 0.5f * Mathf.Sin(t * 588f * Mathf.PI * 2f))
                            * EnvAD(t, 0.02f, 0.34f, 2.2f) * 0.22f;

            b[i] = puff * 0.78f + whisper;
        }
        NormalizeAndFade(b, 0.80f);
        return b;
    }
}
