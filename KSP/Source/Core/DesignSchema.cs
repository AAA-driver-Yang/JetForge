using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace JetForge.Core
{
    /// <summary>编辑器要画成什么控件。可视化编辑器只认这几种，别每加一个字段就加一种控件。</summary>
    public enum FieldKind
    {
        Number = 0,
        Integer = 1,
        Toggle = 2,
        Choice = 3,
        Text = 4,
    }

    /// <summary>
    /// 一个可编辑字段的元数据：它在哪一页、叫什么名、什么单位、范围多大、画成什么。
    ///
    /// `Path` 是唯一标识（如 `Fan.Diameter`、`Hpc.Stages`），可视化编辑器用它回写字段；
    /// 现在设计器窗口里那些滑杆也是这套路径，只是硬编码在 `DrawXxx()` 里。
    /// </summary>
    public sealed class FieldSpec
    {
        public string Path;
        public string Group;
        public string Label;
        public string Unit;
        public FieldKind Kind;
        public double Min;
        public double Max;
        public double Step;
        public string Hint;
        public string[] Choices;

        public FieldSpec(string path, string group, string label, FieldKind kind,
                         double min, double max, double step, string unit, string hint)
        {
            Path = path; Group = group; Label = label; Kind = kind;
            Min = min; Max = max; Step = step; Unit = unit; Hint = hint;
        }
    }

    /// <summary>
    /// 设计参数的元数据层。
    ///
    /// 为什么值得单独一层：设计器现在是"每个标签页手写一遍滑杆"，加一个字段要改三处
    /// （结构体、存档、界面），而**存档漏字段不会报错**——`Burner.LinerLd` 就是这么丢过一轮的。
    /// 有了这张表，界面可以从表里自动铺，存档漏抄能靠自检对账，将来做可视化编辑器
    /// （点模型上的零件改参数）也只需要认路径。
    ///
    /// 另一条职责是 `Uncovered()`：反射扫 `EngineDesignData` 的公有字段，把**没有元数据**的
    /// 列出来。可视化编辑器绝不能"表里没有就当不存在"——那样新字段会静默消失，
    /// 而玩家只会觉得"这个选项怎么没了"。
    /// </summary>
    public static class DesignSchema
    {
        private static List<FieldSpec> _all;

        public static List<FieldSpec> All()
        {
            if (_all != null) return _all;
            List<FieldSpec> o = new List<FieldSpec>();

            // ---- 整机 ----
            o.Add(N("ShaftCount", "整机", "轴数", 1, 3, 1, "", "1 单轴 / 2 双轴 / 3 三轴。多一根轴就多一组涡轮-压气机配对"));
            o.Add(N("DesignMach", "整机", "设计马赫", 0.0, 3.0, 0.01, "Ma", "设计点飞行马赫。它只通过冲压总压/总温进循环，不当迎面马赫用"));
            o.Add(N("DesignAlt", "整机", "设计高度", 0.0, 25000.0, 100.0, "m", "设计点高度，决定环境压力温度"));
            o.Add(N("OverrideBpr", "整机", "涵道比覆盖", 0.0, 12.0, 0.05, "", "0 = 由几何反推；大于 0 时按这个数算"));
            o.Add(C("Kind", "整机", "发动机类型", new[] { "Turbojet", "Turbofan" }, "涡喷或涡扇。改这个会连带改涵道比的有效值"));
            o.Add(C("Nozzle", "整机", "喷管型式", new[] { "Converging", "ConvergingDiverging", "Variable" }, "收敛 / 收扩 / 可变。收扩只在落压比够高时才划算"));
            o.Add(N("SoundGain", "整机", "音量倍率", 0.0, 2.0, 0.05, "×", "只影响声音，不碰物理量"));
            o.Add(N("IdleThrustFrac", "整机", "慢车推力占比", 0.0, 0.40, 0.005, "",
                "慢车推力占满油门多少。真机 6~8%；填 0 就改按慢车 N2 定"));
            o.Add(N("IdleN2Pct", "整机", "慢车 N2 目标", 0.30, 0.95, 0.01, "",
                "只在慢车推力占比为 0 时生效。真机慢车 N2 在 55~65%"));
            o.Add(T("ThrustVectoring", "整机", "矢量喷口", "喷口能跟着飞控偏转。只把推力换个方向，不增加大小；收敛喷管没有可动段"));
            o.Add(N("GimbalMaxDeg", "整机", "最大偏转角", 0.0, 25.0, 1.0, "°", "真机 15~20°。偏 15° 时轴向推力少 3.4%、侧向多 26%"));
            o.Add(T("VectorPitch", "整机", "矢量·俯仰", "俯仰跟着飞控偏。抖就把这一轴关掉，喷口只做偏航"));
            o.Add(T("VectorYaw", "整机", "矢量·偏航", "偏航跟着飞控偏。SAS 在这一轴上最吵，玩家报的抖动出在这里；有死区与限速率，实在不行就关掉"));
            o.Add(T("VectorRoll", "整机", "矢量·滚转", "绕推力轴滚。只有喷口不在质心中轴线上时才真滚得动（力臂不为零），装在轴线上的单发按了没反应"));
            o.Add(C("Control", "整机", "控制系统", new[] { "无控", "机械液压", "全权限数字" },
                "按年代解锁：1940s 只有无控，1960~70s 是液压，1990s 之后才有数字。油门在有控的机器上是「要多少推力」，在无控的机器上是「烧多少油」"));
            o.Add(C("Detail", "整机", "细节等级", new[] { "低", "中", "高" },
                "叶片排、静子、法兰、附件加多少。不参与气动，只影响三角数与观感；高档一台一万多三角，同一台机器摆二十个就要算这笔账"));

            // ---- 外形 ----
            o.Add(N("InletDiameter", "外形", "进气口径", 0.2, 2.5, 0.01, "m", "没有风扇时用它算喉道面积"));
            o.Add(N("CoreInletDiameter", "外形", "核心机进气口径", 0.0, 1.5, 0.01, "m", "0 = 按核心机直径推。它只影响外形，不碰性能"));
            o.Add(N("NacelleDiameter", "外形", "短舱直径", 0.0, 4.0, 0.01, "m",
                "0 = 按风扇直径。改成真机图纸的数值能让长径比对得上（JF-1 曾经 6.84 vs 真机 5.35）"));
            o.Add(N("Length", "外形", "整机长度", 0.5, 8.0, 0.05, "m", "决定外形包围盒与对接点位置"));
            o.Add(T("ForceOwnBaseSound", "外形", "强制自带基础声",
                "RSE 在场时默认把基础声让给 RSE；打开它则两边都响（调试用，正常别开）"));
            o.Add(T("DesignName", "整机", "备注名", "只是名字，出现在存档与预设列表里"));

            // ---- 进气道 ----
            o.Add(C("Intake.Kind", "进气道", "型式",
                new[] { "Axial", "Pitot", "Ramp", "Cone" },
                "轴对称 / 皮托 / 二维斜板 / 锥体。皮托在超声速只剩正激波，斜板锥体要到 Ma1.5 以上才划算"));
            o.Add(N("Intake.CaptureDiameter", "进气道", "捕获直径", 0.0, 2.5, 0.01, "m", "0 = 按风扇/进气口径。给了它，喉道面积 = 捕获 × 喉道比"));
            o.Add(N("Intake.ThroatRatio", "进气道", "喉道/捕获", 0.0, 1.20, 0.01, "",
                "0 = 按型式。小于 0.60 会憋流量，大于 1.05 是喇叭口"));
            o.Add(N("Intake.FaceMachDesign", "进气道", "设计迎面马赫", 0.0, 0.85, 0.01, "Ma",
                "0 = 按型式（皮托 0.45、轴对称 0.50、斜板/锥体 0.55）。进气道的任务是减速增压，这个数比飞行马赫低得多"));
            o.Add(N("Intake.BleedFrac", "进气道", "抽气比例", 0.0, 0.15, 0.005, "",
                "抽掉的气不参与做功，只折流量；本模型还不给喘振裕度好处"));
            o.Add(N("Intake.LipRadius", "进气道", "唇口半径", 0.0, 0.20, 0.002, "m",
                "0 = 按捕获直径自动（4%）。圆唇低速好、尖唇超声速阻力小：只改外形与溢流溢出角度"));
            o.Add(N("Intake.DuctBendDeg", "进气道", "管道弯曲", 0.0, 60.0, 1.0, "°",
                "捕获口到压气机面的拐弯角。每 10° 掉约 0.8% 总压，还会加进气畸变"));
            o.Add(N("Intake.AlphaDeg", "进气道", "迎角", -20.0, 20.0, 1.0, "°",
                "抬机头为正。机翼要升力就有迎角，进气道从此不再正对来流：超声速型式每度掉约 0.35% 总压，亚声速约 0.12%"));
            o.Add(N("Intake.BetaDeg", "进气道", "侧滑角", -20.0, 20.0, 1.0, "",
                "机头偏出航向。和迎角一起合成横向角（侧滑打七折），同样会掉总压、加畸变"));
            o.Add(C("Intake.Model", "进气道", "超声速模型",
                new[] { "Empirical", "Shock" },
                "Empirical = MIL-E-5008B 经验曲线（老口径，读数与旧存档一致）；" +
                "Shock = 真激波解（正激波/θ-β-M 斜激波/锥激波，带脱体判定）。" +
                "换成 Shock 之后 Ma1.5 以上的恢复系数会明显低一截——那才是物理上该有的数，但超声速预设有推力会跟着掉"));

            // ---- 风扇 ----
            o.Add(N("Fan.Diameter", "风扇", "直径", 0.2, 3.0, 0.01, "m", "决定喉道面积与外形，也决定叶尖线速度"));
            o.Add(N("Fan.Stages", "风扇", "级数", 0, 3, 1, "", "0 = 涡喷（没有风扇）"));
            o.Add(N("Fan.HubTipRatio", "风扇", "轮毂比", 0.2, 0.75, 0.01, "", "轮毂半径/叶尖半径。太小叶片根部装不下，太大气流通道窄"));
            o.Add(N("Fan.PressureRatio", "风扇", "压比", 0.0, 3.0, 0.01, "", "0 = 由叶尖速度与载荷系数推"));
            o.Add(N("Fan.BladeCount", "风扇", "叶片数", 0, 48, 1, "片", "0 = 按直径自动（r×28，夹 12~38）"));
            o.Add(N("Fan.Shaft", "风扇", "所在轴", 1, 3, 1, "轴", "通常是低压轴（N1）"));

            // ---- 压气机 ----
            o.Add(N("Lpc.Stages", "压气机", "低压级数", 0, 12, 1, "级", "0 = 没有低压压气机"));
            o.Add(N("Lpc.TipDiameter", "压气机", "低压叶尖直径", 0.1, 1.5, 0.01, "m", "与转速一起决定叶尖马赫"));
            o.Add(C("Lpc.Kind", "压气机", "低压型式", new[] { "Axial", "Centrifugal" }, "轴流能吃级数，离心一级顶两三级但压比上限低"));
            o.Add(N("Hpc.Stages", "压气机", "高压级数", 0, 20, 1, "级", "真机一般 6~16 级"));
            o.Add(N("Hpc.TipDiameter", "压气机", "高压叶尖直径", 0.1, 1.5, 0.01, "m", ""));
            o.Add(C("Hpc.Kind", "压气机", "高压型式", new[] { "Axial", "Centrifugal" }, ""));
            o.Add(N("Hpc.PsiScale", "压气机", "载荷系数系数", 0.4, 1.6, 0.01, "×", "1.0 = 按技术代缺省。它决定每级能干多少活"));

            // ---- 燃烧室 ----
            o.Add(C("Burner.Kind", "燃烧室", "型式", new[] { "Can", "Cannular", "Annular", "ShortAnnular" },
                "罐式 / 罐环 / 环形 / 短环形。型式决定压损、效率、缺省长度与罐数"));
            o.Add(N("Burner.Length", "燃烧室", "长度", 0.0, 1.5, 0.01, "m", "0 = 按型式与长径比推"));
            o.Add(N("Burner.LinerLd", "燃烧室", "火焰筒长径比", 0.0, 6.0, 0.05, "L/H", "0 = 按型式。太短来不及烧完（效率掉），太长压不动"));
            o.Add(N("Burner.CanCount", "燃烧室", "罐数", 0, 20, 1, "罐", "0 = 按型式。环形没有罐"));
            o.Add(N("Burner.ExitTemp", "燃烧室", "出口温度", 600.0, 2200.0, 10.0, "K", "设计点 T4"));

            // ---- 涡轮 ----
            o.Add(N("Hpt.Stages", "涡轮", "高压级数", 1, 4, 1, "级", "高压涡轮，通常 1~2 级"));
            o.Add(N("Hpt.TipDiameter", "涡轮", "高压叶尖直径", 0.1, 1.5, 0.01, "m", ""));
            o.Add(N("Hpt.PsiScale", "涡轮", "载荷系数系数", 0.4, 1.6, 0.01, "×", "削弱涡轮能力要改这个或级数，改直径没用（转速会跟着叶尖马赫走）"));
            o.Add(N("Ipt.Stages", "涡轮", "中压级数", 0, 4, 1, "级", "0 = 没有中压涡轮（双轴机常态）"));
            o.Add(N("Lpt.Stages", "涡轮", "低压级数", 0, 8, 1, "级", ""));
            o.Add(N("Lpt.TipDiameter", "涡轮", "低压叶尖直径", 0.1, 1.5, 0.01, "m", ""));

            // ---- 加力 ----
            o.Add(T("Afterburner.Enabled", "加力", "开关", "关掉就没有加力段，也没有加力羽流与加力声"));
            o.Add(N("Afterburner.ExitTemp", "加力", "加力温度", 1200.0, 2400.0, 10.0, "K", "T7。它决定羽流颜色偏橙还是偏蓝紫"));
            o.Add(N("Afterburner.FuelRatio", "加力", "喷油比", 0.0, 0.08, 0.001, "f/a", "0 = 按温升反推"));
            o.Add(N("Afterburner.LightThrottle", "加力", "点火油门门槛", 0.0, 1.0, 0.01, "", "自动模式下推到这里才点火"));
            o.Add(N("Afterburner.Length", "加力", "加力段长度", 0.0, 2.5, 0.01, "m", "0 = 自适应"));

            _all = o;
            return _all;
        }

        private static FieldSpec N(string path, string group, string label, double min, double max, double step, string unit, string hint)
        {
            return new FieldSpec(path, group, label, FieldKind.Number, min, max, step, unit, hint);
        }

        private static FieldSpec C(string path, string group, string label, string[] choices, string hint)
        {
            FieldSpec f = new FieldSpec(path, group, label, FieldKind.Choice, 0, choices.Length - 1, 1, "", hint);
            f.Choices = choices;
            return f;
        }

        private static FieldSpec T(string path, string group, string label, string hint)
        {
            return new FieldSpec(path, group, label, FieldKind.Toggle, 0, 1, 1, "", hint);
        }

        public static List<string> Groups()
        {
            List<string> g = new List<string>();
            foreach (FieldSpec f in All())
                if (!g.Contains(f.Group)) g.Add(f.Group);
            return g;
        }

        public static List<FieldSpec> Of(string group)
        {
            List<FieldSpec> o = new List<FieldSpec>();
            foreach (FieldSpec f in All())
                if (f.Group == group) o.Add(f);
            return o;
        }

        public static FieldSpec Find(string path)
        {
            foreach (FieldSpec f in All())
                if (f.Path == path) return f;
            return null;
        }

        /// <summary>
        /// 反射扫一遍设计对象，把**表里没有**的公有字段列出来。
        ///
        /// 这是这层存在的第二个理由：可视化编辑器按表铺控件，表漏了字段没人会报错，
        /// 只有玩家发现"这个选项不见了"。所以必须有地方能把差值算出来、打出来。
        /// `EngineDesignData` 里已知不打算给入口的（`Name`、`Tech`、判据参数）在 `Skipped` 里登记。
        /// </summary>
        public static List<string> Uncovered()
        {
            List<string> miss = new List<string>();
            Walk(typeof(EngineDesignData), "", 0, miss);
            return miss;
        }

        private static readonly string[] Skipped =
        {
            "Name", "Tech", "TechName", "Intake", "Fan", "Lpc", "Hpc", "Hpt", "Ipt", "Lpt", "Burner", "Afterburner",
        };

        private static void Walk(Type t, string prefix, int depth, List<string> miss)
        {
            if (t == null || depth > 2) return;
            foreach (FieldInfo fi in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                string path = prefix.Length == 0 ? fi.Name : prefix + "." + fi.Name;
                if (prefix.Length == 0 && Array.IndexOf(Skipped, fi.Name) >= 0) continue;
                Type ft = fi.FieldType;
                if (ft.IsPrimitive || ft == typeof(string) || ft.IsEnum)
                {
                    if (Find(path) == null) miss.Add(path);
                }
                else if (!ft.IsArray && !ft.IsGenericType)
                {
                    Walk(ft, path, depth + 1, miss);
                }
            }
        }

        /// <summary>给自检/日志用的一行摘要。</summary>
        public static string Report()
        {
            List<FieldSpec> all = All();
            List<string> miss = Uncovered();
            int num = 0, ch = 0, tg = 0;
            foreach (FieldSpec f in all)
            {
                if (f.Kind == FieldKind.Number) num++;
                else if (f.Kind == FieldKind.Choice) ch++;
                else if (f.Kind == FieldKind.Toggle) tg++;
            }
            string m = miss.Count == 0 ? "全部有元数据" : miss.Count + " 个没元数据：" + string.Join("、", miss.ToArray());
            return string.Format("字段元数据 {0} 条（数 {1} / 选 {2} / 开关 {3}）｜分组 {4} 个｜{5}",
                all.Count, num, ch, tg, Groups().Count, m);
        }

        /// <summary>按路径读一个字段（可视化编辑器回写时用它，不写死反射代码）。</summary>
        public static double Read(EngineDesignData d, string path)
        {
            // 注意：Resolve 只走到"末段的容器"，真正的值要再取一步字段。
            // 第一版就在这里错成"把 CompressorSpec 当值返回"，Read 永远给 0，
            // 而 Write 是对的——这种"写进去读不回"的错只有真跑一遍才看得见。
            FieldInfo fi = FieldAt(d, path);
            if (fi == null) return 0.0;
            object o = Resolve(d, path);
            if (o == null) return 0.0;
            o = fi.GetValue(o);
            if (o == null) return 0.0;
            if (o is double) return (double)o;
            if (o is int) return (int)o;
            if (o is float) return (float)o;
            if (o is bool) return ((bool)o) ? 1.0 : 0.0;
            if (o.GetType().IsEnum) return Convert.ToDouble(o, CultureInfo.InvariantCulture);
            return 0.0;
        }

        /// <summary>按路径写一个字段，返回是否写成功（写不进去不抛异常，让界面自己显示"这条存不了"）。</summary>
        public static bool Write(EngineDesignData d, string path, double v)
        {
            object o = Resolve(d, path, true);
            if (o == null) return false;
            FieldInfo fi = FieldAt(d, path);
            if (fi == null) return false;
            try
            {
                if (fi.FieldType == typeof(double)) fi.SetValue(o, v);
                else if (fi.FieldType == typeof(int)) fi.SetValue(o, (int)Math.Round(v));
                else if (fi.FieldType == typeof(float)) fi.SetValue(o, (float)v);
                else if (fi.FieldType == typeof(bool)) fi.SetValue(o, v > 0.5);
                else if (fi.FieldType.IsEnum) fi.SetValue(o, Enum.ToObject(fi.FieldType, (int)Math.Round(v)));
                else return false;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static object Resolve(EngineDesignData d, string path) { return Resolve(d, path, false); }

        private static object Resolve(EngineDesignData d, string path, bool unused)
        {
            string[] parts = path.Split('.');
            object cur = d;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (cur == null) return null;
                FieldInfo fi = cur.GetType().GetField(parts[i], BindingFlags.Public | BindingFlags.Instance);
                if (fi == null) return null;
                cur = fi.GetValue(cur);
            }
            return cur;
        }

        private static FieldInfo FieldAt(EngineDesignData d, string path)
        {
            string[] parts = path.Split('.');
            object cur = Resolve(d, path);
            if (cur == null) return null;
            return cur.GetType().GetField(parts[parts.Length - 1], BindingFlags.Public | BindingFlags.Instance);
        }
    }
}