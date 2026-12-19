[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-Location 'C:\Users\Administrator\ambilight_pc'
& 'C:\Users\Administrator\dotnet\dotnet.exe' build 'C:\Users\Administrator\ambilight_pc\AmbilightControl.sln' -c Release --nologo -v minimal 2>&1 | Select-Object -Last 25
