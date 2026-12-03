"""开发用截图工具（DPI 感知 + 支持分层窗口）。

用法:
  python tools/dev_shot.py out.png                    # 整个虚拟桌面
  python tools/dev_shot.py out.png --crop 2330,1170,550,660
  python tools/dev_shot.py out.png --scale 0.5

说明: WPF 的 AllowsTransparency 窗口是分层窗口，普通 BitBlt 截不到，
这里通过 Pillow 的 include_layered_windows 走 CAPTUREBLT 才能正确捕获宠物。
"""
import ctypes
import os
import sys

try:
    ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        pass

from PIL import Image, ImageGrab  # noqa: E402


def main(argv):
    if len(argv) < 2:
        print("usage: dev_shot.py <out.png> [--crop x,y,w,h] [--scale s]")
        return 2
    out = argv[1]
    crop = None
    scale = 1.0
    i = 2
    while i < len(argv):
        if argv[i] == "--crop":
            crop = [int(v) for v in argv[i + 1].split(",")]
            i += 2
        elif argv[i] == "--scale":
            scale = float(argv[i + 1])
            i += 2
        else:
            i += 1

    img = ImageGrab.grab(all_screens=True, include_layered_windows=True)
    print("captured: %dx%d" % img.size)
    if crop:
        x, y, w, h = crop
        x = max(0, min(x, img.size[0] - 1))
        y = max(0, min(y, img.size[1] - 1))
        w = max(1, min(w, img.size[0] - x))
        h = max(1, min(h, img.size[1] - y))
        img = img.crop((x, y, x + w, y + h))
    if scale and abs(scale - 1.0) > 0.001:
        img = img.resize((int(img.size[0] * scale), int(img.size[1] * scale)), Image.LANCZOS)
    d = os.path.dirname(os.path.abspath(out))
    if d and not os.path.isdir(d):
        os.makedirs(d, exist_ok=True)
    img.convert("RGB").save(out)
    print("saved %s %dx%d" % (out, img.size[0], img.size[1]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
