# Demo.mp4 script (about 2.5 minutes, 4 speakers)

Before recording:
- Plug in the charger and set Fn + Q to Performance (red), with the room light ON.
- Start `START_TRACKER.bat`, then press ▶ Play in Unity. Close Zoom and other apps.
- Record with **Win + Alt + R** (press again to stop). The video is saved in `Videos\Captures`.
  Rename it to `Demo.mp4`.

Each person speaks over what is on screen. Speak slowly; read it, it's fine.

---

## 1. Student 1: Introduction + hand tracking (0:00 – 0:40)
**On screen:** the game menu, then the tracker's black window.

> "Hi, we are team [name]. Our project is **AR Hand Slicer**, an augmented-reality rhythm game
> that you play with your bare hands and a normal laptop webcam. No headset, no controller.
>
> I worked on the hand tracking. This Python program opens the webcam and uses Google's
> **MediaPipe** to find 21 points on each hand. It also measures how bright the room is.
> It sends the hand points and the camera picture to Unity over the network, about 20 times
> per second."

## 2. Student 2: Gameplay (0:40 – 1:20)
**On screen:** pick **Level 1**, press **START**, play and slice cubes with your finger.

> "I made the gameplay in Unity. Cubes fly towards you on the music's beat. Your index
> finger is the sword. A cut only counts if it hits the cube **on time**, **fast enough** and
> **in the arrow's direction**. We smooth the finger with a **One Euro filter**, so the sword
> doesn't shake.
>
> There are 4 levels. Level 1 is one lane and slow; level 4 adds extra cubes between the beats.
> You need 70% to unlock the next level. There's also a 2-player mode: red cubes are for the
> left hand, blue for the right hand."

## 3. Student 3: Unity scene and design (1:20 – 1:50)
**On screen:** press **Camera** and **Skeleton** on the bottom toolbar while playing, then
show the Unity **Hierarchy** quickly (Canvas, GameManager, Main Camera).

> "I built the Unity scene and the design. The camera picture is shown behind the game,
> which is the AR effect. These buttons turn the camera picture and the hand skeleton on
> and off. Everything is a normal Unity scene: the menu, the score display and the results
> screen are Canvas panels, and the buttons are connected with OnClick. The cubes are prefabs
> with glowing materials."

## 4. Student 4: Results and evaluation (1:50 – 2:30)
**On screen:** finish the level and show the **Results** screen, then the Paper's charts
(or the slide "Results").

> "I did the evaluation. Every game saves its data automatically: every cube, every tracking
> packet and every frame. The game also labels the lighting by itself (dim, normal or bright)
> from the camera brightness.
>
> Over 24 games, the time from the camera to the game was about **61 milliseconds** on
> average. The game runs at **60 frames per second** and the tracker at about **20**. We
> compared playing in light and in the dark, and hand against mouse. All numbers and charts
> are in our report.
>
> Thank you for watching."

---

Tips:
- Total length should be 1 to 3 minutes. If it's too long, shorten parts 1 and 3.
- If a cut misses during recording, that's fine: just keep going.
