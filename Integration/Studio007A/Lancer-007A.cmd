@echo off
setlocal
set "ODL_007_PROOF="
set "odl=E:\OpenDarkLivery\Development\qualification\Integration007A\art\bin\OpenDarkLivery.Candidate\Integration007A\net10.0"
if not exist "%odl%\Engine\resources\app\catalogue.json" exit /b 2
start "OpenDarkLivery 007A" /D "%odl%" "%odl%\OpenDarkLivery.Candidate.exe"
