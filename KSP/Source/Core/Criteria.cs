using System;
using System.Collections.Generic;
using System.Linq;

namespace JetForge.Core
{
    public static class Level
    {
        public const string Ok = "OK";
        public const string Warn = "WARN";
        public const string Fail = "FAIL";
        public static int Rank(string s)
        {
            if (s == Fail) return 2;
            if (s == Warn) return 1;
            return 0;
        }
    }

    public class Finding
    {
        public string Key;
        public string LevelValue = JetForge.Core.Level.Ok;
        public string Message = "";
        public double Value;
        public double Limit;
        public string Unit = "";
        public string Part = "";

        public Finding() { }

        public Finding(string key, string lvl, string msg,
                       double value = 0.0, double limit = 0.0, string unit = "", string part = "")
        {
            Key = key; LevelValue = lvl; Message = msg;
            Value = value; Limit = limit; Unit = unit; Part = part;
        }

        /// <summary>剩余裕度（相对限值，正数=还有余地）。</summary>
        public double MarginFrac
        {
            get { return Math.Abs(Limit) > 1e-12 ? (Limit - Value) / Limit : 0.0; }
        }

        public string Line()
        {
            return string.Format("[{0}] {1}", LevelValue, Message);
        }
    }

    public class CheckReport
    {
        public List<Finding> Findings = new List<Finding>();

        public void Add(Finding f) { Findings.Add(f); }
        public void AddRange(IEnumerable<Finding> fs) { Findings.AddRange(fs); }

        public string Worst
        {
            get
            {
                string w = JetForge.Core.Level.Ok;
                foreach (Finding f in Findings)
                    if (JetForge.Core.Level.Rank(f.LevelValue) > JetForge.Core.Level.Rank(w))
                        w = f.LevelValue;
                return w;
            }
        }

        public bool Ok { get { return Worst != JetForge.Core.Level.Fail; } }

        public List<Finding> Fails
        {
            get { return Findings.Where(f => f.LevelValue == JetForge.Core.Level.Fail).ToList(); }
        }

        public List<Finding> Warns
        {
            get { return Findings.Where(f => f.LevelValue == JetForge.Core.Level.Warn).ToList(); }
        }

        public List<string> Lines(bool showOk = true)
        {
            List<string> o = new List<string>();
            foreach (Finding f in Findings)
                if (showOk || f.LevelValue != JetForge.Core.Level.Ok) o.Add(f.Line());
            return o;
        }
    }

    /// <summary>求解结果的扁平视图：判据模块只认这个，不关心结果是什么类型。</summary>
    public class ResultView
    {
        public Dictionary<string, double> Num = new Dictionary<string, double>();
        public Dictionary<int, double> Npct = new Dictionary<int, double>();
        public List<string> Errors = new List<string>();
        public List<string> Warnings = new List<string>();
        public List<StageRow> Stages = new List<StageRow>();
        public bool Ok = true;
        public bool HasTurbineSplit;
        public int FanShaft;

        public double Get(string k) { double v; return Num.TryGetValue(k, out v) ? v : 0.0; }
        public void Set(string k, double v) { Num[k] = v; }
    }

    /// <summary>
    /// 设计可行性判据。这里不重复求解器的功平衡，只回答"这个设计能不能造、能不能飞"：
    /// 叶尖速度、超转、喘振裕度、材料温度、熄火边界、喷管压比、轴平衡。
    ///
    /// 诚实声明：喘振裕度用的是流量系数 φ 与失速 φ 的比值做代理指标，
    /// 不是真正的压气机特性线。它能排相对好坏、能抓"流道开得太窄/太宽"，
    /// 但不要拿它当"裕度 18%"这种绝对数字去写论文。
    /// </summary>
    public static class Criteria
    {
        public static double AxialVelocity(double mdot, double t, double p,
                                           double tipDiameter, double hubTipRatio)
        {
            double area = Math.PI / 4.0 * tipDiameter * tipDiameter
                          * Math.Max(1.0 - hubTipRatio * hubTipRatio, 1e-6);
            if (area <= 0.0 || mdot <= 0.0) return 0.0;
            double rho = p / (Gas.R * Math.Max(t, 1.0));
            return mdot / Math.Max(rho * area, 1e-9);
        }

        public static double FlowCoefficient(double mdot, double t, double p,
                                             double tipDiameter, double hubTipRatio, double u)
        {
            if (u <= 0.0) return 0.0;
            return AxialVelocity(mdot, t, p, tipDiameter, hubTipRatio) / u;
        }

        /// <summary>一片转子的转速/叶尖速度/喘振裕度。kind: comp / fan / turb</summary>
        public static List<Finding> CheckRotor(string name, double mdot, double t, double p,
                                               double tipDiameter, double hubTipRatio, double u,
                                               double nPct, TechLevel tech, string kind = "comp")
        {
            List<Finding> o = new List<Finding>();
            if (u <= 0.0 || tipDiameter <= 0.0) return o;

            double mTip = u / Gas.SoundSpeed(t);
            double mLim = kind == "fan" ? tech.MaxTipMachFan
                        : kind == "turb" ? tech.MaxTipMachTurb : tech.MaxTipMachComp;
            // 判据用叶尖**线速度**而非当地马赫：设计转速是按海平面声速定的，
            // 11 km 声速掉到 295 m/s，同一个 U 的当地马赫自然涨到 1.4——那是真实的，
            // 不是设计缺陷。用当地马赫比限值只会在高空刷出一片假报警。
            double uLim = mLim * Gas.SoundSpeed(OffDesign.T0Sl);
            string lvl = u > uLim * 1.10 ? Level.Fail : (u > uLim ? Level.Warn : Level.Ok);
            o.Add(new Finding(string.Format("{0}.tip_speed", name), lvl,
                string.Format("{0} 叶尖线速度 {1:F0} m/s（设计上限 {2:F0}，当地叶尖马赫 {3:F2}）",
                    name, u, uLim, mTip), u, uLim, "m/s", name));

            if (nPct > 0.0)
            {
                string l2 = nPct > tech.OverspeedLimit * 100.0 * 1.02 ? Level.Fail
                          : (nPct > tech.OverspeedLimit * 100.0 ? Level.Warn : Level.Ok);
                o.Add(new Finding(string.Format("{0}.overspeed", name), l2,
                    string.Format("{0} 转速 {1:F0}%（超转线 {2:F0}%）", name, nPct, tech.OverspeedLimit * 100.0),
                    nPct, tech.OverspeedLimit * 100.0, "%", name));
            }

            if (kind == "turb") return o;

            double phi = FlowCoefficient(mdot, t, p, tipDiameter, hubTipRatio, u);
            double phiStall = kind == "fan" ? tech.StallPhiFan : tech.StallPhi;
            double sm = phi / phiStall - 1.0;
            double need = tech.SurgeMarginReq;
            string lvl3, note;
            if (sm < 0.0) { lvl3 = Level.Fail; note = "已进失速区"; }
            else if (sm < need) { lvl3 = Level.Warn; note = "裕度不足"; }
            else { lvl3 = Level.Ok; note = ""; }
            o.Add(new Finding(string.Format("{0}.surge", name), lvl3,
                string.Format("{0} 喘振裕度 {1:+0;-0}%（φ={2:F2}，失速 φ≈{3:F2}，要求 ≥{4:F0}%）{5}",
                    name, sm * 100.0, phi, phiStall, need * 100.0, note),
                sm * 100.0, need * 100.0, "%", name));

            // 反向也查：φ 过大说明流道相对流量太富，轴向速度高、相对马赫高、攻角偏负
            double phiHi = kind == "fan" ? tech.PhiHighFan : tech.PhiHighComp;
            if (phi > phiHi)
            {
                double mAx = AxialVelocity(mdot, t, p, tipDiameter, hubTipRatio) / Gas.SoundSpeed(t);
                o.Add(new Finding(string.Format("{0}.phi_high", name), Level.Warn,
                    string.Format("{0} 流量系数 φ={1:F2} 偏大（常见 {2:F2}~{3:F2}），轴向马赫 {4:F2}：流道对这个流量偏窄",
                        name, phi, phiStall, phiHi, mAx),
                    phi, phiHi, "-", name));
            }
            return o;
        }

        public static List<Finding> CheckTemperatures(ResultView v, TechLevel tech)
        {
            List<Finding> o = new List<Finding>();
            double t3 = v.Get("T3"), t4 = v.Get("T4"), t5 = v.Get("T5"), t7 = v.Get("T7");

            if (t3 > 0.0)
            {
                string lvl = t3 > tech.T3Limit * 1.05 ? Level.Fail
                           : (t3 > tech.T3Limit ? Level.Warn : Level.Ok);
                o.Add(new Finding("T3", lvl,
                    string.Format("压气机出口 {0:F0} K（盘/叶片材料限 {1:F0} K）", t3, tech.T3Limit),
                    t3, tech.T3Limit, "K"));
            }
            if (t4 > 0.0)
            {
                double lim = tech.T4Limit;
                string lvl = t4 > lim * 1.02 ? Level.Fail : (t4 > lim ? Level.Warn : Level.Ok);
                o.Add(new Finding("T4", lvl,
                    string.Format("涡轮入口 {0:F0} K（上限 {1:F0} K）", t4, lim), t4, lim, "K"));
            }
            double egtLim = tech.EgtRatio * tech.T4Limit;
            if (t5 > 0.0)
            {
                string lvl = t5 > egtLim * 1.05 ? Level.Fail : (t5 > egtLim ? Level.Warn : Level.Ok);
                o.Add(new Finding("EGT", lvl,
                    string.Format("排气温度 {0:F0} K（上限 {1:F0} K）", t5, egtLim), t5, egtLim, "K"));
            }
            if (t7 > 0.0 && v.Get("far_ab") > 0.0)
            {
                double lim = Cycle.AbMaxTemp(tech);
                string lvl = t7 > lim * 1.02 ? Level.Fail : (t7 > lim ? Level.Warn : Level.Ok);
                o.Add(new Finding("T7", lvl,
                    string.Format("加力出口 {0:F0} K（上限 {1:F0} K）", t7, lim), t7, lim, "K"));
            }
            return o;
        }

        public static List<Finding> CheckCombustion(ResultView v, TechLevel tech)
        {
            List<Finding> o = new List<Finding>();
            double far = v.Get("far");
            if (far > 0.0)
            {
                if (far < tech.FarLbo)
                    o.Add(new Finding("LBO", Level.Fail,
                        string.Format("主燃油气比 {0:F4} 低于贫油熄火线 {1:F4}：会熄火", far, tech.FarLbo),
                        far, tech.FarLbo, "-"));
                else if (far > tech.FarRich)
                    o.Add(new Finding("rich", Level.Fail,
                        string.Format("主燃油气比 {0:F4} 超过富油线 {1:F4}：冒烟/熄火", far, tech.FarRich),
                        far, tech.FarRich, "-"));
                else
                    o.Add(new Finding("far", Level.Ok,
                        string.Format("主燃油气比 {0:F4}（熄火区间 {1:F4}~{2:F4}）", far, tech.FarLbo, tech.FarRich),
                        far, tech.FarRich, "-"));
            }
            return o;
        }

        public static List<Finding> CheckNozzle(ResultView v, EngineDesignData design, TechLevel tech)
        {
            List<Finding> o = new List<Finding>();
            double p0 = v.Get("p_amb"), p5 = v.Get("P5");
            if (p0 > 0.0 && p5 > 0.0)
            {
                double npr = p5 / p0;
                if (npr < 1.0)
                {
                    o.Add(new Finding("nozzle.reverse", Level.Fail,
                        string.Format("核心喷管压比 {0:F2} < 1：出口倒流", npr), npr, 1.0, "-"));
                }
                else
                {
                    double lim = design.Nozzle == NozzleKind.Converging ? tech.NozzleNprFixedMax : 1e9;
                    string lvl = npr > lim ? Level.Warn : Level.Ok;
                    string msg = string.Format("核心喷管压比 {0:F2}", npr);
                    if (lvl == Level.Warn)
                        msg += string.Format("（固定收敛喷管超过 {0:F0} 后欠膨胀损失明显，需要可变面积）", lim);
                    o.Add(new Finding("nozzle.npr", lvl, msg, npr, lim, "-"));
                }
            }
            return o;
        }

        public static List<Finding> CheckShafts(EngineDesignData design, ResultView v)
        {
            List<Finding> o = new List<Finding>();
            if (v.Num.Count == 0 && v.Stages.Count == 0) return o;
            if (!v.HasTurbineSplit)
            {
                o.Add(new Finding("shafts.skipped", Level.Ok,
                    "非设计点结果未给逐级功分量，轴平衡判据已跳过"));
                return o;
            }
            HashSet<int> shafts = new HashSet<int>();
            if (design.HasFan) shafts.Add(design.Fan.Shaft);
            if (design.Lpc.Stages > 0) shafts.Add(design.Lpc.Shaft);
            if (design.Hpc.Stages > 0) shafts.Add(design.Hpc.Shaft);
            if (design.Hpt.Stages > 0) shafts.Add(design.Hpt.Shaft);
            if (design.Ipt.Stages > 0) shafts.Add(design.Ipt.Shaft);
            if (design.Lpt.Stages > 0) shafts.Add(design.Lpt.Shaft);

            foreach (int s in shafts.OrderBy(x => x))
            {
                double need = 0.0, have = 0.0;
                if (design.HasFan && design.Fan.Shaft == s) need += v.Get("W_fan");
                if (design.Lpc.Stages > 0 && design.Lpc.Shaft == s) need += Share(design, v, "lpc");
                if (design.Hpc.Stages > 0 && design.Hpc.Shaft == s) need += Share(design, v, "hpc");
                if (design.Hpt.Stages > 0 && design.Hpt.Shaft == s) have += v.Get("W_turb_hpt");
                if (design.Ipt.Stages > 0 && design.Ipt.Shaft == s) have += v.Get("W_turb_ipt");
                if (design.Lpt.Stages > 0 && design.Lpt.Shaft == s) have += v.Get("W_turb_lpt");
                if (need > 1.0 || have > 1.0)
                {
                    string lvl = have >= need * 0.98 ? Level.Ok : Level.Fail;
                    o.Add(new Finding(string.Format("shaft{0}.balance", s), lvl,
                        string.Format("轴 {0}：涡轮 {1:F2} MW vs 负载 {2:F2} MW", s, have / 1e6, need / 1e6),
                        have / 1e6, need / 1e6, "MW"));
                }
            }
            return o;
        }

        /// <summary>
        /// 换算转速 N/√θ 判据。压气机特性线横轴是换算转速，物理 100% 在高原就是超标。
        /// **θ 用哪个温度很要紧**：风扇用进口总温 T1，核心用风扇加热后的 T2。
        /// 拿静温算会把 11 km 的换算转速虚报成 115%，凭空刷出 FAIL。
        /// </summary>
        public static List<Finding> CheckCorrectedSpeed(ResultView v, TechLevel tech)
        {
            List<Finding> o = new List<Finding>();
            double tIn = v.Get("T1"), tCore = v.Get("T2");
            if (tIn <= 0.0) return o;
            if (tCore <= 0.0) tCore = tIn;
            double thFan = tIn / OffDesign.T0Sl;
            double thCore = tCore / OffDesign.T0Sl;
            if (thFan <= 0.05) return o;

            double lim = tech.OverspeedLimit * 100.0;
            List<KeyValuePair<string, double>> pairs = new List<KeyValuePair<string, double>>();
            if (v.Npct.Count > 0)
            {
                // 轴号不是 N 号：双轴机风扇在 1 轴 → N1，另一根叫 N2（不是 N3）
                List<int> ordered = new List<int>();
                if (v.Npct.ContainsKey(v.FanShaft)) ordered.Add(v.FanShaft);
                ordered.AddRange(v.Npct.Keys.Where(k => k != v.FanShaft).OrderBy(k => k));
                for (int i = 0; i < ordered.Count; i++)
                    pairs.Add(new KeyValuePair<string, double>("N" + (i + 1), v.Npct[ordered[i]]));
            }
            else
            {
                pairs.Add(new KeyValuePair<string, double>("N1", v.Get("n1_pct")));
                pairs.Add(new KeyValuePair<string, double>("N2", v.Get("n2_pct")));
            }

            for (int i = 0; i < pairs.Count; i++)
            {
                double n = pairs[i].Value;
                if (n <= 0.0) continue;
                double theta = i == 0 ? thFan : thCore;
                double ncor = n / Math.Sqrt(theta);
                string lvl = ncor > lim * 1.05 ? Level.Fail : (ncor > lim ? Level.Warn : Level.Ok);
                string msg = string.Format("{0} {1:F0}% 物理转速 → 换算 {2:F0}%（θ={3:F3}，上限 {4:F0}%）",
                    pairs[i].Key, n, ncor, theta, lim);
                if (lvl != Level.Ok) msg += "：超出压气机特性线，流量与压比都可能是高估";
                o.Add(new Finding(string.Format("{0}.ncor", pairs[i].Key), lvl, msg, ncor, lim, "%", pairs[i].Key));
            }
            return o;
        }

        /// <summary>
        /// 把压气机功分到 LPC/HPC。有分量用分量——按级数平均分是错的：
        /// 逐级温升沿流路递增，LPC 实际功占比远低于级数占比
        /// （Demo 2-spool：LPC 2/10 级却只占 36/291 K ≈ 12%）。
        /// </summary>
        public static double Share(EngineDesignData design, ResultView v, string which)
        {
            double wl = v.Get("W_lpc"), wh = v.Get("W_hpc");
            if (wl > 0.0 || wh > 0.0) return which == "lpc" ? wl : wh;
            int nl = Math.Max(design.Lpc.Stages, 0), nh = Math.Max(design.Hpc.Stages, 0);
            int tot = nl + nh;
            if (tot == 0) return 0.0;
            return v.Get("W_comp") * ((which == "lpc" ? nl : nh) / (double)tot);
        }

        public static ResultView ViewOf(CycleResult r)
        {
            ResultView v = new ResultView
            {
                Ok = r.Ok, HasTurbineSplit = true, Stages = r.Stages
            };
            v.Errors.AddRange(r.Errors);
            v.Warnings.AddRange(r.Warnings);
            v.Set("mdot_air", r.MdotAir); v.Set("mdot_core", r.MdotCore);
            v.Set("bpr", r.Bpr); v.Set("opr", r.Opr); v.Set("fpr", r.Fpr);
            v.Set("T1", r.T1); v.Set("T2", r.T2); v.Set("T3", r.T3);
            v.Set("T4", r.T4); v.Set("T5", r.T5); v.Set("T7", r.T7);
            v.Set("P3", r.P3); v.Set("P5", r.P5);
            v.Set("far", r.Far); v.Set("far_ab", r.FarAb);
            v.Set("thrust", r.Thrust); v.Set("thrust_gross", r.Thrust);
            v.Set("sfc", r.Sfc); v.Set("fuel_flow", r.FuelFlow);
            v.Set("W_comp", r.WComp); v.Set("W_lpc", r.WLpc); v.Set("W_hpc", r.WHpc);
            v.Set("W_fan", r.WFan);
            v.Set("W_turb_hpt", r.WTurbHpt); v.Set("W_turb_ipt", r.WTurbIpt); v.Set("W_turb_lpt", r.WTurbLpt);
            foreach (KeyValuePair<int, double> kv in r.Rpm) v.Npct[kv.Key] = 100.0;
            double n1 = 100.0, n2 = 100.0;
            if (r.Spool != null)
            {
                double x;
                if (r.Spool.TryGetValue("N1", out x)) n1 = x;
                if (r.Spool.TryGetValue("N2", out x)) n2 = x;
            }
            v.Set("n1_pct", n1); v.Set("n2_pct", n2);
            v.Set("self_sustaining", r.SelfSustaining ? 1.0 : 0.0);
            v.Set("hpc_surge", r.HpcSurgeMargin); v.Set("lpc_surge", r.LpcSurgeMargin);
            v.Set("hpc_surge_risk", r.HpcSurgeRisk ? 1.0 : 0.0);
            v.Set("lpc_surge_risk", r.LpcSurgeRisk ? 1.0 : 0.0);
            v.Set("hpc_choke", r.HpcChokeMargin); v.Set("lpc_choke", r.LpcChokeMargin);
            v.Set("hpc_choked", r.HpcChoked ? 1.0 : 0.0);
            v.Set("lpc_choked", r.LpcChoked ? 1.0 : 0.0);
            return v;
        }

        public static ResultView ViewOf(OffDesignResult r, int fanShaft)
        {
            ResultView v = new ResultView
            {
                Ok = r.Ok, HasTurbineSplit = false, FanShaft = fanShaft
            };
            v.Errors.AddRange(r.Errors);
            v.Warnings.AddRange(r.Warnings);
            v.Set("mdot_air", r.MdotAir); v.Set("mdot_core", r.MdotCore);
            v.Set("bpr", r.Bpr); v.Set("opr", r.Opr); v.Set("fpr", r.Fpr);
            v.Set("T1", r.T1); v.Set("T2", r.T2); v.Set("T3", r.T3);
            v.Set("T4", r.T4); v.Set("T5", r.T5); v.Set("T7", r.T7);
            v.Set("P3", r.P3); v.Set("P5", r.P5);
            v.Set("far", r.Far); v.Set("far_ab", r.FarAb);
            // 净推力优先：总推力扣完冲压阻力才是飞起来那份
            v.Set("thrust_gross", r.Thrust);
            v.Set("thrust", r.NetThrust != 0.0 ? r.NetThrust : r.Thrust);
            v.Set("sfc", r.Sfc); v.Set("fuel_flow", r.FuelFlow);
            v.Set("W_comp", r.WComp); v.Set("W_fan", r.WFan);
            v.Set("n1_pct", r.N1Pct); v.Set("n2_pct", r.N2Pct);
            v.Set("alt", r.Alt); v.Set("mach", r.Mach);
            v.Set("throttle", r.Throttle);
            v.Set("self_sustaining", r.SelfSustaining ? 1.0 : 0.0);
            v.Set("windmill", r.Windmill ? 1.0 : 0.0);
            v.Set("nozzle_backpressure", r.NozzleBackPressure ? 1.0 : 0.0);
            v.Set("nozzle_capped", r.NozzleCapped ? 1.0 : 0.0);
            v.Set("nozzle_separated", r.NozzleSeparated ? 1.0 : 0.0);
            v.Set("nozzle_arearatio", r.NozzleAreaRatio);
            v.Set("nozzle_mache", r.NozzleMachE);
            v.Set("w_hpt", r.WHpt); v.Set("w_ipt", r.WIpt); v.Set("w_lpt", r.WLpt);
            v.Set("cap_hpt", r.CapHpt); v.Set("cap_ipt", r.CapIpt); v.Set("cap_lpt", r.CapLpt);
            v.Set("spool_limit", r.LimitSpool);
            return v;
        }

        /// <summary>
        /// 多轴功平衡：每根轴上的涡轮要能挤出该轴上压气机吃的功。
        /// 三轴机的 IPT 是独立的一条流路，最容易在这里露馅——
        /// IPT 级数不够时，中压压气机在中低转速下就带不动了。
        /// </summary>
        public static List<Finding> CheckSpoolBalance(EngineDesignData d, ResultView v)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;
            if (!v.Num.ContainsKey("w_hpt")) return o;

            string[] names = { "HPT", "IPT", "LPT" };
            string[] wKeys = { "w_hpt", "w_ipt", "w_lpt" };
            string[] cKeys = { "cap_hpt", "cap_ipt", "cap_lpt" };
            int[] shafts = { d.Hpt.Shaft, d.Ipt.Shaft, d.Lpt.Shaft };
            int[] stages = { d.Hpt.Stages, d.Ipt.Stages, d.Lpt.Stages };

            for (int i = 0; i < 3; i++)
            {
                if (stages[i] <= 0) continue;
                double w = v.Get(wKeys[i]);
                double cap = v.Get(cKeys[i]);
                if (cap <= 1.0 || w <= 1.0) continue;
                double load = w / cap;
                Finding f = new Finding("shaft." + names[i].ToLowerInvariant(),
                    load > 1.01 ? Level.Warn : Level.Ok,
                    string.Format("{0}（轴 {1}）需 {2:F2} MW / 可提供 {3:F2} MW（负荷 {4:P0}）",
                        names[i], shafts[i], w / 1e6, cap / 1e6, load),
                    load, 1.0, "", names[i]);
                o.Add(f);
            }

            int lim = (int)Math.Round(v.Get("spool_limit"));
            if (lim > 0)
            {
                o.Add(new Finding("shaft.limited", Level.Warn,
                    string.Format("轴 {0} 带不动自己那级的压气机：真实发动机会掉转，"
                                  + "本模型按共用转速比例算，这一点的读数偏乐观", lim),
                    lim, 0.0, "", "shaft"));
            }
            return o;
        }

        /// <summary>喷管与加力的匹配：加力会同时抬流量与总温，固定收敛喉道最先撑不住。</summary>
        public static List<Finding> CheckNozzleGeometry(EngineDesignData d, ResultView v)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;

            double farAb = v.Get("far_ab");
            bool abOn = d.Afterburner.Enabled || farAb > 1e-6;
            double ar = v.Get("nozzle_arearatio");
            double me = v.Get("nozzle_mache");

            if (d.Nozzle == NozzleKind.ConvergingDiverging)
            {
                if (v.Get("nozzle_separated") > 0.5)
                    o.Add(new Finding("nozzle.separated", Level.Warn,
                        string.Format("收扩喷管面积比 {0:F2} 在当前压比下过膨胀，喷流会在管内分离（真实表现为抖动与推力损失）", ar),
                        ar));
                else
                    o.Add(new Finding("nozzle.cd", Level.Ok,
                        string.Format("收扩喷管面积比 {0:F2}，出口马赫 {1:F2}", ar, me), ar));
            }

            if (v.Get("nozzle_backpressure") > 0.5)
                o.Add(new Finding("nozzle.backpressure", Level.Warn,
                    "固定收敛喷管喉道吃不下当前流量：真实加力推力会低于本模型读数", v.Get("mdot_core")));

            // 喷管容量进了求解器之后，症状从"憋住"变成"流量被压下来"。
            // 这比憋住更狠：同样的油门，推力反而比干态低——真机上这就是"加力配了固定喷口"的下场。
            //
            // 注意这里必须自己算一次加力工况：设计点本身是干态的，永远撞不上这个限制，
            // 只查 v 的话这条判据就是个摆设（本轮先写成查 v，差点又交一条永不通过的判据）。
            if (d.Afterburner.Enabled)
            {
                try
                {
                    double abFrac = 1.0;
                    OffDesignResult abr = OffDesign.Solve(d, d.DesignAlt, d.DesignMach, 1.0, abFrac);
                    if (abr != null && abr.Ok && abr.NozzleCapped)
                        o.Add(new Finding("nozzle.capacity", Level.Warn,
                            string.Format("满加力时排气喷管吃不下这么多流量（{0}）：求解器把进气量压到 {1:F1} kg/s 重解，这一点加力推力因此低于干态。真机靠液压把 A8 撑开 20~35%，固定收敛喷口做不到",
                                d.Nozzle == NozzleKind.Converging ? "固定收敛" : "可变面积",
                                abr.MdotAir),
                            abr.MdotAir));
                }
                // 探测豁免：满加力复算失败时宁可不给这一条判据，也不让整个判据面板崩掉；
                // 复算本身的失败已经在 OffDesign 的告警里说过一次了。
                catch (Exception) { /* 判据不该让窗口崩 */ }
            }

            if (abOn && d.Nozzle == NozzleKind.Converging && v.Get("nozzle_backpressure") < 0.5)
                o.Add(new Finding("nozzle.ab_fixed", Level.Warn,
                    "加力配固定收敛喷管：干态没问题，加力段推力被喉道上限压着，通常应改成可变面积或收扩"));

            o.AddRange(CheckVectoring(d));

            return o;
        }

        /// <summary>
        /// 控制系统：年代上做不做得出来，以及"无控却指望它自己别喘"。
        ///
        /// 这不是风格问题——无控的机器油门就是油量，猛推就是会喘、超温就是会烧，
        /// 玩家抱怨"这引擎不听话"的时候，往往就是设计里选了无控。
        /// </summary>
        public static List<Finding> CheckControl(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;

            ControlKind max = ControlSystem.Allowed(d.Tech);
            // 比的是"能力高低"不是枚举数值：Mechanical=3、Analog=4 是后加的成员，
            // 数值顺序（3 > 1）与能力顺序（机械 < 液压）不一致，直接比大小会把 1950s 的
            // 机械调速器判成"超出年代上限"。
            if (ControlSystem.Rank(d.Control) > ControlSystem.Rank(max))
            {
                o.Add(new Finding("control.era", Level.Warn, string.Format(
                    "{0} 造不出「{1}」，只能做「{2}」：设计里选高的也不会报错，运行时按年代上限生效",
                    d.TechName, ControlSystem.KindName(d.Control), ControlSystem.KindName(max))));
            }

            if (d.Control == ControlKind.None)
            {
                // 无控的机器只有一个闸：飞行员的手。
                o.Add(new Finding("control.none", Level.Ok,
                    "无控：油门直接给油，没有限温/限转/加速度限幅。猛推就喘、超温就烧，这是年代特征不是 bug"));
            }
            else if (d.Control == ControlKind.Mechanical)
            {
                o.Add(new Finding("control.mech", Level.Ok,
                    "纯机械调速器：离心配重压转速（98.5%），0.40/s 加速度限幅；没有热电偶反馈，所以不限温——超温只反映在涡轮寿命上"));
            }
            else if (d.Control == ControlKind.Hydro)
            {
                if (d.Afterburner != null && d.Afterburner.Enabled && !d.Afterburner.AutoLight)
                    o.Add(new Finding("control.hydro_ab", Level.Warn,
                        "机械液压 + 手动加力：液压系统不认加力段的温度，靠飞行员记着别在低空长时间开加力"));
                o.Add(new Finding("control.hydro", Level.Ok,
                    "机械液压：有限温、限转与 0.90/s 的加速度限幅；不认识喘振裕度，猛推仍会喘"));
            }
            else if (d.Control == ControlKind.Analog)
            {
                o.Add(new Finding("control.analog", Level.Ok,
                    "模拟式 FADEC：限温（0.5% 余地）、限转（99.5%）、2.20/s 加速度限幅；算不出喘振裕度，也不会超转切油"));
            }
            else
            {
                o.Add(new Finding("control.fadec", Level.Ok,
                    "全权限数字：限温（0.5% 余地）、限转（100%）、2.20/s 加速度限幅，喘振裕度见底时主动压油门"));
            }
            return o;
        }

        /// <summary>
        /// 矢量喷口的两条：构型上能不能偏、偏多少。
        ///
        /// 收敛喷管只有一圈固定的锥壳，没有可动段——真机上装矢量的都是可变/收扩喷管。
        /// 所以"矢量 + 收敛"不是警告，是构型矛盾，直接判 FAIL。
        /// </summary>
        public static List<Finding> CheckVectoring(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null || !d.ThrustVectoring)
            {
                o.Add(new Finding("nozzle.vector_off", Level.Ok, "喷口固定，推力始终沿机身轴线"));
                return o;
            }
            if (d.Nozzle == NozzleKind.Converging)
            {
                o.Add(new Finding("nozzle.vector_conflict", Level.Fail,
                    "矢量喷口配固定收敛喷管：收敛喷管没有可动段，偏不了。改成可变或收扩"));
                return o;
            }
            double deg = d.GimbalMaxDeg;
            if (deg < 2.0)
                o.Add(new Finding("nozzle.gimbal", Level.Warn,
                    string.Format("最大偏转 {0:F1}°：小于 2° 基本感觉不到，只在配平上有用", deg)));
            else if (deg > 22.0)
                o.Add(new Finding("nozzle.gimbal", Level.Warn,
                    string.Format("最大偏转 {0:F1}°：超过 22° 只有试验机做到过，作动筒与喷管重量会明显增加", deg)));
            else
                o.Add(new Finding("nozzle.gimbal", Level.Ok,
                    string.Format("最大偏转 {0:F0}°：偏满时轴向推力只剩 {1:P1}、侧向 {2:P1}",
                        deg, Math.Cos(deg * Math.PI / 180.0), Math.Sin(deg * Math.PI / 180.0))));
            return o;
        }

        /// <summary>
        /// 花瓣几何本身合不合理。它不改喉道面积，所以不算气动，只算机构：
        /// 片少了叶片之间的缝漏气（真机那圈缝是冷气膜，靠喷口压力差压住的），
        /// 片多了每片太窄，薄板在压差下会颤振；叶片太长则根部弯矩与重量都撑不住。
        /// </summary>
        private static List<Finding> CheckPetals(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;
            if (d.Nozzle == NozzleKind.Converging)
            {
                o.Add(new Finding("nozzle.petals", Level.Ok, "固定收敛喷管：没有花瓣"));
                return o;
            }
            int n = NozzleVisual.CountOf(d);
            // 先说机构上真正的毛病，再说"你填的数被我改了"——顺序决定玩家先看到什么，
            // 而"只有 8 片"比"你填 6 我做 8"严重得多。
            if (n < 12)
                o.Add(new Finding("nozzle.petals", Level.Warn,
                    d.PetalCount > 0 && n != d.PetalCount
                        ? string.Format("填了 {0} 片，按 {1} 片做（8~32 之间取偶）：这么少每片缝大得能看穿，真机至少 12 片", d.PetalCount, n)
                        : string.Format("只有 {0} 片：每片缝大得能看穿，真机至少 12 片", n)));
            else if (d.PetalCount > 0 && n != d.PetalCount)
                o.Add(new Finding("nozzle.petals", Level.Ok,
                    string.Format("花瓣数填 {0}，实际按 {1} 片做（8~32 之间取偶：奇数片会让对面的缝错位）", d.PetalCount, n)));
            double f = d.PetalLengthFrac > 0.0 ? d.PetalLengthFrac : 1.0;
            if (f > 1.5)
                o.Add(new Finding("nozzle.petals", Level.Warn,
                    string.Format("叶片长到 {0:F2}×基准：根部弯矩与颤振风险都上来了，真机很少超过 1.5×", f)));
            else if (f < 0.7)
                o.Add(new Finding("nozzle.petals", Level.Warn,
                    string.Format("叶片只有 {0:F2}×基准：撑不开足够的出口面积，加力全开时喉道与出口挤在一起", f)));
            if (o.Count == 0)
                o.Add(new Finding("nozzle.petals", Level.Ok,
                    string.Format("{0} 片 × {1:F2}×基准长度：机构上没问题", n, f)));
            return o;
        }

        /// <summary>
        /// 空中再起动：熄火之后"还点得着吗"。
        ///
        /// 这一条只报一个工况（11 km/Ma0.9，典型巡航高度），因为再点火窗口的本质是
        /// "能点的高度上限"——报上限比报某个高度的状态更能说明问题。
        /// 门槛来自 <see cref="Relight"/>，与飞行时的判定是同一个函数：
        /// 判据说点不着，飞的时候按一下也确实点不着，不会两套话。
        /// </summary>
        public static List<Finding> CheckRelight(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;
            ControlKind ctl = ControlSystem.Effective(d);
            double ceiling = Relight.CeilingMeters(d, 0.9, ctl);
            RelightResult atCruise = Relight.Window(d, 11000.0, 0.9, -1.0);
            if (atCruise.CanLight)
            {
                o.Add(new Finding("start.relight", Level.Ok,
                    string.Format("空中再起动：11 km/Ma0.9 熄火后点得着（风车转速 {0:F0}%，进气总压 {1:F1} kPa，门槛 {2:F0}）。"
                        + "这一档的点火高度上限约 {3:F0} m",
                        atCruise.WindmillSpool * 100.0, atCruise.FacePressureKPa, atCruise.MinPressureKPa, ceiling)));
            }
            else
            {
                o.Add(new Finding("start.relight", Level.Warn,
                    string.Format("空中再起动：11 km/Ma0.9 熄火后点不着——{0}。这一档的点火高度上限约 {1:F0} m，"
                        + "高过它熄火就只能滑翔到下面去再点",
                        atCruise.Reason, ceiling)));
            }
            return o;
        }

        /// <summary>自持：把「涡轮能不能带动压气机」翻译成玩家能看懂的一句话。</summary>
        public static List<Finding> CheckSustain(ResultView v)
        {
            List<Finding> o = new List<Finding>();
            if (!v.Num.ContainsKey("self_sustaining")) return o;
            if (v.Num.ContainsKey("windmill") && v.Get("windmill") > 0.5)
            {
                o.Add(new Finding("sustain.off", Level.Ok, "油门归零：停车风车状态，不评价自持"));
                return o;
            }
            double thr = v.Num.ContainsKey("throttle") ? v.Get("throttle") : 1.0;
            if (v.Get("self_sustaining") > 0.5)
                o.Add(new Finding("sustain.ok", Level.Ok,
                    string.Format("油门 {0:F0}% 可自持", thr * 100.0)));
            else
                o.Add(new Finding("sustain", Level.Warn,
                    string.Format("油门 {0:F0}% 不能自持：涡轮抽不出足够功率带压气机，真实发动机会熄火", thr * 100.0)));
            return o;
        }

        /// <summary>
        /// 逐级负荷分配。
        ///
        /// 整机喘振裕度是一个数，而失速总是某一级先转不动。级间温升分得越不均，
        /// 最重那一级离失速越近，整机裕度就越不能代表它。这里不用逐级特性图
        /// （那要有每一级的图，本模型没有），只用已有的逐级温升与流量说三件事：
        /// 谁吃得最重、重到平均级的几倍、级间放气落在第几级。
        ///
        /// 阈值取真机的配平惯例：最重一级在平均级 1.6 倍以内算正常，
        /// 超过 2.2 倍说"没配平"——这个数不是为了好看，是为了别把
        /// 均匀设计的正常机器报成警告（审计那次的 65 条假警报就是这么来的）。
        /// </summary>
        public static List<Finding> CheckStageLoad(ResultView v)
        {
            List<Finding> o = new List<Finding>();
            StageLoadReport rep = StageLoadReport.Of(v.Stages);
            if (!rep.Ok) return o;
            string lvl = rep.WorstVsMean > 2.2 ? Level.Warn : Level.Ok;
            o.Add(new Finding("comp.stageload", lvl, rep.Describe(),
                rep.WorstVsMean, 2.2, "×", rep.WorstStage));
            return o;
        }

        /// <summary>
        /// 堵塞侧：工作点的换算流量离这条等转速线的堵塞流量还有多远。
        ///
        /// 与喘振判据配对。喘振是"再收油门就转不动"，堵塞是"再加油门只有流量、没有压比"——
        /// 两条都是墙，方向相反。以前只查了喘振一侧，于是越过堵塞线的工作点被当成正常点，
        /// 算出来的压比不是这台机器能给的。
        ///
        /// -1 是"读数不可用"的记号（没有这张图），必须先排掉，否则会把没有读数说成越界。
        /// </summary>
        public static List<Finding> CheckChoke(ResultView v)
        {
            List<Finding> o = new List<Finding>();
            bool any = false;
            any |= ChokeOne(o, v, "hpc", "高压压气机");
            any |= ChokeOne(o, v, "lpc", "低压压气机");
            if (!any)
                o.Add(new Finding("comp.choke", Level.Ok, "堵塞侧：这台机器没有可判的压气机图，这条不评价"));
            return o;
        }

        private static bool ChokeOne(List<Finding> o, ResultView v, string pre, string name)
        {
            if (!v.Num.ContainsKey(pre + "_choke")) return false;
            double cm = v.Get(pre + "_choke");
            if (Math.Abs(cm + 1.0) < 1e-9) return false;
            bool over = v.Get(pre + "_choked") > 0.5;
            if (over)
                o.Add(new Finding("comp.choke." + pre, Level.Warn,
                    string.Format("{0}已经越过堵塞线（换算流量比这条转速线能过的多 {1:F0}%）：再加油门只有流量没有压比",
                        name, -cm), cm, 0.0, "%", name));
            else if (cm < 3.0)
                o.Add(new Finding("comp.choke." + pre, Level.Warn,
                    string.Format("{0}贴着堵塞线（只剩 {1:F1}% 横向余量）：油门再往上推只会把流量推出去",
                        name, cm), cm, 3.0, "%", name));
            else
                o.Add(new Finding("comp.choke." + pre, Level.Ok,
                    string.Format("{0}离堵塞线还有 {1:F0}% 横向余量", name, cm), cm, 3.0, "%", name));
            return true;
        }

        /// <summary>风车：停车状态下只报整流阻力量级。</summary>
        public static List<Finding> CheckWindmill(ResultView v)
        {
            List<Finding> o = new List<Finding>();
            if (!v.Num.ContainsKey("windmill") || v.Get("windmill") < 0.5) return o;
            double f = v.Get("thrust");
            o.Add(new Finding("windmill", Level.Ok,
                string.Format("停车风车：{0:F1} kN（负值即阻力）", f / 1000.0), f / 1000.0));
            return o;
        }

        /// <summary>
        /// 设计马赫落在超声速时的诚实提醒。
        /// 流量算的是 A·f(面马赫=0.5)·总压/√总温，等价于"换算流量恒定"，
        /// 也就是假定进气道能把来流减速到面马赫 0.5。这个假定对亚声速进气道成立，
        /// 对超声速进气道就不成立了——真实进气道受捕获面积与喉道限制，
        /// 而且低空超声速时总压很高，模型会把流量算成静压口径的好几倍。
        /// 进气道造型是后期的事，这里只把假设的边界说出来，不改数。
        /// </summary>
        public static List<Finding> CheckInletAssumption(EngineDesignData design)
        {
            List<Finding> o = new List<Finding>();
            double m = design != null ? design.DesignMach : 0.0;
            if (m > 1.2)
            {
                o.Add(new Finding("inlet.supersonic", Level.Warn, string.Format(
                    "设计马赫 {0:F2} 属于超声速：本模型按面马赫固定 0.5 算流量，只适用于亚声速进气道，" +
                    "超声速时进气道捕获面积与喉道会限制进气，这一点的流量和推力偏乐观", m)));
            }
            else if (design != null && design.DesignAlt > 0.0 && m > 0.0)
            {
                o.Add(new Finding("inlet.subsonic", Level.Ok,
                    string.Format("设计点马赫 {0:F2}，面马赫固定 0.5 的换算流量假设成立", m)));
            }
            return o;
        }

        /// <summary>
        /// 压气机形式的边界。离心级每级压比高，但通流面积小、级数上不去，
        /// 而且真机的离心叶轮叶尖速度有上限（轮盘强度）。这里只报事实，不改算法：
        /// 数字是求解器按 ψU² 真算出来的，判据的作用是提醒"这组参数能不能造出来"。
        /// </summary>
        public static List<Finding> CheckCompressorKind(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;
            CheckOne(o, d.Lpc, "LPC", d);
            CheckOne(o, d.Hpc, "HPC", d);
            return o;
        }

        private static void CheckOne(List<Finding> o, CompressorSpec c, string name, EngineDesignData d)
        {
            if (c == null || c.Stages <= 0) return;
            string id = "comp." + name.ToLowerInvariant();
            int limit = CompressorPhysics.PracticalStageLimit(c.Kind);
            if (c.Stages > limit)
            {
                o.Add(new Finding(id + ".stages", Level.Warn, string.Format(
                    "{0} 设成 {1} 级{2}压气机：真机这种形式很少超过 {3} 级，" +
                    "超过之后每级的通流面积小到装不下，读数只能当趋势看",
                    name, c.Stages, c.Kind == CompressorKind.Centrifugal ? "离心" : "轴流", limit)));
            }
            else if (c.Kind == CompressorKind.Centrifugal)
            {
                o.Add(new Finding(id + ".kind", Level.Ok, string.Format(
                    "{0} 为离心压气机（{1} 级，载荷系数按轴流的 {2:F2} 倍算）",
                    name, c.Stages, CompressorPhysics.CentrifugalPsiFactor)));
            }

            // 单级压比：轮盘强度与相对马赫决定它有个天花板
            if (d != null)
            {
                CycleResult dp = Cycle.SolveDesignPoint(d);
                if (dp != null && dp.Stages != null)
                {
                    double worst = 0.0;
                    int worstIdx = 0;
                    foreach (StageRow row in dp.Stages)
                    {
                        if (row.Part != name) continue;
                        if (row.Pi > worst) { worst = row.Pi; worstIdx = row.Index; }
                    }
                    double cap = CompressorPhysics.MaxStagePi(c.Kind);
                    if (worst > cap)
                        o.Add(new Finding(id + ".stagepi", Level.Warn, string.Format(
                            "{0} 第 {1} 级压比 {2:F2} 超过{3}压气机的合理上限 {4:F2}：叶轮转速太高了",
                            name, worstIdx, worst,
                            c.Kind == CompressorKind.Centrifugal ? "离心" : "轴流", cap)));
                }
            }
        }

        /// <summary>
        /// 燃烧室形状（m00001 原文里的「燃烧室类型和形状」）。类型决定基准压损/效率与缺省形状，
        /// 形状再在上面加减：火焰筒太短烧不完，太长压损高，罐式出口温度不均。
        /// </summary>
        public static List<Finding> CheckBurnerShape(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null || d.Burner == null) return o;
            Cycle.BurnerPerf bp = Cycle.BurnerPerformance(d.Burner);

            double defLd = d.Burner.Kind == BurnerKind.Can ? 3.0
                         : d.Burner.Kind == BurnerKind.Cannular ? 2.6
                         : d.Burner.Kind == BurnerKind.ShortAnnular ? 1.6 : 2.2;

            if (bp.Ld < 1.6)
                o.Add(new Finding("burner.liner", Level.Warn, string.Format(
                    "火焰筒长径比 {0:F2}（缺省 {1:F1}）：筒太短，油滴来不及烧完，效率只剩 {2:F3}",
                    bp.Ld, defLd, bp.Eta)));
            else if (bp.Ld > 4.5)
                o.Add(new Finding("burner.liner", Level.Warn, string.Format(
                    "火焰筒长径比 {0:F2} 太长：摩擦与掺混损失叠加后总压损失 {1:P1}，比环形机该有的高",
                    bp.Ld, 1.0 - bp.Sigma)));
            else
                o.Add(new Finding("burner.liner", Level.Ok, string.Format(
                    "火焰筒长径比 {0:F2}，效率 {1:F3}，总压损失 {2:P1}", bp.Ld, bp.Eta, 1.0 - bp.Sigma)));

            if (bp.PatternFactor > 0.16)
                o.Add(new Finding("burner.pattern", Level.Warn, string.Format(
                    "出口温度不均匀度估计 {0:F2}（罐式常见 0.12~0.18）：涡轮进口热点会比平均温高约 {1:F0} K，" +
                    "真实发动机要按热点定涡轮寿命", bp.PatternFactor, bp.PatternFactor * d.Burner.ExitTemp)));

            if (d.Burner.Kind == BurnerKind.Annular || d.Burner.Kind == BurnerKind.ShortAnnular)
            {
                if (d.Burner.CanCount > 0)
                    o.Add(new Finding("burner.shape", Level.Warn, string.Format(
                        "环形燃烧室没有「罐」，罐数 {0} 被忽略（罐式/罐环才需要）", d.Burner.CanCount)));
            }
            else if (bp.Cans < 4 || bp.Cans > 18)
                o.Add(new Finding("burner.cans", Level.Warn, string.Format(
                    "{0} 罐数 {1}：真机一般 6~16 罐，太多装不下、太少火焰太长",
                    d.Burner.Kind == BurnerKind.Can ? "罐式" : "罐环式", bp.Cans)));
            return o;
        }

        /// <summary>
        /// 进气道：型式与设计点配不配、喉道比在不在合理区、抽气抽了多少。
        ///
        /// 只报警，不改数——"这台机器的进气道不合理"是设计判断，不是解算错误。
        /// 真正的损失已经通过 `Intake.Recovery()` 进了循环。
        /// </summary>
        public static List<Finding> CheckIntake(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null) return o;
            IntakeSpec sp = d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();
            TechLevel tech = d.Tech ?? new TechLevel();

            double md = d.DesignMach;
            double tprD = Intake.Recovery(sp, tech, md);
            double tprSub = Intake.Recovery(sp, tech, 0.9);

            string warn = Intake.Mismatch(d, sp);
            if (!string.IsNullOrEmpty(warn))
                o.Add(new Finding("intake.kind", Level.Warn, warn));
            else
                o.Add(new Finding("intake.kind", Level.Ok, string.Format(
                    "{0}进气道：Ma {1:F2} 设计点恢复 {2:F3}（亚声速段 {3:F3}）",
                    IntakeSpec.KindName(sp.Kind), md, tprD, tprSub)));

            double throat = Intake.ThroatAreaOf(d);
            double capture = Intake.CaptureAreaOf(d);
            o.Add(new Finding("intake.area", Level.Ok, string.Format(
                "喉道 ⌀{0:F2} m（{1:F3} m²）｜捕捉 ⌀{2:F2} m｜喉道/捕获 {3:F2}",
                Math.Sqrt(4.0 * throat / Math.PI), throat,
                Math.Sqrt(4.0 * capture / Math.PI), sp.ThroatRatio)));

            if (sp.BleedFrac > 0.0)
            {
                string lv = sp.BleedFrac > 0.10 ? Level.Warn : Level.Ok;
                o.Add(new Finding("intake.bleed", lv, string.Format(
                    "抽气 {0:P0}：这部分气不参与做功，进气道喘振裕度会好一些（本模型只折流量、不给裕度好处）",
                    sp.BleedFrac)));
            }

            // 可调压缩面：这是"多了一个能在飞行中动的机构"，两头都要说清楚——
            // 一头是它真能收窄喉道（性能收益），一头是它要付作动系统的重量与钱，
            // 而这两样在任何按年代配的技术门槛下都不是免费的（§165）。
            if (sp.VariableGeometry)
            {
                int kindOk = sp.Kind == IntakeKind.Ramp || sp.Kind == IntakeKind.Cone ? 1 : 0;
                bool eraOk = d != null && d.Tech != null && d.Tech.Year >= 1960.0;
                if (kindOk == 0)
                {
                    o.Add(new Finding("intake.vg", Level.Warn,
                        "可调几何只对二维斜板与锥体有意义：皮托与轴对称没有可动压缩面，这个开关现在不起作用"));
                }
                else
                {
                    o.Add(new Finding("intake.vg", eraOk ? Level.Ok : Level.Warn, eraOk
                        ? string.Format(
                            "可调压缩面：Ma {0:F2} 起收窄喉道，全行程收 {1:P0}；作动系统按捕获面积计入重量与造价",
                            Intake.VariableGeometryOn, Intake.VariableGeometryThroatLoss)
                        : string.Format(
                            "{0} 造不出可调压缩面：这个年头只有固定式进气口，飞行中动的机构要液压与作动筒，重量与工艺都不到。设计里留着它不会报错，但别指望那个年代真有这本事",
                            d != null && d.Tech != null ? d.Tech.Name : "这个年代")));
                }
            }
            return o;
        }

        /// <summary>
        /// 加力点火边界。此前模型里只要配了加力就一定点着，玩家一路拉到 25 km 按加力照样推；
        /// 真机在高空点不着、油气比太大还会被吹熄，这两件事得在设计阶段就说清楚。
        /// </summary>
        public static List<Finding> CheckAfterburnerLight(EngineDesignData d)
        {
            List<Finding> o = new List<Finding>();
            if (d == null || d.Afterburner == null) return o;
            if (!d.Afterburner.Enabled)
            {
                o.Add(new Finding("ab.none", Level.Ok, "这台没配加力"));
                return o;
            }

            double far = AfterburnerLight.EffectiveFar(d.Afterburner);
            double designAlt = d.DesignAlt;
            double designMach = d.DesignMach;
            // 判据要按这台机器**实际会装的**控制系统算点火边界：1950s 的老点火器与数字机
// 能点着的高度不是一回事，拿老口径判数字机会把"点不着"报成 OK（或反过来）。
            AbResult at = AfterburnerLight.Check(d, designAlt, designMach, true, ControlSystem.Effective(d));

            if (at.Lit)
                o.Add(new Finding("ab.light", Level.Ok, string.Format(
                    "设计点能点着：{0}", at.Note)));
            else
                o.Add(new Finding("ab.light", Level.Warn, string.Format(
                    "设计点加力点不着：{0}", at.Note)));

            if (far < AfterburnerLight.FarLean * 1.5)
                o.Add(new Finding("ab.far_lean", Level.Warn, string.Format(
                    "加力油气比 {0:F4} 偏低（贫油熄火极限 {1:F3}）：再小一点就点不着，正常做法是 0.03~0.05",
                    far, AfterburnerLight.FarLean)));
            else if (far > AfterburnerLight.FarRich * 0.85)
                o.Add(new Finding("ab.far_rich", Level.Warn, string.Format(
                    "加力油气比 {0:F4} 偏高（富油吹熄极限 {1:F3}）：真机这个量级会放炮再熄火",
                    far, AfterburnerLight.FarRich)));

            double ceil = AfterburnerLight.CeilingMeters(d, designMach);
            o.Add(new Finding("ab.ceiling", Level.Ok, string.Format(
                "按 M{0:F2} 算，加力能点着的高度上限约 {1:F0} m（再高压力不够）", designMach, ceil)));
            return o;
        }

        /// <summary>对一次求解做全套判据。</summary>
        public static CheckReport Evaluate(EngineDesignData design, ResultView v,
                                           TechLevel tech = null, double pAmb = 0.0, double alt = -1.0)
        {
            if (tech == null) tech = design.Tech;
            if (pAmb <= 0.0)
            {
                double a = alt >= 0.0 ? alt : (v.Num.ContainsKey("alt") ? v.Get("alt") : -1.0);
                if (a >= 0.0)
                {
                    double pp, tt;
                    Gas.Isa(a, out pp, out tt);
                    pAmb = pp;
                }
            }
            if (pAmb > 0.0) v.Set("p_amb", pAmb);
            v.FanShaft = design.HasFan ? design.Fan.Shaft : 0;

            CheckReport rep = new CheckReport();
            foreach (string e in v.Errors) rep.Add(new Finding("solver", Level.Fail, e));
            foreach (string w in v.Warnings) rep.Add(new Finding("solver.warn", Level.Warn, w));

            // 进气道假设的边界要在"求解成立与否"之前说：
            // 设计马赫 > 1.2 时流量口径本身就有问题，求解失败时更需要这句话。
            rep.AddRange(CheckInletAssumption(design));
            // 这三条只看设计本身，不看循环解出来没有。挂在 if (!v.Ok) return rep; 之后
            // 等于"设计解不出来就不告诉你为什么点不着"——上次 inlet 判据就是这么丢的。
            rep.AddRange(CheckBurnerShape(design));
            rep.AddRange(CheckCompressorKind(design));
            rep.AddRange(CheckIntake(design));
            rep.AddRange(CheckAfterburnerLight(design));
            rep.AddRange(CheckRelight(design));

            if (!v.Ok) return rep;

            rep.AddRange(CheckTemperatures(v, tech));
            rep.AddRange(CheckCorrectedSpeed(v, tech));
            rep.AddRange(CheckCombustion(v, tech));
            rep.AddRange(CheckNozzle(v, design, tech));
            rep.AddRange(CheckNozzleGeometry(design, v));
            rep.AddRange(CheckPetals(design));
            rep.AddRange(CheckControl(design));
            rep.AddRange(CheckSustain(v));
            rep.AddRange(CheckWindmill(v));
            rep.AddRange(CheckShafts(design, v));
            rep.AddRange(CheckSpoolBalance(design, v));
            rep.AddRange(CheckFlowPath(design, v, tech));
            rep.AddRange(CheckStageLoad(v));
            rep.AddRange(CheckChoke(v));

            double thrust = v.Get("thrust");
            if (thrust <= 0.0)
                rep.Add(new Finding("thrust", Level.Fail, "净推力 ≤ 0：这台发动机推不动自己"));
            else
                rep.Add(new Finding("thrust", Level.Ok,
                    string.Format("净推力 {0:F1} kN，SFC {1:F4} kg/(N·h)", thrust / 1000.0, v.Get("sfc")),
                    thrust / 1000.0));
            return rep;
        }

        /// <summary>
        /// 简单模式的判据入口。简单模式**没有几何**（没级数、没叶尖直径），
        /// 所以叶轮/流道/轴平衡三类判据在这里没有意义，明确跳过并说明——
        /// 不假装全绿，也不凭空 FAIL。
        /// </summary>
        public static CheckReport EvaluateSimple(SimpleDesign sd, ResultView v, double alt = -1.0)
        {
            TechLevel tech = sd != null && sd.Tech != null ? sd.Tech : TechLevel.Get("1970s");
            double pAmb = 0.0;
            double a = alt >= 0.0 ? alt : (v.Num.ContainsKey("alt") ? v.Get("alt") : -1.0);
            if (a >= 0.0)
            {
                double pp, tt;
                Gas.Isa(a, out pp, out tt);
                pAmb = pp;
            }
            if (pAmb > 0.0) v.Set("p_amb", pAmb);

            CheckReport rep = new CheckReport();
            foreach (string e in v.Errors) rep.Add(new Finding("solver", Level.Fail, e));
            foreach (string w in v.Warnings) rep.Add(new Finding("solver.warn", Level.Warn, w));
            if (!v.Ok) return rep;

            rep.AddRange(CheckTemperatures(v, tech));
            rep.AddRange(CheckCorrectedSpeed(v, tech));
            rep.AddRange(CheckCombustion(v, tech));
            if (pAmb > 0.0)
            {
                double p5 = v.Get("P5");
                if (p5 > 0.0)
                {
                    double npr = p5 / pAmb;
                    if (npr < 1.0)
                        rep.Add(new Finding("nozzle.reverse", Level.Fail,
                            string.Format("核心喷管压比 {0:F2} < 1：出口倒流", npr), npr, 1.0, "-"));
                    else
                    {
                        NozzleKind nk = sd != null ? sd.Nozzle : NozzleKind.Converging;
                        double lim = nk == NozzleKind.Converging ? tech.NozzleNprFixedMax : 1e9;
                        rep.Add(new Finding("nozzle.npr", npr > lim ? Level.Warn : Level.Ok,
                            string.Format("核心喷管压比 {0:F2}", npr), npr, lim, "-"));
                    }
                }
            }
            rep.Add(new Finding("geometry.skipped", Level.Ok,
                "简单模式只给目标不给几何：叶轮叶尖速度、流道流量系数、轴功率平衡三类判据跳过"
                + "（想验这些请切到残酷模式）"));

            double thrust = v.Get("thrust");
            if (thrust <= 0.0)
                rep.Add(new Finding("thrust", Level.Fail, "净推力 ≤ 0：这台发动机推不动自己"));
            else
                rep.Add(new Finding("thrust", Level.Ok,
                    string.Format("净推力 {0:F1} kN，SFC {1:F4} kg/(N·h)", thrust / 1000.0, v.Get("sfc")),
                    thrust / 1000.0));
            return rep;
        }

        /// <summary>
        /// 沿流路逐部件检查转子：风扇 → LPC → HPC。
        /// 站位优先用求解器给的逐级数据（StageRow.TIn/PIn），那才是真实站位；
        /// 只有非设计点这种没有逐级记录的结果才退回 fpr/opr 反推。
        /// </summary>
        public static List<Finding> CheckFlowPath(EngineDesignData design, ResultView v, TechLevel tech)
        {
            List<Finding> o = new List<Finding>();
            Dictionary<int, double> rpm = new Dictionary<int, double>();
            double mdotCore = v.Get("mdot_core"), mdotAir = v.Get("mdot_air");
            double fpr = v.Get("fpr") > 0.0 ? v.Get("fpr") : 1.0;
            double opr = v.Get("opr") > 0.0 ? v.Get("opr") : 1.0;
            double t1 = v.Get("T1") > 0.0 ? v.Get("T1") : 288.0;
            double p3 = v.Get("P3");
            double pt1 = p3 > 0.0 ? p3 / Math.Max(opr, 1e-6) : 0.0;

            Dictionary<string, List<StageRow>> byPart = new Dictionary<string, List<StageRow>>();
            foreach (StageRow row in v.Stages)
            {
                if (!byPart.ContainsKey(row.Part)) byPart[row.Part] = new List<StageRow>();
                byPart[row.Part].Add(row);
            }
            // 转速从叶尖速度反推不便，直接用判据需要的 N%（设计点全是 100）
            Func<int, double> nOf = s =>
            {
                double n; return v.Npct.TryGetValue(s, out n) ? n : 100.0;
            };

            if (design.HasFan && design.Fan.Diameter > 0.0)
            {
                // 风扇叶尖速度：用设计转速 × 当前 N%
                double fanRpm = DesignRpm(design, design.Fan.Shaft) * (nOf(design.Fan.Shaft) / 100.0);
                double u = Math.PI * design.Fan.Diameter * fanRpm / 60.0;
                o.AddRange(CheckRotor("风扇", mdotAir, t1, pt1, design.Fan.Diameter,
                    design.Fan.HubTipRatio, u, nOf(design.Fan.Shaft), tech, "fan"));
            }

            int nl = Math.Max(design.Lpc.Stages, 0), nh = Math.Max(design.Hpc.Stages, 0);
            double corePr = Math.Max(opr / Math.Max(fpr, 1e-6), 1.0);
            double share = (nl + nh) > 0 ? nl / (double)(nl + nh) : 0.0;

            CompressorSpec[] specs = { design.Lpc, design.Hpc };
            string[] names = { "LPC", "HPC" };
            for (int k = 0; k < 2; k++)
            {
                CompressorSpec spec = specs[k];
                string part = names[k];
                if (spec.Stages <= 0) continue;
                double tIn, pIn;
                List<StageRow> rows;
                bool hasRows = byPart.TryGetValue(part, out rows) && rows.Count > 0;
                if (hasRows)
                {
                    tIn = rows[0].TIn; pIn = rows[0].PIn;
                }
                else if (k == 0)
                {
                    tIn = v.Get("T2") > 0.0 ? v.Get("T2") : t1;
                    pIn = pt1 * fpr;
                }
                else
                {
                    tIn = (v.Get("T3") > 0.0 ? v.Get("T3") : t1) * 0.85;
                    pIn = pt1 * fpr * Math.Pow(corePr, share);
                }
                double rpmSpec = DesignRpm(design, spec.Shaft) * (nOf(spec.Shaft) / 100.0);
                double u = Math.PI * spec.TipDiameter * rpmSpec / 60.0;
                o.AddRange(CheckRotor(part, mdotCore, tIn, pIn, spec.TipDiameter,
                    spec.HubTipRatio, u, nOf(spec.Shaft), tech));
            }
            return o;
        }

        private static double DesignRpm(EngineDesignData d, int shaft)
        {
            Dictionary<int, double> r = Cycle.DesignShaftSpeeds(d, OffDesign.T0Sl);
            double v; return r.TryGetValue(shaft, out v) ? v : 0.0;
        }
    }
}