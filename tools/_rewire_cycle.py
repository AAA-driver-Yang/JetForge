# -*- coding: utf-8 -*-
"""把 Cycle.SolveDesignPoint 的旧实现换成调用 EngineNetwork，
并删掉已经被 TurbineComponent 取代的私有 SolveTurbine。

用大括号配对定位方法体，而不是按行号——行号会随别处改动漂移。
"""
import io, sys

path = r"D:/KSP FEAT/JetForge/KSP/Source/Core/Cycle.cs"
src = io.open(path, encoding="utf-8-sig").read()

def find_method(text, sig):
    i = text.index(sig)
    j = text.index("{", i + len(sig))
    depth = 0
    k = j
    while k < len(text):
        ch = text[k]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return i, k + 1
        k += 1
    raise RuntimeError("unbalanced braces for " + sig)

new_solve = (
    "public static CycleResult SolveDesignPoint(EngineDesignData d)\n"
    "        {\n"
    "            // 架构升级：设计点不再是一个 311 行的函数，而是\n"
    "            // 气路模板（GasPathTemplate）→ 逐部件求解（Components.cs）→ 汇总（EngineNetwork）。\n"
    "            // 公式一行没改，所以设计点数值与改造前逐位相同——回归第 1 段就是钉这个的。\n"
    "            return EngineNetwork.SolveDesign(d).Result;\n"
    "        }"
)

sig = "public static CycleResult SolveDesignPoint(EngineDesignData d)"
a, b = find_method(src, sig)
src = src[:a] + new_solve + src[b:]

sig2 = "private static void SolveTurbine(CycleResult res, EngineDesignData d, string name,"
a2, b2 = find_method(src, sig2)
# 连同前面的空行一起删掉
while a2 > 0 and src[a2 - 1] in " \t\r\n":
    a2 -= 1
src = src[:a2 + 1] + src[b2:]

io.open(path, "w", encoding="utf-8-sig", newline="\n").write(src)
print("ok, lines now:", src.count("\n") + 1)