@echo off
REM Runs the accounting test suite (section 26) and the reference implementation.
setlocal
cd /d "%~dp0.."

echo  Running the C# accounting test suite...
dotnet test tests\Accounting.Tests\Accounting.Tests.csproj --nologo --verbosity normal
set CS_RESULT=%ERRORLEVEL%

echo.
echo  Running the independent reference implementation...
where python >nul 2>&1
if errorlevel 1 (
    echo  Python not found - skipping the reference check.
    echo  Install Python to cross-check the engine against the specification.
) else (
    pushd tests\reference
    python validate_scenarios.py
    set PY_RESULT=%ERRORLEVEL%
    popd
)

echo.
if %CS_RESULT% NEQ 0 (
    echo  C# TESTS FAILED.
) else (
    echo  C# tests passed.
)
pause
