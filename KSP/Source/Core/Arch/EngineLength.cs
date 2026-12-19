using System;

namespace JetForge.Core
{
    /// <summary>
    /// 整机长度不再由玩家拧滑杆，而是**按各个部件的轴向尺寸加起来**。
    ///
    /// 为什么必须算：长度不是"外观参数"，它决定管道摩擦（<see cref="DuctLoss"/>）、
    /// 质量、造价、喷管到机翼的间距，还有网格。以前 `Length` 是玩家随手填的一个数，
    /// 于是"把压气机从 17 级改成 9 级、长度还写着 5.2 m"这种事完全合法——
    /// 一台 9 级的机器凭空多出两米管道，性能凭空掉一个点，玩家却找不到原因。
    ///
    /// 估法：真实涡喷/涡扇的轴向布局可以粗看成
    ///   进气机匣 → 风扇/低压压气机 → 中介机匣 → 高压压气机 → 扩压器 → 燃烧室
    ///   → 涡轮（高压/中压/低压）→ 加力段（可选）→ 喷管
    /// 每级压气机/涡轮的轴向弦长随直径线性增长（大机器每级更长），固定件按直径给常数。
    /// 这些长度是布局估计。固定总长时保留各段相对比例。
    /// </summary>
    public static class EngineLength
    {
        // ---- 标定常数（见类注释；改动会让四台预设的读数一起动，回归里有断言）----
        /// <summary>压气机/风扇每级轴向长度 = AxialPerStageSlope·D + AxialPerStageBias。</summary>
        public const double AxialPerStageSlope = 0.060;
        public const double AxialPerStageBias = 0.080;
        /// <summary>涡轮每级比压气机每级略长（叶片带冷却、级间有封严）。</summary>
        public const double TurbineStageSlope = 0.085;
        public const double TurbineStageBias = 0.060;
        /// <summary>进气机匣：固定 0.26 m + 0.24·进气口径。</summary>
        public const double FrontBase = 0.26;
        public const double FrontPerDiameter = 0.24;
        /// <summary>压气机之间的中介机匣（只双转子才有）：0.16 + 0.22·D 高压。</summary>
        public const double MidDuctBase = 0.16;
        public const double MidDuctPerDiameter = 0.22;
        /// <summary>扩压器 + 火焰筒前段：0.22 + 0.28·D 核心。</summary>
        public const double DiffuserBase = 0.22;
        public const double DiffuserPerDiameter = 0.28;
        /// <summary>燃烧室：0.30 + 0.55·D 核心，且不小于玩家填的火焰筒长度。</summary>
        public const double BurnerBase = 0.30;
        public const double BurnerPerDiameter = 0.55;
        /// <summary>喷管段（收敛/收敛扩张的筒体）：0.35 + 0.40·D 核心。</summary>
        public const double NozzleBase = 0.35;
        public const double NozzlePerDiameter = 0.40;

        public struct Sections
        {
            public double Front, Fan, Gear, Lpc, Intercase, Hpc, Diffuser, Burner;
            public double Hpt, Ipt, Lpt, Afterburner, Nozzle;
            public double Total => Front + Fan + Gear + Lpc + Intercase + Hpc + Diffuser +
                                   Burner + Hpt + Ipt + Lpt + Afterburner + Nozzle;
        }

        // Each part contributes once. A turbojet may still carry a dormant FanSpec.
        public static Sections Layout(EngineDesignData d)
        {
            double front = FrontDiameter(d), core = CoreDiameter(d);
            var a = new Sections();
            a.Front = FrontBase + FrontPerDiameter * front;
            if (d.HasFan)
            {
                a.Fan = RotorLength(Math.Max(1, d.Fan.Stages), d.Fan.Diameter);
                if (d.Fan.GearRatio > 1.0001) a.Gear = GearboxLength(d.Fan.Diameter, d.Fan.GearRatio);
            }
            a.Lpc = CompressorLength(d.Lpc, front);
            a.Hpc = CompressorLength(d.Hpc, core);
            if (a.Lpc > 0 && a.Hpc > 0)
                a.Intercase = MidDuctBase + MidDuctPerDiameter * TipOr(d.Hpc, core);
            a.Diffuser = DiffuserBase + DiffuserPerDiameter * core;
            a.Burner = BurnerLength(d, core);
            a.Hpt = TurbineLength(d.Hpt, core);
            a.Ipt = TurbineLength(d.Ipt, core);
            a.Lpt = TurbineLength(d.Lpt, core);
            if (d.Afterburner != null && d.Afterburner.Enabled)
                a.Afterburner = d.Afterburner.Length > 0 ? d.Afterburner.Length : BurnerBase + 0.80 * core;
            a.Nozzle = NozzleBase + NozzlePerDiameter * core;
            return a;
        }

        private static double CompressorLength(CompressorSpec c, double fallback)
        {
            if (c == null || c.Stages <= 0) return 0;
            double length = 0;
            for (int i = 0; i < c.Stages; i++)
            {
                double tip = c.TipOf(i);
                if (!IsFinite(tip) || tip <= 0) tip = fallback;
                // A radial stage also needs the turn into the diffuser and return duct.
                length += c.Radial ? 0.08 + 0.34 * tip : RotorLength(1, tip);
            }
            return length;
        }

        private static double TurbineLength(TurbineSpec t, double fallback)
        {
            if (t == null || t.Stages <= 0) return 0;
            double length = 0;
            for (int i = 0; i < t.Stages; i++)
            {
                double tip = t.TipOf(i);
                length += TurbineStageBias + TurbineStageSlope * (IsFinite(tip) && tip > 0 ? tip : fallback);
            }
            return length;
        }

        public static double Estimate(EngineDesignData d)
        {
            if (d == null) return MinLength;
            double total = Layout(d).Total;
            return IsFinite(total) ? Math.Max(MinLength, total) : MinLength;
        }

        /// <summary>长度的下限：再小的机器也得有个筒子。</summary>
        public const double MinLength = 0.4;

        /// <summary>
        /// 风扇减速齿轮箱的轴向长度。行星齿轮箱的直径受风扇轮毂限制，
        /// 长度主要随传动功率（∝ 风扇直径²）长，齿轮比越大齿圈越厚。
        /// 0.10 m 是轴承与支撑机匣的固定底数。
        /// </summary>
        public static double GearboxLength(double fanDiameter, double gearRatio)
        {
            double df = IsFinite(fanDiameter) && fanDiameter > 0.0 ? fanDiameter : 1.0;
            double r = IsFinite(gearRatio) && gearRatio > 1.0 ? gearRatio : 1.0;
            return 0.10 + 0.12 * df + 0.02 * (r - 1.0);
        }

        /// <summary>N 级转子占多长。0 级 = 没有这一段。</summary>
        public static double RotorLength(int stages, double tipDiameter)
        {
            if (stages <= 0) return 0.0;
            double d = IsFinite(tipDiameter) && tipDiameter > 0.0 ? tipDiameter : 0.5;
            return stages * (AxialPerStageSlope * d + AxialPerStageBias);
        }

        /// <summary>燃烧室的轴向长度：火焰筒长度是硬约束，机器大了也得更长。</summary>
        public static double BurnerLength(EngineDesignData d, double coreDiameter)
        {
            double b = BurnerBase + BurnerPerDiameter * coreDiameter;
            if (d != null && d.Burner != null && d.Burner.Length > b) b = d.Burner.Length;
            return b;
        }

        /// <summary>进气口径：整流罩直径优先，其次风扇，再次反解出来的进气口径。</summary>
        public static double FrontDiameter(EngineDesignData d)
        {
            if (d == null) return 0.5;
            double f = 0.0;
            if (d.NacelleDiameter > 0.0) f = d.NacelleDiameter;
            else if (d.HasFan) f = d.Fan.Diameter;
            else if (d.InletDiameter > 0.0) f = d.InletDiameter;
            return f > 0.0 ? f : 0.5;
        }

        /// <summary>核心机口径：高压压气机叶尖优先，其次给定的核心进气口径。</summary>
        public static double CoreDiameter(EngineDesignData d)
        {
            if (d == null) return 0.5;
            if (d.Hpc != null && d.Hpc.Stages > 0 && d.Hpc.TipDiameter > 0.0) return d.Hpc.TipDiameter;
            if (d.CoreInletD > 0.0) return d.CoreInletD;
            return 0.5;
        }

        private static double TipOr(CompressorSpec c, double fallback)
        {
            return c != null && c.TipDiameter > 0.0 ? c.TipDiameter : fallback;
        }

        private static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        /// <summary>把长度拆开给面板看：玩家想知道"这 5 米都花在哪了"。</summary>
        public static string Breakdown(EngineDesignData d)
        {
            if (d == null) return "";
            Sections a = Layout(d);
            double k = d.EffectiveLength / a.Total;
            var sb = new System.Text.StringBuilder();
            sb.AppendFormat(Loc.T("进气 {0:F2}", "Intake {0:F2}"), a.Front * k);
            if (a.Fan > 0) sb.AppendFormat(Loc.T("｜风扇 {0:F2}", " | Fan {0:F2}"), a.Fan * k);
            if (a.Gear > 0) sb.AppendFormat(Loc.T("｜减速箱 {0:F2}", " | Gearbox {0:F2}"), a.Gear * k);
            if (a.Lpc > 0) sb.AppendFormat(Loc.T("｜低压 {0:F2}", " | LPC {0:F2}"), a.Lpc * k);
            if (a.Intercase > 0) sb.AppendFormat(Loc.T("｜中介 {0:F2}", " | Intercase {0:F2}"), a.Intercase * k);
            if (a.Hpc > 0) sb.AppendFormat(Loc.T("｜高压 {0:F2}", " | HPC {0:F2}"), a.Hpc * k);
            sb.AppendFormat(Loc.T("｜扩压 {0:F2}｜燃烧 {1:F2}｜涡轮 {2:F2}", " | Diffuser {0:F2} | Combustor {1:F2} | Turbines {2:F2}"), a.Diffuser * k, a.Burner * k, (a.Hpt + a.Ipt + a.Lpt) * k);
            if (a.Afterburner > 0) sb.AppendFormat(Loc.T("｜加力 {0:F2}", " | Afterburner {0:F2}"), a.Afterburner * k);
            sb.AppendFormat(Loc.T("｜喷管 {0:F2}", " | Nozzle {0:F2}"), a.Nozzle * k);
            return sb.ToString();
        }
    }
}