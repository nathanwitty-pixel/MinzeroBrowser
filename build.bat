@echo off
rem Builds MinzeroBrowser.exe into this folder, zips it for GitHub, signs the zip,
rem and copies it to "Jonathan's Developed Softwares\Minzero Browser".
rem Close Minzero Browser before building.
setlocal
cd /d "%~dp0"

set DOTNET=dotnet
if exist "C:\Program Files\dotnet\dotnet.exe" set DOTNET="C:\Program Files\dotnet\dotnet.exe"
set KEY=%USERPROFILE%\.minzero\release-key.pem

tasklist /fi "imagename eq MinzeroBrowser.exe" | find /i "MinzeroBrowser.exe" >nul
if not errorlevel 1 (
  echo Minzero Browser is running - closing it so the exe can be replaced.
  taskkill /im MinzeroBrowser.exe >nul 2>&1
  timeout /t 3 /nobreak >nul
  taskkill /im MinzeroBrowser.exe /f >nul 2>&1
)

%DOTNET% publish MinzeroBrowser.csproj -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none ^
  -o publish -nologo -v q
if errorlevel 1 ( echo BUILD FAILED & exit /b 1 )

copy /y publish\MinzeroBrowser.exe MinzeroBrowser.exe >nul
powershell -NoProfile -Command "Compress-Archive -Path MinzeroBrowser.exe -DestinationPath MinzeroBrowser.zip -Force"

rem Sign the zip with the release key, which is kept outside the repo. A GitHub
rem release needs both MinzeroBrowser.zip and MinzeroBrowser.zip.sig, or the app
rem won't install it.
if exist MinzeroBrowser.zip.sig del MinzeroBrowser.zip.sig
if exist "%KEY%" (
  start "" /wait MinzeroBrowser.exe --sign-release "%CD%\MinzeroBrowser.zip"
) else (
  echo No release key on this PC, so MinzeroBrowser.zip is NOT signed.
  echo Copy release-key.pem into %USERPROFILE%\.minzero from the PC that has it.
)
if exist MinzeroBrowser.zip.sig ( echo Signed MinzeroBrowser.zip ) else ( echo Not signed: don't publish this build as a release. )

set OUT=%USERPROFILE%\Downloads\Jonathan's Developed Softwares\Minzero Browser
if not exist "%OUT%" mkdir "%OUT%"
copy /y MinzeroBrowser.exe "%OUT%\MinzeroBrowser.exe" >nul
copy /y MinzeroBrowser.zip "%OUT%\MinzeroBrowser.zip" >nul
if exist MinzeroBrowser.zip.sig copy /y MinzeroBrowser.zip.sig "%OUT%\MinzeroBrowser.zip.sig" >nul
copy /y "READ ME FIRST.txt" "%OUT%\READ ME FIRST.txt" >nul

echo Built MinzeroBrowser.exe and MinzeroBrowser.zip
endlocal
