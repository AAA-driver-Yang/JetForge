using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    public class StageRow
    {
        public string Part;
        public int Index;
        public double Pi;
        public double TIn;
        public double TOut;
        public double PIn;
    }

    /// <summary>设计点结果。字段与 Python 原型 CycleResult 一一对应。</summary>
    public class CycleResult
    {
        public bool Ok = true;
        public List<string> Errors = new List<string>();
        public List<string> Warnings = new List<string>();

        public double MdotAir;
        public double MdotCore;
        public double Bpr;
        public double Opr;
        public double Fpr;
        public Dictionary<int, double> Rpm = new Dictionary<int, double>();
        public Dictionary<string, double> Spool = new Dictionary<string, double>();

        public double T1, T2, T3, T4, T5, T7;
        public double P3, P5;
        public double NozzleAreaRatio = 1.0, NozzleMachE, NozzleExitArea;
        public double Far, FarAb;
        public double WLpc, WHpc, WComp, WFan;
        public double WTurbHpt, WTurbIpt, WTurbLpt;
        public double PiHpt = 1.0, PiIpt = 1.0, PiLpt = 1.0;

        public double Thrust, ThrustCore, ThrustBypass;
        public double FuelFlow, Sfc;
        public double VJetCore, VJetBypass, FnPerMdot;
        public bool SelfSustaining;

        public List<StageRow> Stages = new List<StageRow>();
        public Dictionary<string, ScaleInfo> Scale = new Dictionary<string, ScaleInfo>();
    }

    public class ScaleInfo
    {
        public double Eta, EtaBase, Re, ClrOverH, DClr, DRe, H;
    }

    /// <summary>
    /// 设计点求解：从几何出发，逐级算到喷管。这是 mod 的核心算法。
    /// 与 Python 原型 jetforge.solve_design_point 逐步对应，改一边必须改另一边，
    /// 并跑 JetForge.Test 的回归对比。
    /// </summary>
    public static class Cycle
    {
        public struct BurnerPerf
        {
            public double Sigma;
            public double Eta;
            /// <summary>涡轮进口温度不均匀度（pattern factor，无量纲）：出口最高温与平均温之差 / 平均温升。</summary>
            public double PatternFactor;
            /// <summary>实际用到的罐数（环形为 0）。</summary>
            public int Cans;
            /// <summary>实际用到的火焰筒长径比。</summary>
            public double Ld;
        }

        // 每行：总压损失 ΔP/P、燃烧效率、缺省罐数、缺省火焰筒长径比 L/H
        private static readonly Dictionary<BurnerKind, double[]> BurnerTypes =
            new Dictionary<BurnerKind, double[]>
            {
                { BurnerKind.Can, new[] { 0.075, 0.970, 8.0, 3.0 } },
                { BurnerKind.Cannular, new[] { 0.060, 0.980, 10.0, 2.6 } },
                { BurnerKind.Annular, new[] { 0.045, 0.985, 0.0, 2.2 } },
                { BurnerKind.ShortAnnular, new[] { 0.055, 0.975, 0.0, 1.6 } },
            };

        /// <summary>
        /// 形状对性能的影响。全是量级拟合，不是从火焰筒内部流场算的：
        /// · 火焰筒太短 → 驻留时间不够，燃烧效率掉（L/H &lt; 1.6 开始罚，1.0 时约 0.83 倍）
        /// · 火焰筒太长 → 摩擦与掺混损失上来（L/H &gt; 3.5 之后每 0.5 加 0.6 点压损）
        /// · 罐式/罐环 → 各罐之间存在温度不均，涡轮进口热点更明显（pattern factor 更大）
        /// </summary>
        public static BurnerPerf BurnerPerfOf(BurnerSpec b)
        {
            return BurnerPerformance(b);
        }

        private static readonly Dictionary<AfterburnerKind, double[]> AbTypes =
            new Dictionary<AfterburnerKind, double[]>
            {
                { AfterburnerKind.Ring, new[] { 0.930, 0.030 } },
                { AfterburnerKind.SprayRing, new[] { 0.950, 0.040 } },
                { AfterburnerKind.Dump, new[] { 0.900, 0.055 } },
            };

        public static double AbMaxTemp(TechLevel tech)
        {
            return Math.Min(Math.Max(tech.T4Limit + 400.0, 1800.0), 2100.0);
        }

        /// <summary>由燃烧室形式与长度得到（总压恢复系数, 燃烧效率）。</summary>
        public static BurnerPerf BurnerPerformance(BurnerSpec b)
        {
            double[] def = BurnerTypes.ContainsKey(b.Kind) ? BurnerTypes[b.Kind] : BurnerTypes[BurnerKind.Annular];
            double dp = def[0], eta = def[1];
            if (b.DpRatio >= 0.0) dp = b.DpRatio;
            if (b.EtaComb > 0.0) eta = b.EtaComb;
            // 短燃烧室驻留时间不够，效率要打折
            if (b.Length < 0.30) eta *= Math.Max(0.80, 0.55 + 1.5 * Math.Max(b.Length, 0.0));

            // 形状：火焰筒长径比与罐数
            double defCans = def.Length > 2 ? def[2] : 0.0;
            double defLd = def.Length > 3 ? def[3] : 2.2;
            int cans = b.Kind == BurnerKind.Annular || b.Kind == BurnerKind.ShortAnnular
                ? 0
                : (b.CanCount > 0 ? b.CanCount : (int)defCans);
            double ld = b.LinerLd > 0.0 ? b.LinerLd : defLd;

            if (ld < 1.6) eta *= Math.Max(0.45, 0.55 + 0.28 * ld);   // 烧不完
            if (ld > 3.5) dp += 0.012 * (ld - 3.5);                   // 太长，摩擦与掺混
            if (dp > 0.20) dp = 0.20;

            double pf = 0.09;
            if (cans > 0) pf += 0.045;                                // 罐与罐之间的不均匀
            if (cans > 12) pf += 0.02;
            pf += 0.05 * Math.Max(0.0, 2.2 - ld) / 2.2;               // 越短越不均匀
            if (pf > 0.40) pf = 0.40;

            return new BurnerPerf { Sigma = 1.0 - dp, Eta = eta, PatternFactor = pf, Cans = cans, Ld = ld };
        }

        public static double TipSpeed(double diameter, double rpm)
        {
            return Math.PI * diameter * rpm / 60.0;
        }

        /// <summary>
        /// 每个轴的设计转速 = 该轴上最严的那个叶轮马赫限制。
        /// 叶轮越靠冷端，当地音速越低，同样马赫对应的转速越高。
        /// </summary>
        public static Dictionary<int, double> DesignShaftSpeeds(EngineDesignData d, double tRef)
        {
            TechLevel tech = d.Tech;
            double a = Gas.SoundSpeed(tRef);
            Dictionary<int, List<double>> lim = new Dictionary<int, List<double>>();
            for (int i = 1; i <= Math.Max(d.ShaftCount, 1); i++) lim[i] = new List<double>();

            Action<int, double, double> add = (shaft, diam, mach) =>
            {
                if (diam <= 0.0 || mach <= 0.0) return;
                if (!lim.ContainsKey(shaft)) lim[shaft] = new List<double>();
                lim[shaft].Add(mach * a * 60.0 / (Math.PI * diam));
            };

            if (d.HasFan) add(d.Fan.Shaft, d.Fan.Diameter, tech.MaxTipMachFan);
            if (d.Lpc.Stages > 0) add(d.Lpc.Shaft, d.Lpc.MaxTip(), tech.MaxTipMachComp);
            if (d.Hpc.Stages > 0) add(d.Hpc.Shaft, d.Hpc.MaxTip(), tech.MaxTipMachComp);
            if (d.Hpt.Stages > 0) add(d.Hpt.Shaft, d.Hpt.MaxTip(), tech.MaxTipMachTurb);
            if (d.Ipt.Stages > 0) add(d.Ipt.Shaft, d.Ipt.MaxTip(), tech.MaxTipMachTurb);
            if (d.Lpt.Stages > 0) add(d.Lpt.Shaft, d.Lpt.MaxTip(), tech.MaxTipMachTurb);

            Dictionary<int, double> outv = new Dictionary<int, double>();
            foreach (KeyValuePair<int, List<double>> kv in lim)
                outv[kv.Key] = kv.Value.Count > 0 ? Min(kv.Value) : 0.0;
            return outv;
        }

        private static double Min(List<double> v)
        {
            double m = v[0];
            for (int i = 1; i < v.Count; i++) if (v[i] < m) m = v[i];
            return m;
        }

        public static double AirViscosity(double t)
        {
            return 1.458e-6 * Math.Pow(t, 1.5) / (t + 110.4);
        }

        public static double AnnulusHeight(double tipDiameter, double hubTipRatio)
        {
            return Math.Max(0.5 * tipDiameter * (1.0 - hubTipRatio), 0.0);
        }

        /// <summary>
        /// 尺度效应折减：叶尖间隙占比 + 叶片弦长雷诺数。
        /// 大机器两项都饱和不罚；做小了效率就是要差，SFC 就是这么涨上去的。
        /// </summary>
        public static double ScaleEta(double tipDiameter, double hubTipRatio, double u,
                                      double t, double p, double etaPol, TechLevel tech,
                                      double growth, out ScaleInfo info)
        {
            info = null;
            double hIn = AnnulusHeight(tipDiameter, hubTipRatio);
            if (hIn <= 0.0 || u <= 0.0) return etaPol;
            double hRep = Math.Max(hIn * growth, 1e-4);

            double clr = Math.Max(tech.ClearanceM, tech.ClearanceRefFrac * hRep);
            double dClr = Math.Max(tech.ClearanceSens * (clr / hRep - tech.ClearanceRefFrac), 0.0);

            double rho = p / (Gas.R * t);
            double re = rho * u * (hRep / 2.5) / AirViscosity(t);
            double dRe = 0.0;
            if (re < tech.ReRef && re > 1e-6)
                dRe = (1.0 - etaPol) * (Math.Pow(tech.ReRef / re, tech.ReExponent) - 1.0);

            double eta = Math.Min(Math.Max(etaPol - dClr - dRe, 0.50), 0.97);
            info = new ScaleInfo
            {
                Eta = eta, EtaBase = etaPol, Re = re, ClrOverH = clr / hRep,
                DClr = dClr, DRe = dRe, H = hRep
            };
            return eta;
        }

        public static double StagePi(double u, double tIn, double etaPol, double psi)
        {
            double cp = Gas.Cp(tIn);
            double g = Gas.Gamma(tIn);
            double x = psi * u * u / (cp * tIn);
            if (x <= 0.0) return 1.0;
            return Math.Pow(1.0 + x, g * etaPol / (g - 1.0));
        }

        public static double StageDTComp(double u, double tIn, double psi)
        {
            return psi * u * u / Gas.Cp(tIn);
        }

        public static double TurbineDT(double u, double etaPol, double psi)
        {
            return psi * u * u / Gas.CpAir / etaPol;
        }

        public static double PrFromTr(double tIn, double tOut, double etaPol)
        {
            if (tOut >= tIn) return 1.0;
            double g = Gas.Gamma(tIn);
            double tr = Math.Max(tOut / tIn, 1e-6);
            return Math.Pow(tr, -g / ((g - 1.0) * etaPol));
        }

        public static double MassFlow(double area, double pt, double tt, double mach)
        {
            double g = Gas.Gamma(tt);
            return area * pt / Math.Sqrt(tt) * Math.Sqrt(g / Gas.R) * mach
                   * Math.Pow(1.0 + 0.5 * (g - 1.0) * mach * mach, -(g + 1.0) / (2.0 * (g - 1.0)));
        }

        /// <summary>把轴号映射成 N1/N2/N3 读数（与真机命名一致）。</summary>
        public static Dictionary<string, double> SpoolReadout(EngineDesignData d,
            Dictionary<int, double> rpm, Dictionary<int, double> nPct)
        {
            Dictionary<string, double> o = new Dictionary<string, double>();
            if (rpm == null || rpm.Count == 0) return o;
            List<int> shafts = new List<int>(rpm.Keys);
            shafts.Sort();
            Dictionary<int, string> names = new Dictionary<int, string>();
            int fanShaft = d.HasFan ? d.Fan.Shaft : shafts[0];
            if (shafts.Count == 1)
            {
                // 单转子机（J79、J85 这种）驾驶舱里那根唯一的轴就叫 N1。
                // 以前这里写成 N2，是拿"核心机=2 轴"的思维套涡喷——J79 预设一放上去
                // 表上就显示"没有 N1"，而真机手册第一页就写着 N1。
                names[shafts[0]] = "N1";
            }
            else if (shafts.Count == 2)
            {
                int low = rpm.ContainsKey(fanShaft) ? fanShaft : shafts[0];
                foreach (int s in shafts) names[s] = s == low ? "N1" : "N2";
            }
            else
            {
                if (!rpm.ContainsKey(fanShaft)) fanShaft = shafts[0];
                names[fanShaft] = "N1";
                List<int> rest = new List<int>();
                foreach (int s in shafts) if (s != fanShaft) rest.Add(s);
                rest.Sort((x, y) => DiameterOn(d, y).CompareTo(DiameterOn(d, x)));
                for (int i = 0; i < rest.Count; i++) names[rest[i]] = "N" + (i + 2);
            }
            foreach (KeyValuePair<int, double> kv in rpm)
                o[names.ContainsKey(kv.Key) ? names[kv.Key] : "N" + kv.Key] = kv.Value;
            if (nPct != null)
                foreach (KeyValuePair<int, double> kv in nPct)
                    o[(names.ContainsKey(kv.Key) ? names[kv.Key] : "N" + kv.Key) + "%"] = kv.Value;
            return o;
        }

        private static double DiameterOn(EngineDesignData d, int shaft)
        {
            double m = 0.0;
            if (d.Lpc.Stages > 0 && d.Lpc.Shaft == shaft) m = Math.Max(m, d.Lpc.MaxTip());
            if (d.Hpc.Stages > 0 && d.Hpc.Shaft == shaft) m = Math.Max(m, d.Hpc.MaxTip());
            return m;
        }

        // ------------------------------------------------------------------

        public static CycleResult SolveDesignPoint(EngineDesignData d)
        {
            CycleResult res = new CycleResult();
            TechLevel tech = d.Tech;

            // ---- 来流 ----
            double p0, t0;
            Gas.Isa(d.DesignAlt, out p0, out t0);
            // 进气道从"三处各写一遍的 tech.IntakeTpr()"变成一个对象：型式、捕获直径、
            // 喉道比、抽气比例都在 IntakeSpec 里。缺省（轴对称）时恢复系数与老代码逐位相同。
            IntakeState inl = Intake.Evaluate(d, d.DesignMach, 0.0);
            double pt0, tt0;
            double tpr = inl.Tpr;
            if (d.DesignMach > 0.0)
            {
                Gas.Total(p0, t0, d.DesignMach, out pt0, out tt0);
            }
            else
            {
                pt0 = p0; tt0 = t0;
            }
            double pt1 = pt0 * tpr;
            double tt1 = tt0;
            double v0 = d.DesignMach * Gas.SoundSpeed(t0);
            res.T1 = tt1;

            // ---- 转速 ----
            Dictionary<int, double> rpm = DesignShaftSpeeds(d, tt1);
            res.Rpm = rpm;

            // ---- 风扇 ----
            bool hasFan = d.HasFan;
            double fpr = 1.0, uFan = 0.0, etaFan = tech.FanEtaPol;
            if (hasFan)
            {
                double r;
                rpm.TryGetValue(d.Fan.Shaft, out r);
                uFan = TipSpeed(d.Fan.Diameter, r);
                ScaleInfo si;
                etaFan = ScaleEta(d.Fan.Diameter, d.Fan.HubTipRatio, uFan, tt1, pt1,
                                  tech.FanEtaPol, tech, 0.80, out si);
                if (si != null) res.Scale["FAN"] = si;
                double piF = Math.Pow(StagePi(uFan, tt1, etaFan, tech.FanPsi), d.Fan.Stages);
                fpr = d.Fan.PressureRatio > 0.0 ? d.Fan.PressureRatio : piF;
            }
            res.Fpr = fpr;
            double g1 = Gas.Gamma(tt1);
            double tt2 = tt1 + (Math.Pow(fpr, (g1 - 1.0) / g1) - 1.0) * tt1 / etaFan;
            double pt2 = pt1 * fpr;
            res.T2 = tt2;

            // ---- 压气机逐级 ----
            double pt = pt2, tt = tt2;
            double ttLpcOut = tt2;
            double etaLpc = tech.LpcEtaPol;
            if (d.Lpc.Stages > 0)
            {
                double r; rpm.TryGetValue(d.Lpc.Shaft, out r);
                double uL = TipSpeed(d.Lpc.MaxTip(), r);
                ScaleInfo si;
                etaLpc = ScaleEta(d.Lpc.MaxTip(), d.Lpc.HubTipRatio, uL, tt, pt,
                                  tech.LpcEtaPol + CompressorPhysics.EtaDelta(d.Lpc.Kind), tech, 0.55, out si);
                if (si != null) res.Scale["LPC"] = si;
            }
            for (int i = 0; i < d.Lpc.Stages; i++)
            {
                double r; rpm.TryGetValue(d.Lpc.Shaft, out r);
                // 逐级：每一级有自己的叶尖直径与 ψ。空表时 TipOf/PsiOf 返回部件缺省值，
                // 结果与"全机一个直径"的旧算法逐位相同。
                double u = TipSpeed(d.Lpc.TipOf(i), r);
                double psi = tech.CompressorPsi * d.Lpc.PsiOf(i) * CompressorPhysics.PsiFactor(d.Lpc.Kind);
                double piS = StagePi(u, tt, etaLpc, psi);
                double tIn = tt;
                tt = tIn + StageDTComp(u, tIn, psi);
                res.Stages.Add(new StageRow { Part = "LPC", Index = i + 1, Pi = piS, TIn = tIn, TOut = tt, PIn = pt });
                pt *= piS;
                ttLpcOut = tt;
            }
            double ttHpcIn = tt;
            double etaHpc = tech.HpcEtaPol;
            if (d.Hpc.Stages > 0)
            {
                double r; rpm.TryGetValue(d.Hpc.Shaft, out r);
                double uH = TipSpeed(d.Hpc.MaxTip(), r);
                ScaleInfo si;
                etaHpc = ScaleEta(d.Hpc.MaxTip(), d.Hpc.HubTipRatio, uH, tt, pt,
                                  tech.HpcEtaPol + CompressorPhysics.EtaDelta(d.Hpc.Kind), tech, 0.55, out si);
                if (si != null) res.Scale["HPC"] = si;
            }
            for (int i = 0; i < d.Hpc.Stages; i++)
            {
                double r; rpm.TryGetValue(d.Hpc.Shaft, out r);
                double u = TipSpeed(d.Hpc.TipOf(i), r);
                double psi = tech.CompressorPsi * d.Hpc.PsiOf(i) * CompressorPhysics.PsiFactor(d.Hpc.Kind);
                double piS = StagePi(u, tt, etaHpc, psi);
                double tIn = tt;
                tt = tIn + StageDTComp(u, tIn, psi);
                res.Stages.Add(new StageRow { Part = "HPC", Index = i + 1, Pi = piS, TIn = tIn, TOut = tt, PIn = pt });
                pt *= piS;
            }

            res.Opr = pt / pt1;
            res.T3 = tt;
            res.P3 = pt;

            if (d.Hpc.Stages == 0 && d.Lpc.Stages == 0)
            {
                res.Errors.Add("没有任何压气机级：这只是一台冲压发动机，不是涡喷/涡扇");
                res.Ok = false;
            }

            // ---- 燃烧室 ----
            BurnerPerf bp = BurnerPerformance(d.Burner);
            double pt4 = pt * bp.Sigma;
            double t4 = Math.Min(d.Burner.ExitTemp, tech.T4Limit);
            if (d.Burner.ExitTemp > tech.T4Limit)
                res.Warnings.Add(string.Format("设定 T4={0:F0} K 超过技术上限 {1:F0} K，已按上限",
                    d.Burner.ExitTemp, tech.T4Limit));
            res.T4 = t4;
            if (t4 <= tt)
            {
                res.Errors.Add(string.Format("T4={0:F0}K 不高于压气机出口 {1:F0}K：无法加热", t4, tt));
                res.Ok = false;
            }

            // ---- 流量 ----
            double aIn = Intake.ThroatAreaOf(d);
            // 面马赫按设计惯例取 0.5：进气道的任务是**减速增压**，风扇迎面马赫比飞行马赫
            // 低得多（巡航机典型 0.5~0.6）。以前写的是"设计马赫 > 0 就直接拿它当面马赫"，
            // 等于把进气道当成一根空管子——Ma 0.85 时迎面流量凭空多出七成，还顺带把
            // 级载荷系数 φ 算歪。设计马赫只该通过冲压总压/总温进循环。
            // 现在这个数由 IntakeSpec 给（缺省 0.5，与老代码一致），抽气比例在这里打折。
            double mdotAir = MassFlow(aIn, pt0, tt0, inl.FaceMach) * inl.FlowFactor;
            res.MdotAir = mdotAir;

            // ---- 涵道比 ----
            double bpr = d.BypassRatio();
            res.Bpr = bpr;
            double mdotCore = mdotAir / (1.0 + bpr);
            double mdotByp = mdotAir - mdotCore;
            res.MdotCore = mdotCore;
            if (mdotCore <= 0.0)
            {
                res.Errors.Add("核心机流量为零：检查风扇轮毂比 / 涵道比");
                res.Ok = false;
            }

            // ---- 耗功 ----
            double wLpc = mdotCore * Gas.Cp(ttLpcOut) * (ttLpcOut - tt2) / tech.MechEfficiency;
            double wHpc = mdotCore * Gas.Cp(res.T3) * (res.T3 - ttHpcIn) / tech.MechEfficiency;
            double wComp = wLpc + wHpc;
            double wFan = 0.0;
            if (hasFan && fpr > 1.0001)
                wFan = mdotAir * Gas.Cp(tt2) * (tt2 - tt1) / tech.MechEfficiency;
            res.WComp = wComp;
            res.WFan = wFan;
            res.WLpc = wLpc;
            res.WHpc = wHpc;

            // ---- 燃烧室加热 ----
            double far = 0.0;
            double cp3 = Gas.Cp(res.T3), cp4 = Gas.Cp(t4);
            double dTBurn = t4 - res.T3;
            double denom = Gas.LhvJet * bp.Eta - cp4 * dTBurn;
            if (denom <= 0.0)
            {
                res.Errors.Add("燃烧室温升过高，能量不守恒（检查 T4 与 LHV 模型）");
                res.Ok = false;
            }
            else
            {
                far = cp3 * dTBurn / denom;
            }
            if (far > 0.08)
                res.Warnings.Add(string.Format("油气比 f={0:F3} 偏高（典型上限 ~0.068），燃烧室可能熄火", far));
            double fuelMain = mdotCore * far;
            res.Far = far;

            // ---- 轴功需求与涡轮驱动校验 ----
            Dictionary<int, double> need = new Dictionary<int, double>();
            Action<int, double> addNeed = (s, w) =>
            {
                need[s] = (need.ContainsKey(s) ? need[s] : 0.0) + w;
            };
            if (hasFan) addNeed(d.Fan.Shaft, wFan);
            if (d.Lpc.Stages > 0) addNeed(d.Lpc.Shaft, Math.Max(wLpc, 0.0));
            if (d.Hpc.Stages > 0) addNeed(d.Hpc.Shaft, Math.Max(wHpc, 0.0));

            HashSet<int> driven = new HashSet<int>();
            if (d.Hpt.Stages > 0) driven.Add(d.Hpt.Shaft);
            if (d.Ipt.Stages > 0) driven.Add(d.Ipt.Shaft);
            if (d.Lpt.Stages > 0) driven.Add(d.Lpt.Shaft);
            foreach (KeyValuePair<int, double> kv in need)
            {
                if (kv.Value > 1.0 && !driven.Contains(kv.Key))
                {
                    res.Errors.Add(string.Format(
                        "轴 {0} 上有 {1:F2} MW 的压气机负载，但没有涡轮驱动它 → 转不起来",
                        kv.Key, kv.Value / 1e6));
                    res.Ok = false;
                }
            }

            // ---- 涡轮逐台求解（流路顺序 HPT → IPT → LPT）----
            double tCur = t4, pCur = pt4, farCur = far;
            SolveTurbine(res, d, "HPT", d.Hpt, rpm, need, tech, ref tCur, ref pCur, mdotCore, farCur);
            SolveTurbine(res, d, "IPT", d.Ipt, rpm, need, tech, ref tCur, ref pCur, mdotCore, farCur);
            SolveTurbine(res, d, "LPT", d.Lpt, rpm, need, tech, ref tCur, ref pCur, mdotCore, farCur);
            res.T5 = tCur;
            res.P5 = pCur;

            // ---- 加力 ----
            double t7 = tCur, farAb = 0.0, fuelAb = 0.0;
            AfterburnerSpec ab = d.Afterburner;
            double[] abDef = AbTypes.ContainsKey(ab.Kind) ? AbTypes[ab.Kind] : AbTypes[AfterburnerKind.Ring];
            double etaAb = abDef[0], dpAb = abDef[1];
            if (ab.Enabled && d.Nozzle == NozzleKind.Converging)
                res.Warnings.Add("配了加力却用固定收敛喷管：加力后落压比升到 5–6，欠膨胀损失会吃掉不少推力，"
                                 + "真实加力机都用可变面积喷管");
            if (ab.Enabled)
            {
                if (ab.FuelRatio > 0.0)
                {
                    double fAb = Math.Min(ab.FuelRatio, 0.045);
                    double added = fAb * Gas.LhvJet * etaAb;
                    t7 = tCur + added / Gas.Cp(tCur) / Math.Max(1.0 + fAb, 1e-6);
                    t7 = Math.Min(t7, AbMaxTemp(tech));
                    farAb = fAb;
                }
                else if (ab.ExitTemp > tCur)
                {
                    t7 = Math.Min(ab.ExitTemp, AbMaxTemp(tech));
                    double dT7 = t7 - tCur;
                    double den = Gas.LhvJet * etaAb - Gas.Cp(t7) * dT7;
                    farAb = den > 0.0 ? Gas.Cp(tCur) * dT7 / den : 0.0;
                }
                if (farAb > 0.0)
                {
                    fuelAb = mdotCore * (1.0 + far) * farAb;
                    pCur = pCur * (1.0 - dpAb);
                }
            }
            res.T7 = t7;
            res.FarAb = ab.Enabled ? farAb : 0.0;

            // ---- 喷管（含压力项）----
            double mCoreExh = mdotCore + fuelMain + fuelAb;
            double vCore, aCore, pCore, fCoreGross;
            bool chk;
            if (d.Nozzle == NozzleKind.ConvergingDiverging)
            {
                // 设计点上收扩喷管按"完全膨胀到环境"定面积比，于是这里没有压力推力项，
                // 全部推力来自超声速排气动量。
                double ar = Gas.DesignAreaRatio(pCur, p0, t7);
                double aThroat = mCoreExh / Math.Max(Gas.ChokedFlow(1.0, pCur, t7, 0.0), 1e-9);
                Gas.NozzleState ns = Gas.NozzleFlow(mCoreExh, pCur, t7, p0, tech.NozzleEta,
                                                    NozzleKind.ConvergingDiverging, aThroat, ar);
                vCore = ns.Ve; aCore = ns.Ae; pCore = ns.Pe; fCoreGross = ns.Thrust; chk = ns.Choked;
                res.NozzleAreaRatio = ar;
                res.NozzleMachE = ns.MachE;
            }
            else
            {
                Gas.Nozzle(mCoreExh, pCur, t7, p0, tech.NozzleEta,
                           out vCore, out aCore, out pCore, out fCoreGross, out chk);
            }
            double fCore = fCoreGross - mdotCore * v0;
            double fByp = 0.0, vByp = 0.0;
            if (hasFan)
            {
                // 旁路喷管：fpr*tpr 是**压比**，要乘 p0 才是指定压
                double vB, aB, pB, fBypGross;
                bool cB;
                Gas.Nozzle(mdotByp, p0 * fpr * tpr, tt2, p0, tech.NozzleEta,
                           out vB, out aB, out pB, out fBypGross, out cB);
                vByp = vB;
                fByp = fBypGross - mdotByp * v0;
            }
            res.VJetCore = vCore;
            res.VJetBypass = vByp;
            res.ThrustCore = fCore;
            res.ThrustBypass = fByp;
            res.Thrust = fCore + fByp;

            if (p0 > 0.0 && pCur / p0 < 1.0)
            {
                res.Errors.Add("涡轮出口总压低于环境压力：喷管会倒流，设计不可行");
                res.Ok = false;
            }

            // 净推力 ≤0 的设计点不是"一台推力很小的发动机"，是**一台不成立的发动机**：
            // 它自己飞不动，这组几何参数在物理上就是错的（喷口速度低于来流，等于一台风车）。
            // 不在这里判掉，设计器会一边显示 ok 一边算出 -700 kN 的推力给玩家看。
            if (res.Thrust <= 0.0)
            {
                res.Errors.Add(string.Format(
                    "设计点净推力 {0:F1} kN ≤ 0：排气速度比来流还慢，这组参数飞不动（喷口 Vj={1:F0} m/s，来流 {2:F0} m/s）",
                    res.Thrust / 1000.0, vCore, v0));
                res.Ok = false;
            }

            double fuelTotal = fuelMain + fuelAb;
            res.FuelFlow = fuelTotal;
            res.Sfc = fuelTotal * 3600.0 / Math.Max(res.Thrust, 1e-9);
            res.FnPerMdot = res.Thrust / Math.Max(mdotAir, 1e-9);

            res.SelfSustaining = res.Ok && t4 <= tech.T4Limit && res.Thrust > 0.0;
            Dictionary<int, double> pct = new Dictionary<int, double>();
            foreach (KeyValuePair<int, double> kv in rpm) pct[kv.Key] = 100.0;
            res.Spool = SpoolReadout(d, rpm, pct);
            return res;
        }

        private static void SolveTurbine(CycleResult res, EngineDesignData d, string name,
            TurbineSpec spec, Dictionary<int, double> rpm, Dictionary<int, double> need,
            TechLevel tech, ref double tCur, ref double pCur,
            double mdotCore, double farCur)
        {
            if (spec.Stages <= 0) return;
            double r; rpm.TryGetValue(spec.Shaft, out r);
            double u = TipSpeed(spec.MaxTip(), r);
            double etaT = name == "LPT" ? tech.LptEtaPol : tech.HptEtaPol;
            ScaleInfo si;
            etaT = ScaleEta(spec.MaxTip(), spec.HubTipRatio, u, tCur, pCur, etaT, tech, 1.40, out si);
            if (si != null) res.Scale[name] = si;

            // 逐级容量：每级的叶尖速度与 ψ 各自算一遍温降，加起来才是这台涡轮能吃掉多少。
            // 级数只约束"能不能吃掉轴功要求的温降"，不设独立功上限——这一点没变。
            double maxDT = 0.0;
            for (int i = 0; i < spec.Stages; i++)
            {
                double ui = TipSpeed(spec.TipOf(i), r);
                maxDT += TurbineDT(ui, etaT, tech.TurbinePsi * spec.PsiOf(i));
            }
            double mTurb = mdotCore * (1.0 + farCur);
            double wDem = need.ContainsKey(spec.Shaft) ? need[spec.Shaft] : 0.0;
            double dTNeed = wDem / Math.Max(mTurb * Gas.Cp(tCur), 1e-9);
            // 容差 2%：差这么一点，真机就是掉几转，不该判成"级数不足"。
            // 阈值太紧会刷出"需要 ΔT=129K，1 级只能提供 129K"这种自己打自己的报错。
            if (dTNeed > maxDT * 1.02)
            {
                res.Errors.Add(string.Format(
                    "{0} 级数不足：需要 ΔT={1:F1}K，{2} 级只能提供 {3:F1}K",
                    name, dTNeed, spec.Stages, maxDT));
                res.Ok = false;
                dTNeed = maxDT;
            }
            double tNext = tCur - dTNeed;
            double piT = PrFromTr(tCur, tNext, etaT);
            double piMax = Math.Pow(tech.TurbStagePrMax, spec.Stages);
            if (piT > piMax)
            {
                res.Errors.Add(string.Format("{0} 落压比 {1:F2} 超过 {2} 级的极限 {3:F2}",
                    name, piT, spec.Stages, piMax));
                res.Ok = false;
            }
            if (tNext < 0.4 * tCur)
                res.Warnings.Add(string.Format("{0} 温降过大（{1:F0}→{2:F0}K），涡轮可能超负荷",
                    name, tCur, tNext));

            if (name == "HPT") { res.PiHpt = piT; res.WTurbHpt = wDem; }
            else if (name == "IPT") { res.PiIpt = piT; res.WTurbIpt = wDem; }
            else { res.PiLpt = piT; res.WTurbLpt = wDem; }

            tCur = tNext;
            pCur = pCur / Math.Max(piT, 1e-9);
        }
    }
}