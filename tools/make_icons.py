#!/usr/bin/env python3
"""Menghasilkan ikon PNG (16 & 32 px) tanpa dependensi eksternal."""
import math, os, struct, zlib

OUT = os.path.join(os.path.dirname(__file__), "..", "src", "ArcGisProMcp.AddIn", "Images")

def write_png(path, w, h, rows):
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in rows)
    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))

def render(size, fn, ss=4):
    rows = []
    for j in range(size):
        row = []
        for i in range(size):
            r = g = b = a = 0.0
            for sj in range(ss):
                for si in range(ss):
                    x = (i + (si + .5) / ss) / size
                    y = (j + (sj + .5) / ss) / size
                    c = fn(x, y)
                    if c:
                        r += c[0]; g += c[1]; b += c[2]; a += 1
            n = ss * ss
            row.append((round(r / a), round(g / a), round(b / a), round(255 * a / n)) if a else (0, 0, 0, 0))
        rows.append(row)
    return rows

def rrect(x, y, x0, y0, x1, y1, rad):
    if x < x0 or x > x1 or y < y0 or y > y1: return False
    cx = min(max(x, x0 + rad), x1 - rad); cy = min(max(y, y0 + rad), y1 - rad)
    return (x - cx) ** 2 + (y - cy) ** 2 <= rad * rad

def seg(x, y, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    t = max(0, min(1, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
    return math.hypot(x - (ax + t * dx), y - (ay + t * dy))

WHITE = (255, 255, 255)
def start(x, y):
    if .22 <= x <= .86 and abs(y - .5) <= .36 * (.86 - x) / .64: return (46, 160, 67)
def stop(x, y):
    if rrect(x, y, .18, .18, .82, .82, .10): return (205, 50, 50)
def circle(fill, ring, check=False):
    def f(x, y):
        d = math.hypot(x - .5, y - .5)
        if d > .40: return None
        if check and (seg(x, y, .28, .52, .44, .68) < .055 or seg(x, y, .44, .68, .74, .34) < .055): return WHITE
        return ring if d > .31 else fill
    return f
def config(x, y):
    if not rrect(x, y, .14, .10, .86, .90, .08): return None
    for ly in (.30, .50, .70):
        if .26 <= x <= .74 and abs(y - ly) < .045: return WHITE
    return (38, 110, 200)
def addin(x, y):
    if not rrect(x, y, .04, .04, .96, .96, .22): return None
    d = math.hypot(x - .5, y - .5)
    if .20 <= d <= .32 and not (x > .5 and abs(y - .5) < .13): return WHITE
    return (217, 119, 87)

ICONS = {
    "Start": start, "Stop": stop, "Config": config,
    "StatusOff": circle((150, 150, 150), (110, 110, 110)),
    "StatusWait": circle((240, 170, 40), (200, 130, 10)),
    "StatusOn": circle((46, 160, 67), (30, 120, 50), check=True),
}
os.makedirs(OUT, exist_ok=True)
for name, fn in ICONS.items():
    for s in (16, 32):
        write_png(os.path.join(OUT, f"{name}{s}.png"), s, s, render(s, fn))
write_png(os.path.join(OUT, "AddinDesktop32.png"), 32, 32, render(32, addin))
print("Ikon dibuat di", os.path.abspath(OUT))
