@echo off
rem Starts the hand tracker (webcam) for the game. Close this window to turn the camera off.
cd /d "%~dp0HandTracker"
call "%~dp0HandTracker\run_game_tracker.bat"
