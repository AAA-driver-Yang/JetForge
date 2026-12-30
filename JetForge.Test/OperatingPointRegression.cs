using System;
using JetForge.Core;
namespace JetForge.Test
{
    internal static partial class Program
    {
        private static EngineDesignData MultiShaft(int shafts)
        {
            var d = new EngineDesignData();
            if (shafts == 2) d.Lpc.Stages = 0;
            else {
                d.ShaftCount = 3;
                d.Fan.Shaft = 1;
                d.Lpc.Stages = 3; d.Lpc.TipDiameter = .78; d.Lpc.Shaft = 2;
                d.Hpc.Stages = 6; d.Hpc.TipDiameter = .52; d.Hpc.Shaft = 3;
                d.Hpt.Shaft = 3;
                d.Ipt.Stages = 1; d.Ipt.TipDiameter = .70; d.Ipt.Shaft = 2;
                d.Lpt.Stages = 3; d.Lpt.Shaft = 1;
            }
            return d;
        }
        private static void RunStockCapacity()
        {
            var d = new EngineDesignData();
            var face = d.EngineFaceDiameter();
            var linear = StockIntakeBridge.CurveOf(new[] { 0d, 1, 2, 4, 8 }, new[] { .85, 1, .95, .5, .01 });
            Func<double, double> ramp = m => m >= 2 && m <= 4
                ? StockIntakeBridge.CurveSegment((m - 2) / 2, 2, .95, .5, -.08751557, -.4034287)
                : linear(m);
            var ring = StockIntakeBridge.CurveOf(new[] { 1d, 1.5, 2.5, 3.5 }, new[] { 1d, .9, .45, .1 });
            foreach (var part in new[] {
                (id:"CircularIntake", area:.006, mouth:.663, curve:ring),
                (id:"ramAirIntake", area:.0074, mouth:1.25, curve:ramp),
                (id:"shockConeIntake", area:.0075, mouth:1.25, curve:(Func<double,double>)null),
                (id:"airScoop", area:.0031, mouth:0d, curve:ring),
                (id:"IntakeRadialLong", area:.001, mouth:0d, curve:ramp),
                (id:"miniIntake", area:.001, mouth:0d, curve:ring)
            })
            {
                IntakeKind kind;
                bool stock = StockIntakeBridge.StockKind(part.id, out kind);
                var before = StockIntakeBridge.UnitOf(part.area, 1, part.id, face, part.mouth, part.curve == ramp ? linear : part.curve, part.id);
                var after = StockIntakeBridge.StockUnit(kind, part.area, part.id, face, part.curve, part.id, 0);
                var a = IntakeInstall.Aggregate(new[] { before }, d.Tech, 0, 0);
                var b = IntakeInstall.Aggregate(new[] { after }, d.Tech, 0, 0);
                var pair = IntakeInstall.Aggregate(new[] { after, after }, d.Tech, 0, 0);
                var oldPoint = OffDesign.Solve(d, 0, 0, 1, 0, OffDesign.DeriveDesignConstants(d, a), install: a);
                var newPoint = OffDesign.Solve(d, 0, 0, 1, 0, OffDesign.DeriveDesignConstants(d, b), install: b);
                var two = OffDesign.Solve(d, 0, 0, 1, 0, OffDesign.DeriveDesignConstants(d, pair), install: pair);
                var single = b.ToSolution(0, 0, d.EngineFaceArea(), d.EngineFaceMach());
                var both = pair.ToSolution(0, 0, d.EngineFaceArea(), d.EngineFaceMach());
                Console.WriteLine($"Stock {part.id} capacity {a.AvailableMassFlow:F2} -> {single.AvailableMassFlow:F2} kg/s engine {oldPoint.MdotAir:F2} -> {newPoint.MdotAir:F2} pair {two.MdotAir:F2}");
                Expect(part.id + " 原版供气提升且不超过发动机进口上限", stock && newPoint.Ok && two.Ok &&
                    single.AvailableMassFlow > a.AvailableMassFlow * 1.15 && newPoint.MdotAir >= oldPoint.MdotAir &&
                    two.MdotAir >= newPoint.MdotAir * .999 && two.MdotAir <= both.EngineFaceCapMassFlow * 1.001 &&
                    Math.Abs(both.AvailableMassFlow - 2 * single.AvailableMassFlow) < 1e-6, true);
                var fast = b.ToSolution(10000, 2.5);
                var originalFast = a.ToSolution(10000, 2.5);
                Expect(part.id + " M2.5 供气能力提升", fast.AvailableMassFlow > originalFast.AvailableMassFlow, true);
                Expect(part.id + " 高速按原版曲线折算", fast.Valid && fast.AvailableMassFlow > 0 &&
                    Math.Abs(fast.CaptureArea - single.CaptureArea * after.SupplyAt(2.5) / after.SupplyAt(0)) < 1e-6, true);
            }
            IntakeKind check;
            Expect("未知进气道保留通用换算", !StockIntakeBridge.StockKind("Custom", out check), true);
            Check("斜板 M3 按原版斜率插值", StockIntakeBridge.CurveSegment(.5, 2, .95, .5, -.08751557, -.4034287),
                .8039782825, 1e-7);
            var closed = StockIntakeBridge.StockUnit(IntakeKind.Axial, .006, "closed", face, m => 0, "closed", 0);
            var off = IntakeInstall.Aggregate(new[] { closed }, d.Tech, 0, 0);
            Expect("原版关断后不切换到机内进气", off.Present && !off.Valid && off.AvailableMassFlow == 0, true);
        }

        private static void RunOperatingPoints()
        {
            RunStockCapacity();
            var engine = new EngineDesignData();
            var spec = new IntakeSpec { Kind = IntakeKind.Axial, CaptureDiameter = .40, ThroatRatio = .85 };
            var duct = new IntakeUnit(spec, .35, "mirror");
            var single = IntakeInstall.Aggregate(new[] { duct }, engine.Tech, 0, 0);
            var pair = IntakeInstall.Aggregate(new[] { duct, duct }, engine.Tech, 0, 0);
            var one = single.ToSolution(0, 0, engine.EngineFaceArea(), engine.EngineFaceMach());
            var two = pair.ToSolution(0, 0, engine.EngineFaceArea(), engine.EngineFaceMach());
            Check("对称双进气道合并捕获流量", two.CapturedMassFlow, one.CapturedMassFlow * 2, 1e-6);
            Check("对称双进气道共用一个发动机面", two.DemandMassFlow, one.DemandMassFlow, 1e-6);
            var c1 = OffDesign.DeriveDesignConstants(engine, single);
            var c2 = OffDesign.DeriveDesignConstants(engine, pair);
            var a = OffDesign.Solve(engine, 0, 0, 1, 0, c1, install: single);
            var b = OffDesign.Solve(engine, 0, 0, 1, 0, c2, install: pair);
            Console.WriteLine($"Flow single {a.MdotAir:F2} pair {b.MdotAir:F2} kg/s");
            Expect("单发动机实算吞流量和推力随双支路增加", a.Ok && b.Ok && b.IntakeFromPart &&
                b.MdotAir > a.MdotAir * 1.8 && b.NetThrust > a.NetThrust && b.MdotAir <= b.IntakeCapacity * 1.001, true);
            var sd = new SimpleDesign { Diameter = 1.2 };
            var sc = Simple.DesignConstants(sd);
            var simpleOne = Simple.Solve(sd, 0, 0, 1, 0, sc, single);
            var simpleTwo = GridFactory.BuildSimple(sd, sc, new[] { 1d }, new[] { 0d }, new[] { 0d }, 0, pair);
            Expect("简单模式性能表使用两侧供气", simpleOne.Ok && simpleTwo.Valid[0] &&
                Math.Abs(simpleTwo.MassFlow[0] - 2 * simpleOne.MdotAir) < 1e-6, true);
            var capped = pair.ToSolution(0, .9, .05, .5);
            Expect("共同进口限流且溢流守恒", capped.FlowCappedByEngineFace &&
                Math.Abs(capped.TubeMassFlow - capped.SpillageMassFlow - capped.CapturedMassFlow) < 1e-6 &&
                capped.CapturedMassFlow <= capped.EngineFaceCapMassFlow, true);
            Check("换回宽进口后不沿用封顶", pair.ToSolution(0, 0).CapturedMassFlow, two.CapturedMassFlow, 1e-6);
            var bend = spec.Clone();
            bend.DuctBendDeg = 40;
            var mixed = IntakeInstall.Aggregate(new[] { duct, new IntakeUnit(bend, .35, "bent", .8) }, engine.Tech, 0, 2);
            Check("装机畸变按当前马赫取供气支路最大值", mixed.DistortionAt(.5), IntakeSolver.DistortionOf(bend, .5), 1e-6);
            Check("停止供气的弯管不增加喘振风险", mixed.DistortionAt(1.1), IntakeSolver.DistortionOf(spec, 1.1), 1e-6);
            var limited = new IntakeUnit(spec, .35, "limit", .8);
            var cut = IntakeInstall.Aggregate(new[] { limited, limited }, engine.Tech, 0, 0);
            var c = OffDesign.DeriveDesignConstants(engine, cut);
            var dead = OffDesign.Solve(engine, 0, 1, 1, 0, c, install: cut);
            Expect("双支路断流后没有内置进气补偿，减速可恢复", !dead.Ok && dead.IntakeLimited &&
                OffDesign.Solve(engine, 0, 0, 1, 0, c, install: cut).Ok, true);

            foreach (string key in new[] { "JF-1", "Fan+HPC", "Three", "J79", "J57", "J85", "GTF1100", "RD-33" })
            {
                var d = key == "JF-1" ? engine : key == "Fan+HPC" ? MultiShaft(2) :
                    key == "Three" ? MultiShaft(3) : Presets.Build(key);
                c = OffDesign.DeriveDesignConstants(d);
                var sampler = new RealtimeSampler(d, c);
                var table = FuelSchedule.Build(sampler, 0, 0, 0);
                var idle = sampler.SampleExact(0, 0, 0, 0);
                Console.WriteLine($"Flow {key} idle {table.IdleThrust / table.FullThrust:P2} FAR {c.IdleFar:F5}");
                Expect(key + " 供油表从稳定慢车开始", table.Valid && table.SpoolFor(table.MinFuel) == 0 &&
                    Math.Abs(table.IdleThrust - idle.Thrust) < 1e-5 && table.IdleThrust > 0 &&
                    table.IdleThrust < .17 * table.FullThrust && c.IdleSustainable && c.IdleFar >= c.LeanFar, true);
                if (key != "Fan+HPC" && key != "Three") continue;
                bool three = d.ShaftCount == 3;
                bool closed = true;
                int count = 0;
                foreach (double alt in new[] { 0d, 6000, 11000 })
                foreach (double mach in new[] { 0d, .5, .9 })
                for (int i = 0; i <= 10; i++)
                {
                    var r = OffDesign.Solve(d, alt, mach, i * .1, 0, c);
                    var z = r.Twin;
                    if (!z.Converged) continue;
                    count++;
                    closed &= r.Ok && r.Converged && z.ThreeSpool == three && z.Iterations <= 10 &&
                        Math.Abs(z.FlowResidual) <= .0001 && Math.Abs(z.LowResidual) <= .0001 &&
                        Math.Abs(z.HighResidual) <= .0001 && Math.Abs(z.IntermediateResidual) <= .0001 &&
                        Math.Abs(z.LowLoad - z.FanPower) < 1e-6 &&
                        Math.Abs(z.PiHpt * z.PiIpt * z.PiLpt * r.P5 - r.P3 * c.BurnerSigma * c.DuctEtaCore * c.DuctEtaExhaust) < .01 * r.P3;
                    if (three)
                        closed &= r.T4 > z.T45 && z.T45 > z.T46 && z.T46 > r.T5 && r.WIpt > 0 &&
                            Math.Abs(r.N2Pct - 100 * z.NIntermediate) < 1e-6 && Math.Abs(r.N3Pct - 100 * z.NHigh) < 1e-6;
                    else closed &= z.NcLow > 0 && z.LpcPower == 0 && !r.Lpc.Valid && z.IptPower == 0 && r.T2 > r.T1;
                }
                Console.WriteLine($"Flow {key} matched {count}/99");
                Expect(key + " 各轴功率、膨胀与转速一致", closed && count >= 97, true);
                var sample = sampler.SampleLive(1, 0, 0, 0);
                var dyn = new FlightCompression();
                dyn.Step(d, c, sample, 1, 1, new SurgeRuntime(), .02);
                Expect(key + " 飞行轴速映射", dyn.HighSpeed > 0 && dyn.LowSpeed > 0 &&
                    (three ? Math.Abs(dyn.IntermediateSpeed * 100 - sample.N2) < .001 : !dyn.Low.Valid), true);
                var result = OffDesign.Solve(d, 0, 0, 1, 0, c);
                var view = Criteria.ViewOf(result, d.Fan.Shaft);
                var report = Criteria.CheckFlowPath(d, view, d.Tech);
                var finding = report.Find(x => x.Key == "HPC.surge");
                Expect(key + " 判据直接采用特性图和实际轴功率", result.Hpc.Valid && finding != null &&
                    Math.Abs(finding.Value - result.Hpc.Surge) < 1e-6 && view.HasTurbineSplit &&
                    Criteria.CheckShafts(d, view).Count == d.ShaftCount, true);
            }
            var surge = new SurgeRuntime();
            Surge.Step(surge, 1, 50, .1, 0, .9, .02, 0, 0);
            Expect("健康图点不叠加经验猛推风险", surge.Events == 0, true);
            Surge.Step(surge, 1, 0, 1, 0, 0, .02, 0, 1.05);
            Surge.Step(surge, 1, 0, 1, 0, 0, .02, 0, .8);
            Expect("瞬间轻微越线不触发", surge.Events == 0, true);
            for (int i = 0; i < 5; i++) Surge.Step(surge, 1, 0, 1, 0, 0, .02, 0, 1.05);
            Expect("持续越线仍触发", surge.Events == 1 && surge.Active, true);
        }
    }
}
