@echo off
rem Pulls the latest Mac "Search" (driceroland/Search) into upstream\ and shows
rem what changed, so new features can be brought across to Minzero Browser.
cd /d "%~dp0upstream"
for /f %%v in ('type VERSION') do set BEFORE=%%v
for /f %%h in ('git rev-parse HEAD') do set OLD=%%h
git pull --ff-only
for /f %%v in ('type VERSION') do set AFTER=%%v
echo.
echo Mac Search: %BEFORE% -^> %AFTER%
echo.
echo ---- New commits ----
git log --oneline %OLD%..HEAD
echo.
echo ---- Changelog changes ----
git diff %OLD%..HEAD -- CHANGELOG.md
pause
