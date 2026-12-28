using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public enum GameState { Menu, Playing, Results }

/// <summary>
/// Game flow and scoring. The camera, light, UI Canvas (menu / HUD / results panels and their
/// buttons), sabers and target prefab are all objects in the scene (Assets/Scenes/Game.unity),
/// connected to this component in the Inspector. The UI buttons call the public methods below
/// through their OnClick events; the keyboard shortcuts are only extras.
/// </summary>
[RequireComponent(typeof(HandTrackingReceiver))]
[RequireComponent(typeof(BeatConductor))]
[RequireComponent(typeof(SwipeTracker))]
[RequireComponent(typeof(TargetSpawner))]
[RequireComponent(typeof(EvaluationLogger))]
[RequireComponent(typeof(ARBackground))]
public class GameManager : MonoBehaviour
{

    [Header("Panels (Canvas children)")]
    public GameObject menuPanel;
    public GameObject hudPanel;
    public GameObject resultsPanel;

    [Header("Menu")]
    public Text menuInfoText;
    public Text cameraStatusText;
    public Button[] levelButtons = new Button[TargetSpawner.MaxLevel];
    public Text playersButtonLabel;
    public Text inputButtonLabel;
    public Button strictHandsButton;
    public Text strictHandsButtonLabel;
    public Text cameraPictureButtonLabel;
    public Text skeletonButtonLabel;

    [Header("HUD toolbar")]
    public Text hudCameraPictureLabel;
    public Text hudSkeletonLabel;

    [Header("Theme (button colours)")]
    public Color selectedButtonColor = new Color(0.16f, 0.47f, 0.95f);
    public Color normalButtonColor = new Color(0.16f, 0.19f, 0.27f);

    [Header("HUD")]
    public Text scoreText;
    public Text comboText;
    public Text accuracyText;
    public Text levelText;
    public Text statusText;
    public Text centerText;
    public Image flashImage;
    [Tooltip("UI Text prefab used for the +100 / MISS popups")]
    public Text popupPrefab;

    [Header("Results")]
    public Text resultsTitleText;
    public Text resultsBodyText;
    public Button nextLevelButton;

    [Header("Rules")]
    [Tooltip("false = 1 player (blue cubes only, any hand), true = 2 players (red = left hand, blue = right hand)")]
    public bool twoPlayers;
    [Range(0f, 1f)] public float passAccuracy = 0.7f;   // accuracy needed to unlock the next level

    public GameState State { get; private set; } = GameState.Menu;
    public int Score { get; private set; }
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int Multiplier => 1 + Mathf.Min(Combo / 8, 3);

    int hits, total;
    bool levelPassed;
    bool forceMouse;    // the player chose the mouse even though the camera works

    /// <summary>Mouse mode and 1-player mode use blue cubes only.</summary>
    bool OneColor => swipes.mouseMode || !twoPlayers;
    /// <summary>The last level was passed: the game is finished.</summary>
    bool GameComplete => State == GameState.Results && levelPassed && spawner.level >= TargetSpawner.MaxLevel;

    HandTrackingReceiver receiver;
    BeatConductor conductor;
    SwipeTracker swipes;
    TargetSpawner spawner;
    EvaluationLogger logger;
    ARBackground background;
    Camera cam;
    Canvas canvas;

    AudioClip sliceClip, badClip, missClip;

    class Popup { public Text text; public Vector3 world; public float born; }
    readonly List<Popup> popups = new List<Popup>();
    float flash;
    float fpsSmoothed = 60f;


    void Awake()
    {
        receiver = GetComponent<HandTrackingReceiver>();
        conductor = GetComponent<BeatConductor>();
        swipes = GetComponent<SwipeTracker>();
        spawner = GetComponent<TargetSpawner>();
        logger = GetComponent<EvaluationLogger>();
        background = GetComponent<ARBackground>();
        sliceClip = ProceduralAudio.CreateSlice();
        badClip = ProceduralAudio.CreateBadCut();
        missClip = ProceduralAudio.CreateMiss();
        spawner.OnTargetResolved += HandleTarget;
        swipes.useFilter = true;   // One Euro smoothing is always on
        Application.targetFrameRate = 60;   // 60 is smooth; a higher rate only takes CPU away from the hand tracker
        QualitySettings.vSyncCount = 0;
        if (menuPanel == null || hudPanel == null || resultsPanel == null)
            Debug.LogError("[GameManager] UI panels are not assigned. Open Assets/Scenes/Game.unity, or run the menu 'AR Slicer/Build Scene'.");
    }

    void Start()
    {
        cam = Camera.main;
        if (popupPrefab != null) canvas = popupPrefab.canvas != null ? popupPrefab.canvas : FindAnyObjectByType<Canvas>();
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        ShowMenu();
    }

    // ------------------------------------------------------------------ button actions (OnClick)
    public void StartGame()
    {
        if (GameComplete) spawner.level = 1;     // after the last level, play again from level 1
        spawner.ResetRun();
        spawner.oneColor = swipes.oneColor = OneColor;
        spawner.GenerateBeatmap(conductor.TotalBeats);
        swipes.ResetAll();
        swipes.useFilter = true;
        Score = Combo = MaxCombo = hits = total = 0;
        levelPassed = false;
        ClearPopups();
        string mode = swipes.mouseMode ? "mouse" : (twoPlayers ? "hand-2p" : "hand-1p");
        logger.StartSession(EvaluationLogger.AutoCondition, mode,   // lighting name is set from the measured brightness
                            "level" + spawner.level, swipes.useFilter, spawner.strictHands && !OneColor);
        conductor.StartSong(2.0);
        State = GameState.Playing;
        ShowPanel(hudPanel);
    }

    public void SetLevel(int level)
    {
        if (State == GameState.Playing) return;
        spawner.level = Mathf.Clamp(level, 1, TargetSpawner.MaxLevel);
    }

    public void TogglePlayers() { if (State != GameState.Playing) twoPlayers = !twoPlayers; }

    public void ToggleMouse() { if (State != GameState.Playing) forceMouse = !forceMouse; }


    /// <summary>Show / hide the webcam picture behind the game (V).</summary>
    public void ToggleCameraPicture() { background.show = !background.show; }


    /// <summary>Show / hide the hand skeleton lines (D).</summary>
    public void ToggleSkeleton() { swipes.showSkeleton = !swipes.showSkeleton; }

    /// <summary>2 players: red cubes only for the left hand, blue only for the right hand (H).</summary>
    public void ToggleStrictHands() { if (State != GameState.Playing) spawner.strictHands = !spawner.strictHands; }

    public void NextLevel()
    {
        if (State != GameState.Results || spawner.level >= TargetSpawner.MaxLevel) return;
        spawner.level++;
        StartGame();
    }

    public void Retry()
    {
        if (State == GameState.Playing) return;
        StartGame();
    }

    public void ShowMenu()
    {
        if (State == GameState.Playing) EndGame();
        State = GameState.Menu;
        ClearPopups();
        ShowPanel(menuPanel);
    }

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ------------------------------------------------------------------ flow
    void EndGame()
    {
        conductor.StopSong();
        logger.EndSession();
        spawner.ResetRun();
        levelPassed = total > 0 && (float)hits / total >= passAccuracy;
        State = GameState.Results;
        ClearPopups();
        ShowPanel(resultsPanel);
    }

    void ShowPanel(GameObject panel)
    {
        if (menuPanel != null) menuPanel.SetActive(panel == menuPanel);
        if (hudPanel != null) hudPanel.SetActive(panel == hudPanel);
        if (resultsPanel != null) resultsPanel.SetActive(panel == resultsPanel);
    }

    void HandleTarget(TargetEvent e, Target t)
    {
        logger.LogTarget(e);
        total++;
        Vector3 at = t.transform.position;
        switch (e.result)
        {
            case HitResult.Hit:
                hits++;
                Combo++; MaxCombo = Mathf.Max(MaxCombo, Combo);
                int timingBonus = Mathf.RoundToInt(Mathf.Clamp01(1f - Mathf.Abs(e.timingErrorMs) / 250f) * 15f);
                int pts = (100 + timingBonus) * Multiplier;
                Score += pts;
                conductor.Sfx.PlayOneShot(sliceClip, 0.9f);
                AddPopup("+" + pts, at, Color.white);
                flash = 0.25f;
                break;
            case HitResult.WrongDirection:
                Combo = 0; conductor.Sfx.PlayOneShot(badClip, 0.7f);
                AddPopup("WRONG WAY", at, new Color(1f, 0.7f, 0.2f));
                break;
            case HitResult.WrongHand:
                Combo = 0; conductor.Sfx.PlayOneShot(badClip, 0.7f);
                AddPopup("WRONG HAND", at, new Color(1f, 0.7f, 0.2f));
                break;
            case HitResult.Miss:
                Combo = 0; conductor.Sfx.PlayOneShot(missClip, 0.5f);
                AddPopup("MISS", new Vector3(at.x, at.y, 0), new Color(1f, 0.3f, 0.3f));
                break;
        }
    }

    void AddPopup(string text, Vector3 world, Color c)
    {
        if (popupPrefab == null || hudPanel == null) return;
        var t = Instantiate(popupPrefab, hudPanel.transform);
        t.text = text;
        t.color = c;
        t.gameObject.SetActive(true);
        popups.Add(new Popup { text = t, world = world, born = Time.time });
    }

    void ClearPopups()
    {
        foreach (var p in popups) if (p.text != null) Destroy(p.text.gameObject);
        popups.Clear();
    }

    // ------------------------------------------------------------------ screenshots (F12)
    /// <summary>Saves the Game view (with the UI) to Results/Screenshots/shot_&lt;time&gt;_&lt;state&gt;.png, about 1920x1080.</summary>
    public void TakeScreenshot()
    {
        string state = State == GameState.Playing ? "playing" : State == GameState.Results ? "results" : "menu";
        string dir = System.IO.Path.Combine(logger.ResultsFolder, "Screenshots");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"shot_{System.DateTime.Now:yyyyMMdd_HHmmss}_{state}.png");
        int superSize = Mathf.Max(1, Mathf.CeilToInt(1920f / Mathf.Max(1, Screen.width)));
        ScreenCapture.CaptureScreenshot(path, superSize);
        Debug.Log("[Screenshot] saved " + path);
        Invoke(nameof(ShowScreenshotToast), 0.25f);   // after the capture, so the toast is not in the picture
    }

    void ShowScreenshotToast()
    {
        if (popupPrefab == null || canvas == null) return;
        var t = Instantiate(popupPrefab, canvas.transform);
        t.text = "Saved screenshot (Results/Screenshots)";
        t.color = new Color(0.6f, 1f, 0.7f);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        t.rectTransform.anchoredPosition = new Vector2(0, 60);
        t.rectTransform.sizeDelta = new Vector2(900, 50);
        t.gameObject.SetActive(true);
        Destroy(t.gameObject, 1.5f);
    }

    // ------------------------------------------------------------------ update
    void Update()
    {
        fpsSmoothed = Mathf.Lerp(fpsSmoothed, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
        flash = Mathf.Max(0, flash - Time.deltaTime);

        // Mouse is used when the player chose it OR when the hand tracker sends nothing
        // (camera closed), so the game is always playable. Hand tracking comes back by itself.
        bool wantMouse = forceMouse || !receiver.Connected;
        if (swipes.mouseMode != wantMouse) swipes.mouseMode = wantMouse;
        if (State != GameState.Playing) swipes.oneColor = spawner.oneColor = OneColor;
        else if (swipes.mouseMode) spawner.oneColor = true;   // camera lost mid-round: the mouse may cut any cube

        HandleKeyboard();
        RefreshUI();
    }

    /// <summary>Keyboard shortcuts for the same actions as the buttons.</summary>
    void HandleKeyboard()
    {
        if (InputCompat.KeyDown(KeyCode.F12)) TakeScreenshot();
        if (InputCompat.KeyDown(KeyCode.V)) ToggleCameraPicture();
        if (InputCompat.KeyDown(KeyCode.D)) ToggleSkeleton();
        if (State == GameState.Playing)
        {
            if (InputCompat.KeyDown(KeyCode.Escape)) EndGame();
            else if (conductor.SongTime > conductor.SongLength + 0.5 || (spawner.AllResolved && conductor.SongTime > 0 && spawner.SpawnedCount > 0))
                EndGame();
            return;
        }

        if (InputCompat.KeyDown(KeyCode.Space) || InputCompat.KeyDown(KeyCode.Return) || InputCompat.KeyDown(KeyCode.KeypadEnter)) { StartGame(); return; }
        if (InputCompat.KeyDown(KeyCode.N)) { NextLevel(); return; }
        if (InputCompat.KeyDown(KeyCode.Escape)) ShowMenu();
        for (int d = 1; d <= TargetSpawner.MaxLevel; d++)
            if (InputCompat.DigitDown(d)) SetLevel(d);
        if (InputCompat.KeyDown(KeyCode.M)) ToggleMouse();
        if (InputCompat.KeyDown(KeyCode.P)) TogglePlayers();
        if (InputCompat.KeyDown(KeyCode.H)) ToggleStrictHands();
    }

    /// <summary>Camera brightness, e.g. "120/255".</summary>
    string Brightness()
    {
        if (!receiver.Connected || receiver.Latest == null) return "-";
        var p = receiver.Latest;
        return $"{p.lum:0}/255";
    }

    /// <summary>Lighting name from the camera brightness right now (dim / normal / bright).</summary>
    string LiveLighting() =>
        receiver.Connected && receiver.Latest != null ? EvaluationLogger.LightingLabel(receiver.Latest.lum) : "-";

    string CameraStatus =>
        !receiver.Connected ? "<color=#ffb060>Camera not connected - using MOUSE</color>  (double-click START_TRACKER.bat for hand tracking)" :
        forceMouse ? "Camera connected - using MOUSE (you chose mouse)" :
        $"<color=#80ff80>Camera connected - hand tracking</color>  ({receiver.Latest.fps:0} fps, {receiver.Latest.hands.Length} hand(s), brightness {Brightness()})" +
        (receiver.Latest.lum < 40 ? "  <color=#ffb060>Room is dark - turn on a light</color>" : "");

    void RefreshUI()
    {
        switch (State)
        {
            case GameState.Menu: RefreshMenu(); break;
            case GameState.Playing: RefreshHud(); break;
            case GameState.Results: RefreshResults(); break;
        }
        if (flashImage != null)
        {
            flashImage.enabled = flash > 0;
            flashImage.color = new Color(1, 1, 1, flash * 0.4f);
        }
    }

    void RefreshMenu()
    {
        if (cameraStatusText != null) cameraStatusText.text = CameraStatus;
        if (menuInfoText != null)
        {
            string how = OneColor
                ? "Slice the <color=#4090ff>blue</color> cubes on the beat" + (swipes.mouseMode ? " with the mouse." : " with your index finger (either hand).")
                : "2 players: <color=#ff6070>red</color> = left hand, <color=#4090ff>blue</color> = right hand.";
            menuInfoText.text =
                how + "\nSwipe in the arrow's direction (dot = any direction).\n\n" +
                $"Level <b>{spawner.level} of {TargetSpawner.MaxLevel}</b>: {TargetSpawner.LevelDescription(spawner.level)}";
        }
        for (int i = 0; i < levelButtons.Length; i++)
            if (levelButtons[i] != null && levelButtons[i].image != null)
                levelButtons[i].image.color = (i + 1 == spawner.level) ? selectedButtonColor : normalButtonColor;
        if (playersButtonLabel != null) playersButtonLabel.text = twoPlayers ? "Players: 2" : "Players: 1";
        if (inputButtonLabel != null) inputButtonLabel.text = swipes.mouseMode ? "Input: Mouse" : "Input: Hand";
        if (strictHandsButton != null) strictHandsButton.interactable = !OneColor;
        if (strictHandsButtonLabel != null) strictHandsButtonLabel.text = OneColor ? "Strict hands: 2P only" : "Strict hands: " + OnOff(spawner.strictHands);
        if (cameraPictureButtonLabel != null) cameraPictureButtonLabel.text = "Camera picture: " + OnOff(background.show);
        if (skeletonButtonLabel != null) skeletonButtonLabel.text = "Hand skeleton: " + OnOff(swipes.showSkeleton);
    }

    static string OnOff(bool on) => on ? "ON" : "OFF";

    void RefreshHudToolbar()
    {
        if (hudCameraPictureLabel != null) hudCameraPictureLabel.text = "Camera: " + OnOff(background.show);
        if (hudSkeletonLabel != null) hudSkeletonLabel.text = "Skeleton: " + OnOff(swipes.showSkeleton);
    }

    void RefreshHud()
    {
        RefreshHudToolbar();
        if (scoreText != null) scoreText.text = $"{Score}";
        if (comboText != null) comboText.text = Combo > 1 ? $"{Combo} COMBO  x{Multiplier}" : "";
        if (accuracyText != null) accuracyText.text = total > 0 ? $"Accuracy {100f * hits / total:0}%" : "";
        if (levelText != null) levelText.text = $"Level {spawner.level} of {TargetSpawner.MaxLevel}   cube {Mathf.Min(total, spawner.Notes.Count)}/{spawner.Notes.Count}";
        if (statusText != null)
        {
            string bright = Brightness();
            string s = $"Lighting: {LiveLighting()}   Brightness: {bright}";
            s += $"\n{fpsSmoothed:0} fps" + (float.IsNaN(swipes.ConsumedLatencyMs) ? "" : $"   latency {swipes.ConsumedLatencyMs:0.0} ms");
            statusText.text = s;
        }
        if (centerText != null) centerText.text = conductor.SongTime < 0 ? "GET READY" : "";

        // popups float up from the cube that produced them
        if (cam == null) cam = Camera.main;
        var canvasRect = canvas != null ? canvas.transform as RectTransform : null;
        for (int i = popups.Count - 1; i >= 0; i--)
        {
            var p = popups[i];
            float age = Time.time - p.born;
            if (age > 0.7f || p.text == null || cam == null || canvasRect == null)
            {
                if (p.text != null) Destroy(p.text.gameObject);
                popups.RemoveAt(i);
                continue;
            }
            Vector3 sp = cam.WorldToScreenPoint(p.world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out Vector2 local);
            var rt = p.text.rectTransform;
            rt.position = canvasRect.TransformPoint(local + new Vector2(0, 40 + age * 80));
            var c = p.text.color; c.a = 1f - age / 0.7f; p.text.color = c;
        }
    }

    void RefreshResults()
    {
        var s = logger.Last;
        if (nextLevelButton != null) nextLevelButton.gameObject.SetActive(spawner.level < TargetSpawner.MaxLevel);
        if (GameComplete)
        {
            if (resultsTitleText != null) resultsTitleText.text = "GAME COMPLETE - well done!";
            if (resultsBodyText != null)
                resultsBodyText.text =
                    $"You finished all {TargetSpawner.MaxLevel} levels.\n\n" +
                    $"Final score {Score}    accuracy {100f * hits / Mathf.Max(1, total):0}%    max combo {MaxCombo}\n\n" +
                    "Retry plays again from level 1.";
            return;
        }
        if (resultsTitleText != null) resultsTitleText.text = $"SCORE {Score}";
        if (resultsBodyText == null) return;
        string levelLine;
        if (levelPassed)
            levelLine = $"<color=#80ff80><b>LEVEL {spawner.level} of {TargetSpawner.MaxLevel} COMPLETE!</b></color>  Next Level is unlocked.\n\n";
        else if (spawner.level < TargetSpawner.MaxLevel)
            levelLine = $"Level {spawner.level} of {TargetSpawner.MaxLevel}: get {passAccuracy * 100f:0}% to unlock the next level (or press Next Level to skip).\n\n";
        else
            levelLine = $"Last level ({spawner.level} of {TargetSpawner.MaxLevel}): get {passAccuracy * 100f:0}% to finish the game.\n\n";
        string stats = s == null ? "" :
            $"Hits {s.hits}/{s.targets}  ({s.accuracy * 100f:0.0}%)    wrong direction {s.wrongDirection}    wrong hand {s.wrongHand}    misses {s.misses}\n" +
            $"Max combo {MaxCombo}    mean |timing error| {s.meanAbsTimingMs:0} ms (SD {s.sdTimingMs:0})    mean angle error {s.meanAngleErr:0} deg\n" +
            (s.packets > 0
                ? $"Tracking latency mean {s.meanLatencyMs:0.0} ms, p95 {s.p95LatencyMs:0.0} ms  (tracker {s.meanTrackerMs:0.0} + Unity {s.meanUnityMs:0.0})\n" +
                  $"Hand detection rate {s.detectionRate * 100f:0.0}%    tracker {s.trackerFps:0} fps    game {s.unityFps:0} fps\n" +
                  $"<b>Lighting: {s.condition} (measured)    average brightness {s.meanLuminance:0}/255</b>    input: {s.inputMode}\n\n"
                : $"Hand tracking: -  (played with the mouse)    game {s.unityFps:0} fps    input: {s.inputMode}\n\n") +
            $"<size=18>Saved to {s.folder}</size>";
        resultsBodyText.text = levelLine + stats;
    }
}
