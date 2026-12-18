@echo off
REM ===========================================================================
REM  Lays out the authorised pendrive (section 4.2).
REM
REM  Usage:  Make_Pendrive.bat E:
REM
REM  Creates the folder structure and copies the published application onto the
REM  drive. It does NOT register the drive or create the administrator account:
REM  that happens the first time AccountingSoftware.exe is run, so the password
REM  and the recovery key are only ever known to the client.
REM ===========================================================================
setlocal
cd /d "%~dp0.."

if "%~1"=="" (
    echo.
    echo  Usage: Make_Pendrive.bat ^<drive letter^>
    echo  Example: Make_Pendrive.bat E:
    echo.
    echo  Connected removable drives:
    wmic logicaldisk where "drivetype=2" get deviceid,volumename,size 2>nul
    pause
    exit /b 1
)

set "TARGET=%~1\Accounting_USB"

if not exist "build\output\AccountingSoftware.exe" (
    echo  ERROR: AccountingSoftware.exe not found.
    echo  Run Build_Windows_EXE.bat first.
    pause
    exit /b 1
)

echo.
echo  Preparing %TARGET%
echo.

for %%D in (
    "Application" "Application\Configuration"
    "Database"
    "Backups" "Backups\Automatic" "Backups\Manual" "Backups\RestorePoints"
    "Daily_Closing"
    "Reports" "Reports\Excel" "Reports\PDF"
    "Security"
    "Logs"
) do (
    if not exist "%TARGET%\%%~D" mkdir "%TARGET%\%%~D"
)

copy /Y "build\output\AccountingSoftware.exe" "%TARGET%\Application\" >nul
if errorlevel 1 (
    echo  ERROR: could not copy the application to the drive.
    pause
    exit /b 1
)

if exist "docs\USER_MANUAL.md" copy /Y "docs\USER_MANUAL.md" "%TARGET%\" >nul

> "%TARGET%\START HERE.txt" (
    echo ACCOUNTING SOFTWARE
    echo ===================
    echo.
    echo  1. Open the Application folder and run AccountingSoftware.exe
    echo.
    echo  2. The first time it runs it will ask you to create an administrator
    echo     password and it will register THIS pendrive. The software will then
    echo     refuse to open from any other drive.
    echo.
    echo  3. You will be shown a RECOVERY KEY once. Write it down and keep it
    echo     somewhere other than this pendrive.
    echo.
    echo     If you lose both the password and the recovery key, the data cannot
    echo     be recovered by anyone. There is no master password.
    echo.
    echo  4. Backups are taken automatically every 5 minutes into the Backups
    echo     folder on this same pendrive. Those backups protect you against a
    echo     wrong entry or a damaged file. They do NOT protect you if this
    echo     pendrive is lost, stolen or broken, because they would be lost with
    echo     it. Use Backup ^& Restore -^> Export to copy a backup elsewhere.
    echo.
    echo  5. Always close the software from the Exit button before unplugging.
)

echo.
echo  ===================================================================
echo   PENDRIVE READY:  %TARGET%
echo.
echo   Run Application\AccountingSoftware.exe on the target PC to complete
echo   first-time setup.
echo  ===================================================================
dir "%TARGET%" /b
pause
