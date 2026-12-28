@echo off
cd /d %~dp0
rem Restarts the tracker by itself if the camera drops a frame and it stops.
rem Close this window (or press Ctrl+C, then Y) to turn the camera off.
:start
.venv\Scripts\python hand_tracker.py --camera 0 --swap-hands
if errorlevel 3 goto busy
echo Tracker stopped - restarting in 2 seconds...
timeout /t 2 /nobreak >nul
goto start
:busy
echo.
echo The hand tracker is ALREADY running in another window. Use that one.
pause
