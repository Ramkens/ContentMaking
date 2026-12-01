@echo off
rem Downloads ffmpeg.exe (gyan.dev essentials build) next to ContentMaker.exe
cd /d "%~dp0"
if not exist dist mkdir dist
curl.exe -L --fail -o "%TEMP%\cm_ffmpeg.zip" https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip
if errorlevel 1 (echo Download failed & pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -Command "$d=Join-Path $env:TEMP 'cm_ffmpeg'; Expand-Archive -Force (Join-Path $env:TEMP 'cm_ffmpeg.zip') $d; Copy-Item (Get-ChildItem $d -Recurse -Filter ffmpeg.exe | Select-Object -First 1).FullName 'dist\ffmpeg.exe'"
if errorlevel 1 (echo Unpack failed & pause & exit /b 1)
echo OK: dist\ffmpeg.exe
pause
