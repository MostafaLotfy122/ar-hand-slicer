using UnityEngine;

/// <summary>
/// Plays the song and provides a smooth, audio-locked song clock.
/// AudioSettings.dspTime is the ground truth but only advances once per audio buffer, so we
/// advance with frame time and gently pull towards the DSP clock (snap if drift &gt; 50 ms).
/// </summary>
[DefaultExecutionOrder(-80)]
public class BeatConductor : MonoBehaviour
{
    [Header("Optional: your own music (leave empty for the built-in track)")]
    public AudioClip customClip;
    public float customBpm = 120f;
    [Tooltip("Seconds from the start of the clip to beat 0")]
    public float firstBeatOffset = 0f;

    [Header("Built-in procedural track")]
    public float proceduralBpm = 120f;
    public int proceduralBars = 40;

    [Header("Calibration")]
    [Tooltip("Positive if hits are judged late because your audio output is delayed (ms)")]
    public float audioLatencyMs = 0f;

    public float Bpm { get; private set; }
    public float SecondsPerBeat => 60f / Bpm;
    public float SongLength { get; private set; }
    public double SongTime { get; private set; }
    public bool Playing { get; private set; }

    [Header("Audio Sources (in the scene)")]
    [Tooltip("Plays the song")]
    public AudioSource musicSource;
    [Tooltip("Plays the slice / miss sounds")]
    public AudioSource sfxSource;

    AudioSource music;
    public AudioSource Sfx { get; private set; }
    AudioClip clip;
    double dspStart;

    void Awake()
    {
        music = musicSource != null ? musicSource : gameObject.AddComponent<AudioSource>();
        music.playOnAwake = false;
        Sfx = sfxSource != null ? sfxSource : gameObject.AddComponent<AudioSource>();
        Sfx.playOnAwake = false;

        if (customClip != null)
        {
            clip = customClip; Bpm = customBpm;
        }
        else
        {
            Bpm = proceduralBpm;
            clip = ProceduralAudio.CreateSong(proceduralBpm, proceduralBars);
        }
        SongLength = clip.length - firstBeatOffset;
    }

    public void StartSong(double leadIn = 2.0)
    {
        music.Stop();
        music.clip = clip;
        dspStart = AudioSettings.dspTime + leadIn;
        music.PlayScheduled(dspStart);
        SongTime = -leadIn - firstBeatOffset;
        Playing = true;
    }

    public void StopSong()
    {
        music.Stop();
        Playing = false;
    }

    double DspSongTime => AudioSettings.dspTime - dspStart - firstBeatOffset - audioLatencyMs / 1000.0;

    void Update()
    {
        if (!Playing) return;
        SongTime += Time.unscaledDeltaTime;
        double err = DspSongTime - SongTime;
        if (System.Math.Abs(err) > 0.05) SongTime += err;   // snap on large drift (hitch, focus loss)
        else SongTime += err * 0.1;                         // otherwise converge smoothly
    }

    public float BeatToTime(float beat) => beat * SecondsPerBeat;
    public int TotalBeats => Mathf.FloorToInt(SongLength / SecondsPerBeat);
}
