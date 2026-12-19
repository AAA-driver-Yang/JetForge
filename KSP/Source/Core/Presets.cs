using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>
    /// 真实发动机预设：让玩家不用从空白页开始。
    ///
    /// 公开额定值和模型标定参数见 HANDOFF.md 第 10 版。进气口径为等效捕获直径。
    /// RealSfc 为 NaN 表示缺少同工况参考值。
    /// </summary>
    public class PresetInfo
    {
        public string Key;
        public string Label;
        /// <summary>一句话说明这台机器的来路与已知偏差。</summary>
        public string Note;

        public double RealOpr;
        public double RealThrustKN;
        public double RealMdot;
        /// <summary>kg/(N·h)。手册常给 lb/(lbf·h)，换算系数 0.10197162。</summary>
        public double RealSfc;
        public double RealDryKg;

        internal EngineDesignData Base;
    }

    public static class Presets
    {
        /// <summary>lb/(lbf·h) → kg/(N·h)</summary>
        private const double SfcLbToSI = 0.10197162;

        private static List<PresetInfo> _all;
        private static Lang _language;

        public static IList<PresetInfo> All
        {
            get
            {
                if (_all == null || _language != Loc.Current)
                {
                    _language = Loc.Current;
                    _all = BuildTable();
                }
                return _all;
            }
        }

        public static PresetInfo Get(string key)
        {
            IList<PresetInfo> all = All;
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Key, key, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        /// <summary>造一台可用的设计（每次都是新对象，进气口径已标定到真机流量）。</summary>
        public static EngineDesignData Build(string key)
        {
            PresetInfo p = Get(key);
            if (p == null) return null;
            // Fixed geometry keeps loading deterministic and preserves fan diameter.
            EngineDesignData d = p.Base.Clone();
            return d;
        }

        /// <summary>
        /// 把压气机叶尖直径缩到喘振裕度够用。
        ///
        /// φ = V_ax / U。U 被"叶尖马赫上限"锁死，改直径不会改 U（转速跟着变），
        /// 而通流面积 ∝ D²，所以**缩小直径只会把轴向速度抬上去，压比不动、只有 φ 动**。
        /// 这与"改涡轮叶尖直径不改变涡轮能力"是同一把锁的两面。
        ///
        /// 判据直接用 Criteria 本身，不另写一套阈值：预设能被判据放行，
        /// 就必须和判据算出同一个 φ（两套公式迟早对不上）。
        /// </summary>
        public static void FitSurge(EngineDesignData d, int passes = 24)
        {
            if (d == null) return;
            for (int i = 0; i < passes; i++)
            {
                CycleResult r = Cycle.SolveDesignPoint(d);
                if (!r.Ok) return;
                CheckReport rep = Criteria.Evaluate(d, Criteria.ViewOf(r), d.Tech, Gas.P0, 0.0);
                string bad = null;
                for (int k = 0; k < rep.Findings.Count; k++)
                {
                    Finding f = rep.Findings[k];
                    if (f == null || f.LevelValue != Level.Fail) continue;
                    // 认"喘振裕度为负"这件事本身，不去认它那句话。
                    // 这里以前写的是 `f.Message.Contains("已进失速区")`——中文界面下能过，
                    // 切成英文就一条也匹配不上，于是预设的叶尖直径永远不缩：
                    // **同一台预设发动机，换个界面语言会有两组几何**。
                    // 键与数值是稳定量，文案不是。
                    if (f.Key != null && f.Key.EndsWith(".surge", StringComparison.Ordinal) && f.Value < 0.0)
                    { bad = f.Key; break; }
                }
                if (bad == null) return;
                if (bad.StartsWith("HPC")) d.Hpc.TipDiameter *= 0.93;
                else if (bad.StartsWith("LPC")) d.Lpc.TipDiameter *= 0.93;
                else if (bad.StartsWith("Fan")) d.Fan.Diameter *= 0.93;
                else return;
            }
        }

        /// <summary>
        /// 二分压气机 psi：让设计点总压比落到真机值。这跟阶段一 Python 的 `fit_psi`
        /// 是同一件事——真机手册给的是总压比，不是"每级负荷系数"，所以只能反着解。
        /// </summary>
        public static void FitPsi(EngineDesignData d, double targetOpr)
        {
            if (d == null || targetOpr <= 1.0) return;
            double lo = 0.15, hi = 1.60;
            for (int i = 0; i < 22; i++)
            {
                double mid = 0.5 * (lo + hi);
                d.Lpc.PsiScale = mid;
                d.Hpc.PsiScale = mid;
                CycleResult r = Cycle.SolveDesignPoint(d);
                if (!r.Ok || r.Opr <= 0.0) { hi = mid; continue; }
                if (r.Opr < targetOpr) lo = mid; else hi = mid;
            }
            double psi = 0.5 * (lo + hi);
            d.Lpc.PsiScale = psi;
            d.Hpc.PsiScale = psi;
        }

        /// <summary>
        /// 按目标流量反解进气口径。流量大致 ∝ 迎风面积，所以每次按 sqrt(比值) 缩，
        /// 迭代三次就够（面积与流量之间有个风扇轮毂比带来的非线性，一次缩不准）。
        /// </summary>
        public static void FitInlet(EngineDesignData d, double targetMdot)
        {
            if (d == null || targetMdot <= 0.0) return;
            for (int i = 0; i < 3; i++)
            {
                CycleResult r = Cycle.SolveDesignPoint(d);
                if (!r.Ok || r.MdotAir <= 1e-6) return;
                double k = Math.Sqrt(targetMdot / r.MdotAir);
                if (Math.Abs(k - 1.0) < 0.002) return;
                d.InletDiameter *= k;
                if (d.HasFan) d.Fan.Diameter *= k;
                if (d.CoreInletDiameter > 0.0) d.CoreInletDiameter *= k;
            }
        }

        private static List<PresetInfo> BuildTable()
        {
            List<PresetInfo> list = new List<PresetInfo>();

            // ---- J79：单转子涡喷，17 级压气机 + 3 级涡轮，1955 ----
            EngineDesignData j79 = new EngineDesignData();
            j79.DesignName = "J79-GE-17";
            j79.Kind = EngineKind.Turbojet;
            j79.TechName = "1960s";
            j79.InletDiameter = .7379; j79.Length = 5.30; j79.LengthAuto = false;
            // 真机外径 0.99 m（39 in），长 5.30 m → L/D 5.35。进气口径反解出来只有 0.74 m，
            // 那按流量算的等效捕获面积，不是拿尺子能量到的数。
            j79.NacelleDiameter = 0.99;
            j79.Lpc.Stages = 0;
            j79.Hpc = new CompressorSpec { Name = "HPC", Stages = 17, TipDiameter = 0.76, PsiScale = 0.662, VigvClosure = .30, Shaft = 1 };
            j79.Hpt = new TurbineSpec { Name = "HPT", Stages = 3, TipDiameter = 0.70, Shaft = 1 };
            j79.Lpt = new TurbineSpec { Name = "LPT", Stages = 0, Shaft = 1 };
            j79.Ipt = new TurbineSpec { Name = "IPT", Stages = 0, Shaft = 1 };
            j79.Burner.ExitTemp = 1290.0;
            // J79 是罐环（can-annular）8 罐，不是环形——原来四台预设全写成 Annular，
            // 那是把"省事"写成了"数据"。罐式的压损与出口不均匀度都比环形大，这是它的真实短板。
            j79.Burner.Kind = BurnerKind.Cannular;
            j79.Burner.CanCount = 8;
            j79.Burner.LinerLd = 2.4;
            j79.Afterburner.Enabled = false;  // 预设按"干态额定"标定：开了加力设计点会按加力温度重算，真机那 79 kN 是加力额定
            j79.Afterburner.ExitTemp = 1900.0;
            j79.ShaftCount = 1;
            j79.OverrideBpr = 0.0;
            list.Add(new PresetInfo
            {
                Key = "J79",
                Label = Loc.T("J79-GE-17 · 单转子涡喷，17 级压气机。", "J79-GE-17 · Single-spool turbojet with a 17-stage compressor."),
                Note = Loc.T("军用推力 52.95 kN。加力需在排气页启用。", "Military thrust 52.95 kN. Enable afterburning under Exhaust."),
                RealOpr = 13.5, RealThrustKN = 52.95, RealMdot = 77.0,
                RealSfc = 0.84 * SfcLbToSI, RealDryKg = 1750.0,
                Base = j79
            });

            // ---- J57 / JT3C：双转子涡喷，9 级低压 + 7 级高压 ----
            EngineDesignData j57 = new EngineDesignData();
            j57.DesignName = "JT3C-7";
            j57.Kind = EngineKind.Turbojet;
            j57.TechName = "1960s";
            j57.InletDiameter = .764; j57.Length = 3.475; j57.LengthAuto = false;
            j57.NacelleDiameter = .988;   // 41.6 in
            j57.Lpc = new CompressorSpec { Name = "LPC", Stages = 9, TipDiameter = 0.90, PsiScale = 0.7346, Shaft = 1 };
            j57.Hpc = new CompressorSpec { Name = "HPC", Stages = 7, TipDiameter = 0.6696, PsiScale = 0.7346, Shaft = 2 };
            j57.Hpt = new TurbineSpec { Name = "HPT", Stages = 1, TipDiameter = 0.68, Shaft = 2 };
            j57.Lpt = new TurbineSpec { Name = "LPT", Stages = 2, TipDiameter = 0.78, Shaft = 1 };
            j57.Ipt = new TurbineSpec { Name = "IPT", Stages = 0, Shaft = 2 };
            j57.Burner.ExitTemp = 1250.0;
            j57.Burner.Kind = BurnerKind.Cannular;   // J57 也是 8 罐罐环，不是环形
            j57.Burner.CanCount = 8;
            j57.Burner.LinerLd = 2.6;
            j57.Afterburner.Enabled = false;
            j57.Afterburner.ExitTemp = 1900.0;
            j57.ShaftCount = 2;
            j57.OverrideBpr = 0.0;
            list.Add(new PresetInfo
            {
                Key = "J57",
                Label = Loc.T("JT3C-7 · 双转子涡喷。", "JT3C-7 · Twin-spool turbojet."),
                Note = Loc.T("按民用型海平面起飞推力 53.38 kN 标定。", "Civil variant rated at 53.38 kN for sea-level takeoff."),
                RealOpr = 13.0, RealThrustKN = 53.38, RealMdot = 82.55,
                RealSfc = 0.785 * SfcLbToSI, RealDryKg = 1585.3,
                Base = j57
            });

            // ---- J85：小推力单转子，9 级压气机 ----
            EngineDesignData j85 = new EngineDesignData();
            j85.DesignName = "J85-GE-13";
            j85.Kind = EngineKind.Turbojet;
            j85.TechName = "1960s";
            j85.InletDiameter = .376; j85.Length = 2.9; j85.LengthAuto = false;
            j85.NacelleDiameter = 0.45;   // 17.7 in，L/D 6.4（本机最细长的一台，真实如此）
            j85.Lpc.Stages = 0;
            j85.Hpc = new CompressorSpec { Name = "HPC", Stages = 8, TipDiameter = 0.400, PsiScale = 0.9835, Shaft = 1 };
            j85.Hpt = new TurbineSpec { Name = "HPT", Stages = 2, TipDiameter = 0.375, Shaft = 1 };
            j85.Lpt = new TurbineSpec { Name = "LPT", Stages = 0, Shaft = 1 };
            j85.Ipt = new TurbineSpec { Name = "IPT", Stages = 0, Shaft = 1 };
            j85.Burner.ExitTemp = 1140.0;
            j85.Burner.Kind = BurnerKind.Annular;    // J85 是环形，短火焰筒
            j85.Burner.CanCount = 0;
            j85.Burner.LinerLd = 1.9;
            j85.Afterburner.Enabled = false;
            j85.Afterburner.ExitTemp = 1900.0;
            j85.ShaftCount = 1;
            j85.OverrideBpr = 0.0;
            list.Add(new PresetInfo
            {
                Key = "J85",
                Label = Loc.T("J85-GE-13 · 单转子涡喷，8 级压气机。", "J85-GE-13 · Single-spool turbojet with an 8-stage compressor."),
                Note = Loc.T("军用推力 12.1 kN，参考流量 20 kg/s。", "Military thrust 12.1 kN at 20 kg/s."),
                RealOpr = 7.0, RealThrustKN = 12.1, RealMdot = 20.0,
                RealSfc = 1.24 * SfcLbToSI, RealDryKg = 310.0,
                Base = j85
            });

            // ---- RD-33：双转子低涵道比涡扇（米格-29）----
            EngineDesignData rd33 = new EngineDesignData();
            rd33.DesignName = "RD-33";
            rd33.Kind = EngineKind.Turbofan;
            rd33.TechName = "1970s";
            rd33.InletDiameter = .9368; rd33.Length = 4.23; rd33.LengthAuto = false;
            rd33.NacelleDiameter = 1.04;   // 真机最大外径，L/D 4.07
            rd33.Fan = new FanSpec { Diameter = 0.731, Stages = 4, HubTipRatio = 0.40, Shaft = 1 };
            rd33.Lpc.Stages = 0;
            rd33.Hpc = new CompressorSpec { Name = "HPC", Stages = 9, TipDiameter = 0.558, PsiScale = 0.8906, Shaft = 2 };
            rd33.Hpt = new TurbineSpec { Name = "HPT", Stages = 1, TipDiameter = 0.58, PsiScale = 1.25, Shaft = 2 };
            rd33.Lpt = new TurbineSpec { Name = "LPT", Stages = 2, TipDiameter = 0.62, Shaft = 1 };
            rd33.Ipt = new TurbineSpec { Name = "IPT", Stages = 0, Shaft = 2 };
            rd33.Burner.ExitTemp = 1600.0;
            rd33.Burner.Kind = BurnerKind.Annular;   // RD-33 是环形，长径比偏短
            rd33.Burner.CanCount = 0;
            rd33.Burner.LinerLd = 2.0;
            rd33.Afterburner.Enabled = false;
            rd33.Afterburner.ExitTemp = 1900.0;
            rd33.Afterburner.FuelRatio = 0.022;
            rd33.ShaftCount = 2;
            rd33.OverrideBpr = 0.49;
            rd33.Nozzle = NozzleKind.ConvergingDiverging;
            list.Add(new PresetInfo
            {
                Key = "RD-33",
                Label = Loc.T("RD-33 · 双转子低涵道比涡扇。", "RD-33 · Twin-spool low-bypass turbofan."),
                Note = Loc.T("参考军用推力 49.43 kN，模型采用等效涡轮。", "Military reference 49.43 kN with an equivalent turbine model."),
                RealOpr = 21.0, RealThrustKN = 49.43, RealMdot = 75.5,
                RealSfc = 0.735 * SfcLbToSI, RealDryKg = 1055.0,
                Base = rd33
            });

            // ---- PW1127G-JM ：齿轮传动涡扇（GTF） ----
            // 这台预设存在的意义不是"再抄一台真机"，是**把齿轮减速这条路走通**：
            // 风扇 Ø2.06 m 只有 18 片宽弦叶片、单级、叶尖速度压到 ~300 m/s，
            // 低压涡轮却按 9000 rpm 转——两个转速差 3 倍，全靠齿轮箱。
            // 注意齿轮比会同时抬高齿轮箱重量（百公斤级）与轴上的等效惯量（×比值²），
            // 所以它不是"免费的推力增益"：加速会变慢，这也是真 GTF 的特点。
            EngineDesignData gtf = new EngineDesignData();
            gtf.DesignName = "PW1127G-JM";
            gtf.Kind = EngineKind.Turbofan;
            gtf.TechName = "2010s";
            gtf.InletDiameter = 1.0; gtf.Length = 3.85; gtf.LengthAuto = false;   // PW1100G 全长约 3.85 m
            gtf.NacelleDiameter = 2.15;                  // 短舱最大外径（风扇 2.06 m + 包容机匣）
            gtf.Fan = new FanSpec
            {
                Diameter = 2.05, Stages = 1, HubTipRatio = 0.30, BladeCount = 18,
                // 静态等效风扇压比，按推力与流量联合标定。
                PressureRatio = 1.18,
                Shaft = 1, GearRatio = 3.0, GearEta = 0.995
            };
            gtf.Lpc = new CompressorSpec { Name = "LPC", Stages = 3, TipDiameter = 0.66, PsiScale = 1.0462, VigvClosure = .55, Shaft = 1 };
            gtf.Hpc = new CompressorSpec { Name = "HPC", Stages = 8, TipDiameter = 0.52, PsiScale = 1.0462, VigvClosure = .14, Shaft = 2 };
            gtf.Hpt = new TurbineSpec { Name = "HPT", Stages = 2, TipDiameter = 0.52, Shaft = 2 };
            gtf.Lpt = new TurbineSpec { Name = "LPT", Stages = 3, PsiScale = 1.5, TipDiameter = 0.66, Shaft = 1 };
            gtf.Ipt = new TurbineSpec { Name = "IPT", Stages = 0, Shaft = 2 };
            gtf.Burner.ExitTemp = 1800.0;
            gtf.Burner.Kind = BurnerKind.Annular;
            gtf.Burner.CanCount = 0;
            gtf.Burner.LinerLd = 1.6;
            gtf.Afterburner.Enabled = false;
            gtf.ShaftCount = 2;
            gtf.OverrideBpr = 12.5;
            gtf.Nozzle = NozzleKind.Converging;
            list.Add(new PresetInfo
            {
                Key = "GTF1100",
                Label = Loc.T("PW1127G-JM 齿轮传动涡扇。", "PW1127G-JM geared turbofan."),
                Note = Loc.T("海平面起飞推力 120.4 kN，涵道比 12.5，压比与流量为估计值。", "Sea-level takeoff 120.4 kN, bypass ratio 12.5. Pressure ratio and airflow are estimates."),
                RealOpr = 35.0, RealThrustKN = 120.4, RealMdot = 594.3,
                RealSfc = double.NaN, RealDryKg = 2858.0,
                Base = gtf
            });

            return list;
        }
    }
}