using UnityEngine;

/// <summary>
/// Synthesises all audio at start-up so the project needs no audio assets:
/// a 4/4 electronic backing track at a known BPM (exact beat grid for the rhythm game)
/// and the slice / bad-cut / miss sound effects.
/// </summary>
public static class ProceduralAudio
{
    const int SR = 44100;

    public static AudioClip CreateSong(float bpm, int bars, int seed = 7)
    {
        var rng = new System.Random(seed);
        float spb = 60f / bpm;                       // seconds per beat
        int beats = bars * 4;
        int n = Mathf.CeilToInt((beats * spb + 1f) * SR);
        var buf = new float[n];

        // Am - F - C - G, one chord per bar (root frequencies in Hz)
        float[] roots = { 110.00f, 87.31f, 130.81f, 98.00f };
        int[][] chordSemis = { new[] { 0, 3, 7 }, new[] { 0, 4, 7 }, new[] { 0, 4, 7 }, new[] { 0, 4, 7 } };

        for (int b = 0; b < beats; b++)
        {
            int bar = b / 4, beatInBar = b % 4;
            int start = (int)(b * spb * SR);
            int chord = bar % 4;
            bool intro = bar < 2;

            if (!intro) AddKick(buf, start);
            if (!intro && (beatInBar == 1 || beatInBar == 3)) AddSnare(buf, start, rng);
            AddHat(buf, start, rng, 0.25f);
            AddHat(buf, start + (int)(spb * 0.5f * SR), rng, 0.15f);

            // bass: 8th notes on the root, octave jump on the off-beat
            float root = roots[chord];
            if (!intro)
            {
                AddSaw(buf, start, spb * 0.45f, root, 0.22f);
                AddSaw(buf, start + (int)(spb * 0.5f * SR), spb * 0.45f, root * 2f, 0.16f);
            }
            // pad: soft chord, once per bar
            if (beatInBar == 0)
                foreach (int semi in chordSemis[chord])
                    AddSine(buf, start, spb * 4f, root * 2f * Mathf.Pow(2f, semi / 12f), 0.05f, 0.3f);
            // arpeggio lead from bar 8 on
            if (bar >= 8)
                for (int k = 0; k < 4; k++)
                {
                    int semi = chordSemis[chord][(b * 4 + k) % 3] + 12 * ((k == 3) ? 1 : 0);
                    AddSine(buf, start + (int)(k * spb * 0.25f * SR), spb * 0.22f, root * 4f * Mathf.Pow(2f, semi / 12f), 0.06f, 0.02f);
                }
        }
        Normalise(buf, 0.85f);
        var clip = AudioClip.Create("ProceduralSong", n, 1, SR, false);
        clip.SetData(buf, 0);
        return clip;
    }

    public static AudioClip CreateSlice()
    {
        int n = (int)(0.25f * SR);
        var buf = new float[n];
        var rng = new System.Random(1);
        float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SR;
            float env = Mathf.Exp(-t * 18f);
            float noise = (float)(rng.NextDouble() * 2 - 1);
            float cutoff = Mathf.Lerp(0.9f, 0.05f, t / 0.25f);     // falling "swoosh"
            lp += cutoff * (noise - lp);
            float ping = Mathf.Sin(2 * Mathf.PI * 1320f * t) * Mathf.Exp(-t * 25f);
            buf[i] = (lp * 0.8f + ping * 0.5f) * env;
        }
        Normalise(buf, 0.9f);
        var c = AudioClip.Create("Slice", n, 1, SR, false); c.SetData(buf, 0); return c;
    }

    public static AudioClip CreateBadCut()
    {
        int n = (int)(0.3f * SR);
        var buf = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SR;
            float ph = (t * 110f) % 1f;
            buf[i] = (ph * 2 - 1) * Mathf.Exp(-t * 9f) * 0.6f;
        }
        var c = AudioClip.Create("BadCut", n, 1, SR, false); c.SetData(buf, 0); return c;
    }

    public static AudioClip CreateMiss()
    {
        int n = (int)(0.2f * SR);
        var buf = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SR;
            buf[i] = Mathf.Sin(2 * Mathf.PI * Mathf.Lerp(220f, 90f, t / 0.2f) * t) * Mathf.Exp(-t * 14f) * 0.5f;
        }
        var c = AudioClip.Create("Miss", n, 1, SR, false); c.SetData(buf, 0); return c;
    }

    // ---- instruments -------------------------------------------------------
    static void AddKick(float[] buf, int start)
    {
        int len = (int)(0.35f * SR); float phase = 0;
        for (int i = 0; i < len && start + i < buf.Length; i++)
        {
            float t = (float)i / SR;
            float f = 45f + 110f * Mathf.Exp(-t * 30f);
            phase += 2 * Mathf.PI * f / SR;
            buf[start + i] += Mathf.Sin(phase) * Mathf.Exp(-t * 7f) * 0.9f;
        }
    }

    static void AddSnare(float[] buf, int start, System.Random rng)
    {
        int len = (int)(0.2f * SR);
        for (int i = 0; i < len && start + i < buf.Length; i++)
        {
            float t = (float)i / SR;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            buf[start + i] += (noise * 0.5f + Mathf.Sin(2 * Mathf.PI * 190f * t) * 0.3f) * Mathf.Exp(-t * 20f);
        }
    }

    static void AddHat(float[] buf, int start, System.Random rng, float gain)
    {
        int len = (int)(0.05f * SR); float prev = 0;
        for (int i = 0; i < len && start + i < buf.Length; i++)
        {
            float t = (float)i / SR;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            float hp = noise - prev; prev = noise;              // crude high-pass
            buf[start + i] += hp * Mathf.Exp(-t * 60f) * gain;
        }
    }

    static void AddSaw(float[] buf, int start, float dur, float freq, float gain)
    {
        int len = (int)(dur * SR); float lp = 0;
        for (int i = 0; i < len && start + i < buf.Length; i++)
        {
            float t = (float)i / SR;
            float saw = ((t * freq) % 1f) * 2f - 1f;
            lp += 0.08f * (saw - lp);
            float env = Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 4f);
            buf[start + i] += lp * env * gain * 2f;
        }
    }

    static void AddSine(float[] buf, int start, float dur, float freq, float gain, float attack)
    {
        int len = (int)(dur * SR);
        for (int i = 0; i < len && start + i < buf.Length; i++)
        {
            float t = (float)i / SR;
            float env = Mathf.Min(1f, t / Mathf.Max(attack, 0.001f)) * Mathf.Min(1f, (dur - t) * 20f);
            buf[start + i] += Mathf.Sin(2 * Mathf.PI * freq * t) * env * gain;
        }
    }

    static void Normalise(float[] buf, float peak)
    {
        float max = 1e-6f;
        for (int i = 0; i < buf.Length; i++) max = Mathf.Max(max, Mathf.Abs(buf[i]));
        float g = peak / max;
        for (int i = 0; i < buf.Length; i++) buf[i] *= g;
    }
}
