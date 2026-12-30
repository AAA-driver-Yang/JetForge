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

        public float Starter { get; private set; }
        public float Rundown { get; private set; }
        private bool lit, starting, fanStarting;
        private float fanStart;

        internal static bool IsTransition(string role)
        {
            return role == "starter" || role == "rundown" || role == "fanstart" || role == "fancoast";
        }

        private static float Unit(double x)
        {
            return x > 0 ? (float)Math.Min(1, x) : 0f;
        }

        public void Step(double dt, bool running, Core.RotorTransition shafts, double thrustFraction)
        {
            if (!(dt > 0)) return;
            N1 = (float)Math.Min(1.25, Math.Max(0, shafts.Low));
            N2 = (float)Math.Min(1.25, Math.Max(0, shafts.CoreSpeed));
            // Arm once at cold light-off. A throttle pull, airborne reload or
            // hot relight above starter speed must not replay the starter.
            if (running && !lit) fanStarting = starting = N2 < .44f && shafts.Delivery < .99;
            if (!running || N2 >= .74f || shafts.Delivery >= .999) starting = false;
            // A high-inertia fan may still be accelerating after starter cut-out.
            if (!running || N1 >= .76f || shafts.Delivery >= .999) fanStarting = false;
            float pickup = fanStarting ? Unit((N1-.04)/.26) * Unit((.76-N1)/.23) : 0f;
            fanStart = (float)(pickup + (fanStart-pickup)*Math.Exp(-dt/.13));
            if (fanStart < .001f && pickup == 0) fanStart = 0;
            lit = running;
            float crank = starting ? Unit(N2/.11) * Unit((.74-N2)/.23) : 0;
            // CoastFraction excludes the sustained windmill floor.
            float coast = running ? 0 : Unit(shafts.CoastFraction*4) * Unit(Math.Max(N1,N2)/.32);
            Starter = (float)(crank + (Starter-crank)*Math.Exp(-dt/.065));
            Rundown = (float)(coast + (Rundown-coast)*Math.Exp(-dt/.085));
            if (Starter < .001f && crank == 0) Starter = 0;
            if (Rundown < .001f && coast == 0) Rundown = 0;
            float target = running ? Unit(thrustFraction) : 0f;
            Load = (float)(target + (Load - target) * Math.Exp(-dt / 0.20));
            if (Load < 0.0001f && target == 0) Load = 0;
        }

        public float Speed(string role)
        {
            return role == "fanstart" || role == "fancoast" || role == "fan" || role == "res50" || role == "blade" || role == "buzz" ? N1 : N2;
        }

        public float DryGain(string role)
        {
            return DryGain(role, Speed(role));
        }

        public float DryGain(string role, float speed)
        {
            if (role == "fanstart") return fanStart;
            if (role == "fancoast") return Rundown * Unit(N1/.19);
            if (role == "starter") return Starter;
            if (role == "rundown") return Rundown * Unit(speed/.24);
            // Jet noise follows thrust. The still-spinning compressor and fan
            // retain more of their tone at idle and during fuel cutoff.
            float floor = role == "air" || role == "air2" ? 0.035f : 0.30f;
            if (role == "blade" || role == "row") floor = .51f;
            return Math.Min(1f, speed) * (floor + (1f - floor) * Load);
        }
    }
}
