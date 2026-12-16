@echo off
rem medagent: il lanciatore di MedAgent. Lo script vero e' ..\strumenti\medagent.ps1, fuori dal PATH:
rem se stesse qui accanto, PowerShell lo preferirebbe a questo file e la politica di esecuzione
rem predefinita di Windows lo bloccherebbe. Da qui parte con -ExecutionPolicy Bypass.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\strumenti\medagent.ps1" %*
