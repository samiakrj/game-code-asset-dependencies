@echo off
REM Unity Analysis Toolkit - Windows Launcher
REM
REM Usage:
REM   run_analysis.bat                     (analyzes parent directory)
REM   run_analysis.bat C:\Path\To\Project  (analyzes specified project)
REM
REM The script auto-detects whether it's placed inside a Unity project
REM or needs an explicit path argument.

setlocal

set "TOOLKIT_DIR=%~dp0"

if "%~1"=="" (
    REM No argument: try parent directory (toolkit placed inside a Unity project)
    set "PROJECT_PATH=%TOOLKIT_DIR%.."
) else (
    set "PROJECT_PATH=%~1"
)

echo.
echo Unity Analysis Toolkit
echo ----------------------
echo Project: %PROJECT_PATH%
echo.

py "%TOOLKIT_DIR%run_analysis.py" "%PROJECT_PATH%"

echo.
pause
