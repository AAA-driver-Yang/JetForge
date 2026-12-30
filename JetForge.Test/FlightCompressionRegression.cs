using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunFlightCompression()
        {
            var d = new EngineDesignData();
            var c = OffDesign.DeriveDesignConstants(d);
            var sampler = new RealtimeSampler(d, c);
            var s = sampler.SampleLive(1, 0, 0, 0);
            var rt = new FlightCompression();
            var surge = new SurgeRuntime();
            double egt = s.Egt, n2 = s.N2;
            rt.Step(d, c, s, 1, 1, surge, .02);
            Expect("dyn09 twin map sample", rt.Mapped && rt.High.Valid && rt.Low.Valid, true);
            var lag = new SurgeRuntime();
            Surge.Step(lag, 1, Surge.Rate(.1, 1, .02), .1, 0, 0, .02, 0);
            Expect("dyn09 slam and rotor lag", !lag.Active && lag.PeakRisk > 1 && Surge.RiskOf(1, 0, 1, 0, 0) == 0, true);
            var map = c.HpcMap;
            double nc = s.High.Point.Nc;
            var original = s.High;
            var crossing = original;
            crossing.Point = map.PointAt(nc, map.PhiStall * .8);
            s.High = crossing;
            rt.Step(d, c, s, 1, 1, surge, .02);
            Surge.Step(surge, 1, 0, 1, 0, 0, .02, 0, rt.Risk);
            Expect("dyn09 margin triggers surge", surge.Active && rt.High.Surge < 0, true);
            for (int i = 0; i < 4; i++) rt.Step(d, c, s, 1, 1, surge, .02);
            Expect("dyn09 shaft feedback", rt.HighSpeed < s.Twin.NHigh && rt.LowSpeed < s.Twin.NLow &&
                rt.Flow < 1 && rt.NextFlowScale < 1 && s.Egt == egt && s.N2 == n2, true);
            s.High = original;
            rt.Reset(); surge.Reset();
            crossing.Point = map.PointAt(nc, map.PhiChoke * 1.08);
            s.High = crossing;
            for (int i = 0; i < 12; i++) rt.Step(d, c, s, 1, 1, surge, .02);
            Expect("dyn09 choke limits flow", rt.High.Choke < 0 && rt.Choke > .02 && rt.Flow < 1, true);
            s.High = original;
            sampler.SetRestriction(.75);
            var live = sampler.SampleLive(1, 0, 0, 0);
            var exact = sampler.SampleExact(1, 0, 0, 0);
            Expect("dyn09 isolated reference and schedule", live.MassFlow < exact.MassFlow &&
                sampler.SampleReference(0, 0, 0).MassFlow == exact.MassFlow, true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10000; i++) rt.Step(d, c, s, 1, 1, surge, .02);
            clock.Stop();
            Console.WriteLine("dyn09 feedback mean {0:F5} ms", clock.Elapsed.TotalMilliseconds / 10000);
            Expect("dyn09 recovery", rt.NextFlowScale == 1 && rt.Choke < .001 &&
                Math.Abs(rt.HighSpeed - s.Twin.NHigh) < 1e-6, true);
        }
    }
}
