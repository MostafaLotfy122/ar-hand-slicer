@echo off
rem Rebuilds Paper.pdf and Presentation.pptx from the results and screenshots.
cd /d %~dp0
"%~dp0..\HandTracker\.venv\Scripts\python.exe" make_deliverables.py || goto :err
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0docx_to_pdf.ps1" "%~dp0Paper.docx" "%~dp0Paper.pdf"
echo Done: Paper.pdf and Presentation.pptx are in this folder.
pause
exit /b
:err
echo Something went wrong.
pause
