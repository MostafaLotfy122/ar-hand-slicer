"""
AR Hand Slicer - webcam hand tracker (supporting service for the Unity game).

Captures the webcam, runs Google MediaPipe Hand Landmarker (21 landmarks per hand),
and streams the results to Unity over UDP on localhost:

  * port 5052 : JSON landmark packet, one per camera frame
  * port 5053 : small JPEG of the (mirrored) camera frame, used as the AR background

Only one tracker can run at a time (it holds UDP port 5054 as a lock); a second copy stops at once.

Latency bookkeeping: every packet carries `proc_ms`, the time from frame capture to
the moment the packet is sent (measured on this process's clock). Unity measures
receive -> use on its own clock, so the two halves never have to share a clock.

Usage:
    python hand_tracker.py                  # default webcam
    python hand_tracker.py --camera 1       # another webcam
    python hand_tracker.py --camera clip.mp4 --loop   # replay a recorded video (reproducible tests)
    python hand_tracker.py --show           # also open a preview window
"""
import argparse
import json
import os
import socket
import sys
import threading
import time
import urllib.request

import cv2
import numpy as np
import mediapipe as mp
from mediapipe.tasks import python as mp_tasks
from mediapipe.tasks.python import vision

MODEL_URL = ("https://storage.googleapis.com/mediapipe-models/hand_landmarker/"
             "hand_landmarker/float16/latest/hand_landmarker.task")
HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_MODEL = os.path.join(HERE, "hand_landmarker.task")

# Bone list used only for the optional preview window.
BONES = [(0, 1), (1, 2), (2, 3), (3, 4), (0, 5), (5, 6), (6, 7), (7, 8), (5, 9), (9, 10),
         (10, 11), (11, 12), (9, 13), (13, 14), (14, 15), (15, 16), (13, 17), (0, 17),
         (17, 18), (18, 19), (19, 20)]


def parse_args():
    p = argparse.ArgumentParser(description="MediaPipe hand tracker -> Unity (UDP)")
    p.add_argument("--camera", default="0", help="webcam index or path to a video file")
    p.add_argument("--width", type=int, default=640)
    p.add_argument("--height", type=int, default=480)
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=5052, help="landmark packets")
    p.add_argument("--video-port", type=int, default=5053, help="JPEG frames for AR background")
    p.add_argument("--no-video", action="store_true", help="do not stream camera frames")
    p.add_argument("--video-width", type=int, default=480, help="width of streamed JPEG")
    p.add_argument("--jpeg-quality", type=int, default=60)
    p.add_argument("--hands", type=int, default=2)
    p.add_argument("--min-detection", type=float, default=0.5)
    p.add_argument("--min-presence", type=float, default=0.5)
    p.add_argument("--min-tracking", type=float, default=0.5)
    p.add_argument("--model", default=DEFAULT_MODEL)
    p.add_argument("--swap-hands", action="store_true", help="swap Left/Right labels")
    p.add_argument("--no-mirror", action="store_true", help="do not mirror the image")
    p.add_argument("--dshow", action="store_true", help="Windows: use DirectShow backend")
    p.add_argument("--loop", action="store_true", help="loop a video file")
    p.add_argument("--show", action="store_true", help="show a preview window")
    p.add_argument("--max-frames", type=int, default=0, help="stop after N frames (testing)")
    p.add_argument("--lock-port", type=int, default=5054, help="UDP port held so only one tracker runs")
    return p.parse_args()


ANOTHER_TRACKER_EXIT = 3


def open_lock_socket(host, port):
    """Holds a UDP port so that only one tracker runs (None if the port is busy for another reason)."""
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.bind((host, port))
        s.setblocking(False)
        return s
    except OSError as e:
        if getattr(e, "winerror", None) == 10048 or getattr(e, "errno", None) in (48, 98, 10048):
            # the port is taken: another copy of this tracker is already running. Two trackers fight
            # over the camera and both send to Unity, which makes the hands jumpy and slow.
            print("\nAnother hand tracker is already running (close its window first). This copy stops.")
            sys.exit(ANOTHER_TRACKER_EXIT)
        print(f"Lock port {port} not available ({e}).")
        return None


def ensure_model(path):
    if os.path.exists(path):
        return path
    print(f"Downloading hand landmark model to {path} ...")
    urllib.request.urlretrieve(MODEL_URL, path)
    return path


def open_capture(args):
    src = int(args.camera) if args.camera.isdigit() else args.camera
    if isinstance(src, int) and args.dshow:
        cap = cv2.VideoCapture(src, cv2.CAP_DSHOW)
    else:
        cap = cv2.VideoCapture(src)
    if isinstance(src, int):
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, args.width)
        cap.set(cv2.CAP_PROP_FRAME_HEIGHT, args.height)
        cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)  # keep latency low: do not queue old frames
    if not cap.isOpened():
        sys.exit(f"Could not open camera/video '{args.camera}'")
    return cap, isinstance(src, int)


class LatestFrameReader:
    """Reads the webcam on its own thread and keeps only the newest frame.

    Without this the camera queues frames while MediaPipe is busy, so the game gets a picture that is
    already old. With it, every detection uses the freshest frame and old ones are dropped.
    """

    def __init__(self, cap):
        self.cap, self.frame, self.t, self.ok, self.new = cap, None, 0.0, True, threading.Event()
        self.lock = threading.Lock()
        self.thread = threading.Thread(target=self._run, daemon=True)
        self.thread.start()

    def _run(self):
        while self.ok:
            ok, frame = self.cap.read()
            t = time.perf_counter()
            with self.lock:
                self.ok, self.frame, self.t = ok, frame, t
            self.new.set()

    def read(self):
        """Waits for a frame newer than the last one returned; returns (ok, frame, capture_time)."""
        if not self.new.wait(2.0):
            return False, None, time.perf_counter()
        with self.lock:
            self.new.clear()
            return self.ok, self.frame, self.t

    def stop(self):
        self.ok = False


def main():
    args = parse_args()
    lock_sock = open_lock_socket(args.host, args.lock_port)   # first: stops if a tracker already runs
    model_path = ensure_model(args.model)

    options = vision.HandLandmarkerOptions(
        base_options=mp_tasks.BaseOptions(model_asset_path=model_path),
        running_mode=vision.RunningMode.VIDEO,
        num_hands=args.hands,
        min_hand_detection_confidence=args.min_detection,
        min_hand_presence_confidence=args.min_presence,
        min_tracking_confidence=args.min_tracking,
    )

    cap, is_live = open_capture(args)
    reader = LatestFrameReader(cap) if is_live else None
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    target = (args.host, args.port)
    video_target = (args.host, args.video_port)

    seq = 0
    t0 = time.perf_counter()
    last_ts_ms = -1
    fps, fps_frames, fps_t = 0.0, 0, time.perf_counter()
    print(f"Streaming landmarks to {target}" + ("" if args.no_video else f", video to {video_target}"))
    print("Press Ctrl+C to stop.")

    with vision.HandLandmarker.create_from_options(options) as landmarker:
        try:
            while True:
                if reader is not None:
                    ok, frame, t_capture = reader.read()      # newest camera frame, old ones dropped
                else:
                    ok, frame = cap.read()                   # video file: every frame, in order
                    t_capture = time.perf_counter()
                if not ok:
                    if not is_live and args.loop:
                        cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
                        continue
                    break
                if not args.no_mirror:
                    frame = cv2.flip(frame, 1)  # selfie view: what the player sees is a mirror

                gray_mean = float(np.mean(cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)))   # light level of the room

                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                ts_ms = int((t_capture - t0) * 1000)
                if ts_ms <= last_ts_ms:            # VIDEO mode needs strictly increasing stamps
                    ts_ms = last_ts_ms + 1
                last_ts_ms = ts_ms
                result = landmarker.detect_for_video(
                    mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), ts_ms)

                hands = []
                for i, lms in enumerate(result.hand_landmarks):
                    cat = result.handedness[i][0]
                    label = cat.category_name
                    if args.swap_hands:
                        label = "Right" if label == "Left" else "Left"
                    flat = []
                    for p in lms:
                        flat.extend((round(p.x, 4), round(p.y, 4), round(p.z, 4)))
                    hands.append({"h": label, "s": round(cat.score, 3), "lm": flat})

                # FPS of the tracker loop
                fps_frames += 1
                now = time.perf_counter()
                if now - fps_t >= 1.0:
                    fps = fps_frames / (now - fps_t)
                    fps_frames, fps_t = 0, now
                    print(f"\rtracker {fps:5.1f} fps | hands {len(hands)} | luminance {gray_mean:5.1f}",
                          end="", flush=True)

                h, w = frame.shape[:2]
                packet = {
                    "seq": seq,
                    "t": round(t_capture, 5),        # capture time (tracker clock, seconds)
                    "fps": round(fps, 2),
                    "lum": round(gray_mean, 2),      # mean frame brightness 0..255 (lighting metric)
                    "w": w, "h": h,
                    "hands": hands,
                }
                packet["proc_ms"] = round((time.perf_counter() - t_capture) * 1000.0, 3)
                sock.sendto(json.dumps(packet, separators=(",", ":")).encode("utf-8"), target)

                if not args.no_video:
                    vw = args.video_width
                    small = cv2.resize(frame, (vw, int(h * vw / w)), interpolation=cv2.INTER_AREA)
                    ok_jpg, jpg = cv2.imencode(".jpg", small, [cv2.IMWRITE_JPEG_QUALITY, args.jpeg_quality])
                    if ok_jpg and len(jpg) < 65000:   # must fit in one UDP datagram
                        sock.sendto(jpg.tobytes(), video_target)

                if args.show:
                    for hand in hands:
                        pts = [(int(hand["lm"][3 * k] * w), int(hand["lm"][3 * k + 1] * h)) for k in range(21)]
                        for a, b in BONES:
                            cv2.line(frame, pts[a], pts[b], (0, 255, 0), 2)
                        cv2.circle(frame, pts[8], 8, (0, 0, 255), -1)
                        cv2.putText(frame, hand["h"], pts[0], cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 0), 2)
                    cv2.imshow("hand tracker (q to quit)", frame)
                    if cv2.waitKey(1) & 0xFF == ord("q"):
                        break

                seq += 1
                if args.max_frames and seq >= args.max_frames:
                    break
                if not is_live:
                    # replaying a file: pace roughly at 30 fps so Unity sees realistic timing
                    time.sleep(max(0.0, 1 / 30 - (time.perf_counter() - t_capture)))
        except KeyboardInterrupt:
            pass
    if reader is not None:
        reader.stop()
        reader.thread.join(timeout=1.0)
    cap.release()
    if lock_sock is not None:
        lock_sock.close()
    if args.show:
        cv2.destroyAllWindows()
    print("\nTracker stopped.")


if __name__ == "__main__":
    main()
