@echo off
setlocal
cd /d C:\Users\Administrator\ambilight_pc
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
if not exist AmbilightControl.sln (
  C:\Users\Administrator\dotnet\dotnet.exe new sln -n AmbilightControl >setup.log 2>&1
  C:\Users\Administrator\dotnet\dotnet.exe sln AmbilightControl.sln add AmbilightControl\AmbilightControl.csproj >>setup.log 2>&1
)
C:\Users\Administrator\dotnet\dotnet.exe build AmbilightControl.sln -c %1 --nologo -v minimal > build.log 2>&1
set CODE=%ERRORLEVEL%
echo BUILD_EXIT=%CODE%
type build.log
exit /b %CODE%
