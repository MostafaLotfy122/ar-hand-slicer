# AR Hand Slicer: Study Guide

Project folder: `D:\term 9\multimedia and vr\final\multimedia`
(All paths below start from this folder.)

---

## A. Study order (read in this order)

| # | File | Why first |
|---|------|-----------|
| 1 | `README.md` | The big picture: what the game is, how to run it. |
| 2 | `HandTracker\hand_tracker.py` | Where the hand comes from (camera + MediaPipe). |
| 3 | `Assets\Assets\Scripts\HandTrackingReceiver.cs` | How Unity receives the hand. |
| 4 | `Assets\Assets\Scripts\OneEuroFilter.cs` | Short; removes finger shaking. |
| 5 | `Assets\Assets\Scripts\SwipeTracker.cs` | Finger point 8 becomes the saber. |
| 6 | `Assets\Assets\Scripts\BeatConductor.cs` | The music clock. |
| 7 | `Assets\Assets\Scripts\Target.cs` | One cube: data + how it moves. |
| 8 | `Assets\Assets\Scripts\TargetSpawner.cs` | Spawns cubes, judges every cut. |
| 9 | `Assets\Assets\Scripts\GameManager.cs` | Menu, levels, score, buttons. |
| 10 | `Assets\Assets\Scripts\EvaluationLogger.cs` | Saves every game for the report. |
| 11 | The small ones: `ARBackground.cs`, `SliceEffects.cs`, `ProceduralAudio.cs`, `InputCompat.cs`, `GameBootstrap.cs` | Helpers. |
| 12 | `Assets\Assets\Editor\BuildScene.cs` | Builds the scene, UI, prefabs, materials. |
| 13 | `Results\analyze_results.py` | Turns the CSV files into tables/charts. |

---

## B. Every file we made

### Python (hand tracking)

**`HandTracker\hand_tracker.py`** (Python, 273 lines)
- Purpose: opens the webcam, finds hands with MediaPipe, sends them to Unity.
- Inside:
  - `parse_args()`: settings (camera, ports 5052/5053, 2 hands, confidence 0.5).
  - `open_lock_socket()`: holds port 5054 so only ONE tracker can run.
  - `ensure_model()`: downloads `hand_landmarker.task` if missing.
  - `open_capture()`: opens the camera at 640x480.
  - `LatestFrameReader`: reads the camera on its own thread; always gives the newest frame.
  - `main()`: loop: frame → mirror → brightness → MediaPipe → JSON packet (21 points per hand, fps, `lum`, `proc_ms`) to UDP 5052, small JPEG to UDP 5053.
- Talks to: `HandTrackingReceiver.cs` (over UDP).

**`HandTracker\requirements.txt`**: list of Python packages (mediapipe, opencv-python, numpy).
**`START_TRACKER.bat`**: double-click to start the tracker. It calls `HandTracker\run_game_tracker.bat`.
**`HandTracker\run_game_tracker.bat`**: runs the tracker; restarts it if it stops; tells you if one is already running.
**`HandTracker\run_tracker.bat`**: older simple launcher (tracker only).

### Unity C# scripts: `Assets\Assets\Scripts\`
All game scripts sit on the **GameManager** object in the scene, except `Target` (on each cube).

**`HandTrackingReceiver.cs`** (149 lines)
- Purpose: receives hand points (UDP 5052) and the camera picture (UDP 5053).
- Inside: `HandPacket`, `TrackedHandData` (the data); `LandmarkLoop()`, `VideoLoop()` (background threads); `Update()` (parses JSON → `Latest`, JPEG → `VideoTexture`); `Connected`.
- Talks to: `SwipeTracker`, `ARBackground`, `EvaluationLogger`, `GameManager`.

**`OneEuroFilter.cs`** (72 lines)
- Purpose: smooths the finger (less shaking when slow, no lag when fast).
- Inside: `OneEuroFilter.Filter(x, t)`, `OneEuroFilter2D` (x and y). From the paper by Casiez et al. 2012.
- Used by: `SwipeTracker` (min cutoff 1.2 Hz, beta 3.0).

**`SwipeTracker.cs`** (304 lines)
- Purpose: turns landmark 8 (index fingertip) into the saber; draws the hand skeleton.
- Inside: `HandCursor` (one hand: position, speed, filter); `Update()` (reads the newest packet, or the mouse); `AddSample()` (filter + speed); `ImageToS()`/`SToWorld()` (camera picture → game world); `UpdateVisual()` (saber, trail, bones).
- Talks to: `HandTrackingReceiver` (input), `TargetSpawner` (gives it the saber path).

**`BeatConductor.cs`** (90 lines)
- Purpose: plays the song and gives a smooth song clock.
- Inside: `StartSong()`, `StopSong()`, `SongTime` (follows `AudioSettings.dspTime`), `BeatToTime()`; 120 BPM.
- Used by: `TargetSpawner`, `GameManager`.

**`Target.cs`** (137 lines)
- Purpose: one flying cube.
- Inside: `Note` (beat, hand, direction, lane); `CutDir` (Up/Down/Left/Right/Any); `HitResult` (Hit/WrongDirection/WrongHand/Miss); `Spawn()`; `UpdatePosition(songTime, speed)`: z = (hitTime − songTime) × speed.
- Attached to: the **Target** prefab (each cube).

**`TargetSpawner.cs`** (312 lines)
- Purpose: makes the beat map, spawns cubes, judges cuts.
- Inside: `ApplyLevelRules()` (levels 1–4); `GenerateBeatmap()`; `Update()` (spawn + move + check); `TryCut()` (the hit test); `SegmentIntersectsCircle()` (finger path through the cube?); `Resolve()` (Hit/WrongDirection/WrongHand/Miss → `TargetEvent`). Settings: `earlyWindow` 0.40 s, `lateWindow` 0.25 s, `minSwipeSpeed`, max angle 60°.
- Talks to: `SwipeTracker`, `BeatConductor`, `Target`, `GameManager`, `EvaluationLogger`.

**`GameManager.cs`** (467 lines)
- Purpose: game flow: menu → playing → results; score and combo; all button actions.
- Inside: `StartGame()`, `SetLevel()`, `EndGame()`, `NextLevel()`, `Retry()`, `ShowMenu()`, `QuitGame()`; toggles (`TogglePlayers`, `ToggleMouse`, `ToggleCameraPicture`, `ToggleSkeleton`, `ToggleStrictHands`); `HandleTarget()` (score + popups); `TakeScreenshot()` (F12); `RefreshHud()`, `RefreshMenu()`, `RefreshResults()`.
- Talks to: almost everything. The buttons in the Canvas call its methods (OnClick).

**`EvaluationLogger.cs`** (212 lines)
- Purpose: records every game to CSV for the report.
- Inside: `StartSession()`, `LogTarget()`, `LateUpdate()` (one row per packet and per frame), `EndSession()` (computes accuracy, latency mean/p95, detection rate, brightness → `SessionSummary`), `LightingLabel()` (dim < 60, normal 60–170, bright > 170).
- Writes: the files in `Results\` (see below).

**`ARBackground.cs`** (41 lines): shows the webcam picture on a big quad behind the game (the AR effect).
**`SliceEffects.cs`** (54 lines): `Slice()` breaks a cube into pieces (Rigidbody physics); `Burst()` makes sparks.
**`ProceduralAudio.cs`** (173 lines): makes the music and sounds with code (`CreateSong`, `CreateSlice`, `CreateBadCut`, `CreateMiss`). No sound files needed.
**`InputCompat.cs`** (82 lines): keyboard/mouse helper for the Input System (`KeyDown`, `DigitDown`).
**`GameBootstrap.cs`** (17 lines): checks that the game scene is set up; warns if not.

### Unity editor tool

**`Assets\Assets\Editor\BuildScene.cs`** (649 lines)
- Purpose: menu **AR Slicer > Build Scene**. Builds the whole scene from code: camera, light, sabers, skeletons, Canvas (Menu/HUD/Results + buttons wired with OnClick), prefabs, materials, UI images.
- Inside: `Build()`, `MakeTargetPrefab()`, `MakePopupPrefab()`, `MakeSaber()`, `MakeBones()`, `LitMaterial()`, `MakeRoundedSprite()`, UI helpers (`Card`, `Row`, `Grid`, `MakeButton`...), `AutoBuildWhenReady()`.

### Unity assets we made
- `Assets\Scenes\Game.unity`: THE game scene (open it and press Play).
- `Assets\Prefabs\Target.prefab`: the flying cube. `Assets\Prefabs\PopupText.prefab`: "+100 / MISS" text.
- `Assets\Materials\`: CubeRed, CubeBlue, SaberRed, SaberBlue, Trail, HandBones, Marker, CameraBackground.
- `Assets\UI\Rounded.png` (round buttons), `Assets\UI\Gradient.png` (background).

### Results (made by the game)
Folder `Results\`. One set per game: `<date>_<time>_<lighting>_<input>`.
- `targets_*.csv`: one row per cube: `id, beat, scheduled_time, hand, direction, col, row, result, cut_by, timing_error_ms, swipe_speed, angle_error_deg, latency_ms`
- `packets_*.csv`: one row per tracker packet: `song_time, seq, hands, left, right, luminance, tracker_fps, tracker_ms, unity_ms, total_latency_ms`
- `frames_*.csv`: one row per frame: `song_time, dt_ms, fps`
- `summary.csv`: one row per game (accuracy, timing, latency mean/p95, detection rate, brightness, fps...).
- `Screenshots\`: F12 pictures.
- `Results\analyze_results.py` (136 lines): reads all CSVs → `report_by_condition.csv` + charts (`fig_comparison.png`...). Run it with `Results\RUN_ANALYSIS.bat`.

### Deliverables: `Deliverables\`
- `Paper.pdf` / `Paper.docx`: the IEEE report (4 pages).
- `Presentation.pptx`: 15 slides with speaker notes.
- `make_deliverables.py`: builds the paper + slides from the Results data. `make_deliverables.bat` runs it; `docx_to_pdf.ps1` makes the PDF.
- `team.json`: names, IDs, roles (fill in).
- `DEMO_SCRIPT.md`: what each of the 4 members says in the demo video.
- `hand_landmarks.png`, `unity_overview.png`: explanation pictures.
- `README.md` and `PROJECT_GUIDE.md` (main folder): how to run + map of the files.

### NOT ours (do not study / do not edit)
- `Library\`, `Temp\`, `Logs\`, `UserSettings\`: Unity's own cache. Rebuilt automatically.
- Every `*.meta` file: made automatically by Unity (IDs). Keep them.
- `HandTracker\.venv\`: installed Python packages.
- `HandTracker\hand_landmarker.task`: Google's MediaPipe model file.
- `Packages\`, `ProjectSettings\`, `Assets\Settings\`, `Assets\TutorialInfo\`, `Assets\Readme.asset`, `Assets\Scenes\SampleScene.unity`, `Assets\InputSystem_Actions.inputactions`: from the Unity template.
- `Assets\_Recovery\`: Unity crash-recovery file.

---

## C. The life of one swipe

1. Camera takes a picture: `hand_tracker.py` → `LatestFrameReader.read()`
2. Mirror + brightness + MediaPipe finds 21 points: `hand_tracker.py` → `main()`
3. Packet sent to UDP 5052 (picture to 5053): `hand_tracker.py` → `main()`
4. Unity receives and parses it: `HandTrackingReceiver.LandmarkLoop()` + `Update()`
5. Point 8 → game position, smoothed: `SwipeTracker.Update()` → `AddSample()` → `OneEuroFilter2D.Filter()`
6. Cubes move with the song clock: `BeatConductor.SongTime` → `Target.UpdatePosition()`
7. Path from old to new finger position tested against each cube: `TargetSpawner.TryCut()` → `SegmentIntersectsCircle()`
8. Checks: on time (−0.40 s / +0.25 s), fast enough, direction within 60°, right hand (2P): `TargetSpawner.TryCut()`
9. Result: `TargetSpawner.Resolve()` → Hit / WrongDirection / WrongHand / Miss
10. Score, combo, popup, pieces: `GameManager.HandleTarget()` + `SliceEffects.Slice()`
11. Saved for the report: `EvaluationLogger.LogTarget()`; at the end `EndSession()` writes the CSVs.

---

## D. Likely exam questions

1. **Why Python and Unity, not only Unity?** MediaPipe runs best in Python. The two talk over UDP on the same laptop. See `hand_tracker.py` → `main()` and `HandTrackingReceiver.cs`.
2. **What does MediaPipe give you?** 21 points per hand plus left/right and a confidence score. We use point 8 (index fingertip) as the saber: `SwipeTracker.Update()`.
3. **Why the One Euro filter?** The fingertip shakes. The filter smooths slow moves and follows fast moves without lag: `OneEuroFilter.cs`, used in `SwipeTracker.AddSample()`.
4. **How do you know a cut is a hit?** Path through the cube + on time + fast enough + right direction (+ right hand in 2P): `TargetSpawner.TryCut()`.
5. **The camera is slow (about 20 fps). How do you not miss cubes?** We test the whole line between two finger positions, not one point: `TargetSpawner.SegmentIntersectsCircle()`.
6. **How do cubes stay on the beat?** Position is computed from the song time each frame: z = (hitTime − songTime) × speed. `Target.UpdatePosition()`; clock in `BeatConductor.cs`.
7. **How do you measure latency?** Tracker time (`proc_ms`, Python clock) + Unity time (receive → use, Unity clock). No clock sync needed: `EvaluationLogger.LateUpdate()`. Mean about 61 ms.
8. **How is lighting measured?** Mean brightness of each camera frame (`lum`); dim < 60, normal 60–170, bright > 170: `EvaluationLogger.LightingLabel()`.
9. **Where is the AR?** The live webcam picture is shown behind the 3D cubes (video see-through): `ARBackground.cs`.
10. **Is the game made in Unity or only code?** It is a Unity scene (`Assets\Scenes\Game.unity`) with objects, prefabs, materials and buttons wired with OnClick. `BuildScene.cs` can rebuild it.
