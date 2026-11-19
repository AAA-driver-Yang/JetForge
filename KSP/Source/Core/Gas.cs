using System;

namespace JetForge.Core
{
    /// <summary>
    /// 气体物性与标准大气。全部 SI 单位（K、Pa、m、kg/s、N）。
    /// 系数与 Python 原型 jetforge.py 逐行一致，改一边必须改另一边。
    /// </summary>
    public static class Gas
    {
        public const double R = 287.05;      // J/(kg·K)
        public const double G0 = 9.80665;
        public const double CpAir = 1004.5;
        public const double GammaAir = 1.4;
        public const double LhvJetBaseline = 43.0e6; // J/kg —— 煤油，全项目的缺省热值

        /// <summary>
        /// 当前燃料的低热值（J/kg）。
        ///
        /// 这是一个**可变量**而不是常量：装 RealFuels 时燃料可能换成液氢（120 MJ/kg）
        /// 或甲烷（50 MJ/kg），同一个油气比烧出来的温升差两三倍。热量一变，
        /// "要多少公斤油才能把 T4 顶到设计值"就得跟着变——那不是调参，是能量守恒。
        /// 没装 RealFuels 时它永远等于 <see cref="LhvJetBaseline"/>，所以老口径逐位不变。
        ///
        /// 保留 `LhvJet` 这个属性名是为了不动那十几个调用点（它们本来就只做乘除）。
        /// </summary>
        public static double Lhv = LhvJetBaseline;

        public static double LhvJet { get { return Lhv; } }
        public const double NprCrit = 1.893; // 收敛喷管临界压比 (γ=1.4)
        public const double T0 = 288.15;
        public const double P0 = 101325.0;

        public static double Gamma(double t, double far = 0.0)
        {
            double g = GammaAir - 0.1 * Math.Max((t - 300.0) * 0.0005, 0.0) * (1.0 + far);
            return Math.Min(GammaAir, Math.Max(1.1, g));
        }

        public static double Cp(double t, double far = 0.0)
        {
            double cp = CpAir + 250.0 * Math.Max((t - 300.0) * 0.0005, 0.0) * (1.0 + 10.0 * far);
            return Math.Min(1404.5, Math.Max(CpAir, cp));
        }

        /// <summary>ISA 标准大气，返回 (压力 Pa, 温度 K)。</summary>
        public static void Isa(double altM, out double p, out double t)
        {
            if (altM < 11000.0)
            {
                t = 288.15 - 0.0065 * altM;
                p = 101325.0 * Math.Pow(t / 288.15, G0 / (0.0065 * R));
            }
            else
            {
                t = 216.65;
                p = 22632.06 * Math.Exp(-G0 * (altM - 11000.0) / (R * t));
            }
        }

        public static double SoundSpeed(double t)
        {
            return Math.Sqrt(GammaAir * R * t);
        }

        /// <summary>静参数 → 总参数。</summary>
        public static void Total(double p, double t, double mach, out double pt, out double tt)
        {
            tt = t * (1.0 + 0.5 * (GammaAir - 1.0) * mach * mach);
            pt = p * Math.Pow(tt / t, GammaAir / (GammaAir - 1.0));
        }

        /// <summary>壅塞质量流量（mach=1 时该面积的通过量）。</summary>
        public static double ChokedFlow(double area, double pt, double tt, double gamma = 0.0)
        {
            if (area <= 0.0 || pt <= 0.0 || tt <= 0.0) return 0.0;
            double g = gamma > 0.0 ? gamma : Gamma(tt);
            double cp = Cp(tt);
            return area * pt * Math.Sqrt(g / (R * tt))
                   * Math.Pow(1.0 + 0.5 * (g - 1.0), -0.5 * (g + 1.0) / (g - 1.0));
        }

        /// <summary>
        /// 喷管。毛推力**必须**含压力项 (pe-pa)·Ae——漏掉它单位推力会低 25~30%。
        /// 出口面积用**理想**速度反算（不是带 η 的实际速度），否则面积偏大、压力推力偏大。
        /// </summary>
        public static void Nozzle(double mdot, double pt, double tt, double pAmb, double etaN,
                                  out double ve, out double ae, out double pe,
                                  out double thrust, out bool choked)
        {
            ve = 0.0; ae = 0.0; pe = pAmb; thrust = 0.0; choked = false;
            if (mdot <= 0.0 || pt <= 0.0 || tt <= 0.0) return;
            double g = Gamma(tt);
            double npr = pt / Math.Max(pAmb, 1.0);
            double tr;
            if (npr >= NprCrit)
            {
                tr = 2.0 / (g + 1.0);
                pe = pt / NprCrit;
                choked = true;
            }
            else
            {
                tr = Math.Pow(1.0 / npr, (g - 1.0) / g);
                pe = pAmb;
            }
            double cp = Cp(tt);
            double vIdeal = Math.Sqrt(Math.Max(2.0 * cp * tt * (1.0 - tr), 0.0));
            ve = vIdeal * Math.Sqrt(Math.Max(etaN, 0.0));
            double te = tt * tr;
            double rhoE = pe / (R * te);
            if (rhoE > 0.0 && vIdeal > 0.0) ae = mdot / (rhoE * vIdeal);
            thrust = mdot * ve + (pe - pAmb) * ae;
        }

        /// <summary>喷管求解结果（含几何信息）。</summary>
        public struct NozzleState
        {
            public double Ve, Ae, Pe, Te, Thrust, MachE;
            /// <summary>动量项 ṁ·Ve（喷管推力的大头）。</summary>
            public double Momentum;
            /// <summary>压力项 (Pe−Pa)·Ae（收扩喷管欠膨胀时才是正的，收敛喷管基本为 0）。</summary>
            public double Pressure;
            public bool Choked, Supersonic, Separated, BackPressure;
        }

        /// <summary>由面积比反解马赫数（面积-马赫关系），branch: true=超声速支。</summary>
        public static double MachFromAreaRatio(double areaRatio, double g, bool supersonic)
        {
            if (areaRatio <= 1.0 + 1e-9) return 1.0;
            double e = (g + 1.0) / (2.0 * (g - 1.0));
            Func<double, double> ar = m =>
                (1.0 / m) * Math.Pow((2.0 / (g + 1.0)) * (1.0 + 0.5 * (g - 1.0) * m * m), e);
            double lo = supersonic ? 1.0 : 1e-4, hi = supersonic ? 12.0 : 1.0;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                double v = ar(mid);
                if (supersonic)
                {
                    if (v < areaRatio) lo = mid; else hi = mid;
                }
                else
                {
                    if (v > areaRatio) lo = mid; else hi = mid;
                }
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>设计工况下的理想面积比 A9/A8（完全膨胀到环境压力）。</summary>
        public static double DesignAreaRatio(double pt, double pAmb, double tt)
        {
            double g = Gamma(tt);
            double npr = pt / Math.Max(pAmb, 1.0);
            if (npr <= NprCrit) return 1.0;
            double me = Math.Sqrt(Math.Max(2.0 / (g - 1.0) * (Math.Pow(npr, (g - 1.0) / g) - 1.0), 0.0));
            if (me < 1.0) return 1.0;
            double e = (g + 1.0) / (2.0 * (g - 1.0));
            return (1.0 / me) * Math.Pow((2.0 / (g + 1.0)) * (1.0 + 0.5 * (g - 1.0) * me * me), e);
        }

        /// <summary>
        /// 带喷管型式的求解。Converging=固定收敛（喉道=出口，壅塞时欠膨胀）；
        /// Variable=可调收敛（喉道跟着流量走，压力推力不变但不会被憋住）；
        /// ConvergingDiverging=收扩（按固定面积比膨胀，低工况会过膨胀分离）。
        /// </summary>
        public static NozzleState NozzleFlow(double mdot, double pt, double tt, double pAmb,
                                             double etaN, NozzleKind kind,
                                             double aThroat, double areaRatio)
        {
            var s = new NozzleState();
            s.Pe = pAmb;
            if (mdot <= 0.0 || pt <= 0.0 || tt <= 0.0) return s;

            double g = Gamma(tt);
            double cp = Cp(tt);
            double npr = pt / Math.Max(pAmb, 1.0);
            bool choked = npr >= NprCrit;
            s.Choked = choked;

            // 收扩喷管：优先走超声速膨胀解
            if (kind == NozzleKind.ConvergingDiverging && choked && areaRatio > 1.0 + 1e-6)
            {
                double me = MachFromAreaRatio(areaRatio, g, true);
                double pe = pt / Math.Pow(1.0 + 0.5 * (g - 1.0) * me * me, g / (g - 1.0));
                if (pe >= pAmb)
                {
                    double te = tt / (1.0 + 0.5 * (g - 1.0) * me * me);
                    double vIdeal = Math.Sqrt(Math.Max(2.0 * cp * (tt - te), 0.0));
                    s.MachE = me; s.Supersonic = me > 1.0;
                    s.Pe = pe; s.Te = te;
                    s.Ve = vIdeal * Math.Sqrt(Math.Max(etaN, 0.0));
                    double rhoE = pe / (R * te);
                    if (rhoE > 0.0 && vIdeal > 0.0) s.Ae = mdot / (rhoE * vIdeal);
                    s.Momentum = mdot * s.Ve;
                    s.Pressure = (s.Pe - pAmb) * s.Ae;
                    s.Thrust = s.Momentum + s.Pressure;
                    return s;
                }
                // 过膨胀：真实喷流会分离，退回收敛解
                s.Separated = true;
            }

            double trExit = choked ? 2.0 / (g + 1.0) : Math.Pow(1.0 / npr, (g - 1.0) / g);

            // 未窒息 + 固定面积收敛喷管：出口状态由"这么多流量必须从这么大面积挤出去"决定。
            // 原来这里也按 pt/pAmb 等熵膨胀算，pt 只比环境高一点点时给出 Ve≈0——
            // 慢车时核心机就是这个结果（推力全靠外涵），可是固定面积下喷流必须靠速度走掉
            // 这么多质量流，不可能凭空消失。改成按喉道面积反解出口马赫数。
            if (!choked && kind == NozzleKind.Converging && aThroat > 1e-12)
            {
                double ge = (g + 1.0) / (2.0 * (g - 1.0));
                double flowCoef = aThroat * pt / Math.Sqrt(tt) * Math.Sqrt(g / R);
                double lo = 1e-5, hi = 1.0;
                for (int i = 0; i < 60; i++)
                {
                    double mid = 0.5 * (lo + hi);
                    double cap = flowCoef * mid * Math.Pow(1.0 + 0.5 * (g - 1.0) * mid * mid, -ge);
                    if (cap < mdot) lo = mid; else hi = mid;
                }
                double me = 0.5 * (lo + hi);
                double trM = 1.0 / (1.0 + 0.5 * (g - 1.0) * me * me);
                double teM = tt * trM;
                double peM = pt * Math.Pow(trM, g / (g - 1.0));
                if (peM < pAmb)
                {
                    // 过膨胀：真实喷流在出口以外分离，出口压力不会低于环境。
                    // 压力顶回环境压力后，同样的质量流只能靠更低的速度走掉。
                    s.Separated = true;
                    s.BackPressure = true;
                    peM = pAmb;
                    double rhoSep = pAmb / (R * teM);
                    s.Ve = (mdot / (rhoSep * aThroat)) * Math.Sqrt(Math.Max(etaN, 0.0));
                }
                else
                {
                    s.Ve = me * Math.Sqrt(Math.Max(g * R * teM, 0.0)) * Math.Sqrt(Math.Max(etaN, 0.0));
                }
                s.MachE = me;
                s.Te = teM;
                s.Pe = peM;
                s.Ae = aThroat;
                s.Momentum = mdot * s.Ve;
                s.Pressure = (s.Pe - pAmb) * s.Ae;
                s.Thrust = s.Momentum + s.Pressure;
                if (kind == NozzleKind.Converging && choked && aThroat > 0.0)
                {
                    double cap2 = ChokedFlow(aThroat, pt, tt, g);
                    if (mdot > cap2 * 1.02) s.BackPressure = true;
                }
                return s;
            }

            double vExit = Math.Sqrt(Math.Max(2.0 * cp * tt * (1.0 - trExit), 0.0));
            s.Ve = vExit * Math.Sqrt(Math.Max(etaN, 0.0));
            s.Te = tt * trExit;
            s.Pe = choked ? pt / NprCrit : pAmb;
            s.MachE = choked ? 1.0 : Math.Sqrt(Math.Max(2.0 / (g - 1.0) * (Math.Pow(npr, (g - 1.0) / g) - 1.0), 0.0));
            double rho = s.Pe / (R * s.Te);
            if (rho > 0.0 && vExit > 0.0) s.Ae = mdot / (rho * vExit);
            s.Momentum = mdot * s.Ve;
            s.Pressure = (s.Pe - pAmb) * s.Ae;
            s.Thrust = s.Momentum + s.Pressure;

            // 固定收敛喷管的流量容量检查：喉道吃不下就是被憋住了
            if (kind == NozzleKind.Converging && choked && aThroat > 0.0)
            {
                double cap = ChokedFlow(aThroat, pt, tt, g);
                if (mdot > cap * 1.02) s.BackPressure = true;
            }
            return s;
        }
    }
}