namespace JetForge.Core
{
    using System;
    public struct PowerTakeoff
    {
        public double ElectricRate, MechanicalKW, ThrustN;
        public const double DefaultKJPerEC = 800.0, GeneratorEfficiency = .90;
        public static double ParseKJPerEC(string raw)
        {
            double value;
            return double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value)
                && value > 0 && !double.IsInfinity(value) ? value : DefaultKJPerEC;
        }

        public static PowerTakeoff Solve(double force, double flow, double speed, double fuelKg,
            double rpmFraction, bool free, double requestedKW, double electricPct, double kjPerEC = DefaultKJPerEC)
        {
            var result = new PowerTakeoff { ThrustN = force };
            if (!(force > 1 && flow > 0 && fuelKg > 0 && requestedKW > 0 &&
                speed >= 0 && electricPct >= 0 && electricPct <= 100)) return result;
            // Equivalent single jet: P = F(V + F/(2 m_dot)). Reserve residual jet energy.
            double jetKW = force * (speed + .5 * force / flow) / 1000;
            double n = Math.Max(0, Math.Min(1, rpmFraction));
            double limit = free ? .85 : .25 * n * n;
            double kw = Math.Min(requestedKW, .95 * limit *
                Math.Min(jetKW, .4 * fuelKg * Gas.LhvJet / 1000));
            if (!(kw > 0) || double.IsInfinity(kw)) return result;
            double exit = speed + force / flow;
            double loaded = Math.Sqrt(exit * exit - 2000 * kw / (.95 * flow));
            double loss = 2000 * kw / (.95 * (exit + loaded));
            if (!(loss > 0 && loss < force)) return result;
            result.ThrustN -= loss;
            double electrical = kw * electricPct / 100;
            result.ElectricRate = electrical * GeneratorEfficiency / kjPerEC;
            result.MechanicalKW = kw - electrical;
            return result;
        }
    }

    public sealed class ShaftBudget
    {
        public double RemainingKJ { get; private set; }
        public void Reset(double energy) { RemainingKJ = energy > 0 && !double.IsInfinity(energy) ? energy : 0; }
        public double Draw(double requestedKJ)
        {
            if (!(requestedKJ > 0)) return 0;
            double taken = Math.Min(requestedKJ, RemainingKJ);
            RemainingKJ -= taken;
            return taken;
        }
    }
}
