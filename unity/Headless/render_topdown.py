#!/usr/bin/env python3
"""Top-down debug video of headless battles (frames written by `Headless record ...`).
Not the game's look: a plain map view to check that the chapter mechanics happen as designed.
usage: render_topdown.py <font.ttf|woff> <out.mp4> <clip.bin> <step> <title> <caption> [<clip.bin> <step> <title> <caption> ...]"""
import struct, sys, subprocess, math
from PIL import Image, ImageDraw, ImageFont

W_, H_ = 960, 664; TOP = 60
X0, X1, Z0, Z1 = -120.0, 120.0, 95.0, 236.0
SC = W_ / (X1 - X0)
WALLZ, WALLHT, GATEX, GATEHW = 180.0, 1.5, 20.0, 4.0
def P(x, z): return ((x - X0) * SC, TOP + (Z1 - z) * SC)

def frames(path):
    d = open(path, 'rb').read(); o = 0
    def rd(fmt):
        nonlocal o; v = struct.unpack_from(fmt, d, o); o += struct.calcsize(fmt); return v
    while o < len(d):
        f = {}
        f['t'], f['gate'], f['aim'], f['out'] = rd('<fBBB')
        f['lvl'] = rd('<80B')
        n, = rd('<i'); f['towers'] = [rd('<ffBf') for _ in range(n)]
        n, = rd('<i'); f['carts'] = [rd('<ffBf') for _ in range(n)]
        n, = rd('<i'); f['tunnels'] = [rd('<ffBBf') for _ in range(n)]
        n, = rd('<i'); f['shots'] = [rd('<ff') for _ in range(n)]
        n, = rd('<i'); f['flash'] = [rd('<ff') for _ in range(n)]
        n, = rd('<i'); raw = d[o:o + 7 * n]; o += 7 * n
        f['units'] = [struct.unpack_from('<hhBBB', raw, 7 * i) for i in range(n)]
        yield f

def solid(c):
    x = -79 + 2 * c
    if 13 < x < 27: return True
    return any(abs(x - (-80 + 40 * k)) < 5.5 for k in range(5))

def draw(f, title, cap, font, small):
    im = Image.new('RGB', (W_, H_), (58, 74, 46)); g = ImageDraw.Draw(im)
    g.rectangle([*P(-80, 230), *P(80, WALLZ + WALLHT)], fill=(96, 92, 80))       # inside the walls
    x0, y0 = P(-12, 237); x1, y1 = P(12, 213); g.rectangle([x0, y0, x1, y1], fill=(120, 116, 104), outline=(40, 40, 40))  # keep
    for c in range(80):
        l = f['lvl'][c]; x = -79 + 2 * c
        col = (150, 150, 150) if l == 255 else (170, 168, 160) if l == 5 else (120, 110, 95) if l >= 2 else (95, 75, 55)
        if 13 < x < 27: col = (90, 60, 30) if not f['gate'] else (95, 75, 55)
        g.rectangle([*P(x - 1, WALLZ + WALLHT), *P(x + 1, WALLZ - WALLHT)], fill=col)
    for k in range(5):
        cx, cy = P(-80 + 40 * k, WALLZ); r = 5 * SC; g.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(150, 150, 150), outline=(60, 60, 60))
    for (x, prog, st, shown, cnt) in f['tunnels']:
        if st in (0,):
            za, zb = 100.0, 100.0 + prog * (WALLZ - 100.0)
            for z in range(int(za), int(zb), 4): g.ellipse([*P(x - .6, z + .6), *P(x + .6, z - .6)], fill=(60, 45, 30))
        if shown:
            cx, cy = P(x, WALLZ + 4); r = 5 * SC; g.ellipse([cx - r, cy - r, cx + r, cy + r], outline=(255, 220, 60), width=3)
            if cnt > 0: g.arc([cx - r - 4, cy - r - 4, cx + r + 4, cy + r + 4], -90, -90 + 360 * min(1, cnt), fill=(80, 255, 120), width=4)
        if st == 1: g.text(P(x - 6, WALLZ + 12), "X", fill=(80, 255, 120), font=small)
    for (x, z, st, hp) in f['towers']:
        col = (40, 30, 25) if st == 3 else (139, 90, 43)
        g.rectangle([*P(x - 3, z + 3), *P(x + 3, z - 3)], fill=col, outline=(20, 10, 5), width=2)
        if st == 3:
            for k in range(6): g.ellipse([*P(x - 2 + k % 3 * 2, z + 1 + k // 3), *P(x - 1 + k % 3 * 2, z + k // 3)], fill=(255, 120, 20))
        elif hp < 1: g.rectangle([*P(x - 3, z - 4), *P(x - 3 + 6 * hp, z - 4.8)], fill=(255, 80, 40))
    for (x, z, st, hp) in f['carts']:
        col = (30, 30, 30) if st == 3 and hp <= 0 else (70, 60, 40)
        g.rectangle([*P(x - 2, z + 1.6), *P(x + 2, z - 1.6)], fill=col, outline=(0, 0, 0))
        if 0 < hp < 1: g.rectangle([*P(x - 2, z - 2.4), *P(x - 2 + 4 * hp, z - 3)], fill=(255, 80, 40))
    for (x, z, team, cls, fl) in f['units']:
        x /= 10; z /= 10
        if team == 0: col = (255, 150, 40) if fl & 16 else (150, 20, 20) if cls == 3 else (215, 45, 40)
        else: col = (240, 200, 40) if fl & 8 else (140, 150, 175) if fl & 2 else (110, 190, 255) if fl & 1 else (40, 110, 230)
        if fl & 4: col = tuple(int(c * .55) for c in col)
        px, py = P(x, z); r = 2.2 if cls == 3 else 1.6
        g.ellipse([px - r, py - r, px + r, py + r], fill=col)
    for (x, z) in f['flash']:
        px, py = P(x, z); g.ellipse([px - 2.5, py - 2.5, px + 2.5, py + 2.5], fill=(255, 245, 160))
    for (x, z) in f['shots']:
        px, py = P(x, z); g.ellipse([px - 4, py - 4, px + 4, py + 4], fill=(20, 20, 20))
    g.rectangle([0, 0, W_, TOP], fill=(18, 18, 22))
    g.text((14, 6), title, fill=(255, 255, 255), font=font)
    g.text((14, 34), cap, fill=(210, 210, 210), font=small)
    g.text((W_ - 120, 8), f"{f['t']:5.0f} s", fill=(255, 255, 255), font=font)
    if f['aim']:
        g.rectangle([W_ / 2 - 150, TOP + 10, W_ / 2 + 150, TOP + 46], fill=(170, 20, 20))
        g.text((W_ / 2 - 130, TOP + 14), "일제사격 조준! (엄폐 신호)", fill=(255, 255, 255), font=font)
    g.text((14, H_ - 26), "빨강 공격군 · 파랑 수비군(밝음=성벽 위, 회색=엄폐) · 주황 매복 기병 · 노랑 원=땅 울림 표식 · 갈색 사각=공성탑/귀갑차", fill=(230, 230, 230), font=small)
    return im

def main():
    fontp, out = sys.argv[1], sys.argv[2]
    font = ImageFont.truetype(fontp, 22); small = ImageFont.truetype(fontp, 16)
    ff = subprocess.Popen(['ffmpeg', '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', f'{W_}x{H_}', '-r', '30', '-i', '-',
                           '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '24', out], stdin=subprocess.PIPE)
    a = sys.argv[3:]
    for i in range(0, len(a), 4):
        path, step, title, cap = a[i], int(a[i + 1]), a[i + 2], a[i + 3]
        last = None
        for n, f in enumerate(frames(path)):
            if n % step: continue
            last = draw(f, title, cap, font, small); ff.stdin.write(last.tobytes())
        for _ in range(20): ff.stdin.write(last.tobytes())   # hold the last frame
    ff.stdin.close(); ff.wait()

if __name__ == '__main__': main()
