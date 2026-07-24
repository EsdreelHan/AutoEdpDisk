@echo off
title AutoEdpDisk - ??U???????
echo AutoEdpDisk ????...
echo ????: %%TEMP%%\AutoEdpDisk.log
echo.
powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0AutoEdpDisk.ps1"
