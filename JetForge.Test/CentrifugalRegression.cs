using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static EngineDesignData RadialExample(bool low, int stages, double diameter)
        {
            var d = new EngineDesignData();
            var spec = low ? d.Lpc : d.Hpc;
            spec.Kind = CompressorKind.Centrifugal;
            spec.Stages = stages;
            spec.TipDiameter = diameter;
            return d;
        }

        private static void RunCentrifugalCases()
        {
            var d = RadialExample(false, 1, .78);
            d.Hpc.HubTipRatio = .48;
            var spec = d.Hpc;
            var wheel = new Centrifugal.Wheel(spec, 0);
            var a = wheel.Solve(440, 300, 150, .87);
            Expect("radial06 欧拉功及能量守恒", Math.Abs(a.Work - 440 * a.ExitSwirl) < 1e-6 &&
                Math.Abs(.5 * (Gas.Cp(300) + Gas.Cp(300 + a.Rise)) * a.Rise / a.Work - 1) < .001, true);
            var copy = spec.Clone();
            copy.PrewhirlDeg = 15;
            var pre = new Centrifugal.Wheel(copy, 0).Solve(440, 300, 150, .87);
            Expect("radial06 顺向预旋降低轮功", pre.Work < a.Work && pre.PressureRatio < a.PressureRatio, true);
            copy = spec.Clone();
            copy.DiffuserRecovery = .65;
            var loss = new Centrifugal.Wheel(copy, 0).Solve(440, 300, 150, .87);
            Expect("radial06 扩压器损失不改变总温", loss.Rise == a.Rise && loss.PressureRatio < a.PressureRatio, true);
            copy = spec.Clone();
            copy.BacksweepDeg = 40;
            Expect("radial06 增大后弯角降低做功", new Centrifugal.Wheel(copy, 0).Solve(440, 300, 150, .87).Work < a.Work, true);
            copy = spec.Clone();
            copy.ImpellerBlades = 24;
            Expect("radial06 更多叶片降低滑移损失", new Centrifugal.Wheel(copy, 0).Slip > wheel.Slip, true);

            var narrow = RadialExample(false, 1, .50);
            var restricted = EngineNetwork.SolveDesign(narrow);
            var full = EngineNetwork.SolveDesign(d);
            var reference = CompressorChart.DesignChart(d, false, d.Tech);
            var small = CompressorChart.DesignChart(narrow, false, narrow.Tech);
            Expect("radial06 进口限流向上游传播", restricted.Result.CompressorFlowLimited &&
                restricted.Result.MdotAir < full.Result.MdotAir &&
                Math.Abs(restricted.Result.MdotAir - restricted.HpcInlet.MassFlow * (1 + restricted.Result.Bpr)) < 1e-6, true);
            Expect("radial06 同轴涡轮与轮缘限速", reference.DesignTipSpeed > small.DesignTipSpeed &&
                reference.DesignPr > small.DesignPr && reference.DesignTipSpeed <= Centrifugal.RimLimit(d.Tech), true);
            Console.WriteLine("radial06 D2 .50/.78 m | rim {0:F1}/{1:F1} m/s | HP PR {2:F3}/{3:F3} | OPR {4:F3}/{5:F3}",
                small.DesignTipSpeed, reference.DesignTipSpeed, small.DesignPr, reference.DesignPr, restricted.Result.Opr, full.Result.Opr);
            var fast = RadialExample(false, 1, 1.2);
            var rpm = Cycle.DesignShaftSpeeds(fast, 288.15)[fast.Hpc.Shaft];
            Expect("radial06 诱导轮进口马赫数约束", Math.Abs(Cycle.TipSpeed(fast.Hpc.EyeDiameter, rpm)
                / Gas.SoundSpeed(288.15) - fast.Tech.MaxTipMachComp) < 1e-8, true);
            fast.Hpc.EyeRatio = .65;
            rpm = Cycle.DesignShaftSpeeds(fast, 288.15)[fast.Hpc.Shaft];
            Expect("radial06 设计转速遵守叶轮独立上限", Math.Abs(Cycle.TipSpeed(1.2, rpm) - Centrifugal.RimLimit(fast.Tech)) < .001, true);
            var stamp = RefreshStamps.EnginePerformance(d);
            spec.BacksweepDeg = 32;
            var revised = CompressorChart.DesignChart(d, false, d.Tech);
            Expect("radial06 参数使缓存失效", stamp != RefreshStamps.EnginePerformance(d) && reference != revised &&
                revised.DesignPr < reference.DesignPr, true);
            spec.BacksweepDeg = 22;
            var node = new ConfigNode("DESIGN");
            d.Save(node);
            foreach (var key in new[]{"eyeRatio", "backsweep", "impellerBlades", "prewhirl", "diffuserRecovery"})
                node.GetNode("HPC").RemoveValues(key);
            var legacy = EngineDesignData.Load(node);
            Expect("radial06 旧存档补充气动默认值", legacy.Hpc.Radial && legacy.Hpc.ImpellerBlades == 16 &&
                legacy.Hpc.EyeRatio == .78 && legacy.Hpc.DiffuserRecovery == .85, true);

            var both = d.Clone();
            both.Lpc.Kind = CompressorKind.Centrifugal;
            both.Lpc.Stages = 1;
            both.Lpc.TipDiameter = .79;
            both.Lpc.HubTipRatio = .52;
            var stepped = RadialExample(false, 2, .5);
            stepped.Hpc.StageTip.AddRange(new[] { .62, .42 });
            stepped.Hpc.StagePsi.AddRange(new[] { .9, 1.1 });
            var elevated = d.Clone();
            elevated.DesignAlt = 5000;
            elevated.DesignMach = .6;
            Expect("radial07 分流只取前级进口", d.BypassRatio() == narrow.BypassRatio() &&
                both.CoreFlowDiameter == both.Lpc.EyeDiameter, true);
            Expect("radial07 风扇换算流量过限连续", Math.Abs(FanMap.FlowFrac(1.150001) - FanMap.FlowFrac(1.149999)) < 1e-5 &&
                FanMap.FlowFrac(1.5) <= 1.15, true);
            var offset = OffDesign.DeriveDesignConstants(elevated);
            Expect("radial07 高空设计点转速一致", Math.Abs(offset.RpmDesign[elevated.Hpc.Shaft] - offset.HpcMap.DesignN) < .01, true);
            var two = OffDesign.Solve(both, 0, 0, 1);
            Expect("radial07 两根轴同时使用离心级", two.Twin.Balanced && two.Hpc.OnMap && two.Lpc.OnMap &&
                Math.Abs(two.Opr - two.Fpr * two.Lpc.Point.Pr * two.Hpc.Point.Pr) < 1e-8, true);
            var cases = new[] { narrow, d, RadialExample(false, 2, .50), RadialExample(true, 1, .62),
                RadialExample(true, 2, .62), both, stepped, elevated };
            var samples = new long[cases.Length * 5 * 4 * 21];
            int calls = 0, matched = 0, balanced = 0, onMap = 0;
            double time = 0, error = 0, power = 0;
            bool bounds = true, curves = true;
            var sw = new System.Diagnostics.Stopwatch();
            foreach (var design in cases)
            {
                bool low = design.Lpc.Radial;
                var c = OffDesign.DeriveDesignConstants(design);
                var chart = low ? c.LpcMap : c.HpcMap;
                string why;
                curves &= chart.IsCentrifugal && chart.SelfCheck(out why) && chart.Lines.Count == 15 &&
                    chart.DesignEta > .5 && chart.DesignEta < 1 && Math.Abs(chart.PointAt(1, 1).Eta - chart.DesignEta) < 1e-8;
                foreach (var line in chart.Lines)
                {
                    bounds &= line.Surge.Wc < line.Choke.Wc &&
                        chart.FlagsOf(line.Nc, line.Surge.Wc * .99) == CompressorChart.ChartFlags.FlowLeftOfStall &&
                        chart.FlagsOf(line.Nc, line.Choke.Wc * 1.01) == CompressorChart.ChartFlags.FlowRightOfChoke;
                    foreach (var point in line.Points)
                        curves &= point.Pr > 1 && point.Eta > 0 && point.Eta <= 1;
                }
                var sweep = new PerformanceSweep(design, null);
                var cruise = sweep.At(11000, .85, 1, false);
                var top = sweep.Line(11000, .85, false)[PerformanceSweep.Steps];
                curves &= cruise.Solved && top.Solved && cruise.NetThrust == top.NetThrust;
                foreach (double alt in new double[] { 0, 3000, 8000, 11000, 15000 })
                foreach (double mach in new[] { 0d, .5, .85, 1.4 })
                for (int i = 0; i <= 20; i++)
                {
                    sw.Restart();
                    var r = OffDesign.Solve(design, alt, mach, i / 20.0, 0, c);
                    sw.Stop();
                    samples[calls++] = sw.ElapsedTicks;
                    time += sw.ElapsedTicks;
                    if (!r.Ok || !r.Converged || !r.Twin.Converged) continue;
                    matched++;
                    var op = low ? r.Lpc : r.Hpc;
                    if (r.Twin.Balanced) balanced++;
                    power = Math.Max(power, Math.Max(Math.Abs(r.Twin.LowResidual), Math.Abs(r.Twin.HighResidual)));
                    if (!op.OnMap)
                    {
                        bounds &= !r.Twin.Balanced && (!op.Valid || double.IsNaN(op.Point.Eta));
                        continue;
                    }
                    onMap++;
                    CompressorChart.ChartFlags flags;
                    var q = chart.Query(op.Point.Nc, op.Point.Wc, out flags);
                    error = Math.Max(error, Math.Abs(q.Pr - op.Point.Pr));
                    bounds &= flags == CompressorChart.ChartFlags.None && Math.Abs(q.Eta - op.Point.Eta) < 1e-9;
                }
            }
            Array.Sort(samples);
            double ms = 1000d / System.Diagnostics.Stopwatch.Frequency;
            Console.WriteLine("radial06 {0} calls, matched {1}, balanced {2}, on map {3}, max PR error {4:E3}, max power residual {5:E3}",
                calls, matched, balanced, onMap, error, power);
            Console.WriteLine("radial06 mean {0:F3} ms P95 {1:F3} ms", time * ms / calls, samples[(int)(calls * .95) - 1] * ms);
            Expect("radial06 设计点与转速线自检", curves, true);
            Expect("radial06 双轴收敛与容量检查", matched == calls && balanced > calls * .8 && power <= .0001, true);
            Expect("radial06 图内压力与效率及图外标记", onMap > calls * .8 && bounds && error < 1e-8, true);
        }
    }
}
