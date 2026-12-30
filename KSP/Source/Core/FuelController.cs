using System;

namespace JetForge.Core
{
    // One instance per engine. Sensor inputs come from the last completed physics tick.
    public sealed class FuelController
    {
        public sealed class Actuator
        {
            public double Closure, Bleed, FlowShift, Restriction;
            private bool initialized, hasReference;
            public void Update(CompressorSpec spec, CompressorReading reading, double speed,
                int rank, double dt, bool modern, double accel = 0)
            {
                double nc = reading.Valid ? reading.Point.Nc : speed;
                bool axial = spec != null && spec.Kind == CompressorKind.Axial;
                bool vane = spec != null && spec.HasVariableVanes;
                bool valve = axial && spec.Bleed && spec.Stages >= 4;
                // Digital trim backs off near choke. Earlier governors use speed cams only.
                double surge = rank == 4 && reading.Valid ? Unit(((modern ? 11 : 9) - reading.Surge) / 10) : 0;
                double choke = rank == 4 && reading.Valid ? Unit((5 - reading.Choke) / 8) : 0;
                double cam = Unit(2 * (1 - nc));
                double gain = dt / (dt + (rank == 4 ? (modern ? .14 : .17) : .36 / Math.Max(1, rank)));
                // At load or relight, start on the mechanical cam instead of
                // simulating every vane and bleed valve travelling from zero.
                if (!initialized || (reading.Valid && !hasReference))
                {
                    Closure = vane ? cam : 0;
                    Bleed = CompressorComponent.BleedOf(spec, nc);
                }
                initialized = spec != null;
                hasReference = initialized && (hasReference || reading.Valid);
                double target = Unit(cam + .32 * (surge - choke) + .14 * accel * (1 - choke));
                Closure = vane ? Closure + gain * (target - Closure) : 0;
                double bleed = CompressorComponent.BleedOf(spec, nc);
                if (valve && spec.BleedFrac <= 1e-6)
                    bleed = Math.Min(.12, bleed + .095 * surge + .045 * accel) * (1 - choke);
                Bleed = valve ? Bleed + gain * (bleed - Bleed) : 0;
                // Maps already include the nominal vane cam. Shift equivalent corrected
                // flow only for tracking error and additional stall protection.
                FlowShift = Bleed + (vane ? .12 * (Closure - cam) : 0);
                Restriction = vane ? .08 * Math.Max(0, Closure - cam) : 0;
            }
        }

        public readonly Actuator Low = new Actuator(), High = new Actuator();
        public readonly ControlRuntime Meter = new ControlRuntime();
        public readonly FuelLoop Loop = new FuelLoop();
        public double Bleed => 1 - (1 - Low.Bleed) * (1 - High.Bleed);
        public bool Ready { get; private set; }
        public void Reset()
        {
            Meter.Reset();
            Loop.Reset();
            Low.Update(null, default(CompressorReading), 1, 0, 0, false);
            High.Update(null, default(CompressorReading), 1, 0, 0, false);
            Ready = false;
        }

        private static double Unit(double x) => Math.Max(0, Math.Min(1, x));

        public double Step(EngineDesignData d, FuelSchedule table, FlightCompression sensors,
            double lever, double spool, double rpm, double t4, double thrust, double derate, double dt)
        {
            return Step(d, table, sensors, lever, spool, rpm, t4, thrust, derate, dt, double.NaN);
        }

        public double Step(EngineDesignData d, FuelSchedule table, FlightCompression sensors,
            double lever, double spool, double rpm, double t4, double thrust, double derate, double dt,
            double inletDistortion)
        {
            var kind = ControlSystem.Effective(d);
            int rank = ControlSystem.Rank(kind);
            bool modern = rank == 4 && d.Tech != null && d.Tech.Name == "2010s";
            dt = Math.Max(0, Math.Min(.2, dt));
            double speed = rpm > 0 ? rpm / 100 : .55 + .45 * spool;
            // Open handling bleed ahead of the fuel ramp, while the rotors are still slow.
            double accel = rank >= 2 ? Unit((lever - spool) / .4) * Unit((.86 - spool) / .4) : 0;
            Low.Update(d.Lpc, sensors.Low, speed, rank, dt, modern, accel);
            High.Update(d.Hpc, sensors.High, speed, rank, dt, modern, accel);
            if (table == null || !table.Valid)
            {
                Ready = false;
                // Without a valid inverse curve use a speed cam until the next rebuild.
                double cam = rank == 0 ? lever : Math.Min(lever, spool + .30);
                return ControlSystem.Step(Meter, kind, cam, spool, rpm, t4,
                    d.Tech != null ? d.Tech.T4Limit : 1600, sensors.Risk, dt);
            }
            Loop.IdleFuel = table.MinFuel;
            Loop.MaxFuel = table.MaxFuel;
            Loop.Fadec = rank >= 2;
            if (!Ready)
            {
                Loop.Reset();
                Meter.Primed = true;
                Meter.Command = (table.FuelAt(spool) - table.MinFuel) / (table.MaxFuel - table.MinFuel);
            }
            Ready = true;
            double oldIntegral = Loop.Integral;
            double lastTarget = Loop.TargetSpool;
            // Ram drag makes idle net thrust a poor match for the idle fuel fraction.
            double idleN = Math.Min(table.IdleThrust, table.FullThrust);
            double demand = (idleN + Unit(lever) * (table.FullThrust - idleN)) * derate;
            Loop.Step(lever, dt, table, demand, thrust, table.FullThrust * derate);
            double span = table.MaxFuel - table.MinFuel;
            double request = Unit((Loop.Fuel - table.MinFuel) / span);
            // At the idle stop do not let PI trim counteract the minimum-fuel schedule.
            if (lever <= 0 && Loop.ThrottleRamp <= 0)
            {
                Loop.Integral = 0;
                request = 0;
            }
            double original = request;
            double risk = sensors.Mapped ? sensors.Risk : 0;
            if (rank == 4 && sensors.Mapped)
            {
                double sm = sensors.MinimumMargin;
                risk = Math.Max(risk, 1 - sm / (modern ? 24 : 18));
                risk = Math.Max(risk, 1.15 * sensors.Choke);
                // Holding the valve still lets a lagging rotor accelerate. Bring
                // metering back toward equilibrium before the map boundary.
                if (sm < 4 && spool > .4)
                {
                    double safe = (table.FuelAt(spool + .06 * (sm - 3)) - table.MinFuel) / span;
                    request = Math.Min(request, Math.Max(safe, Meter.Command - .65 * dt));
                }
            }
            double travel = ControlSystem.Step(Meter, kind, request, spool, rpm, t4,
                d.Tech != null ? d.Tech.T4Limit : 1600, risk, dt);
            // Limit acceleration fuel relative to the current rotor state and
            // the last metered point. A fixed valve slew alone can jump several
            // speed stations in the flat portion of a fuel curve.
            if (rank > 0)
            {
                double previous = lastTarget > 0 ? lastTarget : Math.Max(spool, table.SpoolFor(table.MinFuel));
                double low = Unit((.72 - spool) / .57);
                double lead = .56 - .12 * low + (rank == 4 ? .14 : 0);
                double rise = (.60 + .04 * rank) - .16 * low;
                // Reduce fuel rise under inlet distortion, leaving extra headroom
                // for the transient pressure rise during supersonic acceleration.
                double distortion = double.IsNaN(inletDistortion)
                    ? IntakeSolver.DistortionOf(d, table.Mach) : inletDistortion;
                if (distortion > Surge.DistortionBaseline)
                    rise *= 1 - .45 * Unit((distortion - Surge.DistortionBaseline) / .35);
                double ceiling = Math.Min(previous + rise * dt, Math.Max(previous, spool + lead));
                double maxTravel = (table.FuelAt(ceiling) - table.MinFuel) / span;
                if (travel > maxTravel)
                {
                    travel = Meter.Command = maxTravel;
                    Meter.Trim = travel - request;
                    Meter.RateLimited = true;
                    Meter.Note = Loc.T("加速供油调节", "Acceleration fuel schedule");
                }
            }
            Loop.Held = travel < original && Loop.Integral > oldIntegral;
            if (Loop.Held) Loop.Integral = oldIntegral;
            Loop.Trim = travel;
            Loop.Fuel = table.MinFuel + span * travel;
            Loop.BelowIdle = false;
            Loop.TargetSpool = table.SpoolFor(Loop.Fuel);
            return Loop.TargetSpool;
        }

        public string Readout(EngineDesignData d)
        {
            if (!Ready) return Loc.T("燃油表不可用，按转速调度", "Speed schedule while fuel table unavailable");
            return ControlSystem.KindName(ControlSystem.Effective(d)) + "｜" + Meter.Note +
                string.Format(Loc.T("｜主油 {0:F3} kg/s｜静子关度 LP/HP {1:P0}/{2:P0}｜放气 {3:P1}",
                                    " | main {0:F3} kg/s | vane closure LP/HP {1:P0}/{2:P0} | bleed {3:P1}"),
                              Loop.Fuel, Low.Closure, High.Closure, Bleed);
        }

        public void Apply(ref FlightStepResult r)
        {
            if (!Ready || !r.Running || r.Sample == null) return;
            var s = r.Sample = r.Sample.Copy();
            double baseline = s.FuelFlow - s.AbFuelFlow;
            // Reduced transient burner model around the matched cycle. Limit the
            // temperature correction outside the local linear operating range.
            if (baseline > 0 && s.T4 > s.T3 && s.T3 > 0)
            {
                double ratio = Loop.Fuel / (baseline * (1 - Bleed));
                double delta = (s.T4 - s.T3) * Math.Max(-.45, Math.Min(.45, ratio - 1));
                s.T4 += delta;
                r.Egt = s.Egt += .65 * delta;
            }
            s.FuelFlow = Loop.Fuel + s.AbFuelFlow;
            r.FuelTps = s.FuelFlow / 1000;
            r.ThrustN *= 1 - Bleed;
            r.Sfc = s.Sfc = s.FuelFlow * 3600 / r.ThrustN;
            s.Thrust = r.ThrustN;
            r.Bridge = StockBridge.Compute(r.ThrustN / 1000, r.FuelTps, r.Command);
        }
    }
}
