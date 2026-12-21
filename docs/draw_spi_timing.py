#!/usr/bin/env python3
"""生成 SPI/WS2812 时序图 docs/images/spi-timing.png（依赖 LXGW WenKai 字体）。"""
from PIL import Image, ImageDraw, ImageFont

W, H = 1800, 1400
img = Image.new('RGB', (W, H), (255, 255, 255))
d = ImageDraw.Draw(img)
FONT = '/root/diagram/LXGWWenKai-Regular.ttf'
f_title = ImageFont.truetype(FONT, 36); f_sub = ImageFont.truetype(FONT, 22)
f_lab = ImageFont.truetype(FONT, 22); f_small = ImageFont.truetype(FONT, 18)
INK=(30,34,40); GRAY=(95,105,118); BLUE=(31,78,121); ORANGE=(200,95,20); RED=(190,45,45)

def text(x,y,s,font=f_lab,fill=INK,anchor='la'): d.text((x,y),s,font=font,fill=fill,anchor=anchor)
def arrow(x0,y,x1,color=ORANGE,label=None,above=True):
    d.line([(x0,y),(x1,y)],fill=color,width=2)
    d.polygon([(x0,y),(x0+9,y-5),(x0+9,y+5)],fill=color); d.polygon([(x1,y),(x1-9,y-5),(x1-9,y+5)],fill=color)
    if label: text((x0+x1)/2, y-28 if above else y+6, label, f_small, color, anchor='ma')
def vline(x,y0,y1,color=(200,207,214)): d.line([(x,y0),(x,y1)],fill=color,width=1)

text(W/2, 22, 'WS2812 over SPI 时序图', f_title, INK, anchor='ma')
text(W/2, 72, 'SPI 2.4 MHz：1 个 SPI 位 = 0.4167 µs；3 个 SPI 位拼 1 个 WS2812 位（1.25 µs）；MSB first、CPOL=Low、CPHA=1Edge', f_sub, GRAY, anchor='ma')
d.line([(40,118),(W-40,118)], fill=(220,226,232), width=2)

x0=130; cell=250; amp=46

def draw_block(yb, levels, title, hi_label, total_label):
    ys=yb; ym=yb+100
    text(x0, yb-64, title, f_lab, INK)
    text(x0-16, ys, 'SCK', f_lab, GRAY, anchor='rm')
    text(x0-16, ym, 'MOSI', f_lab, BLUE, anchor='rm')
    for i in range(len(levels)):
        xs=x0+i*cell; c0=xs+cell*0.22; c1=xs+cell*0.72
        d.line([(xs,ys+amp/2),(c0,ys+amp/2),(c0,ys-amp/2),(c1,ys-amp/2),(c1,ys+amp/2),(xs+cell,ys+amp/2)], fill=(110,120,132), width=3)
        vline(xs, ys-64, ym+amp+56)
    vline(x0+len(levels)*cell, ys-64, ym+amp+56)
    for i,lv in enumerate(levels):
        xs=x0+i*cell; yh=ym-amp/2; yl=ym+amp/2
        d.line([(xs,yh if lv else yl),(xs+cell,yh if lv else yl)], fill=BLUE, width=4)
        if i==0: d.line([(xs,yl),(xs,yh)], fill=BLUE, width=4)
        nxt=levels[i+1] if i+1<len(levels) else 0
        if nxt!=lv: d.line([(xs+cell,yl),(xs+cell,yh)], fill=BLUE, width=4)
        text(xs+cell/2, ym, str(lv), f_small, BLUE, anchor='mm')
    ones=sum(1 for v in levels if v)
    arrow(x0, ym+amp/2+22, x0+ones*cell, RED, hi_label, above=False)
    arrow(x0, ym+amp/2+70, x0+cell, ORANGE, '0.4167 µs', above=False)
    arrow(x0, ym+amp/2+108, x0+len(levels)*cell, ORANGE, total_label, above=False)

draw_block(470, [1,0,0], '① SPI 位 100  →  WS2812 的「0」码', '高 0.417 µs（≈ T0H 0.4 µs）', '1.25 µs')
draw_block(830, [1,1,0], '② SPI 位 110  →  WS2812 的「1」码', '高 0.833 µs（≈ T1H 0.8 µs）', '1.25 µs')

d.line([(40,1120),(W-40,1120)], fill=(220,226,232), width=2)
text(60, 1140, '③ 一颗灯珠 = 24 个 WS2812 位 = 72 个 SPI 位（9 个 SPI 字节），字节序 G → R → B，每字节 MSB first', f_lab, INK)

by=1210; bx=130; bw=1200
d.rectangle([bx,by,bx+70,by+44], fill=(255,228,210), outline=(200,150,110))
text(bx+35,by+22,'000',f_small,ORANGE,anchor='mm')
text(bx+35,by+66,'帧头 3 个 0 位',f_small,ORANGE,anchor='ma')
seg=(bw-70)/24; cols=[(170,215,185),(160,200,230),(235,190,200)]
for i in range(24):
    xs=bx+70+seg*i
    d.rectangle([xs+1,by+1,xs+seg-1,by+43], fill=cols[i//8])
    text(xs+seg/2,by+22,['G','R','B'][i//8],f_small,(40,50,60),anchor='mm')
d.line([(bx,by+84),(bx+bw,by+84)], fill=(120,130,140), width=3)
d.rectangle([bx+bw,by+70,bx+bw+120,by+98], fill=(255,235,235), outline=(210,150,150))
text(bx+bw+60,by+84,'低 280 µs',f_small,RED,anchor='mm')
text(bx+bw+140,by+84,'复位',f_small,RED,anchor='lm')
text(60, by+126, '一帧：3 位帧头 + 188 × 24 × 3 = 13539 个 SPI 位（1693 字节）≈ 5.64 ms，实测 dur ≈ 5653 µs；之后 280 µs 低电平', f_small, GRAY)
img.save('images/spi-timing.png')
print('saved images/spi-timing.png')
