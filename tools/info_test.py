import serial, time, sys
p = serial.Serial('COM3', 115200, timeout=0.2)
time.sleep(0.2)
payload = bytes([0x02])
body = len(payload).to_bytes(2,'little') + payload
crc = 0
for b in body:
    crc ^= b
    for _ in range(8):
        crc = ((crc<<1)^0x07)&0xFF if (crc&0x80) else (crc<<1)&0xFF
frame = bytes([0xA5]) + body + bytes([crc]) + bytes([0x5A])
p.write(frame); p.flush()
data=b''; t0=time.time()
while time.time()-t0 < 2:
    data += p.read(256)
p.close()
open(r'C:\Users\Administrator\info_out.txt','wb').write(data)
print('len', len(data))
