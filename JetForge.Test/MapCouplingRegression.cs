using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunTwinCases()
        {
            int count = 0, roots = 0, valid = 0, limited = 0, separated = 0;
            double powerError = 0, flowError = 0;
            bool consistent = true, bounded = true, fallback = true, stableMatched = true;
            var watch = new System.Diagnostics.Stopwatch();
            long[] timing = new long[4 * 7 * 8 * 21];
            foreach (string name in new[] { "JF-1", "RD-33", "J57", "GTF1100" })
            {
                var design = name == "JF-1" ? new EngineDesignData() : Presets.Build(name);
                var dc = OffDesign.DeriveDesignConstants(design);
                var first = OffDesign.Solve(design, 0, 0, 1, 0, dc);
                var again = OffDesign.Solve(design, 0, 0, 1, 0, dc);
                consistent &= first.Twin.Converged && first.NetThrust == again.NetThrust;
                foreach (double alt in new double[] { 0, 3000, 7000, 11000, 16000, 20000, 25000 })
                foreach (double mach in new[] { 0d, .5, .85, 1, 1.15, 1.5, 2, 2.5 })
                for (int i = 0; i <= 20; ++i)
                {
                    watch.Restart();
                    var r = OffDesign.Solve(design, alt, mach, i / 20.0, 0, dc);
                    watch.Stop();
                    timing[count++] = watch.ElapsedTicks;
                    var b = r.Twin;
                    if (!b.Converged)
                    {
                        Console.WriteLine($"spool04 fallback {name} {alt}m M{mach} cmd={i / 20.0:F2} T4={r.T4:F0} FAR={r.Far:F5}");
                        if (r.Far >= dc.LeanFar && r.Far <= dc.RichFar) stableMatched = false;
                        fallback &= b.Attempted && !b.Balanced && r.Warnings.Count > 0;
                        continue;
                    }
                    roots++;
                    if (b.Balanced) valid++;
                    else limited++;
                    if (Math.Abs(b.NHigh - b.NLow) > .01) separated++;
                    powerError = Math.Max(powerError, Math.Max(Math.Abs(b.LowResidual), Math.Abs(b.HighResidual)));
                    flowError = Math.Max(flowError, Math.Abs(b.FlowResidual));
                    consistent &= r.Ok && r.Converged && b.T45 < r.T4 && b.T45 > r.T5 &&
                        Math.Abs(b.PiHpt * b.PiLpt * r.P5 - r.P3 * dc.BurnerSigma * dc.DuctEtaCore * dc.DuctEtaExhaust) < .001 * r.P3 &&
                        Math.Abs(r.Rpm[design.Lpt.Shaft] / dc.RpmDesign[design.Lpt.Shaft] - b.NLow) < 1e-8 &&
                        Math.Abs(r.Rpm[design.Hpt.Shaft] / dc.RpmDesign[design.Hpt.Shaft] - b.NHigh) < 1e-8 &&
                        Math.Abs(r.MdotAir - r.MdotCore * (1 + r.Bpr)) < 1e-6;
                    if (b.Balanced)
                        bounded &= r.WHpt <= 1.002 * r.CapHpt && r.WLpt <= 1.002 * r.CapLpt &&
                            r.MdotCore * (1 + r.Far) <= 1.002 * Gas.ChokedFlow(r.A8Used, r.P5, r.T7, 0);
                }
            }
            Array.Sort(timing);
            double ticks = 0;
            foreach (long t in timing) ticks += t;
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Console.WriteLine("spool04 count {0} roots {1} balanced {2} limited {3} maxPower {4:E3} maxFlow {5:E3}",
                count, roots, valid, limited, powerError, flowError);
            Console.WriteLine("spool04 mean {0:F3} ms p95 {1:F3} ms", ticks / count * ms, timing[(int)(count * .95)] * ms);
            Expect("spool04 双轴扫点及回退标记", roots >= count * .995 && fallback && valid > count / 2, true);
            Expect("spool04 燃烧范围内的扫点均完成分轴匹配", stableMatched, true);
            Expect("spool04 功率与串联流量残差", powerError <= .0001 && flowError <= .0001, true);
            Expect("spool04 分轴转速及站位闭合", consistent && separated > count / 3, true);
            Expect("spool04 受限点不标为平衡", limited > 0 && bounded, true);
            var single = OffDesign.Solve(Presets.Build("J85"), 0, 0, 1);
            Expect("spool04 单轴保留原循环", !single.Twin.Attempted && single.Ok, true);
            var baseline = new EngineDesignData();
            var sample = OffDesign.Solve(baseline, 0, 0, 1);
            var shafts = TorqueBalance.Build(baseline, sample, null);
            Expect("spool04 逐轴转矩按实际功率闭合", sample.Twin.Balanced && TorqueBalance.AllBalanced(shafts, .1), true);
            var bench = EngineBench.Point(baseline, 0, 0, 1);
            Expect("spool04 测试台功率一致", bench.Twin.Balanced &&
                Math.Abs(bench.Twin.HighLoad - sample.WHpt) < .01 && bench.Line().Contains("MW"), true);
        }

        private static void RunMapCouplingCases()
        {
            RunTwinCases();
            Console.WriteLine("== Compressor map coupling ==");
            var d = new EngineDesignData();
            var c = OffDesign.DeriveDesignConstants(d);
            var s = new PerformanceSweep(d, null);
            var ground = s.Line(0, 0, false);
            var cruise = s.Line(11000, .85, false);
            int checkedPoints = 0;
            bool margins = true, split = true, matched = true;
            for (int i = 0; i <= PerformanceSweep.Steps; i++)
            {
                var p = cruise[i];
                var r = OffDesign.Solve(d, 11000, .85, (double)i / PerformanceSweep.Steps, 0, c);
                if (!p.Solved) continue;
                if (r.NetThrust > 1)
                    matched &= Math.Abs(p.Value(PerformanceMetric.Thrust, true) * 1000 - r.NetThrust) < 1e-6;
                if (!p.Low.Valid || !p.High.Valid) continue;
                checkedPoints++;
                split &= Math.Abs(p.Low.Point.Pr * p.High.Point.Pr * r.Fpr - r.Opr) < 1e-6;
                margins &= Math.Abs(p.Value(PerformanceMetric.SurgeMargin, false) - c.HpcMap.SurgeMargin(r.Hpc.Point)) < 1e-6
                    && Math.Abs(p.Value(PerformanceMetric.ChokeMargin, true) - c.LpcMap.ChokeMargin(r.Lpc.Point)) < 1e-6;
            }
            Expect("map02 参考线与巡航线有不同工作点", ground[20].High.Valid && cruise[20].High.Valid &&
                Math.Abs(ground[20].High.Point.Wc - cruise[20].High.Point.Wc) > .01, true);
            Expect("map02 高低压级组串联压比闭合", checkedPoints >= 3 && split, true);
            Expect("map02 工作线和热力图共用求解值", margins && matched && checkedPoints >= 3, true);
            var before = OffDesign.Solve(d, 0, 0, 1, 0, c);
            c.LpcMap = c.HpcMap = null;
            var fallback = OffDesign.Solve(d, 0, 0, 1, 0, c);
            Expect("map02 特性图反馈改变循环压比和推力", before.MapEfficiencyFactor < 1 &&
                Math.Abs(before.Opr - fallback.Opr) > 1e-5 && Math.Abs(before.NetThrust - fallback.NetThrust) > .01, true);
            Expect("map02 图外效率缺测", double.IsNaN(ground[0].Value(PerformanceMetric.Efficiency, true)), true);
            var turbo = new PerformanceSweep(Presets.Build("RD-33"), null);
            var single = turbo.At(0, 0, 1, false);
            Expect("map02 无低压级组时缺测", turbo.Chart(true) == null && single.High.OnMap &&
                double.IsNaN(single.Value(PerformanceMetric.PressureRatio, true)), true);
            Expect("map02 效率以百分比显示", Math.Abs(single.Value(PerformanceMetric.Efficiency, false)
                - 100 * single.High.Point.Eta) < 1e-8, true);
            var sea = s.At(0, .85, 1, false);
            Expect("map02 保持马赫数只改变高度", sea.High.Valid && cruise[20].High.Valid &&
                Math.Abs(sea.High.Point.Pr - cruise[20].High.Point.Pr) > .01, true);
            Expect("map02 保持高度只改变马赫数", sea.High.Valid && ground[20].High.Valid &&
                Math.Abs(sea.High.Point.Wc - ground[20].High.Point.Wc) > .01, true);
            Expect("map02 未装加力时不改变喷口面积", turbo.At(0, 0, 1, true).NetThrust == single.NetThrust, true);
            var abDesign = Presets.Build("RD-33");
            abDesign.Afterburner.Enabled = true;
            var abSweep = new PerformanceSweep(abDesign, null);
            var wet = abSweep.At(0, 0, 1, true);
            Expect("map02 加力状态传入求解器", wet.Solved && wet.NetThrust > abSweep.At(0, 0, 1, false).NetThrust, true);
            bool nozzleStable = true;
            for (int i = 0; i < 56; i++)
            {
                var transonic = turbo.At(25000.0 * i / 55, 2.5 * 32 / 71, 1, false);
                nozzleStable &= transonic.Solved && transonic.NetThrust > 1;
            }
            Expect("map02 跨声速喷管限流切换仍收敛", nozzleStable && turbo.At(25000.0 * 6 / 55, 10.0 / 71, 1, false).Solved, true);
            var units = new System.Collections.Generic.List<IntakeUnit> {
                new IntakeUnit(new IntakeSpec { Kind = IntakeKind.Axial, CaptureDiameter = .9, ThroatRatio = .8 }, .5, "A")
            };
            var intake = IntakeInstall.Aggregate(units, d.Tech, 500, .2);
            var installed = new PerformanceSweep(d, intake);
            var sample = installed.At(2500, .7, .9, false);
            var compare = OffDesign.Solve(d, 2500, .7, .9, install: IntakeInstall.Aggregate(units, d.Tech, 500, .2));
            Expect("map02 装机快照不修改飞行进气道", sample.Solved && compare.Ok &&
                Math.Abs(sample.NetThrust - compare.NetThrust) < 1e-6 && intake.Altitude == 500 && intake.Mach == .2, true);
            var outside = new PerformancePoint { Solved = true, High = new CompressorReading {
                Valid = true, Flags = CompressorChart.ChartFlags.FlowRightOfChoke, Choke = -2.3 } };
            Expect("map02 越界保留负裕度且不显示效率", outside.Value(PerformanceMetric.ChokeMargin, false) == -2.3 &&
                double.IsNaN(outside.Value(PerformanceMetric.Efficiency, false)), true);
            d.Burner.ExitTemp = 800;
            Expect("map02 草稿变更不污染已打开的扫描", Math.Abs(s.At(0, 0, 1, false).NetThrust - ground[20].NetThrust) < 1e-6, true);
        }
    }
}
