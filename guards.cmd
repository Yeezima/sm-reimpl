@echo off
rem The fast guard set (trust-first G1, 2026-12-20): the repository-wide rule tests that otherwise only the full suite runs, in minutes.
rem   1. the project agent guard's self-test (.claude\hooks\agent_guard.py --self-test)
rem   2. dotnet test SmReimpl.slnx --filter Category=Guard   (every test or class marked [Trait("Category", "Guard")])
rem   3. smtool refine-register --check
rem It uses the Debug build that `dotnet build SmReimpl.slnx` leaves (warm: about 2 minutes; a cold worktree builds first).
rem Prints one summary line and exits non-zero when any step fails. Every implementer runs it before hand-back (sm-implement skill);
rem CI runs the same set (.github/workflows/guards.yml). It starts no server, no client and no Godot and binds no socket.
rem   guards.cmd [--log <file>]   the full output goes to the log (default %LOCALAPPDATA%\sm-reimpl\tmp\guards\guards-<commit>.log)
rem A test that enforces a rule over the whole repository (a source scan, a classification list, a boundary, a pin) belongs in this set:
rem mark it [Trait("Category", "Guard")]. docs\commands.md lists what the set holds.
setlocal EnableExtensions
where dotnet >nul 2>nul || (echo guards: FAIL - .NET SDK not found. Install with: winget install Microsoft.DotNet.SDK.10 & exit /b 1)
set "ROOT=%~dp0"
set "LOG="
:args
if "%~1"=="" goto :start
if /i "%~1"=="--log" (set "LOG=%~f2" & shift & shift & goto :args)
if /i "%~1"=="--help" (findstr /b /c:"rem " "%~f0" & exit /b 0)
echo guards: unknown argument %1 (guards.cmd [--log ^<file^>])
exit /b 2
:start
for /f %%s in ('git -C "%ROOT%." rev-parse --short=8 HEAD 2^>nul') do set "SHA=%%s"
if not defined SHA set "SHA=nogit"
if not defined LOG set "LOG=%LOCALAPPDATA%\sm-reimpl\tmp\guards\guards-%SHA%.log"
for %%d in ("%LOG%") do if not exist "%%~dpd" mkdir "%%~dpd"
for /f %%t in ('powershell -NoProfile -Command "[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()"') do set "T0=%%t"
echo guards on %SHA% (log %LOG%) > "%LOG%"
set "FAILED="

echo guards: 1/3 agent guard self-test
echo == agent guard self-test >> "%LOG%"
python -I "%ROOT%.claude\hooks\agent_guard.py" --self-test >> "%LOG%" 2>&1 || set "FAILED=%FAILED% agent-guard"

echo guards: 2/3 Guard tests (dotnet test --filter Category=Guard)
echo == dotnet test SmReimpl.slnx --filter Category=Guard >> "%LOG%"
dotnet test "%ROOT%SmReimpl.slnx" --filter "Category=Guard" --nologo >> "%LOG%" 2>&1 || set "FAILED=%FAILED% guard-tests"

echo guards: 3/3 refine-register --check
echo == smtool refine-register --check >> "%LOG%"
call "%ROOT%smtool.cmd" refine-register --check >> "%LOG%" 2>&1 || set "FAILED=%FAILED% refine-register"

for /f %%t in ('powershell -NoProfile -Command "[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()"') do set "T1=%%t"
set /a SECS=T1-T0
findstr /r /c:"^Passed!" /c:"^Failed!" /c:"agent_guard self-test" "%LOG%"
if defined FAILED (
    powershell -NoProfile -Command "Select-String -LiteralPath $env:LOG -SimpleMatch -Pattern '[FAIL]','error CS','error MSB','Error Message:' -Context 0,1 | Select-Object -First 40 | ForEach-Object { $_.Line.Trim(); $_.Context.PostContext | ForEach-Object { '    ' + $_.Trim() } }"
    echo guards: FAIL in %SECS% s -%FAILED% ^(log %LOG%^)
    exit /b 1
)
echo guards: PASS in %SECS% s ^(agent guard, Guard tests, refine register^) - log %LOG%
exit /b 0
