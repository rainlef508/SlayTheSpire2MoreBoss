@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0upload-workshop.ps1" %*
