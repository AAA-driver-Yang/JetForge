using System;

namespace JetForge.FX
{
    /// <summary>
    /// Per-engine audio envelope. FlightStep.Spool is a normalized operating point:
    /// it can be near zero at idle while the measured shafts are still above 70%.
    /// Use the same shaft speeds as the instruments, including fuel cutoff.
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

        public void Step(double dt, bool running, Core.RotorTransition shafts, double thrustFraction)
        {
            if (!(dt > 0)) return;
            N1 = Unit(shafts.Low);
            N2 = Unit(shafts.CoreSpeed);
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
