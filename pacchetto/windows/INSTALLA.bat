@echo off
rem MedAgent: installazione di prova su Windows 10 e 11. Doppio clic, oppure: INSTALLA.bat 26b
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installa.ps1" %*
echo.
pause
