@echo off
rem medagent: il lanciatore di MedAgent (medagent.ps1 accanto a questo file).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0medagent.ps1" %*
