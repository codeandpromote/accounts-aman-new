@echo off
REM ===========================================================================
REM  Builds AccountingSoftware.exe as a self-contained Windows application.
REM
REM  Self-contained means the .NET runtime is bundled inside the executable, so
REM  the pendrive runs on a PC that has never had .NET installed. That is what
REM  section 4.1 requires: no internet, no prerequisites, no installer.
REM
REM  Run this ONCE on a Windows machine that has the .NET 8 SDK and an internet
REM  connection (NuGet packages are downloaded at build time only). The finished
REM  pendrive never needs either.
REM ===========================================================================
setlocal
cd /d "%~dp0.."

echo.
echo  Accounting USB Software - production build
echo  ==========================================
echo.

where dotnet >nul 2>&1
if errorlevel 1 (
    echo  ERROR: the .NET SDK was not found.
    echo.
    echo  Install the .NET 8 SDK from https://dotnet.microsoft.com/download
    echo  then run this script again.
    pause
    exit /b 1
)

echo  Restoring packages...
dotnet restore AccountingSuite.sln
if errorlevel 1 goto :failed

echo.
echo  Running the accounting test suite...
dotnet test tests\Accounting.Tests\Accounting.Tests.csproj --configuration Release --nologo
if errorlevel 1 (
    echo.
    echo  ===================================================================
    echo   TESTS FAILED. The build has been stopped.
    echo.
    echo   Section 30 of the specification forbids shipping a build whose
    echo   accounting tests have not passed. Fix the failures and try again.
    echo  ===================================================================
    pause
    exit /b 1
)

echo.
echo  Publishing the application...
dotnet publish src\Accounting.Desktop\Accounting.Desktop.csproj ^
    --configuration Release ^
    --runtime win-x64 ^
    --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=none ^
    --output "build\output"
if errorlevel 1 goto :failed

echo.
echo  ===================================================================
echo   BUILD SUCCEEDED
echo.
echo   AccountingSoftware.exe is in:  %CD%\build\output
echo.
echo   Next step: run Make_Pendrive.bat to lay out the USB drive.
echo  ===================================================================
pause
exit /b 0

:failed
echo.
echo  BUILD FAILED. Read the messages above.
pause
exit /b 1
