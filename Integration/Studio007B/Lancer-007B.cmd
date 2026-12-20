@echo off
setlocal
set "ODL_007B_PROOF="
set "odl=E:\OpenDarkLivery\Development\qualification\Integration007B\art\bin\OpenDarkLivery.Candidate\Integration007B\net10.0"
if not exist "%odl%\Engine\resources\app\catalogue.json" exit /b 2
start "OpenDarkLivery 007B" /D "%odl%" "%odl%\OpenDarkLivery.Candidate.exe"
