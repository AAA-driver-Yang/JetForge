using System;

namespace JetForge.Core
{
    /// <summary>Pressure ratio is the cycle demand. Efficiency is only reported inside the map.</summary>
    public struct CompressorReading
    {
        public MapPoint Point;
        public CompressorChart.ChartFlags Flags;
        public double Surge, Choke;
        public bool Valid;
        public bool OnMap { get { return Valid && Flags == CompressorChart.ChartFlags.None; } }
    }

    public enum PerformanceMetric { Thrust, PressureRatio, Efficiency, SurgeMargin, ChokeMargin }

    // Value-only snapshot: the heatmap keeps all five layers without retaining thousands
    // of solver dictionaries. Undefined values never determine a colour scale.
    public struct PerformancePoint
    {
        public CompressorReading Low, High;
        public double NetThrust;
        public double N1, N2;
        public bool TwinAttempted, TwinBalanced;
        public bool Solved;

        public double Value(PerformanceMetric metric, bool low)
        {
            if (!Solved) return double.NaN;
            CompressorReading r = low ? Low : High;
            if (metric == PerformanceMetric.Thrust)
                return NetThrust > 1 ? NetThrust / 1000 : double.NaN;
            if (!r.Valid) return double.NaN;
            switch (metric)
            {
                case PerformanceMetric.PressureRatio: return r.Point.Pr;
                case PerformanceMetric.Efficiency: return r.OnMap ? r.Point.Eta * 100 : double.NaN;
                case PerformanceMetric.SurgeMargin: return r.Surge;
                case PerformanceMetric.ChokeMargin: return r.Choke;
                default: return double.NaN;
            }
        }
    }

    /// <summary>Frozen draft and independent intake state shared by both editor plots.</summary>
    public sealed class PerformanceSweep
    {
        public const int Steps = 20;
        private readonly EngineDesignData _design;
        private readonly IntakeInstall _install;
        private readonly DesignConstants _constants;
        public CompressorChart Chart(bool low) { return low ? _constants.LpcMap : _constants.HpcMap; }

        public PerformanceSweep(EngineDesignData design, IntakeInstall install)
        {
            _design = design.Clone();
            _install = install != null ? install.ForSampling(_design.Tech) : null;
            _constants = OffDesign.DeriveDesignConstants(_design, _install);
        }

        public PerformancePoint At(double altitude, double mach, double throttle, bool afterburner)
        {
            var r = OffDesign.Solve(_design, altitude, mach, throttle, afterburner && _design.Afterburner.Enabled ? 1 : 0, _constants, install: _install);
            if (!r.Ok || !r.Converged || r.Windmill || !GasState.IsFinite(r.NetThrust)) return default(PerformancePoint);
            return new PerformancePoint {
                Solved = true, NetThrust = r.NetThrust, Low = r.Lpc, High = r.Hpc,
                N1 = r.N1Pct, N2 = r.N2Pct, TwinAttempted = r.Twin.Attempted, TwinBalanced = r.Twin.Balanced
            };
        }

        public PerformancePoint[] Line(double altitude, double mach, bool afterburner)
        {
            var line = new PerformancePoint[Steps + 1];
            for (int i = 0; i <= Steps; i++)
                line[i] = At(altitude, mach, (double)i / Steps, afterburner);
            return line;
        }
    }

    public static partial class OffDesign
    {
        private static double CorrectedFlow(double mass, double temperature, double pressure)
        {
            return mass * Math.Sqrt(temperature / CompressorChart.T0Ref) * CompressorChart.P0Ref / pressure;
        }

        // OffDesign solves for total compression work. Allocate its log pressure rise between
        // the two groups in proportion to their mapped rises. Only one speed ratio is solved;
        // the HP inlet needs a local temperature correction after LP compression.
        private static double MatchCompressors(DesignConstants c, OffDesignResult r)
        {
            CompressorChart lp = c.LpcMap, hp = c.HpcMap;
            if ((lp == null && hp == null) || !(r.Fpr > 0 && r.Opr > r.Fpr && r.T2 > 0 && r.P3 > 0 && r.MdotCore > 0))
                return 1;
            double ratio = r.Opr / r.Fpr;
            double p2 = r.P3 / ratio;
            double nc = r.NCorrected / c.NcDesign;
            double wc = CorrectedFlow(r.MdotCore, r.T2, p2);
            if (!(nc > 0 && wc > 0 && GasState.IsFinite(nc) && GasState.IsFinite(wc))) return 1;

            double split = lp == null ? 0 : 1;
            double hpNc = nc, hpWc = wc;
            if (lp != null && hp != null)
            {
                CompressorChart.ChartFlags ignored;
                MapPoint l = lp.Query(nc, wc, out ignored);
                double rise = Math.Log(l.Pr);
                split = Math.Log(lp.DesignPr) / Math.Log(lp.DesignPr * hp.DesignPr);
                double gamma = Gas.Gamma(r.T2);
                // More LP pressure lowers HP corrected flow and raises its mapped pressure
                // ratio. Bracket the split instead of oscillating between both flow limits.
                double lo = 0, hi = 1;
                for (int i = 0; i < 20; i++)
                {
                    double pr = Math.Pow(ratio, split);
                    double tempRatio = Math.Pow(pr, (gamma - 1) / (gamma * l.Eta));
                    hpNc = nc * Math.Sqrt(hp.DesignTt / lp.DesignTt / tempRatio);
                    hpWc = wc * Math.Sqrt(tempRatio) / pr;
                    double total = rise + Math.Log(hp.Query(hpNc, hpWc, out ignored).Pr);
                    if (!(total > 0)) return 1;
                    double next = rise / total;
                    if (Math.Abs(next - split) < 1e-5 || i == 19) break;
                    if (next > split) lo = split;
                    else hi = split;
                    split = (lo + hi) / 2;
                }
            }
            double lpPr = Math.Pow(ratio, split);
            double lf = MapFactor(lp, nc, wc, lpPr, out r.Lpc);
            double hf = MapFactor(hp, hpNc, hpWc, ratio / lpPr, out r.Hpc);
            return split * lf + (1 - split) * hf;
        }

        private static double MapFactor(CompressorChart chart, double nc, double wc, double pr,
            out CompressorReading reading)
        {
            reading = default(CompressorReading);
            if (chart == null || !(pr > 1 && nc > 0 && wc > 0)) return 1;
            CompressorChart.ChartFlags flags;
            MapPoint q = chart.Query(nc, wc, out flags);
            reading.Flags = flags;
            // Preserve the calibrated speed loss. A clipped lookup is not a measured
            // efficiency: fall back to that speed law outside the map. Blend over one
            // sample interval near the edge to avoid a jump as the inlet starts limiting.
            double factor = 1;
            if (flags == CompressorChart.ChartFlags.None)
            {
                double peak = chart.PointAt(nc, chart.DesignPhi).Eta;
                double left = chart.SurgeAt(nc).Wc, right = chart.ChokeAt(nc).Wc;
                double edge = Math.Min(wc - left, right - wc) / Math.Max(right - left, 1e-9);
                double weight = Math.Min(1, edge * (chart.Lines[0].Points.Count - 1));
                double speedEdge = Math.Min(nc - chart.NcMin, chart.NcMax - nc);
                weight = Math.Min(weight, speedEdge / (chart.Lines[1].Nc - chart.NcMin));
                if (peak > 0) factor += weight * (q.Eta / peak - 1);
            }
            double phi = wc / (chart.ReferenceFlow(nc));
            if (nc >= chart.NcMin && nc <= chart.NcMax &&
                (flags == CompressorChart.ChartFlags.None || (phi >= (chart.IsCentrifugal ? .6 : .75) && phi <= 1.30)))
            {
                reading.Point = new MapPoint(nc, wc, pr, flags == CompressorChart.ChartFlags.None ? q.Eta : double.NaN);
                reading.Surge = chart.SurgeMargin(reading.Point);
                reading.Choke = chart.ChokeMargin(reading.Point);
                reading.Valid = GasState.IsFinite(reading.Surge) && GasState.IsFinite(reading.Choke);
            }
            return factor;
        }
    }
}
