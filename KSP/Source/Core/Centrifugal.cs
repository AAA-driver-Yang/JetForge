using System;

namespace JetForge.Core
{
    // Reduced-order radial stage. Angles are in degrees, backsweep measured
    // from radial and positive prewhirl in the direction of shaft rotation.
    public static class Centrifugal
    {
        // Game tuning values, not material allowables.
        public static double RimLimit(TechLevel tech)
        {
            switch (tech.Name)
            {
                case "1940s": return 370;
                case "1960s": return 420;
                case "1990s": return 510;
                case "2010s": return 540;
                default: return 470;
            }
        }

        public struct Stage
        {
            public double Rise, PressureRatio, Work, DiffuserRatio, EyeSpeed, ExitSwirl;
        }

        // Construct once per wheel for the cached map. No trigonometry or
        // geometry allocations in the twin-spool residual evaluation.
        public struct Wheel
        {
            public readonly double Area, Slip, Diameter;
            private readonly double _inletRadius, _swirl, _sweep, _loss, _loading;

            public Wheel(CompressorSpec s, int index)
            {
                Diameter = s.TipOf(index);
                double eye = Diameter * s.EyeRatio;
                Area = OffDesign.AnnulusArea(eye, s.HubOf(index));
                _inletRadius = s.EyeRatio * Math.Sqrt(.5 * (1 + s.HubOf(index) * s.HubOf(index)));
                double beta = s.BacksweepDeg * Math.PI / 180;
                // Wiesner slip approximation, without a radius-ratio correction.
                Slip = 1 - Math.Sqrt(Math.Cos(beta)) / Math.Pow(s.ImpellerBlades, .7);
                _swirl = Math.Tan(s.PrewhirlDeg * Math.PI / 180);
                _sweep = Math.Tan(beta);
                _loss = 1 - s.DiffuserRecovery;
                _loading = s.PsiOf(index);
            }

            public Stage Solve(double u2, double tin, double cm1, double eta)
            {
                // No exit width in the geometry model: approximate the reduction
                // in meridional velocity through the impeller by a constant ratio.
                double cm2 = .60 * cm1;
                double cu2 = Math.Min(.99 * u2, _loading * (Slip * u2 - cm2 * _sweep));
                double u1 = u2 * _inletRadius;
                double work = Math.Max(0, u2 * cu2 - u1 * cm1 * _swirl);
                double cp = Gas.Cp(tin), g = Gas.Gamma(tin);
                double dt = work / cp;
                dt = 2 * work / (cp + Gas.Cp(tin + dt));
                double exp = g / (g - 1);
                double impeller = Math.Pow(1 + dt / tin, exp * eta);
                // Diffusion dissipates a fraction of exit dynamic head. Total
                // temperature stays fixed across the adiabatic diffuser.
                double kinetic = .5 * (cm2 * cm2 + cu2 * cu2);
                double dynamic = 1 - Math.Pow(Math.Max(.05, 1 - kinetic / (cp * (tin + dt))), exp);
                double diffuser = 1 - _loss * dynamic;
                return new Stage { Rise = dt, PressureRatio = Math.Max(1, impeller * diffuser),
                    Work = work, DiffuserRatio = diffuser, EyeSpeed = u1, ExitSwirl = cu2 };
            }

            public double Velocity(double mass, double t, double p)
            {
                return mass * Gas.R * t / Math.Max(Area * p, 1e-9);
            }
        }

        // A map evaluates the same wheels at the original inlet reference
        // state, scaling speed and flow by their corrected ratios.
        internal sealed class Group
        {
            private readonly Wheel[] _wheels;
            private readonly double _rpm, _tin, _pin, _mass, _eta;
            internal readonly double StallPhi, ChokePhi;
            private readonly double _eyeChokeWc, _wc;
            private readonly double[] _seriesLimits;
            internal readonly double RimSpeed;

            internal Group(CompressorSpec spec, GasState inlet, TechLevel tech, double rpm, double eta)
            {
                _rpm = rpm;
                _tin = inlet.TotalTemperature;
                _pin = inlet.TotalPressure;
                _mass = inlet.MassFlow;
                _wheels = new Wheel[spec.Stages];
                for (int i = 0; i < _wheels.Length; i++) _wheels[i] = new Wheel(spec, i);
                ScaleInfo ignored;
                _eta = Cycle.ScaleEta(spec.MaxTip(), spec.EquivalentHub(), Cycle.TipSpeed(spec.MaxTip(), rpm),
                    _tin, _pin, eta + CompressorPhysics.CentrifugalEtaDelta, tech, .55, out ignored);
                double cap = Gas.ChokedFlow(_wheels[0].Area, _pin, _tin, Gas.Gamma(_tin));
                double correction = Math.Sqrt(_tin / CompressorChart.T0Ref) * CompressorChart.P0Ref / _pin;
                _wc = _mass * correction;
                _eyeChokeWc = cap * correction;
                double rim = 0;
                foreach (var wheel in _wheels) rim = Math.Max(rim, Cycle.TipSpeed(wheel.Diameter, rpm));
                RimSpeed = rim;
                // Synthetic bounds: backsweep broadens the part-flow range.
                // Use the tighter of the inducer throat and the diffusion limit.
                StallPhi = .82 - .0016 * spec.BacksweepDeg + .08 * (1 - spec.DiffuserRecovery);
                ChokePhi = 1.23 + .12 * (spec.EyeRatio - .78);
                // With more than one impeller the rear eye can choke first.
                // Tabulate the tightest throat at build time, not inside Newton.
                if (_wheels.Length > 1)
                {
                    _seriesLimits = new double[25];
                    for (int i = 0; i < _seriesLimits.Length; i++)
                    {
                        double nc = .20 + .05 * i;
                        double lo = 0, hi = _eyeChokeWc;
                        for (int j = 0; j < 14; j++)
                        {
                            double wc = .5 * (lo + hi);
                            double rise, capacity;
                            Evaluate(nc, wc / (_wc * nc), out rise, out capacity);
                            if (wc <= capacity) lo = wc; else hi = wc;
                        }
                        _seriesLimits[i] = lo;
                    }
                }
            }

            internal double Capacity(double nc)
            {
                if (_seriesLimits == null) return _eyeChokeWc;
                double x = Math.Max(0, Math.Min(_seriesLimits.Length - 1, (nc - .20) / .05));
                int i = Math.Min(_seriesLimits.Length - 2, (int)x);
                return _seriesLimits[i] + (x - i) * (_seriesLimits[i + 1] - _seriesLimits[i]);
            }

            internal double Surge(double nc) => StallPhi + .10 * (nc - 1);
            internal double Choke(double nc, double wcDesign) =>
                Math.Min(Capacity(nc) / (wcDesign * nc), ChokePhi + .18 * (1 - nc));

            internal MapPoint Point(double nc, double phi, out double rise)
            {
                double unused;
                return Evaluate(nc, phi, out rise, out unused, false);
            }

            private MapPoint Evaluate(double nc, double phi, out double rise, out double capacity, bool check = true)
            {
                capacity = _eyeChokeWc;
                double t = _tin, p = _pin;
                double dn = nc - 1, df = phi - 1;
                // Approximate incidence and high-flow losses, anchored at
                // the design point. No measured surge curve is available.
                double eta = Math.Max(.45, _eta - .29 * dn * dn - (df < 0 ? .55 : 1.25) * df * df);
                for (int i = 0; i < _wheels.Length; i++)
                {
                    var wheel = _wheels[i];
                    if (check && i > 0)
                        capacity = Math.Min(capacity, Gas.ChokedFlow(wheel.Area, p, t, Gas.Gamma(t)) * _wc / _mass);
                    double cm = wheel.Velocity(_mass * nc * phi, t, p);
                    var stage = wheel.Solve(Cycle.TipSpeed(wheel.Diameter, _rpm * nc), t, cm, eta);
                    p *= stage.PressureRatio;
                    t += stage.Rise;
                }
                rise = t - _tin;
                double g = Gas.Gamma(_tin);
                double pol = rise > 1e-8 ? (g - 1) * Math.Log(p / _pin) / (g * Math.Log(t / _tin)) : 0;
                return new MapPoint(nc, _wc * nc * phi, p / _pin, pol);
            }
        }
    }
}
