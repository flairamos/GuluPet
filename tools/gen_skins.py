#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
gen_skins.py — 「咕噜桌宠」程序化精灵图生成器
=============================================

全部资源用 Python + Pillow + numpy 代码绘制，不使用任何外部图片 / 字体 / 网络素材。

流程（严格遵守 tools/ART_SPEC.md）：
  1. 在 4 倍分辨率 (1024x1024) 的图层上用「形状 + 渐变 + 内外阴影 + 同族描边」绘制；
  2. 每一帧 = 地面柔和阴影 + 角色（尾巴 / 身体 / 头 / 前景肢体）+ 情绪特效；
  3. 预乘 alpha 后 LANCZOS 下采样到 256x256，避免透明像素色溢出导致的毛边；
  4. 写出 assets/skins/<id>/ 下的全部帧与 skin.json，并生成 contact sheet。

用法：
    python tools/gen_skins.py              # 生成全部形象
    python tools/gen_skins.py --only cat   # 只生成一套
    python tools/gen_skins.py --report     # 额外打印每帧外接框（自检用）

输出幂等：同样的代码重复运行，生成的文件字节完全一致（PNG 不含时间戳）。
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
import time
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

# ----------------------------------------------------------------------------
# 全局常量
# ----------------------------------------------------------------------------

CANVAS = 512               # 单帧输出尺寸（规范：512x512 RGBA）
DESIGN = 256.0             # 设计坐标系边长：所有几何常量都按 256 空间书写
SS = 8                     # 设计 px → 绘制 px（256*8 = 2048，即输出分辨率的 4 倍）
BIG = int(DESIGN * SS)     # 绘制分辨率 2048
GROUND = 230.0             # 脚底着地线 y（设计坐标；输出为 460）

ALPHA_CUT = 8              # 全图 alpha 低于此值直接归零（稳定外接框，肉眼不可见）

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets" / "skins"

TAU = math.pi * 2.0


# ----------------------------------------------------------------------------
# 数学 / 颜色小工具
# ----------------------------------------------------------------------------

def clamp(v, lo, hi):
    return lo if v < lo else (hi if v > hi else v)


def lerp(a, b, t):
    return a + (b - a) * t


def smoothstep(t):
    t = np.clip(t, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def cosd(a):
    return math.cos(math.radians(a))


def sind(a):
    return math.sin(math.radians(a))


def rot_pt(x, y, cx, cy, deg):
    """把点 (x, y) 绕 (cx, cy) 旋转 deg 度（屏幕坐标，y 向下）。"""
    if deg == 0.0:
        return (x, y)
    a = math.radians(deg)
    ca, sa = math.cos(a), math.sin(a)
    dx, dy = x - cx, y - cy
    return (cx + dx * ca - dy * sa, cy + dx * sa + dy * ca)


def rot_pts(pts, cx, cy, deg):
    return [rot_pt(x, y, cx, cy, deg) for (x, y) in pts]


def mixc(a, b, t):
    """两个颜色线性插值。"""
    return (lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t))


def shade(c, f):
    return (clamp(c[0] * f, 0, 255), clamp(c[1] * f, 0, 255), clamp(c[2] * f, 0, 255))


def tint(c, t):
    """向白色靠拢 t。"""
    return mixc(c, (255.0, 255.0, 255.0), t)


def hexc(h):
    h = h.lstrip("#")
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16))


# ----------------------------------------------------------------------------
# 形状系统
#
# 形状用元组描述，坐标一律是「最终像素」坐标（脚本内部再乘 SS）：
#   ('e',   cx, cy, rx, ry)            椭圆
#   ('re',  cx, cy, rx, ry, deg)       旋转椭圆
#   ('poly', [(x, y), ...])            多边形
#   ('cap', x0, y0, x1, y1, r)         胶囊（粗线段 + 圆头）
#   ('path', [(x, y), ...], w)         折线（圆头圆角）
#   ('rr',  x0, y0, x1, y1, r)         圆角矩形
# ----------------------------------------------------------------------------

def _ellipse_pts(cx, cy, rx, ry, deg=0.0, n=64):
    pts = []
    for i in range(n):
        a = TAU * i / n
        x = cx + rx * math.cos(a)
        y = cy + ry * math.sin(a)
        if deg:
            x, y = rot_pt(x, y, cx, cy, deg)
        pts.append((x, y))
    return pts


def shape_bbox(sh):
    k = sh[0]
    if k == "e":
        _, cx, cy, rx, ry = sh
        return (cx - rx, cy - ry, cx + rx, cy + ry)
    if k == "re":
        _, cx, cy, rx, ry, deg = sh
        pts = _ellipse_pts(cx, cy, rx, ry, deg, 24)
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        return (min(xs), min(ys), max(xs), max(ys))
    if k == "poly":
        pts = sh[1]
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        return (min(xs), min(ys), max(xs), max(ys))
    if k == "cap":
        _, x0, y0, x1, y1, r = sh
        return (min(x0, x1) - r, min(y0, y1) - r, max(x0, x1) + r, max(y0, y1) + r)
    if k == "path":
        pts = sh[1]
        w = sh[2] * 0.5
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        return (min(xs) - w, min(ys) - w, max(xs) + w, max(ys) + w)
    if k == "rr":
        _, x0, y0, x1, y1, r = sh
        return (x0, y0, x1, y1)
    raise ValueError(k)


def offset_poly(pts, g):
    """把凸多边形沿外法线方向外扩 g（用于描边的「加粗版」轮廓）。"""
    n = len(pts)
    if n < 3 or g <= 0:
        return list(pts)
    cx = sum(p[0] for p in pts) / n
    cy = sum(p[1] for p in pts) / n
    out = []
    for i in range(n):
        px, py = pts[i]
        ax, ay = pts[i - 1]
        bx, by = pts[(i + 1) % n]
        # 两条邻边的单位向量
        d1x, d1y = px - ax, py - ay
        d2x, d2y = bx - px, by - py
        l1 = math.hypot(d1x, d1y) or 1.0
        l2 = math.hypot(d2x, d2y) or 1.0
        d1x, d1y = d1x / l1, d1y / l1
        d2x, d2y = d2x / l2, d2y / l2
        # 法线（取背离质心的一侧）
        n1 = (-d1y, d1x)
        if n1[0] * (px - cx) + n1[1] * (py - cy) < 0:
            n1 = (-n1[0], -n1[1])
        n2 = (-d2y, d2x)
        if n2[0] * (px - cx) + n2[1] * (py - cy) < 0:
            n2 = (-n2[0], -n2[1])
        bxv, byv = n1[0] + n2[0], n1[1] + n2[1]
        bl = math.hypot(bxv, byv) or 1.0
        bxv, byv = bxv / bl, byv / bl
        k = bxv * n1[0] + byv * n1[1]
        k = max(k, 0.34)
        m = min(g / k, g * 2.2)
        out.append((px + bxv * m, py + byv * m))
    return out


def _draw_shape(d, sh, ox, oy, g=0.0):
    """在 PIL Draw 上画形状；g > 0 时画「外扩版」（描边）。"""
    k = sh[0]
    S = SS

    def PX(x, y):
        return ((x - ox) * S, (y - oy) * S)

    if k == "e":
        _, cx, cy, rx, ry = sh
        x0, y0 = PX(cx - rx - g, cy - ry - g)
        x1, y1 = PX(cx + rx + g, cy + ry + g)
        d.ellipse([x0, y0, x1, y1], fill=255)
    elif k == "re":
        _, cx, cy, rx, ry, deg = sh
        pts = _ellipse_pts(cx, cy, rx + g, ry + g, deg)
        d.polygon([PX(x, y) for (x, y) in pts], fill=255)
    elif k == "poly":
        pts = sh[1]
        if g > 0:
            pts = offset_poly(pts, g)
        d.polygon([PX(x, y) for (x, y) in pts], fill=255)
        if g > 0:
            for (x, y) in sh[1]:
                x0, y0 = PX(x - g, y - g)
                x1, y1 = PX(x + g, y + g)
                d.ellipse([x0, y0, x1, y1], fill=255)
    elif k == "cap":
        _, x0, y0, x1, y1, r = sh
        r = r + g
        a = PX(x0, y0)
        b = PX(x1, y1)
        d.line([a, b], fill=255, width=max(1, int(round(2 * r * S))))
        for (x, y) in (a, b):
            rr = r * S
            d.ellipse([x - rr, y - rr, x + rr, y + rr], fill=255)
    elif k == "path":
        pts = sh[1]
        w = sh[2] + 2 * g
        wpx = max(1, int(round(w * S)))
        xy = [PX(x, y) for (x, y) in pts]
        d.line(xy, fill=255, width=wpx, joint="curve")
        rr = w * 0.5 * S
        for (x, y) in xy:
            d.ellipse([x - rr, y - rr, x + rr, y + rr], fill=255)
    elif k == "rr":
        _, x0, y0, x1, y1, r = sh
        a = PX(x0 - g, y0 - g)
        b = PX(x1 + g, y1 + g)
        d.rounded_rectangle([a[0], a[1], b[0], b[1]],
                            radius=max(0.0, (r + g) * S), fill=255)
    else:
        raise ValueError(k)


def poly_arc(cx, cy, rx, ry, a0, a1, n=16):
    """角度采样（度，0=右，90=下）→ 折线点。"""
    pts = []
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        pts.append((cx + rx * math.cos(a), cy + ry * math.sin(a)))
    return pts


def bezier(p0, p1, p2, p3, n=18):
    out = []
    for i in range(n + 1):
        t = i / n
        mt = 1 - t
        x = (mt ** 3 * p0[0] + 3 * mt * mt * t * p1[0]
             + 3 * mt * t * t * p2[0] + t ** 3 * p3[0])
        y = (mt ** 3 * p0[1] + 3 * mt * mt * t * p1[1]
             + 3 * mt * t * t * p2[1] + t ** 3 * p3[1])
        out.append((x, y))
    return out


# ----------------------------------------------------------------------------
# Part —— 一个独立可绘制图层
# ----------------------------------------------------------------------------

def _blend_over(col, adst, scol, sa):
    """直通 alpha 的「源 over 目标」混合。"""
    oa = sa + adst * (1.0 - sa)
    safe = np.maximum(oa, 1e-5)
    oc = (scol * sa[..., None] + col * (adst * (1.0 - sa))[..., None]) / safe[..., None]
    return oc, oa


class Part:
    """一个部件：轮廓（可带描边）+ 垂直渐变 + 体积阴影 + 装饰。"""

    def __init__(self, stroke=None, sw=3.0, fill=(220, 220, 220),
                 top=None, bottom=None, shadow=0.42, light=0.30,
                 rim=0.55, opacity=1.0):
        self.sil = []
        self.dec = []
        self.stroke = stroke
        self.sw = sw
        self.fill = fill
        self.top = top
        self.bottom = bottom
        self.shadow = shadow
        self.light = light
        self.rim = rim
        self.opacity = opacity
        self._rendered = None

    # -- 构造 ---------------------------------------------------------------
    def add(self, *shapes):
        self.sil.extend(shapes)
        return self

    def decor(self, shapes, color, alpha=255, feather=0.0, clip=True,
              grad=None, under_stroke=False):
        if isinstance(shapes, tuple) and shapes and isinstance(shapes[0], str):
            shapes = [shapes]
        self.dec.append(dict(shapes=list(shapes), color=color, alpha=alpha,
                             feather=feather, clip=clip, grad=grad,
                             under_stroke=under_stroke))
        return self

    # -- 渲染 ---------------------------------------------------------------
    def render(self):
        if self._rendered is not None:
            return self._rendered

        allsh = list(self.sil) + [sh for d in self.dec for sh in d["shapes"]]
        x0, y0, x1, y1 = 1e9, 1e9, -1e9, -1e9
        for sh in allsh:
            b = shape_bbox(sh)
            x0 = min(x0, b[0]); y0 = min(y0, b[1])
            x1 = max(x1, b[2]); y1 = max(y1, b[3])
        pad = (self.sw if self.stroke is not None else 0.0) + 2.0
        for d in self.dec:
            pad = max(pad, d["feather"] * 2.5 + 2.0)
        x0 = max(0.0, x0 - pad); y0 = max(0.0, y0 - pad)
        x1 = min(DESIGN, x1 + pad); y1 = min(DESIGN, y1 + pad)
        ox = int(math.floor(x0 * SS)); oy = int(math.floor(y0 * SS))
        W = int(math.ceil(x1 * SS)) - ox
        H = int(math.ceil(y1 * SS)) - oy
        if W <= 1 or H <= 1:
            self._rendered = (None, 0, 0)
            return self._rendered

        sil = Image.new("L", (W, H), 0)
        ds = ImageDraw.Draw(sil)
        for sh in self.sil:
            _draw_shape(ds, sh, ox / SS, oy / SS, 0.0)

        fat = None
        if self.stroke is not None and self.sw > 0 and self.sil:
            fat = Image.new("L", (W, H), 0)
            df = ImageDraw.Draw(fat)
            for sh in self.sil:
                _draw_shape(df, sh, ox / SS, oy / SS, self.sw)

        m = np.asarray(sil, dtype=np.float32) / 255.0
        f = (np.asarray(fat, dtype=np.float32) / 255.0) if fat is not None else m
        h, w = m.shape
        if h < 2 or w < 2:
            self._rendered = (None, 0, 0)
            return self._rendered

        def shift(arr, ddx, ddy):
            out = np.zeros_like(arr)
            hh, ww = arr.shape
            dx0 = int(round(ddx)); dy0 = int(round(ddy))
            sx0 = max(0, -dx0); sx1 = min(ww, ww - dx0)
            sy0 = max(0, -dy0); sy1 = min(hh, hh - dy0)
            if sx1 <= sx0 or sy1 <= sy0:
                return out
            out[sy0 + dy0:sy1 + dy0, sx0 + dx0:sx1 + dx0] = arr[sy0:sy1, sx0:sx1]
            return out

        def blur_arr(arr, rad):
            rad = max(0.5, rad)
            im = Image.fromarray(np.clip(arr * 255.0, 0, 255).astype(np.uint8), "L")
            im = im.filter(ImageFilter.GaussianBlur(rad))
            return np.asarray(im, dtype=np.float32) / 255.0

        # ---- 光照 / 内阴影 / 轮廓光：先汇总成 3 个标量场，再一次性套用到 RGB ----
        yy = (np.arange(h, dtype=np.float32) / max(1.0, h - 1.0))[:, None]
        xx = (np.arange(w, dtype=np.float32) / max(1.0, w - 1.0))[None, :]
        dist = np.sqrt(((xx - 0.30) / 1.15) ** 2 + ((yy - 0.16) / 0.92) ** 2)
        lit = np.clip(1.0 - dist, 0.0, 1.0) ** 1.9

        r = max(3.0, 0.075 * min(h, w))
        band = np.clip(np.clip(m - shift(m, 0.0, -r), 0, 1)
                       + 0.55 * np.clip(m - shift(m, -r * 0.75, 0.0), 0, 1), 0, 1)
        band = blur_arr(band, r * 0.42)
        rim = blur_arr(np.clip(m - shift(m, r * 0.62, r * 0.52), 0, 1), r * 0.34)

        L = lit * self.light
        S = band * self.shadow
        R = rim * self.rim * 0.55
        k1 = (1.0 - S) * (1.0 - R)
        mul = (1.0 - L) * k1
        addl = L * k1 + R
        adds = S * (1.0 - R)

        top = self.top if self.top is not None else tint(self.fill, 0.18)
        bot = self.bottom if self.bottom is not None else shade(self.fill, 0.80)
        ty = smoothstep(yy * 0.92 + 0.04)[:, :, None]
        c0 = np.array(top, dtype=np.float32)
        c1 = np.array(bot, dtype=np.float32)
        ramp = (c0[None, None, :] * (1.0 - ty) + c1[None, None, :] * ty)
        scol = shade(bot, 0.62)
        rgb = (np.broadcast_to(ramp, (h, w, 3)) * mul[..., None]
               + addl[..., None] * 255.0
               + adds[..., None] * np.array(scol, dtype=np.float32)[None, None, :])
        rgb = np.clip(rgb, 0, 255)

        # ---- 主体与描边：主体覆盖描边环 ----
        if self.stroke is not None and self.sw > 0:
            stc = np.array(self.stroke, dtype=np.float32)[None, None, :]
            mm = np.clip(m, 0, 1)[..., None]
            col = rgb * mm + stc * (1.0 - mm)
            adst = np.clip(f, 0, 1)
        else:
            col = rgb.copy()
            adst = np.clip(m, 0, 1)

        # ---- 装饰：只在装饰自身 bbox 内做混合，避免整层 numpy 运算 ----
        for d in self.dec:
            bx0, by0, bx1, by1 = 1e9, 1e9, -1e9, -1e9
            for sh in d["shapes"]:
                b = shape_bbox(sh)
                bx0 = min(bx0, b[0]); by0 = min(by0, b[1])
                bx1 = max(bx1, b[2]); by1 = max(by1, b[3])
            fp = d["feather"] * 2.2 + 2.0
            lx0 = int(max(0, math.floor((bx0 - fp) * SS) - ox))
            ly0 = int(max(0, math.floor((by0 - fp) * SS) - oy))
            lx1 = int(min(W, math.ceil((bx1 + fp) * SS) - ox))
            ly1 = int(min(H, math.ceil((by1 + fp) * SS) - oy))
            if lx1 <= lx0 or ly1 <= ly0:
                continue
            dm = Image.new("L", (lx1 - lx0, ly1 - ly0), 0)
            ddr = ImageDraw.Draw(dm)
            for sh in d["shapes"]:
                _draw_shape(ddr, sh, (ox + lx0) / SS, (oy + ly0) / SS, 0.0)
            if d["feather"] > 0:
                dm = dm.filter(ImageFilter.GaussianBlur(d["feather"] * SS * 0.55))
            a = np.asarray(dm, dtype=np.float32) / 255.0
            a *= (d["alpha"] / 255.0)
            if d["clip"]:
                a *= m[ly0:ly1, lx0:lx1]
            if a.max() <= 0.002:
                continue
            sub_col = col[ly0:ly1, lx0:lx1]
            sub_a = adst[ly0:ly1, lx0:lx1]
            if d["grad"] is not None:
                gc0 = np.array(d["grad"][0], np.float32)
                gc1 = np.array(d["grad"][1], np.float32)
                g = (gc0[None, None, :] * (1.0 - ty[ly0:ly1])
                     + gc1[None, None, :] * ty[ly0:ly1])
                dcol = np.broadcast_to(g, sub_col.shape)
            else:
                dcol = np.array(d["color"], np.float32)
            oa = a + sub_a * (1.0 - a)
            safe = np.maximum(oa, 1e-5)
            oc = (dcol * a[..., None]
                  + sub_col * (sub_a * (1.0 - a))[..., None]) / safe[..., None]
            col[ly0:ly1, lx0:lx1] = oc
            adst[ly0:ly1, lx0:lx1] = oa

        if self.opacity < 1.0:
            adst = adst * self.opacity
        out = np.zeros((h, w, 4), dtype=np.uint8)
        rgbn = np.clip(col, 0, 255)
        rgbn[adst < 0.004] = 0
        out[..., :3] = rgbn.astype(np.uint8)
        out[..., 3] = np.clip(adst * 255.0, 0, 255).astype(np.uint8)
        self._rendered = (np.ascontiguousarray(out), ox, oy)
        return self._rendered


def paste_part(dst, part):
    arr, ox, oy = part.render()
    if arr is None:
        return
    h, w = arr.shape[:2]
    sx0 = max(0, -ox); sy0 = max(0, -oy)
    dx = max(0, ox); dy = max(0, oy)
    ww = min(w - sx0, BIG - dx)
    hh = min(h - sy0, BIG - dy)
    if ww <= 0 or hh <= 0:
        return
    sub = Image.fromarray(arr[sy0:sy0 + hh, sx0:sx0 + ww], "RGBA")
    dst.alpha_composite(sub, (dx, dy))


# ----------------------------------------------------------------------------
# 特效小零件
# ----------------------------------------------------------------------------

def heart_pts(cx, cy, r, rot=0.0):
    pts = []
    for i in range(44):
        t = TAU * i / 44
        x = 16 * math.sin(t) ** 3
        y = -(13 * math.cos(t) - 5 * math.cos(2 * t) - 2 * math.cos(3 * t)
              - math.cos(4 * t))
        x, y = rot_pt(x, y, 0.0, 0.0, rot)
        pts.append((cx + x * r / 15.0, cy + y * r / 15.0))
    return pts


def star_pts(cx, cy, r, n=4, inner=0.36, rot=-90.0):
    pts = []
    for i in range(2 * n):
        a = math.radians(rot + i * 180.0 / n)
        rr = r if i % 2 == 0 else r * inner
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return pts


def leaf_pts(cx, cy, ln, wd, ang, n=9):
    """从 (cx, cy) 沿 ang 方向生长、长 ln 宽 wd 的叶片轮廓。"""
    pts = []
    for k in range(n + 1):
        t = k / n
        pts.append((ln * t, -wd * 0.5 * math.sin(math.pi * t)))
    for k in range(n + 1):
        t = 1.0 - k / n
        pts.append((ln * t, wd * 0.5 * math.sin(math.pi * t)))
    ca, sa = cosd(ang), sind(ang)
    return [(cx + x * ca - y * sa, cy + x * sa + y * ca) for (x, y) in pts]


def z_pts(cx, cy, s, rot=0.0):
    pts = [(cx - s, cy - s), (cx + s, cy - s), (cx - s, cy + s), (cx + s, cy + s)]
    return rot_pts(pts, cx, cy, rot)


# ----------------------------------------------------------------------------
# 骨架参数（三套形象共用，保证比例一致）
# ----------------------------------------------------------------------------

RIG = dict(
    cx=128.0,
    head_cy=103.0, head_rx=58.5, head_ry=51.0,
    neck=(128.0, 152.0),
    body_cy=184.0, body_rx=52.0, body_ry=39.0,
    foot_y=215.7, foot_dx=23.0, foot_rx=16.0, foot_ry=11.5,
    arm_dx=44.0, arm_y=172.0, arm_len=26.0, arm_r=10.5,
    eye_dx=24.0, eye_cy=105.0, eye_rx=14.5, eye_ry=16.5,
    mouth_y=134.0, blush_dx=43.0, blush_y=119.0,
)


class Gulu:
    """「咕噜」骨架：头 / 身 / 手脚 / 五官 / 姿态。各形象只覆写配色与特征部件。"""

    sid = "base"
    name = "咕噜"
    desc = ""

    pal = dict(
        body_top=(249, 220, 166),
        body_bot=(233, 184, 113),
        belly=(255, 246, 228),
        outline=(138, 85, 39),
        ear_in=(247, 183, 183),
        blush=(255, 138, 156),
        eye=(58, 36, 18),
        stripe=(223, 163, 94),
        tip=(253, 235, 200),
        nose=(196, 122, 112),
        mouth=(122, 66, 44),
        tongue=(255, 156, 168),
        trim=(255, 255, 255),
        fx=(255, 138, 170),
    )

    # ---- 姿态变换 ---------------------------------------------------------
    def head_c(self, p):
        return (RIG["cx"], RIG["head_cy"] + p["HEAD_DY"])

    def hx(self, p, x, y):
        """头部局部参考坐标 → 世界坐标（随头部缩放）。"""
        c = self.head_c(p)
        s = p["HEAD_S"]
        return (c[0] + (x - RIG["cx"]) * s, c[1] + (y - RIG["head_cy"]) * s)

    def body_c(self, p):
        return (RIG["cx"], RIG["body_cy"] + p["BODY_DY"])

    def bx(self, p, x, y):
        c = self.body_c(p)
        return (c[0] + (x - RIG["cx"]) * p["BODY_SX"],
                c[1] + (y - RIG["body_cy"]) * p["BODY_SY"])

    def hs(self, p, v):
        return v * p["HEAD_S"]

    # ---- 部件 -------------------------------------------------------------
    def ear_geo(self, side, p):
        """返回一只耳朵的 (根部, 上方向单位向量, 缩放)。side=-1 左, +1 右。"""
        cfg = self.ear_cfg
        ang = (cfg["out"] + p["EAR_" + ("L" if side < 0 else "R")]
               + 66.0 * p["EAR_DROOP"])
        s = p["HEAD_S"]
        root = self.hx(p, RIG["cx"] + side * cfg["dx"], cfg["y"])
        return root, (side * sind(ang), -cosd(ang)), s

    def ear_parts(self, p):
        pal = self.pal
        cfg = self.ear_cfg
        part = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.40, light=0.36)
        inners = []
        for side in (-1, 1):
            root, u, s = self.ear_geo(side, p)
            w = cfg["w"] * s * (1.0 - 0.10 * p["EAR_DROOP"])
            h = cfg["h"] * s * (1.0 - 0.34 * p["EAR_DROOP"])
            perp = (-u[1], u[0])
            bl = (root[0] - perp[0] * w, root[1] - perp[1] * w)
            br = (root[0] + perp[0] * w, root[1] + perp[1] * w)
            tip = (root[0] + u[0] * h, root[1] + u[1] * h)
            part.add(("poly", self.round_triangle(bl, tip, br, cfg["rnd"] * s)))
            inners.append(("poly", self.round_triangle(
                (root[0] - perp[0] * w * self.ear_in_w + u[0] * h * 0.20,
                 root[1] - perp[1] * w * 0.50 + u[1] * h * 0.16),
                (root[0] + u[0] * h * self.ear_in_h, root[1] + u[1] * h * self.ear_in_h),
                (root[0] + perp[0] * w * self.ear_in_w + u[0] * h * 0.20,
                 root[1] + perp[1] * w * 0.50 + u[1] * h * 0.16),
                cfg["rnd"] * s * 0.8)))
        part.decor(inners, pal["ear_in"], alpha=self.ear_inner_alpha, feather=1.2)
        return [part]

    def tail_xf(self, p, *pts):
        """尾巴控制点：绕根部摆动 + 下垂。"""
        root = pts[0]
        ang = p["TAIL_SW"] + 32.0 * p["TAIL_DROP"]
        k = 1.0 - 0.28 * p["TAIL_DROP"]
        out = []
        for q in pts:
            x = root[0] + (q[0] - root[0]) * k
            y = root[1] + (q[1] - root[1]) * k
            out.append(rot_pt(x, y, root[0], root[1], ang))
        return out

    @staticmethod
    def round_triangle(a, b, c, r):
        """用圆弧把三角形三个角磨圆，返回多边形点列。"""
        pts = [a, b, c]
        out = []
        n = len(pts)
        for i in range(n):
            p_prev = pts[i - 1]
            p_cur = pts[i]
            p_next = pts[(i + 1) % n]
            v1 = (p_prev[0] - p_cur[0], p_prev[1] - p_cur[1])
            v2 = (p_next[0] - p_cur[0], p_next[1] - p_cur[1])
            l1 = math.hypot(*v1) or 1.0
            l2 = math.hypot(*v2) or 1.0
            rr = min(r, l1 * 0.45, l2 * 0.45)
            q1 = (p_cur[0] + v1[0] / l1 * rr, p_cur[1] + v1[1] / l1 * rr)
            q2 = (p_cur[0] + v2[0] / l2 * rr, p_cur[1] + v2[1] / l2 * rr)
            out.append(q1)
            # 二次贝塞尔近似圆角
            for k in range(1, 6):
                t = k / 6.0
                mt = 1 - t
                out.append((mt * mt * q1[0] + 2 * mt * t * p_cur[0] + t * t * q2[0],
                            mt * mt * q1[1] + 2 * mt * t * p_cur[1] + t * t * q2[1]))
            out.append(q2)
        return out

    def head_part(self, p):
        pal = self.pal
        c = self.head_c(p)
        s = p["HEAD_S"]
        part = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.40, light=0.26)
        part.add(("e", c[0], c[1], RIG["head_rx"] * s, RIG["head_ry"] * s))
        self.head_decor(part, p)
        return part

    def head_decor(self, part, p):
        pass

    def body_parts(self, p):
        pal = self.pal
        c = self.body_c(p)
        out = []
        body = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.46, light=0.24)
        body.add(("e", c[0], c[1],
                  RIG["body_rx"] * p["BODY_SX"], RIG["body_ry"] * p["BODY_SY"]))
        bx, by = self.bx(p, RIG["cx"], 190.0)
        body.decor(("e", bx, by,
                    RIG["body_rx"] * 0.60 * p["BODY_SX"],
                    RIG["body_ry"] * 0.64 * p["BODY_SY"]),
                   pal["belly"], alpha=255, feather=2.0)
        out.append(body)
        return out

    def foot_parts(self, p):
        pal = self.pal
        part = Part(stroke=pal["outline"], sw=self.sw_limb,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.42, light=0.30)
        for side in (-1, 1):
            dx, lift, rot = p["FOOT_" + ("L" if side < 0 else "R")]
            cx = RIG["cx"] + side * RIG["foot_dx"] + dx
            cy = RIG["foot_y"] - lift
            part.add(("re", cx, cy, RIG["foot_rx"], RIG["foot_ry"], rot))
        return part

    def arm_parts(self, p):
        pal = self.pal
        part = Part(stroke=pal["outline"], sw=self.sw_limb,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.40, light=0.32)
        for side in (-1, 1):
            ang = p["ARM_" + ("L" if side < 0 else "R")]
            sh = self.bx(p, RIG["cx"] + side * RIG["arm_dx"], RIG["arm_y"])
            ux = sind(ang) * side
            uy = cosd(ang)
            hand = (sh[0] + ux * RIG["arm_len"], sh[1] + uy * RIG["arm_len"])
            part.add(("cap", sh[0], sh[1], hand[0], hand[1], RIG["arm_r"]))
            part.add(("e", hand[0], hand[1],
                      RIG["arm_r"] * 1.14, RIG["arm_r"] * 1.10))
        return part

    # ---- 脸部 -------------------------------------------------------------
    def face_parts(self, p):
        pal = self.pal
        s = p["HEAD_S"]
        style = p["EYE"]
        look = p["EYE_LOOK"]
        out = []
        centers = [self.hx(p, RIG["cx"] + side * RIG["eye_dx"] + look[0],
                           RIG["eye_cy"] + look[1]) for side in (-1, 1)]
        if style in ("happy", "closed", "sleep"):
            part = Part(stroke=None, fill=pal["eye"], shadow=0.0, light=0.0,
                        rim=0.0)
            for (px, py) in centers:
                if style == "happy":
                    pts = poly_arc(px, py + 5.0 * s, 13.6 * s, 9.6 * s, 198, 342, 14)
                else:
                    pts = poly_arc(px, py - 4.0 * s, 13.2 * s, 8.4 * s, 200, 340, 14)
                part.add(("path", pts, 3.6 * s))
            out.append(part)
        else:
            out.append(self.make_eyes(centers, s, style, pal))

        blush = Part(stroke=None, fill=pal["blush"], shadow=0.0, light=0.0)
        for side in (-1, 1):
            bx, by = self.hx(p, RIG["cx"] + side * RIG["blush_dx"], RIG["blush_y"])
            blush.decor(("e", bx, by, self.hs(p, 11.0), self.hs(p, 7.6)),
                        pal["blush"], alpha=int(104 * p["BLUSH"]),
                        feather=2.6, clip=False)
        out.append(blush)
        out.extend(self.mouth_parts(p))
        return out

    def make_eyes(self, centers, s, style, pal):
        rx = RIG["eye_rx"] * s
        ry = RIG["eye_ry"] * s
        hi = 1.0
        dy = 0.0
        if style == "wide":
            rx *= 1.07; ry *= 1.12; hi = 0.92
        elif style == "half":
            ry *= 0.62
            dy = RIG["eye_ry"] * s * 0.34
        elif style == "sad":
            ry *= 0.94
            dy = 1.2 * s
        part = Part(stroke=None, fill=pal["eye"], shadow=0.0, light=0.0, rim=0.0)
        main, sec = [], []
        for (px, py) in centers:
            cy = py + dy
            part.add(("e", px, cy, rx, ry))
            main.append(("e", px - rx * 0.36, cy - ry * 0.40,
                         rx * 0.30 * hi, ry * 0.27 * hi))
            sec.append(("e", px + rx * 0.30, cy + ry * 0.34,
                        rx * 0.16 * hi, ry * 0.15 * hi))
        part.decor(main, (255, 255, 255), alpha=255)
        part.decor(sec, (255, 255, 255), alpha=214)
        return part

    def mouth_parts(self, p):
        pal = self.pal
        s = p["HEAD_S"]
        mx, my = self.hx(p, RIG["cx"], RIG["mouth_y"] + p["MOUTH_DY"])
        out = []
        m = p["MOUTH"]
        if m == "smile":
            pts = poly_arc(mx, my - 2.6 * s, 6.4 * s, 4.6 * s, 20, 160, 12)
            part = Part(stroke=None, fill=pal["mouth"])
            part.add(("path", pts, 3.0 * s))
            out.append(part)
        elif m == "flat":
            pts = [(mx - 4.6 * s, my), (mx + 4.6 * s, my)]
            part = Part(stroke=None, fill=pal["mouth"])
            part.add(("path", pts, 3.0 * s))
            out.append(part)
        elif m == "smallo":
            part = Part(stroke=None, fill=pal["mouth"])
            part.add(("e", mx, my, 4.2 * s, 3.6 * s))
            out.append(part)
        elif m in ("open", "grin"):
            k = p["MOUTH_OPEN"]
            ow = (6.0 + 5.4 * k) * s
            oh = (5.0 + 7.6 * k) * s
            part = Part(stroke=self.pal["mouth"], sw=1.5,
                        fill=shade(pal["mouth"], 0.55), shadow=0.2, light=0.0)
            part.add(("e", mx, my + 1.2 * s, ow, oh))
            part.decor(("e", mx, my + 1.2 * s + oh * 0.52, ow * 0.72, oh * 0.44),
                       pal["tongue"], alpha=235, feather=0.8)
            out.append(part)
        return out

    # ---- 组装 -------------------------------------------------------------
    def char_layers(self, p):
        """返回 (背景层列表, 头部层列表, 前景层列表)。"""
        back, head, front = [], [], []
        back.extend(self.tail_parts(p))
        back.extend(self.body_parts(p))
        back.append(self.foot_parts(p))
        (front if p["ARM_FRONT"] else back).append(self.arm_parts(p))
        head.extend(self.ear_parts(p))
        head.append(self.head_part(p))
        head.extend(self.face_parts(p))
        head.extend(self.accessory_parts(p))
        return back, head, front

    def tail_parts(self, p):
        return []

    def accessory_parts(self, p):
        return []


def _along(a, b, t):
    return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)


# ----------------------------------------------------------------------------
# 姿态
# ----------------------------------------------------------------------------

DEFAULT_POSE = dict(
    HEAD_DY=0.0, HEAD_S=1.0, HEAD_TILT=0.0,
    BODY_DY=0.0, BODY_SX=1.0, BODY_SY=1.0,
    FOOT_L=(0.0, 0.0, 0.0), FOOT_R=(0.0, 0.0, 0.0),
    ARM_L=24.0, ARM_R=24.0, ARM_FRONT=False,
    TAIL_SW=0.0, TAIL_DROP=0.0, TAIL_S=1.0,
    EAR_L=0.0, EAR_R=0.0, EAR_DROOP=0.0,
    EYE="open", EYE_LOOK=(0.0, 0.0), MOUTH="smile", MOUTH_OPEN=0.0, MOUTH_DY=0.0,
    BLUSH=1.0, ALL_DY=0.0, SHADOW_S=1.0, SHADOW_A=1.0,
    FX=(), CHEEK=0.0, COOKIE=None,
)


def P(**kw):
    d = dict(DEFAULT_POSE)
    d.update(kw)
    return d


def poses_idle(G):
    out = []
    for i in range(8):
        ph = TAU * i / 8.0
        br = math.cos(ph)
        p = P(
            BODY_DY=1.15 * br, HEAD_DY=1.05 * br,
            BODY_SX=1.0 + 0.014 * br, BODY_SY=1.0 - 0.016 * br,
            HEAD_S=1.0 + 0.008 * br,
            TAIL_SW=7.0 * math.sin(ph), TAIL_DROP=0.05 * br + 0.05,
            HEAD_TILT=1.4 * math.sin(ph + 0.7),
            MOUTH="smile",
        )
        if i == 3:
            p["EAR_L"] = 13.0
            p["EAR_R"] = -4.0
        if i == 4:
            p["EAR_L"] = 5.0
        if i in (5, 6):
            p["EYE"] = "closed"
        if i == 0:
            p["EYE"] = "half"
        out.append(p)
    return out


def poses_walk(G):
    out = []
    for i in range(8):
        ph = TAU * i / 8.0
        liftL = max(0.0, math.sin(ph)) * 6.0
        liftR = max(0.0, math.sin(ph + math.pi)) * 6.0
        bob = -1.4 + 2.2 * math.cos(2 * ph)
        p = P(
            BODY_DY=bob, HEAD_DY=bob * 0.72,
            BODY_SX=1.0 + 0.012 * math.cos(2 * ph),
            BODY_SY=1.0 - 0.014 * math.cos(2 * ph),
            FOOT_L=(1.6 * math.sin(ph) - liftL * 0.10, liftL, -6.0 * (liftL / 6.0)),
            FOOT_R=(-1.6 * math.sin(ph) - liftR * 0.10, liftR, 6.0 * (liftR / 6.0)),
            ARM_L=24.0 + 10.0 * math.sin(ph), ARM_R=24.0 - 10.0 * math.sin(ph),
            TAIL_SW=-8.0 * math.sin(ph), TAIL_DROP=0.10,
            HEAD_TILT=1.8 * math.sin(ph),
            EYE="open", MOUTH="smile",
        )
        out.append(p)
    return out


def poses_sleep(G):
    out = []
    for i in range(4):
        ph = TAU * i / 4.0
        br = math.cos(ph)
        p = P(
            BODY_DY=6.0, HEAD_DY=8.5 + 0.9 * br,
            HEAD_S=1.02, HEAD_TILT=-7.0,
            BODY_SX=1.05, BODY_SY=0.93 + 0.02 * br,
            FOOT_L=(2.0, 0.0, 0.0), FOOT_R=(-2.0, 0.0, 0.0),
            ARM_L=8.0, ARM_R=8.0,
            EAR_L=-16.0, EAR_R=16.0, EAR_DROOP=0.45,
            TAIL_SW=-5.0, TAIL_DROP=0.80,
            EYE="sleep", MOUTH="smallo", BLUSH=1.15,
            FX=(("zzz", 0.0),),
        )
        out.append(p)
    return out


def poses_wake(G):
    seq = [
        dict(BODY_DY=6.0, HEAD_DY=8.5, HEAD_TILT=-7.0, HEAD_S=1.02,
             BODY_SX=1.05, BODY_SY=0.93, EAR_L=-16.0, EAR_R=16.0, EAR_DROOP=0.45,
             TAIL_SW=-5.0, TAIL_DROP=0.80, EYE="sleep", MOUTH="smallo",
             FOOT_L=(2.0, 0.0, 0.0), FOOT_R=(-2.0, 0.0, 0.0),
             ARM_L=8.0, ARM_R=8.0),
        dict(BODY_DY=4.0, HEAD_DY=5.0, HEAD_TILT=-4.0, BODY_SX=1.03, BODY_SY=0.96,
             EAR_L=-8.0, EAR_R=8.0, EAR_DROOP=0.22, TAIL_SW=-4.0, TAIL_DROP=0.62,
             EYE="half", MOUTH="smallo"),
        dict(BODY_DY=0.5, HEAD_DY=0.0, HEAD_TILT=1.0, BODY_SX=1.0, BODY_SY=0.99,
             EAR_L=-2.0, EAR_R=2.0, EAR_DROOP=0.0, TAIL_SW=-8.0, TAIL_DROP=0.30,
             EYE="closed", MOUTH="open", MOUTH_OPEN=0.55,
             ARM_L=-6.0, ARM_R=-6.0, MOUTH_DY=1.0),
        dict(BODY_DY=-1.5, HEAD_DY=-2.0, HEAD_S=1.03, HEAD_TILT=-1.0,
             BODY_SX=0.985, BODY_SY=1.02,
             EAR_L=3.0, EAR_R=-3.0, TAIL_SW=-2.0, TAIL_DROP=0.08,
             EYE="closed", MOUTH="open", MOUTH_OPEN=0.85, MOUTH_DY=1.4,
             ARM_L=-14.0, ARM_R=-14.0),
        dict(BODY_DY=-0.5, HEAD_DY=0.5, HEAD_S=1.01, HEAD_TILT=1.5,
             EAR_L=1.0, EAR_R=-1.0, TAIL_SW=3.0, TAIL_DROP=0.05,
             EYE="half", MOUTH="smile", ARM_L=16.0, ARM_R=16.0),
        dict(BODY_DY=0.6, HEAD_DY=0.4, HEAD_TILT=0.4, EAR_L=0.0, EAR_R=0.0,
             TAIL_SW=2.0, TAIL_DROP=0.06, EYE="open", MOUTH="smile",
             ARM_L=23.0, ARM_R=23.0),
    ]
    return [P(**s) for s in seq]


def poses_happy(G):
    seq = [
        dict(BODY_DY=2.0, ALL_DY=0.0, EYE="open", MOUTH="smile", ARM_L=34.0,
             ARM_R=34.0, EAR_L=6.0, EAR_R=-6.0),
        dict(BODY_DY=-4.0, ALL_DY=-3.0, BODY_SX=1.03, BODY_SY=0.97,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.30, ARM_L=128.0, ARM_R=128.0,
             EAR_L=16.0, EAR_R=-16.0, TAIL_SW=-7.0),
        dict(BODY_DY=-8.0, ALL_DY=-7.0, BODY_SX=0.99, BODY_SY=1.02,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.45, ARM_L=142.0, ARM_R=142.0,
             EAR_L=22.0, EAR_R=-22.0, TAIL_SW=-9.0, FX=(("heart", 0),)),
        dict(BODY_DY=-5.0, ALL_DY=-4.0, BODY_SX=1.02, BODY_SY=0.98,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.35, ARM_L=134.0, ARM_R=134.0,
             EAR_L=18.0, EAR_R=-18.0, TAIL_SW=-6.0, FX=(("heart", 0),)),
        dict(BODY_DY=1.5, ALL_DY=0.0, BODY_SX=1.04, BODY_SY=0.95,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.20, ARM_L=96.0, ARM_R=96.0,
             EAR_L=8.0, EAR_R=-8.0, TAIL_SW=4.0, FX=(("heart", 1),)),
        dict(BODY_DY=-6.0, ALL_DY=-5.0, BODY_SX=0.99, BODY_SY=1.02,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.40, ARM_L=138.0, ARM_R=138.0,
             EAR_L=20.0, EAR_R=-20.0, TAIL_SW=-8.0, FX=(("heart", 1),)),
        dict(BODY_DY=-2.0, ALL_DY=-1.5, EYE="happy", MOUTH="grin",
             MOUTH_OPEN=0.22, ARM_L=146.0, ARM_R=146.0, EAR_L=12.0, EAR_R=-12.0,
             TAIL_SW=-3.0, FX=(("heart", 2),)),
        dict(BODY_DY=1.0, ALL_DY=0.0, EYE="half", MOUTH="smile", ARM_L=34.0,
             ARM_R=34.0, EAR_L=4.0, EAR_R=-4.0, TAIL_SW=1.0),
    ]
    return [P(**s) for s in seq]


def poses_eat(G):
    seq = [
        dict(EYE="open", MOUTH="smile", ARM_L=96.0, ARM_R=96.0,
             COOKIE=(128.0, 163.0, 1.0)),
        dict(EYE="open", MOUTH="smile", ARM_L=178.0, ARM_R=178.0,
             COOKIE=(128.0, 159.0, 1.0), HEAD_DY=0.8),
        dict(EYE="half", MOUTH="open", MOUTH_OPEN=0.30, ARM_L=220.0, ARM_R=220.0,
             COOKIE=(128.0, 155.0, 0.92), CHEEK=0.5),
        dict(EYE="half", MOUTH="open", MOUTH_OPEN=0.12, ARM_L=232.0, ARM_R=232.0,
             COOKIE=(128.0, 154.0, 0.80), CHEEK=1.0, HEAD_DY=1.4),
        dict(EYE="happy", MOUTH="open", MOUTH_OPEN=0.34, ARM_L=232.0, ARM_R=232.0,
             COOKIE=(128.0, 154.0, 0.66), CHEEK=0.6, HEAD_DY=-0.6),
        dict(EYE="happy", MOUTH="open", MOUTH_OPEN=0.10, ARM_L=242.0, ARM_R=242.0,
             COOKIE=(128.0, 153.0, 0.52), CHEEK=1.0, HEAD_DY=1.2),
        dict(EYE="happy", MOUTH="open", MOUTH_OPEN=0.30, ARM_L=232.0, ARM_R=232.0,
             COOKIE=(128.0, 153.0, 0.34), CHEEK=0.6, HEAD_DY=-0.5),
        dict(EYE="happy", MOUTH="open", MOUTH_OPEN=0.10, ARM_L=228.0, ARM_R=228.0,
             COOKIE=(128.0, 153.0, 0.20), CHEEK=0.8),
        dict(EYE="closed", MOUTH="smile", ARM_L=150.0, ARM_R=150.0, BLUSH=1.25,
             COOKIE=None, CHEEK=0.2, HEAD_DY=0.6),
        dict(EYE="half", MOUTH="smile", ARM_L=34.0, ARM_R=34.0, BLUSH=1.05,
             COOKIE=None),
    ]
    return [P(**s) for s in seq]


def poses_alarm(G):
    out = []
    for i in range(8):
        ph = TAU * i / 8.0
        jump = -abs(math.sin(ph)) * 15.0
        sq = 1.0 - 0.05 * max(0.0, math.cos(ph))
        out.append(P(
            ALL_DY=jump, BODY_DY=-2.0 + jump * 0.1,
            BODY_SX=1.0 + 0.03 * max(0.0, math.cos(ph)),
            BODY_SY=sq,
            HEAD_DY=-2.0, HEAD_S=1.02, HEAD_TILT=2.5 * math.sin(ph * 2),
            ARM_L=140.0 + 8.0 * math.sin(ph * 2), ARM_R=140.0 - 8.0 * math.sin(ph * 2),
            EAR_L=20.0, EAR_R=-20.0,
            TAIL_SW=9.0 * math.sin(ph + 0.5), TAIL_DROP=0.0,
            EYE="wide", MOUTH="open", MOUTH_OPEN=0.85,
            FOOT_L=(0.0, 4.0, 0.0), FOOT_R=(0.0, 4.0, 0.0),
            SHADOW_S=1.0 - 0.10 * abs(math.sin(ph)),
            FX=(("shake", (i % 2) * 2.0),),
        ))
    return out


def poses_drag(G):
    out = []
    for i in range(4):
        ph = TAU * i / 4.0
        sw = math.sin(ph)
        out.append(P(
            ALL_DY=-14.0, BODY_DY=4.0, BODY_SY=1.08, BODY_SX=0.96,
            HEAD_DY=-1.5, HEAD_S=1.01, HEAD_TILT=4.0 * sw,
            ARM_L=4.0 + 5.0 * sw, ARM_R=4.0 - 5.0 * sw,
            FOOT_L=(0.0, 11.0, -9.0 * sw), FOOT_R=(0.0, 11.0, 9.0 * sw),
            EAR_L=-10.0, EAR_R=10.0, EAR_DROOP=0.30,
            TAIL_SW=-6.0 + 4.0 * sw, TAIL_DROP=0.42,
            EYE="wide", MOUTH="smallo", SHADOW_S=0.96, SHADOW_A=0.92,
        ))
    return out


def poses_sad(G):
    seq = [
        dict(EAR_DROOP=0.20, EAR_L=-6.0, EAR_R=6.0, HEAD_TILT=1.0,
             EYE="open", MOUTH="smile"),
        dict(EAR_DROOP=0.55, EAR_L=-12.0, EAR_R=12.0, HEAD_DY=2.0, HEAD_TILT=2.5,
             EYE="sad", EYE_LOOK=(0.0, 2.4), MOUTH="flat", BODY_SY=0.97,
             BODY_SX=0.99, TAIL_DROP=0.45, TAIL_SW=-4.0, ARM_L=18.0, ARM_R=18.0,
             BLUSH=0.75),
        dict(EAR_DROOP=0.85, EAR_L=-16.0, EAR_R=16.0, HEAD_DY=3.0, HEAD_TILT=3.5,
             EYE="sad", EYE_LOOK=(0.0, 3.2), MOUTH="flat", BODY_SY=0.95,
             BODY_SX=0.98, TAIL_DROP=0.70, TAIL_SW=-6.0, ARM_L=15.0, ARM_R=15.0,
             BLUSH=0.65, HEAD_S=0.99),
        dict(EAR_DROOP=0.85, EAR_L=-16.0, EAR_R=16.0, HEAD_DY=3.4, HEAD_TILT=3.0,
             EYE="sad", EYE_LOOK=(0.0, 3.4), MOUTH="flat", BODY_SY=0.95,
             BODY_SX=0.98, TAIL_DROP=0.72, TAIL_SW=-7.0, ARM_L=15.0, ARM_R=15.0,
             BLUSH=0.65, HEAD_S=0.99, FX=(("drop", 0),)),
    ]
    return [P(**s) for s in seq]


def poses_jump(G):
    seq = [
        dict(BODY_SY=0.96, BODY_SX=1.03, HEAD_DY=1.5, EYE="open", MOUTH="smile",
             ARM_L=20.0, ARM_R=20.0, TAIL_DROP=0.10),
        dict(BODY_SY=0.88, BODY_SX=1.07, HEAD_DY=4.0, ALL_DY=0.0, HEAD_S=0.99,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.15, ARM_L=6.0, ARM_R=6.0,
             TAIL_DROP=0.30, SHADOW_S=0.96),
        dict(ALL_DY=-13.0, BODY_SY=1.10, BODY_SX=0.94, HEAD_DY=-2.0, HEAD_S=1.02,
             EYE="happy", MOUTH="open", MOUTH_OPEN=0.55, ARM_L=112.0, ARM_R=112.0,
             TAIL_DROP=0.0, TAIL_SW=5.0, SHADOW_S=0.80, FOOT_L=(0.0, 3.0, 0.0),
             FOOT_R=(0.0, 3.0, 0.0), FX=(("spark", 0),)),
        dict(ALL_DY=-21.0, BODY_SY=1.02, BODY_SX=0.99, HEAD_DY=-1.0,
             EYE="happy", MOUTH="open", MOUTH_OPEN=0.72, ARM_L=152.0, ARM_R=152.0,
             TAIL_DROP=0.0, TAIL_SW=-4.0, SHADOW_S=0.62, SHADOW_A=0.75,
             FOOT_L=(2.0, 6.0, 8.0), FOOT_R=(-2.0, 6.0, -8.0),
             FX=(("spark", 1), ("spark", 2))),
        dict(ALL_DY=-20.0, BODY_SY=1.0, BODY_SX=1.0, HEAD_DY=0.0,
             EYE="happy", MOUTH="open", MOUTH_OPEN=0.65, ARM_L=150.0, ARM_R=150.0,
             TAIL_DROP=0.05, TAIL_SW=5.0, SHADOW_S=0.63, SHADOW_A=0.75,
             FOOT_L=(2.0, 6.0, 8.0), FOOT_R=(-2.0, 6.0, -8.0),
             FX=(("spark", 1),)),
        dict(ALL_DY=-13.0, BODY_SY=1.05, BODY_SX=0.97, HEAD_DY=-1.0,
             EYE="happy", MOUTH="open", MOUTH_OPEN=0.40, ARM_L=120.0, ARM_R=120.0,
             TAIL_DROP=0.15, SHADOW_S=0.84),
        dict(BODY_SY=0.88, BODY_SX=1.08, HEAD_DY=3.5, ALL_DY=0.0, HEAD_S=0.99,
             EYE="happy", MOUTH="grin", MOUTH_OPEN=0.18, ARM_L=44.0, ARM_R=44.0,
             TAIL_DROP=0.25, SHADOW_S=1.04),
        dict(BODY_SY=0.99, BODY_SX=1.0, HEAD_DY=0.5, EYE="half", MOUTH="smile",
             ARM_L=27.0, ARM_R=27.0, TAIL_DROP=0.08),
    ]
    return [P(**s) for s in seq]


STATES = [
    ("idle", 8, 8, True, poses_idle),
    ("walk", 8, 12, True, poses_walk),
    ("sleep", 4, 3, True, poses_sleep),
    ("wake", 6, 12, False, poses_wake),
    ("happy", 8, 12, False, poses_happy),
    ("eat", 10, 12, False, poses_eat),
    ("alarm", 8, 12, True, poses_alarm),
    ("drag", 4, 8, True, poses_drag),
    ("sad", 4, 6, False, poses_sad),
    ("jump", 8, 14, False, poses_jump),
]

# ----------------------------------------------------------------------------
# 形象 1：奶油布丁（cat）
# ----------------------------------------------------------------------------

class CatSkin(Gulu):
    sid = "cat"
    name = "奶油布丁"
    desc = "软乎乎的奶油猫，最喜欢趴在屏幕角落晒太阳。"
    ear_cfg = dict(kind="tri", dx=30.0, y=64.0, out=27.0, w=19.0, h=42.0, rnd=12.0)
    ear_inner_alpha = 235
    ear_in_w = 0.50
    ear_in_h = 0.76
    sw_main = 3.0
    sw_limb = 2.8
    pal = dict(
        body_top=(249, 220, 166),
        body_bot=(233, 184, 113),
        belly=(255, 246, 228),
        outline=(138, 85, 39),
        ear_in=(247, 183, 183),
        blush=(255, 140, 158),
        eye=(58, 36, 18),
        stripe=(223, 163, 94),
        tip=(253, 235, 200),
        nose=(206, 124, 112),
        mouth=(118, 62, 40),
        tongue=(255, 156, 168),
        trim=(255, 255, 255),
        fx=(255, 138, 170),
    )

    # 头饰：虎斑纹 + 浅色口鼻
    def head_decor(self, part, p):
        pal = self.pal
        s = p["HEAD_S"]
        # 口鼻浅色块
        for side in (-1, 1):
            mx, my = self.hx(p, RIG["cx"] + side * 10.0, 130.0)
            part.decor(("e", mx, my, 12.5 * s, 9.0 * s), pal["belly"],
                       alpha=248, feather=2.2)
        # 额头三条虎斑
        for i, (ox, ln, tilt) in enumerate(((-13.0, 15.0, -7.0),
                                            (0.0, 17.0, 0.0),
                                            (13.0, 15.0, 7.0))):
            pts = []
            for k in range(5):
                t = k / 4.0
                x = RIG["cx"] + ox * (1.0 - 0.18 * t) + tilt * t
                y = 57.0 + ln * t + 2.0 * math.sin(t * math.pi) * 0.0
                pts.append(self.hx(p, x, y))
            part.decor(("path", pts, 5.0 * s), pal["stripe"], alpha=205,
                       feather=1.0)
        # 脸颊两侧短纹
        for side in (-1, 1):
            for j, (yy, ln) in enumerate(((88.0, 12.0), (99.0, 11.0))):
                pts = []
                for k in range(4):
                    t = k / 3.0
                    x = RIG["cx"] + side * (46.0 + j * 1.5 - ln * 0.55 + ln * t)
                    y = yy - 2.4 + 4.2 * math.sin(t * math.pi * 0.9)
                    pts.append(self.hx(p, x, y))
                part.decor(("path", pts, 4.6 * s), pal["stripe"], alpha=185,
                           feather=1.0)

    # 尾巴：卷尾带浅色尾尖
    def tail_parts(self, p):
        pal = self.pal
        root = (164.0, 208.0)
        c1, c2, end = (189.0, 202.0), (191.0, 167.0), (176.0, 149.0)
        root, c1, c2, end = self.tail_xf(p, root, c1, c2, end)
        pts = bezier(root, c1, c2, end, 20)
        part = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.44, light=0.30)
        radii = []
        for i, (x, y) in enumerate(pts):
            t = i / (len(pts) - 1.0)
            r = lerp(10.2, 6.0, t ** 0.85) * p["TAIL_S"]
            radii.append(r)
            part.add(("e", x, y, r, r))
        # 浅色尾尖
        ex, ey = pts[-1]
        part.decor(("e", ex, ey, 8.2 * p["TAIL_S"], 8.2 * p["TAIL_S"]),
                   pal["tip"], alpha=250, feather=1.4, clip=False)
        # 尾环
        for tt in (0.40, 0.62):
            i = int(tt * (len(pts) - 1))
            x, y = pts[i]
            nx, ny = pts[min(i + 1, len(pts) - 1)]
            ang = math.degrees(math.atan2(ny - y, nx - x))
            part.decor(("cap", *rot_pt(x - 9, y, x, y, ang + 90),
                        *rot_pt(x + 9, y, x, y, ang + 90), 3.0 * p["TAIL_S"]),
                       pal["stripe"], alpha=190, feather=0.9, clip=True)
        return [part]

    # 胡须
    def mouth_parts(self, p):
        pal = self.pal
        s = p["HEAD_S"]
        out = []
        nx, ny = self.hx(p, RIG["cx"], 127.0)
        tri = [(nx - 4.6 * s, ny - 2.0 * s), (nx + 4.6 * s, ny - 2.0 * s),
               (nx, ny + 3.4 * s)]
        nose = Part(stroke=None, fill=pal["nose"], shadow=0.25, light=0.3)
        nose.add(("poly", tri))
        nose.decor(("e", nx - 1.4 * s, ny - 0.6 * s, 1.5 * s, 1.0 * s),
                   (255, 255, 255), alpha=150, feather=0.5)
        out.append(nose)
        out.extend(super().mouth_parts(p))
        # 胡须（左右共 6 根，合成一个部件）
        whisk = Part(stroke=None, fill=pal["outline"], shadow=0.0, light=0.0, rim=0.0)
        for side in (-1, 1):
            for dy in (-4.0, 0.0, 4.0):
                a2 = self.hx(p, RIG["cx"] + side * 31.0, 127.0 + dy)
                b2 = self.hx(p, RIG["cx"] + side * 58.0, 123.0 + dy * 1.9)
                whisk.add(("path", [a2, b2], 2.6 * s))
        whisk.opacity = 0.45
        out.append(whisk)
        return out


# ----------------------------------------------------------------------------
# 形象 2：薄荷团子（mint）
# ----------------------------------------------------------------------------

class MintSkin(Gulu):
    sid = "mint"
    name = "薄荷团子"
    desc = "凉丝丝的薄荷小团子，头顶的小嫩芽一晒太阳就精神。"
    ear_cfg = dict(kind="round", dx=31.0, y=61.0, out=24.0, w=15.2, h=16.0, rnd=14.0)
    ear_inner_alpha = 220
    ear_in_w = 0.50
    ear_in_h = 0.76
    sw_main = 3.0
    sw_limb = 2.8
    pal = dict(
        body_top=(203, 242, 222),
        body_bot=(140, 214, 178),
        belly=(243, 255, 248),
        outline=(46, 107, 81),
        ear_in=(236, 255, 246),
        blush=(255, 132, 162),
        eye=(24, 66, 50),
        stripe=(110, 190, 150),
        tip=(128, 206, 150),
        nose=(120, 190, 160),
        mouth=(34, 84, 62),
        tongue=(255, 164, 176),
        trim=(255, 255, 255),
        fx=(255, 150, 172),
    )

    # 圆耳：直接覆盖成圆形耳
    def ear_parts(self, p):
        pal = self.pal
        cfg = self.ear_cfg
        out = []
        for side in (-1, 1):
            ang = cfg["out"] + p["EAR_" + ("L" if side < 0 else "R")] \
                + 72.0 * p["EAR_DROOP"]
            rx0, ry0 = RIG["cx"] + side * cfg["dx"], cfg["y"]
            rx0, ry0 = self.hx(p, rx0, ry0)
            s = p["HEAD_S"]
            r = cfg["w"] * s * (1.0 - 0.10 * p["EAR_DROOP"])
            cx = rx0 + side * sind(ang) * r * 0.52
            cy = ry0 - cosd(ang) * r * 0.52
            part = Part(stroke=pal["outline"], sw=self.sw_main,
                        top=pal["body_top"], bottom=pal["body_bot"],
                        shadow=0.34, light=0.40)
            part.add(("e", cx, cy, r, r * 0.97))
            part.decor(("e", cx + side * 1.0 * s, cy + 1.2 * s, r * 0.52, r * 0.50),
                       pal["ear_in"], alpha=225, feather=1.2)
            out.append(part)
        return out

    # 头顶小嫩芽
    def accessory_parts(self, p):
        pal = self.pal
        s = p["HEAD_S"]
        bx, by = self.hx(p, RIG["cx"] + 1.0, 57.0)
        sway = 2.2 * math.sin(math.radians(p["TAIL_SW"] * 5.0))
        tipx, tipy = bx + sway, by - 14.0 * s
        part = Part(stroke=pal["outline"], sw=2.6,
                    top=(158, 220, 182), bottom=(96, 172, 128),
                    shadow=0.30, light=0.36)
        part.add(("path", [(bx, by + 5.0), (bx + sway * 0.35, by - 5.5 * s),
                           (tipx, tipy)], 3.4 * s))
        right = leaf_pts(tipx - 1.2, tipy + 2.4, 13.4 * s, 8.4 * s, -34.0)
        left = leaf_pts(tipx + 1.2, tipy + 2.4, 11.6 * s, 7.6 * s, -146.0)
        part.add(("poly", right))
        part.add(("poly", left))
        part.decor(("path", [(tipx - 0.6, tipy + 2.0),
                             (tipx + 6.0 * s, tipy - 3.6 * s)], 1.5),
                   pal["outline"], alpha=90)
        part.decor(("path", [(tipx + 0.6, tipy + 2.0),
                             (tipx - 5.0 * s, tipy - 2.4 * s)], 1.4),
                   pal["outline"], alpha=80)
        return [part]

    # 头饰：额头小点 + 浅色口鼻
    def head_decor(self, part, p):
        pal = self.pal
        s = p["HEAD_S"]
        mx, my = self.hx(p, RIG["cx"], 129.0)
        part.decor(("e", mx, my, 12.5 * s, 7.6 * s), pal["belly"],
                   alpha=232, feather=2.6)
        for side in (-1, 1):
            for j, (xx, yy) in enumerate(((52.0, 80.0), (58.0, 93.0))):
                px, py = self.hx(p, RIG["cx"] + side * xx, yy)
                part.decor(("e", px, py, 3.0 * s, 2.4 * s), pal["stripe"],
                           alpha=110, feather=1.0)

    # 尾巴：短尾 + 叶形尾尖
    def tail_parts(self, p):
        pal = self.pal
        root, c1, c2, end = self.tail_xf(
            p, (156.0, 204.0), (190.0, 204.0), (198.0, 180.0), (196.0, 162.0))
        pts = bezier(root, c1, c2, end, 16)
        part = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.42, light=0.32)
        for i, (x, y) in enumerate(pts):
            t = i / (len(pts) - 1.0)
            r = lerp(8.4, 5.0, t) * p["TAIL_S"]
            part.add(("e", x, y, r, r))
        ex, ey = pts[-1]
        px, py = pts[-4]
        ang = math.degrees(math.atan2(ey - py, ex - px))
        leaf = leaf_pts(ex - 1.0, ey - 2.0, 17.0 * p["TAIL_S"],
                        12.0 * p["TAIL_S"], ang + 4.0)
        lp = Part(stroke=pal["outline"], sw=self.sw_main,
                  top=(158, 226, 186), bottom=(96, 182, 134),
                  shadow=0.32, light=0.36)
        lp.add(("poly", leaf))
        lp.decor(("path", [((ex - 2.0 + leaf[0][0]) * 0.5 + ex * 0.5, ey),
                           (ex + (leaf[3][0] - ex) * 0.55, ey + (leaf[3][1] - ey) * 0.55),
                           (ex + (leaf[6][0] - ex) * 0.95, ey + (leaf[6][1] - ey) * 0.95)],
                   1.5), pal["outline"], alpha=80)
        return [part, lp]

    # 嘴角一点小虎牙
    def mouth_parts(self, p):
        out = super().mouth_parts(p)
        pal = self.pal
        s = p["HEAD_S"]
        nx, ny = self.hx(p, RIG["cx"], 126.0)
        nose = Part(stroke=None, fill=pal["nose"], shadow=0.2, light=0.3)
        nose.add(("e", nx, ny, 4.0 * s, 3.0 * s))
        nose.decor(("e", nx - 1.2 * s, ny - 0.9 * s, 1.3 * s, 0.9 * s),
                   (255, 255, 255), alpha=160, feather=0.5)
        return out + [nose]


# ----------------------------------------------------------------------------
# 形象 3：星尘小狐（fox）
# ----------------------------------------------------------------------------

class FoxSkin(Gulu):
    sid = "fox"
    name = "星尘小狐"
    desc = "尾巴蓬蓬的小狐，身上沾着从梦里抖落的星尘。"
    ear_cfg = dict(kind="tri", dx=30.0, y=62.0, out=30.0, w=21.0, h=40.0, rnd=6.0)
    ear_inner_alpha = 236
    ear_in_w = 0.40
    ear_in_h = 0.66
    sw_main = 3.0
    sw_limb = 2.8
    pal = dict(
        body_top=(228, 214, 250),
        body_bot=(169, 139, 230),
        belly=(251, 247, 255),
        outline=(74, 58, 117),
        ear_in=(250, 246, 255),
        blush=(255, 152, 190),
        eye=(32, 24, 56),
        stripe=(255, 250, 232),
        tip=(252, 249, 255),
        nose=(84, 64, 122),
        mouth=(58, 44, 92),
        tongue=(255, 160, 186),
        trim=(255, 255, 255),
        fx=(226, 196, 255),
    )

    def head_decor(self, part, p):
        pal = self.pal
        s = p["HEAD_S"]
        # 白色口鼻
        mx, my = self.hx(p, RIG["cx"], 130.0)
        part.decor(("e", mx, my, 25.0 * s, 15.0 * s), pal["belly"],
                   alpha=246, feather=3.4)
        # 脸颊星尘
        for side in (-1, 1):
            for (xx, yy, r) in ((38.0, 116.0, 4.4), (49.0, 104.0, 3.0),
                                (31.0, 128.0, 2.4)):
                px, py = self.hx(p, RIG["cx"] + side * xx, yy)
                part.decor(("poly", star_pts(px, py, r * s, 4, 0.32)),
                           pal["stripe"], alpha=210, feather=0.8, clip=True)

    def accessory_parts(self, p):
        # 头顶一颗小星
        pal = self.pal
        s = p["HEAD_S"]
        px, py = self.hx(p, RIG["cx"] + 26.0, 58.0)
        part = Part(stroke=None, fill=pal["stripe"], shadow=0.0, light=0.0)
        part.add(("poly", star_pts(px, py, 6.4 * s, 4, 0.30)))
        part.opacity = 0.92
        return [part]

    # 大蓬尾 + 白色尾尖
    def tail_parts(self, p):
        pal = self.pal
        root, c1, c2, end = self.tail_xf(
            p, (158.0, 206.0), (192.0, 205.0), (196.0, 164.0), (178.0, 130.0))
        pts = bezier(root, c1, c2, end, 22)
        part = Part(stroke=pal["outline"], sw=self.sw_main,
                    top=pal["body_top"], bottom=pal["body_bot"],
                    shadow=0.44, light=0.32)
        radii = []
        for i, (x, y) in enumerate(pts):
            t = i / (len(pts) - 1.0)
            r = (5.2 + 9.2 * math.sin(min(1.0, t * 1.06) * math.pi * 0.82)) \
                * p["TAIL_S"]
            r = max(r, 4.8)
            radii.append(r)
            part.add(("e", x, y, r, r))
        for i in range(len(pts)):
            t = i / (len(pts) - 1.0)
            if t < 0.62:
                continue
            x, y = pts[i]
            part.decor(("e", x, y, radii[i] * 1.03, radii[i] * 1.03),
                       pal["tip"], alpha=252, feather=1.3, clip=True)
        return [part]


SKIN_CLASSES = {"cat": CatSkin, "mint": MintSkin, "fox": FoxSkin}
SKIN_ORDER = ["cat", "mint", "fox"]


# ----------------------------------------------------------------------------
# 情绪特效（画在前面，仅点缀，不承担语义）
# ----------------------------------------------------------------------------

def fx_zzz(big, G, p, idx):
    pal = G.pal
    for k in range(3):
        s = 3.6 + 1.7 * k
        cx = 172.0 + 10.0 * k + 1.4 * math.sin(idx * 0.8 + k)
        cy = 66.0 - 13.0 * k
        part = Part(stroke=None, fill=(150, 158, 196), shadow=0.0, light=0.0)
        part.add(("path", z_pts(cx, cy, s, -4.0), 2.8))
        part.opacity = 0.72 + 0.10 * k
        paste_part(big, part)


def fx_heart(big, G, p, idx):
    spots = [(66.0, 62.0, 7.0), (186.0, 52.0, 8.2), (194.0, 84.0, 5.4)]
    k0 = int(idx) if idx is not None else 0
    for k in range(2):
        bx, by, r = spots[(k0 + k) % len(spots)]
        part = Part(stroke=G.pal["outline"], sw=1.4,
                    top=(255, 178, 196), bottom=(246, 116, 150),
                    shadow=0.2, light=0.5)
        part.add(("poly", heart_pts(bx, by, r, -8.0)))
        part.decor(("e", bx - r * 0.34, by - r * 0.30, r * 0.20, r * 0.16),
                   (255, 255, 255), alpha=230, feather=0.4)
        paste_part(big, part)


def fx_spark(big, G, p, idx):
    pal = G.pal
    spots = [(78.0, 58.0, 6.0), (176.0, 40.0, 5.0), (190.0, 106.0, 4.2)]
    bx, by, r = spots[int(idx) % len(spots)]
    part = Part(stroke=None, fill=pal["stripe"], shadow=0.0, light=0.0)
    part.add(("poly", star_pts(bx, by, r, 4, 0.28)))
    part.opacity = 0.9
    paste_part(big, part)


def fx_shake(big, G, p, idx):
    pal = G.pal
    off = float(idx[1]) if isinstance(idx, tuple) else 0.0
    for side in (-1, 1):
        for j, (yy, ln) in enumerate(((58.0, 9.0), (76.0, 11.0), (94.0, 8.0))):
            x0 = 128.0 + side * (72.0 + off + j * 1.6)
            y0 = yy
            pts = [(x0, y0), (x0 + side * ln, y0 - 1.0)]
            part = Part(stroke=None, fill=pal["outline"], shadow=0.0, light=0.0)
            part.add(("path", pts, 3.4))
            part.opacity = 0.62 - 0.12 * j
            paste_part(big, part)


def fx_drop(big, G, p, idx):
    pal = G.pal
    pts = []
    for k in range(24):
        t = TAU * k / 24
        x = 5.6 * math.sin(t) * (0.55 + 0.45 * math.cos(t) * 0.2 + 0.45)
        y = 6.4 * (math.cos(t) + 1.0) * 0.62
        pts.append((176.0 + x, 86.0 - y))
    part = Part(stroke=pal["outline"], sw=1.5,
                top=(196, 226, 255), bottom=(120, 178, 240), shadow=0.25, light=0.5)
    part.add(("poly", pts))
    part.opacity = 0.9
    paste_part(big, part)


FX_FUNCS = {"zzz": fx_zzz, "heart": fx_heart, "spark": fx_spark,
            "shake": fx_shake, "drop": fx_drop}


# ----------------------------------------------------------------------------
# 地面阴影
# ----------------------------------------------------------------------------

SHADOW_BOX = (44.0, 204.0, 212.0, 240.0)


def build_shadow(p):
    x0, y0, x1, y1 = SHADOW_BOX
    W = int(round((x1 - x0) * SS))
    H = int(round((y1 - y0) * SS))
    im = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(im)
    rs = p["SHADOW_S"]
    cx = (RIG["cx"] - x0) * SS
    cy = (226.8 - y0) * SS
    rx = 78.0 * rs
    ry = 6.8 * (0.72 + 0.28 * rs)
    d.ellipse([cx - rx * SS, cy - ry * SS, cx + rx * SS, cy + ry * SS], fill=40)
    rx2 = 47.0 * rs
    ry2 = 4.8 * (0.72 + 0.28 * rs)
    d.ellipse([cx - rx2 * SS, cy + 1.2 * SS - ry2 * SS,
               cx + rx2 * SS, cy + 1.2 * SS + ry2 * SS], fill=46)
    im = im.filter(ImageFilter.GaussianBlur(5.0 * SS))
    a = np.asarray(im, dtype=np.float32) / 255.0
    yy = (y0 + (np.arange(H, dtype=np.float32) + 0.5) / SS)[:, None]
    fade = np.clip((231.2 - yy) / 3.4, 0.0, 1.0)
    a = a * fade * p["SHADOW_A"]
    a[a < ALPHA_CUT / 255.0] = 0.0
    rgba = np.zeros((H, W, 4), dtype=np.uint8)
    rgba[..., 0] = 124
    rgba[..., 1] = 108
    rgba[..., 2] = 92
    rgba[..., 3] = np.clip(a * 255.0, 0, 255).astype(np.uint8)
    return Image.fromarray(rgba, "RGBA"), int(round(x0 * SS)), int(round(y0 * SS))


# ----------------------------------------------------------------------------
# 组帧
# ----------------------------------------------------------------------------

def blit(dst, src, dx, dy):
    if dx == 0 and dy == 0:
        dst.alpha_composite(src)
        return
    sw, sh = src.size
    sx0 = max(0, -dx)
    sy0 = max(0, -dy)
    dw = min(sw - sx0, BIG - max(0, dx))
    dh = min(sh - sy0, BIG - max(0, dy))
    if dw <= 0 or dh <= 0:
        return
    dst.alpha_composite(src.crop((sx0, sy0, sx0 + dw, sy0 + dh)),
                        (max(0, dx), max(0, dy)))


def build_char(G, p):
    back, headparts, front = G.char_layers(p)
    char = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
    for part in back:
        paste_part(char, part)

    tilt = p["HEAD_TILT"]
    if abs(tilt) > 0.05:
        head_img = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
        for part in headparts:
            paste_part(head_img, part)
        nx, ny = RIG["neck"]
        ny += p["HEAD_DY"] * 0.6
        head_img = head_img.rotate(tilt, resample=Image.BICUBIC,
                                   center=(nx * SS, ny * SS))
        blit(char, head_img, 0, 0)
    else:
        for part in headparts:
            paste_part(char, part)

    for part in front:
        paste_part(char, part)

    lo = p["COOKIE"]
    if lo is not None:
        paste_part(char, cookie_part(G, lo))
    return char


def cookie_part(G, spec):
    cx, cy, sc = spec
    r = 12.0 * sc
    top = (236, 202, 150)
    bot = (206, 160, 104)
    part = Part(stroke=(122, 82, 48), sw=2.6, top=top, bottom=bot,
                shadow=0.4, light=0.4)
    part.add(("e", cx, cy, r, r * 0.86))
    for (ox, oy, rr) in ((-0.36, -0.20, 0.13), (0.28, -0.30, 0.11),
                         (0.04, 0.22, 0.12), (0.44, 0.16, 0.09),
                         (-0.42, 0.28, 0.09)):
        part.decor(("e", cx + ox * r, cy + oy * r * 0.86, rr * r * 1.6,
                    rr * r * 1.5), (128, 86, 50), alpha=215, feather=0.5)
    return part


def downsample(big):
    """预乘 alpha 后 LANCZOS 下采样到 CANVAS，避免透明像素色溢出产生黑边。"""
    arr = np.asarray(big)
    al = arr[..., 3:4].astype(np.uint16)
    prem = ((arr[..., :3].astype(np.uint16) * al) >> 8).astype(np.uint8)
    rgb_im = Image.fromarray(prem, "RGB").resize(
        (CANVAS, CANVAS), Image.LANCZOS, reducing_gap=3.0)
    a_im = Image.fromarray(np.ascontiguousarray(arr[..., 3])).resize(
        (CANVAS, CANVAS), Image.LANCZOS, reducing_gap=3.0)
    a8 = np.asarray(a_im, dtype=np.float32)
    rgb = np.asarray(rgb_im, dtype=np.float32) * (255.0 / np.maximum(a8, 1.0)[..., None])
    rgb = np.clip(rgb, 0, 255)

    keep = a8 >= ALPHA_CUT
    a8 = np.where(keep, a8, 0.0)
    filled = keep.copy()
    for _ in range(3):
        for (dy, dx) in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            na = np.zeros_like(filled)
            nr = np.zeros_like(rgb)
            ys0 = max(0, -dy); ys1 = min(filled.shape[0], filled.shape[0] - dy)
            xs0 = max(0, -dx); xs1 = min(filled.shape[1], filled.shape[1] - dx)
            if ys1 <= ys0 or xs1 <= xs0:
                continue
            na[ys0 + dy:ys1 + dy, xs0 + dx:xs1 + dx] = filled[ys0:ys1, xs0:xs1]
            nr[ys0 + dy:ys1 + dy, xs0 + dx:xs1 + dx] = rgb[ys0:ys1, xs0:xs1]
            mm = (~filled) & na
            rgb[mm] = nr[mm]
            filled = filled | na

    out = np.zeros((CANVAS, CANVAS, 4), dtype=np.uint8)
    out[..., :3] = rgb.astype(np.uint8)
    out[..., 3] = a8.astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def render_frame(G, p, idx=None):
    big = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
    sh, sx, sy = build_shadow(p)
    big.alpha_composite(sh, (sx, sy))
    char = build_char(G, p)
    blit(big, char, 0, int(round(p["ALL_DY"] * SS)))
    for fx in p["FX"]:
        name = fx[0]
        arg = fx[1] if len(fx) > 1 else None
        fn = FX_FUNCS.get(name)
        if fn:
            fn(big, G, p, arg if name != "shake" else (idx, arg))
    return downsample(big)


# ----------------------------------------------------------------------------
# 清单与联系表
# ----------------------------------------------------------------------------

def bbox_of(im):
    a = np.asarray(im)[..., 3]
    ys, xs = np.nonzero(a >= ALPHA_CUT)
    if len(xs) == 0:
        return None
    return (int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max()))


# 配饰与行为（不属于画出来的部分，但会写进 skin.json；重新生成时一并保留）
EXTRAS = {
    "cat": {
        "accessories": [dict(id="scarf", name="红围巾徽章", image="acc_scarf.png",
                             x=0.0, y=0.0, scale=1.0, rotation=0)],
        "behaviors": [
            dict(when="hourly", state="happy", line="整点啦，起来活动一下。", everyMinutes=55),
            dict(when="idle_15m", state="sleep", line="", everyMinutes=120),
        ],
    },
    "mint": {
        "accessories": [dict(id="bow", name="薄荷叶徽章", image="acc_bow.png",
                             x=0.0, y=0.0, scale=1.0, rotation=0)],
        "behaviors": [
            dict(when="hourly", state="happy", line="整点了，伸个懒腰吧。", everyMinutes=55),
            dict(when="idle_15m", state="sleep", line="", everyMinutes=120),
        ],
    },
    "fox": {
        "accessories": [dict(id="star", name="星星徽章", image="acc_star.png",
                             x=0.0, y=0.0, scale=1.0, rotation=0)],
        "behaviors": [
            dict(when="hourly", state="happy", line="整点报时：该起来走两步了。", everyMinutes=55),
            dict(when="idle_15m", state="sleep", line="", everyMinutes=120),
        ],
    },
}

HIT_AREAS = {
    "cat": dict(
        head=dict(x=0.248, y=0.100, w=0.500, h=0.492),
        body=dict(x=0.302, y=0.548, w=0.392, h=0.348),
        tail=dict(x=0.605, y=0.545, w=0.195, h=0.300),
    ),
    "mint": dict(
        head=dict(x=0.246, y=0.098, w=0.508, h=0.494),
        body=dict(x=0.302, y=0.548, w=0.392, h=0.348),
        tail=dict(x=0.610, y=0.560, w=0.190, h=0.290),
    ),
    "fox": dict(
        head=dict(x=0.240, y=0.092, w=0.520, h=0.500),
        body=dict(x=0.302, y=0.548, w=0.392, h=0.348),
        tail=dict(x=0.575, y=0.480, w=0.240, h=0.360),
    ),
}


def write_manifest(G, outdir, states_frames, fps_override=None):
    fps_override = fps_override or {}
    man = {
        "id": G.sid,
        "name": G.name,
        "description": G.desc,
        "version": 1,
        "canvas": {"width": CANVAS, "height": CANVAS},
        "display": {"width": 208, "height": 208},
        "anchor": {"x": CANVAS // 2, "y": int(GROUND * 2)},
        "hitAreas": HIT_AREAS[G.sid],
        "states": {},
    }
    for name, count, fps, loop, _fn in STATES:
        man["states"][name] = {
            "fps": fps_override.get(name, fps),
            "loop": loop,
            "frames": states_frames[name],
        }
    extra = EXTRAS.get(G.sid)
    if extra:
        man.update(extra)
    txt = json.dumps(man, ensure_ascii=False, indent=2) + "\n"
    (outdir / "skin.json").write_text(txt, encoding="utf-8")


def make_contact_sheet(G, frames, path):
    cell = 176
    pad = 6
    label_w = 112
    rows = len(STATES)
    cols = max(len(v) for v in frames.values())
    W = label_w + cols * (cell + pad) + pad
    H = pad + rows * (cell + pad) + 18
    sheet = Image.new("RGBA", (W, H), (243, 241, 238, 255))
    d = ImageDraw.Draw(sheet)
    try:
        f_big = ImageFont.load_default(size=17)
        f_sm = ImageFont.load_default(size=13)
    except Exception:
        f_big = f_sm = ImageFont.load_default()

    d.text((10, 2), f"{G.sid} / {G.name}  ({G.__class__.__name__})",
           font=f_sm, fill=(90, 86, 80, 255))
    for r, (name, count, fps, loop, _fn) in enumerate(STATES):
        y = 18 + r * (cell + pad)
        d.text((10, y + 8), name, font=f_big, fill=(58, 54, 50, 255))
        d.text((10, y + 30), f"{count}f  {fps}fps", font=f_sm, fill=(130, 126, 120, 255))
        d.text((10, y + 48), "loop" if loop else "once",
               font=f_sm, fill=(130, 126, 120, 255))
        for c, im in enumerate(frames[name]):
            x = label_w + c * (cell + pad)
            d.rectangle([x, y, x + cell - 1, y + cell - 1],
                        fill=(255, 255, 255, 255), outline=(214, 210, 204, 255))
            # 地面线 / 中线参考
            d.line([x + 4, y + 1 + GROUND * (cell - 2) / DESIGN,
                    x + cell - 4, y + 1 + GROUND * (cell - 2) / DESIGN],
                   fill=(226, 222, 216, 255))
            d.line([x + cell / 2.0, y + 4, x + cell / 2.0, y + cell - 4],
                   fill=(236, 232, 226, 255))
            thumb = im.resize((cell - 2, cell - 2), Image.LANCZOS)
            sheet.alpha_composite(thumb, (x + 1, y + 1))
            d.text((x + 4, y + cell - 16), f"{c:02d}", font=f_sm,
                   fill=(160, 156, 150, 255))
    sheet.convert("RGB").save(path, "PNG", optimize=True)


# ----------------------------------------------------------------------------
# 主流程
# ----------------------------------------------------------------------------

SMOOTH = True   # 30fps 补帧（--no-smooth 关闭）
QUANTIZE = True  # 保存时量化到 256 色，体积约 1/7，肉眼几乎无差


def save_png(im, path):
    if QUANTIZE:
        im.quantize(colors=256, method=Image.FASTOCTREE).save(path, "PNG", optimize=True)
    else:
        im.save(path, "PNG")


def build_skin(sid, report=False):
    G = SKIN_CLASSES[sid]()
    outdir = ASSETS / sid
    outdir.mkdir(parents=True, exist_ok=True)
    t0 = time.time()
    jobs = []
    sizes = {}
    for name, count, fps, loop, fn in STATES:
        poses = fn(G)
        assert len(poses) == count, f"{sid}/{name}: {len(poses)} poses != {count}"
        sizes[name] = count
        for k, pose in enumerate(poses):
            jobs.append((name, k, dict(pose)))

    def work(job):
        name, k, pose = job
        im = render_frame(G, pose, k)
        save_png(im, outdir / f"{name}_{k:02d}.png")
        return name, k, im

    nw = max(1, min(6, os.cpu_count() or 4))
    results = {}
    if nw > 1:
        from concurrent.futures import ThreadPoolExecutor
        with ThreadPoolExecutor(max_workers=nw) as ex:
            for name, k, im in ex.map(work, jobs):
                results[(name, k)] = im
    else:
        for job in jobs:
            name, k, im = work(job)
            results[(name, k)] = im

    # ---- 30fps 补帧：相邻帧之间插入混合帧（循环状态连最后一帧→第一帧也补）----
    fps_map = {}
    if SMOOTH:
        from PIL import ImageChops
        smooth_results = {}
        for name, count, fps, loop, fn in STATES:
            base = [results[(name, k)] for k in range(count)]
            seq = []
            pairs = [(base[i], base[i + 1]) for i in range(count - 1)]
            if loop and count > 1:
                pairs.append((base[-1], base[0]))
            for i, (a, b) in enumerate(pairs):
                seq.append(a)
                for s in (1, 2):
                    seq.append(Image.blend(a, b, s / 3.0))
            if not loop:
                seq.append(base[-1])
            smooth_results[name] = seq
            fps_map[name] = min(30, fps * 3)
        results = {}
        for name, seq in smooth_results.items():
            for k, im in enumerate(seq):
                results[(name, k)] = im

    frames = {}
    imgmap = {}
    stats = {}
    for name, count, fps, loop, fn in STATES:
        if SMOOTH:
            count = len([1 for (n2, k2) in results.keys() if n2 == name])
        files, imgs = [], []
        for k in range(count):
            im = results[(name, k)]
            # 补帧后新增的中间帧要落盘（原本只有原始帧在 work() 里保存过）
            if SMOOTH:
                save_png(im, outdir / f"{name}_{k:02d}.png")
            files.append(f"{name}_{k:02d}.png")
            imgs.append(im)
            bb = bbox_of(im)
            if bb:
                st = stats.setdefault(name, [1e9, -1e9, 1e9, -1e9])
                cx = (bb[0] + bb[2]) / 2.0
                st[0] = min(st[0], cx); st[1] = max(st[1], cx)
                st[2] = min(st[2], bb[3]); st[3] = max(st[3], bb[3])
        frames[name] = files
        imgmap[name] = imgs

    expected = {n for v in frames.values() for n in v}
    for f in outdir.glob("*.png"):
        if f.name not in expected:
            f.unlink()
    write_manifest(G, outdir, frames, fps_map)
    make_contact_sheet(G, imgmap, ASSETS / f"contact_sheet_{sid}.png")
    n = sum(len(v) for v in frames.values())
    print(f"  [{sid}] {G.name}: {n} frames in {time.time() - t0:.1f}s -> {outdir}")
    if report:
        for name, count, *_ in STATES:
            st = stats.get(name)
            if st:
                print(f"      {name:6s} centerX {st[0]:.1f}..{st[1]:.1f}   "
                      f"footY {st[2]}..{st[3]}")
    return stats


def main(argv=None):
    ap = argparse.ArgumentParser(description="生成咕噜桌宠精灵图")
    ap.add_argument("--only", default=None, help="只生成指定形象 id")
    ap.add_argument("--report", action="store_true", help="输出外接框统计")
    ap.add_argument("--no-smooth", action="store_true", help="不补帧，按原始帧率出图")
    ap.add_argument("--no-quantize", action="store_true", help="不量化调色板（体积大 7 倍）")
    args = ap.parse_args(argv)
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    ids = SKIN_ORDER if not args.only else [args.only]
    global SMOOTH
    global QUANTIZE
    if args.no_smooth:
        SMOOTH = False
    if args.no_quantize:
        QUANTIZE = False
    for i in ids:
        if i not in SKIN_CLASSES:
            ap.error(f"unknown skin id: {i} (available: {', '.join(SKIN_ORDER)})")
    ASSETS.mkdir(parents=True, exist_ok=True)
    t0 = time.time()
    allstats = {}
    if len(ids) > 1:
        from concurrent.futures import ThreadPoolExecutor
        with ThreadPoolExecutor(max_workers=len(ids)) as ex:
            futs = {sid: ex.submit(build_skin, sid, args.report) for sid in ids}
            for sid in ids:
                allstats[sid] = futs[sid].result()
    else:
        for sid in ids:
            allstats[sid] = build_skin(sid, args.report)
    print(f"done: {len(ids)} skin(s) in {time.time() - t0:.1f}s")
    # 总检查
    bad = 0
    cxlo, cxhi = CANVAS * 246.0 / 512.0, CANVAS * 266.0 / 512.0
    ylo, yhi = GROUND * 2 - 8, GROUND * 2 + 8
    for sid, st in allstats.items():
        for name, (cx0, cx1, y0, y1) in st.items():
            if cx0 < cxlo or cx1 > cxhi or y0 < ylo or y1 > yhi:
                print(f"  ! {sid}/{name}: centerX {cx0:.1f}..{cx1:.1f} footY {y0}..{y1}")
                bad += 1
    if bad:
        print(f"WARNING: {bad} state(s) outside anchor tolerance")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
