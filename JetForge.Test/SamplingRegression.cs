using System;
using System.Collections.Generic;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private sealed class GapSampler : ICycleSampler
        {
            public int Calls, Missing = -1;
            public double Scale = 1.0;

            public PerformanceGrid.Sample Sample(double throttle, double alt, double mach, double abFrac, double a8Frac = -1.0)
            {
                int i = Calls++ % FuelSchedule.Points;
                return new PerformanceGrid.Sample {
                    Valid = true, FuelFlow = i == Missing ? double.PositiveInfinity : throttle * Scale,
                    Thrust = 1000.0 * throttle * Scale
                };
            }

            public string Describe() { return "gap"; }
        }

        private static void CheckSharedCycles()
        {
            var engines = new RealtimeSampler[4];
            var tables = new FuelScheduleRefresh[4];
            for (int i = 0; i < engines.Length; ++i)
            {
                var design = Presets.Build("RD-33");
                engines[i] = new RealtimeSampler(design, OffDesign.DeriveDesignConstants(design));
                tables[i] = new FuelScheduleRefresh(engines[i].SharingKey);
            }
            var a = engines[0];
            var b = engines[1];
            var baseline = Presets.Build("RD-33");
            var single = new RealtimeSampler(baseline, OffDesign.DeriveDesignConstants(baseline));
            var expected = single.Sample(.85, 3000, .65, 0);
            int total = 0;
            for (int i = 0; i < engines.Length; ++i)
            {
                var e = engines[i];
                e.BeginFlightStep(900, 1);
                tables[i].Step(e, 900, .02, 3000, .65, 0);
                var live = e.Sample(.85, 3000, .65, 0);
                Expect("共享实时解与独立求解逐字段一致 " + i,
                    live.Valid && DesignSignature.Of(live) == DesignSignature.Of(expected), true);
                live.Thrust = -1;
                var top = e.SampleReference(3000, .65, 0);
                Expect("四发参考采样 " + i, top.Valid && (i == 0 || e.SharedHits == 2), true);
                total += e.SolveCount;
            }
            Expect("四发首帧仅求解两个调度点、一个实时点和一个参考点", total == 4, true);
            var other = Presets.Build("J79");
            var different = new RealtimeSampler(other, OffDesign.DeriveDesignConstants(other));
            different.BeginFlightStep(900, 1);
            different.Sample(.85, 3000, .65, 0);
            Expect("异型机同工况独立求解", different.SolveCount == 1, true);
            b.Sample(.85000001, 3000, .65, 0);
            b.Sample(.85, 3000, .65, 0, .1);
            b.SetRestriction(.95);
            b.Sample(.85, 3000, .65, 0);
            b.SetRestriction(1);
            b.Sample(.85, 3000, .650001, 0);
            b.Sample(.85, 3001, .65, 0);
            b.Sample(.85, 3000, .65, .1, 0);
            Expect("不同油门、面积、限流、马赫、高度、加力分别求解", b.SolveCount == 6, true);
            b.BeginFlightStep(900, 1.02f);
            b.Sample(.85, 3000, .65, 0);
            Expect("同一渲染帧下一物理步重新计算", b.SolveCount == 7, true);
            a.BeginFlightStep(901, 2);
            a.SampleExact(1, 3000, .65, 0);
            int before = a.SolveCount;
            a.Sample(1, 3000, .65, 0);
            Expect("调度末点可供实时满推力复用", a.SolveCount == before, true);
            var units = new List<IntakeUnit> { new IntakeUnit(new IntakeSpec { CaptureDiameter = 1.6 }, 1, "test") };
            a.Install = IntakeInstall.Aggregate(units, baseline.Tech, 0, 0);
            b.Install = IntakeInstall.Aggregate(units, baseline.Tech, 0, 0);
            a.BeginFlightStep(902, 3);
            b.BeginFlightStep(902, 3);
            var aux = a.SampleExact(.85, 3000, .65, 0);
            before = b.SolveCount;
            var installed = b.Sample(.85, 3000, .65, 0);
            Expect("进气道实时状态独立，辅助采样不污染仪表", aux.Valid && b.SolveCount == before
                && installed.Thrust == aux.Thrust && b.Install.Altitude == 3000 && b.Install.Last.Valid
                && a.Install.Altitude == 0, true);
        }

        private static void RunSamplingRegression(EngineDesignData d)
        {
            CheckSharedCycles();
            double now = 0;
            var c = OffDesign.DeriveDesignConstants(d);
            var rt = new RealtimeSampler(d, c) { Hz = 2, UseToleranceCache = true, NowMs = () => now };
            ICycleSampler sampler = rt;
            var live = sampler.SampleLive(0.6, 0, 0, 0);
            var schedule = FuelSchedule.Build(sampler, 0, 0, 0);
            Expect("实时节流下精确建表仍计算九点", rt.SolveCount == 10 && schedule.Valid
                   && schedule.MaxFuel > schedule.MinFuel, true);
            var top = sampler.SampleReference(0, 0, 0);
            for (int i = 0; i < 10; i++)
            {
                now += 20;
                sampler.SampleLive(0.7, i, 0, 0);
                sampler.SampleReference(i, 0, 0);
            }
            Expect("满推力参考独立缓存，不改变实时工作点", rt.SolveCount == 11 && top.Valid
                   && ReferenceEquals(live, sampler.SampleLive(0.7, 0, 0, 0)), true);
            now = 250;
            sampler.SampleReference(0, 0, 0);
            now = 500;
            sampler.SampleLive(0.7, 0, 0, 0);
            Expect("参考刷新不推迟实时刷新", rt.SolveCount == 13, true);
            rt.Invalidate();
            sampler.SampleReference(0, 0, 0);
            sampler.SampleLive(0.7, 0, 0, 0);
            Expect("同时作废两路缓存", rt.SolveCount == 15, true);

            var gap = new GapSampler { Missing = 0 };
            var low = FuelSchedule.Build(gap, 0, 0, 0);
            Expect("首点无效时边界收缩", low.Valid && low.FirstValid == 1 && low.MinFuel == low.FuelAt(0), true);
            gap.Missing = 4;
            var mid = FuelSchedule.Build(gap, 0, 0, 0);
            Expect("反查不会越过无效区", mid.Valid && mid.FirstValid == 5 && mid.SpoolFor(mid.Fuel[3]) == 0, true);
            gap.Missing = 7;
            Expect("只剩一个连续有效点时拒绝建表", FuelSchedule.Build(gap, 0, 0, 0).Valid, false);
            gap.Missing = 8;
            Expect("满转速无效时拒绝建表", FuelSchedule.Build(gap, 0, 0, 0).Valid, false);

            var a = new FuelScheduleRefresh("same");
            var b = new FuelScheduleRefresh("same");
            var counter = new GapSampler();
            FuelSchedule first = null, second = null;
            for (int i = 0; i < 5; i++)
            {
                first = a.Step(counter, i, 0.02, 0, 0, 0);
                second = b.Step(counter, i, 0.02, 0, 0, 0);
                if (i < 4) Expect("同帧共享两点预算且不发布半成品", counter.Calls == (i + 1) * 2 && first == null && second == null, true);
            }
            Expect("同型同工况共用九点", first != null && ReferenceEquals(first, second) && counter.Calls == 9, true);
            counter.Scale = 2;
            for (int i = 5; i < 9; i++)
                Expect("换表期间旧表可用", ReferenceEquals(first, a.Step(counter, i, 0.02, 600, 0, 0)), true);
            var blend = a.Step(counter, 9, 0.02, 600, 0, 0);
            Expect("换表平滑交接且不写共享数据", blend.MaxFuel > 1 && blend.MaxFuel < 2 && first.MaxFuel == 1, true);

            var small = new IntakeSpec { Kind = IntakeKind.Axial, CaptureDiameter = 0.45, ThroatRatio = 0.65 };
            var install = IntakeInstall.Aggregate(new List<IntakeUnit> { new IntakeUnit(small, 0.5, "small") }, d.Tech, 0, 0);
            var boundary = install.ToSolution(0, 0, d.EngineFaceArea(), d.EngineFaceMach());
            rt.Install = install;
            sampler.SampleLive(0.8, 500, 0.2, 0);
            sampler.SampleExact(1, 1500, 0.6, 0);
            sampler.SampleReference(2000, 0.7, 0);
            Expect("辅助求解不会覆盖进气道仪表", install.Last.Altitude == 500 && install.Last.Mach == 0.2, true);
            c.A8 *= 0.025;
            var capped = OffDesign.Solve(d, 0, 0, 1, 0, c, install: install, a8Frac: 0.25);
            Expect("两道限流同时触发并保留独立进气道", capped.Ok && capped.NozzleCapped && capped.IntakeLimited
                   && capped.IntakeFromPart && capped.MdotAir <= boundary.AvailableMassFlow + 1e-6, true);
            Check("重解后进气总压恢复", capped.IntakeTpr, boundary.Tpr, 1e-8);
            Check("重解后可用流量", capped.IntakeCapacity, boundary.AvailableMassFlow, 1e-8);
        }
    }
}
