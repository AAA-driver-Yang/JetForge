#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""检查「固定宽度的控件 + 英文文案」会不会被裁掉。

为什么需要这道闸：中文一个字约 13 像素宽、英文一个字母约 6.6 像素，
`Loc.T("高度剖面", "Altitude profile")` 配 `GUILayout.Width(80f)` 时，
中文 52 px 放得下、英文 106 px 放不下——**排版是按中文算的，只有英文玩家会被裁**。
这类问题编译过、回归过、中文界面完全正常，只有真把界面切到英文并盯着看才发现。

判定：估算像素宽 > 控件宽 × 0.98 就记一条。基线 `tools/label_fit_baseline.json`
记同「同一句中文 + 同一句英文」的存量，新增即 FAIL——先把缺的补上，别让存量挡住新代码。
"""
import io
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASELINE = os.path.join(ROOT, "tools", "label_fit_baseline.json")
sys.stdout.reconfigure(encoding="utf-8")

CJK_PX = 13.0
LATIN_PX = 6.6
PADDING = 0.98

WIDTH = re.compile(r"GUILayout\.Width\(\s*([0-9.]+)f?\s*\)")
PAIR = re.compile(r'Loc\.T\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\)')


def est_px(text):
    px = 0.0
    for ch in text:
        px += CJK_PX if ord(ch) > 0x2E80 else LATIN_PX
    return px


def key_of(zh, en):
    return zh + " ||| " + en


def scan():
    """返回 [(key, 说明)]，同 key 只留一条（不同宽度取最紧的那个）。"""
    seen = {}
    for base, _dirs, files in os.walk(os.path.join(ROOT, "KSP", "Source")):
        for name in sorted(files):
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            rel = os.path.relpath(path, ROOT).replace("\\", "/")
            with io.open(path, encoding="utf-8", newline="") as f:
                for i, line in enumerate(f.read().splitlines(), 1):
                    m = WIDTH.search(line)
                    if not m:
                        continue
                    width = float(m.group(1))
                    for pair in PAIR.finditer(line):
                        zh, en = pair.group(1), pair.group(2)
                        need = est_px(en)
                        if need <= width * PADDING:
                            continue
                        k = key_of(zh, en)
                        note = "%s:%d 宽 %.0f px，英文约 %.0f px" % (rel, i, width, need)
                        if k not in seen or need / width > seen[k][0]:
                            seen[k] = (need / width, note)
    return [(k, v[0], v[1]) for k, v in seen.items()]


def main():
    rows = scan()
    if "--write" in sys.argv:
        data = {"total": len(rows), "keys": sorted(k for k, _r, _n in rows)}
        with io.open(BASELINE, "w", encoding="utf-8", newline="\n") as f:
            json.dump(data, f, ensure_ascii=False, indent=1, sort_keys=True)
        print("已重设基线：%d 处英文文案在固定宽度里放不下" % len(rows))
        return 0

    if not os.path.exists(BASELINE):
        print("FAIL 找不到基线 tools/label_fit_baseline.json（先跑 --write）")
        return 1
    with io.open(BASELINE, encoding="utf-8") as f:
        base = set(json.load(f)["keys"])

    fresh = [(k, r, n) for k, r, n in rows if k not in base]
    gone = base - set(k for k, _r, _n in rows)
    if fresh:
        print("新增 %d 处放不下的英文文案（存量 %d 处）：" % (len(fresh), len(base)))
        for _k, ratio, note in fresh:
            print("  %.2f×  %s" % (ratio, note))
        return 1
    print("OK 固定宽度控件：没有新增放不下的英文文案（存量 %d 处）" % len(base))
    if gone:
        print("   另有 %d 处已修好，可以 --write 重设基线" % len(gone))
    return 0


if __name__ == "__main__":
    sys.exit(main())