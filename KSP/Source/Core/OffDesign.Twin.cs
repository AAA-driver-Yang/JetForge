using System;

namespace JetForge.Core
{
    // The residuals refer to the turbine power delivered, not the power ceiling.
    public struct TwinBalance
    {
        public bool Attempted, Converged, FlowLimited, CapacityLimited, CycleInvalid, RadialLimited;
        public bool Balanced => Converged && !FlowLimited && !CapacityLimited && !CycleInvalid && !RadialLimited;
        public int Iterations;
        public double NLow, NHigh; // physical rpm / design rpm
        public double NcLow, NcHigh; // local compressor corrected speed ratios
        public double T45, PiHpt, PiLpt;
        public double HptPower, LptPower, HpcPower, LpcPower, FanPower, AccessoryPower;
        public double LowLoad => FanPower + LpcPower;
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
            if (!c.Ok || d.ShaftCount != 2 || d.Ipt.Stages != 0 ||
                d.Hpt.Stages <= 0 || d.Lpt.Stages <= 0 || d.Hpc.Stages <= 0 ||
                d.Hpc.Shaft != d.Hpt.Shaft || d.Hpt.Shaft == d.Lpt.Shaft ||
                (d.Lpc.Stages > 0 && d.Lpc.Shaft != d.Lpt.Shaft) ||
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
            c.TurbineConductanceRatio = trH * (1 - p45Sq) / (p45Sq - p5Sq);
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
            public double T1, P1, T4, T5, Flow, T45, PiH, PiL, FlowError;
            public double FanEta, GearEta, Accessory, Mechanical, FlowFraction, MaxBpr, FanLimit;
        }

        private struct TwinPoint
        {
            public TwinBalance B;
            public double T2, T3, Fpr, Lpr, Hpr, Bpr, Far, LowWc, HighWc;
            public double Error => Math.Max(Math.Abs(B.LowResidual), Math.Abs(B.HighResidual));
        }

        // Solve inter-turbine pressure at the same gas flow. Pressure squared
        // is normalized by P4². The short fixed point loop corrects T45/T4.
        private static bool ExpandTwin(ref TwinInput x, double piT)
        {
            if (!(piT > 1.00001 && x.T4 > x.T5 && x.T5 > 0)) return false;
            double e = Math.Log(x.T5 / x.T4) / Math.Log(piT);
            double tail = 1 / (piT * piT);
            double tr = 1 - x.C.ShareHpt * (1 - x.T5 / x.T4);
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
            x.T45 = tr * x.T4;
            return Math.Abs(x.FlowError) < .0001 && x.T45 > x.T5 && x.T45 < x.T4;
        }

        private static double GroupRise(CompressorChart map, double etaD, double speed, double flow,
            double t, double p, out double nc, out double wc, out double pr)
        {
            nc = speed * Math.Sqrt(map.DesignTt / t);
            wc = CorrectedFlow(flow, t, p);
            // Bound the loading coefficient beyond the synthetic flow window.
            // Retain the speed head law there, but never publish a clipped eta.
            double phi = wc / (map.ReferenceFlow(nc));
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
                double wcBase = map.ReferenceFlow(nc);
                bounded = Math.Max(map.SurgeAt(nc).Wc, Math.Min(map.ChokeAt(nc).Wc, wc)) / wcBase;
            }
            MapPoint q = map.PointAt(nc, bounded);
            pr = q.Pr;
            double g = Gas.Gamma(t);
            return t * (Math.Pow(pr, (g - 1) / (g * (etaD * q.Eta / map.DesignEta))) - 1);
        }

        private static TwinPoint EvaluateTwin(ref TwinInput x, double low, double high)
        {
            var y = new TwinPoint();
            var c = x.C;
            double fanNc = low * c.SqrtThetaDesign / Math.Sqrt(x.T1 / T0Sl);
            // Compare bypass and core corrected-flow fractions at the splitter.
            y.Bpr = Math.Min(x.MaxBpr, c.Bpr * FanMap.FlowFrac(fanNc) / x.FlowFraction);
            y.Fpr = FanMap.PressureRatio(c.FprD, fanNc);
            double g = Gas.Gamma(x.T1);
            y.T2 = x.T1 * Math.Pow(y.Fpr, (g - 1) / (g * x.FanEta));
            // Above the calibrated speed range, additional work heats the
            // stream without increasing the usable fan pressure ratio.
            if (fanNc > x.FanLimit) y.Fpr = FanMap.PressureRatio(c.FprD, x.FanLimit);
            double p2 = x.P1 * y.Fpr;
            double dl = 0;
            y.Lpr = 1;
            if (c.LpcMap != null)
                dl = GroupRise(c.LpcMap, c.LowEta, low, x.Flow, y.T2, p2, out y.B.NcLow, out y.LowWc, out y.Lpr);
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
            y.B.LptPower = x.Flow * (1 + y.Far) * Gas.Cp(x.T45) * (x.T45 - x.T5);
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
            r.Twin.Attempted = true;
            var x = new TwinInput
            {
                C = c, T1 = r.T1, P1 = pt1, T4 = r.T4, T5 = r.T5, Flow = r.MdotCore,
                FanEta = c.EtaFanDesign > 0 ? c.EtaFanDesign : d.Tech.FanEtaPol,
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

        // Damped 2x2 Newton solve. Perturb only the component equations:
        // no recursive whole-cycle solves, dictionaries or diagnostic strings.
        private static bool MatchTwin(ref TwinInput x, double seed, out TwinPoint y)
        {
            const double h = .0001;
            double low = Math.Max(.25, Math.Min(1.15, seed)), high = low;
            y = EvaluateTwin(ref x, low, high);
            for (int i = 0; i < 10; i++)
            {
                y.B.Iterations = i + 1;
                y.B.Attempted = true;
                if (y.Error <= .0001)
                {
                    y.B.Converged = y.Far > 0 && y.Far <= FarRichLimit && y.Lpr >= 1 && y.Hpr > 1;
                    return y.B.Converged;
                }
                TwinPoint l = EvaluateTwin(ref x, low + h, high);
                TwinPoint u = EvaluateTwin(ref x, low, high + h);
                double a = (l.B.LowResidual - y.B.LowResidual) / h;
                double b = (u.B.LowResidual - y.B.LowResidual) / h;
                double c = (l.B.HighResidual - y.B.HighResidual) / h;
                double d = (u.B.HighResidual - y.B.HighResidual) / h;
                double det = a * d - b * c;
                if (!(Math.Abs(det) > 1e-9)) return false;
                double dl = (b * y.B.HighResidual - d * y.B.LowResidual) / det;
                double dh = (c * y.B.LowResidual - a * y.B.HighResidual) / det;
                double scale = Math.Min(1, .20 / Math.Max(Math.Abs(dl), Math.Abs(dh)));
                bool accepted = false;
                for (int j = 0; j < 6; j++, scale *= .5)
                {
                    double nl = low + scale * dl, nh = high + scale * dh;
                    if (nl < .1 || nh < .1 || nl > 1.4 || nh > 1.4) continue;
                    var trial = EvaluateTwin(ref x, nl, nh);
                    if (!(trial.Error < y.Error)) continue;
                    low = nl; high = nh; y = trial;
                    accepted = true;
                    break;
                }
                if (!accepted) break;
            }
            return false;
        }
    }
}
