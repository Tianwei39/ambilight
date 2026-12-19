[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$py = 'C:\Users\Administrator\AppData\Local\Programs\Python\Python312\python.exe'
& $py -m platformio run -d 'C:\Users\Administrator\stm32\ambilight' 2>&1 | Select-Object -Last 25
