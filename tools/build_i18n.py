# -*- coding: utf-8 -*-
"""合并各批次英文词条 -> assets/i18n.en.json，并报告 XAML 未覆盖项。

用法：python tools/build_i18n.py
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))

import i18n_pairs_a  # noqa: E402
import i18n_pairs_b  # noqa: E402

BATCHES = [i18n_pairs_a, i18n_pairs_b]
try:
    import i18n_pairs_c  # noqa: E402
    BATCHES.append(i18n_pairs_c)
except ImportError:
    pass
try:
    import i18n_pairs_d  # noqa: E402
    BATCHES.append(i18n_pairs_d)
except ImportError:
    pass
try:
    import i18n_pairs_e  # noqa: E402
    BATCHES.append(i18n_pairs_e)
except ImportError:
    pass
try:
    import i18n_pairs_f  # noqa: E402
    BATCHES.append(i18n_pairs_f)
except ImportError:
    pass

CJK = re.compile(r"[\u4e00-\u9fff]")
table = {}
dups = []
for mod in BATCHES:
    for zh, en in mod.PAIRS:
        if zh in table and table[zh] != en:
            dups.append(zh)
        table[zh] = en

out = os.path.join(ROOT, "assets", "i18n.en.json")
os.makedirs(os.path.dirname(out), exist_ok=True)
with open(out, "w", encoding="utf-8") as f:
    json.dump({"phrases": table}, f, ensure_ascii=False, indent=1, sort_keys=True)
    f.write("\n")
print("词条数: %d -> %s" % (len(table), out))
if dups:
    print("重复且译文不一致的 key（以最后一批为准）:", len(dups))
    for d in dups[:20]:
        print("  ", d)

# 覆盖率检查：XAML 里出现的所有中文串是否都有译文
missing = []
for dirpath, dirs, files in os.walk(os.path.join(ROOT, "src", "GuluPet")):
    if "obj" in dirpath or "bin" in dirpath:
        continue
    for fn in files:
        if not fn.endswith(".xaml"):
            continue
        txt = open(os.path.join(dirpath, fn), encoding="utf-8").read()
        cands = []
        for m in re.finditer(r'[A-Za-z:.]+="([^"]*)"', txt):
            v = m.group(1)
            if not v.startswith("{"):
                cands.append(v)
        for m in re.finditer(r">([^<>{}]+)<", txt):
            cands.append(m.group(1).strip())
        for v in cands:
            if v and CJK.search(v) and v not in table and v not in missing:
                missing.append(v)

print("XAML 未覆盖: %d" % len(missing))
for m in missing:
    print("  缺:", m)
