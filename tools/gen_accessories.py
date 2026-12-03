"""为三套内置形象各生成一件配饰（围巾/领结/星形挂坠），并写进 skin.json。

配饰是独立的透明 PNG，锚点用归一化坐标（相对 512 画布），运行时由 PetWindow 叠加。
"""
import json
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SIZE = 512

ACC = {
    "cat": {
        "id": "scarf", "name": "红围巾", "file": "acc_scarf.png",
        "x": 0.0, "y": 0.0, "scale": 1.0, "rotation": -2,
        "main": (226, 87, 76, 255), "dark": (186, 62, 54, 255), "light": (245, 138, 124, 255),
        "type": "scarf",
    },
    "mint": {
        "id": "bow", "name": "绿领结", "file": "acc_bow.png",
        "x": 0.0, "y": 0.0, "scale": 1.0, "rotation": 0,
        "main": (58, 168, 122, 255), "dark": (40, 126, 92, 255), "light": (128, 214, 176, 255),
        "type": "bow",
    },
    "fox": {
        "id": "star", "name": "星星挂坠", "file": "acc_star.png",
        "x": 0.0, "y": 0.0, "scale": 1.0, "rotation": 8,
        "main": (247, 197, 88, 255), "dark": (206, 154, 52, 255), "light": (255, 229, 160, 255),
        "type": "star",
    },
}


def draw_scarf(d, cfg):
    # 项圈：一段向下弯的弧，贴合脖子
    pts = []
    import math
    for i in range(41):
        t = i / 40.0
        x = 168 + t * (344 - 168)
        y = 322 + math.sin(t * math.pi) * 34
        pts.append((x, y))
    d.line(pts, fill=cfg["main"], width=26, joint="curve")
    d.line(pts, fill=None, width=0)
    # 高光
    hi = [(x, y - 7) for (x, y) in pts]
    d.line(hi, fill=cfg["light"], width=3, joint="curve")
    # 吊坠
    d.polygon([(256 - 16, 372), (256 + 16, 372), (256, 408)], fill=cfg["main"])
    d.line([(256 - 16, 372), (256, 408), (256 + 16, 372)], fill=cfg["dark"], width=4)
    d.ellipse([248, 372, 264, 388], fill=cfg["light"])


def draw_bow(d, cfg):
    cx, cy = 256, 330
    d.polygon([(cx - 8, cy), (cx - 74, cy - 40), (cx - 74, cy + 40)], fill=cfg["main"])
    d.polygon([(cx + 8, cy), (cx + 74, cy - 40), (cx + 74, cy + 40)], fill=cfg["main"])
    d.polygon([(cx - 8, cy), (cx - 62, cy + 12), (cx - 54, cy + 40)], fill=cfg["dark"])
    d.polygon([(cx + 8, cy), (cx + 62, cy + 12), (cx + 54, cy + 40)], fill=cfg["dark"])
    d.ellipse([cx - 18, cy - 18, cx + 18, cy + 18], fill=cfg["light"], outline=cfg["dark"], width=4)


def draw_star(d, cfg):
    cx, cy, r = 256, 342, 52
    pts = []
    import math
    for i in range(10):
        ang = -math.pi / 2 + i * math.pi / 5
        rr = r if i % 2 == 0 else r * 0.44
        pts.append((cx + rr * math.cos(ang), cy + rr * math.sin(ang)))
    d.polygon(pts, fill=cfg["main"])
    d.line(pts + [pts[0]], fill=cfg["dark"], width=5)
    d.ellipse([cx - 10, cy - 26, cx + 4, cy - 12], fill=cfg["light"])


DRAW = {"scarf": draw_scarf, "bow": draw_bow, "star": draw_star}


def main():
    for skin_id, cfg in ACC.items():
        im = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
        d = ImageDraw.Draw(im)
        DRAW[cfg["type"]](d, cfg)
        out = os.path.join(ROOT, "assets", "skins", skin_id, cfg["file"])
        im.save(out)

        path = os.path.join(ROOT, "assets", "skins", skin_id, "skin.json")
        man = json.load(open(path, encoding="utf-8"))
        man["accessories"] = [{
            "id": cfg["id"],
            "name": cfg["name"],
            "image": cfg["file"],
            "x": cfg["x"],
            "y": cfg["y"],
            "scale": cfg["scale"],
            "rotation": cfg["rotation"],
        }]
        json.dump(man, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=2)
        print("%-5s -> %s (%s)" % (skin_id, cfg["file"], cfg["name"]))


if __name__ == "__main__":
    main()
