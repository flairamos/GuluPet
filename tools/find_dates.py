# -*- coding: utf-8 -*-
"""定位中文日期格式的调用点（i18n 需要按语言切换格式）。"""
import io
import os
import re
import sys

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", errors="replace")
CJK_DATE = re.compile(r'"([^"]*[年月日][^"]*)"')
for dirpath, dirs, files in os.walk("src/GuluPet"):
    if "obj" in dirpath or "bin" in dirpath:
        continue
    for fn in files:
        if not fn.endswith(".cs"):
            continue
        p = os.path.join(dirpath, fn)
        for i, line in enumerate(open(p, encoding="utf-8"), 1):
            m = CJK_DATE.search(line)
            if not m:
                continue
            if ("ToString" in line) or ("Format" in line) or ("Span" in line):
                print("%s:%d  %s" % (fn, i, line.strip()))
