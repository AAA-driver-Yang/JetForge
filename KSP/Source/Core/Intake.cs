using System;

namespace JetForge.Core
{
    /// <summary>
    /// 进气道的型式。
    ///
    /// 以前整套内核里**没有"进气道"这个东西**：总压恢复是 `TechLevel.IntakeTpr(mach)` 一个函数，
    /// 迎面马赫是写在 `Cycle` 里的一句 `const double FaceMach = 0.5`，捕获面积直接拿风扇直径算。
    /// 玩家现在要做自定义进气道，那就得先把这个"隐形的零件"变成一个能描述、能存盘、
    /// 能被判据检查的数据对象——不然可视化编辑器连个能画的框都没有。
    ///
    /// 四种型式对应真机的四条路子：
    ///   Pitot  皮托式（机头一个圆口，亚声速为主，超声速靠一道正激波）
    ///   Axial  轴对称（外压缩锥/中心体，超声速 M1.5~2.5 的常规选择）
    ///   Ramp   二维斜板（F-15/F-22 那种，把激波系摊在矩形管道里）
    ///   Cone   锥体（MiG-21 式的可调中心锥）
    /// </summary>
    public enum IntakeKind
    {
        Axial = 0,
        Pitot = 1,
        Ramp = 2,
        Cone = 3,
    }

    /// <summary>
    /// 一台发动机的进气道参数。
    ///
    /// 缺省值就是**现在这套行为**（轴对称、迎面马赫 0.5、按风扇直径取捕获面积），
    /// 所以老存档、老预设读进来数字一分不变——这是有意设计的：先立数据模型，再谈新物理。
    /// </summary>
    public sealed class IntakeSpec
    {
        public IntakeKind Kind = IntakeKind.Axial;

        /// <summary>捕获直径（米）。&lt;=0 表示按风扇直径（没有风扇就按核心机进气口径）。</summary>
        public double CaptureDiameter = 0.0;

        /// <summary>
        /// 喉道面积 / 捕获面积。&lt;=0 按型式取缺省（皮托 0.95、轴对称 0.85、斜板 0.90、锥体 0.88）。
        /// 真机这个数在 0.6~1.0：小于 0.6 是"憋气"（流量上不去、唇口易分离），
        /// 大于 1.05 是"喇叭口"（超声速时唇口溢流、阻力大）。
        /// </summary>
        public double ThroatRatio = 0.0;

        /// <summary>设计迎面马赫。&lt;=0 按型式取缺省。它只影响"流量按多大迎面马赫算"，不改总压恢复。</summary>
        public double FaceMachDesign = 0.0;

        /// <summary>附面层抽吸 / 放气比例（0~0.15）。抽掉的气不参与做功，等于进气量打个折。</summary>
        public double BleedFrac = 0.0;

        /// <summary>
        /// 唇口倒圆半径（米）。&lt;=0 按捕获直径自动（直径的 4%）。
        /// **只进外形**：唇口是圆钝还是薄刃，决定网格好不好看、也决定大迎角时唇口会不会分离，
        /// 但不改设计点流量——那是喉道的事。
        /// </summary>
        public double LipRadius = 0.0;

        /// <summary>
        /// 进气道管道弯曲角（度，0~60）。0 = 直的（皮托/轴对称常见），
        /// 30° 以上是 S 形进气道。每 10° 弯约 0.8% 总压损失 + 一点畸变，
        /// 隐身机那种"拐个弯把风扇藏起来"的代价就记在这儿。
        /// </summary>
        public double DuctBendDeg = 0.0;

        /// <summary>
        /// 迎角（度，抬机头为正，-20~20）。0 = 正对来流。
        ///
        /// 真实飞行里进气道几乎从不正对来流：机翼要产生升力就得有迎角，
        /// 而进气道对着斜着来的气流，捕获管是斜的、唇口内壁一侧分离、总压恢复掉。
        /// 这里是经验系数，不是求解出来的：亚声速型式每度约 0.12%，压缩型式每度约 0.35%
        /// （斜板/锥体的激波系对来流方向更敏感）。
        /// </summary>
        public double AlphaDeg = 0.0;

        /// <summary>侧滑角（度，-20~20）。同迎角，但权重打个七折——侧滑对流场的不对称影响小一些。</summary>
        public double BetaDeg = 0.0;

        public IntakeSpec Clone() { return (IntakeSpec)MemberwiseClone(); }

        /// <summary>唇口倒圆的实际半径：没填就按捕获直径的 4%。</summary>
        public double ResolvedLipRadius(double captureDiameter)
        {
            if (LipRadius > 0.0) return LipRadius;
            return Math.Max(captureDiameter * 0.04, 0.004);
        }

        /// <summary>没填的项按型式补缺省，返回"实际用到的"那一份（不改自己）。</summary>
        public IntakeSpec Resolved()
        {
            IntakeSpec r = Clone();
            if (r.FaceMachDesign <= 0.0) r.FaceMachDesign = DefaultFaceMach(r.Kind);
            if (r.ThroatRatio <= 0.0) r.ThroatRatio = DefaultThroatRatio(r.Kind);
            return r;
        }

        public static double DefaultFaceMach(IntakeKind k)
        {
            switch (k)
            {
                case IntakeKind.Pitot: return 0.45;
                case IntakeKind.Ramp: return 0.55;
                case IntakeKind.Cone: return 0.55;
                default: return 0.50;
            }
        }

        public static double DefaultThroatRatio(IntakeKind k)
        {
            switch (k)
            {
                case IntakeKind.Pitot: return 0.95;
                case IntakeKind.Ramp: return 0.90;
                case IntakeKind.Cone: return 0.88;
                default: return 0.85;
            }
        }

        public static string KindName(IntakeKind k)
        {
            switch (k)
            {
                case IntakeKind.Pitot: return "皮托";
                case IntakeKind.Ramp: return "二维斜板";
                case IntakeKind.Cone: return "锥体";
                default: return "轴对称";
            }
        }
    }

    /// <summary>进气道算出来的东西：总压恢复、迎面马赫、捕获面积、以及"这台机器的进气道配不配"。</summary>
    public struct IntakeState
    {
        public bool Ok;
        public double Tpr;          // 总压恢复系数
        public double FaceMach;     // 迎面马赫（决定流量）
        public double ThroatArea;   // 喉道面积 m²（决定流量）
        public double CaptureArea;  // 唇口捕获面积 m²（只进外形/报表）
        public double FlowFactor;   // 抽气之后还剩多少流量
        public string Note;
        public string Warning;      // 空 = 没问题

        public string Describe()
        {
            return string.Format("进气道 {0}｜恢复 {1:F3}｜迎面 Ma {2:F2}｜喉道 ⌀{3:F2} m｜捕获 ⌀{4:F2} m｜流量 ×{5:F2}{6}",
                Intake.KindNameOf(_kind), Tpr, FaceMach,
                Math.Sqrt(4.0 * ThroatArea / Math.PI), Math.Sqrt(4.0 * CaptureArea / Math.PI), FlowFactor,
                string.IsNullOrEmpty(Warning) ? "" : "｜" + Warning);
        }

        // Describe 要报型式名，但结构体里不该再存一份 spec；用静态字段记住最近一次的类型即可
        // （只在日志/自检里用，不参与计算）。这样 struct 保持可复制、不引引用。
        internal static IntakeKind _kind;
    }

    /// <summary>
    /// 进气道求解：给定参数、来流，算总压恢复与迎面马赫。
    ///
    /// 物理口径（都要能对着真机讲清理由，不是凑出来的曲线）：
    ///
    ///  · 亚声速段：四种型式都几乎无损失（0.96~0.99）。差别在**管道转了多少弯**：
    ///    皮托是直管（0.985），轴对称要绕中心体（0.975），斜板/锥体要把气流掰进矩形/环形管道（0.965）。
    ///
    ///  · 超声速段：损失来自激波系。同样是 M2，一道正激波（皮托）比"两道斜激波 + 一道正激波"
    ///    （斜板/锥体）损失大得多——这就是为什么超声速一定要外压缩。
    ///    这里用 MIL-E-5008B 的幂次 `1 − 0.075(M−1)^1.35` 当基准（轴对称），
    ///    再按型式给一个"外压缩做得好不好"的增益/惩罚：
    ///      皮托  −0.06·(M−1)^1.5   只能吃正激波，越往上越糟
    ///      斜板  +0.05·(M−1.5)^0.9 M>1.5 才开始吃到好处（低速时斜板只是多绕的弯）
    ///      锥体  +0.04·(M−1.5)^0.9 比斜板略差（锥面激波在非设计点更敏感）
    ///    系数都是量级估计，写在这里而不是埋在调用点，就是为了以后有了真机数据只改这一处。
    ///
    ///  · 抽气：`FlowFactor = 1 − BleedFrac`。抽掉的气不参与做功，但它换来的是进气道不喘——
    ///    这一层现在只体现为"流量打折"，还没做喘振裕度收益（等自定义进气道真正接进解算再说）。
    /// </summary>
    public static class Intake
    {
        public static string KindNameOf(IntakeKind k) { return IntakeSpec.KindName(k); }

        /// <summary>
        /// 喉道面积（决定流量）。
        ///
        /// 口径说明：老代码里 `aIn = π(D/2)²` 一直就是**风扇迎面 = 喉道**，不是唇口捕获面积。
        /// 所以这里分成两个数：
        ///   玩家填了捕获直径 → 喉道 = 捕获 × 喉道比（他真有唇口图纸）
        ///   没填            → 喉道 = π(D/2)²，与老代码逐位相同（老存档数字一分不动）
        /// </summary>
        public static double ThroatAreaOf(EngineDesignData d)
        {
            if (d == null) return 0.0;
            IntakeSpec sp = d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();
            double dia = sp.CaptureDiameter;
            if (dia <= 0.0)
            {
                dia = d.HasFan ? d.Fan.Diameter : d.InletDiameter;
                if (dia <= 0.0) dia = 0.5;
                return Math.PI * Math.Pow(dia / 2.0, 2);      // 老口径：迎面就是喉道
            }
            return Math.PI * Math.Pow(dia / 2.0, 2) * Math.Max(0.2, Math.Min(1.2, sp.ThroatRatio));
        }

        /// <summary>捕获直径：玩家填了就用；没填按风扇/进气口径（与 ThroatAreaOf 老口径同一个直径）。</summary>
        public static double CaptureDiameterOf(EngineDesignData d)
        {
            if (d == null) return 0.0;
            IntakeSpec sp = d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();
            if (sp.CaptureDiameter > 0.0) return sp.CaptureDiameter;
            double dia = d.HasFan ? d.Fan.Diameter : d.InletDiameter;
            return dia > 0.0 ? dia : 0.5;
        }

        /// <summary>唇口捕获面积（只进外形与报表，不直接决定流量）：喉道 / 喉道比。</summary>
        public static double CaptureAreaOf(EngineDesignData d)
        {
            if (d == null) return 0.0;
            IntakeSpec sp = d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();
            double ratio = Math.Max(0.2, Math.Min(1.2, sp.ThroatRatio));
            return ThroatAreaOf(d) / ratio;
        }

        /// <summary>
        /// 横向角（度）：迎角与侧滑合成一个角度。侧滑打七折——侧滑的流场不对称度比抬头小。
        /// 0 = 正对来流，这也是缺省，所以老存档这条路一个数都不动。
        /// </summary>
        public static double CrossflowDeg(double alphaDeg, double betaDeg)
        {
            double a = GasState.IsFinite(alphaDeg) ? alphaDeg : 0.0;
            double b = GasState.IsFinite(betaDeg) ? betaDeg : 0.0;
            double x = Math.Sqrt(a * a + 0.7 * b * b);
            return Math.Min(Math.Max(x, 0.0), MaxIncidenceDeg);
        }

        /// <summary>横向角的量程上限（度）。再往上不是"性能下降"，是"这台发动机在飞一个进气道不该飞的姿势"。</summary>
        public const double MaxIncidenceDeg = 24.0;

        /// <summary>
        /// 横向角带来的总压恢复折减。**0° 必须返回正好 1.0**（乘 1 是精确的，读数逐位不变）。
        /// 亚声速型式每度 0.12%（薄唇口还能兜住斜着来的气流）；
        /// 斜板/锥体每度 0.35%（激波系跟来流方向走，斜一点就撞车）。
        /// </summary>
        public static double IncidenceLossFactor(IntakeKind kind, double crossflowDeg)
        {
            double x = GasState.IsFinite(crossflowDeg) ? Math.Max(crossflowDeg, 0.0) : 0.0;
            if (x <= 0.0) return 1.0;
            double perDeg = (kind == IntakeKind.Ramp || kind == IntakeKind.Cone) ? 0.0035 : 0.0012;
            return Math.Min(Math.Max(1.0 - perDeg * x, 0.80), 1.0);
        }

        /// <summary>横向角过大时的提示。只在真的会咬人的时候说，别每条都念一遍。</summary>
        public static string IncidenceWarning(IntakeKind kind, double crossflowDeg, double mach)
        {
            double x = GasState.IsFinite(crossflowDeg) ? crossflowDeg : 0.0;
            bool compress = kind == IntakeKind.Ramp || kind == IntakeKind.Cone;
            double limit = compress ? 12.0 : 18.0;
            if (x < limit) return null;
            if (mach > 1.2 && compress)
                return string.Format("横向角 {0:F0}°：斜板/锥体的激波系已经对不上来流，唇口一侧会分离——这个姿态下别指望恢复系数", x);
            return string.Format("横向角 {0:F0}°：喉道一侧的唇口内壁开始分离，进气道在吞自己的尾流", x);
        }

        /// <summary>总压恢复系数（随马赫连续）。`null` 的 spec 走轴对称缺省，等价于旧行为。</summary>
        public static double Recovery(IntakeSpec spec, TechLevel tech, double mach)
        {
            IntakeSpec sp = (spec ?? new IntakeSpec()).Resolved();
            if (tech == null) tech = new TechLevel();

            if (mach <= 1.0)
            {
                switch (sp.Kind)
                {
                    case IntakeKind.Pitot: return tech.IntakeTprSub * 0.995;   // 0.985 左右
                    case IntakeKind.Ramp: return tech.IntakeTprSub * 0.975;
                    case IntakeKind.Cone: return tech.IntakeTprSub * 0.975;
                    default: return tech.IntakeTprSub;                          // 轴对称：旧行为
                }
            }

            double baseRec = tech.IntakeTpr(mach);
            double x = mach - 1.0;
            double tpr;
            switch (sp.Kind)
            {
                case IntakeKind.Pitot:
                    tpr = baseRec - 0.06 * Math.Pow(x, 1.5);
                    break;
                case IntakeKind.Ramp:
                    tpr = baseRec + 0.05 * (mach > 1.5 ? Math.Pow(mach - 1.5, 0.9) : 0.0);
                    break;
                case IntakeKind.Cone:
                    tpr = baseRec + 0.04 * (mach > 1.5 ? Math.Pow(mach - 1.5, 0.9) : 0.0);
                    break;
                default:
                    tpr = baseRec;
                    break;
            }
            if (tpr > 0.99) tpr = 0.99;
            if (tpr < 0.55) tpr = 0.55;     // 再低已经不是"恢复差"，是根本点不着
            return tpr;
        }

        /// <summary>
        /// 主入口。`faceMachOverride &gt; 0` 时用它（简单模式要固定的 0.5 迎面马赫）。
        /// </summary>
        public static IntakeState Evaluate(EngineDesignData d, double mach, double faceMachOverride)
        {
            IntakeState st = new IntakeState();
            IntakeSpec sp = d != null && d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();
            TechLevel tech = d != null && d.Tech != null ? d.Tech : new TechLevel();
            IntakeState._kind = sp.Kind;

            st.Ok = true;
            st.Tpr = Recovery(sp, tech, mach);
            st.FaceMach = faceMachOverride > 0.0 ? faceMachOverride : sp.FaceMachDesign;
            st.ThroatArea = d != null ? ThroatAreaOf(d) : 0.0;
            st.CaptureArea = d != null ? CaptureAreaOf(d) : 0.0;
            double bleed = sp.BleedFrac < 0.0 ? 0.0 : (sp.BleedFrac > 0.15 ? 0.15 : sp.BleedFrac);
            st.FlowFactor = 1.0 - bleed;
            st.Note = string.Format("{0}｜喉道/捕获 {1:F2}", IntakeSpec.KindName(sp.Kind), sp.ThroatRatio);
            st.Warning = Mismatch(d, sp);
            return st;
        }

        /// <summary>
        /// 型式与设计马赫配不配。
        ///
        /// 这不是"性能好不好"的判断，是"这东西装在这儿不合理"：亚音速机装斜板只是死重，
        /// 超声速机装皮托等于拿一道正激波去换流量。所以只报警，不改数。
        /// </summary>
        public static string Mismatch(EngineDesignData d, IntakeSpec sp)
        {
            if (d == null || sp == null) return null;
            double md = d.DesignMach;
            if ((sp.Kind == IntakeKind.Ramp || sp.Kind == IntakeKind.Cone) && md < 1.2)
                return string.Format("{0}进气道在 Ma {1:F2} 的设计点上吃得亏：斜板/锥体要到 Ma 1.5 以上才开始划算",
                    IntakeSpec.KindName(sp.Kind), md);
            if (sp.Kind == IntakeKind.Pitot && md > 1.6)
                return string.Format("皮托进气道在 Ma {0:F2} 的设计点上只剩正激波可用：恢复系数会掉到 {1:F2} 以下",
                    md, Recovery(sp, d.Tech, md));
            if (sp.ThroatRatio > 0.0 && (sp.ThroatRatio < 0.60 || sp.ThroatRatio > 1.05))
                return string.Format("喉道/捕获 = {0:F2}：小于 0.60 会憋流量，大于 1.05 是喇叭口", sp.ThroatRatio);
            return null;
        }
    }
}