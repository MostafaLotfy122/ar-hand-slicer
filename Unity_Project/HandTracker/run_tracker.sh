#!/usr/bin/env bash
# One-time setup + run of the hand tracker on macOS / Linux.
cd "$(dirname "$0")"
if [ ! -d .venv ]; then
  python3 -m venv .venv
  .venv/bin/python -m pip install --upgrade pip
  .venv/bin/python -m pip install -r requirements.txt
fi
.venv/bin/python hand_tracker.py "$@"
