@echo off
rem Sonda di MedAgent: descrive una finestra (Millewin, Chrome...) senza modificarla. Doppio clic,
rem poi clic sulla finestra da esaminare. Con un paziente di prova: SONDA.bat -Chiaro
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0sonda.ps1" %*
echo.
pause
