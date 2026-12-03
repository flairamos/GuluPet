# -*- coding: utf-8 -*-
"""定位宠物 → 右键 → 截菜单。用法: python tools/dev_menu_shot.py <窗口x> <窗口y> <输出png>"""
import ctypes
import sys
import time
import subprocess
from PIL import Image

x, y = int(sys.argv[1]), int(sys.argv[2])
out = sys.argv[3]

probe = "_shots/_probe.png"
subprocess.run([sys.executable, "tools/dev_shot.py", probe, "--crop",
                "%d,%d,%d,%d" % (x - 40, y - 40, 576, 618)], check=True, capture_output=True)

im = Image.open(probe).convert("RGB")
W, H = im.size
px = im.load()
xs, ys = [], []
for j in range(0, H, 3):
    for i in range(0, W, 3):
        r, g, b = px[i, j]
        if r > 150 and g > 110 and b < 170 and r - b > 40:
            xs.append(i)
            ys.append(j)

if not xs:
    print("没有找到宠物像素")
    sys.exit(1)

cx = x - 40 + sum(xs) // len(xs)
cy = y - 40 + sum(ys) // len(ys)
print("宠物中心:", cx, cy)

ctypes.windll.user32.SetCursorPos(cx, cy)
time.sleep(0.3)
for _ in range(2):
    ctypes.windll.user32.mouse_event(0x0008, 0, 0, 0, 0)   # right down
    time.sleep(0.05)
    ctypes.windll.user32.mouse_event(0x0010, 0, 0, 0, 0)   # right up
    time.sleep(0.4)

subprocess.run([sys.executable, "tools/dev_shot.py", out, "--crop",
                "%d,%d,540,940" % (cx - 540, cy - 900)], check=True, capture_output=True)
print("已截图:", out)
