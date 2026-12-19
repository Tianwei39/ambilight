#!/usr/bin/env python3
"""把 说明书.md 转成网页版 docs/index.html（深色主题、侧边目录、图片自适应）。"""
import base64
import mimetypes
import re
import sys
from pathlib import Path

import markdown

HERE = Path(__file__).resolve().parent
SRC = HERE / '说明书.md'
OUT = HERE / 'index.html'

# 效果图（webp）→ 原始 mp4（网页版用 <video> 播，画质 = 原始 1080p/30fps）
EFFECT_VIDEO = {
    'led-intro': 'VID_20261219_180927',
    'led-screen': 'VID_20261219_172429',
    'led-music': 'VID_20261219_172642',
    'led-level': 'VID_20261219_172720',
    'led-breath': 'VID_20261219_172759',
}

CSS = """
:root { color-scheme: dark; --bg:#0e1116; --panel:#161b22; --border:#2a313c; --text:#e6edf3; --muted:#9aa7b4; --accent:#58b7ff; }
* { box-sizing: border-box; }
html, body { margin: 0; padding: 0; background: var(--bg); color: var(--text);
  font: 15px/1.75 "Microsoft YaHei", "PingFang SC", system-ui, -apple-system, sans-serif; }
a { color: var(--accent); text-decoration: none; }
a:hover { text-decoration: underline; }
.layout { display: flex; max-width: 1500px; margin: 0 auto; }
nav.side { width: 270px; flex: 0 0 270px; padding: 28px 14px 40px 22px; position: sticky; top: 0;
  max-height: 100vh; overflow: auto; border-right: 1px solid var(--border); font-size: 13px; }
nav.side .brand { font-size: 16px; font-weight: 700; margin-bottom: 14px; }
nav.side .brand small { display: block; color: var(--muted); font-weight: 400; font-size: 12px; margin-top: 4px; }
nav.side ul { list-style: none; padding-left: 0; margin: 4px 0; }
nav.side li { margin: 2px 0; }
nav.side a { color: var(--muted); display: block; padding: 3px 6px; border-radius: 6px; }
nav.side a:hover { color: var(--text); background: var(--panel); text-decoration: none; }
nav.side li.lv3 { padding-left: 14px; }
nav.side li.lv4 { padding-left: 26px; }
main { flex: 1; min-width: 0; padding: 30px 46px 90px; }
h1 { font-size: 30px; margin: 0 0 8px; line-height: 1.35; }
h2 { font-size: 22px; margin: 46px 0 14px; padding-bottom: 8px; border-bottom: 1px solid var(--border); }
h3 { font-size: 17px; margin: 28px 0 10px; }
h4 { font-size: 15px; margin: 22px 0 8px; }
p { margin: 10px 0; }
img { display: block; max-width: 100%; border-radius: 10px; border: 1px solid var(--border); }
p > img { margin: 14px 0 6px; }
em { color: var(--muted); font-style: normal; font-size: 13px; }
table { border-collapse: collapse; width: 100%; margin: 14px 0; font-size: 14px; }
th, td { border: 1px solid var(--border); padding: 7px 10px; text-align: left; vertical-align: top; }
th { background: var(--panel); }
code { background: #1d2632; padding: 1px 5px; border-radius: 4px; font-size: 13px; }
pre { background: #0b0e13; border: 1px solid var(--border); border-radius: 8px; padding: 14px 16px; overflow: auto; }
pre code { background: none; padding: 0; }
video.clip { display: block; width: 100%; max-width: 100%; border-radius: 10px; border: 1px solid var(--border); margin: 14px 0 6px; background: #000; }
blockquote { margin: 12px 0; padding: 8px 14px; border-left: 3px solid var(--accent); background: var(--panel);
  color: var(--muted); border-radius: 0 8px 8px 0; }
hr { border: 0; border-top: 1px solid var(--border); margin: 30px 0; }
.top { font-size: 13px; color: var(--muted); margin-bottom: 6px; }
.top a { color: var(--muted); }
@media (max-width: 900px) {
  .layout { flex-direction: column; }
  nav.side { position: static; width: auto; flex: none; max-height: none; border-right: 0;
    border-bottom: 1px solid var(--border); padding: 16px 18px; }
  main { padding: 18px 18px 60px; }
}
"""


def build_toc(tokens):
    def walk(items, level, out):
        for it in items:
            out.append(f'<li class="lv{level}"><a href="#{it["id"]}">{it["name"]}</a></li>')
            if it.get('children'):
                out.append('<ul>')
                walk(it['children'], level + 1, out)
                out.append('</ul>')

    out = []
    walk(tokens, 2, out)
    return '\n'.join(out)


def replace_effect_images(html: str, standalone: bool) -> str:
    """把效果示意图的 <img> 换成 <video>（网页版用原视频，单文件版用压缩 mp4 内嵌）。"""
    def repl(m):
        name = m.group(1)
        vid = EFFECT_VIDEO.get(name)
        if not vid:
            return m.group(0)
        if standalone:
            path = HERE / 'video' / 'compact' / f'{name}.mp4'
            data = base64.b64encode(path.read_bytes()).decode('ascii')
            return ('<video class="clip" autoplay loop muted playsinline controls preload="metadata">'
                    f'<source src="data:video/mp4;base64,{data}" type="video/mp4"></video>')
        return ('<video class="clip" autoplay loop muted playsinline controls preload="metadata">'
                f'<source src="video/{vid}.mp4" type="video/mp4"></video>')

    return re.sub(r'<p><img alt="[^"]*" src="images/effect/(led-[a-z]+)\.webp" /></p>', repl, html)


def inline_images(html: str) -> str:
    """把 <img src="images/..."> 换成 base64 data URI，得到单文件 HTML。"""
    def repl(m):
        src = m.group(1)
        path = HERE / src
        if not path.is_file():
            return m.group(0)
        mime = mimetypes.guess_type(path.name)[0] or 'application/octet-stream'
        data = base64.b64encode(path.read_bytes()).decode('ascii')
        return m.group(0).replace(src, f'data:{mime};base64,{data}')

    return re.sub(r'<img[^>]+src="([^"]+)"', lambda m: repl(m) if not m.group(1).startswith(('data:', 'http')) else m.group(0), html)


def main():
    standalone = '--standalone' in sys.argv
    text = SRC.read_text(encoding='utf-8')
    md = markdown.Markdown(extensions=['tables', 'fenced_code', 'toc', 'sane_lists'])
    body = md.convert(text)
    body = replace_effect_images(body, standalone)
    if standalone:
        body = inline_images(body)
    toc = build_toc(md.toc_tokens)
    page = f"""<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>电视氛围灯 · 软硬件说明书</title>
<style>{CSS}</style>
</head>
<body>
<div class="layout">
  <nav class="side">
    <div class="brand">电视氛围灯<small>Ambilight Control · 说明书</small></div>
    <ul>{toc}</ul>
    <div class="top" style="margin-top:18px">
      <a href="https://github.com/Tianwei39/ambilight">GitHub 仓库</a>
    </div>
  </nav>
  <main>
    <div class="top"><a href="https://github.com/Tianwei39/ambilight">Tianwei39/ambilight</a> · docs/说明书.md</div>
{body}
  </main>
</div>
</body>
</html>
"""
    out = (HERE / '说明书-单文件.html') if standalone else OUT
    out.write_text(page, encoding='utf-8')
    print('written', out, len(page))


if __name__ == '__main__':
    main()
