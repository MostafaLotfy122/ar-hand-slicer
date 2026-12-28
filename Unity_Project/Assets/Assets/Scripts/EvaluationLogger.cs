using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

public class SessionSummary
{
    public string sessionId, condition, inputMode, difficulty;
    public bool filter, strictHands;
    public int targets, hits, wrongDirection, wrongHand, misses;
    public float accuracy, cutRate;
    public float meanAbsTimingMs, sdTimingMs, meanAngleErr;
    public float meanLatencyMs, p95LatencyMs, meanTrackerMs, meanUnityMs;
    public float detectionRate, meanLuminance, trackerFps, unityFps;
    public int packets, packetsDropped;
    public string folder;
}

/// <summary>
/// Records everything needed for the evaluation (hit accuracy, latency, robustness under
/// lighting) into CSV files: targets_*.csv, packets_*.csv, frames_*.csv and a running summary.csv.
/// </summary>
public class EvaluationLogger : MonoBehaviour
{
    public bool Recording { get; private set; }
    public SessionSummary Last { get; private set; }
    public string ResultsFolder { get; private set; }

    static readonly CultureInfo IC = CultureInfo.InvariantCulture;

    // ---- automatic lighting name, from the average ORIGINAL camera brightness (0..255) of a round
    public const string AutoCondition = "auto";
    public const float DimBelow = 60f;      // average brightness below this = "dim"
    public const float BrightAbove = 170f;  // average brightness above this = "bright", between = "normal"

    public static string LightingLabel(float brightness) =>
        float.IsNaN(brightness) ? "no-camera" : brightness < DimBelow ? "dim" : brightness > BrightAbove ? "bright" : "normal";
    readonly List<TargetEvent> targets = new List<TargetEvent>();
    readonly StringBuilder packetsCsv = new StringBuilder();
    readonly StringBuilder framesCsv = new StringBuilder();
    readonly List<float> latencies = new List<float>(), trackerMs = new List<float>(), unityMs = new List<float>();
    readonly List<float> lum = new List<float>(), trackerFps = new List<float>(), frameDt = new List<float>();
    int packetsWithHand, packets;
    int droppedAtStart;
    SessionSummary cur;

    SwipeTracker swipes;
    BeatConductor conductor;
    HandTrackingReceiver receiver;

    void Start()
    {
        swipes = GetComponent<SwipeTracker>();
        conductor = GetComponent<BeatConductor>();
        receiver = GetComponent<HandTrackingReceiver>();
    }

    void Awake()
    {
#if UNITY_EDITOR
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string sibling = Path.GetFullPath(Path.Combine(projectRoot, "..", "Results"));
        ResultsFolder = Directory.Exists(sibling) ? sibling : Path.Combine(projectRoot, "Results");
#else
        ResultsFolder = Path.Combine(Application.persistentDataPath, "Results");
#endif
    }

    static string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.###", IC);
    static string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.####", IC);

    public void StartSession(string condition, string inputMode, string difficulty, bool filter, bool strict)
    {
        targets.Clear(); packetsCsv.Clear(); framesCsv.Clear();
        latencies.Clear(); trackerMs.Clear(); unityMs.Clear(); lum.Clear(); trackerFps.Clear(); frameDt.Clear();
        packets = packetsWithHand = 0;
        droppedAtStart = receiver != null ? receiver.PacketsDropped : 0;
        cur = new SessionSummary
        {
            sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss"),
            condition = condition, inputMode = inputMode, difficulty = difficulty, filter = filter, strictHands = strict
        };
        packetsCsv.AppendLine("song_time,seq,hands,left,right,luminance,tracker_fps,tracker_ms,unity_ms,total_latency_ms");
        framesCsv.AppendLine("song_time,dt_ms,fps");
        Recording = true;
    }

    public void LogTarget(TargetEvent e)
    {
        if (Recording) targets.Add(e);
    }

    void LateUpdate()
    {
        if (!Recording) return;
        double st = conductor.SongTime;
        float dt = Time.unscaledDeltaTime;
        frameDt.Add(dt);
        framesCsv.Append(F(st)).Append(',').Append(F(dt * 1000f)).Append(',').AppendLine(F(1f / Mathf.Max(dt, 1e-4f)));

        var p = swipes.ConsumedPacket;
        if (p != null)
        {
            packets++;
            bool l = false, r = false;
            foreach (var h in p.hands) { if (h.h == "Left") l = true; else r = true; }
            if (p.hands.Length > 0) packetsWithHand++;
            latencies.Add(swipes.ConsumedLatencyMs); trackerMs.Add(swipes.ConsumedTrackerMs); unityMs.Add(swipes.ConsumedUnityMs);
            lum.Add(p.lum); trackerFps.Add(p.fps);
            packetsCsv.Append(F(st)).Append(',').Append(p.seq).Append(',').Append(p.hands.Length).Append(',')
                .Append(l ? 1 : 0).Append(',').Append(r ? 1 : 0).Append(',').Append(F(p.lum)).Append(',')
                .Append(F(p.fps)).Append(',').Append(F(swipes.ConsumedTrackerMs)).Append(',')
                .Append(F(swipes.ConsumedUnityMs)).Append(',').AppendLine(F(swipes.ConsumedLatencyMs));
        }
    }

    public SessionSummary EndSession()
    {
        if (!Recording) return Last;
        Recording = false;
        var s = cur;
        s.targets = targets.Count;
        s.hits = targets.Count(t => t.result == HitResult.Hit);
        s.wrongDirection = targets.Count(t => t.result == HitResult.WrongDirection);
        s.wrongHand = targets.Count(t => t.result == HitResult.WrongHand);
        s.misses = targets.Count(t => t.result == HitResult.Miss);
        s.accuracy = s.targets > 0 ? (float)s.hits / s.targets : float.NaN;
        s.cutRate = s.targets > 0 ? (float)(s.targets - s.misses) / s.targets : float.NaN;

        var timing = targets.Where(t => t.result != HitResult.Miss).Select(t => t.timingErrorMs).ToList();
        s.meanAbsTimingMs = timing.Count > 0 ? timing.Average(x => Math.Abs(x)) : float.NaN;
        if (timing.Count > 1)
        {
            float m = timing.Average();
            s.sdTimingMs = Mathf.Sqrt(timing.Sum(x => (x - m) * (x - m)) / (timing.Count - 1));
        }
        else s.sdTimingMs = float.NaN;
        var ang = targets.Where(t => !float.IsNaN(t.swipeAngleErrorDeg)).Select(t => t.swipeAngleErrorDeg).ToList();
        s.meanAngleErr = ang.Count > 0 ? ang.Average() : float.NaN;

        s.packets = packets;
        s.packetsDropped = (receiver != null ? receiver.PacketsDropped : 0) - droppedAtStart;
        s.meanLatencyMs = Mean(latencies); s.p95LatencyMs = Percentile(latencies, 0.95f);
        s.meanTrackerMs = Mean(trackerMs); s.meanUnityMs = Mean(unityMs);
        s.detectionRate = packets > 0 ? (float)packetsWithHand / packets : float.NaN;
        s.meanLuminance = Mean(lum); s.trackerFps = Mean(trackerFps);
        if (s.condition == AutoCondition) s.condition = LightingLabel(s.meanLuminance);
        s.unityFps = frameDt.Count > 0 ? frameDt.Count / frameDt.Sum() : float.NaN;

        try
        {
            Directory.CreateDirectory(ResultsFolder);
            string id = s.sessionId + "_" + s.condition + "_" + s.inputMode;
            File.WriteAllText(Path.Combine(ResultsFolder, $"targets_{id}.csv"), TargetsCsv());
            File.WriteAllText(Path.Combine(ResultsFolder, $"packets_{id}.csv"), packetsCsv.ToString());
            File.WriteAllText(Path.Combine(ResultsFolder, $"frames_{id}.csv"), framesCsv.ToString());
            string summaryPath = Path.Combine(ResultsFolder, "summary.csv");
            // the columns changed (low-light boost removed): keep an older file under another name
            if (File.Exists(summaryPath) && File.ReadLines(summaryPath).First().Contains("boost_on"))
                File.Move(summaryPath, Path.Combine(ResultsFolder, "summary_with_boost_" + s.sessionId + ".csv"));
            bool header = !File.Exists(summaryPath);
            var sb = new StringBuilder();
            if (header) sb.AppendLine("session,condition,input,difficulty,filter,strict_hands,targets,hits,wrong_direction,wrong_hand,misses,accuracy,cut_rate,mean_abs_timing_ms,sd_timing_ms,mean_angle_err_deg,packets,packets_dropped,mean_latency_ms,p95_latency_ms,mean_tracker_ms,mean_unity_ms,detection_rate,mean_luminance,tracker_fps,unity_fps");
            sb.AppendLine(string.Join(",", new[] {
                s.sessionId, s.condition, s.inputMode, s.difficulty, s.filter ? "1" : "0", s.strictHands ? "1" : "0",
                s.targets.ToString(IC), s.hits.ToString(IC), s.wrongDirection.ToString(IC), s.wrongHand.ToString(IC), s.misses.ToString(IC),
                F(s.accuracy), F(s.cutRate), F(s.meanAbsTimingMs), F(s.sdTimingMs), F(s.meanAngleErr),
                s.packets.ToString(IC), s.packetsDropped.ToString(IC), F(s.meanLatencyMs), F(s.p95LatencyMs), F(s.meanTrackerMs), F(s.meanUnityMs),
                F(s.detectionRate), F(s.meanLuminance), F(s.trackerFps), F(s.unityFps) }));
            File.AppendAllText(summaryPath, sb.ToString());
            s.folder = ResultsFolder;
            Debug.Log($"[Evaluation] Results written to {ResultsFolder}");
        }
        catch (Exception ex) { Debug.LogError("[Evaluation] Could not write results: " + ex.Message); }

        Last = s;
        return s;
    }

    string TargetsCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("id,beat,scheduled_time,hand,direction,col,row,result,cut_by,timing_error_ms,swipe_speed,angle_error_deg,latency_ms");
        foreach (var t in targets)
        {
            sb.Append(t.id).Append(',').Append(F(t.note.beat)).Append(',').Append(F(t.scheduledTime)).Append(',')
              .Append(t.note.hand).Append(',').Append(t.note.dir).Append(',').Append(t.note.col).Append(',').Append(t.note.row).Append(',')
              .Append(t.result).Append(',').Append(t.cutBy.HasValue ? t.cutBy.Value.ToString() : "").Append(',')
              .Append(F(t.timingErrorMs)).Append(',').Append(F(t.swipeSpeed)).Append(',')
              .Append(F(t.swipeAngleErrorDeg)).Append(',').AppendLine(F(t.latencyMs));
        }
        return sb.ToString();
    }

    static float Mean(List<float> v)
    {
        var x = v.Where(f => !float.IsNaN(f)).ToList();
        return x.Count > 0 ? x.Average() : float.NaN;
    }

    static float Percentile(List<float> v, float p)
    {
        var x = v.Where(f => !float.IsNaN(f)).OrderBy(f => f).ToList();
        if (x.Count == 0) return float.NaN;
        float idx = p * (x.Count - 1);
        int lo = Mathf.FloorToInt(idx), hi = Mathf.CeilToInt(idx);
        return Mathf.Lerp(x[lo], x[hi], idx - lo);
    }
}
