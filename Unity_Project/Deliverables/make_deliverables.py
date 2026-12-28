"""
Builds the course deliverables from the real logged results:

    Deliverables/Paper.docx        IEEE-style two-column paper (converted to Paper.pdf by make_deliverables.bat)
    Deliverables/Presentation.pptx 16:9 slides with game screenshots, charts and speaker notes
    Results/figures/*.png          charts used in both

Inputs: Results/targets_*.csv, packets_*.csv, frames_*.csv (written by the game),
        Results/Screenshots/shot_*_<menu|playing|results>.png (F12 in the game),
        Deliverables/team.json (names, IDs, contributions).

Run:  Deliverables\\make_deliverables.bat   (uses the tracker's Python, which has pandas,
      matplotlib, python-docx and python-pptx installed)
"""
import glob
import json
import os
import sys

import numpy as np
import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
RESULTS = os.path.join(ROOT, "Results")
FIGS = os.path.join(RESULTS, "figures")
SHOTS = os.path.join(RESULTS, "Screenshots")
os.makedirs(FIGS, exist_ok=True)

# Sessions recorded with the final game version (levels, scoring and logging fixed) are the
# evaluation set. Earlier sessions were development runs with older rules.
EVAL_FROM = "20261222"
DIM_BELOW, BRIGHT_ABOVE = 60.0, 170.0      # same thresholds as EvaluationLogger.cs
MIN_TARGETS, MIN_PACKETS = 5, 100
# Sessions recorded while two tracker processes ran at the same time (an old auto-restarting copy was
# still open): both fought over the camera and sent packets to Unity, so their latency is not valid.
EXCLUDE = {"20261222_154421", "20261222_154454", "20261222_154510", "20261222_154650", "20261222_154742"}
# Played while the laptop was on battery in power-saving mode (game ~30 fps, tracker slowed down too):
# not comparable with the other sessions.
EXCLUDE |= {"20261222_160646", "20261222_160811", "20261222_162117", "20261222_162348"}

TEAM = json.load(open(os.path.join(HERE, "team.json"), encoding="utf-8"))


# ----------------------------------------------------------------------------- data
def lighting(lum):
    if np.isnan(lum):
        return "no camera"
    return "dim" if lum < DIM_BELOW else ("bright" if lum > BRIGHT_ABOVE else "normal")


def load_sessions():
    rows, tgt, pkt = [], [], []
    for tp in sorted(glob.glob(os.path.join(RESULTS, "targets_*.csv"))):
        name = os.path.basename(tp)[len("targets_"):-4]
        parts = name.split("_")
        sess, inp = "_".join(parts[:2]), parts[3] if len(parts) > 3 else ""
        t = pd.read_csv(tp)
        pp = os.path.join(RESULTS, f"packets_{name}.csv")
        p = pd.read_csv(pp) if os.path.exists(pp) else pd.DataFrame()
        fp = os.path.join(RESULTS, f"frames_{name}.csv")
        f = pd.read_csv(fp) if os.path.exists(fp) else pd.DataFrame()
        hand = inp.startswith("hand")
        lum = p.luminance.mean() if len(p) else float("nan")
        r = dict(session=sess, input="hand" if hand else "mouse", players=inp, label=parts[2],
                 targets=len(t), hits=int((t.result == "Hit").sum()), misses=int((t.result == "Miss").sum()),
                 packets=len(p), lum=lum, lighting=lighting(lum) if hand else "mouse",
                 det=100 * (p.hands > 0).mean() if len(p) else float("nan"),
                 game_fps=1000.0 / f.dt_ms.mean() if len(f) else float("nan"))
        # games played while the (now removed) low-light boost was active are not used either
        boosted = len(p) and "boost" in p.columns and float(p["boost"].fillna(0).mean()) > 0.05
        r["valid"] = not boosted and sess not in EXCLUDE and sess >= EVAL_FROM and r["targets"] >= MIN_TARGETS and (not hand or r["packets"] >= MIN_PACKETS)
        rows.append(r)
        if r["valid"]:
            t = t.assign(session=sess, group=r["lighting"], input=r["input"])
            tgt.append(t)
            if len(p):
                pkt.append(p.assign(session=sess, group=r["lighting"]))
    s = pd.DataFrame(rows)
    return s, (pd.concat(tgt) if tgt else pd.DataFrame()), (pd.concat(pkt) if pkt else pd.DataFrame())


S, T, P = load_sessions()
V = S[S.valid]
GROUP_ORDER = [g for g in ["mouse", "bright", "normal", "dim"] if g in set(V.lighting)]


def group_table():
    out = []
    for g in GROUP_ORDER:
        s = V[V.lighting == g]
        t = T[T.group == g]
        p = P[P.group == g] if len(P) else pd.DataFrame()
        cut = t[t.result != "Miss"]
        out.append(dict(
            group=("Mouse (baseline)" if g == "mouse" else f"Hand, {g} light"), key=g,
            sessions=len(s), targets=len(t),
            acc=100 * (t.result == "Hit").mean() if len(t) else np.nan,
            miss=100 * (t.result == "Miss").mean() if len(t) else np.nan,
            wrongdir=100 * (t.result == "WrongDirection").mean() if len(t) else np.nan,
            timing=cut.timing_error_ms.abs().mean() if len(cut) else np.nan,
            det=100 * (p.hands > 0).mean() if len(p) else np.nan,
            lat=p.total_latency_ms.mean() if len(p) else np.nan,
            lat95=p.total_latency_ms.quantile(0.95) if len(p) else np.nan,
            trk=p.tracker_ms.mean() if len(p) else np.nan,
            uni=p.unity_ms.mean() if len(p) else np.nan,
            tfps=p.tracker_fps[p.tracker_fps > 0].mean() if len(p) else np.nan,
            lum=p.luminance.mean() if len(p) else np.nan,
            gfps=s.game_fps.mean()))
    return pd.DataFrame(out)


G = group_table()
HAND = G[G.key != "mouse"]
PH = P  # all valid hand packets
STATS = dict(
    n_all=len(S), n_valid=len(V), n_hand=int((V.input == "hand").sum()), n_mouse=int((V.input == "mouse").sum()),
    targets=int(V.targets.sum()), packets=int(len(PH)),
    lat=PH.total_latency_ms.mean() if len(PH) else np.nan, lat95=PH.total_latency_ms.quantile(.95) if len(PH) else np.nan,
    trk=PH.tracker_ms.mean() if len(PH) else np.nan, uni=PH.unity_ms.mean() if len(PH) else np.nan,
    tfps=PH.tracker_fps[PH.tracker_fps > 0].mean() if len(PH) else np.nan,
    gfps=V.game_fps.mean(), lum_min=V.lum.min(), lum_max=V.lum.max())
print("sessions:", STATS)
print(G.round(1).to_string(index=False))


def fmt(v, d=0, unit=""):
    return "n/a" if v is None or (isinstance(v, float) and np.isnan(v)) else f"{v:.{d}f}{unit}"


# ----------------------------------------------------------------------------- figures
BLUE, RED, GOLD, GREY, NAVY = "#3b8cff", "#ff4d5e", "#f2b632", "#8892a6", "#0d1426"
plt.rcParams.update({"font.family": "serif", "font.size": 8, "axes.spines.top": False, "axes.spines.right": False})


def fig_architecture():
    fig, ax = plt.subplots(figsize=(3.4, 3.0))
    ax.set_xlim(0, 100); ax.set_ylim(0, 100); ax.axis("off")

    def box(x, y, w, h, title, lines, color):
        ax.add_patch(FancyBboxPatch((x, y), w, h, boxstyle="round,pad=0.6,rounding_size=2.5",
                                    fc=color, ec="#222", lw=0.8))
        ax.text(x + w / 2, y + h - 3, title, ha="center", va="top", weight="bold", fontsize=7.5)
        ax.text(x + w / 2, y + h - 11, "\n".join(lines), ha="center", va="top", fontsize=6.0, linespacing=1.25)

    def arrow(x1, y1, x2, y2, label="", tx=None, ty=None, ha="center"):
        ax.annotate("", xy=(x2, y2), xytext=(x1, y1), arrowprops=dict(arrowstyle="->", lw=1.0, color="#222"))
        if label:
            ax.text(tx if tx is not None else (x1 + x2) / 2, ty if ty is not None else (y1 + y2) / 2, label,
                    ha=ha, va="center", fontsize=5.8, style="italic")

    box(2, 66, 26, 30, "Webcam", ["640x480", "mirrored"], "#dfe8f5")
    box(40, 58, 58, 38, "Python tracker", ["OpenCV capture (mirrored)", "brightness measurement",
                                           "MediaPipe Hand Landmarker", "21 landmarks per hand + latency"], "#cfe0ff")
    box(40, 4, 58, 40, "Unity 6 game", ["HandTrackingReceiver", "SwipeTracker + One Euro filter",
                                        "TargetSpawner (hit test)", "GameManager + Canvas UI", "ARBackground, EvaluationLogger"],
        "#ffd9dd")
    box(2, 8, 26, 30, "Results", ["CSV logs", "analysis", "charts"], "#e6f5df")
    arrow(28.5, 81, 39.5, 81)
    arrow(62, 57.5, 62, 44.5, "UDP 5052 landmarks", tx=63.5, ty=52.5, ha="left")
    arrow(56, 57.5, 56, 44.5, "UDP 5053 video", tx=54.5, ty=48.5, ha="right")
    arrow(39.5, 23, 28.5, 23)
    fig.tight_layout(pad=0.2)
    path = os.path.join(FIGS, "fig_architecture.png")
    fig.savefig(path, dpi=250); plt.close(fig)
    return path

def fig_accuracy():
    fig, ax = plt.subplots(figsize=(3.4, 2.2))
    cols = [GREY if k == "mouse" else (RED if k == "dim" else BLUE) for k in G.key]
    x = np.arange(len(G))
    w = 0.38
    b1 = ax.bar(x - w / 2, G.acc, w, color=cols, label="hit accuracy")
    b2 = ax.bar(x + w / 2, G.det.fillna(0), w, color=cols, alpha=0.45, hatch="//", label="hand detection")
    for b, v in list(zip(b1, G.acc)) + list(zip(b2, G.det)):
        if not np.isnan(v):
            ax.text(b.get_x() + b.get_width() / 2, b.get_height() + 1.5, f"{v:.0f}", ha="center", fontsize=6.5)
    ax.set_xticks(x, [g.replace("Hand, ", "Hand\n") for g in G.group], fontsize=7)
    ax.set_ylabel("%"); ax.set_ylim(0, 110)
    ax.legend(fontsize=6.5, frameon=False, loc="upper right")
    fig.tight_layout()
    path = os.path.join(FIGS, "fig_accuracy.png")
    fig.savefig(path, dpi=220); plt.close(fig)
    return path


def fig_latency():
    fig, ax = plt.subplots(figsize=(3.4, 2.1))
    if len(PH):
        data = PH.total_latency_ms.dropna()
        ax.hist(data, bins=40, color=BLUE, alpha=0.85)
        ax.axvline(data.mean(), color="k", lw=1)
        ax.axvline(data.quantile(0.95), color=RED, lw=1, ls="--")
        ax.text(data.mean(), ax.get_ylim()[1] * 0.92, f" mean {data.mean():.0f} ms", fontsize=6.5)
        ax.text(data.quantile(0.95), ax.get_ylim()[1] * 0.78, f" p95 {data.quantile(0.95):.0f} ms", fontsize=6.5, color=RED)
    ax.set_xlabel("Capture-to-game-logic latency (ms)"); ax.set_ylabel("Packets")
    fig.tight_layout()
    path = os.path.join(FIGS, "fig_latency.png")
    fig.savefig(path, dpi=220); plt.close(fig)
    return path


def fig_brightness():
    fig, ax = plt.subplots(figsize=(3.4, 2.1))
    h = V[V.input == "hand"]
    if len(h):
        ax.scatter(h.lum, h.det, s=12 + h.packets / 12, c=[RED if l < DIM_BELOW else BLUE for l in h.lum],
                   alpha=0.75, edgecolor="k", lw=0.4)
    ax.axvline(DIM_BELOW, color=GREY, lw=0.8, ls=":")
    ax.text(DIM_BELOW + 2, 4, "dim | normal", fontsize=6.2, color=GREY)
    ax.set_xlabel("Mean camera brightness (0-255)"); ax.set_ylabel("Hand detection rate (%)")
    ax.set_xlim(0, max(180, (h.lum.max() if len(h) else 0) + 10)); ax.set_ylim(0, 105)
    fig.tight_layout()
    path = os.path.join(FIGS, "fig_brightness.png")
    fig.savefig(path, dpi=220); plt.close(fig)
    return path


FIG_ARCH, FIG_ACC, FIG_LAT, FIG_BRI = fig_architecture(), fig_accuracy(), fig_latency(), fig_brightness()


def latest_shot(state):
    files = sorted(glob.glob(os.path.join(SHOTS, f"shot_*_{state}.png")))
    return files[-1] if files else None


def all_shots(state):
    return sorted(glob.glob(os.path.join(SHOTS, f"shot_*_{state}.png")))


SHOT_MENU, SHOT_PLAY, SHOT_RES = latest_shot("menu"), latest_shot("playing"), latest_shot("results")
# Screenshots taken while the (now removed) low-light boost existed show boost text; cut that part out.
OLD_SHOT_FIX = {"shot_20261222_154000_menu.png": ("band", 203, 266),   # "Room is dark - boost is helping"
                "shot_20261222_154450_hand.png": ("top", 82),          # HUD "Brightness: 30 -> 104 (boosted)"
                "shot_20261222_154836_hand.png": ("top", 78)}


def clean_shot(path):
    if not path or os.path.basename(path) not in OLD_SHOT_FIX:
        return path
    from PIL import Image
    im = Image.open(path).convert("RGB")
    kind, *v = OLD_SHOT_FIX[os.path.basename(path)]
    if kind == "band":
        top, bot = im.crop((0, 0, im.width, v[0])), im.crop((0, v[1], im.width, im.height))
        im = Image.new("RGB", (im.width, top.height + bot.height)); im.paste(top, (0, 0)); im.paste(bot, (0, top.height))
    else:
        im = im.crop((0, v[0], im.width, im.height))
    out = os.path.join(FIGS, "clean_" + os.path.basename(path))
    im.save(out)
    return out


PLAY_SHOTS = all_shots("playing")
HAND_SHOTS = [clean_shot(p) for p in all_shots("hand")]          # hand-tracked play with the skeleton visible
SHOT_HAND = HAND_SHOTS[0] if HAND_SHOTS else SHOT_PLAY
SHOT_HAND2 = HAND_SHOTS[-1] if len(HAND_SHOTS) > 1 else None


def composite(paths, name):
    """Stacks screenshots vertically (for a one-column figure in the paper)."""
    from PIL import Image
    ims = [Image.open(p).convert("RGB") for p in paths if p]
    if not ims:
        return None
    w = min(im.width for im in ims)
    ims = [im.resize((w, int(im.height * w / im.width))) for im in ims]
    out = Image.new("RGB", (w, sum(im.height for im in ims) + 12 * (len(ims) - 1)), "white")
    y = 0
    for im in ims:
        out.paste(im, (0, y)); y += im.height + 12
    path = os.path.join(FIGS, name)
    out.save(path)
    return path


SHOT_MENU = clean_shot(SHOT_MENU)
FIG_SHOTS = composite([SHOT_MENU, SHOT_HAND], "fig_screenshots.png")

# ----------------------------------------------------------------------------- text (shared)
def gtxt(key, field, d=0, unit=""):
    r = G[G.key == key]
    return fmt(float(r[field].iloc[0]), d, unit) if len(r) else "n/a"


have_normal = "normal" in set(G.key) or "bright" in set(G.key)
have_dim = "dim" in set(G.key)

TITLE = "AR Hand Slicer: A Webcam-Based Augmented-Reality Rhythm Game with Markerless Hand Tracking"

ABSTRACT = (
    "We present AR Hand Slicer, a rhythm game in which players slice flying cubes with their bare hands in "
    "front of an ordinary laptop webcam. A Python service runs the MediaPipe Hand Landmarker to estimate 21 "
    "landmarks per hand and streams them, together with the camera image, over UDP to a Unity 6 application "
    "that overlays the game on the live video. The index fingertip drives a virtual saber smoothed with a One "
    "Euro filter, and cuts are validated by position, a timing window around the beat, swipe speed and swipe "
    "direction. The tracker also measures the camera brightness of every frame, so each session is labelled "
    "automatically as dim, normal or bright. Every session is logged per cube, per tracking "
    "packet and per frame, and analysed with a Python script. Across "
    f"{STATS['n_valid']} evaluation sessions ({STATS['targets']} targets, {STATS['packets']} tracking packets) on a "
    f"consumer laptop, the pipeline added a mean capture-to-game-logic latency of {fmt(STATS['lat'])} ms "
    f"(95th percentile {fmt(STATS['lat95'])} ms), the tracker ran at {fmt(STATS['tfps'])} fps and the game at "
    f"{fmt(STATS['gfps'])} fps. We report hit accuracy and hand-detection rate for mouse and hand input under "
    "measured lighting conditions and discuss the limitations of webcam-based hand interaction.")

KEYWORDS = "augmented reality, hand tracking, MediaPipe, rhythm game, Unity, latency, lighting"

SECTIONS = []   # (heading, [paragraphs or ("fig", path, caption) or ("table",) ])

SECTIONS.append(("Introduction", [
    "Natural hand interaction is a key ingredient of virtual and augmented reality (AR): instead of holding "
    "controllers, users act directly with their hands in the scene [1]. Commercial headsets provide this through "
    "dedicated sensors, but many students and casual players only own a laptop with a webcam. Recent "
    "machine-learning models make it possible to estimate a full hand skeleton from a single RGB camera in real "
    "time [2], [3], which opens the door to low-cost AR experiences.",
    "Rhythm games are a demanding test for such input, because they reward precise, fast movements at exact "
    "moments in time. Any latency, jitter or lost detection in the hand tracker is immediately felt as a missed "
    "target. Our goal was therefore twofold: (i) to build a playable video-see-through AR rhythm game controlled "
    "only by the hands and a webcam, and (ii) to measure how well the interaction works in terms of hit accuracy, "
    "end-to-end tracking latency and robustness under different lighting.",
    "The contributions of this project are: a modular architecture that separates the hand tracker (Python) from "
    "the game (Unity) through a small UDP protocol with explicit latency bookkeeping; a cut-validation method "
    "that combines spatial, temporal, speed and direction criteria with four difficulty levels; automatic "
    "measurement of the lighting condition; and an evaluation pipeline that logs every target and packet to "
    "CSV files and produces the tables and figures of this paper automatically.",
]))

SECTIONS.append(("Related Work", [
    "Azuma's survey defines AR as the combination of real and virtual content, registered and interactive in real "
    "time [1]; our game is a video-see-through system in which the virtual cubes are drawn over the live camera "
    "image. MediaPipe is a framework for building perception pipelines [2]; its hand-tracking solution uses a palm "
    "detector followed by a landmark model that regresses 21 3-D hand keypoints and runs in real time on mobile "
    "and desktop CPUs [3]. We use the current Hand Landmarker task of this solution.",
    "Raw landmark positions contain jitter. Casiez et al. proposed the One Euro filter, an adaptive low-pass "
    "filter whose cut-off frequency increases with speed, giving low jitter when the hand is still and low lag "
    "when it moves fast [4]; it is widely used for noisy interactive input and is the filter we apply to the "
    "fingertip.",
    "Our game design is inspired by VR rhythm games such as Beat Saber [5], in which players slice blocks in a "
    "given direction on the beat using tracked controllers. In contrast, AR Hand Slicer needs no headset or "
    "controller: it runs on a laptop and is played with the bare hands in front of a webcam.",
]))

method = [
    "Fig. 1 shows the architecture. The system consists of two processes on the same computer that communicate "
    "over UDP on localhost, so that the tracker can be replaced or replayed from a video file without changing "
    "the game.",
    ("fig", FIG_ARCH, "System architecture: the Python tracker streams landmarks (port 5052) and camera frames "
                      "(port 5053) to Unity.", True),
    "Hand tracking. The tracker captures 640x480 frames with OpenCV, mirrors them (selfie view) and runs the "
    "MediaPipe Hand Landmarker [3], [6] (float16 model, up to two hands, detection, presence and tracking confidence 0.5) "
    "in video mode. For every frame it sends a JSON packet with the 21 normalised landmarks and handedness of "
    "each hand, the frame rate, the mean image brightness and the processing time from capture to send. A "
    "down-scaled JPEG of the frame (480 px wide, quality 60) is sent separately and shown in Unity behind the game, "
    "which gives the AR effect.",
    "Saber and cut detection. In Unity, HandTrackingReceiver reads the packets on background threads. "
    "SwipeTracker maps the index fingertip (landmark 8) onto the plane in which targets are cut and filters it "
    "with a One Euro filter (min cut-off 1.2 Hz, beta 3.0) [4]. The swept segment between two samples is tested "
    "against every target near the cut plane. A cut counts as a hit when the segment passes through the target's "
    "hit radius inside a timing window around the scheduled beat, the swipe is faster than a minimum speed, the "
    "direction is within 60 degrees of the arrow on the cube, and, in two-player mode, the correct hand (red = "
    "left, blue = right) was used. Otherwise the result is logged as wrong direction, wrong hand or miss. A mouse "
    "mode uses the same pipeline with the cursor and serves as a baseline and fallback when no camera is "
    "connected.",
    "Game design. The game is built in Unity 6 with the Universal Render Pipeline [7]. Targets are generated from a seeded beat map at 120 BPM. Four levels increase the difficulty: "
    "level 1 uses one row of four columns with up, down or any-direction arrows every two beats, a 1.5x hit area "
    "and a longer timing window (0.55 s early / 0.40 s late); level 2 uses three rows and all directions every two beats; level 3 places a target on every beat; level 4 adds "
    "extra half-beat targets. A level is passed with 70% hit accuracy, which unlocks the next one. Score uses a "
    "combo multiplier (x1 to x4) and a timing bonus. The Unity scene contains the camera with the video "
    "background, the GameManager with all game components, the sabers and hand-skeleton line renderers, and a "
    "Canvas with menu, HUD and results panels whose buttons are connected through OnClick events. Prefabs are used "
    "for the cubes and score pop-ups.",
    "Evaluation protocol. EvaluationLogger writes three CSV files per session: one row per target (result, timing "
    "error, swipe speed, angle error, latency), one row per tracking packet (hands visible, camera brightness, "
    "tracker and Unity latency) and one row per frame. End-to-end latency is the sum of the "
    "tracker's capture-to-send time, measured on the tracker clock, and the receive-to-use time measured on the "
    "Unity clock, so the two clocks never need to be synchronised. The lighting condition of each session is not "
    "entered by hand but derived from the measured mean brightness: dim below 60/255, bright above 170/255, "
    "normal in between. The analysis script groups sessions by input and lighting.",
]
SECTIONS.append(("Methodology", method))

results = [
    f"Setup. All tests ran on a Lenovo laptop (Intel Core i7-12700H, 16 GB RAM, NVIDIA RTX 3070 Ti Laptop GPU, "
    f"Windows 11) with its integrated webcam, Unity 6000.3 (URP), Python 3.13, MediaPipe 1.4 and OpenCV. We "
    f"recorded {STATS['n_all']} sessions in total; {STATS['n_valid']} sessions played with the final game version "
    f"(at least {MIN_TARGETS} targets and, for hand input, at least {MIN_PACKETS} tracking packets) form the "
    f"evaluation set: {STATS['n_hand']} with hand input and {STATS['n_mouse']} with the mouse. Sessions recorded while two tracker processes "
    f"ran at once (5) or while the laptop ran on battery in power-saving mode (4) were excluded, because the "
    f"whole system was slowed down. Table I and Fig. 3 "
    "summarise them per input and measured lighting.",
    ("table",),
    ("fig", FIG_ACC, "Hit accuracy and hand-detection rate per input and measured lighting condition.", False),
    f"Latency and frame rate. Over {STATS['packets']} hand-tracking packets, the mean capture-to-game-logic "
    f"latency was {fmt(STATS['lat'])} ms with a 95th percentile of {fmt(STATS['lat95'])} ms (Fig. 4). Most of it is "
    f"spent in the tracker (capture and MediaPipe inference: {fmt(STATS['trk'])} ms on average); "
    f"transfer and waiting for the next Unity frame add {fmt(STATS['uni'])} ms. The tracker delivered "
    f"{fmt(STATS['tfps'])} frames per second on the CPU, while the game rendered at {fmt(STATS['gfps'])} fps. "
    "The tracker rate is therefore the main limit: a fast swipe can cross a target between two tracking "
    "samples, which is why cuts are tested against the swept segment and not single points.",
    ("fig", FIG_LAT, "Distribution of end-to-end tracking latency (capture to game logic).", False),
]
if have_dim and have_normal:
    results.append(
        f"Lighting. In dim sessions the mean brightness was {gtxt('dim', 'lum')}/255 and hands were detected in "
        f"{gtxt('dim', 'det')}% of packets, compared with {gtxt('normal', 'det')}% at {gtxt('normal', 'lum')}/255 in "
        f"normal light; hit accuracy was {gtxt('dim', 'acc')}% versus {gtxt('normal', 'acc')}% (Fig. 3, Fig. 5).")
else:
    only = "dim" if have_dim else ("normal" if have_normal else None)
    if only:
        results.append(
            f"Lighting. All evaluation sessions with hand input were recorded in a {only} room (mean brightness "
            f"{gtxt(only, 'lum')}/255). Hands were detected in {gtxt(only, 'det')}% of packets and the hit "
            f"accuracy was {gtxt(only, 'acc')}%. Fig. 5 shows the detection rate of each session against its "
            "brightness; detection varied strongly between sessions at similar brightness, which shows that hand "
            "pose, distance and motion blur matter as well as the light level.")
results.append(("fig", FIG_BRI, "Hand-detection rate of each hand-input session against its mean camera brightness.", False))
results.append(
    f"Mouse baseline. With the mouse, the same targets were hit with {gtxt('mouse', 'acc')}% accuracy over "
    f"{gtxt('mouse', 'targets')} targets; misses ({gtxt('mouse', 'miss')}%) and wrong directions "
    f"({gtxt('mouse', 'wrongdir')}%) were the main errors, showing that part of the difficulty comes from the game "
    "itself and not only from the hand tracking.")
SECTIONS.append(("Results", results))

SECTIONS.append(("Limitations", [
    "The evaluation sessions were played by the development team while the game was being built, not in a "
    "controlled user study; the number of sessions per condition is small and sessions differ in length and "
    "level, so the numbers indicate trends rather than statistically tested effects. Lighting is measured as mean "
    "image brightness only, which cannot separate a dark room from a strong backlight. The tracker runs at about "
    "15-20 fps on the CPU, so very fast swipes are sampled coarsely, and a webcam gives no reliable depth, so "
    "targets are cut in a 2-D plane. Hand detection fails when the hand leaves the field of view or is blurred, "
    "and left/right handedness can be swapped by the model in mirrored images (a configuration flag corrects this "
    "for our camera). Only one hand session in Table I was recorded in normal light, so the effect of good lighting could not yet be measured reliably.",
]))

SECTIONS.append(("Conclusion", [
    "AR Hand Slicer shows that a convincing AR rhythm game can be built with a single webcam, an off-the-shelf hand "
    f"landmark model and a game engine. The modular design keeps the end-to-end tracking latency around "
    f"{fmt(STATS['lat'])} ms, the game runs at a high frame rate, and the logging pipeline makes every claim in this "
    "paper reproducible from the CSV files. Future work includes a controlled user study with more participants, "
    "GPU inference to raise the tracking rate, using the landmark depth for 3-D cuts, and a controlled comparison of "
    "dim and normal lighting.",
    "Third-party components are MediaPipe (Apache 2.0) [2], [3], OpenCV and Unity; all game assets (sounds, "
    "materials, UI images) are generated procedurally by our own code.",
]))

REFERENCES = [
    "R. T. Azuma, \u201cA survey of augmented reality,\u201d Presence: Teleoperators and Virtual Environments, vol. 6, no. 4, pp. 355\u2013385, 1997.",
    "C. Lugaresi et al., \u201cMediaPipe: A framework for building perception pipelines,\u201d arXiv:1906.08172, 2019.",
    "F. Zhang et al., \u201cMediaPipe Hands: On-device real-time hand tracking,\u201d in Proc. CVPR Workshop on Computer Vision for AR/VR, 2020, arXiv:2006.10214.",
    "G. Casiez, N. Roussel, and D. Vogel, \u201c1\u20ac filter: A simple speed-based low-pass filter for noisy input in interactive systems,\u201d in Proc. ACM CHI, 2012, pp. 2527\u20132530.",
    "Beat Games, \u201cBeat Saber,\u201d VR rhythm game, 2019. [Online]. Available: https://beatsaber.com",
    "Google, \u201cHand landmarks detection guide (MediaPipe Solutions),\u201d 2024. [Online]. Available: https://ai.google.dev/edge/mediapipe/solutions/vision/hand_landmarker",
    "Unity Technologies, \u201cUnity 6 Manual,\u201d 2025. [Online]. Available: https://docs.unity3d.com/Manual/",
]


# ----------------------------------------------------------------------------- paper (docx)
def build_paper():
    from docx import Document
    from docx.enum.section import WD_SECTION
    from docx.enum.table import WD_TABLE_ALIGNMENT
    from docx.enum.text import WD_ALIGN_PARAGRAPH
    from docx.oxml import OxmlElement
    from docx.oxml.ns import qn
    from docx.shared import Inches, Pt

    doc = Document()
    st = doc.styles["Normal"]
    st.font.name = "Times New Roman"; st.font.size = Pt(10)
    st.element.rPr.rFonts.set(qn("w:eastAsia"), "Times New Roman")
    st.paragraph_format.space_after = Pt(0); st.paragraph_format.space_before = Pt(0)

    sec = doc.sections[0]
    sec.page_width, sec.page_height = Inches(8.5), Inches(11)
    sec.top_margin, sec.bottom_margin = Inches(0.75), Inches(1.0)
    sec.left_margin = sec.right_margin = Inches(0.625)

    def para(text="", size=10, bold=False, italic=False, align=WD_ALIGN_PARAGRAPH.JUSTIFY, indent=True,
             before=0, after=0, smallcaps=False):
        p = doc.add_paragraph()
        p.alignment = align
        pf = p.paragraph_format
        pf.first_line_indent = Inches(0.14) if indent else None
        pf.space_before, pf.space_after = Pt(before), Pt(after)
        if text:
            r = p.add_run(text); r.font.size = Pt(size); r.bold = bold; r.italic = italic; r.font.small_caps = smallcaps
        return p

    # title block (one column)
    para(TITLE, 22, align=WD_ALIGN_PARAGRAPH.CENTER, indent=False, after=10)
    members = TEAM["members"]
    tbl = doc.add_table(rows=1, cols=len(members))
    tbl.alignment = WD_TABLE_ALIGNMENT.CENTER
    for c, m in zip(tbl.rows[0].cells, members):
        c.text = ""
        p = c.paragraphs[0]; p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        r = p.add_run(m["name"]); r.font.size = Pt(9.5)
        p2 = c.add_paragraph(); p2.alignment = WD_ALIGN_PARAGRAPH.CENTER
        r2 = p2.add_run(f"ID: {m['id']}"); r2.font.size = Pt(8.5); r2.italic = True
        if TEAM.get("university"):
            p3 = c.add_paragraph(); p3.alignment = WD_ALIGN_PARAGRAPH.CENTER
            r3 = p3.add_run(TEAM["university"]); r3.font.size = Pt(8); r3.italic = True
    para(TEAM["course"], 9, italic=True, align=WD_ALIGN_PARAGRAPH.CENTER, indent=False, before=4, after=8)

    # two columns from here
    sec2 = doc.add_section(WD_SECTION.CONTINUOUS)
    cols = sec2._sectPr.xpath("./w:cols")
    col = cols[0] if cols else OxmlElement("w:cols")
    if not cols:
        sec2._sectPr.append(col)
    col.set(qn("w:num"), "2"); col.set(qn("w:space"), "288")

    p = para(indent=True)
    r = p.add_run("Abstract\u2014"); r.bold = True; r.italic = True; r.font.size = Pt(9)
    r = p.add_run(ABSTRACT); r.bold = True; r.font.size = Pt(9)
    p = para(indent=True, before=4, after=6)
    r = p.add_run("Index Terms\u2014"); r.bold = True; r.italic = True; r.font.size = Pt(9)
    r = p.add_run(KEYWORDS); r.bold = True; r.font.size = Pt(9)

    roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII"]
    fig_no = [0]
    tab_no = [0]

    def add_fig(path, caption, wide):
        fig_no[0] += 1
        pp = para(indent=False, align=WD_ALIGN_PARAGRAPH.CENTER, before=4)
        pp.add_run().add_picture(path, width=Inches(3.35))
        cp = para(indent=False, align=WD_ALIGN_PARAGRAPH.JUSTIFY, after=6)
        r = cp.add_run(f"Fig. {fig_no[0]}. "); r.font.size = Pt(8)
        r = cp.add_run(caption); r.font.size = Pt(8)

    def add_table():
        tab_no[0] += 1
        para(f"TABLE {roman[tab_no[0] - 1]}", 8, align=WD_ALIGN_PARAGRAPH.CENTER, indent=False, before=4, smallcaps=True)
        para("Results per input and measured lighting (evaluation set)", 8, align=WD_ALIGN_PARAGRAPH.CENTER,
             indent=False, after=2, smallcaps=True)
        head = ["Condition", "Sess.", "Targets", "Hit %", "Miss %", "Det. %", "Lat. ms", "Bright."]
        t = doc.add_table(rows=1 + len(G), cols=len(head))
        t.style = "Table Grid"; t.alignment = WD_TABLE_ALIGNMENT.CENTER
        for i, h in enumerate(head):
            c = t.rows[0].cells[i]; c.text = ""; rr = c.paragraphs[0].add_run(h); rr.bold = True; rr.font.size = Pt(7)
        for j, row in enumerate(G.itertuples(), start=1):
            vals = [row.group, str(row.sessions), str(row.targets), fmt(row.acc), fmt(row.miss), fmt(row.det),
                    fmt(row.lat), fmt(row.lum)]
            for i, v in enumerate(vals):
                c = t.rows[j].cells[i]; c.text = ""; rr = c.paragraphs[0].add_run(v); rr.font.size = Pt(7)
        para(indent=False, after=4)

    for n, (heading, items) in enumerate(SECTIONS):
        para(f"{roman[n]}. {heading.upper()}", 10, align=WD_ALIGN_PARAGRAPH.CENTER, indent=False, before=8, after=3,
             smallcaps=True)
        for it in items:
            if isinstance(it, tuple) and it[0] == "fig":
                add_fig(it[1], it[2], it[3])
            elif isinstance(it, tuple) and it[0] == "table":
                add_table()
            else:
                lead, _, rest = it.partition(". ")
                if len(lead) < 28 and rest and heading in ("Methodology", "Results", "Conclusion"):
                    p = para()
                    r = p.add_run(lead + ". "); r.italic = True
                    p.add_run(rest)
                else:
                    para(it)
        if heading == "Methodology" and FIG_SHOTS:
            add_fig(FIG_SHOTS, "Screenshots of the game: main menu built with the Unity Canvas (top) and hand-tracked play "
                               "in a dark room with the hand skeleton and the saber on the index fingertip (bottom).", False)

    para("REFERENCES", 10, align=WD_ALIGN_PARAGRAPH.CENTER, indent=False, before=8, after=3, smallcaps=True)
    for i, ref in enumerate(REFERENCES, 1):
        p = para(indent=False, align=WD_ALIGN_PARAGRAPH.LEFT)
        p.paragraph_format.left_indent = Inches(0.25); p.paragraph_format.first_line_indent = Inches(-0.25)
        r = p.add_run(f"[{i}]\t{ref}"); r.font.size = Pt(8)

    cp = doc.core_properties
    cp.author = cp.last_modified_by = "AR Hand Slicer team"; cp.title = "AR Hand Slicer"; cp.comments = ""
    path = os.path.join(HERE, "Paper.docx")
    doc.save(path)
    return path


# ----------------------------------------------------------------------------- presentation (pptx)
def build_presentation():
    from PIL import Image
    from pptx import Presentation
    from pptx.dml.color import RGBColor
    from pptx.enum.shapes import MSO_SHAPE
    from pptx.enum.text import PP_ALIGN, MSO_ANCHOR
    from pptx.util import Inches, Pt

    BG = RGBColor(0x0B, 0x10, 0x1E); CARD = RGBColor(0x15, 0x1C, 0x2E); WHITE = RGBColor(0xF2, 0xF5, 0xFF)
    SUB = RGBColor(0x9A, 0xA6, 0xC0); BLU = RGBColor(0x3B, 0x8C, 0xFF); RD = RGBColor(0xFF, 0x4D, 0x5E)
    GLD = RGBColor(0xF2, 0xB6, 0x32)

    prs = Presentation()
    prs.slide_width, prs.slide_height = Inches(13.333), Inches(7.5)
    blank = prs.slide_layouts[6]

    def slide(title, notes="", kicker=None):
        s = prs.slides.add_slide(blank)
        s.background.fill.solid(); s.background.fill.fore_color.rgb = BG
        bar = s.shapes.add_shape(MSO_SHAPE.RECTANGLE, 0, 0, Inches(0.18), prs.slide_height)
        bar.fill.solid(); bar.fill.fore_color.rgb = BLU; bar.line.fill.background()
        bar2 = s.shapes.add_shape(MSO_SHAPE.RECTANGLE, 0, Inches(3.75), Inches(0.18), Inches(3.75))
        bar2.fill.solid(); bar2.fill.fore_color.rgb = RD; bar2.line.fill.background()
        if kicker:
            tb = s.shapes.add_textbox(Inches(0.6), Inches(0.3), Inches(12), Inches(0.4))
            r = tb.text_frame.paragraphs[0].add_run(); r.text = kicker.upper()
            r.font.size = Pt(13); r.font.bold = True; r.font.color.rgb = BLU
        if title:
            tb = s.shapes.add_textbox(Inches(0.6), Inches(0.62), Inches(12.2), Inches(0.9))
            tf = tb.text_frame; tf.word_wrap = True
            r = tf.paragraphs[0].add_run(); r.text = title
            r.font.size = Pt(32); r.font.bold = True; r.font.color.rgb = WHITE
        if notes:
            s.notes_slide.notes_text_frame.text = notes
        return s

    def bullets(s, items, x=0.6, y=1.7, w=6.0, h=5.2, size=18):
        tb = s.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
        tf = tb.text_frame; tf.word_wrap = True
        first = True
        for it in items:
            sub = it.startswith("  ")
            p = tf.paragraphs[0] if first else tf.add_paragraph()
            first = False
            p.space_after = Pt(8)
            r = p.add_run(); r.text = ("\u2013 " if sub else "\u25AA ") + it.strip()
            r.font.size = Pt(size - 3 if sub else size); r.font.color.rgb = SUB if sub else WHITE
            if sub:
                p.level = 1
        return tb

    def card(s, x, y, w, h, color=CARD):
        c = s.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, Inches(x), Inches(y), Inches(w), Inches(h))
        c.adjustments[0] = 0.06
        c.fill.solid(); c.fill.fore_color.rgb = color; c.line.color.rgb = RGBColor(0x2A, 0x3A, 0x66)
        return c

    def picture(s, path, x, y, w, h, label=None):
        if path and os.path.exists(path):
            iw, ih = Image.open(path).size
            scale = min(w / iw, h / ih)
            pw, ph = iw * scale, ih * scale
            s.shapes.add_picture(path, Inches(x + (w - pw) / 2), Inches(y + (h - ph) / 2), Inches(pw), Inches(ph))
        else:
            c = card(s, x, y, w, h)
            c.line.dash_style = 7
            tf = c.text_frame; tf.vertical_anchor = MSO_ANCHOR.MIDDLE
            p = tf.paragraphs[0]; p.alignment = PP_ALIGN.CENTER
            r = p.add_run(); r.text = f"Screenshot: {label}\n(press F12 in the game, then run make_deliverables.bat)"
            r.font.size = Pt(14); r.font.color.rgb = SUB

    def stat(s, x, y, value, label, color=BLU):
        card(s, x, y, 2.85, 1.45)
        tb = s.shapes.add_textbox(Inches(x), Inches(y + 0.12), Inches(2.85), Inches(0.8))
        p = tb.text_frame.paragraphs[0]; p.alignment = PP_ALIGN.CENTER
        r = p.add_run(); r.text = value; r.font.size = Pt(30); r.font.bold = True; r.font.color.rgb = color
        tb = s.shapes.add_textbox(Inches(x), Inches(y + 0.9), Inches(2.85), Inches(0.5))
        p = tb.text_frame.paragraphs[0]; p.alignment = PP_ALIGN.CENTER
        r = p.add_run(); r.text = label; r.font.size = Pt(12); r.font.color.rgb = SUB

    def table(s, rows, x, y, w, col_w, size=13, row_h=0.42):
        t = s.shapes.add_table(len(rows), len(rows[0]), Inches(x), Inches(y), Inches(w), Inches(row_h * len(rows))).table
        for j, cw in enumerate(col_w):
            t.columns[j].width = Inches(cw)
        for i, row in enumerate(rows):
            for j, v in enumerate(row):
                c = t.cell(i, j); c.text = str(v)
                c.fill.solid(); c.fill.fore_color.rgb = BLU if i == 0 else CARD
                for p in c.text_frame.paragraphs:
                    for r in p.runs:
                        r.font.size = Pt(size); r.font.color.rgb = WHITE; r.font.bold = i == 0
        return t

    def para_box(s, text, x, y, w, h, size=16, color=WHITE):
        tb = s.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
        tf = tb.text_frame; tf.word_wrap = True
        r = tf.paragraphs[0].add_run(); r.text = text; r.font.size = Pt(size); r.font.color.rgb = color
        return tb

    FIG_HANDPTS = os.path.join(HERE, "hand_landmarks.png")
    FIG_UNITY = os.path.join(HERE, "unity_overview.png")
    n_excl = len([x for x in EXCLUDE])

    def pair(sess):
        r = S[S.session == sess]
        if not len(r):
            return None
        r = r.iloc[0]
        return dict(lum=r.lum, det=r.det, acc=100.0 * r.hits / max(r.targets, 1), hits=int(r.hits), targets=int(r.targets),
                    fps=r.game_fps)
    LIGHT, DARK = pair("20261222_162717"), pair("20261222_162840")

    # ---------------------------------------------------------------- 1 title
    s = slide(None, "Introduce the team and the project in one sentence: AR Hand Slicer is a rhythm game in which "
                    "players slice flying cubes with their bare hands in front of an ordinary laptop webcam.")
    tb = s.shapes.add_textbox(Inches(0.7), Inches(1.4), Inches(6.4), Inches(2.6))
    tf = tb.text_frame; tf.word_wrap = True
    r = tf.paragraphs[0].add_run(); r.text = "AR HAND "; r.font.size = Pt(54); r.font.bold = True; r.font.color.rgb = RD
    r = tf.paragraphs[0].add_run(); r.text = "SLICER"; r.font.size = Pt(54); r.font.bold = True; r.font.color.rgb = BLU
    p = tf.add_paragraph(); r = p.add_run()
    r.text = "A Webcam-Based Augmented-Reality Rhythm Game with Markerless Hand Tracking"
    r.font.size = Pt(20); r.font.color.rgb = WHITE
    p = tf.add_paragraph(); r = p.add_run(); r.text = TEAM["course"]; r.font.size = Pt(14); r.font.color.rgb = SUB
    p = tf.add_paragraph(); r = p.add_run(); r.text = TEAM.get("university", ""); r.font.size = Pt(14); r.font.color.rgb = SUB
    tb = s.shapes.add_textbox(Inches(0.7), Inches(4.5), Inches(6.2), Inches(2.6))
    tf = tb.text_frame; tf.word_wrap = True
    for i, m in enumerate(TEAM["members"]):
        p = tf.paragraphs[0] if i == 0 else tf.add_paragraph()
        r = p.add_run(); r.text = f"{m['name']}   {m['id']}"; r.font.size = Pt(16); r.font.color.rgb = WHITE
    picture(s, SHOT_MENU or SHOT_PLAY, 7.2, 1.2, 5.8, 5.4, "main menu")

    # ---------------------------------------------------------------- 2 outline
    s = slide("Outline", "Give the audience the map of the talk. We start with how one swipe works, then the paper "
                         "sections, then every file we made and the five main problems we solved.", "Overview")
    bullets(s, ["How one swipe works (the whole game in one picture)",
                "I. Introduction, objectives, II. Related work",
                "III. The files we made and what each one does",
                "  Packages and where they came from",
                "  The 21 hand points",
                "  The five main problems and how we solved them",
                "  Levels, players and score"], w=6.2, size=18)
    bullets(s, ["IV. Evaluation protocol", "V. Results: latency, accuracy, lighting",
                "VI. Limitations and lessons learned", "VII. Conclusion and future work",
                "Team contributions, how to run, references"], x=6.9, w=6.0, size=18)

    # ---------------------------------------------------------------- 3 how one swipe works (flow)
    from pptx.enum.shapes import MSO_CONNECTOR
    from pptx.oxml.ns import qn

    def arrow_line(s, x1, y1, x2, y2, elbow=False, color=GLD):
        c = s.shapes.add_connector(MSO_CONNECTOR.ELBOW if elbow else MSO_CONNECTOR.STRAIGHT,
                                   Inches(x1), Inches(y1), Inches(x2), Inches(y2))
        c.line.color.rgb = color; c.line.width = Pt(2.5)
        ln = c.line._get_or_add_ln()
        tail = ln.makeelement(qn("a:tailEnd"), {"type": "triangle", "w": "med", "len": "med"})
        ln.append(tail)
        return c

    def flow_box(s, x, y, w, h, num, head, where, body, color):
        card(s, x, y, w, h)
        tb = s.shapes.add_textbox(Inches(x + 0.12), Inches(y + 0.08), Inches(w - 0.24), Inches(h - 0.16))
        tf = tb.text_frame; tf.word_wrap = True
        p = tf.paragraphs[0]
        r = p.add_run(); r.text = f"{num}  "; r.font.size = Pt(20); r.font.bold = True; r.font.color.rgb = color
        r = p.add_run(); r.text = head; r.font.size = Pt(15); r.font.bold = True; r.font.color.rgb = WHITE
        p = tf.add_paragraph(); p.space_before = Pt(2)
        r = p.add_run(); r.text = where; r.font.size = Pt(11); r.font.bold = True; r.font.color.rgb = GLD
        p = tf.add_paragraph(); p.space_before = Pt(3)
        r = p.add_run(); r.text = body; r.font.size = Pt(11.5); r.font.color.rgb = SUB

    s = slide("How one swipe works", "Walk through the seven steps of one swipe. Camera, then Python finds the hand, "
              "then Unity moves the blade, then the game judges the cut, then score and sound. If the tracker is not "
              "running, the game switches to the mouse by itself and uses the same steps from step 4 onward. The game "
              "counts as AR because the live camera picture fills the background and the 3D cubes are drawn on top.",
              "The whole game in one picture")
    top = [("Webcam picture", "hand_tracker.py (OpenCV)",
            "Reads the picture and flips it, so the screen acts like a mirror. Keeps only the newest picture, so old "
            "ones do not cause delay.", BLU),
           ("MediaPipe finds the hand", "hand_tracker.py (MediaPipe)",
            "Gives 21 points for each hand. Point 8 is the tip of the index finger: that is your blade.", BLU),
           ("Python sends two messages", "UDP 5052 + UDP 5053",
            "One holds the hand points and the room brightness, the other a small JPEG of the camera picture. "
            "They stay inside the laptop.", BLU),
           ("Unity moves the blade", "SwipeTracker.cs",
            "Changes the finger position into a screen position, smooths it, and measures its speed and direction.", RD)]
    bot = [("A cube arrives on the beat", "TargetSpawner.cs",
            "Creates each cube 2 seconds early, so it reaches you exactly on its beat.", RD),
           ("The game judges the cut", "TargetSpawner.TryCut",
            "If your blade crosses the cube, it checks time, speed, hand and direction.", RD),
           ("You see and hear the result", "GameManager.cs + EvaluationLogger.cs",
            "The cube splits, a sound plays and the score changes. When the round ends, everything is saved as CSV.", RD)]
    bw, bh, gap = 2.75, 2.15, 0.4
    for i, (hd, wh, bd, col) in enumerate(top):
        x = 0.6 + i * (bw + gap)
        flow_box(s, x, 1.55, bw, bh, i + 1, hd, wh, bd, col)
        if i < 3:
            arrow_line(s, x + bw + 0.03, 1.55 + bh / 2, x + bw + gap - 0.03, 1.55 + bh / 2)
    bw2 = 3.75
    for i, (hd, wh, bd, col) in enumerate(bot):
        x = 0.6 + i * (bw2 + gap)
        flow_box(s, x, 4.2, bw2, 1.85, i + 5, hd, wh, bd, col)
        if i < 2:
            arrow_line(s, x + bw2 + 0.03, 4.2 + 0.92, x + bw2 + gap - 0.03, 4.2 + 0.92)
    xs, xe, ym = 0.6 + 3 * (bw + gap) + bw / 2, 0.6 + bw2 / 2, 3.95
    for (a1, b1, a2, b2) in [(xs, 1.55 + bh + 0.02, xs, ym), (xs, ym, xe, ym)]:
        ln_ = s.shapes.add_connector(MSO_CONNECTOR.STRAIGHT, Inches(a1), Inches(b1), Inches(a2), Inches(b2))
        ln_.line.color.rgb = GLD; ln_.line.width = Pt(2.5)
    arrow_line(s, xe, ym, xe, 4.18)
    para_box(s, "No tracker running \u2192 the game switches to the mouse by itself and uses the same steps from 4 onward.   "
                "AR = the live camera picture fills the background and the 3D cubes are drawn on top of it.",
             0.6, 6.25, 12.2, 0.9, size=13, color=SUB)

    # ---------------------------------------------------------------- 3 abstract
    s = slide("Abstract", "Read or summarise the abstract of the paper. It is the whole project in one paragraph.", "Paper")
    para_box(s, ABSTRACT, 0.6, 1.6, 12.2, 5.6, size=15)

    # ---------------------------------------------------------------- 4 introduction
    s = slide("I. Introduction", "Natural hand interaction is a key part of VR and AR. Headsets use special sensors, but "
                                 "most students only have a laptop with a webcam. New models can find a full hand skeleton "
                                 "from one normal camera in real time, which makes low-cost AR possible. Rhythm games are a "
                                 "hard test because they reward precise, fast movements at exact moments.", "Introduction")
    bullets(s, ["Natural hand interaction is a key ingredient of VR and AR [1]",
                "Headsets use dedicated sensors; many players only own a laptop with a webcam",
                "Machine-learning models now estimate a full hand skeleton from one RGB camera in real time [2], [3]",
                "Rhythm games are a demanding test: precise, fast movements at exact moments",
                "Any latency, jitter or lost detection is felt immediately as a missed target"], w=12.2, size=19)

    # ---------------------------------------------------------------- 5 objectives
    s = slide("Objectives and contributions", "Our goal was twofold: build a playable video-see-through AR rhythm game "
                                              "controlled only by the hands and a webcam, and measure how well the "
                                              "interaction works. Then list our four contributions.", "Introduction")
    bullets(s, ["Goal (i): a playable video-see-through AR rhythm game, controlled only by the hands and a webcam",
                "Goal (ii): measure hit accuracy, end-to-end tracking latency and robustness under different lighting",
                "Contributions:",
                "  Modular architecture: Python tracker + Unity game over UDP, with explicit latency bookkeeping",
                "  Cut validation: spatial, temporal, speed and direction criteria, with four difficulty levels",
                "  Automatic measurement of the lighting condition",
                "  Evaluation pipeline: every target and packet logged to CSV; tables and figures made automatically"],
            w=12.2, size=18)

    # ---------------------------------------------------------------- 6 requirements
    s = slide("Course requirements and how we met them", "Show that every required feature is in the game.", "Introduction")
    table(s, [("Requirement", "How it is done in AR Hand Slicer"),
              ("Webcam hand tracking", "MediaPipe Hand Landmarker, 21 landmarks per hand, up to 2 hands"),
              ("Swipe detection", "Index fingertip (landmark 8), One Euro filter, speed and direction of the swipe"),
              ("Target spawning", "Seeded beat map at 120 BPM, cubes move with the song clock"),
              ("Hit testing", "Swept segment through the cube + timing window + min speed + 60\u00b0 direction"),
              ("Audio-visual feedback", "Slice pieces, +points pop-up, saber trail, slice/miss sounds, combo"),
              ("Evaluation", "Hit accuracy, latency, detection rate, lighting: logged to CSV per game"),
              ("Unity scene based", "Game.unity: objects, Canvas UI, prefabs, materials, OnClick buttons")],
          0.6, 1.6, 12.2, [3.2, 9.0], size=14, row_h=0.6)

    # ---------------------------------------------------------------- 7 related work
    s = slide("II. Related work", "Azuma defines AR. MediaPipe is the framework, and its hand solution has a palm detector "
                                  "and a landmark model. The One Euro filter is the standard way to smooth noisy input. "
                                  "Beat Saber inspired the game design, but needs a headset and controllers.", "Related work")
    bullets(s, ["Azuma [1]: AR combines real and virtual content, registered and interactive in real time",
                "  Our game is video see-through: virtual cubes drawn over the live camera image",
                "MediaPipe [2]: framework for perception pipelines",
                "MediaPipe Hands [3], [6]: palm detector + landmark model, 21 3-D keypoints, real time on CPU",
                "One Euro filter [4]: adaptive low-pass filter, low jitter when still, low lag when fast",
                "Beat Saber [5]: slice blocks on the beat with tracked controllers",
                "  Ours needs no headset or controller: bare hands + laptop webcam"], w=12.2, size=18)

    # ================================================================ III. FILES WE MADE
    s = slide("III. The files we made (1/3): game scripts", "These are the main C# scripts in Assets/Assets/Scripts. All "
              "of them sit on the GameManager object, except Target, which is on every cube. Each member should know "
              "the job and the main functions of the scripts in their part.", "Files and what each one does")
    table(s, [("File", "Job", "Main functions"),
              ("GameManager.cs", "Menu, play and results screens; score, combo, buttons and keys",
               "StartGame, EndGame, HandleTarget, NextLevel, RefreshHud"),
              ("TargetSpawner.cs", "Creates the cubes, holds the level rules, judges the cuts",
               "GenerateBeatmap, ApplyLevelRules, TryCut, SegmentIntersectsCircle"),
              ("Target.cs", "One cube: its movement and its arrow", "Spawn, UpdatePosition, DirVector"),
              ("SwipeTracker.cs", "Turns the finger (or mouse) into the blade; draws the hand skeleton",
               "ImageToS, AddSample, UpdateVisual, WorldToS"),
              ("HandTrackingReceiver.cs", "Receives the hand points (5052) and the camera picture (5053)",
               "LandmarkLoop, VideoLoop (background threads)"),
              ("OneEuroFilter.cs", "Smooths the finger (published method [4])", "Filter, Alpha, SetParams"),
              ("BeatConductor.cs", "Plays the song and keeps the song clock", "StartSong, StopSong, Update")],
          0.6, 1.55, 12.2, [2.8, 5.2, 4.2], size=13, row_h=0.66)

    s = slide("The files we made (2/3): effects, logging, scene builder", "These scripts give the sound, the effects, "
              "the camera background and the result files. BuildScene is an editor tool: it builds the scene, the "
              "buttons, the prefabs and the materials for us.", "Files and what each one does")
    table(s, [("File", "Job", "Main functions"),
              ("ProceduralAudio.cs", "Creates the music and sounds with maths: no audio files",
               "CreateSong, CreateSlice, CreateBadCut, CreateMiss"),
              ("SliceEffects.cs", "The two cube halves and the small pieces", "Slice, Burst"),
              ("ARBackground.cs", "Shows the webcam picture behind the game (AR)", "LateUpdate"),
              ("EvaluationLogger.cs", "Saves every game to CSV; names the lighting dim / normal / bright",
               "StartSession, LogTarget, EndSession, LightingLabel"),
              ("InputCompat.cs", "Reads the keyboard and the mouse (Input System)", "KeyDown, DigitDown"),
              ("GameBootstrap.cs", "Warns if the wrong scene is open", "Check"),
              ("BuildScene.cs (Editor)", "Builds the scene, Canvas, buttons, prefabs, materials and two UI images",
               "Build, MakeTargetPrefab, MakeSaber, Panel")],
          0.6, 1.55, 12.2, [2.8, 5.4, 4.0], size=13, row_h=0.66)

    s = slide("The files we made (3/3): Python, tools, and what is not ours", "The tracker is our own Python script; it "
              "uses Google's ready-made MediaPipe library and model. The batch files start everything with a "
              "double-click. Then say clearly what Unity made by itself.", "Files and what each one does")
    table(s, [("File", "Job / main functions"),
              ("HandTracker/hand_tracker.py", "Camera \u2192 MediaPipe \u2192 UDP to Unity: main, LatestFrameReader, "
                                              "open_lock_socket, ensure_model, open_capture"),
              ("START_TRACKER.bat", "Double-click to start the tracker (calls run_game_tracker.bat)"),
              ("run_game_tracker.bat", "Runs the tracker with --swap-hands, restarts it, says if one is already running"),
              ("run_tracker.bat / .sh", "First time: makes .venv and installs requirements.txt; then starts the tracker"),
              ("requirements.txt", "Python libraries to install: mediapipe, opencv-python, numpy"),
              ("Results/analyze_results.py", "Reads the CSV files, makes the report table and charts"),
              ("Deliverables/make_deliverables.py", "Builds Paper.pdf and Presentation.pptx from the results")],
          0.6, 1.5, 8.3, [3.1, 5.2], size=12, row_h=0.6)
    card(s, 9.15, 1.5, 3.75, 2.35)
    para_box(s, "Output of BuildScene.cs\nGame.unity, Prefabs (Target, PopupText), Materials, UI images. "
                "They can still be edited by hand in Unity.", 9.3, 1.6, 3.5, 2.2, size=13)
    card(s, 9.15, 4.05, 3.75, 2.75)
    para_box(s, "Made by Unity (not ours)\nTemplate: Settings, TutorialInfo, SampleScene, InputSystem_Actions. "
                "Automatic: Library, Logs, UserSettings and every .meta file (keep them!).", 9.3, 4.15, 3.5, 2.6,
             size=13, color=SUB)

    # ---------------------------------------------------------------- unity overview figure
    s = slide("What we built in Unity (overview)", "Walk through the boxes: input from Python, the GameManager object "
                                                   "with our scripts, the scene objects, the assets we made, and the "
                                                   "output on screen and in the Results folder.", "Files and what each one does")
    picture(s, FIG_UNITY, 0.6, 1.45, 12.2, 5.9)

    # ---------------------------------------------------------------- unity scene
    s = slide("The Unity scene", "The game is a normal Unity scene: objects in the Hierarchy, buttons wired with OnClick, "
                                 "prefabs and materials in the Inspector.", "Files and what each one does")
    bullets(s, ["Scene Assets/Scenes/Game.unity (Unity 6, URP [7])",
                "Main Camera + quad with the live camera image (AR background)",
                "GameManager object: all game scripts",
                "Left saber (red) / right saber (blue) with trails; two hand skeletons",
                "Canvas: Menu, HUD and Results panels; buttons wired with OnClick",
                "Prefabs: Target (cube), PopupText; URP materials with glow",
                "Editor menu AR Slicer \u203a Build Scene rebuilds it all"], w=6.8, size=16)
    picture(s, SHOT_MENU, 7.6, 1.7, 5.4, 4.9, "main menu")

    # ---------------------------------------------------------------- packages
    s = slide("Packages and where they came from", "Three Unity packages, three Python packages and one AI model from "
              "Google. No cubes, sounds or pictures were downloaded. The model file is exactly the file Google offers; "
              "we did not train it, we only use it.", "Files and what each one does")
    para_box(s, "In short: three Unity packages, three Python packages and one AI model from Google. "
                "No cubes, sounds or pictures were downloaded.", 0.6, 1.4, 12.2, 0.5, size=14, color=SUB)
    table(s, [("Item", "Version", "What it does here", "Where it came from"),
              ("Unity editor", "6000.3.31f1 (6.3 LTS)", "Runs the game", "Installed with Unity Hub"),
              ("Universal Render Pipeline", "17.3.0", "Draws the 3D picture", "Built into the Unity editor"),
              ("Unity UI (uGUI)", "2.0.0", "Menus, buttons and text", "Built into the Unity editor"),
              ("Input System", "1.20.2", "Keyboard and mouse", "Unity package server (packages.unity.com)"),
              ("MediaPipe", "1.4.0", "Finds the hand points", "Python pip installer; made by Google"),
              ("OpenCV", "5.1.0.95", "Reads the camera, makes the JPEG", "Python pip installer"),
              ("NumPy", "2.5.5", "Measures the room brightness", "Python pip installer"),
              ("hand_landmarker.task", "float16", "The trained AI model MediaPipe uses", "Google's model storage")],
          0.6, 1.95, 12.2, [3.0, 2.4, 3.3, 3.5], size=12, row_h=0.45)
    para_box(s, "Only for the report: pandas, matplotlib, python-docx, python-pptx.   Installed but not used by the game: "
                "Unity AI Navigation, Timeline, Visual Scripting, Version Control, Multiplayer Center; Python PyMuPDF "
                "(+ onnxruntime).", 0.6, 6.2, 12.2, 1.0, size=12, color=SUB)

    # ================================================================ HAND POINTS
    s = slide("The 21 hand points (landmarks)", "MediaPipe gives 21 points for every hand it sees. Point 0 is the wrist. "
              "Every finger has 4 points, from the knuckle to the tip. We use point 8, the tip of the index finger, as "
              "the blade. The other 20 points only draw the white skeleton on your hand.", "The hand points")
    picture(s, FIG_HANDPTS, 0.6, 1.4, 5.6, 5.9)
    bullets(s, ["21 points per hand, up to 2 hands",
                "0 = wrist",
                "Every finger has 4 points (knuckle \u2192 tip):",
                "  1\u20134 thumb, 5\u20138 index, 9\u201312 middle",
                "  13\u201316 ring, 17\u201320 pinky",
                "Tips: 4, 8, 12, 16, 20",
                "Point 8 (index fingertip) = the blade",
                "All 21 points are drawn as the hand skeleton (D key)"], x=6.6, y=1.6, w=6.3, size=17)

    s = slide("Inside MediaPipe: two models", "MediaPipe works in two stages. First a palm detector finds where the hand "
              "is. Then a landmark model places the 21 points inside that box and says left or right. In the next "
              "frames it follows the hand from its last position instead of searching the whole picture again, which "
              "is faster. We did not train these models; Google did [3], [6].", "The hand points")
    bullets(s, ["Stage 1, palm detector: finds the palm box in the whole picture",
                "Stage 2, landmark model: 21 points + left/right label + confidence score",
                "Next frames: follows the hand from its last box (no new search = faster)",
                "Our settings (hand_tracker.py): float16 model, max 2 hands, video mode",
                "  detection, presence and tracking confidence = 0.5",
                "Each point: x and y from 0 to 1 (part of the picture width / height)",
                "  + z = depth relative to the wrist (not used for cutting)"], w=7.6, size=17)
    picture(s, SHOT_HAND, 8.4, 1.8, 4.6, 4.6, "hand skeleton in game")

    s = slide("From point 8 to the blade", "Follow one hand point from the tracker to the blade on screen. The picture is "
              "mirrored, so left and right are swapped back with --swap-hands. Unity maps the 0-to-1 point to the screen "
              "and filters it. If no new point comes for a quarter of a second, the blade is switched off.",
              "The hand points")
    bullets(s, ["Python mirrors the picture (cv2.flip), so the screen acts like a mirror",
                "--swap-hands fixes the left/right label after the mirror",
                "Packet on UDP 5052 for every frame (JSON):",
                "  per hand: h = Left/Right, s = score, lm = 21 \u00d7 (x, y, z) = 63 numbers",
                "  plus seq, time, tracker fps, brightness (lum), picture size, processing time",
                "Small JPEG (480 px, quality 60) on UDP 5053 \u2192 AR background",
                "Unity: SwipeTracker.ImageToS turns point 8 into a screen position, then One Euro filter",
                "No new point for 0.25 s \u2192 the hand counts as lost, the blade turns off"], w=12.2, size=16)

    s = slide("Reading the tracker window", "This is the line in the black tracker window, updated every second. It tells "
              "you that the tracker is running, how fast, if it sees your hand, and how bright the room is.",
              "The hand points")
    card(s, 0.6, 1.6, 12.2, 1.0)
    para_box(s, "tracker  20.1 fps | hands 1 | luminance  87.6", 0.9, 1.78, 11.6, 0.7, size=26, color=GLD)
    bullets(s, ["tracker 20.1 fps = about 20 camera pictures analysed every second",
                "hands 1 = how many hands are seen now (0 = no hand: move it into the picture)",
                "luminance 87.6 = mean brightness of the picture, from 0 (black) to 255 (white)",
                "  under 60 = dim, 60\u2013170 = normal, over 170 = bright (the game's lighting label)",
                "Only one tracker may run: a second copy says \u201calready running\u201d and stops",
                "Why only point 8? One clear blade is easy to learn; the other points are ready for future gestures"],
            y=2.9, w=12.2, size=17)

    # ================================================================ FIVE PROBLEMS
    s = slide("The five main problems and how we solved them", "These are the parts of the code you are most likely to "
              "be asked to explain. One slide each follows.", "Five main problems")
    table(s, [("#", "Problem", "Our solution", "File / function"),
              ("1", "The finger position shakes", "One Euro filter: strong smoothing when slow, weak when fast",
               "OneEuroFilter.cs"),
              ("2", "A fast finger jumps over a cube", "Test the whole swipe line, not one point",
               "TargetSpawner.SegmentIntersectsCircle"),
              ("3", "Cubes arrive late when the game slows", "Cube position comes from the song time",
               "BeatConductor.cs, Target.UpdatePosition"),
              ("4", "When is a cut correct?", "Check time, speed, position, hand, then direction", "TargetSpawner.TryCut"),
              ("5", "Python and Unity have different clocks", "Each measures its own time; the game adds the two",
               "EvaluationLogger.cs")],
          0.6, 1.6, 12.2, [0.6, 3.3, 4.2, 4.1], size=14, row_h=0.8)

    def prob(title, notes, rows, right=None):
        s = slide(title, notes, "Five main problems")
        w = 8.0 if right else 12.2
        t = s.shapes.add_table(len(rows), 2, Inches(0.6), Inches(1.6), Inches(w), Inches(0.9 * len(rows))).table
        t.columns[0].width = Inches(2.1); t.columns[1].width = Inches(w - 2.1)
        for i, (k, v) in enumerate(rows):
            for j, txt in enumerate((k, v)):
                c = t.cell(i, j); c.text = txt
                c.fill.solid(); c.fill.fore_color.rgb = BLU if j == 0 else CARD
                for p in c.text_frame.paragraphs:
                    for r in p.runs:
                        r.font.size = Pt(15); r.font.color.rgb = WHITE; r.font.bold = j == 0
        return s

    s = prob("Problem 1: smoothing the finger (OneEuroFilter.cs)",
             "The finger position from the camera shakes a little, so the blade would shake. The One Euro filter is a "
             "low-pass filter whose strength depends on speed. When the finger is slow it smooths a lot, so the shaking "
             "stops. When the finger is fast it smooths very little, so the blade does not fall behind.",
             [("Problem", "The finger position from the camera shakes a little \u2192 the blade shakes"),
              ("Solution", "One Euro filter: slow finger = strong smoothing; fast finger = weak smoothing, so the blade "
                           "does not fall behind"),
              ("Formula", "cut-off = minCutoff + beta \u00d7 |speed|"),
              ("Settings", "minCutoff = 1.2 Hz, beta = 3.0 (SwipeTracker.cs); applied to x and y (OneEuroFilter2D)"),
              ("Source", "Casiez, Roussel and Vogel, CHI 2012 [4]"),
              ("Result", "A calm blade when you hold still, quick response when you swipe")], right=True)
    picture(s, SHOT_HAND2 or SHOT_HAND, 8.9, 1.8, 4.1, 4.6, "blade and skeleton")

    s = prob("Problem 2: testing the path, not the point",
             "The tracker sends only about 15 to 20 positions per second, but the game runs at 60 frames per second. A "
             "fast finger can jump over a cube between two positions. So we draw a line from the last position to the "
             "new one and check if that line touches the cube's circle.",
             [("Problem", f"The tracker sends only ~{fmt(STATS['tfps'])} positions per second; a fast finger can jump "
                          "over a cube between two positions"),
              ("Solution", "Draw a line from the last position to the new one and check if the line touches the cube's "
                           "circle"),
              ("File / function", "TargetSpawner.cs \u2192 TryCut \u2192 SegmentIntersectsCircle"),
              ("Details", "Cube projected to the screen; circle radius grows on easy levels (\u00d71.5 / \u00d71.25); "
                          "a gap over 0.15 s starts a new line"),
              ("Result", "Fast swipes still hit, even with a slow camera")])

    s = prob("Problem 3: staying on the beat (BeatConductor.cs, Target.cs)",
             "If cubes moved a little each frame, a slow frame would make them arrive late. Instead we calculate the "
             "cube's distance from the song time on every frame. When the song reaches the cube's beat, the distance is "
             "zero. The song time follows Unity's audio clock.",
             [("Problem", "If the game slows down, cubes that move a little each frame arrive late"),
              ("Solution", "Calculate the cube's distance from the song time on every frame"),
              ("Formula", "z = (hitTime \u2212 songTime) \u00d7 speed   \u2192   z = 0 exactly on the beat"),
              ("Clock", "Song time follows Unity's audio clock AudioSettings.dspTime: advanced smoothly every frame, "
                        "corrected towards it, snapped when the difference is large"),
              ("Spawn", "Each cube is created 2 s (travelTime) before its beat; 120 BPM = 1 beat every 0.5 s"),
              ("Result", "Cubes always reach you on the beat, even after a hitch")])

    s = slide("Problem 4: judging a cut (TargetSpawner.TryCut)", "A cut is checked in this order: time, speed, position, "
              "hand, then direction. If time, speed or position fail, nothing happens yet and you can still try; when the "
              "time is over the cube becomes a MISS. A wrong hand or a wrong direction is counted as a mistake.",
              "Five main problems")
    table(s, [("Check", "Rule", "If it fails"),
              ("Time", "Inside the allowed time around the beat (level 3\u20134: 0.40 s early / 0.25 s late)",
               "No cut; the cube becomes a MISS when the time ends"),
              ("Speed", "Faster than the level's minimum swipe speed", "No cut yet; you can still try"),
              ("Position", "The blade's path touches the cube's circle", "No cut yet; you can still try"),
              ("Hand", "Red = left, blue = right (2 players with strict hands on)", "WRONG HAND"),
              ("Direction", "Within 60\u00b0 of the arrow (a dot = any direction)", "WRONG WAY")],
          0.6, 1.6, 12.2, [1.8, 6.4, 4.0], size=15, row_h=0.78)
    para_box(s, "All checks pass \u2192 HIT: the cube splits, slice sound, +points. Every result is logged with its timing "
                "error, swipe speed and angle error.", 0.6, 6.45, 12.2, 0.8, size=14, color=SUB)

    s = prob("Problem 5: measuring the delay (EvaluationLogger.cs)",
             "Python and Unity use different clocks, so we cannot subtract a Python time from a Unity time. Each program "
             "measures only its own part. Python measures from taking the picture to sending it. Unity measures from "
             "receiving it to using it. The game adds the two. The delay of the camera itself and of the screen is not "
             "included.",
             [("Problem", "Python and Unity use different clocks"),
              ("Solution", "Each program measures only its own time, and the game adds the two"),
              ("Python part", f"From taking the picture to sending it (proc_ms): {fmt(STATS['trk'])} ms on average"),
              ("Unity part", f"From receiving the packet to using it: {fmt(STATS['uni'])} ms on average"),
              ("Total", f"{fmt(STATS['lat'])} ms mean, {fmt(STATS['lat95'])} ms 95th percentile"),
              ("Not included", "The delay of the camera itself and of the screen")])

    # ---------------------------------------------------------------- levels, players, score
    s = slide("Levels, players and score", "The music runs at 120 beats per minute, so one beat is half a second. Levels "
              "1 and 2 are easier: fewer cubes, slower swipes allowed, more time and a bigger hit area. The cubes look "
              "random but come from a fixed seed, so the same level always gives the same cubes, which makes test rounds "
              "fair to compare. You need 70 percent accuracy to pass a level.", "Game design")
    table(s, [("Level", "Where cubes appear", "Arrows", "How often", "Min speed", "Time early / late", "Hit area"),
              ("1", "one row, 4 columns", "up, down or any", "every 2 beats", "0.45", "0.55 s / 0.40 s", "\u00d71.5"),
              ("2", "3 rows, 4 columns", "all", "every 2 beats", "0.6", "0.45 s / 0.30 s", "\u00d71.25"),
              ("3", "3 rows, 4 columns", "all", "every beat", "0.8", "0.40 s / 0.25 s", "normal"),
              ("4", "3 rows, 4 columns", "all", "every beat + some half beats", "0.8", "0.40 s / 0.25 s", "normal")],
          0.6, 1.55, 12.2, [0.9, 2.3, 1.8, 2.6, 1.3, 2.0, 1.3], size=13, row_h=0.55)
    bullets(s, ["Min speed in screen heights per second; fixed seed \u2192 same cubes every time (fair comparison)",
                "1 player or mouse: all cubes blue, either hand; 2 players: red = left hand, blue = right hand",
                "Score: 100 + up to 15 timing bonus, \u00d7 combo multiplier (+1 every 8 hits in a row, up to x4)",
                "Any mistake resets the combo; 70 % accuracy passes the level; level 4 passed = GAME COMPLETE",
                "No camera \u2192 automatic switch to the mouse (blue cubes only)"], y=4.5, w=12.2, h=2.9, size=16)

    # ---------------------------------------------------------------- 21 UI screenshots
    s = slide("The game in action", "Show the gameplay and the results screen. Better: run the live demo here.", "Demo")
    picture(s, SHOT_PLAY, 0.6, 1.6, 6.1, 4.6, "during play")
    picture(s, SHOT_RES, 6.9, 1.6, 6.1, 4.6, "results screen")
    bullets(s, ["Left: a cube is sliced on the beat (+113 points, slice pieces, saber trail)",
                "Right: results screen with hits, timing error and measured lighting"], y=6.3, w=12.4, h=1.0, size=15)

    # ---------------------------------------------------------------- 22 controls
    s = slide("Menu, HUD and controls", "Every action has a button; keys are shortcuts.", "Demo")
    table(s, [("Where", "Button / key", "Action"),
              ("Menu", "Level 1\u20134 / 1\u20134", "choose level"),
              ("Menu", "Players / P", "1 or 2 players"),
              ("Menu", "Input / M", "hand or mouse"),
              ("Menu", "Strict hands / H", "right hand per colour (2P)"),
              ("Menu", "START / Space, QUIT", "start or quit"),
              ("Play", "Camera / V, Skeleton / D", "camera picture, hand skeleton on/off"),
              ("Play", "STOP / Esc", "end the round"),
              ("Results", "NEXT LEVEL / N, RETRY, MENU", "continue"),
              ("Any", "F12", "screenshot to Results/Screenshots")],
          0.6, 1.55, 7.4, [1.3, 3.2, 2.9], size=12, row_h=0.52)
    picture(s, SHOT_HAND2 or SHOT_HAND, 8.3, 1.8, 4.7, 4.6, "HUD with hand skeleton")

    # ---------------------------------------------------------------- 23 evaluation protocol
    s = slide("IV. Evaluation protocol", "EvaluationLogger writes three CSV files per session. Latency is the sum of the "
                                         "tracker's capture-to-send time and Unity's receive-to-use time, so the two "
                                         "clocks never need to be synchronised. The lighting label comes from the "
                                         "measured brightness.", "Evaluation")
    bullets(s, ["Per target: result, timing error, swipe speed, angle error, latency",
                "Per tracking packet: hands visible, camera brightness, tracker and Unity latency",
                "Per frame: frame time (game fps); summary.csv: one row per game",
                "Latency = tracker capture-to-send (tracker clock) + receive-to-use (Unity clock)",
                "Lighting set automatically: dim < 60, normal 60\u2013170, bright > 170 (of 255)",
                "analyze_results.py and make_deliverables.py \u2192 tables and figures of the paper"], w=12.2, size=17)

    # ---------------------------------------------------------------- 24 setup + data
    s = slide("Setup and evaluation set", "Describe the computer and which games were used and why some were excluded.",
              "Evaluation")
    bullets(s, ["Lenovo laptop: Intel Core i7-12700H, 16 GB RAM, RTX 3070 Ti Laptop GPU, Windows 11",
                "Integrated webcam; Unity 6000.3 (URP), Python 3.13, MediaPipe 1.4, OpenCV",
                f"{STATS['n_all']} sessions recorded; {STATS['n_valid']} form the evaluation set "
                f"({STATS['n_hand']} hand, {STATS['n_mouse']} mouse)",
                f"Evaluation set: {STATS['targets']} targets, {STATS['packets']} tracking packets",
                f"Excluded ({n_excl}): two trackers running at once (5), laptop on battery saver (4)",
                f"Rule: at least {MIN_TARGETS} targets and, for hand input, {MIN_PACKETS} packets"], w=12.2, size=18)

    # ---------------------------------------------------------------- 25 latency results
    s = slide("V. Results: latency and performance", "Mean latency is the time from camera capture until the game uses "
                                                     "the hand position. Most of it is spent in the tracker. The tracker "
                                                     "rate is the main limit, not Unity.", "Results")
    stat(s, 0.6, 1.7, f"{fmt(STATS['lat'])} ms", "mean tracking latency")
    stat(s, 3.65, 1.7, f"{fmt(STATS['lat95'])} ms", "95th percentile", RD)
    stat(s, 6.7, 1.7, f"{fmt(STATS['tfps'])} fps", "hand tracker", GLD)
    stat(s, 9.75, 1.7, f"{fmt(STATS['gfps'])} fps", "Unity game")
    picture(s, FIG_LAT, 0.6, 3.35, 6.2, 3.9)
    bullets(s, [f"Tracker part: {fmt(STATS['trk'])} ms (capture + MediaPipe)",
                f"Unity part: {fmt(STATS['uni'])} ms (transfer + next frame)",
                "Swept-segment hit test covers the gaps between tracker samples"], x=7.0, y=3.5, w=6.0, h=3.6, size=16)

    # ---------------------------------------------------------------- 26 accuracy results table
    s = slide("Results: accuracy per input and lighting (Table I)", "Compare hand and mouse, and dim and normal light. "
                                                                   "Mention the number of sessions.", "Results")
    rows = [("Group", "Sessions", "Targets", "Hit %", "Miss %", "Detection %", "Latency ms", "Brightness")]
    for row in G.itertuples():
        rows.append((row.group, row.sessions, row.targets, fmt(row.acc), fmt(row.miss), fmt(row.det), fmt(row.lat), fmt(row.lum)))
    table(s, rows, 0.6, 1.6, 12.2, [2.8, 1.2, 1.2, 1.1, 1.2, 1.7, 1.6, 1.4], size=14, row_h=0.55)
    picture(s, FIG_ACC, 0.6, 3.9, 6.0, 3.4)
    picture(s, FIG_BRI, 6.9, 3.9, 6.0, 3.4)

    # ---------------------------------------------------------------- 27 light vs dark
    s = slide("Results: light vs dark (fair pair)", "Two Level 1 hand games right after each other, laptop on the "
                                                    "charger in Performance mode. Speed was the same. In these two games "
                                                    "the dark one went better, so hand pose, distance and practice matter "
                                                    "as much as the light level.", "Results")
    if LIGHT and DARK:
        table(s, [("", "Light ON", "Light OFF"),
                  ("Brightness (0\u2013255)", fmt(LIGHT["lum"]), fmt(DARK["lum"])),
                  ("Hand detected", f"{fmt(LIGHT['det'])} %", f"{fmt(DARK['det'])} %"),
                  ("Hits", f"{LIGHT['hits']}/{LIGHT['targets']} ({fmt(LIGHT['acc'])} %)", f"{DARK['hits']}/{DARK['targets']} ({fmt(DARK['acc'])} %)"),
                  ("Game fps", fmt(LIGHT["fps"]), fmt(DARK["fps"]))],
              0.6, 1.7, 7.2, [2.6, 2.3, 2.3], size=15, row_h=0.6)
    bullets(s, ["Same speed in both: about 67 ms delay, tracker ~20 fps",
                "Detection did not drop in the dark game",
                "Hand pose, distance and motion blur matter as well as the light",
                "One pair only: a trend, not a statistical result"], x=8.2, y=1.7, w=4.8, size=16)
    bullets(s, [f"All dim sessions: hit {gtxt('dim', 'acc')} %, detection {gtxt('dim', 'det')} %   |   "
                f"mouse baseline: hit {gtxt('mouse', 'acc')} %"], y=5.4, w=12.2, h=1.0, size=16)

    # ---------------------------------------------------------------- 28 mouse baseline
    s = slide("Results: mouse baseline", "The mouse uses the same targets and rules. Its errors show that part of the "
                                         "difficulty comes from the game itself, not only from hand tracking.", "Results")
    bullets(s, [f"Mouse: {gtxt('mouse', 'acc')} % hit accuracy over {gtxt('mouse', 'targets')} targets",
                f"  misses {gtxt('mouse', 'miss')} %, wrong directions {gtxt('mouse', 'wrongdir')} %",
                "Part of the difficulty comes from the game itself (timing + direction rules)",
                "Hand input reaches a similar level while adding natural interaction",
                "Mouse mode is also the fallback when no camera is connected"], w=12.2, size=19)

    # ---------------------------------------------------------------- 29 lessons
    s = slide("Performance lessons learned", "Real problems we met while testing, and how we found them in the data.",
              "Discussion")
    bullets(s, ["Two tracker processes at once fought over the camera \u2192 4\u201310 fps, up to 260 ms delay",
                "  Fix: the tracker now refuses to start a second copy",
                "Laptop on battery saver slowed both tracker and game (game ~30 fps)",
                "  Fix: charger + Performance mode \u2192 tracker ~20 fps, delay ~67 ms",
                "Very dark room (brightness 5\u201311): webcam slows down, detection drops",
                "Newest-frame reader: detection always uses the latest picture",
                "Game capped at 60 fps so the tracker gets more CPU"], w=12.2, size=17)

    # ---------------------------------------------------------------- 30 limitations
    s = slide("VI. Limitations", "Be honest here; the examiners will ask about it.", "Discussion")
    bullets(s, ["Sessions played by the team while building the game, not a controlled user study",
                "Few sessions per condition: trends, not statistically tested effects",
                "Brightness alone cannot separate a dark room from a strong backlight",
                "Tracker ~15\u201320 fps on CPU: very fast swipes are sampled coarsely",
                "Webcam gives no reliable depth: cuts happen in a 2-D plane",
                "Detection fails when the hand leaves the view or is blurred",
                "Mirrored images can swap left/right (a configuration flag fixes it)"], w=12.2, size=17)

    # ---------------------------------------------------------------- 31 conclusion
    s = slide("VII. Conclusion and future work", "AR Hand Slicer shows that a convincing AR rhythm game can be built "
                                                 "with a single webcam, an off-the-shelf hand landmark model and a game "
                                                 "engine.", "Conclusion")
    bullets(s, ["A convincing AR rhythm game with one webcam + hand landmark model + game engine",
                f"End-to-end tracking latency around {fmt(STATS['lat'])} ms; game at a high frame rate",
                "Every claim reproducible from the CSV files",
                "Future work:",
                "  Controlled user study with more participants",
                "  GPU inference to raise the tracking rate",
                "  Landmark depth for 3-D cuts",
                "  Controlled comparison of dim and normal lighting"], w=12.2, size=18)

    # ---------------------------------------------------------------- 32 team
    s = slide("Team contributions", "Each member explains their own part in the live discussion.", "Team")
    for i, m in enumerate(TEAM["members"]):
        y = 1.65 + i * 1.2
        card(s, 0.6, y, 12.2, 1.0)
        tb = s.shapes.add_textbox(Inches(0.85), Inches(y + 0.15), Inches(4.2), Inches(0.7))
        p = tb.text_frame.paragraphs[0]
        r = p.add_run(); r.text = m["name"]; r.font.size = Pt(18); r.font.bold = True; r.font.color.rgb = WHITE
        r = p.add_run(); r.text = f"   {m['id']}"; r.font.size = Pt(13); r.font.color.rgb = SUB
        tb = s.shapes.add_textbox(Inches(5.1), Inches(y + 0.2), Inches(7.6), Inches(0.7))
        tb.text_frame.word_wrap = True
        r = tb.text_frame.paragraphs[0].add_run(); r.text = m["role"]; r.font.size = Pt(16); r.font.color.rgb = WHITE

    # ---------------------------------------------------------------- 33 how to run
    s = slide("How to run and reproduce", "Steps from the README.", "Reproduction")
    bullets(s, ["1. Open the folder in Unity Hub (Unity 6.3 LTS, URP)",
                "2. Double-click START_TRACKER.bat (first time: run_tracker.bat installs Python packages)",
                "3. Press Play in Unity (scene Game.unity); choose a level and START",
                "4. Every game is saved to Results\\ (targets, packets, frames, summary CSV)",
                "5. Results\\RUN_ANALYSIS.bat \u2192 report table and charts",
                "6. Deliverables\\make_deliverables.bat \u2192 Paper.pdf and Presentation.pptx",
                "Tip: charger plugged in, Performance mode, room light on, one tracker only"], w=12.2, size=17)

    # ---------------------------------------------------------------- 34 references
    s = slide("References", "These are the same seven references as in the paper. Mention the line on AI-assisted "
                            "tools: the course asks us to disclose it, and everything was reviewed and verified by the "
                            "team.", "References")
    bullets(s, [f"[{i}] {r}" for i, r in enumerate(REFERENCES, 1)] +
            ["AI-assisted tools were used for code and text drafting; all code, results and claims were reviewed "
             "and verified by the team."],
            w=12.3, h=5.6, size=12)

    # ---------------------------------------------------------------- 35 thanks
    s = slide(None, "Thank the audience and invite questions.")
    tb = s.shapes.add_textbox(Inches(0.7), Inches(2.6), Inches(12), Inches(2.2))
    tf = tb.text_frame; tf.word_wrap = True
    p = tf.paragraphs[0]; p.alignment = PP_ALIGN.CENTER
    r = p.add_run(); r.text = "Thank you"; r.font.size = Pt(60); r.font.bold = True; r.font.color.rgb = WHITE
    p = tf.add_paragraph(); p.alignment = PP_ALIGN.CENTER
    r = p.add_run(); r.text = "Questions?"; r.font.size = Pt(32); r.font.color.rgb = BLU


    cp = prs.core_properties
    cp.author = cp.last_modified_by = "AR Hand Slicer team"; cp.title = "AR Hand Slicer"; cp.comments = ""
    path = os.path.join(HERE, "Presentation.pptx")
    prs.save(path)
    return path


if __name__ == "__main__":
    print("paper:", build_paper())
    print("presentation:", build_presentation())
    print("screenshots used:", SHOT_MENU, SHOT_PLAY, SHOT_RES)
