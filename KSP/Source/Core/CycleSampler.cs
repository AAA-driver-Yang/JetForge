using System;
using System.Diagnostics;

namespace JetForge.Core
{
    /// <summary>
    /// "在这个油门/高度/马赫/加力比例下，这台发动机出多少推力"——查这一次的抽象。
    ///
    /// 为什么要抽出来：以前飞行链路只认 <see cref="PerformanceGrid"/>，于是所有状态
    /// 都被钉死在预解网格的格点上。可是玩家想看的恰恰是格点之间的东西——
    /// 喘振边缘、叶尖刚过音速、加力刚点着那半秒。网格插值在这些地方只会给出
    /// "两个格点之间的一条直线"，而真实曲线在那里是折的。
    ///
    /// 现在有两种实现：老的 GridSampler（预解 + 插值）与 RealtimeSampler（每次现算）。
    /// 飞行链路不认识"哪一种"，它只会问 Sample。
    /// </summary>
    public interface ICycleSampler
    {
        /// <param name="a8Frac">
        /// 喉道面积那一份的加力比例（0~1）。燃油与喷口是两个速率，面积要单独给；
        /// `-1`（缺省）表示"跟 abFrac 同档"——不关心作动筒延迟的调用方不用管这个参数。
        /// </param>
        PerformanceGrid.Sample Sample(double throttle, double alt, double mach, double abFrac, double a8Frac = -1.0);

        /// <summary>自检/状态栏用：这一路是怎么来的。</summary>
        string Describe();
    }

    // 旧网格和测试采样器没有节流，三种请求都可直接插值。保留 ICycleSampler 的兼容性。
    public static class CycleSampling
    {
        public static PerformanceGrid.Sample SampleLive(this ICycleSampler sampler, double throttle, double alt,
                                                        double mach, double abFrac, double a8Frac = -1.0)
        {
            return sampler.Sample(throttle, alt, mach, abFrac, a8Frac);
        }

        public static PerformanceGrid.Sample SampleExact(this ICycleSampler sampler, double throttle, double alt,
                                                         double mach, double abFrac, double a8Frac = -1.0)
        {
            var rt = sampler as RealtimeSampler;
            return rt != null ? rt.SampleExact(throttle, alt, mach, abFrac, a8Frac)
                              : sampler.Sample(throttle, alt, mach, abFrac, a8Frac);
        }

        public static PerformanceGrid.Sample SampleReference(this ICycleSampler sampler, double alt, double mach,
                                                             double abFrac, double a8Frac = -1.0)
        {
            var rt = sampler as RealtimeSampler;
            return rt != null ? rt.SampleReference(alt, mach, abFrac, a8Frac)
                              : sampler.Sample(1.0, alt, mach, abFrac, a8Frac);
        }
    }

    /// <summary>预解网格，干湿之间按加力比例线性混合。</summary>
    public sealed class GridSampler : ICycleSampler
    {
        public PerformanceGrid Dry;
        public PerformanceGrid Wet;

        public GridSampler(PerformanceGrid dry, PerformanceGrid wet = null)
        {
            Dry = dry;
            Wet = wet;
        }

        public PerformanceGrid.Sample Sample(double throttle, double alt, double mach, double abFrac, double a8Frac = -1.0)
        {
            PerformanceGrid.Sample s = Dry != null ? Dry.Interp(throttle, alt, mach) : new PerformanceGrid.Sample();
            if (Wet == null || abFrac <= 0.0 || !s.Valid) return s;
            PerformanceGrid.Sample w = Wet.Interp(throttle, alt, mach);
            if (!w.Valid) return s;
            // 加力只多烧油、多一个推力增量，进气量不动（涡轮前那一段没变）。
            s.Thrust += (w.Thrust - s.Thrust) * abFrac;
            s.AbFuelFlow = Math.Max(0, w.FuelFlow - s.FuelFlow) * abFrac;
            s.FuelFlow += s.AbFuelFlow;
            s.T7 += (w.T7 - s.T7) * abFrac;
            s.Sfc = s.Thrust > 1e-6 ? s.FuelFlow * 3600.0 / s.Thrust : s.Sfc;
            return s;
        }

        public string Describe()
        {
            if (Dry == null) return "网格：没有";
            return string.Format("网格：{0}×{1}×{2} 点{3}（预解插值）",
                Dry.Nt, Dry.Na, Dry.Nm, Wet != null ? "，另有一张加力表" : "");
        }
    }

    /// <summary>
    /// 实时工作点、精确采样和面板参考值分别管理。只有实时工作点受 Hz 和容差影响。
    /// </summary>
    public sealed class RealtimeSampler : ICycleSampler
    {
        // Flight only. A bounded, thread-local set avoids locks between engines.
        private struct Point
        {
            internal string Key;
            internal double T, Alt, Mach, Ab, Area, Restriction;
            internal PerformanceGrid.Sample Result;
        }
        [ThreadStatic] private static Point[] _points;
        [ThreadStatic] private static int _count, _frame;
        [ThreadStatic] private static float _fixedTime;
        private string _key;
        private bool _sharing;
        private int _activeFrame;
        private float _activeTime;
        internal int SharedHits { get; private set; }

        internal string SharingKey
        {
            get
            {
                if (_install != null && !_install.CanShare) return null;
                return _key ?? (_key = DesignSignature.Of(_design) + "|" + DesignSignature.Of(_consts)
                    + "|" + _maxIter + "|" + (_install?.Signature ?? ""));
            }
        }

        internal void BeginFlightStep(int frame, float fixedTime)
        {
            if (_points == null) _points = new Point[32];
            if (_frame != frame || _fixedTime != fixedTime)
            {
                Array.Clear(_points, 0, _count);
                _count = 0;
                _frame = frame;
                _fixedTime = fixedTime;
            }
            _sharing = SharingKey != null;
            _activeFrame = frame;
            _activeTime = fixedTime;
        }

        private readonly EngineDesignData _design;
        private readonly DesignConstants _consts;
        private readonly int _maxIter;
        // Only the live gas path sees the previous physics step's restriction.
        private double _restriction = 1, _lastRestriction = 1;
        public void SetRestriction(double scale)
        {
            lock (_lock) _restriction = Math.Max(.70, Math.Min(1, scale));
        }
        /// <summary>机上装的独立进气道合计口径（没装为 null）。</summary>
        private IntakeInstall _install, _auxInstall;
        public IntakeInstall Install
        {
            get { return _install; }
            set
            {
                lock (_lock)
                {
                    if (_install == value) return;
                    _install = value;
                    Invalidate();
                }
            }
        }
        private readonly object _lock = new object();

        private PerformanceGrid.Sample _last = new PerformanceGrid.Sample();
        private bool _hasLast;
        private double _lastKeyT = double.NaN, _lastKeyA, _lastKeyM, _lastKeyAb, _lastKeyA8;

        /// <summary>刷新频率（Hz）。0 或负数 = 每帧都算（默认）。</summary>
        public double Hz = 0.0;
        /// <summary>
        /// 用"变化不大就不重算"的容差缓存。
        ///
        /// 教训：这个缓存一开，读数就不是连续的——值在容差里被冻住，出界那一刻跳一下。
        /// 玩家看到的"数据抖动"有一半是它造成的：alt 容差 15 m、马赫 0.02，
        /// 飞起来大概每秒跳几次，振幅按推力对不同量的敏感度算得出好几个百分点。
        /// 现在默认关掉：单次 Solve 只要 0.1~0.25 ms，每帧算百分之一点几的帧时间，
        /// 比"跳"划算得多。留着这个开关是为了给极端低端机一个退路。
        /// </summary>
        public bool UseToleranceCache = false;
        /// <summary>两次计算之间允许的油门/高度/马赫变化：小到不用重算就不重算。</summary>
        public double TolThrottle = 0.01, TolAlt = 15.0, TolMach = 0.02, TolAb = 0.02;
        /// <summary>算过多少次、最近一次耗时（毫秒）——自检与状态栏都用这个数。</summary>
        public int SolveCount;
        public double LastMs;
        public string LastError = "";

        public RealtimeSampler(EngineDesignData d, DesignConstants c, int maxIter = 24,
                               IntakeInstall install = null)
        {
            _design = d;
            Install = install;
            _consts = c;
            _maxIter = maxIter;
        }

        public PerformanceGrid.Sample Sample(double throttle, double alt, double mach, double abFrac, double a8Frac = -1.0)
        {
            lock (_lock)
            {
                double area = a8Frac >= 0.0 ? a8Frac : abFrac;
                if (_hasLast && Hz > 0.0 && NowMs() - _lastSolveMs < 1000.0 / Hz) return _last;
                if (_hasLast && Math.Abs(_restriction - _lastRestriction) < .001 && UseToleranceCache && _last.Valid
                    && Math.Abs(throttle - _lastKeyT) <= TolThrottle
                    && Math.Abs(alt - _lastKeyA) <= TolAlt && Math.Abs(mach - _lastKeyM) <= TolMach
                    && Math.Abs(abFrac - _lastKeyAb) <= TolAb && Math.Abs(area - _lastKeyA8) <= TolAb)
                    return _last;

                _last = SolveNow(throttle, alt, mach, abFrac, a8Frac, true);
                _lastRestriction = _restriction;
                _lastKeyT = throttle;
                _lastKeyA = alt;
                _lastKeyM = mach;
                _lastKeyAb = abFrac;
                _lastKeyA8 = area;
                _lastSolveMs = NowMs();
                _hasLast = true;
                return _last;
            }
        }

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        internal Func<double> NowMs = () => Clock.Elapsed.TotalMilliseconds;
        private double _lastSolveMs, _referenceMs;
        private PerformanceGrid.Sample _reference;

        public PerformanceGrid.Sample SampleExact(double throttle, double alt, double mach, double abFrac, double a8Frac = -1.0)
        {
            lock (_lock) { return SolveNow(throttle, alt, mach, abFrac, a8Frac); }
        }

        // 仅供原版 maxThrust 显示。命中真实满油门工作点时连参考求解也可以省掉。
        public PerformanceGrid.Sample SampleReference(double alt, double mach, double abFrac, double a8Frac = -1.0)
        {
            lock (_lock)
            {
                if (_hasLast && _lastRestriction == 1 && _lastKeyT == 1.0 && _lastKeyA == alt && _lastKeyM == mach
                    && _lastKeyAb == abFrac && _lastKeyA8 == (a8Frac >= 0.0 ? a8Frac : abFrac))
                    return _last;
                if (_reference == null || NowMs() - _referenceMs >= 250.0)
                {
                    _reference = SolveNow(1.0, alt, mach, abFrac, a8Frac);
                    _referenceMs = NowMs();
                }
                return _reference;
            }
        }

        private PerformanceGrid.Sample SolveNow(double throttle, double alt, double mach, double abFrac, double a8Frac, bool live = false)
        {
            double area = a8Frac >= 0 ? a8Frac : abFrac;
            double restriction = live ? _restriction : 1;
            bool share = _sharing && _points != null && _activeFrame == _frame && _activeTime == _fixedTime;
            if (share)
            {
                for (int i = 0; i < _count; ++i)
                {
                    var p = _points[i];
                    if (p.T != throttle || p.Alt != alt || p.Mach != mach || p.Ab != abFrac ||
                        p.Area != area || p.Restriction != restriction || p.Key != _key) continue;
                    // A live solve also updates this engine's intake telemetry.
                    if (live && _install != null && _install.Present)
                    {
                        try { _install.ToSolution(alt, mach, _design.EngineFaceArea(), _design.EngineFaceMach()); }
                        catch (Exception) { break; } // Fall back to the normal solver's error handling.
                    }
                    SharedHits++;
                    LastError = "";
                    LastMs = 0;
                    return p.Result.Copy();
                }
            }
            long start = Stopwatch.GetTimestamp();
            PerformanceGrid.Sample s = new PerformanceGrid.Sample();
            try
            {
                if (!live && _auxInstall == null && Install != null) _auxInstall = Install.ForSampling();
                OffDesignResult o = OffDesign.Solve(_design, alt, mach, throttle, abFrac, _consts, _maxIter,
                                                    -1.0, 0.0, live ? _restriction : 1.0, 0, live ? Install : _auxInstall, a8Frac);
                if (o.Converged && !o.Windmill)
                {
                    s.Twin = o.Twin;
                    s.Low = o.Lpc;
                    s.High = o.Hpc;
                }
                s.Thrust = o.Ok ? o.NetThrust : 0.0;
                s.Sfc = o.Ok ? o.Sfc : 0.0;
                s.MassFlow = o.MdotAir;
                s.MdotCore = o.MdotCore;
                s.ThrustCore = o.ThrustCore;
                s.FuelFlow = o.FuelFlow;
                s.AbFuelFlow = o.AbFuelFlow;
                s.T3 = o.T3;
                s.N1 = o.N1Pct;
                s.N2 = o.N2Pct;
                s.N3 = o.N3Pct;
                s.Egt = o.T5;
                s.T7 = o.T7;
                s.NozzleMachE = o.NozzleMachE;
                s.NozzlePeOverAmbient = o.NozzlePeOverAmbient;
                if (_consts != null && _consts.A8 > 0 && o.A8Used > 0)
                    s.NozzleAreaRatio = o.A8Used / _consts.A8;
                s.T4 = o.T4;
                // 剩余功率：推力变化的快慢由它决定（见 SpoolDynamics），所以跟着采样点一起带出去。
                s.WComp = o.SpoolReferencePower;
                s.SurplusW = SpoolDynamics.HeadroomW(o);
                s.Valid = o.Ok && o.NetThrust > 0.0;
                if (!o.Ok && o.Errors.Count > 0) LastError = o.Errors[0];
                else LastError = "";
            }
            catch (Exception e)
            {
                LastError = e.GetType().Name + ": " + e.Message;
                s.Valid = false;
            }
            LastMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            if (share && _count < _points.Length && s.Valid && string.IsNullOrEmpty(LastError))
                _points[_count++] = new Point { Key = _key, T = throttle, Alt = alt, Mach = mach,
                    Ab = abFrac, Area = area, Restriction = restriction, Result = s.Copy() };
            SolveCount++;
            return s;
        }

        /// <summary>设计换了（玩家在 VAB 里改了参数）：把手里的缓存作废。</summary>
        public void Invalidate()
        {
            lock (_lock) { _key = null; _sharing = false; _restriction = _lastRestriction = 1; _hasLast = false; _reference = null; _auxInstall = null; _lastKeyT = double.NaN; }
        }

        public string Describe()
        {
            return string.Format("实时：{0}｜已算 {1} 次｜最近 {2:F2} ms{3}",
                Hz > 0.0 ? string.Format("{0:F0} Hz", Hz) : "每帧算", SolveCount, LastMs,
                string.IsNullOrEmpty(LastError) ? "" : "｜上一处不成立：" + LastError);
        }
    }
}
