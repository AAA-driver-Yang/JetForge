using System;

namespace JetForge.Core
{
    // The cycle's operating coordinate is not shaft RPM: idle can be at
    // near-zero command but 70% shaft speed. Bridge the missing sub-idle range
    // once per engine, before the instruments, visuals and audio diverge.
    public sealed class RotorTransition
    {
        public double Low { get; private set; }
        public double High { get; private set; }
        public double Delivery { get; private set; }
        public double CoreSpeed { get { return _hasHigh ? High : Low; } }
        public double CoastFraction { get; private set; }
        private bool _hasHigh;
        private double _cutSpeed, _lightTime;
        private double _lowTime = 1, _highTime = 1;
        private bool _lit, _initialized, _starting;
        private double _lowIdle, _highIdle;

        public void Configure(double inertia, double omega, bool fan)
        {
            // Empirical scaling around the previous RSE envelope. Starter torque
            // and losses also grow with size, so don't use raw inertia as time.
            if (!(inertia > 0 && omega > 0)) { _lowTime = _highTime = 1; return; }
            double momentum = inertia * omega / 8000.0;
            double energy = inertia * omega * omega / 8000000.0;
            double scale = Math.Pow(momentum, .18) * Math.Pow(energy, .12);
            _lowTime = Math.Max(.60, Math.Min(2.6, scale * (fan ? 1.12 : 1)));
            _highTime = Math.Max(.65, Math.Min(1.9, fan ? Math.Sqrt(scale) : scale));
        }

        private static double Approach(double speed, double target, double dt, double rate)
        {
            // Constant starter torque followed by a soft capture near the target.
            double gap = target-speed;
            double limit = rate*dt;
            double step = Math.Min(limit, Math.Abs(gap)*(1-Math.Exp(-rate*dt/.046)));
            return Math.Abs(gap) < .0005 ? target : speed + Math.Sign(gap)*step;
        }

        private static double Coast(double speed, double floor, double dt, double tau)
        {
            if (speed < floor) return Approach(speed, floor, dt, .8/tau);
            return Math.Max(floor, (speed + .12)*Math.Exp(-dt/tau) - .12);
        }

        public void Step(double dt, bool running, double low, double high,
                         WindmillState wind = default(WindmillState), bool resume = false)
        {
            if (!(dt > 0)) return;
            if (!running)
            {
                // Windmill.SpoolStart includes an ignition seed even at rest.
                // Only actual airflow may sustain motion after fuel cutoff.
                double flow = wind.Valid ? Math.Min(1, Math.Max(0, wind.Q)/100) : 0;
                if (_lit)
                {
                    _cutSpeed = Math.Max(Low, High);
                    CoastFraction = 1;
                }
                double lowFloor = wind.N1Pct*.01*flow;
                double highFloor = _hasHigh || _cutSpeed == 0 ? wind.N2Pct*.01*flow : 0;
                Low = Coast(Low, lowFloor, dt, 2.85*_lowTime);
                High = Coast(High, highFloor, dt, 2.35*_highTime);
                // Ram air can keep the shaft moving, never sustain residual thrust.
                double excess = Math.Max(Low-lowFloor, High-highFloor);
                CoastFraction = _cutSpeed > 0 ? Math.Min(CoastFraction, Math.Max(0, excess/_cutSpeed)) : 0;
                Delivery = 0;
                _lit = _starting = false;
                _initialized = true;
                return;
            }

            low = low > 0 && !double.IsInfinity(low) ? low : 0;
            high = high > 0 && !double.IsInfinity(high) ? high : 0;
            _hasHigh = high > 0;
            if (!_lit)
            {
                _starting = _initialized || !resume;
                _lightTime = _starting ? 0 : 1;
                _lowIdle = Math.Max(.01, low);
                _highIdle = Math.Max(.01, high);
                _lit = _initialized = true;
            }
            if (_starting)
            {
                // A hot relight continues at the current RPM. Only the starter
                // range is limited here; normal throttle follows the cycle law.
                Low = Approach(Low, low, dt, (low < Low ? 1.2 : .38/_lowTime));
                High = Approach(High, high, dt, (high < High ? 1.2 : .47/_highTime));
                double l = low > 0 ? Low/Math.Min(low, _lowIdle) : 1;
                double h = high > 0 ? High/Math.Min(high, _highIdle) : 1;
                double t = Math.Min(1, Math.Min(l,h));
                Delivery = Math.Max(Delivery, t*t*(3-2*t));
                if (Low == low && High == high) _starting = false;
            }
            else
            {
                Low = low;
                High = high;
                Delivery = 1;
            }
            // Even a near-full-speed relight needs a short combustion ramp.
            if (_lightTime < 1)
            {
                _lightTime = Math.Min(1, _lightTime + dt/.25);
                Delivery = Math.Min(Delivery, _lightTime*_lightTime*(3-2*_lightTime));
            }
        }
    }
}
