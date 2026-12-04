# -*- coding: utf-8 -*-
"""静态体检：硬编码路径、时间用法、设置默认值。"""
import glob
import io
import re

files = glob.glob('src/GuluPet/**/*.cs', recursive=True)

print('== 硬编码绝对路径 ==')
found = 0
for p in files:
    for i, line in enumerate(io.open(p, encoding='utf-8', errors='replace').readlines(), 1):
        if re.search(r'"[A-Za-z]:\\', line):
            found += 1
            print('  %s:%d %s' % (p, i, line.strip()[:90]))
if not found:
    print('  无')

print()
print('== DateTime.Now / UtcNow ==')
now = utc = 0
for p in files:
    t = io.open(p, encoding='utf-8', errors='replace').read()
    now += t.count('DateTime.Now')
    utc += t.count('DateTime.UtcNow')
print('  DateTime.Now: %d   UtcNow: %d' % (now, utc))

print()
print('== Settings 中没有初始值的属性 ==')
t = io.open('src/GuluPet/Core/Models.cs', encoding='utf-8').read()
idx = t.find('class Settings')
block = t[idx:idx + 8000]
lines = block.split('\n')
count = 0
for i, line in enumerate(lines, 1):
    m = re.search(r'public\s+([\w\?<>\[\], ]+?)\s+(\w+)\s*\{\s*get;\s*set;\s*\}', line)
    if m and '=' not in line:
        count += 1
        print('  %-28s %s' % (m.group(2), m.group(1).strip()))
print('  合计:', count)
