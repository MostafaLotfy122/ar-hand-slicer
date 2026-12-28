using System.Collections.Generic;
using UnityEngine;

public enum HandSide { Left = 0, Right = 1 }

/// <summary>bay save 7araket soba3y 3ashan ya3mel el sef.</summary>
public class HandCursor
{
    public HandSide side; //Left or right hand?
    public bool active;              // Can the camera see it now?
    public bool newSample;           // did a new position arrived inthis frame
    public bool hasSegment;          // Can we draw a line between those two?
    public Vector2 pos, prevPos;     // Where is the finger now, and where was it before?
    public Vector2 velocity;         // Which direction is it moving, and how fast?
    public float Speed => velocity.magnitude;
    public double lastSampleTime;    // tracker clock (capture time) of the last sample
    public double lastSeenLocal;     // When did we last see it?
    public readonly Vector3[] landmarksWorld = new Vector3[21];
    public bool hasLandmarks;

    public OneEuroFilter2D filter; // hand filter
    public readonly List<KeyValuePair<double, Vector2>> history = new List<KeyValuePair<double, Vector2>>();

    // what you see 
    public GameObject visual; // the saber ball
    public TrailRenderer trail;  // the tail behind it
    public LineRenderer[] bones; // the lines of the hand skeleton
}

//prepares everything before playing
[DefaultExecutionOrder(-50)]
public class SwipeTracker : MonoBehaviour
{
    [Header("Filtering (One Euro)")]
    public bool useFilter = true; // is the One Euro filter on?
    public float minCutoff = 1.2f; // smoothing when the finger is slow
    public float beta = 3.0f; // less smooth when the finger is fast

    [Header("Mapping")]
    [Tooltip("Fraction of the camera image ignored at each border, so the player can reach the edges")]
    [Range(0f, 0.3f)] public float edgeMargin = 0.0f;
    [Tooltip("Landmark used as the blade tip (8 = index fingertip)")]
    public int tipLandmark = 8; // which hand point is the saber (8 = index tip)
    public float lostTimeout = 0.25f; // no hand for 0.25 s: hide the saber

// measure the speed of the hand and draw a line between the last two positions
    [Header("Swipe")]
    [Tooltip("Velocity is measured over this window (s)")]
    public float velocityWindow = 0.08f;  // measure speed over 0.08 s
    [Tooltip("Max gap between samples that still forms a continuous swept segment (s)")]
    public float maxSegmentGap = 0.15f; // longest gap for joining two positions with a line

    [Header("Scene objects")]
    [Tooltip("Sphere with a TrailRenderer for the left index finger (red)")]
    public GameObject leftSaber;
    [Tooltip("Sphere with a TrailRenderer for the right index finger / mouse (blue)")]
    public GameObject rightSaber;
    [Tooltip("Parent whose 6 LineRenderer children draw the left hand skeleton")]
    public Transform leftBones;
    [Tooltip("Parent whose 6 LineRenderer children draw the right hand skeleton")]
    public Transform rightBones;

    public bool mouseMode;
    public bool showSkeleton = true;
    [Tooltip("Draw both sabers blue (mouse mode / 1 player: only blue cubes)")]
    public bool oneColor = true;
    bool? appliedOneColor;

    public readonly HandCursor[] hands = new HandCursor[2];
    public HandCursor Get(HandSide s) => hands[(int)s];

    /// <summary>Latency of the packet consumed this frame (ms): tracker capture->send + Unity receive->use. NaN if none.</summary>
    public float ConsumedLatencyMs { get; private set; } = float.NaN;
    public float ConsumedTrackerMs { get; private set; } = float.NaN;
    public float ConsumedUnityMs { get; private set; } = float.NaN;
    public HandPacket ConsumedPacket { get; private set; }

    HandTrackingReceiver receiver;
    Camera cam;
    int lastVersion = -1;
    public const float CursorDepth = 10f;   // world distance of the saber plane from the camera

    static readonly int[][] Chains =
    {
        new[] { 0, 1, 2, 3, 4 }, new[] { 0, 5, 6, 7, 8 }, new[] { 9, 10, 11, 12 },
        new[] { 13, 14, 15, 16 }, new[] { 0, 17, 18, 19, 20 }, new[] { 5, 9, 13, 17 }
    };

    public static Color HandColor(HandSide s) => s == HandSide.Left ? new Color(1f, 0.25f, 0.3f) : new Color(0.2f, 0.55f, 1f);

    void Awake()
    { //makes two cards, one for each hand, each with its own filter -----(where the finger is),  (did it cut a cube?)
        for (int i = 0; i < 2; i++)
        {
            var h = new HandCursor { side = (HandSide)i, filter = new OneEuroFilter2D(minCutoff, beta) };
            BuildVisual(h); // give it a saber and skeleton
            hands[i] = h; // keep the card
        }
    }

    void Start() { cam = Camera.main; receiver = GetComponent<HandTrackingReceiver>(); }

//sabers are already in the scene: use them, hide them 
    void BuildVisual(HandCursor h)
    {
        var saber = h.side == HandSide.Left ? leftSaber : rightSaber;
        var bones = h.side == HandSide.Left ? leftBones : rightBones;
        if (saber != null && bones != null && bones.GetComponentsInChildren<LineRenderer>(true).Length >= Chains.Length)
        {
            // use the objects placed in the scene
            h.visual = saber;
            h.trail = saber.GetComponent<TrailRenderer>();
            h.bones = bones.GetComponentsInChildren<LineRenderer>(true);
            foreach (var lr in h.bones) lr.enabled = false;
            h.visual.SetActive(false);
            return;
        }
        Debug.LogWarning("[SwipeTracker] Saber / bone objects not assigned in the Inspector: creating them at runtime.");
        Color c = HandColor(h.side);
        var mat = new Material(Shader.Find("Sprites/Default"));

        h.visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        h.visual.name = h.side + " Saber";
        Destroy(h.visual.GetComponent<Collider>());
        h.visual.transform.localScale = Vector3.one * 0.35f;
        var r = h.visual.GetComponent<Renderer>();
        r.material = mat; r.material.color = Color.Lerp(c, Color.white, 0.4f);

        h.trail = h.visual.AddComponent<TrailRenderer>();
        h.trail.time = 0.18f;
        h.trail.minVertexDistance = 0.05f;
        h.trail.widthCurve = AnimationCurve.Linear(0, 0.35f, 1, 0f);
        h.trail.material = mat;
        h.trail.startColor = new Color(c.r, c.g, c.b, 0.9f);
        h.trail.endColor = new Color(c.r, c.g, c.b, 0f);

        h.bones = new LineRenderer[Chains.Length];
        for (int k = 0; k < Chains.Length; k++)
        {
            var go = new GameObject(h.side + " Bone " + k);
            var lr = go.AddComponent<LineRenderer>();
            lr.material = mat;
            lr.positionCount = Chains[k].Length;
            lr.widthMultiplier = 0.06f;
            lr.startColor = lr.endColor = new Color(1f, 1f, 1f, 0.5f);
            lr.enabled = false;
            h.bones[k] = lr;
        }
        h.visual.SetActive(false);
    }

    void ApplyColors() //red or blue
    {
        if (hands == null) return;   // scripts were reloaded during Play
        foreach (var h in hands)
        {
            if (h == null || h.visual == null) continue;
            Color c = HandColor(oneColor ? HandSide.Right : h.side);
            h.visual.GetComponent<Renderer>().material.color = Color.Lerp(c, Color.white, 0.4f);
            if (h.trail == null) continue;
            h.trail.startColor = new Color(c.r, c.g, c.b, 0.9f);
            h.trail.endColor = new Color(c.r, c.g, c.b, 0f);
        }
        appliedOneColor = oneColor;
    }
//screen's shape , Width ÷ height. A 16:9 screen gives 1.78.
    float Aspect => cam != null ? cam.aspect : (float)Screen.width / Screen.height;

    //camera to game screen
    Vector2 ImageToS(float x, float y)
    { // ma2asat el camera 3ashan tezhar wa keda
        float m = edgeMargin;
        float vx = (x - m) / (1f - 2f * m);
        float vy = 1f - (y - m) / (1f - 2f * m);
        return new Vector2(vx * Aspect, vy);
    }
// game to 3d 
    public Vector3 SToWorld(Vector2 s, float depth = CursorDepth)
    {
        return cam.ViewportToWorldPoint(new Vector3(s.x / Aspect, s.y, depth));
    }
// 3D world to game
    public Vector2 WorldToS(Vector3 w)
    {
        Vector3 v = cam.WorldToViewportPoint(w);
        return new Vector2(v.x * Aspect, v.y);
    }

    void Update()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || hands == null) return;   // hands == null: scripts were reloaded during Play
        if (appliedOneColor != oneColor) ApplyColors();
        foreach (var h in hands) { h.newSample = false; h.filter.SetParams(minCutoff, beta); }
        ConsumedLatencyMs = ConsumedTrackerMs = ConsumedUnityMs = float.NaN;
        ConsumedPacket = null;
        double now = HandTrackingReceiver.Now;

// mouse mode
        if (mouseMode)
        {
            Vector2 mp = InputCompat.MousePosition;
            var side = HandSide.Right;   // mouse = blue only
            var other = Get(side == HandSide.Left ? HandSide.Right : HandSide.Left);
            other.active = false; // only one saber
            Vector2 s = new Vector2(mp.x / Screen.width * Aspect, mp.y / Screen.height);// convert pixels to S
            AddSample(Get(side), s, Time.unscaledTimeAsDouble, now, null);// treat the mouse like a finger
        }
        //hand mode, from message arrive from python read wa give kol hand new poeition 
        else if (receiver != null && receiver.PacketVersion != lastVersion && receiver.Latest != null)
        {
            lastVersion = receiver.PacketVersion; // remember: this message is used now
            var p = receiver.Latest; // p = the message
            ConsumedPacket = p; // keep it for the results file

            //measure the delay
            ConsumedTrackerMs = p.proc_ms; // time spent in Python
            ConsumedUnityMs = (float)((now - receiver.LatestReceiveTime) * 1000.0); // time waiting in Unity
            ConsumedLatencyMs = ConsumedTrackerMs + ConsumedUnityMs;  // total delay

    //read the hands
            bool[] seen = new bool[2]; // [left used?, right used?] both false at first
            foreach (var hd in p.hands)// for each hand in the message
            {
                if (hd.lm == null || hd.lm.Length < 63) continue; // incomplete data: skip
                var side = hd.h == "Left" ? HandSide.Left : HandSide.Right; // which hand is this?
                if (seen[(int)side])  // this side is already taken
                {
                    var other = side == HandSide.Left ? HandSide.Right : HandSide.Left;
                    if (seen[(int)other]) continue; // both taken: ignore this hand
                    side = other; // use the free side
                }
                seen[(int)side] = true; // mark it as taken
                var hc = Get(side); // get that hand's card
                int k = Mathf.Clamp(tipLandmark, 0, 20); // point 8, kept between 0 and 20
                AddSample(hc, ImageToS(hd.lm[k * 3], hd.lm[k * 3 + 1]), p.t, now, hd.lm); // save the new position
            }
        }
//lost hands
        foreach (var h in hands)
        {
            if (h.active && now - h.lastSeenLocal > lostTimeout) // not seen for 0.25 s
            {// hide it and forget its past
                h.active = false; h.hasSegment = false; h.history.Clear(); h.filter.Reset ();
            }// draw the saber
            UpdateVisual(h);
        }
    }

    void AddSample(HandCursor h, Vector2 raw, double t, double now, float[] lm)
    {//smooth the position
        bool continuous = h.active && (t - h.lastSampleTime) <= maxSegmentGap && (t - h.lastSampleTime) > 0; 
        if (!h.active) h.filter.Reset(); // hand just came back: forget the past
        Vector2 p = useFilter ? h.filter.Filter(raw, t) : raw; // the position after smoothing

        h.prevPos = continuous ? h.pos : p; // the old position becomes "previous"
        h.pos = p; // the new position
        h.hasSegment = continuous;// is there a line that can cut?
        h.newSample = true;
        h.active = true;
        h.lastSampleTime = t;
        h.lastSeenLocal = now;

//measure the speed
        h.history.Add(new KeyValuePair<double, Vector2>(t, p)); // add (time, position)
        // delete positions older than 0.3 s (keeps at least 2)
        while (h.history.Count > 2 && t - h.history[0].Key > 0.3) h.history.RemoveAt(0);
        h.velocity = Vector2.zero;
        // go back to a position at least 0.08 s old
        for (int i = h.history.Count - 2; i >= 0; i--)
        {
            double dt = t - h.history[i].Key;
            if (dt >= velocityWindow || i == 0)
            {
                if (dt > 1e-4) h.velocity = (p - h.history[i].Value) / (float)dt;
                break;
            }
        }

        h.hasLandmarks = lm != null;
        if (lm != null) 
        // all 21 points
            for (int i = 0; i < 21; i++)
                h.landmarksWorld[i] = SToWorld(ImageToS(lm[i * 3], lm[i * 3 + 1]), CursorDepth + 0.5f);
    }
 
    void UpdateVisual(HandCursor h)// controls what you see for one hand
    { //show or hide the saber
        if (h.visual.activeSelf != h.active) // if the saber is not in the right state
        {
            h.visual.SetActive(h.active); // hand visible = saber visible
            if (h.active && h.trail != null) h.trail.Clear();// start a new trail
        }
        // move the saber
        if (h.active) h.visual.transform.position = SToWorld(h.pos); // put the ball at the fingertip

        // draw the skeleton
        bool showBones = h.active && showSkeleton && h.hasLandmarks && !mouseMode; // all four must be true
        for (int k = 0; k < Chains.Length; k++)
        {
            var lr = h.bones[k]; // line number k
            lr.enabled = showBones; // turn it on or off
            if (!showBones) continue; // off: nothing to draw
            for (int j = 0; j < Chains[k].Length; j++) lr.SetPosition(j, h.landmarksWorld[Chains[k][j]]); // draw the line between the points
        }
    }
// called when a new game starts
    public void ResetAll()
    {
        foreach (var h in hands) { h.active = false; h.history.Clear(); h.filter.Reset(); h.hasSegment = false; }
    }
}
