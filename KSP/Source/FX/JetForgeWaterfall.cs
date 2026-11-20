using System;
using System.Collections;
using System.Reflection;
using System.Text;
using UnityEngine;
using JetForge.Core;

namespace JetForge.FX
{
    /// <summary>
    /// 羽流构型。原版 AJE 那套的分组依据就是"实际架构"；我们又多切了一刀：
    /// **同一台机器，加力温度不同，火色不是一个东西**。1900 K 的老涡喷是暖白黄，
    /// 2100 K 的三代机是蓝白甚至发紫——这个差别玩家一眼就能看见，所以按温度分三档。
    /// </summary>
    public enum PlumeClass
    {
        DryLow = 0,     // 低涵道 / 涡喷的干态
        DryHigh = 1,    // 高涵道（民航那类）的干态：羽流近不可见、更淡
        DryOld = 2,     // 早期涡喷干态：偏琥珀灰，带烟
        WetJetWarm = 3, // 涡喷加力，T7 < 1850 K
        WetJetMid = 4,  // 涡喷加力，1850~2000 K
        WetJetHot = 5,  // 涡喷加力，> 2000 K
        WetFanWarm = 6, // 涡扇加力，T7 < 1900 K
        WetFanMid = 7,  // 涡扇加力，1900~2050 K
        WetFanHot = 8,  // 涡扇加力，> 2050 K
    }

    /// <summary>
    /// 把 Waterfall 挂到每台发动机上，尺寸按这台机器的喷口算，强度按加力比例算。
    ///
    /// 为什么不在这里现造模块：`Part.AddModule(ConfigNode, forceAwake)` 在游戏里返回 null
    /// （自检实测"造模块：失败（AddModule 返回空）"）。所以模块写在
    /// `GameData/JetForge/Waterfall.cfg` 的 `@PART[JetForgeEngine]:NEEDS[Waterfall]` 里，
    /// 一次挂四个（两种干态、两种加力）。KSP 会为**每个零件实例**克隆一份模块，
    /// 所以我们依然能给每台机器不同的羽流。
    ///
    /// 两个关键教训写在这里，别再犯：
    /// 1. 原版模板的 tStrength 是**按 KSP 油门**写的，过 0.699 就跳到峰值——直接用就会
    ///    "油门 70% 以下也起火"。我们的模板（WaterfallTemplates.cfg）改成了按"加力比例"
    ///    写曲线，再用 controller override 把比例灌进去。
    /// 2. 原版模板的 tScale 让直径随油门变。我们的模板把它改成恒 1.0——否则调油门时
    ///    整条羽流会变细（玩家报的第二个故障）。
    ///
    /// 依赖关系：不写 csproj 引用、不往 Waterfall 的安装目录里塞文件（用户规矩）。
    /// 没装 Waterfall 时 cfg 补丁被 NEEDS 挡掉，这里安静地退回自绘尾焰。
    /// </summary>
    public sealed class JetForgeWaterfall
    {
        /// <summary>九套模板的 moduleID（顺序与 <see cref="PlumeClass"/> 的值一一对应，索引就是枚举值）。</summary>
        private static readonly string[] ModuleIds =
        {
            "jetforge_dry_low",
            "jetforge_dry_high",
            "jetforge_dry_old",
            "jetforge_wet_jet_warm",
            "jetforge_wet_jet_mid",
            "jetforge_wet_jet_hot",
            "jetforge_wet_fan_warm",
            "jetforge_wet_fan_mid",
            "jetforge_wet_fan_hot",
        };

        /// <summary>九套模板名，与 ModuleIds 同序。</summary>
        private static readonly string[] TemplateNames =
        {
            "JetForge-Dry-LowBypass",
            "JetForge-Dry-HighBypass",
            "JetForge-Dry-OldJet",
            "JetForge-Wet-Jet-Warm",
            "JetForge-Wet-Jet-Mid",
            "JetForge-Wet-Jet-Hot",
            "JetForge-Wet-Fan-Warm",
            "JetForge-Wet-Fan-Mid",
            "JetForge-Wet-Fan-Hot",
        };

        /// <summary>加力温度分档：涡喷暖/中分界 1850 K、中/热分界 2000 K。</summary>
        public const double JetWarmCut = 1850.0;
        public const double JetHotCut = 2000.0;
        /// <summary>涡扇比涡喷整体高 50 K——风扇的涵道冷气掺进来，同样推力下尾温略高。</summary>
        public const double FanWarmCut = 1900.0;
        public const double FanHotCut = 2050.0;

        public const int ClassCount = 9;

        /// <summary>高涵道的分界。2.5 以上（CFM56 那类 5~9 的除外）都已经算"风扇占主导"。</summary>
        public const double HighBypassCut = 2.5;

        /// <summary>
        /// 参考喷口半径：原版的模板就是按这个尺寸 authored 的。
        /// 标定来自 StockWaterfallEffects 自己的配置——Panther/Rapier/Whiplash/Goliath
        /// 全是 `scale = 1,1,1`（喷口半径约 0.35 m），Juno 0.33（约 0.11 m），
        /// Ant 0.0595（约 0.02 m）。三点连成一条线：缩放 ≈ 半径 / 0.35，三轴一致。
        /// </summary>
        public const double RefNozzleRadius = 0.35;

        public const double MinScale = 0.12;
        public const double MaxScale = 1.60;

        /// <summary>
        /// 羽流半径相对喷口半径再收一点。
        ///
        /// 玩家报的是"可变喷管直径小了，会被尾焰挡住，并且穿模"——模板按 0.35 m 的机器
        /// authored，等比缩到我们的尺寸后，羽流外缘正好压在喷口唇口上：从侧后方看，
        /// 火焰把喷管那圈花瓣整个包住，还能看到羽流的圆柱面从喷管外壁里穿出来。
        /// 真机的加力火焰根部是从喷管**内**出来的，比出口直径细一圈。
        /// 0.88 是让外缘退到唇口内侧的值；三轴仍然一致（缩半径，不是只缩某一轴）。
        /// 又收到 0.84：玩家说"缩小一点，略微存在穿模"——0.88 还有一点点压住花瓣边缘，
        /// 从正后方看能看到羽流圆柱面从花瓣缝里露出来。0.84 对应出口半径的 84%，
        /// 真机加力火焰根部大约就是这个量级（火焰是被喷口"挤"出来的，不是贴着壁面走）。
        /// </summary>
        public const double PlumeRadiusFactor = 0.84;

        /// <summary>
        /// 热浪外缘相对**核心喷口**出口半径的倍数。真机的热浪是喷口外缘内侧那一圈
        /// 上升的热气，比喷口略细；它跟外涵风扇直径无关。
        /// 实测玩家还在报穿模，从 0.90 收到 0.85。
        /// </summary>
        public const double HazeRadiusFactor = 0.85;

        /// <summary>
        /// 折射柱在模板里 authored 的半径（模板单位）。**干湿两套不一样**：
        /// `JetForge-Wet-*` 是从原版加力模板派生的 0.60，`JetForge-Dry-*` 是 0.70。
        /// 上一版统一按 0.60 归一，干态热浪就胖了 17%；更要命的是玩家报的
        /// "直径等于风扇直径"——那是我们算的缩放**根本没落到折射柱上**，
        /// 它显示的还是模板原值 0.6 单位（≈1.2 m 直径，正好是 JF-1 的风扇直径）。
        /// </summary>
        public const double WetHazeAuthoredR = 0.60;
        public const double DryHazeAuthoredR = 0.70;

        /// <summary>热浪模板缩放（模板里折射柱半径 authored 0.6 单位）。自检要读。</summary>
        public double HazeScale = 1.0;

        /// <summary>热浪要落到多粗（米）。自检拿它跟喷口半径对账。</summary>
        public double HazeRadius = 0.0;

        /// <summary>
        /// 喷口半径 → 模板缩放。
        ///
        /// **上一版这里错得离谱**：按"半径 × 6.5 / × 10"给三个轴，等于把模板里
        /// 25 单位长的加力折射柱拉成 98 m。玩家看到的"巨大光墙"不是贴图问题，
        /// 是站在一根近百米长的加法圆柱里面看它的内壁。
        /// 原版从来不单独拉长某一轴——长度是模板自带的，我们只该按尺寸等比缩。
        /// </summary>
        public static double PlumeScale(double nozzleRadius)
        {
            if (nozzleRadius <= 0.001) return 0.0;
            double s = nozzleRadius * PlumeRadiusFactor / RefNozzleRadius;
            if (s < MinScale) s = MinScale;
            if (s > MaxScale) s = MaxScale;
            return s;
        }

        public static string ModuleIdOf(PlumeClass c)
        {
            int i = (int)c;
            if (i < 0 || i >= ClassCount) return ModuleIds[0];
            return ModuleIds[i];
        }

        public static string TemplateOf(PlumeClass c)
        {
            int i = (int)c;
            if (i < 0 || i >= ClassCount) return TemplateNames[0];
            return TemplateNames[i];
        }

        /// <summary>按"这一刻"的加力出口温度挑湿态模板。
        ///
        /// 设计期那套 `Classify` 只回答"这台机器最热能烧到多少"，它不知道玩家现在烧到多少。
        /// 同一条管子，加力 0.3 和 1.0 的出口温度差好几百 K，颜色和透明度不该一样。
        /// 每帧调用，只有模板真的换了才动模块。
        /// </summary>
        public void SetHotState(double t7)
        {
            if (!Attached || !_allowWet) return;
            if (t7 < 400.0) return;
            PlumeClass want = ClassifyHot(_isTurbojet, t7);
            if (want == WetClass) return;
            WetClass = want;
            EnableOnly(DryClass, want);
            _wetPushed = false;
            _dryPushed = false;
            _wetLevel = -1.0;
            _throttleCtrl[(int)want] = null;
            try { Debug.Log("[JetForge] 羽流换档：" + TemplateOf(want) + "（实际加力出口 " + t7.ToString("F0") + " K）"); }
            // 探测豁免：换档日志打不出来不影响换档本身
            catch (Exception) { }
        }

        /// <summary>给定出口温度和涡喷/涡扇，落到具体那套湿态模板。</summary>
        public static PlumeClass ClassifyHot(bool turbojet, double t7)
        {
            if (turbojet)
            {
                if (t7 < JetWarmCut) return PlumeClass.WetJetWarm;
                if (t7 < JetHotCut) return PlumeClass.WetJetMid;
                return PlumeClass.WetJetHot;
            }
            if (t7 < FanWarmCut) return PlumeClass.WetFanWarm;
            if (t7 < FanHotCut) return PlumeClass.WetFanMid;
            return PlumeClass.WetFanHot;
        }

        /// <summary>设计 → 羽流构型。判据全部来自设计本身，不是玩家勾的：
        /// ① 涡喷还是涡扇（有没有风扇）；② 干态看涵道比（2.5 以上算高涵道）；
        /// ③ 湿态看这台机器自己的加力出口温度 `Afterburner.ExitTemp`。
        /// </summary>
        public static PlumeClass Classify(EngineDesignData d, bool wantWet)
        {
            bool turbojet = d == null || d.Kind == EngineKind.Turbojet;
            if (wantWet)
            {
                double t7 = 1900.0;
                // 探测豁免：取不到加力出口温度就用 1900 K 兜底
                try { if (d != null && d.Afterburner != null) t7 = d.Afterburner.ExitTemp; } catch { }
                if (turbojet)
                {
                    if (t7 < JetWarmCut) return PlumeClass.WetJetWarm;
                    if (t7 < JetHotCut) return PlumeClass.WetJetMid;
                    return PlumeClass.WetJetHot;
                }
                if (t7 < FanWarmCut) return PlumeClass.WetFanWarm;
                if (t7 < FanHotCut) return PlumeClass.WetFanMid;
                return PlumeClass.WetFanHot;
            }
            if (turbojet)
            {
                // 早期涡喷（Jumo 004 / J35 那代）干态是有烟的琥珀灰，不能和 CFM56 那种
                // 近无色的尾流用同一套贴图。技术级是这台机器自带的数据，不用玩家勾。
                if (EraYear(d) <= OldJetEraCut) return PlumeClass.DryOld;
                return PlumeClass.DryLow;
            }
            double bpr = 0.0;
            // 探测豁免：涵道比算不出就当涡喷一类羽流
            try { bpr = d.BypassRatio(); } catch { }
            return bpr > HighBypassCut ? PlumeClass.DryHigh : PlumeClass.DryLow;
        }

        /// <summary>1960 年以前算早期涡喷（Jumo 004 1944、J35 1947、J57 1950 都还在冒烟）。</summary>
        public const int OldJetEraCut = 1958;

        /// <summary>从技术级名字里抠出年代，抠不出按 1970 处理（宁可少用老贴图）。</summary>
        private static int EraYear(EngineDesignData d)
        {
            try
            {
                if (d == null || d.Tech == null || string.IsNullOrEmpty(d.Tech.Name)) return 1970;
                string n = d.Tech.Name;
                string digits = "";
                for (int i = 0; i < n.Length && digits.Length < 4; i++)
                    if (n[i] >= '0' && n[i] <= '9') digits += n[i];
                int y;
                if (digits.Length == 4 && int.TryParse(digits, out y)) return y;
                if (digits.Length == 2 && int.TryParse(digits, out y)) return 1900 + y;
            }
            // 探测豁免：模板年代解析失败就当 1970 年代那套
            catch { }
            return 1970;
        }

        public bool Attached;
        public string Note = "";
        /// <summary>cfg 里真找到了几个模块（自检用，应该是 9）。</summary>
        public int FoundModules;
        /// <summary>三轴统一缩放（对应模板的 authored 尺寸）。</summary>
        public double ScaleR;
        /// <summary>湿态单独一套缩放（跟核心机/加力段出口半径，而不是外涵出口）。</summary>
        public double ScaleRWet;
        /// <summary>兼容旧读数用：羽流等效长度 = 半径 × 缩放 × 25（加力模板最长那根）。</summary>
        public double ScaleL;
        /// <summary>这台机器实际选中的构型。</summary>
        public PlumeClass DryClass = PlumeClass.DryLow;
        public PlumeClass WetClass = PlumeClass.WetJetMid;

        private readonly PartModule[] _mods = new PartModule[ClassCount];
        private readonly object[] _throttleCtrl = new object[ClassCount];
        private bool _routed;
        /// <summary>这台是涡喷还是涡扇（运行时换档要它，不能每次去问设计）。</summary>
        private bool _isTurbojet;
        /// <summary>花瓣开度：收起来时实际出口比唇口小，羽流必须跟着变细。</summary>
        private float _openFrac = 1f;
        private float _scaleOpen = -1f;

        /// <summary>同一件零件上的引擎模块（缓存）：花瓣开度要吃它的换算转速。</summary>
        private KSP.ModuleJetForgeEngine _engine;
        private EngineDesignData _design;
        private bool _scaleApplied;
        /// <summary>上一次真正写缩放的时刻。Waterfall 自己每帧也会重新套模板偏移，
        /// 我们写进去的被它按原值刷回去过一次（玩家看到的"直径还是风扇那么大"），
        /// 所以隔一秒重写一次——便宜，且能把"被刷回去"这件事关在门外。</summary>
        private float _scaleTick;
        /// <summary>热浪这一帧该不该亮（关车/慢车到底就该没有）。</summary>
        private bool _hazeOn = true;
        private string _sig = "";
        private double _wetLevel = -1.0;
        private double _dryLevel = -1.0;
        /// <summary>这两路的比例是不是真的写进模板控制器了（写不进去就每帧重试）。</summary>
        private bool _wetPushed;
        private bool _dryPushed;
        private int _pushState = -1;
        private float _noPush;
        private bool _noPushWarned;
        private bool _wetOn = true;
        /// <summary>这台机器的设计里到底有没有加力。没有就一个湿模块都不许开。</summary>
        private bool _allowWet = true;
        /// <summary>九个模块各自"想要开/已经开"。FX 表是模块 Start() 后才有的，得重试。</summary>
        private readonly bool[] _wantOn = new bool[ClassCount];
        private readonly bool[] _isOn = new bool[ClassCount];
        /// <summary>这个模块的开关状态有没有确认过（没确认过就必须动手，不能拿默认 false 当"已关"）。</summary>
        private readonly bool[] _known = new bool[ClassCount];
        /// <summary>没选中的模块有没有把油门控制器钉过 0（SetEnabled 万一失效，它们也不能亮）。</summary>
        private readonly bool[] _darkPushed = new bool[ClassCount];
        private float _darkTick;
        private bool _enableLogged;
        /// <summary>羽流挂在哪个零件上（由 `Sync` 记下）：`SyncScale` 要顺着它问引擎模块的换算转速。</summary>
        private Part _part;

        /// <summary>这台机器有没有加力燃烧室。没有的机器不许有喷流层，只留热浪。</summary>
        private bool _hasAb = true;

        /// <summary>喷流层现在是开着的还是关着的（只在真的变了才动手）。</summary>
        private bool _plumeShown = true;

        private static bool _probed;
        private static bool _available;

        /// <summary>AssemblyLoader 里有没有 Waterfall。</summary>
        public static bool Available()
        {
            if (_probed) return _available;
            _probed = true;
            try
            {
                for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
                {
                    var la = AssemblyLoader.loadedAssemblies[i];
                    if (la == null || la.assembly == null) continue;
                    if (la.assembly.GetName().Name == "Waterfall") { _available = true; break; }
                }
            }
            catch { _available = false; }
            return _available;
        }

        /// <summary>
        /// 按这台机器的设计同步（构型选择 / 尺寸）。每帧调用都行，重活有缓存。
        /// <paramref name="wantWet"/> 只表示"这台的构型允许加力"，真正的开关在
        /// `_allowWet`（取自设计里的 `Afterburner.Enabled`）——两者都成立才开湿模块。
        /// </summary>
        public void Sync(Part part, EngineDesignData d, bool wantWet)
        {
            if (part == null || d == null) return;
            // 记下零件：`SyncScale` 要顺着它去问发动机模块的换算转速。这里每帧都会走，
            // 赋值一次 string 级的开销，比在 SetLevel 里加一个可能为空的参数干净。
            _part = part;
            if (!Available()) { Note = "未装 Waterfall，用自绘尾焰"; return; }

            if (!_routed)
            {
                int found = 0;
                for (int i = 0; i < ClassCount; i++)
                {
                    _mods[i] = FindModule(part, ModuleIds[i]);
                    if (_mods[i] != null) found++;
                }
                if (found == 0)
                {
                    Note = "cfg 里没有 ModuleWaterfallFX（补丁没生效或 Waterfall 版本不认 TEMPLATE？）";
                    return;
                }
                Attached = true;
                _routed = true;
                _scaleApplied = false;
                FoundModules = found;
                _part = part;
            }

            DryClass = Classify(d, false);
            WetClass = Classify(d, true);
            _isTurbojet = d.Kind == EngineKind.Turbojet;
            _design = d;
            _hasAb = d.Afterburner != null && d.Afterburner.Enabled;

            // 这台机器压根没有加力：湿模块一个都不许开。
            //
            // 玩家报的"没配备加力燃烧室的发动机也产生了长长的尾焰"就是这个——
            // `EnableOnly` 原先无条件把选中的湿模块打开，而它的 throttle 控制器
            // 只要读到 KSP 油门就会被点亮（我们灌 0 才有用，灌不进去时满油门就是全亮）。
            // 所以这里先看设计，没加力就把整组湿模块按死。
            bool allowWet = wantWet && d.Afterburner != null && d.Afterburner.Enabled;
            if (allowWet != _allowWet)
            {
                _allowWet = allowWet;
                _wetOn = !allowWet;           // 强制下一帧走一次开关
                _wetLevel = -1.0;
                _wetPushed = false;
            }

            string sig;
            try { sig = DesignSignature.Of(d); } catch { sig = ""; }
            if (!_scaleApplied || sig != _sig)
            {
                ApplyScale(d);
                EnableOnly(DryClass, WetClass);
                _sig = sig;
                _wetLevel = -1.0;
                _dryLevel = -1.0;
                // 换了构型 = 换了模块，之前的"已灌进去"作废
                _wetPushed = false;
                _dryPushed = false;
                _throttleCtrl[(int)WetClass] = null;
                _throttleCtrl[(int)DryClass] = null;
            }
        }

        private void ApplyScale(EngineDesignData d)
        {
            try
            {
                // 干态与湿态两套直径：干态大涵道机最外圈是风扇气流（外涵出口），
                // 加力火光只从核心喷口/加力段出口出来。以前九个模块共用同一个缩放，
                // 于是"加力尾焰比核心机粗一大圈"——玩家一眼就看出来不对。
                //
                // 可变喷管还要再压一道：花瓣收起来时实际出口比唇口小（0.88 倍），
                // 羽流按唇口算就会从叶片缝里钻出去——那是"穿模"的另一半原因。
                double rDry = JetForgeMeshBuilder.PlumeRadiusLimited(d, false, _openFrac);
                double rWet = JetForgeMeshBuilder.PlumeRadiusLimited(d, true, _openFrac);
                if (rDry <= 0.001) rDry = rWet;
                if (rWet <= 0.001) rWet = rDry;
                if (rWet <= 0.001) return;
                ScaleR = PlumeScale(rDry);
                ScaleRWet = PlumeScale(rWet);
                if (ScaleR <= 0.0) return;

                // 热浪按**核心喷口**出口半径定，与外涵风扇直径无关。
                // 归一除的必须是"这一档模板自己 authored 的半径"，否则干态会胖 17%。
                double rCoreExit = JetForgeMeshBuilder.NozzleExitRadius(d);
                double hazeR = rCoreExit * HazeRadiusFactor;
                HazeRadius = hazeR;
                double hazeScale = hazeR > 0.001 ? hazeR / 0.6 : ScaleR;
                HazeScale = hazeScale;
                // 三轴一致。原版也是三轴一致的——单独拉长某一轴会把圆柱拉成一块板。
                bool ok = false;
                for (int i = 0; i < ClassCount; i++)
                {
                    if (_mods[i] == null) continue;
                    double s = IsWetClass((PlumeClass)i) ? ScaleRWet : ScaleR;
                    double authored = IsWetClass((PlumeClass)i) ? WetHazeAuthoredR : DryHazeAuthoredR;
                    double hz = hazeR > 0.001 ? hazeR / authored : s;
                    ok |= ApplyOffsets(_mods[i], new Vector3((float)s, (float)s, (float)s),
                                       new Vector3((float)hz, (float)hz, (float)hz), false);
                }
                // FX 还没初始化时写不进去，下一帧再来（Waterfall 在 Start 里才建效果）
                _scaleApplied = ok;
                _scaleTick = Time.time;
                if (ok) _scaleOpen = _openFrac;
                Note = string.Format("干喷口 {0:F2} m / 加力出口 {1:F2} m｜模板缩放 {2:F2} / {3:F2}"
                    + "｜热浪半径 {4:F2} m（按核心喷口×{5:F2}，干/湿各按自己模板的 {6:F2}/{7:F2} 归一）",
                    rDry, rWet, ScaleR, ScaleRWet, hazeR, HazeRadiusFactor,
                    DryHazeAuthoredR, WetHazeAuthoredR);
            }
            catch (Exception e) { Note = "缩放失败：" + e.Message; }
        }

        /// <summary>花瓣开度变了就重新算一次缩放（收起来时羽流要跟着变细）。</summary>
        /// <remarks>
        /// 换算转速是模块内的状态，羽流自己算不出来，得顺着零件去问发动机模块。
        /// 零件引用在 `Sync` 里记下来（`_part`），不从这里传参：`SetLevel` 是外部
        /// 调用方每帧都敲的公开口子，为这一个数改它的签名不值。
        /// </remarks>
        private void SyncScale(EngineDesignData d, double throttle, double abFrac)
        {
            if (d == null) return;
            if (d.Nozzle == NozzleKind.Converging) return;
            // 开度必须与花瓣网格同一个来源。以前这里用的是 NozzleOpenFrac（0.30+0.45·油门+0.35·加力
            // 的退役近似），网格走的是 NozzleVisual.OpenFor —— 两套数不同步时，
            // 喷管张开了羽流还卡在旧直径，玩家报的"穿模"就是这个。
            //
            // 传的也必须是换算转速：干态开度吃的是 `DryFactor(N/√θ)`，拿油门喂进去
            // 在高空会各说各话（求解器限换算转速、羽流按油门算）。这里去问同一件
            // 零件上的引擎模块要那个数；要不到才退回油门——那是"只能这么办"，不是等价。
            double nc = throttle;
            KSP.ModuleJetForgeEngine eng = _engine;
            if (eng == null && _part != null)
            {
                eng = _part.FindModuleImplementing<KSP.ModuleJetForgeEngine>();
                _engine = eng;
            }
            if (eng != null) nc = eng.ConvertedSpeedNow;
            float open = (float)JetForge.Core.NozzleVisual.OpenFor(
                JetForgeMeshBuilder.NozzleExitRadius(d), nc, abFrac,
                d.Nozzle == NozzleKind.ConvergingDiverging,
                d.Nozzle != NozzleKind.Converging, d.PetalLengthFrac);
            // 开度没变也要周期性重写一次缩放：Waterfall 会在自己的 Update 里重新套模板
            // 偏移，我们写进去的值会被按原值刷回去——那正是"热浪直径还是风扇那么大"。
            bool stale = Time.time - _scaleTick > 1.0f;
            if (Math.Abs(open - _scaleOpen) < 0.02 && !stale && _scaleApplied) return;
            _openFrac = open;
            ApplyScale(d);
        }

        /// <summary>湿态那六类（WetJetWarm 起）——它们的直径要跟核心机/加力段出口。</summary>
        public static bool IsWetClass(PlumeClass c)
        {
            return c >= PlumeClass.WetJetWarm;
        }

        /// <summary>
        /// 只留选中的干/湿两个模块，其余七个关掉——九个模块一起渲染是白烧帧。
        ///
        /// 这里**只记"想要什么"，不保证已经办到**：`ModuleWaterfallFX.FX` 那串效果是
        /// 它自己 `Start()` 里建的，我们在 `Sync` 的帧上拿到的是空表，`SetEnabled` 一个
        /// 都没调到（也不报错）。上一版就死在这儿：玩家看到的是**九个模板一起亮**——
        /// 所以"没加力的机器也有尾焰"，而且"颜色都差不多"（混在一起了）。
        /// 真正的开关交给 `EnsureEnabled()`，每帧重试，直到那个模块的 FX 表不为空。
        /// </summary>
        private void EnableOnly(PlumeClass dry, PlumeClass wet)
        {
            for (int i = 0; i < ClassCount; i++)
            {
                _wantOn[i] = (PlumeClass)i == dry || ((PlumeClass)i == wet && _allowWet);
                _known[i] = false;          // 换了构型：旧的"已确认"作废，重新落一遍
                _darkPushed[i] = false;
            }
        }

        /// <summary>
        /// 把"想要开/关"落到模块上。办到了才记账，办不到下一帧再来。
        /// 返回是否这一帧还有没落地的。
        /// </summary>
        private bool EnsureEnabled()
        {
            bool pending = false;
            for (int i = 0; i < ClassCount; i++)
            {
                PartModule mod = _mods[i];
                if (mod == null) continue;
                if (_known[i] && _isOn[i] == _wantOn[i]) continue;
                if (ApplyEnabled(mod, _wantOn[i]))
                {
                    _known[i] = true;
                    _isOn[i] = _wantOn[i];
                    _darkPushed[i] = false;
                }
                else pending = true;
            }
            return pending;
        }

        /// <summary>
        /// 把"当前该有多强的羽流"灌进控制器。干态给油门、湿态给加力比例。
        ///
        /// 这两个数之所以必须由我们说了算：原版模板是拿 KSP 油门当曲线的横轴，
        /// 而我们这边"加力开没开"跟油门不是一回事（AJE 式是 70% 以上按比例，
        /// 但手动强制开时低油门也是满加力）。override 掉 throttle 控制器之后，
        /// 模板曲线的横轴就变成我们喂的数——加力没点亮时它真的是 0。
        ///
        /// **干态要跟着加力比例退掉**：加力点着以后主喷流被它顶掉，干羽流再按满油门
        /// 亮着就是"底下还挂着一根"。乘 (1 − 0.85·加力比例) 让两者交叉淡出，
        /// 过渡的那 1.3 秒里两套同时在，但不打架。
        /// </summary>
        public void SetLevel(double abFrac, double throttle)
        {
            if (!Attached) return;
            if (abFrac < 0.0) abFrac = 0.0;
            if (abFrac > 1.0) abFrac = 1.0;
            if (throttle < 0.0) throttle = 0.0;
            if (throttle > 1.0) throttle = 1.0;

            double dry = DryLevel(_design, throttle, abFrac);

            // 没有加力燃烧室的机器：干羽流层本来就被关掉了（见 SetPlumeLayers），
            // 但热浪那一层要靠这个数才动得起来。以前这里给 0（因为"没加力就不该有火"），
            // 于是热浪被钉在一个固定强度上——玩家看到的是"关车了还在、也不随油门变"。
            bool abFitted = _design != null && _design.Afterburner != null && _design.Afterburner.Enabled;
            if (!abFitted) dry = HazeLevel(throttle);

            // 再加一道硬闸：加力没点亮（比例 <0.02）就把湿模块整块关掉。
            // 曲线本身在 0 处是不透明的，但模板里还有 `core`/`edgeCore` 这类由 mach
            // 驱动的 EFFECT，它们在油门 0 也能亮一点——玩家看到的就是"没开加力却有火"。
            bool wetOn = _allowWet && abFrac > 0.02;
            _wetOn = wetOn;
            _wantOn[(int)WetClass] = wetOn;
            _wantOn[(int)DryClass] = true;

            // 开关状态每帧确认一次：FX 表是模块 Start() 之后才有的，
            // 早几帧办不到的，这里会一直重试到办到为止。
            bool pendingEnable = EnsureEnabled();
            if (pendingEnable && !_enableLogged)
            {
                _enableLogged = true;
                Debug.Log("[JetForge] 羽流模块开关还没落地（FX 表为空＝还没 Start），继续重试｜" + Diag());
            }

            // 花瓣开度变了就重算缩放：可变喷管收起来时实际出口比唇口小，
            // 羽流按唇口算就会从叶片缝里钻出去。
            SyncScale(_design, throttle, abFrac);

            // 没选中的七个模块：把它们的油门控制器钉在 0。
            // 光靠 SetEnabled 不够——它一旦失效（反射找不到方法、FX 表刚建好还没挂上），
            // 那些模板就会拿 KSP 油门当横轴自己亮起来，九套颜色叠在一起。
            if (Time.time - _darkTick > 0.5f)
            {
                _darkTick = Time.time;
                for (int i = 0; i < ClassCount; i++)
                {
                    if (_wantOn[i] || _mods[i] == null) continue;
                    if (_darkPushed[i]) continue;
                    if (PushLevel(_mods[i], (PlumeClass)i, 0.0)) _darkPushed[i] = true;
                }
            }
            if (!_allowWet)
            {
                // 没加力：湿模块已关，这里再把它的强度钉在 0。
                // 只关模块不钉强度是不够的——模板里还有 core/edgeCore 这类由 mach
                // 驱动的 EFFECT，它们在模块重新被别的路径打开时会自己亮。
                if (_wetLevel != 0.0 || !_wetPushed)
                {
                    _wetLevel = 0.0;
                    _wetPushed = PushLevel(_mods[(int)WetClass], WetClass, 0.0);
                }
            }

            // 死区只配给"写成功了"的那一次。
            //
            // 上一版这里是 `if (值变了) PushLevel(...)`，结果：控制器是 ModuleWaterfallFX
            // 的 Start() 才建的，头几帧 FindController 必然返回 null，PushLevel 直接 return
            // （不抛错、不报警）。而加力比例一旦稳定（比如一直满油门 1.0），"值变了"就永远
            // 不成立 → 我们再没重试过 → override 一次都没灌进去 → 模板照样读 KSP 油门。
            // 玩家看到的就是"加力尾焰跟着油门 0~100% 变"，我改了两版都没动到它。
            if (_allowWet && (Math.Abs(abFrac - _wetLevel) > 0.01 || !_wetPushed))
            {
                _wetLevel = abFrac;
                _wetPushed = PushLevel(_mods[(int)WetClass], WetClass, abFrac);
            }
            if (Math.Abs(dry - _dryLevel) > 0.01 || !_dryPushed)
            {
                _dryLevel = dry;
                _dryPushed = PushLevel(_mods[(int)DryClass], DryClass, dry);
            }

            // 灌进去没有，必须有话说——上一版就是"没灌进去也不吭声"，
            // 玩家只能看见尾焰跟着油门跑。
            int st = (_wetPushed ? 1 : 0) | (_dryPushed ? 2 : 0);
            if (st != _pushState)
            {
                _pushState = st;
                Debug.Log("[JetForge] 羽流灌入 湿=" + (_wetPushed ? "OK" : "未生效")
                          + " 干=" + (_dryPushed ? "OK" : "未生效") + "｜" + Diag());
            }
            if (wetOn && !_wetPushed)
            {
                _noPush += Time.deltaTime;
                if (_noPush > 1.5 && !_noPushWarned)
                {
                    _noPushWarned = true;
                    Debug.LogWarning("[JetForge] 加力羽流 1.5 秒还没灌进控制器｜" + Diag()
                                     + "｜" + ConfControllerNames(_part, ModuleIdOf(WetClass)));
                }
            }
        }

        /// <summary>
        /// 喷流层开关。没有加力的机器只留 `refraction`（热浪），其余喷流层全关。
        ///
        /// 为什么光把强度灌 0 不够：我们的模板是从原版**加力**模板派生的，
        /// 十层里 `shock1~5`/`core`/`edgeCore` 这几层的横轴是马赫而不是油门——
        /// 我们灌的是 throttle 控制器，它们照样按空速自己亮一点。
        /// 玩家看到的就是"没配加力燃烧室的发动机也拖着一条尾焰"。
        ///
        /// 关掉的场合要每帧重申：Waterfall 自己的 Update 会按强度测试重新点亮渲染体，
        /// 我们只在变化时关一次，两帧后它就自己回来了。
        /// </summary>
        public bool SetPlumeLayers(bool show)
        {
            return SetPlumeLayers(show, true);
        }

        /// <summary>
        /// 同上，但热浪单独给一个开关。
        ///
        /// `hazeOn = false` 用于"发动机没在转"或"油门在慢车以下"：热浪是**喷口里
        /// 那股热气的折射**，关车以后喷口温度会往下掉，尾流也断了，不该还有一根
        /// 一直在抖的柱子挂在后面——玩家报的"关闭引擎依然存在"就是这个。
        /// </summary>
        public bool SetPlumeLayers(bool show, bool hazeOn)
        {
            if (!Attached) return false;
            if (show == _plumeShown && hazeOn == _hazeOn) return true;

            bool wrote = ApplyPlumeLayers(_mods[(int)DryClass], show, hazeOn);
            if (_allowWet || !show) wrote |= ApplyPlumeLayers(_mods[(int)WetClass], show, hazeOn);
            if (wrote)
            {
                _plumeShown = show;
                _hazeOn = hazeOn;
            }
            return wrote;
        }

        private static bool ApplyPlumeLayers(PartModule mod, bool show)
        {
            return ApplyPlumeLayers(mod, show, true);
        }

        private static bool ApplyPlumeLayers(PartModule mod, bool show, bool hazeOn)
        {
            IList list = FxList(mod);
            if (list == null || list.Count == 0) return false;
            bool wrote = false;
            for (int i = 0; i < list.Count; i++)
            {
                object fx = list[i];
                if (fx == null) continue;
                try
                {
                    // 热浪那层单独开关：发动机没转、或者油门低于慢车，它就该消失。
                    bool on = show || (FxName(fx) == "refraction" && hazeOn);
                    MethodInfo m = fx.GetType().GetMethod("SetEnabled",
                        BindingFlags.Instance | BindingFlags.Public);
                    if (m != null) { m.Invoke(fx, new object[] { on }); wrote = true; }
                }
                // 探测豁免：第三方反射：没有这个开关就是没有
                catch { }
            }
            return wrote;
        }

        private static string FxName(object fx)
        {
            try
            {
                FieldInfo f = fx.GetType().GetField("name",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return f != null ? f.GetValue(fx) as string : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// 尾焰颜色跟着**排气温度**走：低温偏黄、高温偏蓝紫；亮度跟推力。
        ///
        /// 为什么直接写材质、不走 COLORMODIFIER：
        /// 我们的模板里 `_StartTint`/`_EndTint` 是静态 `COLOR{...}`，全文 279 个
        /// FLOATMODIFIER 里**没有任何一个颜色修改器**碰这两个名字。既然没人碰，
        /// 我们写进去就不会被 Waterfall 的 modifier 每帧回灌覆盖——比新加一个
        /// 需要自定义控制器的 COLORMODIFIER 更可控（控制器子类里只有
        /// Throttle/Thrust/Atmosphere/... 那些，温度得自己造，而原版没有任何
        /// `CustomPush` 的 cfg 范例，吃不准 `LoadControllers` 认不认）。
        ///
        /// `_Brightness` **不能碰**：`tBright` 那个 FLOATMODIFIER 是 REPLACE，
        /// 我们乘上去会一帧乘一次，最后爆掉。要更亮就抬颜色本身——这几个羽流
        /// 材质是加法混合，颜色值大于 1 就是更亮（HDR），不需要改 shader。
        /// </summary>
        /// <summary>
        /// 喘振的视觉：真实喘振是燃烧室里"砰、砰"地回火，尾焰不是变亮，
        /// 是**一亮一暗地闪**，而且每次闪的那一下颜色发白发橙（没烧完的油在喷口外接着烧）。
        /// 所以这里只给三个数：在不在喘、闪到第几拍了、这一拍的强度。
        /// </summary>
        public void SetSurge(bool active, double phase01, double strength)
        {
            bool changed = active != _surgeOn;
            _surgeOn = active;
            _surgePhase = active ? (float)(phase01 - Math.Floor(phase01)) : 0f;
            _surgeStrength = active ? (float)Clamp01(strength) : 0f;
            if (changed) _visT7 = -1.0;   // 刚进/刚出喘振，下一帧必须重画
        }

        /// <summary>
        /// 一拍里的闪烁系数（纯函数，自检直接验）：0 = 平稳，1 = 砰的那一下最亮。
        /// 前 45% 起亮、45~70% 衰减、之后为空——拍长与占空比取自 Surge 的同一套比例。
        /// </summary>
        public static float Flicker(double phase01, double strength)
        {
            float p = (float)(phase01 - Math.Floor(phase01));
            float v;
            if (p < 0.45f) v = p / 0.45f;
            else if (p < 0.70f) v = 1f - (p - 0.45f) / 0.25f;
            else v = 0f;
            return Mathf.Clamp01(v) * (float)Clamp01(strength);
        }

        private float SurgeFlicker()
        {
            if (!_surgeOn) return 0f;
            return Flicker(_surgePhase, _surgeStrength);
        }

        public void SetVisualState(double t7, double thrustN, double refThrustN)
        {
            if (!Attached) return;

            Color s0, e0;
            float glow, t;
            Colors(t7, thrustN, refThrustN, out s0, out e0, out glow, out t);

            // 喘振：亮度按拍子闪，颜色往白热/橙推。
            // "闪"比"整体变亮"更像回火——玩家看到的是断续的火，不是一根更粗的火。
            float flick = SurgeFlicker();
            if (flick > 0.001f)
            {
                glow *= 1f + 1.35f * flick;
                s0 = Color.Lerp(s0, new Color(1.00f, 0.97f, 0.90f), 0.60f * flick);
                e0 = Color.Lerp(e0, new Color(1.00f, 0.52f, 0.18f), 0.60f * flick);
            }

            // 温度差 8 K、亮度差 2%、闪动差 4% 以内不必重写（每帧写材质是白烧）。
            if (Math.Abs(t7 - _visT7) < 8.0 && Math.Abs(glow - _visGlow) < 0.02
                && Math.Abs(flick - _visFlick) < 0.04) return;
            _visT7 = t7;
            _visGlow = glow;
            _visFlick = flick;

            int n = 0;
            for (int i = 0; i < _mods.Length; i++)
            {
                if (!_known[i] || !_isOn[i]) continue;
                n += Paint(FxList(_mods[i]), s0, e0);
            }
            _visWritten = n;
            _visNote = string.Format("T7 {0:F0} K → 温度档 {1:F2}｜亮 {2:F2}×｜着色 {3} 个渲染体",
                t7, t, glow, n);
        }

        /// <summary>
        /// 纯函数：排气温度 → 两个 tint 颜色 + 亮度倍数。拆出来是为了自检能验
        /// "温度高就该更蓝"而不用真去建材质（主菜单里 FX 还没建，写不进任何东西）。
        /// </summary>
        public static void Colors(double t7, double thrustN, double refThrustN,
            out Color start, out Color end, out float glow, out float tNorm)
        {
            // 750 K 以下算"最黄"，2050 K 以上算"最蓝紫"。中间线性。
            float t = (float)Clamp01((t7 - 750.0) / 1300.0);
            tNorm = t;

            // 三档色标：暖黄（老涡喷干态/小加力）→ 亮白黄（中等加力）→ 蓝紫（高温加力）
            start = Color.Lerp(new Color(1.00f, 0.70f, 0.28f), new Color(1.00f, 0.88f, 0.62f), Mathf.Clamp01(t / 0.55f));
            end = Color.Lerp(new Color(0.95f, 0.42f, 0.16f), new Color(0.78f, 0.62f, 0.86f), Mathf.Clamp01(t / 0.55f));
            if (t > 0.55f)
            {
                float u = Mathf.Clamp01((t - 0.55f) / 0.45f);
                start = Color.Lerp(start, new Color(0.80f, 0.86f, 1.00f), u);
                end = Color.Lerp(end, new Color(0.46f, 0.36f, 1.00f), u);
            }

            // 亮度：满推力 = 1.60 倍，零推力 = 0.75 倍。推力越大越亮。
            double refN = refThrustN > 1.0 ? refThrustN : 1.0;
            glow = 0.75f + 0.85f * (float)Clamp01(thrustN / refN);
            start *= glow;
            end *= glow;
        }


        /// <summary>自检用的一句话：某温度下的火色（RGB + 蓝红比）。</summary>
        public static string DescribeColor(double t7, double thrustN, double refThrustN)
        {
            Color s, e;
            float glow, t;
            Colors(t7, thrustN, refThrustN, out s, out e, out glow, out t);
            double ratio = s.r > 1e-4 ? s.b / s.r : 0.0;
            return string.Format("T7 {0:F0} K：起 {1:F2},{2:F2},{3:F2} 尾 {4:F2},{5:F2},{6:F2}｜亮 {7:F2}×｜蓝红比 {8:F2}",
                t7, s.r, s.g, s.b, e.r, e.g, e.b, glow, ratio);
        }

        private double _visT7 = -1.0;
        private float _visGlow = -1f;
        private float _visFlick = -1f;
        private bool _surgeOn;
        private float _surgePhase;
        private float _surgeStrength;
        private int _visWritten;
        private string _visNote = "还没着色";

        /// <summary>自检用：最近一次着色的温度档、亮度倍数、写到几个渲染体。</summary>
        public string VisualNote { get { return _visNote; } }

        /// <summary>遍历一个模块的 FX，把两个 tint 颜色（和热浪的抖/糊）写进它们的渲染材质。返回写到几个材质。</summary>
        private static int Paint(IList fxList, Color start, Color end)
        {
            if (fxList == null) return 0;
            int n = 0;
            foreach (object fx in fxList)
            {
                if (fx == null) continue;
                try
                {
                    FieldInfo mf = fx.GetType().GetField("effectRendererMaterials",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    IList mats = mf != null ? mf.GetValue(fx) as IList : null;
                    if (mats == null) continue;
                    foreach (object o in mats)
                    {
                        Material m = o as Material;
                        if (m == null) continue;
                        // SetColor 对不存在的属性是静默无效，但有 HasProperty 就先问一句，
                        // 免得"写了但没生效"又被当成成功。
                        bool ok = false;
                        if (m.HasProperty("_StartTint")) { m.SetColor("_StartTint", start); ok = true; }
                        if (m.HasProperty("_EndTint")) { m.SetColor("_EndTint", end); ok = true; }
                        // 热浪：只有折射那一片材质有这个属性，羽流本体的材质问一句就跳过。
                        if (ok) n++;
                    }
                }
                // 探测豁免：材质属性探测：羽流本体材质没有这个属性，问一句就跳过
                catch { }
            }
            return n;
        }

        private static double Clamp01(double v) { return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v); }

        /// <summary>加力满开时干羽流退掉多少。留 0.15 是让喷口那点亮还在。</summary>
        public const double DryFadeWithAb = 0.85;

        /// <summary>
        /// 干态羽流强度该给多少。没有加力燃烧室的机器一律 0：
        /// 它连加力都没有，干态那条"火焰"就只是模板带出来的东西，不该出现。
        /// 真机在高空的干态尾迹是一股近乎透明的热流，看得见的是热浪（refraction），不是火。
        /// </summary>
        public static double DryLevel(EngineDesignData d, double throttle, double abFrac)
        {
            if (d == null || d.Afterburner == null || !d.Afterburner.Enabled) return 0.0;
            if (throttle < 0.0) throttle = 0.0;
            if (throttle > 1.0) throttle = 1.0;
            if (abFrac < 0.0) abFrac = 0.0;
            if (abFrac > 1.0) abFrac = 1.0;
            return throttle * (1.0 - DryFadeWithAb * abFrac);
        }

        /// <summary>
        /// 没有加力燃烧室时喂给干模块的数——它只驱动热浪那一层。
        ///
        /// 为什么不是 0：模板里热浪的强度曲线（`tStrength`）横轴就是 throttle 控制器，
        /// 灌 0 等于把热浪钉死在"最小"档，玩家看到的是"关车了还在、也不随油门变"。
        /// 为什么不是 throttle：慢车就能看见一圈热气本来就不对，真机慢车的热浪很淡。
        /// 所以取 0.35·油门^0.8 这条，慢车几乎看不见，满油门到 0.35 档。
        /// </summary>
        public static double HazeLevel(double throttle)
        {
            if (throttle < 0.0) throttle = 0.0;
            if (throttle > 1.0) throttle = 1.0;
            return 0.35 * Math.Pow(throttle, 0.8);
        }

        /// <summary>兼容旧调用：干湿不再整模块互切（那样点火瞬间会闪），改成强度过渡。</summary>
        public void Toggle(bool wet) { }

        public string Describe()
        {
            if (!Available()) return "Waterfall：未安装（没有羽流）";
            return string.Format("Waterfall：{0}｜干={1}｜加力={2}｜缩放 {3:F2}｜等效羽流 {4:F1} m｜{5}",
                Attached ? "已挂" : "未挂",
                TemplateOf(DryClass),
                TemplateOf(WetClass),
                ScaleR, ScaleL, Note);
        }

        /// <summary>
        /// PAW 上那一行只留玩家能用上的数：这束火多长、多粗。
        /// 模板名、控制器归属、"灌进去没有"这些是我们的排查口径，全部走日志（见 flight.log 与 KSP.log）。
        /// 玩家每次点开零件都读一遍"jetforge_wet_fan_mid"，除了让人以为出了故障没有别的用。
        /// </summary>
        public string Short()
        {
            if (!Available()) return "没有 Waterfall";
            if (!Attached) return "未挂上（看日志）";
            return string.Format("{0:F1} m｜{1:F2}×", ScaleL, ScaleR);
        }

        // ---------- 反射小工具 ----------

        private static PartModule FindModule(Part part, string moduleId)
        {
            try
            {
                if (part.Modules == null) return null;
                for (int i = 0; i < part.Modules.Count; i++)
                {
                    PartModule pm = part.Modules[i];
                    if (pm == null) continue;
                    if (pm.moduleName != "ModuleWaterfallFX") continue;
                    BaseField f = pm.Fields["moduleID"];
                    string id = f != null ? f.GetValue(pm).ToString() : "";
                    if (id == moduleId) return pm;
                }
            }
            // 探测豁免：反射找 Waterfall 模块，找不到即未安装
            catch { }
            return null;
        }

        /// <summary>
        /// 把每个 FX 的模板缩放改成这台机器的尺寸，并**立刻应用**。返回是否写进去了。
        ///
        /// 原来这里只 `p.SetValue(fx, s)` 就完事——`TemplateScaleOffset` 是个字段型属性，
        /// 写进去只是把值存下，真正把渲染体缩放改掉的是 `ApplyTemplateOffsets()`。
        /// 于是"缩放到 0.66"这句话从来没落到模型上，羽流一直是模板原始的 1.0 倍：
        /// 按 0.35 m 参考半径 authored 的火焰，贴在 0.26 m 的喷口上就粗出 34%，
        /// 从喷口外壁里穿出来——玩家报的"加力火焰直径超过喷口直接穿模"。
        /// </summary>
        private static bool ApplyOffsets(PartModule mod, Vector3 s, bool zeroPosition)
        {
            return ApplyOffsets(mod, s, s, zeroPosition);
        }

        /// <summary>
        /// 同上，但给热浪（refraction）单独一套缩放。
        ///
        /// 为什么必须分开：羽流图是"尾焰多粗"，热浪是"空气被烤得多烫"，两者不是一回事。
        /// 上一版整套一个缩放，于是大涵道机干态把热浪按**外涵出口**放大——玩家看到的是
        /// 一圈比短舱还粗的抖动柱，位置和直径都不对。热浪只属于核心那股热气，
        /// 直径应当**略小于核心喷口**，跟外面套了几层风扇没有关系。
        /// </summary>
        private static bool ApplyOffsets(PartModule mod, Vector3 s, Vector3 hazeS, bool zeroPosition)
        {
            bool wrote = false;
            foreach (object fx in FxList(mod))
            {
                try
                {
                    Type t = fx.GetType();
                    Vector3 scale = FxName(fx) == "refraction" ? hazeS : s;
                    Vector3 pos = Vector3.zero, rot = Vector3.zero;
                    PropertyInfo pp = t.GetProperty("TemplatePositionOffset", BindingFlags.Instance | BindingFlags.Public);
                    if (pp != null) pos = (Vector3)pp.GetValue(fx, null);
                    PropertyInfo pr = t.GetProperty("TemplateRotationOffset", BindingFlags.Instance | BindingFlags.Public);
                    if (pr != null) rot = (Vector3)pr.GetValue(fx, null);
                    if (zeroPosition) pos = Vector3.zero;
                    MethodInfo ap = t.GetMethod("ApplyTemplateOffsets",
                        BindingFlags.Instance | BindingFlags.Public, null,
                        new Type[] { typeof(Vector3), typeof(Vector3), typeof(Vector3) }, null);
                    if (ap != null)
                    {
                        ap.Invoke(fx, new object[] { pos, rot, scale });
                        wrote = true;
                        continue;
                    }
                    PropertyInfo ps = t.GetProperty("TemplateScaleOffset", BindingFlags.Instance | BindingFlags.Public);
                    if (ps == null || !ps.CanWrite) continue;
                    ps.SetValue(fx, scale, null);
                    wrote = true;
                }
                // 探测豁免：反射写缩放字段，失败即这个字段不叫这个名字
                catch { }
            }
            return wrote;
        }

        /// <summary>自检用：读回某个模块第一个 FX 当前的缩放，证明它到底有没有落下去。</summary>
        public static string DescribeScale(Part part, string moduleId)
        {
            PartModule pm = FindModule(part, moduleId);
            if (pm == null) return moduleId + "：没有这个模块";
            IList l = FxList(pm);
            if (l == null || l.Count == 0) return moduleId + "：FX 还没建";
            try
            {
                object fx = l[0];
                PropertyInfo ps = fx.GetType().GetProperty("TemplateScaleOffset", BindingFlags.Instance | BindingFlags.Public);
                if (ps == null) return moduleId + "：没有 TemplateScaleOffset";
                Vector3 v = (Vector3)ps.GetValue(fx, null);
                return string.Format("{0}：缩放 {1:F3}/{2:F3}/{3:F3}", moduleId, v.x, v.y, v.z);
            }
            catch (Exception e) { return moduleId + "：读不出（" + e.Message + "）"; }
        }

        /// <summary>返回是否真的写进去了（读回 values[0] 核对）。失败要让调用方下一帧重试。</summary>
        private bool PushLevel(PartModule mod, PlumeClass cls, double level)
        {
            if (mod == null) return false;
            int slot = (int)cls;
            object ctrl = _throttleCtrl[slot];
            if (ctrl == null)
            {
                ctrl = FindController(mod, "throttle");
                _throttleCtrl[slot] = ctrl;
            }
            if (ctrl == null) return false;
            try
            {
                Type t = ctrl.GetType();

                // 顺序不能反。反汇编 WaterfallController 的结果：
                //   set_overrideValue：先存 _overrideValue，**只有 overridden 为真**才调 Set()；
                //   Update()：如果 overridden 为真就跳过 UpdateInternal()（不再从 links 刷新）。
                // 先写值再 SetOverride → 值只在 _overrideValue 里躺着，values[] 仍是上一帧的
                // 油门值，于是"加力尾焰照样跟着油门 0~100% 长"（玩家报的第一个故障）。
                MethodInfo so = t.GetMethod("SetOverride",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new Type[] { typeof(bool) }, null);
                if (so != null) so.Invoke(ctrl, new object[] { true });
                else SetField(t, ctrl, "_overridden", true);

                // 直接调 Set(float) 把值写进 values[]；属性那条路依赖上一条的副作用，
                // 多留一条兜底不吃亏（两个都存在，先走 Set）。
                MethodInfo set = t.GetMethod("Set",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new Type[] { typeof(float) }, null);
                if (set != null) set.Invoke(ctrl, new object[] { (float)level });
                else
                {
                    PropertyInfo pv = t.GetProperty("overrideValue",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (pv != null && pv.CanWrite) pv.SetValue(ctrl, (float)level, null);
                    else SetField(t, ctrl, "_overrideValue", (float)level);
                }
            }
            catch (Exception e) { Note = "灌比例失败：" + e.Message; return false; }

            // 读回 values[0]：模板曲线读的就是它（不是 overrideValue）。
            // 只有它变了才算成功；读不到数组就认"Set 没抛异常"。
            double got = ReadValues0(ctrl);
            if (double.IsNaN(got)) return true;
            return Math.Abs(got - level) <= 0.02;
        }

        private static double ReadValues0(object ctrl)
        {
            try
            {
                FieldInfo f = ctrl.GetType().GetField("values",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Array a = f != null ? f.GetValue(ctrl) as Array : null;
                if (a == null || a.Length < 1) return double.NaN;
                return Convert.ToDouble(a.GetValue(0));
            }
            catch { return double.NaN; }
        }

        private static void SetField(Type t, object o, string name, object v)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) f.SetValue(o, v);
        }

        private static object FindController(PartModule mod, string name)
        {
            // 两条路都要试：`Controllers` 属性可能是"已醒来的控制器"子集（Start 之后才齐），
            // `allControllers` 字段是 OnLoad 解析 cfg 时建的。只认属性那一条，
            // 在模块还没醒来的帧上会拿到空表 → 我们什么都灌不进去，
            // 表现就是"加力尾焰照样跟着油门 0~100% 长"。自检里那句
            // "没有 throttle 控制器"就是这么来的。
            object hit = PickController(ReadList(mod, "Controllers"), name);
            if (hit != null) return hit;
            return PickController(ReadList(mod, "allControllers"), name);
        }

        private static IList ReadList(PartModule mod, string member)
        {
            try
            {
                Type t = mod.GetType();
                PropertyInfo p = t.GetProperty(member,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanRead)
                {
                    IList l = p.GetValue(mod, null) as IList;
                    if (l != null && l.Count > 0) return l;
                }
                FieldInfo f = t.GetField(member,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f.GetValue(mod) as IList;
            }
            // 探测豁免：反射取列表字段，取不到即没有
            catch { }
            return null;
        }

        private static object PickController(IList list, string name)
        {
            if (list == null) return null;
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    object c = list[i];
                    if (c == null) continue;
                    Type t = c.GetType();
                    PropertyInfo pn = t.GetProperty("name",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    string n = pn != null ? pn.GetValue(c, null) as string : null;
                    if (n == null)
                    {
                        FieldInfo f = t.GetField("name",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        n = f != null ? f.GetValue(c) as string : null;
                    }
                    if (n == name) return c;
                }
            }
            // 探测豁免：反射取控制器，取不到即没有
            catch { }
            return null;
        }

        /// <summary>给飞行日志用：这台机器干/湿两套控制器到底灌进去没有。</summary>
        public string Diag()
        {
            if (!Attached) return "未挂";
            return "湿 " + DescribeController(_part, ModuleIdOf(WetClass), "throttle")
                 + "｜干 " + DescribeController(_part, ModuleIdOf(DryClass), "throttle");
        }

        /// <summary>
        /// 飞行中读回羽流缩放——用来回答"缩到底有没有生效"。
        /// 只写属性不调 ApplyTemplateOffsets 时，这里读出来的值会是 0，
        /// 而屏幕上的火焰仍是模板原始大小：那正是"火焰比喷口还粗"的来源。
        /// </summary>
        public string DescribeScaleText()
        {
            if (!Attached || _part == null) return "羽流未挂";
            return DescribeScale(_part, ModuleIdOf(DryClass)) + "｜" + DescribeScale(_part, ModuleIdOf(WetClass));
        }

        /// <summary>
        /// cfg 里这个模块声明了哪些 CONTROLLER。控制器实例要到 Start() 才建，
        /// prefab 上 `Controllers` 是空表——所以自检里"没找到控制器"不代表 cfg 写错了。
        /// 这条读的是模块自带的 config 节点，能证明名字对不对。
        /// </summary>
        public static string ConfControllerNames(Part part, string moduleId)
        {
            PartModule pm = FindModule(part, moduleId);
            if (pm == null) return moduleId + "：没有模块";
            try
            {
                FieldInfo f = pm.GetType().GetField("config",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                ConfigNode cfg = f != null ? f.GetValue(pm) as ConfigNode : null;
                if (cfg == null) return moduleId + "：没有 config 节点";
                ConfigNode[] cs = cfg.GetNodes("CONTROLLER");
                if (cs == null || cs.Length == 0) return moduleId + "：cfg 里 0 个控制器";
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < cs.Length; i++)
                {
                    if (i > 0) sb.Append("/");
                    sb.Append(cs[i].GetValue("name"));
                }
                return string.Format("{0}：{1} 个（{2}）", moduleId, cs.Length, sb);
            }
            catch (Exception e) { return moduleId + "：读 config 抛了 " + e.Message; }
        }

        private static void SetEnabled(PartModule mod, bool enabled)
        {
            ApplyEnabled(mod, enabled);
        }

        /// <summary>返回是否真的调到了至少一个 FX（FX 表为空 = 模块还没 Start，办不到）。</summary>
        private static bool ApplyEnabled(PartModule mod, bool enabled)
        {
            if (mod == null) return false;
            bool wrote = false;
            foreach (object fx in FxList(mod))
            {
                try
                {
                    MethodInfo m = fx.GetType().GetMethod("SetEnabled",
                        BindingFlags.Instance | BindingFlags.Public);
                    if (m != null) { m.Invoke(fx, new object[] { enabled }); wrote = true; }
                }
                // 探测豁免：反射开关键，没有就是没有
                catch { }
            }
            return wrote;
        }

        private static IList FxList(PartModule mod)
        {
            if (mod == null) return null;
            try
            {
                PropertyInfo p = mod.GetType().GetProperty("FX", BindingFlags.Instance | BindingFlags.Public);
                if (p == null) return null;
                return p.GetValue(mod, null) as IList;
            }
            catch { return null; }
        }

        /// <summary>自检用：数一下某个模块里有几个 FX（没有就 0）。</summary>
        public static int FxCount(Part part, string moduleId)
        {
            PartModule pm = FindModule(part, moduleId);
            IList l = FxList(pm);
            return l != null ? l.Count : -1;
        }

        /// <summary>自检用：某个模块的 throttle 控制器有没有被 override 掉。</summary>
        public static string DescribeController(Part part, string moduleId, string controllerName)
        {
            PartModule pm = FindModule(part, moduleId);
            if (pm == null) return moduleId + "：没有这个模块";
            object c = FindController(pm, controllerName);
            if (c == null) return moduleId + "：没有 " + controllerName + " 控制器";
            Type t = c.GetType();
            FieldInfo ov = t.GetField("_overridden",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            PropertyInfo pv = t.GetProperty("overrideValue",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            bool on = ov != null && ov.GetValue(c) is bool && (bool)ov.GetValue(c);
            string val = pv != null ? Convert.ToString(pv.GetValue(c, null)) : "?";

            // values[] 才是模板曲线真正读的数。overrideValue 对了而 values 没跟上，
            // 就是"值躺在那儿没人用"——加力羽流照样跟着油门走。
            string cur = "?";
            FieldInfo vf = t.GetField("values",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Array arr = vf != null ? vf.GetValue(c) as Array : null;
            if (arr != null && arr.Length > 0)
            {
                object v0 = arr.GetValue(0);
                cur = v0 is float ? ((float)v0).ToString("F3") : Convert.ToString(v0);
            }
            return string.Format("{0}/{1}：override={2} 值={3} values[0]={4}",
                moduleId, controllerName, on, val, cur);
        }
    }
}