@echo off
setlocal
cd /d "%~dp0"
if not defined DOTNET_ROOT if exist "C:\Users\Administrator\dotnet\dotnet.exe" set DOTNET_ROOT=C:\Users\Administrator\dotnet
start "" "%~dp0AmbilightControl\bin\Release\net8.0-windows10.0.19041.0\AmbilightControl.exe"
endlocal
