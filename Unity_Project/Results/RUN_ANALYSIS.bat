@echo off
rem Makes the comparison table and charts from all games in this folder.
cd /d %~dp0
"%~dp0..\HandTracker\.venv\Scripts\python.exe" analyze_results.py
echo.
echo Open fig_comparison.png and report_by_condition.csv in this folder.
pause
