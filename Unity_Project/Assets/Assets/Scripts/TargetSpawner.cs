using System;
using System.Collections.Generic;
using UnityEngine;


/// <summary>Everything the evaluation needs to know about one resolved target.</summary>
public struct TargetEvent
{
    public int id;
    public Note note;
    public double scheduledTime;    // song time the target reached the saber plane
    public HitResult result;
    public HandSide? cutBy;
    public float timingErrorMs;     // cut time - scheduled time (negative = early). NaN for misses
    public float swipeSpeed;        // screen heights per second
    public float swipeAngleErrorDeg;// angle between swipe and required direction. NaN for "Any"/miss
    public float latencyMs;         // tracking latency of the packet that produced the cut
}

/// <summary>
/// Generates the beatmap, spawns targets so they arrive on the beat, and performs hit testing:
/// swept segment (previous -> current fingertip) vs. the target's projected circle, in screen
/// space, followed by swipe speed, direction and hand checks.
/// </summary>
public class TargetSpawner : MonoBehaviour
{
    public const int MaxLevel = 4;
    // internal difficulty stage: the old "one lane" level was removed, so level 1 = stage 2
    int Stage => level + 1;

    [Header("Beatmap")]
    [Tooltip("1 = one row, up/down ... 4 = expert")]
    [Range(1, MaxLevel)] public int level = 1;
    [Tooltip("All cubes blue and any hand may cut them (mouse mode / 1 player)")]
    public bool oneColor = true;
    public int seed = 12345;
    public int firstBeat = 8;

    [Header("Prefab and materials")]
    [Tooltip("Assets/Prefabs/Target.prefab")]
    public Target targetPrefab;
    public Material leftHandMaterial;    // red
    public Material rightHandMaterial;   // blue

    [Header("Targets")]
    public float travelTime = 2.0f;        // seconds from spawn to the saber plane
    public float targetSpeed = 12f;        // world units per second
    public float targetSize = 1.1f;
    [Tooltip("Hit radius multiplier (forgiveness) applied to the projected cube size")]
    public float hitRadiusScale = 1.25f;

    [Header("Timing window (s)")]
    public float earlyWindow = 0.40f;
    public float lateWindow = 0.25f;

    [Header("Swipe rules")]
    [Tooltip("Minimum blade speed for a cut, in screen heights per second")]
    public float minSwipeSpeed = 0.8f;
    [Tooltip("Max angle between swipe and arrow (deg)")]
    public float maxAngleError = 60f;
    public bool strictHands = true;

    [Header("Lane grid (viewport coordinates)")]
    public float[] columns = { 0.32f, 0.44f, 0.56f, 0.68f };
    public float[] rows = { 0.33f, 0.5f, 0.67f };

    public event Action<TargetEvent, Target> OnTargetResolved;

    public List<Note> Notes { get; private set; } = new List<Note>();
    public int SpawnedCount { get; private set; }
    public bool AllResolved => nextNote >= Notes.Count && active.Count == 0;

    readonly List<Target> active = new List<Target>();
    int nextNote;
    BeatConductor conductor;
    SwipeTracker swipes;
    Camera cam;

    // rules actually used for the current run (set per level in GenerateBeatmap)
    float curMinSpeed, curRadiusScale, curEarly, curLate;

    void Start()
    {
        conductor = GetComponent<BeatConductor>();
        swipes = GetComponent<SwipeTracker>();
        ApplyLevelRules();
    }

    public static string LevelDescription(int l)
    {
        switch (l)
        {
            case 1: return "one row, up/down arrows, slow";
            case 2: return "all lanes, all arrows, slow";
            case 3: return "all lanes, every beat";
            default: return "expert: every beat + extra half-beat cubes";
        }
    }

    /// <summary>Easier levels get a bigger hit area, a longer timing window and need a slower swipe.</summary>
    void ApplyLevelRules()
    {
        switch (Stage)
        {
            case 1: curMinSpeed = 0.35f; curRadiusScale = hitRadiusScale * 1.7f; curEarly = earlyWindow + 0.20f; curLate = lateWindow + 0.20f; break;
            case 2: curMinSpeed = 0.45f; curRadiusScale = hitRadiusScale * 1.5f; curEarly = earlyWindow + 0.15f; curLate = lateWindow + 0.15f; break;
            case 3: curMinSpeed = 0.6f;  curRadiusScale = hitRadiusScale * 1.25f; curEarly = earlyWindow + 0.05f; curLate = lateWindow + 0.05f; break;
            default: curMinSpeed = minSwipeSpeed; curRadiusScale = hitRadiusScale; curEarly = earlyWindow; curLate = lateWindow; break;
        }
    }

    // ------------------------------------------------------------------ beatmap
    public void GenerateBeatmap(int totalBeats)
    {
        level = Mathf.Clamp(level, 1, MaxLevel);
        ApplyLevelRules();
        Notes = new List<Note>();
        var rng = new System.Random(seed + level * 1000);
        float step = Stage <= 3 ? 2f : 1f;
        double pairChance = oneColor ? 0 : (Stage == 4 ? 0.1 : Stage == 5 ? 0.2 : 0);
        double extraChance = Stage == 5 ? 0.3 : 0;
        CutDir[] lastDir = { CutDir.Up, CutDir.Up };
        HandSide hand = HandSide.Right;

        for (float beat = firstBeat; beat < totalBeats - 4; beat += step)
        {
            if (rng.NextDouble() < pairChance)
            {
                CutDir d = PickDir(rng, lastDir[1]);
                AddNote(beat, HandSide.Left, d, rng); AddNote(beat, HandSide.Right, d, rng);
                lastDir[0] = lastDir[1] = d;
            }
            else
            {
                hand = NextHand(hand);
                CutDir d = PickDir(rng, lastDir[(int)hand]);
                AddNote(beat, hand, d, rng);
                lastDir[(int)hand] = d;
            }
            if (rng.NextDouble() < extraChance)
            {
                hand = NextHand(hand);
                CutDir d = PickDir(rng, lastDir[(int)hand]);
                AddNote(beat + 0.5f, hand, d, rng);
                lastDir[(int)hand] = d;
            }
        }
        Notes.Sort((a, b) => a.beat.CompareTo(b.beat));
    }

    HandSide NextHand(HandSide h)
    {
        if (oneColor) return HandSide.Right;   // blue only
        return h == HandSide.Left ? HandSide.Right : HandSide.Left;
    }

    void AddNote(float beat, HandSide hand, CutDir dir, System.Random rng)
    {
        int col, row;
        if (Stage == 1) { col = -1; row = 1; }                       // one lane in the middle of the screen
        else
        {
            col = oneColor ? rng.Next(0, 4) : (hand == HandSide.Left ? rng.Next(0, 2) : rng.Next(2, 4));
            if (Stage == 2) row = 1;                                  // one row
            else
            {
                double r = rng.NextDouble();
                row = r < 0.45 ? 0 : (r < 0.85 ? 1 : 2);
            }
        }
        Notes.Add(new Note { beat = beat, hand = hand, dir = dir, col = col, row = row });
    }

    float LaneX(Note n) => n.col < 0 ? 0.5f : columns[n.col];

    CutDir PickDir(System.Random rng, CutDir previous)
    {
        if (Stage == 1) return CutDir.Any;
        if (Stage == 2)
        {
            double q = rng.NextDouble();
            if (q < 0.3) return CutDir.Any;
            return previous == CutDir.Down ? CutDir.Up : CutDir.Down;
        }
        // "flow": after a down cut the hand is low, so an up cut is natural (and vice versa)
        if (previous == CutDir.Down && rng.NextDouble() < 0.6) return CutDir.Up;
        if (previous == CutDir.Up && rng.NextDouble() < 0.6) return CutDir.Down;
        double r = rng.NextDouble();
        if (r < 0.30) return CutDir.Down;
        if (r < 0.50) return CutDir.Up;
        if (r < 0.65) return CutDir.Left;
        if (r < 0.80) return CutDir.Right;
        return CutDir.Any;
    }

    // ------------------------------------------------------------------ runtime
    public void ResetRun()
    {
        foreach (var t in active) if (t != null) Destroy(t.gameObject);
        active.Clear();
        nextNote = 0;
        SpawnedCount = 0;
        targetSpeed = Mathf.Max(1f, targetSpeed);
    }

    void Update()
    {
        if (cam == null) cam = Camera.main;
        if (!conductor.Playing || cam == null) return;
        double song = conductor.SongTime;

        // spawn
        while (nextNote < Notes.Count && conductor.BeatToTime(Notes[nextNote].beat) - travelTime <= song)
        {
            var n = Notes[nextNote];
            Vector3 lane = cam.ViewportToWorldPoint(new Vector3(LaneX(n), rows[n.row], -cam.transform.position.z));
            lane.z = 0;
            var mat = n.hand == HandSide.Left ? leftHandMaterial : rightHandMaterial;
            var t = Target.Spawn(targetPrefab, mat, nextNote, n, conductor.BeatToTime(n.beat), lane, targetSize);
            t.UpdatePosition(song, targetSpeed);
            active.Add(t);
            nextNote++; SpawnedCount++;
        }

        // move + hit test
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var t = active[i];
            t.UpdatePosition(song, targetSpeed);
            double dt = song - t.hitTime;

            if (!t.resolved && dt >= -curEarly && dt <= curLate)
            {
                foreach (var h in swipes.hands)
                    if (TryCut(t, h, song)) break;
            }
            if (!t.resolved && dt > curLate)
            {
                t.resolved = true;
                Resolve(t, HitResult.Miss, null, song, 0, float.NaN);
            }
            if (t.resolved && (!t.gameObject.activeSelf || t.transform.position.z < -8f))
            {
                active.RemoveAt(i);
                Destroy(t.gameObject);
            }
        }
    }

    bool TryCut(Target t, HandCursor h, double song)
    {
        if (!h.active || !h.newSample || !h.hasSegment) return false;
        if (h.Speed < curMinSpeed) return false;

        // project the cube into screen space S; radius scales with 1/depth
        Vector2 c = swipes.WorldToS(t.transform.position);
        float depth = t.transform.position.z - cam.transform.position.z;
        if (depth <= 0.1f) return false;
        float screenHeightAtDepth = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float r = t.size * 0.5f * curRadiusScale / screenHeightAtDepth;

        if (!SegmentIntersectsCircle(h.prevPos, h.pos, c, r)) return false;

        // judge the cut
        Vector2 swipeDir = h.velocity.normalized;
        float angleErr = float.NaN;
        HitResult res = HitResult.Hit;
        if (strictHands && !oneColor && h.side != t.note.hand) res = HitResult.WrongHand;
        else if (t.note.dir != CutDir.Any)
        {
            angleErr = Vector2.Angle(swipeDir, Target.DirVector(t.note.dir));
            if (angleErr > maxAngleError) res = HitResult.WrongDirection;
        }
        if (t.note.dir != CutDir.Any && float.IsNaN(angleErr))
            angleErr = Vector2.Angle(swipeDir, Target.DirVector(t.note.dir));

        t.resolved = true;
        Resolve(t, res, h.side, song, h.Speed, angleErr);

        if (res == HitResult.Hit) SliceEffects.Slice(t.transform.position, t.size, SwipeTracker.HandColor(t.note.hand), swipeDir);
        else SliceEffects.Burst(t.transform.position, Color.gray, 8, 3f);
        t.gameObject.SetActive(false);
        return true;
    }

    void Resolve(Target t, HitResult res, HandSide? by, double song, float speed, float angleErr)
    {
        var e = new TargetEvent
        {
            id = t.id,
            note = t.note,
            scheduledTime = t.hitTime,
            result = res,
            cutBy = by,
            timingErrorMs = res == HitResult.Miss ? float.NaN : (float)((song - t.hitTime) * 1000.0),
            swipeSpeed = speed,
            swipeAngleErrorDeg = angleErr,
            latencyMs = res == HitResult.Miss ? float.NaN : swipes.ConsumedLatencyMs,
        };
        OnTargetResolved?.Invoke(e, t);
    }

    /// <summary>Closest point on segment AB to C, compared against radius r.</summary>
    public static bool SegmentIntersectsCircle(Vector2 a, Vector2 b, Vector2 c, float r)
    {
        Vector2 ab = b - a;
        float len2 = ab.sqrMagnitude;
        float u = len2 > 1e-10f ? Mathf.Clamp01(Vector2.Dot(c - a, ab) / len2) : 0f;
        Vector2 closest = a + ab * u;
        return (closest - c).sqrMagnitude <= r * r;
    }
}
