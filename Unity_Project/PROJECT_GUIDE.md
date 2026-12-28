# AR Hand Slicer – project guide (what is where)

Project folder: `D:\term 9\multimedia and vr\final\multimedia`

## 1. Top-level folders

| Item | What it is | Do you touch it? |
|---|---|---|
| `Assets\` | Everything of the game: scripts, scene, prefabs, materials, UI images | **Yes**, this is the project |
| `HandTracker\` | Python hand tracker (webcam + MediaPipe) | Only to start it |
| `Results\` | Saved results of every game + analysis script | Read the results |
| `START_TRACKER.bat` | Double-click: turns on the camera / hand tracking | Yes |
| `README.md` | Project explanation for the TA | Read |
| `PROJECT_GUIDE.md` | This file | Read |
| `Packages\`, `ProjectSettings\` | Unity project settings | Unity makes this, ignore (but keep and submit) |
| `Library\`, `Temp\`, `Logs\`, `UserSettings\` | Unity cache | Unity makes this, ignore (do not submit) |

## 2. All code files

### Unity game (C#) – `Assets\Assets\Scripts\` (all attached to the **GameManager** object in `Game.unity`)

| File | Lines | What it does |
|---|---|---|
| `GameManager.cs` | ~440 | The "boss": menu → game → results, all button functions (`StartGame`, `SetLevel`, `TogglePlayers`, `ToggleMouse`, `ToggleStrictHands`, `ToggleCameraPicture`, `ToggleSkeleton`, `NextLevel`, `Retry`, `ShowMenu`, `QuitGame`), score/combo, keyboard shortcuts, writes the texts on screen |
| `TargetSpawner.cs` | ~310 | Creates the cubes from the beat map, the rules of the 4 levels, decides hit / miss / wrong direction / wrong hand |
| `Target.cs` | ~140 | One cube (the `Target` prefab): moves to the player, arrow marker |
| `SwipeTracker.cs` | ~300 | Turns the index fingertip (or mouse) into the sabers, smooths it, measures swipe speed/direction, draws the hand skeleton |
| `HandTrackingReceiver.cs` | ~180 | Receives hand points (UDP 5052) and camera picture (UDP 5053) from Python |
| `OneEuroFilter.cs` | ~70 | The smoothing filter for the hand (no shaking) |
| `BeatConductor.cs` | ~90 | Music and song time/beats (uses the `Music` and `SFX` objects) |
| `ProceduralAudio.cs` | ~170 | Creates the music and sounds with code (no audio files needed) |
| `SliceEffects.cs` | ~55 | Pieces/particles when a cube is cut |
| `ARBackground.cs` | ~40 | Shows the webcam picture on the `AR Camera Background` quad (child of Main Camera) |
| `EvaluationLogger.cs` | ~215 | Saves results to `Results\`, sets the lighting name dim/normal/bright automatically |
| `InputCompat.cs` | ~80 | Keyboard/mouse reading with the new Input System |
| `GameBootstrap.cs` | ~20 | Only prints a warning if the wrong scene is opened |

### Unity editor tool – `Assets\Assets\Editor\BuildScene.cs` (~650 lines)
Adds the menu **AR Slicer → Build Scene**. It creates `Game.unity`, the Canvas with all buttons and their OnClick, the prefabs, materials and UI images. Not part of the running game.

### Python
| File | Lines | What it does |
|---|---|---|
| `HandTracker\hand_tracker.py` | ~230 | Opens the webcam, finds hands with MediaPipe (21 points per hand), measures brightness, sends data + picture to Unity; only one copy can run |
| `Results\analyze_results.py` | ~135 | Comparison table and charts for the report |

### Launchers (.bat)
| File | What it does |
|---|---|
| `START_TRACKER.bat` | Starts `HandTracker\run_game_tracker.bat` |
| `HandTracker\run_game_tracker.bat` | Runs the tracker with camera 0, swapped hands, restarts it by itself if it stops |
| `Results\RUN_ANALYSIS.bat` | Runs `analyze_results.py` |
| `HandTracker\run_tracker.bat` / `.sh` | Old first-time install scripts (not needed now) |

Other files in `HandTracker\`: `hand_landmarker.task` = MediaPipe AI model, `.venv\` = Python with packages (don't touch), `requirements.txt` = package list.

## 3. Unity assets (not code)

| Asset | What it is |
|---|---|
| `Assets\Scenes\Game.unity` | **The game scene** – open this one |
| Hierarchy | Main Camera (+ AR Camera Background), Directional Light, GameManager (+ Music, SFX), Hands (Left/Right Saber, Left/Right Hand Skeleton), EventSystem, Canvas (MenuPanel, HUDPanel, ResultsPanel) |
| `Assets\Prefabs\Target.prefab` | The cube |
| `Assets\Prefabs\PopupText.prefab` | The "+100 / MISS" text |
| `Assets\Materials\` | CubeRed, CubeBlue (cubes, glowing), SaberRed, SaberBlue, Trail, HandBones, Marker (arrow), CameraBackground |
| `Assets\UI\Rounded.png`, `Gradient.png` | Rounded button/card image and the dark menu background |
| `Assets\Settings\`, `TutorialInfo\`, `Readme.asset`, `InputSystem_Actions` | Came with the Unity URP template |
| `Assets\_Recovery\` | Made by Unity after a crash, not needed |

## 4. "Where do I change X?"

| I want to change… | Where |
|---|---|
| Level difficulty (hit size, time window, swipe speed) | `TargetSpawner.cs` → `ApplyLevelRules()` (one line per level) |
| Which cubes come in each level | `TargetSpawner.cs` → `GenerateBeatmap()` |
| Level text in the menu | `TargetSpawner.cs` → `LevelDescription()` |
| Number of levels | `TargetSpawner.cs` → `MaxLevel` (+ rules above), then AR Slicer → Build Scene |
| Cube speed / size | GameManager object → TargetSpawner → `travelTime`, `targetSpeed`, `targetSize` (Inspector) |
| Hit window (early/late) | TargetSpawner → `earlyWindow`, `lateWindow`, `hitRadiusScale` (Inspector) |
| Accuracy needed for next level | GameManager → `passAccuracy` (Inspector, 0.7 = 70%) |
| Score rules (+100, combo x2..x4) | `GameManager.cs` → `HandleTarget()` and `Multiplier` |
| Cube colours | `Assets\Materials\CubeRed` / `CubeBlue` (Inspector), saber colours `SwipeTracker.HandColor()` |
| Button text / position / colour | Canvas → MenuPanel / HUDPanel / ResultsPanel in the Hierarchy (Inspector). Note: AR Slicer → Build Scene rebuilds them from `BuildScene.cs` |
| Selected-level button colour | GameManager → `selectedButtonColor`, `normalButtonColor` |
| Music speed (BPM) / own music | GameManager → BeatConductor → `proceduralBpm`, or `customClip` + `customBpm` |
| Hand smoothing | GameManager → SwipeTracker → `minCutoff`, `beta` |
| UDP ports | GameManager → HandTrackingReceiver → `landmarkPort` 5052, `videoPort` 5053 (and the same in `hand_tracker.py` options; 5054 is the tracker's one-copy lock) |
| dim / normal / bright limits | `EvaluationLogger.cs` → `DimBelow` = 60, `BrightAbove` = 170 |
| Camera index | `HandTracker\run_game_tracker.bat` → `--camera 0` |

## 5. Results

Every finished game writes to `Results\`:
- `targets_<date>_<lighting>_<input>.csv` – one row per cube: result (Hit/Miss/WrongDirection/WrongHand), timing error, swipe speed, angle error, latency
- `packets_….csv` – one row per tracking packet: hands seen, camera brightness, latency
- `frames_….csv` – game frame times (fps)
- `summary.csv` – one row per game: lighting, input, level, hits, accuracy, timing, latency (mean/p95), hand detection rate, brightness, fps
- `RUN_ANALYSIS.bat` → `report_by_condition.csv` + `fig_comparison.png` (accuracy, detection rate, latency per lighting) + more charts
