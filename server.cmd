@echo off
rem Headless dedicated server (UDP; --port <p>, --map <name> or none). Reads the game install, never writes to it.
rem Binds 127.0.0.1 (this PC only, no firewall prompt) unless you pass --bind yourself, e.g. --bind 0.0.0.0 for a LAN game (audit-scripts-1211).
rem Give tests a test port (27141 to 27199): SmServer's default port 27015 is the live server's. SmServer.exe itself keeps its own default bind
rem (every interface): the Host panel and the VM start it directly, not through this script.
setlocal
set "SMBIND=--bind 127.0.0.1"
for %%A in (%*) do if /i "%%~A"=="--bind" set "SMBIND="
dotnet run --project "%~dp0src\SmServer" -c Release -- %SMBIND% %*
