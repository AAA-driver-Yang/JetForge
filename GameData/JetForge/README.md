# JetForge

参数化自定义喷气发动机。**画几何 → 算性能**：外形尺寸、压气机/燃烧室/涡轮/加力段的几何决定
推力、耗油率、涵道比、增压比与各转子转速，不是"填性能出曲线"。

## 硬依赖

从第五阶段起，本 mod **硬依赖**下面两个：

| Mod | 用途 | 缺了会怎样 |
| --- | --- | --- |
| **Waterfall** | 尾焰（羽流、激波、热浪、色温全在它上面） | 没有尾焰。自绘尾焰在第五阶段已删，不会再退回。 |
| **RocketSoundEnhancement** | 干态发动机声音（多普勒、空气吸收、梳状滤波） | 干态声音只剩本 mod 自己那几层，不走 RSE 的处理链，听着"没毛边但也没空间感" |

两者都在 `GameData` 里装好后不需要再做任何配置：本 mod 的 `Waterfall.cfg` / `RSE.cfg`
会在检测到它们时自动挂上去（`NEEDS[...]`）。

缺依赖不会崩：零件照样能装、能算、能飞，`KSP.log` 里会有一行
`[JetForge] 缺少必需依赖：…`。

## 目录

```
GameData/JetForge/
  Parts/JetForgeEngine.cfg      零件定义（内嵌一台默认双轴涡扇）
  Waterfall.cfg                 9 个 ModuleWaterfallFX（干/加力 × 冷/中/热）
  WaterfallTemplates.cfg        从原版模板派生的 9 套 JetForge-* 模板
  RSE.cfg                       RSE_Engines 声音组（组名 = engineID = JetForge）
  Sounds/                       九层循环音源（由 RSE 的 JetsTurbines 派生，GPL-3.0）
  Textures/                     冷端/热端/内壁三套贴图 + 法线
  Plugins/JetForge.dll          插件本体
```

## 操作

VAB 里右键零件 → **JetForge 设计器**。残酷模式 8 页（总体/风扇/压气机/燃烧室/涡轮/加力/喷管/热力），
简单模式 3 页。改完点"应用到零件"，质量、造价、外形、羽流、声音一起重算。

右侧栏"我的设计"可以把当前设计存成文件（`GameData/JetForge/UserDesigns/<名字>.cfg`），
同一型号的多个零件之间会自动同步（改了其中一台，装在一起的同款跟着改）。

## 已知取舍

- 设计点与额定点没有分离：打开加力会让设计点按"加力额定"重算（推力 +29%、SFC +91%）。
- 涡扇的耗油率谷底比真机偏低（真机在 85~95% 油门，本模型在低油门）。
- 外形直径按"等效捕获面积"反解，与真机机匣外径有 25% 量级的差别（预设里用 `NacelleDiameter` 校正）。
- 三轴机不做转速解耦（缺压气机特性线时是欠定问题），改为逐台核对涡轮需/供。