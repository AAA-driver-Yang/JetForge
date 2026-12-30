using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunAccelerationCases()
        {
            bool sweep = Environment.GetEnvironmentVariable("JF_PROBE") == "sweep";
            if (sweep) Console.WriteLine("engine,alt,mach,dt,valid,idle,idleEvents,events,peak,map,sm,rate,lag,t90,spool,thrustRatio,rpm,temperatureRatio,command,limiter");
            foreach (double alt in sweep ? new[] { 0d, 3000, 6000, 9000, 12000, 15000 } : new[] { 0d, 9000, 12000 })
            foreach (double mach in sweep ? new[] { 0d, .3, .6, .85, 1.2, 1.6, 2 } : new[] { 0d, .3, 2 })
            foreach (double dt in new[] { .02, .04 })
            foreach (string key in new[] { "J79", "J57", "J85", "RD-33", "GTF1100", "JF-1", "Fan+HPC", "Three" })
            {
                if (sweep && Environment.GetEnvironmentVariable("JF_ENGINE") is string filter && key != filter) continue;
                bool seaLevel = alt == 0 && mach == 0;
                bool critical = (alt == 9000 && key == "GTF1100" && mach <= .3)
                    || (key == "J79" && ((alt == 12000 && mach == 0) || (alt == 9000 && mach == 2)));
                if (!sweep && !seaLevel && !critical) continue;
                var d = key == "JF-1" ? new EngineDesignData() : key == "Fan+HPC" ? MultiShaft(2) :
                    key == "Three" ? MultiShaft(3) : Presets.Build(key);
                if (!sweep && key != "JF-1" && key != "Fan+HPC" && key != "Three")
                    Expect(key + " 预设控制器", d.Control == ControlSystem.Allowed(d.Tech), true);
                var c = OffDesign.DeriveDesignConstants(d);
                var report = Criteria.Evaluate(d, Criteria.ViewOf(Cycle.SolveDesignPoint(d)), d.Tech, 101325, 0);
                double design = Defects.Read(report.Findings).Surge;
                var sampler = new RealtimeSampler(d, c, 40);
                var table = FuelSchedule.Build(sampler, alt, mach, 0);
                var output = new Lag();
                var ctl = new FuelController();
                var comp = new FlightCompression();
                var surge = new SurgeRuntime();
                var law = new SpoolDynamics.Law { Inertia = SpoolDynamics.Inertia(d), OmegaDesign = SpoolDynamics.DesignOmega(d) };
                double spool = table.SpoolFor(table.MinFuel), prev = spool, rpm = 0, t4 = 0, thrust = 0;
                bool init = true;
                double peak = 0, maxLag = 0, maxRate = 0, peakMap = 0, t90 = -1;
                double idle = 0, sm = double.PositiveInfinity;
                int idleEvents = 0;
                bool valid = table.Valid;
                int seconds = sweep || critical ? (alt >= 9000 && mach <= .85 ? 90 : 35) : 16;
                for (int i = -(int)((sweep || critical ? 5 : 1) / dt); valid && i < seconds / dt; i++)
                {
                    double target = ctl.Step(d, table, comp, i < 0 ? 0 : 1, spool, rpm, t4, thrust, Defects.DesignDerate(report), dt);
                    var r = FlightStep.Compute(sampler, target, dt, alt, mach, true, false, true, true, ref spool, ref init, 2, 1, 1, .06, spoolLaw: law);
                    if (!r.Running) { valid = false; break; }
                    ctl.Apply(ref r);
                    var s = r.Sample;
                    law.W0 = s.WComp;
                    comp.Step(d, c, s, r.Command, spool, surge, dt, ctl);
                    sampler.SetRestriction(comp.NextFlowScale * (1 - ctl.Low.Restriction) * (1 - ctl.High.Restriction));
                    double rate = Surge.Rate(prev, r.Command, dt);
                    Surge.Step(surge, r.Command, rate, spool, mach, design, dt, IntakeSolver.DistortionOf(d, mach), comp.MapRisk);
                    prev = r.Command;
                    thrust = output.Step(r.ThrustN * surge.ThrustFactor * (1 - .22 * comp.Choke) * Math.Sqrt(comp.Flow) * Defects.DesignDerate(report), dt, .08);
                    rpm = s.Twin.Converged ? 100 * Math.Max(comp.IntermediateSpeed, Math.Max(comp.LowSpeed, comp.HighSpeed))
                        : Math.Max(s.N3, Math.Max(s.N1, s.N2));
                    t4 = s.T4;
                    if (i < 0) { idle = spool; idleEvents = surge.Events; continue; }
                    if (comp.High.Valid) sm = Math.Min(sm, comp.High.Surge);
                    if (comp.Low.Valid) sm = Math.Min(sm, comp.Low.Surge);
                    if (spool >= .9 && t90 < 0) t90 = i * dt;
                    peak = Math.Max(peak, surge.Risk);
                    maxLag = Math.Max(maxLag, target - spool);
                    maxRate = Math.Max(maxRate, rate);
                    peakMap = Math.Max(peakMap, comp.Risk);
                }
                if (sweep)
                {
                    Console.WriteLine(FormattableString.Invariant($"{key},{alt},{mach},{dt},{valid},{idle:F3},{idleEvents},{surge.Events-idleEvents},{peak:F3},{peakMap:F3},{sm:F2},{maxRate:F2},{maxLag:F2},{t90:F2},{spool:F3},{thrust/table.FullThrust:F3},{rpm:F1},{t4/d.Tech.T4Limit:F3},{prev:F3},{ctl.Meter.Note}"));
                    if (valid && surge.Events > 0) _fails++;
                    continue;
                }
                string label = $"{key} {alt}m M{mach} dt={dt}";
                Expect(label + " 慢车推满无喘振", valid && surge.Events == 0, true);
                if (critical) Expect(label + " 动态裕度为正", sm > 0 && !double.IsInfinity(sm), true);
                Expect(label + " 加速达到九成且保持", t90 >= 0 && spool >= .9 && thrust > .70 * table.FullThrust, true);
                Console.WriteLine($"{label} {d.Control} base={design:F2} events={surge.Events} peak={peak:F2} map={peakMap:F2} rate={maxRate:F2} lag={maxLag:F2} t90={t90:F2} spool={spool:F2}");
            }
        }
    }
}
