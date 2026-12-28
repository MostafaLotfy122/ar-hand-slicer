using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

[Serializable]
public class TrackedHandData
{
    public string h;     // "Left" or "Right" (the player's real hand)
    public float s;      // handedness confidence
    public float[] lm;   // 21 landmarks * (x, y, z), normalised image coordinates, y down
}

[Serializable]
public class HandPacket
{
    public int seq;
    public double t;       // capture time on the tracker's clock (s)
    public float fps;      // tracker loop rate
    public float lum;      // mean frame luminance 0..255 (camera picture)
    public int w, h;       // camera resolution
    public float proc_ms;  // capture -> send, measured by the tracker
    public TrackedHandData[] hands;
}

/// <summary>
/// Receives landmark packets (JSON) and camera frames (JPEG) from hand_tracker.py over UDP.
/// Sockets run on background threads; parsing and texture upload happen on the main thread.
/// </summary>
[DefaultExecutionOrder(-100)]
public class HandTrackingReceiver : MonoBehaviour
{
    public int landmarkPort = 5052;
    public int videoPort = 5053;

    static readonly Stopwatch clock = Stopwatch.StartNew();
    /// <summary>High-resolution local clock (seconds) used for all latency measurements.</summary>
    public static double Now => clock.Elapsed.TotalSeconds;

    public HandPacket Latest { get; private set; }
    public int PacketVersion { get; private set; }
    public double LatestReceiveTime { get; private set; } = -1;   // Now() when the packet arrived
    public int PacketsDropped { get; private set; }               // superseded before Unity used them
    public Texture2D VideoTexture { get; private set; }
    public int VideoVersion { get; private set; }

    public bool Connected => LatestReceiveTime > 0 && Now - LatestReceiveTime < 1.0;

    UdpClient lmClient, videoClient;
    Thread lmThread, videoThread;
    volatile bool running;

    readonly object lmLock = new object();
    string pendingJson;
    double pendingReceiveTime;
    int pendingCount;

    readonly object videoLock = new object();
    byte[] pendingJpeg;

    void OnEnable()
    {
        running = true;
        lmClient = Open(landmarkPort);
        videoClient = Open(videoPort);
        if (lmClient != null) { lmThread = new Thread(LandmarkLoop) { IsBackground = true }; lmThread.Start(); }
        if (videoClient != null) { videoThread = new Thread(VideoLoop) { IsBackground = true }; videoThread.Start(); }
    }

    UdpClient Open(int port)
    {
        try { return new UdpClient(new IPEndPoint(IPAddress.Loopback, port)); }
        catch (Exception e) { Debug.LogError($"[HandTracking] Cannot open UDP port {port}: {e.Message}"); return null; }
    }

    void LandmarkLoop()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = lmClient.Receive(ref any);
                double t = Now;
                string json = System.Text.Encoding.UTF8.GetString(data);
                lock (lmLock) { pendingJson = json; pendingReceiveTime = t; pendingCount++; }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { return; }
        }
    }

    void VideoLoop()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = videoClient.Receive(ref any);
                lock (videoLock) pendingJpeg = data;
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { return; }
        }
    }


    void Update()
    {
        string json = null; double rt = 0; int count = 0;
        lock (lmLock)
        {
            if (pendingJson != null) { json = pendingJson; rt = pendingReceiveTime; count = pendingCount; pendingJson = null; pendingCount = 0; }
        }
        if (json != null)
        {
            try
            {
                var p = JsonUtility.FromJson<HandPacket>(json);
                if (p.hands == null) p.hands = new TrackedHandData[0];
                Latest = p;
                LatestReceiveTime = rt;
                PacketVersion++;
                PacketsDropped += Mathf.Max(0, count - 1);
            }
            catch (Exception e) { Debug.LogWarning("[HandTracking] Bad packet: " + e.Message); }
        }

        byte[] jpg = null;
        lock (videoLock) { if (pendingJpeg != null) { jpg = pendingJpeg; pendingJpeg = null; } }
        if (jpg != null)
        {
            if (VideoTexture == null) VideoTexture = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp };
            if (VideoTexture.LoadImage(jpg, false)) VideoVersion++;
        }
    }

    void OnDisable()
    {
        running = false;
        try { lmClient?.Close(); } catch { }
        try { videoClient?.Close(); } catch { }
        lmClient = null; videoClient = null;
    }
}
