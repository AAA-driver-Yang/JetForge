using System;

namespace JetForge.FX
{
    /// <summary>
    /// Per-engine audio envelope. FlightStep.Spool is a normalized operating point:
    /// it can be near zero at idle while the measured shafts are still above 70%.
    /// Keep this state separate from the flight model and its reset paths.
    /// </summary>
    internal sealed class EngineSoundState
    {
        public float N1 { get; private set; }
        public float N2 { get; private set; }
        public float Load { get; private set; }

        private static float Unit(double x)
        {
            return x > 0 ? (float)Math.Min(1, x) : 0f;
        }

        private static float Shaft(float speed, double target, bool running, double dt,
                                   double startRate, double coastTime)
        {
            // The first valid solution may already be at idle. Limit the cold run-up,
            // then follow the measured speed closely once the shaft is turning.
            if (running)
            {
                double rise = speed < 0.65f ? startRate : 1.2;
                return (float)Math.Max(speed - 1.2 * dt, Math.Min(speed + rise * dt, Unit(target)));
            }

            // Continue from the last audible pitch even if the solver goes directly
            // to windmilling. The small offset ends the tail at a finite time.
            return Unit((speed + 0.12) * Math.Exp(-dt / coastTime) - 0.12);
        }

        public void Step(double dt, bool running, double low, double high, double thrustFraction)
        {
            if (!(dt > 0)) return;
            N1 = Shaft(N1, low, running, dt, 0.32, 2.85);
            N2 = Shaft(N2, high, running, dt, 0.40, 2.35);
            float target = running ? Unit(thrustFraction) : 0f;
            Load = (float)(target + (Load - target) * Math.Exp(-dt / 0.20));
            if (Load < 0.0001f && target == 0) Load = 0;
        }

        public float Speed(string role)
        {
            return role == "fan" || role == "res50" ? N1 : N2;
        }

        public float DryGain(string role)
        {
            // Jet noise follows thrust. The still-spinning compressor and fan
            // retain more of their tone at idle and during fuel cutoff.
            float floor = role == "air" || role == "air2" ? 0.035f : 0.30f;
            return Speed(role) * (floor + (1f - floor) * Load);
        }
    }
}
