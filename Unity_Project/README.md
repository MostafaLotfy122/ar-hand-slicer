# AR Hand Slicer: camera-based rhythm game with hand tracking (Project 04)

Slice flying cubes on the beat with your index fingers, tracked live from a normal webcam.
Red cubes are for the left hand, blue for the right; the white arrow gives the cut direction
(a square means any direction). The camera image is shown behind the targets, so the
cubes appear in your real room (video see-through AR).

## 1. Architecture

```
 Webcam ─► hand_tracker.py (Python, MediaPipe Hand Landmarker, 21 landmarks/hand)
               │  UDP :5052  JSON landmarks + capture timestamp + luminance + capture→send time
               │  UDP :5053  JPEG of the mirrored frame (AR background)
               ▼
 Unity (C#) ── HandTrackingReceiver   background UDP threads, JSON parse, JPEG → Texture2D
           ├─ SwipeTracker            fingertip → screen space, One Euro filter, swept segment, velocity
           ├─ BeatConductor           DSP-locked song clock (AudioSettings.dspTime)
           ├─ ProceduralAudio         synthesised music track at a known BPM + sound effects
           ├─ TargetSpawner / Target  seeded beatmap, beat-synchronous flight, hit testing
           ├─ SliceEffects            cube splits along the swipe, shards
           ├─ ARBackground            camera frame on a far quad
           ├─ EvaluationLogger        CSV logs for accuracy, latency and lighting robustness
           └─ GameManager             game flow, scoring, HUD, keyboard controls
```

Why a Python tracker: MediaPipe runs best natively in Python, and the brief allows external
services as long as the application runs in Unity. All game logic (filtering, swipe detection,
spawning, hit testing, feedback, evaluation) is our own C# code.

### Key algorithms (explain these in the report and the live discussion)

* **Coordinate mapping.** Landmark (x, y) in the mirrored image → viewport (x, 1−y) → screen
  space S = (x·aspect, y), where 1 unit = screen height, so distances are isotropic.
* **One Euro filter** (Casiez et al., 2012) on the fingertip: low cutoff when slow (kills jitter),
  cutoff rises with speed (kills lag). Parameters `minCutoff = 1.2 Hz`, `beta = 3`. The filter is always on.
* **Swipe detection.** Velocity = displacement over the last ≥ 80 ms of samples. A cut needs
  speed ≥ 0.8 screen-heights/s on levels 3–4 (0.45 on level 1, 0.6 on level 2; the timing window is also longer there). Direction is correct if the angle between velocity and the arrow is ≤ 60°.
* **Hit testing with swept segments.** The tracker runs at ~15–20 fps, so a fast swipe jumps several
  centimetres between samples. Instead of testing the fingertip point, we test the segment
  (previous sample → current sample) against the target's circle projected to the screen
  (radius ∝ 1/depth, ×1.25 forgiveness). This removes "tunnelling" through targets.
* **Beat synchronisation.** Each target's depth is `z = (hitTime − songTime) · speed`, so it reaches
  the saber plane exactly on its beat at any frame rate. `songTime` follows the audio DSP clock
  (snap if drift > 50 ms, otherwise smooth correction).
* **Judgement.** Within the window [−400 ms, +250 ms] around the beat: Hit / WrongDirection /
  WrongHand; after it: Miss. Score = (100 + timing bonus up to 15) × combo multiplier (1–4).
* **Latency measurement without clock sync.** The tracker measures capture → send on its clock;
  Unity measures receive → use on its clock. Total = sum of the two (UDP on localhost ≈ 0).

## 2. Requirements

* Unity **6.3 LTS (6000.3.31f1)**, Universal Render Pipeline, Input System package (tested version).
* Python **3.10 or newer** (64-bit) with `mediapipe`, `opencv-python`, `numpy` (see `HandTracker/requirements.txt`).
* A webcam. Tested tracker version: mediapipe 1.4.0 (Tasks API, Hand Landmarker float16 model).

## 3. Setup

1. **Unity project.** Open this folder (`multimedia`) in Unity Hub (Unity 6.3, URP). The game is a
   normal Unity scene: **`Assets/Scenes/Game.unity`** (the only scene in Build Settings).
2. **Hand tracker.** Windows: double-click **`START_TRACKER.bat`** (runs `HandTracker/run_game_tracker.bat`
   with `--camera 0 --swap-hands` and restarts it automatically). Without the tracker the game
   uses the mouse automatically.
3. Press **Play** in Unity. Use the buttons on the menu (or the keyboard shortcuts below).

### What is in the scene (Hierarchy)

| Object | What it does |
|---|---|
| Main Camera / AR Camera Background | camera at the saber plane; the quad shows the webcam picture |
| Directional Light | lighting for the cubes |
| GameManager (+ Music, SFX) | GameManager, TargetSpawner, SwipeTracker, BeatConductor, HandTrackingReceiver, EvaluationLogger, ARBackground: all settings editable in the Inspector |
| Hands | Left Saber (red), Right Saber (blue) with TrailRenderers, Left/Right Hand Skeleton (LineRenderers) |
| EventSystem | UI input (Input System UI module) |
| Canvas | **MenuPanel**: Level 1-4, Players 1/2 (P), Input Hand/Mouse (M), Strict hands (H), Camera picture ON/OFF (V), Hand skeleton ON/OFF (D), START (Space), QUIT. **HUDPanel**: score box, combo, level badge, toolbar with Camera ON/OFF, Skeleton ON/OFF, STOP (Esc). **ResultsPanel**: Next Level (N), Retry, Menu |

Each button's **OnClick** in the Inspector calls a public method of `GameManager`
(`StartGame`, `SetLevel(int)`, `TogglePlayers`, `ToggleMouse`, `NextLevel`, `Retry`, `ShowMenu`, `QuitGame`).

Assets: `Assets/Prefabs/Target.prefab` (the flying cube, spawned by TargetSpawner),
`Assets/Prefabs/PopupText.prefab` (the "+100 / MISS" text), and `Assets/Materials/` (CubeRed, CubeBlue,
SaberRed, SaberBlue, Trail, HandBones, Marker, CameraBackground).
The menu **AR Slicer > Build Scene** (editor script `Assets/Assets/Editor/BuildScene.cs`) rebuilds this
scene, the prefabs and the materials from scratch if needed.

### Only one tracker at a time

`hand_tracker.py` holds UDP port 5054 as a lock. If a tracker is already running, a second copy
stops at once with "The hand tracker is ALREADY running in another window" (two trackers fight over
the camera and make the hands slow and jumpy).

### Lighting comparison (automatic)

The lighting name of each game is set automatically from the average camera brightness
(`EvaluationLogger.DimBelow` = 60, `BrightAbove` = 170): `dim`, `normal` or `bright`. To compare:
play the same level once in a lit room and once in a dark room, then double-click
**`Results/RUN_ANALYSIS.bat`** (uses the tracker's Python, which has pandas + matplotlib). It writes
`report_by_condition.csv` and `fig_comparison.png` (hit accuracy, hand detection rate and latency per
condition). Games played while the old low-light boost (removed again) was on are left out.

## 4. Controls

| Key | Action |
|---|---|
| Space / Enter | start (and restart from the results screen) |
| Esc | end the run / back to the menu |
| 1 / 2 / 3 / 4 | choose the level (main keys or number pad), see the table below |
| N | on the results screen: next level (after 70% accuracy, or to skip) |
| M | force mouse input. The game also uses the mouse by itself whenever the hand tracker is not running, and goes back to hand tracking when it starts |
| P | 1 player (blue cubes only, either hand cuts) / 2 players (red = left hand, blue = right hand) |
| H | strict hands on/off (2 players only: red must be cut by the left hand) |
| V | camera background on/off |
| D | hand skeleton overlay on/off |

Levels (mouse mode and 1 player: blue cubes only):

| Level | Cubes |
|---|---|
| 1 | one row, up/down arrows, a cube every 2 beats, big hit area |
| 2 | all lanes, all arrows, every 2 beats |
| 3 | all lanes, a cube every beat |
| 4 | expert: every beat + extra half-beat cubes |

Passing level 4 with 70% accuracy shows the "GAME COMPLETE" screen (the end of the game).

## 5. Evaluation protocol (matches the brief: hit accuracy, latency, lighting robustness)

Every run writes to `Results/` (next to `Unity_Project`):

* `targets_<session>_<lighting>_<input>.csv`: one row per target: result, timing error, swipe speed, angle error, latency.
* `packets_<...>.csv`: one row per tracking packet: hands detected, luminance, tracker / Unity / total latency.
* `frames_<...>.csv`: game frame times.
* `summary.csv`: one line per run.

Suggested procedure (same seed, so every run has the same beatmap):

1. For each lighting condition (normal room light, dim, bright/direct, backlit by a window),
   play hand-tracking runs; the lighting label (dim < 60, normal 60–170, bright > 170) is set automatically from the camera brightness.
2. Play one run with the mouse (**M**) as a baseline for hit accuracy without tracking errors.
4. Run `python Results/analyze_results.py` (needs `pandas`, `matplotlib`). It writes
   `report_by_condition.csv` and three figures for the paper.

Metrics: hit accuracy = hits / targets; mean |timing error|; tracking latency mean and p95;
hand detection rate = packets with ≥ 1 hand / packets; mean frame luminance (objective measure of
the lighting); tracker and game fps.

Not measured: camera exposure + display scan-out latency (not visible to software). Mention
this in Limitations, or measure it with a phone slow-motion video of a hand and the screen.


## 6. Credits and references

* Google MediaPipe Hand Landmarker (Apache 2.0) and its model; OpenCV (Apache 2.0); NumPy.
* F. Zhang et al., "MediaPipe Hands: On-device Real-time Hand Tracking," CVPR Workshops, 2020. arXiv:2006.10214.
* G. Casiez, N. Roussel, D. Vogel, "1€ Filter: A Simple Speed-based Low-pass Filter for Noisy Input in Interactive Systems," CHI 2012.
* Gameplay concept inspired by VR rhythm games such as Beat Saber (Beat Games). No assets from it are used;
  all visuals are Unity primitives and all audio is synthesised in code.
* MediaPipe papers: C. Lugaresi et al., arXiv:1906.08172 (2019).


## 7. Known limitations

* Monocular 2D tracking: depth is ignored, the blade lives on a plane.
* Tracker frame rate (~15-20 fps on this laptop CPU) limits swipe sampling; the swept-segment test compensates.
* Left/right labels can flip briefly when hands cross.
* Hand detection degrades in dim and strongly backlit scenes (this is what the lighting test shows).
* Built players: `Sprites/Default` is always included; the cubes use the pipeline's default material, so builds work without extra setup.

