"""生成一个示例形象包（zip），用于演示/验证「导入形象包」功能。

做法：把内置的「奶油布丁(cat)」整体做一次色相偏移，奶油色 → 樱花粉，
其余（骨架、动作、帧数）完全不变，因此可以拿它来验证：
  - zip 结构（skin.json + 帧图）
  - 外部形象加载与切换
  - 与内置形象的 id 冲突处理

用法:
  python tools/make_sample_pack.py
产物:
  docs/samples/example-skin.zip
"""
import json
import os
import shutil
import sys
import tempfile
import zipfile

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC_SKIN = os.path.join(ROOT, "assets", "skins", "cat")
OUT_DIR = os.path.join(ROOT, "docs", "samples")
OUT_ZIP = os.path.join(OUT_DIR, "example-skin.zip")

HUE_SHIFT = -0.16  # 0..1 的色相环位移：橙黄 → 粉紫


def rgb_to_hsv(arr):
    r, g, b = arr[..., 0], arr[..., 1], arr[..., 2]
    mx = arr.max(axis=-1)
    mn = arr.min(axis=-1)
    diff = mx - mn
    h = np.zeros_like(mx)
    mask = diff > 1e-6
    rmask = mask & (mx == r)
    gmask = mask & (mx == g)
    bmask = mask & (mx == b)
    h[rmask] = ((g[rmask] - b[rmask]) / diff[rmask]) % 6
    h[gmask] = ((b[gmask] - r[gmask]) / diff[gmask]) + 2
    h[bmask] = ((r[bmask] - g[bmask]) / diff[bmask]) + 4
    h = h / 6.0
    s = np.where(mx > 1e-6, diff / np.maximum(mx, 1e-6), 0)
    v = mx
    return h, s, v


def hsv_to_rgb(h, s, v):
    i = np.floor(h * 6.0)
    f = h * 6.0 - i
    p = v * (1 - s)
    q = v * (1 - f * s)
    t = v * (1 - (1 - f) * s)
    i = i.astype(np.int32) % 6
    out = np.zeros(h.shape + (3,), dtype=np.float32)
    for idx, (rr, gg, bb) in enumerate([(v, t, p), (q, v, p), (p, v, t), (p, q, v), (t, p, v), (v, p, q)]):
        m = i == idx
        out[m, 0] = rr[m]
        out[m, 1] = gg[m]
        out[m, 2] = bb[m]
    return out


def rekolor(im):
    arr = np.asarray(im.convert("RGBA")).astype(np.float32) / 255.0
    rgb = arr[..., :3]
    alpha = arr[..., 3]
    h, s, v = rgb_to_hsv(rgb)
    h = (h + HUE_SHIFT) % 1.0
    # 稍微提亮、降一点饱和，让粉色更柔和
    s = np.clip(s * 0.92, 0, 1)
    v = np.clip(v * 1.03, 0, 1)
    new_rgb = hsv_to_rgb(h, s, v)
    out = np.dstack([new_rgb, alpha])
    return Image.fromarray((out * 255.0).round().astype(np.uint8), "RGBA")


def main():
    if not os.path.isdir(SRC_SKIN):
        print("找不到内置形象目录:", SRC_SKIN)
        return 1

    manifest = json.load(open(os.path.join(SRC_SKIN, "skin.json"), encoding="utf-8"))
    manifest["id"] = "sakura"
    manifest["name"] = "樱花布丁"
    manifest["description"] = "示例形象包：把内置的奶油布丁换成樱花配色，用来演示导入流程。"
    manifest["version"] = 1

    tmp = tempfile.mkdtemp(prefix="gulupet-pack-")
    try:
        for name in manifest["states"]:
            for frame in manifest["states"][name]["frames"]:
                src = os.path.join(SRC_SKIN, frame)
                if not os.path.exists(src):
                    continue
                im = Image.open(src)
                rekolor(im).save(os.path.join(tmp, frame))
        with open(os.path.join(tmp, "skin.json"), "w", encoding="utf-8") as f:
            json.dump(manifest, f, ensure_ascii=False, indent=2)

        os.makedirs(OUT_DIR, exist_ok=True)
        if os.path.exists(OUT_ZIP):
            os.remove(OUT_ZIP)
        with zipfile.ZipFile(OUT_ZIP, "w", zipfile.ZIP_DEFLATED) as z:
            z.write(os.path.join(tmp, "skin.json"), "skin.json")
            for name in manifest["states"]:
                for frame in manifest["states"][name]["frames"]:
                    p = os.path.join(tmp, frame)
                    if os.path.exists(p):
                        z.write(p, frame)

        size = os.path.getsize(OUT_ZIP) / 1024.0
        print("示例形象包已生成: %s (%.0f KB)" % (OUT_ZIP, size))
        return 0
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
