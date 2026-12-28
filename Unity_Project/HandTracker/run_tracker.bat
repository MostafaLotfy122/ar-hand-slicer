@echo off
REM One-time setup + run of the hand tracker on Windows.
cd /d %~dp0
if not exist .venv (
    py -3.12 -m venv .venv || python -m venv .venv
    .venv\Scripts\python -m pip install --upgrade pip
    .venv\Scripts\python -m pip install -r requirements.txt
)
.venv\Scripts\python hand_tracker.py --dshow %*
