[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$py='C:\Users\Administrator\AppData\Local\Programs\Python\Python312\python.exe'
$out='C:\Users\Administrator\upd_out.txt'
Remove-Item $out -ErrorAction SilentlyContinue
$p = Start-Process -FilePath $py -ArgumentList 'C:\Users\Administrator\stm32\ambilight\tools\update_fw.py','COM3','C:\Users\Administrator\stm32\ambilight\.pio\build\h743\firmware.bin' -RedirectStandardOutput $out -RedirectStandardError "$out.err" -PassThru -NoNewWindow
$done = $p.WaitForExit(90000)
"exited=$done"
if(Test-Path $out){ Get-Content $out -Raw }
if(Test-Path "$out.err"){ Get-Content "$out.err" -Raw }
