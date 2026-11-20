# -*- coding: utf-8 -*-
"""半翻检查：同一句里既有已翻的 Loc.T(...)，又有裸中文，就是半中半英。

为什么需要它：Loc.T 的成对设计能保证「一处漏翻=英文参数空着」，但**拼接式**
文案绕过了这个保证——

    "缺省开。关掉之后长度改用存档里的手填值（Length）：那是给"
    + "「真机多长我清楚」的老手留的口子。一般别关——手填的数字跟部件对不上，"
    + Loc.T("就会出现凭空多出来的管道…", "Off means you supply the length by hand…")

编译过、回归绿、中文界面完全正常，只有英文玩家看到半句中文。本地化闸门也数得
到那两条裸中文，但它只告诉你有几条，不告诉你在哪、也不说它和已翻的那半句粘在
一起——所以单独一个闸门，口径和 check_loc 一样：**按文件计数，只许降不许升**。
计数的意义是"还剩几处没拆干净"，不是"有几个字"。
"""
import io
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import check_loc as G

ROOT = "D:/KSP FEAT/JetForge"
SRC = os.path.join(ROOT, "KSP", "Source")
BASE = os.path.join(ROOT, "tools", "mixed_baseline.json")
LOC = re.compile(r'Loc\.T\(\s*"(?:[^"\\]|\\.)*"\s*,\s*"(?:[^"\\]|\\.)*"\s*\)')
LIT = re.compile(r'"((?:[^"\\]|\\.)*)"')


def scan_file(path):
    raw = io.open(path, encoding="utf-8", errors="replace").read()
    body = G.strip_comments(raw)
    hits = []
    pos = 0
    for seg in body.split(";"):
        start = pos
        pos += len(seg) + 1
        if LOC.search(seg) is None:
            continue
        bare = [m.group(1) for m in LIT.finditer(LOC.sub("", seg)) if G.HAN.search(m.group(1))]
        if bare:
            line = body.count("\n", 0, start) + 1
            hits.append((line, bare))
    return hits


def scan():
    cur = {}
    for dirpath, dirs, files in os.walk(SRC):
        dirs[:] = [d for d in dirs if d != "Diagnostics"]
        for name in sorted(files):
            if not name.endswith(".cs"):
                continue
            full = os.path.join(dirpath, name)
            hits = scan_file(full)
            if hits:
                rel = os.path.relpath(full, ROOT).replace("\\", "/")
                cur[rel] = hits
    return cur


def main():
    write = "--write" in sys.argv
    show = "--list" in sys.argv
    cur = scan()
    counts = dict((k, len(v)) for k, v in cur.items())
    total = sum(counts.values())

    if write:
        io.open(BASE, "w", encoding="utf-8", newline="\n").write(
            json.dumps(counts, ensure_ascii=False, indent=1, sort_keys=True) + "\n")
        print("OK 半翻基线已写入：%d 处 / %d 个文件" % (total, len(counts)))
        return 0

    old = {}
    if os.path.exists(BASE):
        old = json.loads(io.open(BASE, encoding="utf-8").read())

    bad = []
    for rel, n in sorted(counts.items()):
        was = old.get(rel, 0)
        if n > was:
            bad.append("%s：%d → %d（多 %d 处）" % (rel, was, n, n - was))
    gone = [k for k in old if counts.get(k, 0) == 0]

    if show or bad:
        sys.stdout.reconfigure(encoding="utf-8")
        for rel, hits in sorted(cur.items()):
            for line, bare in hits:
                print("%s:%d  裸中文 %s" % (rel, line, " | ".join(b[:40] for b in bare)))
    if bad:
        print("FAIL 半翻闸门：这些文件的半中半英变多了")
        for line in bad:
            print("  " + line)
        print("  修法：整句塞进一个 Loc.T（中文在左、英文在右），别用 \"中文\" + Loc.T(...) 拼。")
        return 1
    note = "（%d 处待拆）" % total if total else ""
    extra = ("；已拆干净：" + "、".join(gone)) if gone else ""
    print("OK 半翻闸门：%d 处 / %d 个文件，没有变多%s%s" % (total, len(counts), note, extra))
    return 0


if __name__ == "__main__":
    sys.exit(main())