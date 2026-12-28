#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Builds the game scene Assets/Scenes/Game.unity with every object visible in the Hierarchy:
/// Main Camera (+ AR camera background quad), Directional Light, EventSystem, GameManager
/// (all game components + audio sources), sabers and hand-skeleton lines, and a Canvas with the
/// Menu / HUD / Results panels whose Buttons call GameManager through OnClick events.
/// Also creates the Target and PopupText prefabs and the materials.
/// Menu: AR Slicer / Build Scene. After building, everything can be edited in the Inspector.
/// </summary>
[InitializeOnLoad]
public static class BuildScene
{
    const string ScenePath = "Assets/Scenes/Game.unity";
    const string PendingMarker = "Assets/Assets/Editor/BuildScene.pending";

    static Font font;

    static BuildScene()
    {
        EditorApplication.update -= AutoBuildWhenReady;
        EditorApplication.update += AutoBuildWhenReady;
        UsePlayModeStartScene();
    }

    /// <summary>
    /// Builds the scene by itself (once) as soon as the Editor is idle and NOT in Play mode, when
    /// the marker file exists or the game scene is missing.
    /// </summary>
    static double nextTry;
    static int failures;

    static bool InPlayMode => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;

    static void AutoBuildWhenReady()
    {
        // wait until Unity is fully in Edit mode (while leaving Play mode isPlaying is still true)
        if (InPlayMode || EditorApplication.isCompiling || EditorApplication.isUpdating) { nextTry = EditorApplication.timeSinceStartup + 2; return; }
        if (EditorApplication.timeSinceStartup < nextTry) return;
        bool pending = File.Exists(PendingMarker);
        bool missing = !File.Exists(ScenePath);
        if (!pending && !missing) { EditorApplication.update -= AutoBuildWhenReady; return; }
        try
        {
            Build();
            EditorApplication.update -= AutoBuildWhenReady;
            if (File.Exists(PendingMarker)) { AssetDatabase.DeleteAsset(PendingMarker); if (File.Exists(PendingMarker)) File.Delete(PendingMarker); }
            EditorUtility.DisplayDialog("AR Hand Slicer",
                "The game scene was built: Assets/Scenes/Game.unity\n\nPress Play to start the game.", "OK");
        }
        catch (Exception e)
        {
            failures++;
            Debug.LogError("[BuildScene] failed (will retry): " + e);
            nextTry = EditorApplication.timeSinceStartup + 5;
            if (failures >= 5) EditorApplication.update -= AutoBuildWhenReady;
        }
    }

    /// <summary>Pressing Play always starts the game scene, whichever scene is open.</summary>
    static void UsePlayModeStartScene()
    {
        var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        if (sceneAsset != null) EditorSceneManager.playModeStartScene = sceneAsset;
    }

    [MenuItem("AR Slicer/Build Scene")]
    public static void Build()
    {
        if (InPlayMode)
        {
            EditorUtility.DisplayDialog("AR Hand Slicer", "Stop Play mode first (press the Play button again), then run AR Slicer > Build Scene.", "OK");
            return;
        }
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        EnsureFolder("Assets", "Scenes");
        EnsureFolder("Assets", "Prefabs");
        EnsureFolder("Assets", "Materials");

        // ---------------- materials
        var cubeRed = LitMaterial("Assets/Materials/CubeRed.mat", SwipeTracker.HandColor(HandSide.Left));
        var cubeBlue = LitMaterial("Assets/Materials/CubeBlue.mat", SwipeTracker.HandColor(HandSide.Right));
        var markerMat = SpriteMaterial("Assets/Materials/Marker.mat", Color.white);
        var saberRed = SpriteMaterial("Assets/Materials/SaberRed.mat", Color.Lerp(SwipeTracker.HandColor(HandSide.Left), Color.white, 0.4f));
        var saberBlue = SpriteMaterial("Assets/Materials/SaberBlue.mat", Color.Lerp(SwipeTracker.HandColor(HandSide.Right), Color.white, 0.4f));
        var trailMat = SpriteMaterial("Assets/Materials/Trail.mat", Color.white);
        var boneMat = SpriteMaterial("Assets/Materials/HandBones.mat", Color.white);
        var bgMat = SpriteMaterial("Assets/Materials/CameraBackground.mat", new Color(0.7f, 0.7f, 0.7f));

        // ---------------- prefabs
        var targetPrefab = MakeTargetPrefab(markerMat);
        var popupPrefab = MakePopupPrefab();

        // ---------------- scene
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        camGo.AddComponent<AudioListener>();
        camGo.transform.SetPositionAndRotation(new Vector3(0, 0, -SwipeTracker.CursorDepth), Quaternion.identity);
        cam.fieldOfView = 60f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 200f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.03f, 0.04f, 0.1f);

        var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bgQuad.name = "AR Camera Background";
        UnityEngine.Object.DestroyImmediate(bgQuad.GetComponent<Collider>());
        bgQuad.transform.SetParent(camGo.transform, false);
        bgQuad.transform.localPosition = new Vector3(0, 0, 60);
        bgQuad.GetComponent<Renderer>().sharedMaterial = bgMat;
        bgQuad.SetActive(false);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(35, -25, 0);
        light.intensity = 1.2f;

        // game manager with all game components
        var gmGo = new GameObject("GameManager");
        var gm = gmGo.AddComponent<GameManager>();   // RequireComponent adds the other systems
        var conductor = gmGo.GetComponent<BeatConductor>();
        conductor.musicSource = NewAudio(gmGo.transform, "Music");
        conductor.sfxSource = NewAudio(gmGo.transform, "SFX");
        var spawner = gmGo.GetComponent<TargetSpawner>();
        spawner.targetPrefab = targetPrefab;
        spawner.leftHandMaterial = cubeRed;
        spawner.rightHandMaterial = cubeBlue;
        spawner.level = 1;
        gmGo.GetComponent<ARBackground>().backgroundQuad = bgQuad.GetComponent<Renderer>();

        // sabers + hand skeletons
        var hands = new GameObject("Hands");
        var swipes = gmGo.GetComponent<SwipeTracker>();
        swipes.leftSaber = MakeSaber(hands.transform, "Left Saber (red)", saberRed, trailMat, SwipeTracker.HandColor(HandSide.Left));
        swipes.rightSaber = MakeSaber(hands.transform, "Right Saber (blue)", saberBlue, trailMat, SwipeTracker.HandColor(HandSide.Right));
        swipes.leftBones = MakeBones(hands.transform, "Left Hand Skeleton", boneMat);
        swipes.rightBones = MakeBones(hands.transform, "Right Hand Skeleton", boneMat);
        swipes.useFilter = true;

        // event system (new Input System module when available)
        var es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        var moduleType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (moduleType != null) es.AddComponent(moduleType); else es.AddComponent<StandaloneInputModule>();

        // ---------------- UI (rounded sprites, dark theme, red/blue accents, layout groups)
        rounded = MakeRoundedSprite();
        gradient = MakeGradientSprite();

        var canvasGo = new GameObject("Canvas", typeof(RectTransform));
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        var flash = Stretch(new GameObject("Hit Flash", typeof(RectTransform)), canvasGo.transform).AddComponent<Image>();
        flash.color = new Color(1, 1, 1, 0); flash.raycastTarget = false; flash.enabled = false;
        gm.flashImage = flash;
        gm.selectedButtonColor = Accent;
        gm.normalButtonColor = ButtonColor;

        // ===== Menu panel: darkened gradient background + centred card
        var menu = Panel(canvasGo.transform, "MenuPanel", new Color(0, 0, 0, 0));
        gm.menuPanel = menu;
        Backdrop(menu.transform);
        var card = Card(menu.transform, "Menu Card", new Vector2(1240, 1010));
        var col = Column(card.transform, 14, new RectOffset(60, 60, 34, 34));
        Fixed(TitleText(col, "Title", $"<color={Hex(RedAccent)}>AR HAND</color> <color={Hex(BlueAccent)}>SLICER</color>", 92), 110);
        Fixed(Plain(col, "Subtitle", "Slice the cubes on the beat with your hands", 26, SubtleText), 34);
        var pill = Pill(col, "Camera Status Pill", 52);
        gm.cameraStatusText = Plain(pill, "Camera Status", "Camera status", 24, Color.white);
        StretchRect(gm.cameraStatusText.rectTransform, 16);
        gm.menuInfoText = Plain(col, "Info", "How to play", 26, TextColor);
        Fixed(gm.menuInfoText, 150);

        Fixed(Section(col, "Level Header", "LEVEL"), 34);
        var levelRow = Row(col, "Level Row", 18, 80);
        gm.levelButtons = new Button[TargetSpawner.MaxLevel];
        for (int i = 0; i < TargetSpawner.MaxLevel; i++)
        {
            var (b, _) = MakeButton(levelRow, $"Level {i + 1} Button", $"Level {i + 1}", ButtonColor, 32);
            UnityEventTools.AddIntPersistentListener(b.onClick, gm.SetLevel, i + 1);
            gm.levelButtons[i] = b;
        }

        Fixed(Section(col, "Options Header", "OPTIONS"), 34);
        var grid = Grid(col, "Options Grid", new Vector2(356, 66), new Vector2(18, 14), 3, 146);
        Text lbl;
        Button btn;
        (btn, lbl) = MakeButton(grid, "Players Button", "Players: 1", ButtonColor, 26);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.TogglePlayers); gm.playersButtonLabel = lbl;
        (btn, lbl) = MakeButton(grid, "Input Button", "Input: Hand", ButtonColor, 26);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleMouse); gm.inputButtonLabel = lbl;
        (btn, lbl) = MakeButton(grid, "Strict Hands Button", "Strict hands: ON", ButtonColor, 26);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleStrictHands); gm.strictHandsButton = btn; gm.strictHandsButtonLabel = lbl;
        (btn, lbl) = MakeButton(grid, "Camera Picture Button", "Camera picture: ON", ButtonColor, 26);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleCameraPicture); gm.cameraPictureButtonLabel = lbl;
        (btn, lbl) = MakeButton(grid, "Skeleton Button", "Hand skeleton: ON", ButtonColor, 26);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleSkeleton); gm.skeletonButtonLabel = lbl;

        var actions = Row(col, "Action Row", 24, 104);
        var (quit, _) = MakeButton(actions, "Quit Button", "QUIT", QuitColor, 30);
        Preferred(quit.gameObject, 220);
        UnityEventTools.AddPersistentListener(quit.onClick, gm.QuitGame);
        var (start, _) = MakeButton(actions, "Start Button", "START", StartColor, 50);
        Preferred(start.gameObject, 520);
        UnityEventTools.AddPersistentListener(start.onClick, gm.StartGame);
        actions.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;
        actions.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleCenter;

        // ===== HUD panel
        var hud = Panel(canvasGo.transform, "HUDPanel", new Color(0, 0, 0, 0));
        gm.hudPanel = hud;
        var scoreBox = Box(hud.transform, "Score Box", new Vector2(0, 1), new Vector2(28, -24), new Vector2(380, 170));
        var scoreCol = Column(scoreBox.transform, 0, new RectOffset(26, 26, 14, 14));
        Fixed(Plain(scoreCol, "Score Caption", "SCORE", 22, SubtleText, TextAnchor.MiddleLeft), 28);
        gm.scoreText = Fixed(TitleText(scoreCol, "Score", "0", 60, TextAnchor.MiddleLeft), 70);
        gm.accuracyText = Fixed(Plain(scoreCol, "Accuracy", "", 24, TextColor, TextAnchor.MiddleLeft), 32);

        gm.comboText = TitleText(hud.transform, "Combo", "", 54);
        Place(gm.comboText.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -36), new Vector2(900, 80));
        gm.comboText.color = new Color(1f, 0.85f, 0.35f);

        var levelBox = Box(hud.transform, "Level Badge", new Vector2(1, 1), new Vector2(-28, -24), new Vector2(560, 130));
        var levelCol = Column(levelBox.transform, 2, new RectOffset(24, 24, 14, 14));
        gm.levelText = Fixed(Plain(levelCol, "Level", "Level 1 of 4", 28, Color.white, TextAnchor.MiddleRight), 40);
        gm.levelText.fontStyle = FontStyle.Bold;
        gm.statusText = Fixed(Plain(levelCol, "Status", "", 20, SubtleText, TextAnchor.UpperRight), 56);

        gm.centerText = TitleText(hud.transform, "Center Message", "GET READY", 96);
        Place(gm.centerText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(1400, 140));

        var toolbar = Box(hud.transform, "Toolbar", new Vector2(1, 0), new Vector2(-28, 28), new Vector2(720, 90));
        var tools = Row(toolbar.transform, "Toolbar Row", 14, 0);
        Stretch(tools.gameObject, toolbar.transform);
        var tl = tools.GetComponent<HorizontalLayoutGroup>(); tl.padding = new RectOffset(14, 14, 14, 14);
        (btn, lbl) = MakeButton(tools, "Camera Picture Button", "Camera: ON", ButtonColor, 24);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleCameraPicture); gm.hudCameraPictureLabel = lbl;
        (btn, lbl) = MakeButton(tools, "Skeleton Button", "Skeleton: ON", ButtonColor, 24);
        UnityEventTools.AddPersistentListener(btn.onClick, gm.ToggleSkeleton); gm.hudSkeletonLabel = lbl;
        var (stop, _) = MakeButton(tools, "Stop Button", "STOP", QuitColor, 26);
        UnityEventTools.AddPersistentListener(stop.onClick, gm.ShowMenu);
        gm.popupPrefab = popupPrefab;

        // ===== Results panel
        var results = Panel(canvasGo.transform, "ResultsPanel", new Color(0, 0, 0, 0));
        gm.resultsPanel = results;
        Backdrop(results.transform);
        var rcard = Card(results.transform, "Results Card", new Vector2(1500, 860));
        var rcol = Column(rcard.transform, 18, new RectOffset(60, 60, 40, 40));
        Fixed(Plain(rcol, "Results Caption", "RESULTS", 28, SubtleText), 36);
        gm.resultsTitleText = Fixed(TitleText(rcol, "Results Title", "SCORE 0", 84), 110);
        gm.resultsTitleText.color = new Color(1f, 0.85f, 0.35f);
        gm.resultsBodyText = Plain(rcol, "Results Body", "", 26, TextColor);
        Fixed(gm.resultsBodyText, 440);
        var rrow = Row(rcol, "Results Buttons", 24, 96);
        var (next, _) = MakeButton(rrow, "Next Level Button", "NEXT LEVEL", StartColor, 34);
        UnityEventTools.AddPersistentListener(next.onClick, gm.NextLevel);
        gm.nextLevelButton = next;
        var (retry, _) = MakeButton(rrow, "Retry Button", "RETRY", Accent, 34);
        UnityEventTools.AddPersistentListener(retry.onClick, gm.Retry);
        var (toMenu, _) = MakeButton(rrow, "Menu Button", "MENU", ButtonColor, 34);
        UnityEventTools.AddPersistentListener(toMenu.onClick, gm.ShowMenu);

        hud.SetActive(false);
        results.SetActive(false);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        UsePlayModeStartScene();
        Debug.Log("[BuildScene] done: " + ScenePath + " saved and set as the build scene.");
    }

    // ------------------------------------------------------------------ helpers
    static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
    }

    static Material SaveMaterial(string path, Material m)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) { existing.shader = m.shader; existing.CopyPropertiesFromMaterial(m); EditorUtility.SetDirty(existing); return existing; }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material LitMaterial(string path, Color c)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var m = new Material(shader) { color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        // soft glow so the cubes stand out on the webcam picture
        if (m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * 0.55f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.75f);
        return SaveMaterial(path, m);
    }

    static Material SpriteMaterial(string path, Color c)
    {
        var m = new Material(Shader.Find("Sprites/Default")) { color = c };
        return SaveMaterial(path, m);
    }

    static Target MakeTargetPrefab(Material markerMat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "Target";
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        var t = go.AddComponent<Target>();
        var marker = new GameObject("Marker");
        marker.transform.SetParent(go.transform, false);
        marker.transform.localPosition = new Vector3(0, 0, -0.51f);
        t.marker = marker.AddComponent<MeshFilter>();
        marker.AddComponent<MeshRenderer>().sharedMaterial = markerMat;
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, "Assets/Prefabs/Target.prefab");
        UnityEngine.Object.DestroyImmediate(go);
        return prefab.GetComponent<Target>();
    }

    static Text MakePopupPrefab()
    {
        var go = new GameObject("PopupText", typeof(RectTransform));
        var t = go.AddComponent<Text>();
        t.font = font; t.fontSize = 34; t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter; t.raycastTarget = false; t.text = "+100";
        go.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.6f);
        ((RectTransform)go.transform).sizeDelta = new Vector2(300, 50);
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, "Assets/Prefabs/PopupText.prefab");
        UnityEngine.Object.DestroyImmediate(go);
        return prefab.GetComponent<Text>();
    }

    static AudioSource NewAudio(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var a = go.AddComponent<AudioSource>();
        a.playOnAwake = false;
        return a;
    }

    static GameObject MakeSaber(Transform parent, string name, Material mat, Material trailMat, Color c)
    {
        var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        s.name = name;
        UnityEngine.Object.DestroyImmediate(s.GetComponent<Collider>());
        s.transform.SetParent(parent, false);
        s.transform.localScale = Vector3.one * 0.35f;
        s.GetComponent<Renderer>().sharedMaterial = mat;
        var tr = s.AddComponent<TrailRenderer>();
        tr.time = 0.24f;
        tr.minVertexDistance = 0.05f;
        tr.widthCurve = AnimationCurve.Linear(0, 0.45f, 1, 0f);
        tr.sharedMaterial = trailMat;
        tr.startColor = new Color(c.r, c.g, c.b, 0.9f);
        tr.endColor = new Color(c.r, c.g, c.b, 0f);
        s.SetActive(false);
        return s;
    }

    static Transform MakeBones(Transform parent, string name, Material mat)
    {
        int[] lengths = { 5, 5, 4, 4, 5, 4 };   // same chains as SwipeTracker
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        for (int k = 0; k < lengths.Length; k++)
        {
            var go = new GameObject("Bone " + k);
            go.transform.SetParent(root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mat;
            lr.positionCount = lengths[k];
            lr.widthMultiplier = 0.06f;
            lr.startColor = lr.endColor = new Color(1f, 1f, 1f, 0.5f);
            lr.useWorldSpace = true;
            lr.enabled = false;
        }
        return root;
    }

    // ------------------------------------------------------------------ theme
    static readonly Color ButtonColor = new Color(0.16f, 0.19f, 0.27f);
    static readonly Color Accent = new Color(0.16f, 0.47f, 0.95f);
    static readonly Color StartColor = new Color(0.13f, 0.66f, 0.42f);
    static readonly Color QuitColor = new Color(0.62f, 0.17f, 0.24f);
    static readonly Color CardColor = new Color(0.06f, 0.08f, 0.14f, 0.88f);
    static readonly Color BoxColor = new Color(0.05f, 0.07f, 0.12f, 0.72f);
    static readonly Color TextColor = new Color(0.9f, 0.93f, 1f);
    static readonly Color SubtleText = new Color(0.6f, 0.67f, 0.8f);
    static Color RedAccent => SwipeTracker.HandColor(HandSide.Left);
    static Color BlueAccent => SwipeTracker.HandColor(HandSide.Right);
    static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

    static Sprite rounded, gradient;

    /// <summary>White rounded rectangle, 9-sliced, saved as Assets/UI/Rounded.png.</summary>
    static Sprite MakeRoundedSprite()
    {
        const int size = 64, r = 20;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, r, size - r), cy = Mathf.Clamp(y + 0.5f, r, size - r);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                tex.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(r - d + 0.5f)));
            }
        return SaveSprite(tex, "Assets/UI/Rounded.png", new Vector4(r + 2, r + 2, r + 2, r + 2));
    }

    /// <summary>Vertical gradient (transparent top -> dark bottom) used behind the menus.</summary>
    static Sprite MakeGradientSprite()
    {
        var tex = new Texture2D(4, 256, TextureFormat.RGBA32, false);
        for (int y = 0; y < 256; y++)
        {
            float t = y / 255f;
            var c = Color.Lerp(new Color(0.01f, 0.02f, 0.06f, 0.92f), new Color(0.03f, 0.06f, 0.16f, 0.55f), t);
            for (int x = 0; x < 4; x++) tex.SetPixel(x, y, c);
        }
        return SaveSprite(tex, "Assets/UI/Gradient.png", Vector4.zero);
    }

    static Sprite SaveSprite(Texture2D tex, string path, Vector4 border)
    {
        EnsureFolder("Assets", "UI");
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Sprite;
        imp.spriteImportMode = SpriteImportMode.Single;
        imp.alphaIsTransparency = true;
        imp.mipmapEnabled = false;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.filterMode = FilterMode.Bilinear;
        imp.spriteBorder = border;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    // ------------------------------------------------------------------ UI helpers
    static GameObject Stretch(GameObject go, Transform parent)
    {
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return go;
    }

    static void StretchRect(RectTransform rt, float pad)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(pad, 0); rt.offsetMax = new Vector2(-pad, 0);
    }

    static void Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
    }

    static GameObject Panel(Transform parent, string name, Color bg)
    {
        var go = Stretch(new GameObject(name, typeof(RectTransform)), parent);
        var img = go.AddComponent<Image>();
        img.color = bg;
        img.raycastTarget = bg.a > 0;
        return go;
    }

    /// <summary>Full-screen dark gradient: the webcam picture stays visible through it.</summary>
    static void Backdrop(Transform parent)
    {
        var img = Stretch(new GameObject("Backdrop", typeof(RectTransform)), parent).AddComponent<Image>();
        img.sprite = gradient; img.color = Color.white; img.raycastTarget = true;
    }

    static Image RoundedImage(GameObject go, Color c)
    {
        var img = go.AddComponent<Image>();
        img.sprite = rounded; img.type = Image.Type.Sliced; img.color = c;
        return img;
    }

    /// <summary>Centred rounded card with a thin outline.</summary>
    static GameObject Card(Transform parent, string name, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, size);
        RoundedImage(go, CardColor);
        var o = go.AddComponent<Outline>(); o.effectColor = new Color(0.3f, 0.45f, 0.9f, 0.35f); o.effectDistance = new Vector2(2, -2);
        return go;
    }

    /// <summary>Small rounded box pinned to a screen corner.</summary>
    static GameObject Box(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, anchor, pos, size);
        RoundedImage(go, BoxColor).raycastTarget = false;
        return go;
    }

    static Transform Pill(Transform parent, string name, float height)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RoundedImage(go, new Color(1, 1, 1, 0.07f)).raycastTarget = false;
        go.AddComponent<LayoutElement>().preferredHeight = height;
        return go.transform;
    }

    static Transform Column(Transform parent, float spacing, RectOffset padding)
    {
        var go = Stretch(new GameObject("Layout", typeof(RectTransform)), parent);
        var v = go.AddComponent<VerticalLayoutGroup>();
        v.spacing = spacing; v.padding = padding;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        return go.transform;
    }

    static Transform Row(Transform parent, string name, float spacing, float height)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = spacing;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = true;
        if (height > 0) go.AddComponent<LayoutElement>().preferredHeight = height;
        return go.transform;
    }

    static Transform Grid(Transform parent, string name, Vector2 cell, Vector2 spacing, int columns, float height)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<GridLayoutGroup>();
        g.cellSize = cell; g.spacing = spacing;
        g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = columns;
        g.childAlignment = TextAnchor.MiddleCenter;
        go.AddComponent<LayoutElement>().preferredHeight = height;
        return go.transform;
    }

    static T Fixed<T>(T c, float height) where T : Component
    {
        var le = c.GetComponent<LayoutElement>(); if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height; le.minHeight = height;
        return c;
    }

    static void Preferred(GameObject go, float width)
    {
        var le = go.GetComponent<LayoutElement>(); if (le == null) le = go.AddComponent<LayoutElement>();
        le.preferredWidth = width;
    }

    static Text NewText(Transform parent, string name, string text, int size, FontStyle style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = font; t.fontSize = size; t.fontStyle = style; t.text = text;
        t.color = TextColor; t.supportRichText = true; t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
        t.alignment = TextAnchor.MiddleCenter;
        return t;
    }

    static Text Plain(Transform parent, string name, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter)
    {
        var t = NewText(parent, name, text, size, FontStyle.Normal);
        t.color = color; t.alignment = align; t.lineSpacing = 1.1f;
        return t;
    }

    /// <summary>Big bold text with a drop shadow.</summary>
    static Text TitleText(Transform parent, string name, string text, int size, TextAnchor align = TextAnchor.MiddleCenter)
    {
        var t = NewText(parent, name, text, size, FontStyle.Bold);
        t.color = Color.white; t.alignment = align;
        var sh = t.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0, 0, 0, 0.6f); sh.effectDistance = new Vector2(3, -4);
        return t;
    }

    /// <summary>Small caps section header with letter-spacing look.</summary>
    static Text Section(Transform parent, string name, string text)
    {
        var t = NewText(parent, name, text, 24, FontStyle.Bold);
        t.color = SubtleText;
        return t;
    }

    /// <summary>Rounded button: colour tint for hover / pressed / selected / disabled.</summary>
    static (Button, Text) MakeButton(Transform parent, string name, string label, Color color, int fontSize = 30)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = RoundedImage(go, color);
        var b = go.AddComponent<Button>();
        b.targetGraphic = img;
        var cb = ColorBlock.defaultColorBlock;
        cb.normalColor = new Color(0.88f, 0.88f, 0.88f, 1f);
        cb.highlightedColor = Color.white;
        cb.pressedColor = new Color(0.65f, 0.65f, 0.65f, 1f);
        cb.selectedColor = new Color(0.95f, 0.95f, 0.95f, 1f);
        cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.45f);
        cb.colorMultiplier = 1.25f;
        cb.fadeDuration = 0.08f;
        b.colors = cb;
        var sh = go.AddComponent<Shadow>(); sh.effectColor = new Color(0, 0, 0, 0.45f); sh.effectDistance = new Vector2(0, -4);
        var t = NewText(go.transform, "Label", label, fontSize, FontStyle.Bold);
        t.color = Color.white;
        var trt = t.rectTransform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
        return (b, t);
    }
}
#endif
