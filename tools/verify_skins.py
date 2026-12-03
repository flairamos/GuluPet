#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
verify_skins.py — 「咕噜桌宠」精灵图资源校验
============================================

对 assets/skins/<id>/ 逐项校验（任一失败即非零退出）：

  1. skin.json 合法 JSON，字段齐全、类型正确（键名与 tools/ART_SPEC.md 一致）；
  2. canvas = 512x512，anchor = (256,460)，display = 208x208；
  3. states 与规范一致（10 个状态、帧数一致、fps/loop 一致）；
  4. 清单里列出的每一帧都存在，且磁盘上没有清单未声明的多余 PNG；
  5. 每一帧：尺寸 512x512、模式 RGBA；
  6. 每一帧：非透明像素外接框 —— 脚底 y ∈ [452,468]，中心 x ∈ [246,266]；
  7. 每帧至少有不透明像素（非空帧），总宽高不超过画布。

用法：
    python tools/verify_skins.py            # 校验全部
    python tools/verify_skins.py --only cat
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets" / "skins"

CANVAS = 512
ANCHOR = (256, 460)
ALPHA_MIN = 8          # alpha >= 8 视为「非透明」像素
FOOT_RANGE = (452, 468)
CENTER_RANGE = (246, 266)

# 规范 §4：状态 → (帧数, fps, loop)
SPEC_STATES = {
    "idle": (8, 8, True),
    "walk": (8, 12, True),
    "sleep": (4, 3, True),
    "wake": (6, 12, False),
    "happy": (8, 12, False),
    "eat": (10, 12, False),
    "alarm": (8, 12, True),
    "drag": (4, 8, True),
    "sad": (4, 6, False),
    "jump": (8, 14, False),
}
STATE_ORDER = list(SPEC_STATES.keys())

MANIFEST_KEYS = {"id", "name", "description", "version", "canvas", "display",
                 "anchor", "hitAreas", "states"}


class Report:
    def __init__(self):
        self.fails = []
        self.checks = 0

    def ok(self, cond, msg):
        self.checks += 1
        if not cond:
            self.fails.append(msg)
        return cond

    def fail(self, msg):
        self.checks += 1
        self.fails.append(msg)


def bbox_of(path):
    im = Image.open(path)
    im.load()
    a = np.asarray(im.convert("RGBA"))[..., 3]
    ys, xs = np.nonzero(a >= ALPHA_MIN)
    if len(xs) == 0:
        return None, im
    return (int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())), im


def verify_skin(sid, rep):
    outdir = ASSETS / sid
    tag = f"[{sid}]"
    if not rep.ok(outdir.is_dir(), f"{tag} 目录不存在: {outdir}"):
        return None

    man_path = outdir / "skin.json"
    if not rep.ok(man_path.is_file(), f"{tag} 缺少 skin.json"):
        return None
    try:
        man = json.loads(man_path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as e:
        rep.fail(f"{tag} skin.json 不是合法 JSON: {e}")
        return None
    rep.ok(True, "")
    rep.ok(isinstance(man, dict), f"{tag} skin.json 顶层应为对象")
    rep.ok(MANIFEST_KEYS.issubset(man.keys()),
           f"{tag} skin.json 缺少键: {sorted(MANIFEST_KEYS - set(man.keys()))}")
    rep.ok(man.get("id") == sid, f"{tag} id 字段应为 '{sid}'，实际 {man.get('id')!r}")
    rep.ok(isinstance(man.get("name"), str) and man.get("name"),
           f"{tag} name 缺失")
    rep.ok(isinstance(man.get("description"), str) and man.get("description"),
           f"{tag} description 缺失")
    rep.ok(man.get("canvas") == {"width": CANVAS, "height": CANVAS},
           f"{tag} canvas 应为 {CANVAS}x{CANVAS}，实际 {man.get('canvas')}")
    rep.ok(man.get("anchor") == {"x": ANCHOR[0], "y": ANCHOR[1]},
           f"{tag} anchor 应为 {ANCHOR}，实际 {man.get('anchor')}")
    rep.ok(man.get("display") == {"width": 208, "height": 208},
           f"{tag} display 应为 208x208，实际 {man.get('display')}")

    hit = man.get("hitAreas") or {}
    rep.ok(isinstance(hit, dict) and hit, f"{tag} hitAreas 为空")
    for area, v in hit.items():
        good = (isinstance(v, dict)
                and set(v) == {"x", "y", "w", "h"}
                and all(isinstance(v[k], (int, float)) for k in v)
                and 0.0 <= v["x"] <= 1.0 and 0.0 <= v["y"] <= 1.0
                and 0.0 < v["w"] <= 1.0 and 0.0 < v["h"] <= 1.0
                and v["x"] + v["w"] <= 1.001 and v["y"] + v["h"] <= 1.001)
        rep.ok(good, f"{tag} hitAreas.{area} 归一化坐标非法: {v}")

    states = man.get("states")
    if not rep.ok(isinstance(states, dict), f"{tag} states 应为对象"):
        return None
    rep.ok(set(states) == set(SPEC_STATES),
           f"{tag} 状态集合不符，缺少 {sorted(set(SPEC_STATES) - set(states))}，"
           f"多余 {sorted(set(states) - set(SPEC_STATES))}")

    declared = set()
    total = 0
    worst_cx = (1e9, -1e9)
    worst_fy = (1e9, -1e9)
    for name in STATE_ORDER:
        st = states.get(name)
        if not rep.ok(isinstance(st, dict), f"{tag} 缺少状态 {name}"):
            continue
        n, fps, loop = SPEC_STATES[name]
        rep.ok(st.get("fps") == fps, f"{tag}.{name} fps 应为 {fps}，实际 {st.get('fps')}")
        rep.ok(st.get("loop") is loop,
               f"{tag}.{name} loop 应为 {loop}，实际 {st.get('loop')}")
        frames = st.get("frames")
        if not rep.ok(isinstance(frames, list), f"{tag}.{name} frames 应为数组"):
            continue
        rep.ok(len(frames) == n, f"{tag}.{name} 帧数应为 {n}，实际 {len(frames)}")
        for i, fn in enumerate(frames):
            want = f"{name}_{i:02d}.png"
            rep.ok(fn == want, f"{tag}.{name} 第 {i} 帧名应为 {want}，实际 {fn!r}")
            p = outdir / fn
            declared.add(fn)
            if not rep.ok(p.is_file(), f"{tag} 缺少帧文件 {fn}"):
                continue
            total += 1
            bb, im = bbox_of(p)
            rep.ok(im.size == (CANVAS, CANVAS),
                   f"{tag}/{fn} 尺寸应为 {CANVAS}x{CANVAS}，实际 {im.size}")
            rep.ok(im.mode == "RGBA", f"{tag}/{fn} 模式应为 RGBA，实际 {im.mode}")
            if not rep.ok(bb is not None, f"{tag}/{fn} 全透明（空帧）"):
                continue
            cx = (bb[0] + bb[2]) / 2.0
            fy = bb[3]
            width = bb[2] - bb[0] + 1
            height = bb[3] - bb[1] + 1
            rep.ok(CENTER_RANGE[0] <= cx <= CENTER_RANGE[1],
                   f"{tag}/{fn} 中心 x={cx:.1f} 超出 {CENTER_RANGE}")
            rep.ok(FOOT_RANGE[0] <= fy <= FOOT_RANGE[1],
                   f"{tag}/{fn} 脚底 y={fy} 超出 {FOOT_RANGE}")
            rep.ok(width <= CANVAS and height <= CANVAS,
                   f"{tag}/{fn} 外接框超出画布 ({width}x{height})")
            worst_cx = (min(worst_cx[0], cx), max(worst_cx[1], cx))
            worst_fy = (min(worst_fy[0], fy), max(worst_fy[1], fy))

    on_disk = {p.name for p in outdir.glob("*.png")}
    extra = sorted(on_disk - declared)
    rep.ok(not extra, f"{tag} 存在清单未声明的 PNG: {extra}")
    missing = sorted(declared - on_disk)
    rep.ok(not missing, f"{tag} 清单声明但磁盘缺失: {missing}")
    return dict(frames=total, cx=worst_cx, fy=worst_fy,
                states=len(states), extra=extra)


def main(argv=None):
    ap = argparse.ArgumentParser(description="校验咕噜桌宠精灵图资源")
    ap.add_argument("--only", default=None, help="只校验指定形象 id")
    args = ap.parse_args(argv)
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

    ids = [args.only] if args.only else ["cat", "mint", "fox"]
    rep = Report()
    print("=" * 72)
    print("咕噜桌宠 · 精灵图校验 (canvas %dx%d, anchor %s)" % (CANVAS, CANVAS, ANCHOR))
    print("=" * 72)

    results = {}
    for sid in ids:
        nf0 = len(rep.fails)
        res = verify_skin(sid, rep)
        results[sid] = res
        status = "PASS" if len(rep.fails) == nf0 else "FAIL"
        if res:
            print(f"  {sid:5s} {status}  状态 {res['states']:2d}/10  帧 {res['frames']:3d}  "
                  f"centerX {res['cx'][0]:.1f}..{res['cx'][1]:.1f}  "
                  f"footY {res['fy'][0]}..{res['fy'][1]}")
        else:
            print(f"  {sid:5s} {status}  (清单或目录缺失)")

    # 跨形象一致性
    if len(results) > 1 and all(results.values()):
        tot = sum(r["frames"] for r in results.values())
        print(f"  -- 合计 {tot} 帧 / {len(results)} 套形象")
        names = set()
        for sid in ids:
            mp = ASSETS / sid / "skin.json"
            if mp.is_file():
                names.add(json.loads(mp.read_text(encoding="utf-8")).get("name"))
        rep.ok(len(names) == len(ids), "三套形象 name 不应重复")

    print("-" * 72)
    if rep.fails:
        print(f"FAILED: {len(rep.fails)} 项不通过 / 共 {rep.checks} 项检查")
        for m in rep.fails[:40]:
            print("   x " + m)
        if len(rep.fails) > 40:
            print(f"   ... 另有 {len(rep.fails) - 40} 项")
        return 1
    print(f"PASSED: 全部 {rep.checks} 项检查通过 "
          f"(尺寸/清单/帧数/脚底锚点/水平中心)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
