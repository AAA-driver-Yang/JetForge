# JetForge 1.3.1

**参数化喷气发动机与进气道设计器 · Parametric jet engine & intake designer for Kerbal Space Program 1**

[中文](#中文) · [English](#english) · [安装 / Install](INSTALL.md) · [English install](INSTALL.en.md) · [更新日志 / Changelog](CHANGELOG.md) · [English changelog](CHANGELOG.en.md)

![JetForge GTF high-detail model](screenshots/1.3.0-gtf-model.png)

## 中文

JetForge 把发动机从预设性能零件变为可编辑的工程系统。在机库中设计风扇、压气机、燃烧室、涡轮、喷管与独立进气道，通过几何和部件网络获得模拟性能，而非直接填写推力曲线。适用于 KSP 1.12.x（开发和自检采用 1.12.4 系列）。

### 1.3.1 亮点

- **逐级几何编辑**：压气机与涡轮的轮毂比、环形通流面积和多种流道形态；三维外形与剖视同步改进。
- **声音与视觉**：分层 Waterfall 羽流，按发动机类型、转速、工况、观察方位联动的 18 层循环音效与 3 类事件，风扇与核心机的启动、停车及滑转独立表现。
- **工作点修复**：改善慢车与喘振判据、双轴及三轴匹配，并修复对称进气道流量统计。
- **取功与发电**：设计器管理电量与机械供能，提供游戏 API 供其他模组接入，设置随飞机设计保存。
- **工程工作流**：独立可视化进气道、设计向导、预设与版本化设计库、压气机特性图、性能热力图和测试台。所有结果是游戏工程近似，不是真实发动机认证数据。

## English

JetForge turns a jet engine into an editable engineering system rather than a fixed performance curve. Design its components and a separate intake in the editor, inspect the generated geometry, and explore the simulated behaviour in KSP. Supports KSP 1.12.x (development and self-tests use the 1.12.4 series).

**What's new in 1.3.1**

- Stage-by-stage hub ratios and annulus-based profiles, with constant outer, mean and inner diameter options; improved casing and cutaway consistency.
- Layered Waterfall plumes and engine-specific, RPM-, workload- and view-dependent audio, including 18 loop roles and independent fan/core startup, shutdown and coast-down.
- Improved in-game idle and surge handling, twin-/three-spool matching and symmetric intake flow accounting.
- Electrical generation and a mechanical-energy interface for other game mods, configured in the designer and saved with the design.
- Visual intake editing, design library, wizard, compressor maps, heatmaps and test bench. Simulation values are gameplay-oriented engineering approximations, not certified real-engine data.

## 展示 / Gallery

以下为开发过程中实际 KSP 渲染或界面截图（非 AI 生成）；部分为早期设计器界面，最新菜单布局可能不同。安装包不含展示图。

These are actual KSP renders and editor screenshots from development, not AI-generated imagery. The earlier editor screenshot may differ from the final menu layout. Gallery images are repository-only.

| 高涵道涡扇剖视 / High-bypass cutaway | 低涵道模型 / Low-bypass model |
| --- | --- |
| ![GTF cutaway](screenshots/1.3.0-gtf-cutaway.png) | ![Engine model](screenshots/1.3.0-rd33-model.png) |
| **分层尾焰 / Layered plume** | **游戏内飞行 / In-game flight** |
| ![Plume render](screenshots/1.3.0-plume.png) | ![Flight screenshot](screenshots/1.3.0-flight.png) |
| **特性图 / Compressor map (earlier UI)** | **独立进气道 / Intake editor** |
| ![Compressor map](screenshots/1.3.0-compressor-map.png) | ![Intake editor](screenshots/intake-tilt.png) |

## 安装 / Installation

1. 安装 **ModuleManager、Waterfall、RocketSoundEnhancement、RocketSoundEnhancement-Config-Default**（RSE 默认音效包）。 Install all four dependencies.
2. 将安装包的 `GameData` 合并至 KSP 根目录。 Merge the archive's `GameData` into the KSP installation.
3. 进入机库，搜索 JetForge，放置发动机或独立进气道，再打开设计器。 Search for JetForge in the editor and open the designer.

请参考 [中文安装说明](INSTALL.md) / [English instructions](INSTALL.en.md)。

## 使用与模型边界 / Usage and limitations

使用简易、详细模式或向导编辑，应用设计后检查性能和诊断；旧设计升级前请备份。压气机特性图与取功计算为游戏近似，非逐型实机标定。正式安装包保留录音试听版音色，包含 RSE Default 与 JetSounds 派生音源以及原创效果，各音频的许可独立于代码。

Use Simple or Detailed mode or the wizard; apply a design and review its performance and checks. Back up saves before upgrades. The compressor maps and power model are approximate. The release retains the recorded preview timbre, containing RSE Default and JetSounds adaptations plus original effects under separate audio licenses.

## 目录

| 路径 | 内容 |
| --- | --- |
| `KSP/Source/Core/` | 热力与气动内核。**不依赖 KSP**，可单独编译与回归 |
| `KSP/Source/Core/Arch/` | 部件网络、逐轴转矩、几何接口表、长度/损失、特性图 |
| `KSP/Source/Core/Intake/` | 进气道求解器、激波、型线、多件合成、原版件桥接 |
| `KSP/Source/Core/Diagnostics/` | 状态审计、故障台账、模型档案（纯 .NET，可测） |
| `KSP/Source/Mesh/` | 程序化网格（机身、进气道放样、花瓣、剖视） |
| `KSP/Source/UI/` | 设计器、进气道窗口、型线编辑器、向导、测试台、剖视 |
| `KSP/Source/FX/` | Waterfall 羽流与 RSE 分层声音（全部走反射） |
| `KSP/Source/Diagnostics/` | 实机自检（真启动游戏跑一遍） |
| `KSP/Source/Properties/` | 程序集元数据（版本号与 `Core/Version.cs` 同步） |
| `GameData/JetForge/` | 随包发布的内容：零件 cfg、贴图、声音、Waterfall/RSE 配置、`.version`、词条 |
| `JetForge.Test/` | 回归工程（段数见 `dotnet run` 末行，不引用 UnityEngine） |
| `tools/` | 十九道闸门、贴图/音效生成器、发布打包与备份脚本（分类见 [`tools/README.md`](tools/README.md)） |
| `proto/` | 最早的 Python 原型（移植到 C# 之前的参照实现，不参与构建） |
| `docs/` | 开发记录与技术文档 |
| `photo/` | 模组展示图片 |
| `screenshots/` | 界面截图（SpaceDock 介绍栏直接引这里的 raw 地址） |

发布相关另有两份：`RELEASE.md`（发布清单，A 段自动、B 段人工）与 `SPACEDOCK.md`（商店页介绍底稿）。

## 构建

先告诉构建脚本你的 KSP 装在哪。三种办法，挑一种：

```bash
# ① 写一份 local.props（模板就在仓库根，这份不进版本库，也不会被提交）
cp local.props.example local.props      # 然后把里面的路径改成你的

# ② 环境变量
export JETFORGE_KSP_DIR="C:/Program Files (x86)/Steam/steamapps/common/Kerbal Space Program"

# ③ 命令行
dotnet build KSP/JetForge.csproj -c Release -p:KspDir="C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"
```

然后：

```bash
# 插件（net472，产物自动复制到 KspDir 的 GameData/JetForge 下）
dotnet build KSP/JetForge.csproj -c Release

# 回归（末行必须是「全部回归通过。」）
dotnet build JetForge.Test/JetForge.Test.csproj -c Release
dotnet run --project JetForge.Test/JetForge.Test.csproj -c Release --no-build
```

没配 KspDir 时构建会停下来报一句中文，而不是编出一个"缺引用的成功"。

## 一条命令跑全部检查

```bash
bash tools/run_tests.sh            # 六步：构建 → 十六道闸门+回归 → 实机自检 → 出包 → 发布闸门 → 结论
bash tools/run_tests.sh --no-game  # 跳过实机自检（不启动游戏）
bash tools/run_tests.sh --ci       # 没有 KSP 的机器（CI 用这个）：闸门 + 回归
```

各道闸门管什么、账本文件怎么用，见 [`tools/README.md`](tools/README.md)。
GitHub Actions 跑的是 `--ci` 那一档（[`.github/workflows/ci.yml`](.github/workflows/ci.yml)）——
实机自检与出包要真的游戏目录，只能在本地做。

构建要求：.NET SDK 8+（`net472` 目标）、KSP 1.8~1.12 的 `Managed` 目录下的四个引用
（`Assembly-CSharp` / `UnityEngine` / `UnityEngine.CoreModule` / `UnityEngine.AudioModule`）。
ModuleManager、Waterfall、RocketSoundEnhancement 和 RSE Default 音效包为使用完整功能所需的依赖。新生成的 NetKAN 元数据声明这些依赖。

## 回归与自检

- **回归**：`JetForge.Test` 把 Core 全部路径跑一遍——气路守恒、各站状态、喷管分项、
  进气道（亚/跨/超声速、型线、多件、原版件）、压气机特性图、逐轴转矩、故障台账、存档往返、
  长度与质量标定。末行 `全部回归通过。` 才算过；任何一条超差返回码非 0。
  新加 Core 文件**必须手工加进** `JetForge.Test.csproj` 的 `<Compile Include>`，否则静默丢覆盖。
- **实机自检**：进游戏后 `GameData/JetForge/selftest.log` 会记录 400+ 行结果
  （判据闸门、状态审计、零件网格三角数、原版桥往返、贴图齐全）。看到
  `==== 自检结束 ====` 与 `FAIL 0` 才算跑完。

## 发布

```bash
tools/make_release.sh          # 产出 _release/JetForge-<version>.zip 与解包目录
```

脚本会校验三处版本号一致（`Core/Version.cs`、`Properties/AssemblyInfo.cs`、`JetForge.version`），
不一致直接退出，避免打出 CKAN 拒装的包。

产出的 `.zip` 旁边还会生成一份 `JetForge-<version>.netkan`：里面已经填好包的 sha256 与文件名，
只差一个 `download` 地址（填你上传后的直链，或删掉这一行改用 `$kref`）。
这份元数据是给 CKAN 索引用的，字段都写在文件里，不需要再另写一份。

## 许可 / License

- **Code / 代码：** JetForge 原创代码、脚本及其他原创非音频资产采用 [MIT](LICENSE)。Original code, scripts and non-audio assets are MIT.
- **Audio / 音频：** RSE Default (ensou04 / KSPModStewards) 派生音效保留 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/)；JetSounds / JetSoundsUpdated (JeanTheDragon, Patrick_the_big, linuxgurugamer) 派生音效保留 [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/)。三项原创效果本次分发采用 CC BY-NC-SA 4.0。Audio assets are separately licensed; the complete distribution is non-commercial.
- **Credits / 署名：** [完整音频来源、修改说明、逐文件协议及许可证全文 / file-by-file credits and license texts](GameData/JetForge/Sounds/AUDIO_LICENSE.md)。上游发行者：[RocketSoundEnhancementDefault](https://github.com/KSPModStewards/RocketSoundEnhancementDefault)、[JetSoundsUpdated](https://github.com/linuxgurugamer/JetSoundsUpdated)、[JetSounds 原作者](https://forum.kerbalspaceprogram.com/topic/145737-113-jetsounds-jet-sound-replacement-mod-updated-82116/)。
- KSP 及第三方模组画面权利归其相应权利人，截图内容不转授 MIT。KSP and other mods in screenshots retain their respective rights.
