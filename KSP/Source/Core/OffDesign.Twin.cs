using System;

namespace JetForge.Core
{
    // The residuals refer to the turbine power delivered, not the power ceiling.
    public struct TwinBalance
    {
        public bool Attempted, Converged, FlowLimited, CapacityLimited, CycleInvalid, RadialLimited;
        public bool Balanced => Converged && !FlowLimited && !CapacityLimited && !CycleInvalid && !RadialLimited;
        public int Iterations;
        // Shared result for matched two- and three-spool engines. The LPC is on IP for three spools.
        public bool ThreeSpool;
        public double NLow, NIntermediate, NHigh;
        public double T46, PiIpt, IptPower;
        public double IntermediateLoad => ThreeSpool ? LpcPower : 0;
        public double IntermediateResidual => (IptPower - IntermediateLoad) / Math.Max(IntermediateLoad, 1); // physical rpm / design rpm
        public double NcLow, NcHigh; // local compressor corrected speed ratios
        public double T45, PiHpt, PiLpt;
        public double HptPower, LptPower, HpcPower, LpcPower, FanPower, AccessoryPower;
        public double LowLoad => FanPower + (ThreeSpool ? 0 : LpcPower);
        public double HighLoad => HpcPower + AccessoryPower;
        public double LowResidual => (LptPower - LowLoad) / Math.Max(LowLoad, 1);
        public double HighResidual => (HptPower - HighLoad) / Math.Max(HighLoad, 1);
        public double FlowResidual;
    }

    public static partial class OffDesign
    {
        // Equivalent series turbine characteristics. For each stage group
        // m² T_in = K² (P_in² - P_out²). Calibrate K_L²/K_H² once. Only
        // the calibration uses the design power split. The cycle supplies
        // the total expansion and equivalent polytropic exponent.
        private static void PrepareTwin(EngineDesignData d, DesignConstants c, CycleResult r)
        {
            bool three = d.ShaftCount == 3 && d.Ipt.Stages > 0 && d.HasFan &&
                d.Lpc.Stages > 0 && c.LpcMap != null && d.Lpc.Shaft == d.Ipt.Shaft &&
                d.Ipt.Shaft != d.Hpt.Shaft && d.Ipt.Shaft != d.Lpt.Shaft && c.ShareIpt > 0;
            if (!c.Ok || (!three && (d.ShaftCount != 2 || d.Ipt.Stages != 0)) ||
                d.Hpt.Stages <= 0 || d.Lpt.Stages <= 0 || d.Hpc.Stages <= 0 ||
                d.Hpc.Shaft != d.Hpt.Shaft || d.Hpt.Shaft == d.Lpt.Shaft ||
                (!three && d.Lpc.Stages > 0 && d.Lpc.Shaft != d.Lpt.Shaft) ||
                (d.HasFan && d.Fan.Shaft != d.Lpt.Shaft) ||
                !(c.ShareHpt > 0 && c.ShareHpt < 1 && c.Ttr > 0 && c.Ttr < 1)) return;
            double g = Gas.Gamma(c.T4Max);
            double exponent = g / ((g - 1) * d.Tech.HptEtaPol);
            double trH = 1 - r.WTurbHpt / (r.MdotCore * (1 + r.Far) * Gas.Cp(r.T4) * r.T4);
            if (!(trH > c.Ttr && trH < 1) || c.HpcMap == null) return;
            c.HighEta = DesignEta(c.HpcMap, r.T3);
            if (c.LpcMap != null) c.LowEta = DesignEta(c.LpcMap, c.HpcMap.DesignTt);
            double p45Sq = Math.Pow(trH, 2 * exponent);
            double p5Sq = Math.Pow(c.Ttr, 2 * exponent);
            if (three)
            {
                double trI = trH - r.WTurbIpt / (r.MdotCore * (1 + r.Far) * Gas.Cp(r.T4 * trH) * r.T4);
                if (!(trI > c.Ttr && trI < trH)) return;
                double p46Sq = Math.Pow(trI, 2 * exponent);
                c.IntermediateConductanceRatio = trH * (1 - p45Sq) / (p45Sq - p46Sq);
                c.TurbineConductanceRatio = trI * (1 - p45Sq) / (p46Sq - p5Sq);
            }
            else c.TurbineConductanceRatio = trH * (1 - p45Sq) / (p45Sq - p5Sq);
        }

        private static double DesignEta(CompressorChart map, double exitT)
        {
            double g = Gas.Gamma(map.DesignTt);
            if (exitT <= map.DesignTt) return map.DesignEta;
            return (g - 1) * Math.Log(map.DesignPr) / (g * Math.Log(exitT / map.DesignTt));
        }

        private struct TwinInput
        {
            public DesignConstants C;
            public double T1, P1, T4, T5, Flow, T45, T46, PiH, PiI, PiL, FlowError;
            public bool Three;
            public double FanExponent, FanCorrection, GearEta, Accessory, Mechanical, FlowFraction, MaxBpr, FanLimit;
        }

        private struct TwinPoint
        {
            public TwinBalance B;
            public double T2, T3, Fpr, Lpr, Hpr, Bpr, Far, LowWc, HighWc;
            public double Error => Math.Max(Math.Abs(B.IntermediateResidual), Math.Max(Math.Abs(B.LowResidual), Math.Abs(B.HighResidual)));
        }

        // Solve inter-turbine pressure at the same gas flow. Pressure squared
        // is normalized by P4². The short fixed point loop corrects T45/T4.
        private static bool ExpandTwin(ref TwinInput x, double piT)
        {
            if (!(piT > 1.00001 && x.T4 > x.T5 && x.T5 > 0)) return false;
            double e = Math.Log(x.T5 / x.T4) / Math.Log(piT);
            double tail = 1 / (piT * piT);
            double tr = 1 - x.C.ShareHpt * (1 - x.T5 / x.T4);
            if (x.Three)
            {
                // Same mass flow through all three turbines. Squared pressure drops
                // are proportional to inlet temperature divided by conductance squared.
                double ti = tr - x.C.ShareIpt * (1 - x.T5 / x.T4);
                double ph = 0, pi = 0;
                for (int i = 0; i < 10; i++)
                {
                    double ip = tr / x.C.IntermediateConductanceRatio;
                    double lp = ti / x.C.TurbineConductanceRatio;
                    double drop = (1 - tail) / (1 + ip + lp);
                    ph = 1 - drop;
                    pi = tail + drop * lp;
                    double thNext = Math.Pow(ph, -.5 * e);
                    double tiNext = Math.Pow(pi, -.5 * e);
                    x.FlowError = Math.Max(Math.Abs(Math.Sqrt(tr / thNext) - 1),
                                           Math.Abs(Math.Sqrt(ti / tiNext) - 1));
                    tr = thNext;
                    ti = tiNext;
                    if (x.FlowError < 1e-7) break;
                }
                x.PiH = 1 / Math.Sqrt(ph);
                x.PiI = Math.Sqrt(ph / pi);
                x.PiL = piT / (x.PiH * x.PiI);
                x.T45 = tr * x.T4;
                x.T46 = ti * x.T4;
                return x.FlowError < .0001 && x.T5 < x.T46 && x.T46 < x.T45 && x.T45 < x.T4;
            }
            x.PiI = 1;
            double p = 0;
            for (int i = 0; i < 8; i++)
            {
                double k = x.C.TurbineConductanceRatio / tr;
                p = (1 + k * tail) / (1 + k);
                double next = Math.Pow(p, -.5 * e);
                x.FlowError = Math.Sqrt(tr / next) - 1;
                tr = next;
                if (Math.Abs(x.FlowError) < 1e-7) break;
            }
            x.PiH = 1 / Math.Sqrt(p);
            x.PiL = piT / x.PiH;
            x.T46 = x.T45 = tr * x.T4;
            return Math.Abs(x.FlowError) < .0001 && x.T45 > x.T5 && x.T45 < x.T4;
        }

        private static double GroupRise(CompressorChart map, double etaD, double speed, double flow,
            double t, double p, out double nc, out double wc, out double pr)
        {
            nc = speed * Math.Sqrt(map.DesignTt / t);
            wc = CorrectedFlow(flow, t, p);
            // Bound the loading coefficient beyond the synthetic flow window.
            // Retain the speed head law there, but never publish a clipped eta.
            double wcBase = map.ReferenceFlow(nc);
            double phi = wc / wcBase;
            if (map.Radial != null)
            {
                double clipped = Math.Max(map.Radial.Surge(nc), Math.Min(map.Radial.Choke(nc, map.DesignWc), phi));
                double rise;
                pr = map.Radial.Point(nc, clipped, out rise).Pr;
                // Reduced speed and flow use the map reference temperature.
                return rise * t / map.DesignTt;
            }
            double bounded = Math.Max(map.PhiStall, Math.Min(map.PhiChoke, phi));
            if (map.Vigv)
            {
                bounded = Math.Max(map.SurgeAt(nc).Wc, Math.Min(map.ChokeAt(nc).Wc, wc)) / wcBase;
            }
            MapPoint q = map.PointAt(nc, bounded);
            pr = q.Pr;
            double g = Gas.Gamma(t);
            return t * (Math.Pow(pr, (g - 1) / (g * (etaD * q.Eta / map.DesignEta))) - 1);
        }

        private static TwinPoint EvaluateTwin(ref TwinInput x, double low, double high, double intermediate = 0)
        {
            var y = new TwinPoint();
            var c = x.C;
            double fanNc = low * x.FanCorrection;
            // Compare bypass and core corrected-flow fractions at the splitter.
            y.Bpr = Math.Min(x.MaxBpr, c.Bpr * FanMap.FlowFrac(fanNc) / x.FlowFraction);
            y.Fpr = FanMap.PressureRatio(c.FprD, fanNc);
            y.T2 = y.Fpr > 1 ? x.T1 * Math.Pow(y.Fpr, x.FanExponent) : x.T1;
            // Above the calibrated speed range, additional work heats the
            // stream without increasing the usable fan pressure ratio.
            if (fanNc > x.FanLimit) y.Fpr = FanMap.PressureRatio(c.FprD, x.FanLimit);
            double p2 = x.P1 * y.Fpr;
            double dl = 0;
            y.Lpr = 1;
            y.B.NcLow = fanNc;
            y.B.ThreeSpool = x.Three;
            y.B.NIntermediate = intermediate;
            y.B.PiIpt = x.PiI;
            y.B.T46 = x.T46;
            if (c.LpcMap != null)
                dl = GroupRise(c.LpcMap, c.LowEta, x.Three ? intermediate : low, x.Flow, y.T2, p2, out y.B.NcLow, out y.LowWc, out y.Lpr);
            double t25 = y.T2 + dl;
            double dh = GroupRise(c.HpcMap, c.HighEta, high, x.Flow, t25, p2 * y.Lpr,
                out y.B.NcHigh, out y.HighWc, out y.Hpr);
            y.T3 = t25 + dh;
            double rise = Math.Max(x.T4 - y.T3, 0);
            y.Far = Gas.Cp(y.T3) * rise / (Gas.LhvJet * c.BurnerEta - Gas.Cp(x.T4) * rise);
            double hot = x.Flow * (1 + y.Far) * Gas.Cp(x.T4);
            y.B.NLow = low;
            y.B.NHigh = high;
            y.B.T45 = x.T45;
            y.B.PiHpt = x.PiH;
            y.B.PiLpt = x.PiL;
            y.B.FlowResidual = x.FlowError;
            y.B.HptPower = hot * (x.T4 - x.T45);
            if (x.Three) y.B.IptPower = x.Flow * (1 + y.Far) * Gas.Cp(x.T45) * (x.T45 - x.T46);
            y.B.LptPower = x.Flow * (1 + y.Far) * Gas.Cp(x.T46) * (x.T46 - x.T5);
            y.B.AccessoryPower = x.Flow * x.Accessory;
            y.B.FanPower = x.Flow * (1 + y.Bpr) * Gas.Cp(y.T2) * (y.T2 - x.T1) / (x.GearEta * x.Mechanical);
            y.B.LpcPower = x.Flow * .5 * (Gas.Cp(y.T2) + Gas.Cp(t25)) * dl / x.Mechanical;
            y.B.HpcPower = x.Flow * .5 * (Gas.Cp(t25) + Gas.Cp(y.T3)) * dh / x.Mechanical;
            return y;
        }

        private static bool TryTwin(EngineDesignData d, DesignConstants c, OffDesignResult r,
            double pt1, double piT, double seed, out TwinPoint y)
        {
            y = default(TwinPoint);
            if (!(c.TurbineConductanceRatio > 0) || c.HpcMap == null ||
                !c.RpmDesign.ContainsKey(d.Hpt.Shaft) || !c.RpmDesign.ContainsKey(d.Lpt.Shaft) ||
                (d.Lpc.Stages > 0 && c.LpcMap == null)) return false;
            bool three = c.IntermediateConductanceRatio > 0;
            if (three && !c.RpmDesign.ContainsKey(d.Ipt.Shaft)) return false;
            r.Twin.ThreeSpool = three;
            r.Twin.Attempted = true;
            double gamma = Gas.Gamma(r.T1);
            double fanEta = c.EtaFanDesign > 0 ? c.EtaFanDesign : d.Tech.FanEtaPol;
            var x = new TwinInput
            {
                Three = three, C = c, T1 = r.T1, P1 = pt1, T4 = r.T4, T5 = r.T5, Flow = r.MdotCore,
                FanExponent = (gamma - 1) / (gamma * fanEta),
                FanCorrection = c.SqrtThetaDesign / Math.Sqrt(r.T1 / T0Sl),
                FanLimit = d.Tech.OverspeedLimit,
                FlowFraction = r.WcFrac,
                MaxBpr = r.IntakeCapacity > 0 ? Math.Max(0, r.IntakeCapacity / r.MdotCore - 1) : double.MaxValue,
                Mechanical = d.Tech.MechEfficiency,
                GearEta = d.HasFan && d.Fan.GearRatio > 1
                    ? (d.Fan.GearEta > 0 ? Math.Min(1, Math.Max(.9, d.Fan.GearEta)) : .995) : 1,
                Accessory = c.AccessoryFrac * Math.Max(0, c.WTurbDesign - Gas.Cp(r.T4) * (r.T4 - r.T5))
            };
            if (!ExpandTwin(ref x, piT) || !MatchTwin(ref x, seed, out y)) return false;
            r.Twin = y.B;
            return true;
        }

        // Damped 2x2 or 3x3 Newton solve. Perturb only the component equations:
        // no recursive whole-cycle solves, dictionaries or diagnostic strings.
        private static bool MatchTwin(ref TwinInput x, double seed, out TwinPoint y)
        {
            const double h = .0001;
            double low = Math.Max(.25, Math.Min(1.15, seed)), high = low;
            double mid = x.Three ? low : 0;
            y = EvaluateTwin(ref x, low, high, mid);
            const int maxSteps = 10;
            for (int i = 0; ; i++)
            {
                y.B.Iterations = Math.Min(i + 1, maxSteps);
                y.B.Attempted = true;
                if (y.Error <= .0001)
                {
                    y.B.Converged = y.Far > 0 && y.Far <= FarRichLimit && y.Lpr >= 1 && y.Hpr > 1;
                    return y.B.Converged;
                }
                // Check the tenth accepted update before falling back.
                if (i == maxSteps) break;
                TwinPoint l = EvaluateTwin(ref x, low + h, high, mid);
                TwinPoint u = EvaluateTwin(ref x, low, high + h, mid);
                double a = (l.B.LowResidual - y.B.LowResidual) / h;
                double b = (u.B.LowResidual - y.B.LowResidual) / h;
                double c = (l.B.HighResidual - y.B.HighResidual) / h;
                double d = (u.B.HighResidual - y.B.HighResidual) / h;
                double lowR = y.B.LowResidual, highR = y.B.HighResidual;
                double e = 0, f = 0, k = 1, midR = 0;
                if (x.Three)
                {
                    // Eliminate the IP row first. Two-spool cases keep the 2x2 solve.
                    var m = EvaluateTwin(ref x, low, high, mid + h);
                    midR = y.B.IntermediateResidual;
                    k = (m.B.IntermediateResidual - midR) / h;
                    if (!(Math.Abs(k) > 1e-9)) return false;
                    e = (l.B.IntermediateResidual - midR) / h;
                    f = (u.B.IntermediateResidual - midR) / h;
                    double g = (m.B.LowResidual - lowR) / (h * k);
                    double jh = (m.B.HighResidual - highR) / (h * k);
                    a -= g * e; b -= g * f; lowR -= g * midR;
                    c -= jh * e; d -= jh * f; highR -= jh * midR;
                }
                double det = a * d - b * c;
                if (!(Math.Abs(det) > 1e-9)) return false;
                double dl = (b * highR - d * lowR) / det;
                double dh = (c * lowR - a * highR) / det;
                double dm = x.Three ? -(midR + e * dl + f * dh) / k : 0;
                double scale = Math.Min(1, .20 / Math.Max(Math.Abs(dm), Math.Max(Math.Abs(dl), Math.Abs(dh))));
                bool accepted = false;
                for (int j = 0; j < 6; j++, scale *= .5)
                {
                    double nl = low + scale * dl, nh = high + scale * dh;
                    if (nl < .1 || nh < .1 || nl > 1.4 || nh > 1.4) continue;
                    double nm = mid + scale * dm;
                    if (x.Three && (nm < .1 || nm > 1.4)) continue;
                    var trial = EvaluateTwin(ref x, nl, nh, nm);
                    if (!(trial.Error < y.Error)) continue;
                    low = nl; high = nh; mid = nm; y = trial;
                    accepted = true;
                    break;
                }
                if (!accepted) break;
            }
            return false;
        }
    }
}
