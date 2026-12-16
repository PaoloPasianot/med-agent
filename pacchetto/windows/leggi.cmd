@echo off
rem leggi FILE: il testo di un documento (txt, pdf, docx, odt). Lo usa il modello dalla shell di goose.
"%MEDAGENT_PY%" -I "%~dp0leggi.py" %*
