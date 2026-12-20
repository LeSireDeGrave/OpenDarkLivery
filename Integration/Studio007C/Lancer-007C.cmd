@echo off
setlocal
set "ODL_007C_PROOF="
set "odl=E:\OpenDarkLivery\Development\qualification\Integration007C\art\bin\OpenDarkLivery.Candidate\Integration007C\net10.0"
if not exist "%odl%\Engine\resources\app\catalogue.json" exit /b 2
start "OpenDarkLivery 007C" /D "%odl%" "%odl%\OpenDarkLivery.Candidate.exe"
