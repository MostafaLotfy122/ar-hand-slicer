"""
Summarise the CSV logs written by the Unity game (EvaluationLogger) for the report.

    pip install pandas matplotlib
    python analyze_results.py            # reads the CSVs next to this script
    python analyze_results.py path/to/Results

The lighting condition (dim / normal / bright) is set automatically by the game from the
measured camera brightness, so a light-vs-dark comparison only needs one round in a lit room
and one round in a dark room (same level, hand input). Rounds played while the (now removed)
low-light boost was switched on are left out, so every number is from the plain camera picture.

Outputs (in the same folder):
    report_by_condition.csv   accuracy / timing / latency / detection per lighting condition and input
    fig_comparison.png        hit accuracy, hand detection rate and latency side by side per condition
    fig_accuracy_by_condition.png
    fig_latency_hist.png
    fig_timing_error_hist.png
"""
import glob
import os
import sys

import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

folder = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__))


def load(prefix):
    frames = []
    for path in sorted(glob.glob(os.path.join(folder, f"{prefix}_*.csv"))):
        name = os.path.basename(path)[len(prefix) + 1:-4]          # <date>_<time>_<condition>_<input>
        parts = name.split("_")
        df = pd.read_csv(path)
        df["session"] = "_".join(parts[:2])
        df["condition"] = parts[2] if len(parts) > 2 else ""
        df["input"] = parts[3] if len(parts) > 3 else ""
        frames.append(df)
    return pd.concat(frames, ignore_index=True) if frames else pd.DataFrame()


targets = load("targets")
packets = load("packets")
frames = load("frames")
if targets.empty:
    sys.exit(f"No targets_*.csv files in {folder}. Play a round in Unity first.")

# leave out games played while the old low-light boost was on (only some packets files have a "boost" column)
boosted = set()
if not packets.empty and "boost" in packets.columns:
    for sess, p in packets.groupby("session"):
        if p["boost"].fillna(0).mean() > 0.05:
            boosted.add(sess)
if boosted:
    print(f"Left out {len(boosted)} game(s) played with the old low-light boost: {sorted(boosted)}")
    targets = targets[~targets.session.isin(boosted)]
    packets = packets[~packets.session.isin(boosted)] if not packets.empty else packets
    frames = frames[~frames.session.isin(boosted)] if not frames.empty else frames

rows = []
for (cond, inp), t in targets.groupby(["condition", "input"]):
    sessions = set(t.session)
    p = packets[packets.session.isin(sessions)] if not packets.empty else pd.DataFrame()
    f = frames[frames.session.isin(sessions)] if not frames.empty else pd.DataFrame()
    cut = t[t.result != "Miss"]
    rows.append({
        "condition": cond, "input": inp, "sessions": t.session.nunique(), "targets": len(t),
        "hit_accuracy_%": 100 * (t.result == "Hit").mean(),
        "wrong_direction_%": 100 * (t.result == "WrongDirection").mean(),
        "wrong_hand_%": 100 * (t.result == "WrongHand").mean(),
        "miss_%": 100 * (t.result == "Miss").mean(),
        "mean_abs_timing_ms": cut.timing_error_ms.abs().mean(),
        "mean_angle_error_deg": t.angle_error_deg.mean(),
        "latency_mean_ms": p.total_latency_ms.mean() if not p.empty else float("nan"),
        "latency_p95_ms": p.total_latency_ms.quantile(0.95) if not p.empty else float("nan"),
        "detection_rate_%": 100 * (p.hands > 0).mean() if not p.empty else float("nan"),
        "mean_luminance": p.luminance.mean() if not p.empty else float("nan"),
        "tracker_fps": p.tracker_fps[p.tracker_fps > 0].mean() if not p.empty else float("nan"),
        "game_fps": 1000.0 / f.dt_ms.mean() if not f.empty else float("nan"),
    })
report = pd.DataFrame(rows).round(2)
report.to_csv(os.path.join(folder, "report_by_condition.csv"), index=False)
pd.set_option("display.width", 200)
print(report.to_string(index=False))

# side-by-side comparison (works with just 2 rounds: light vs dark)
lbl = report.condition + " / " + report.input
metrics = [("hit_accuracy_%", "Hit accuracy (%)", (0, 100)),
           ("detection_rate_%", "Hand detection rate (%)", (0, 100)),
           ("latency_mean_ms", "Mean tracking latency (ms)", None)]
fig, axes = plt.subplots(1, 3, figsize=(13, 4.2))
colors = ["#4a90e2" if c != "dim" else "#e94e77" for c in report.condition]
for ax, (col, title, ylim) in zip(axes, metrics):
    vals = report[col].fillna(0)
    bars = ax.bar(range(len(report)), vals, color=colors)
    ax.set_xticks(range(len(report)), lbl, rotation=25, ha="right", fontsize=8)
    ax.set_title(title)
    if ylim:
        ax.set_ylim(*ylim)
    for b_, v in zip(bars, report[col]):
        if pd.notna(v):
            ax.text(b_.get_x() + b_.get_width() / 2, b_.get_height(), f"{v:.0f}", ha="center", va="bottom", fontsize=8)
fig.suptitle("Lighting comparison (condition measured from camera brightness)")
plt.tight_layout()
fig.savefig(os.path.join(folder, "fig_comparison.png"), dpi=150)

# accuracy per condition
fig, ax = plt.subplots(figsize=(7, 4))
ax.bar(lbl, report["hit_accuracy_%"], color="#4a90e2")
ax.set_ylabel("Hit accuracy (%)"); ax.set_ylim(0, 100); ax.set_title("Hit accuracy by lighting condition / input")
plt.xticks(rotation=20); plt.tight_layout()
fig.savefig(os.path.join(folder, "fig_accuracy_by_condition.png"), dpi=150)

# latency histogram
if not packets.empty and packets.total_latency_ms.notna().any():
    fig, ax = plt.subplots(figsize=(7, 4))
    for cond, p in packets.groupby("condition"):
        ax.hist(p.total_latency_ms.dropna(), bins=40, alpha=0.6, label=cond)
    ax.set_xlabel("Tracking latency, capture -> game logic (ms)"); ax.set_ylabel("Packets"); ax.legend()
    ax.set_title("Tracking pipeline latency"); plt.tight_layout()
    fig.savefig(os.path.join(folder, "fig_latency_hist.png"), dpi=150)

# timing error histogram
cut = targets[targets.result != "Miss"]
if not cut.empty:
    fig, ax = plt.subplots(figsize=(7, 4))
    ax.hist(cut.timing_error_ms.dropna(), bins=30, color="#e94e77")
    ax.axvline(0, color="k", lw=1)
    ax.set_xlabel("Cut time - beat time (ms), negative = early"); ax.set_ylabel("Cuts")
    ax.set_title("Timing error of cuts"); plt.tight_layout()
    fig.savefig(os.path.join(folder, "fig_timing_error_hist.png"), dpi=150)

print(f"\nWrote report_by_condition.csv and figures to {folder}")
