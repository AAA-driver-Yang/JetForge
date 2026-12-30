using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>
    /// "烧这些油，转速会自己落到哪儿"——把解算器的稳态油量-转速关系抽成一张可按油量反查的表。
    ///
    /// 为什么需要它：以前油门直接当转速目标，于是"油门到底"和"油量下限"是两件事，
    /// 玩家没法表达"我就要少给油"。真机上飞行员推的是燃油计量阀，转速是**结果**：
    /// 油给多少，涡轮就产多少功，压气机吃不完的那部分才拿去加速转子。
    ///
    /// 这张表就是解算器在回答"给定转速，这台机器稳态要烧多少油"：
    /// 沿转速扫若干点各解一次，得到 `(转速, 油量)` 的单调曲线，反查就是
    /// "烧 X kg/s 时平衡在哪个转速"。低于表底的油量说明**没有任何转速能用这么点油维持**，
    /// 此时返回 0——让转子按惯量往下溜，掉到哪儿由解算器接着说。
    ///
    /// 这张表不进存档、不参与设计：它是运行期的查表，跟着高度/马赫/加力比例重新算。
    /// </summary>
    public sealed class FuelSchedule
    {
        /// <summary>扫多少个转速点。9 个够把曲线形状抓住，再多就只是让建表变慢。</summary>
        public const int Points = 9;

        public const double LoSpool = 0.0;
        public const double HiSpool = 1.00;

        public double Alt, Mach, AbFrac;

        /// <summary>扫掠用的转速点（换算转速比例 0~1）。</summary>
        public readonly double[] Spool = new double[Points];

        /// <summary>对应稳态油量（kg/s）。强制单调不减——见 <see cref="Build"/> 里的说明。</summary>
        public readonly double[] Fuel = new double[Points];

        /// <summary>满转速推力（N）。FADEC 要拿它把推力误差归一化。</summary>
        public double FullThrust, IdleThrust;

        public bool Valid;
        public int FirstValid { get; private set; }
        private int _next;
        private int _lastFrame = -1;

        /// <summary>表底油量：再少就没有稳态了（这是"最低可用喷油量"的运行期口径）。</summary>
        public double MinFuel { get { return Valid ? Fuel[FirstValid] : 0.0; } }

        /// <summary>表顶油量：满转速稳态油量。</summary>
        public double MaxFuel { get { return Valid ? Fuel[Points - 1] : 0.0; } }

        /// <summary>
        /// 建表。`sampler` 就是飞行中用的那个（网格或实时解算都行）。
        ///
        /// 单调化不是洁癖：低转速段解算器可能给出"转速更低反而更费油"的点
        /// （风车摩擦、燃烧效率极低时油气比乱飘）。带这种点的表反查会给出两个答案，
        /// 于是转速在两点之间来回跳——表现成"油量没变、转速自己抖"。
        /// 取前缀最大值之后，"油越多转速越高"这条基本事实就是硬约束。
        /// </summary>
        public static FuelSchedule Build(ICycleSampler sampler, double alt, double mach, double abFrac)
        {
            var table = Begin(alt, mach, abFrac);
            if (sampler != null) table.Advance(sampler, 0, Points);
            return table;
        }

        public static FuelSchedule Begin(double alt, double mach, double abFrac)
        {
            return new FuelSchedule { Alt = alt, Mach = mach, AbFrac = abFrac };
        }

        public bool NeedsRefresh(double alt, double mach, double abFrac)
        {
            return Math.Abs(alt - Alt) > 500.0 || Math.Abs(mach - Mach) > 0.05 || Math.Abs(abFrac - AbFrac) > 0.10;
        }

        // 固定建表时的工况。即使同一渲染帧有多个物理步或对称发动机，也只扣一次预算。
        public bool Advance(ICycleSampler sampler, int frame, int budget = 2)
        {
            if (_next == Points || _lastFrame == frame) return _next == Points;
            _lastFrame = frame;
            while (_next < Points && budget-- > 0)
            {
                int i = _next;
                double x = LoSpool + (HiSpool - LoSpool) * i / (Points - 1.0);
                var sample = sampler.SampleExact(x, Alt, Mach, AbFrac);
                Spool[i] = x;
                // Only the main burner drives spool equilibrium. Keep wet thrust for feedback.
                double main = sample == null ? 0 : sample.FuelFlow - sample.AbFuelFlow;
                if (sample == null || !sample.Valid || !(main > 0.0) || double.IsInfinity(main)
                    || !(sample.Thrust > 0.0) || double.IsInfinity(sample.Thrust))
                {
                    // 只允许反查与满转速连通的自持段。缺口以下的孤立点不参与插值。
                    FirstValid = i + 1;
                }
                else
                {
                    if (i == FirstValid) IdleThrust = sample.Thrust;
                    Fuel[i] = i == FirstValid ? main : Math.Max(Fuel[i - 1], main);
                    if (i == Points - 1) FullThrust = sample.Thrust;
                }
                _next++;
            }
            if (_next != Points) return false;
            Valid = FirstValid < Points - 1 && FullThrust > 0.0 && Fuel[Points - 1] > Fuel[FirstValid];
            return true;
        }

        /// <summary>只在有效段内插值，越界时返回最近端点。</summary>
        public double FuelAt(double spool)
        {
            if (!Valid || double.IsNaN(spool)) return 0.0;
            if (spool <= Spool[FirstValid]) return MinFuel;
            for (int i = FirstValid; i < Points - 1; i++)
            {
                if (spool > Spool[i + 1]) continue;
                double t = (spool - Spool[i]) / (Spool[i + 1] - Spool[i]);
                return Fuel[i] + (Fuel[i + 1] - Fuel[i]) * t;
            }
            return MaxFuel;
        }

        /// <summary>低于可持续区间的油量没有平衡点，返回零让转子惰转。</summary>
        public double SpoolFor(double fuelKgPerSec)
        {
            if (!Valid || double.IsNaN(fuelKgPerSec) || double.IsInfinity(fuelKgPerSec) || fuelKgPerSec < MinFuel)
                return 0.0;
            if (fuelKgPerSec == MinFuel) return Spool[FirstValid];
            if (fuelKgPerSec >= MaxFuel) return HiSpool;
            for (int i = FirstValid; i < Points - 1; i++)
            {
                double f0 = Fuel[i], f1 = Fuel[i + 1];
                if (fuelKgPerSec > f1) continue;
                if (f1 - f0 < 1e-9) return Spool[i + 1];
                return Spool[i] + (Spool[i + 1] - Spool[i]) * ((fuelKgPerSec - f0) / (f1 - f0));
            }
            return HiSpool;
        }

        // 每台发动机各用一份过渡表，共享的已完成表始终只读。
        internal void Blend(FuelSchedule from, FuelSchedule to, double t)
        {
            Alt = to.Alt;
            Mach = to.Mach;
            AbFrac = to.AbFrac;
            FirstValid = to.FirstValid;
            IdleThrust = from.IdleThrust + (to.IdleThrust - from.IdleThrust) * t;
            FullThrust = from.FullThrust + (to.FullThrust - from.FullThrust) * t;
            for (int i = FirstValid; i < Points; i++)
            {
                Spool[i] = to.Spool[i];
                Fuel[i] = from.Fuel[i] + (to.Fuel[i] - from.Fuel[i]) * t;
            }
            Valid = true;
        }

        /// <summary>一行自检/日志文字。</summary>
        public string Describe()
        {
            if (!Valid) return Loc.T("油量-转速表：建不起来（解算器没给出有效点）", "Fuel-to-speed table: cannot be built (the solver gave no valid point)");
            return string.Format(Loc.T("油量-转速表：{0:F0} m / M{1:F2}｜油量 {2:F3}~{3:F3} kg/s｜", "Fuel-to-speed table: {0:F0} m / M{1:F2} | fuel {2:F3}~{3:F3} kg/s |")
                + "0.15→{4:F3}、0.60→{5:F3}、1.00→{6:F3}",
                Alt, Mach, MinFuel, MaxFuel, FuelAt(0.15), FuelAt(0.60), FuelAt(1.00));
        }
    }

    /// <summary>在飞行主线程分帧建表。只共享同帧、同设计和完全相同工况的任务。</summary>
    public sealed class FuelScheduleRefresh
    {
        private static readonly List<KeyValuePair<string, FuelSchedule>> Jobs = new List<KeyValuePair<string, FuelSchedule>>();
        private static int _jobFrame = -1;

        private readonly string _key;
        private readonly FuelSchedule _blend = new FuelSchedule();
        private FuelSchedule _current, _pending, _previous;
        private int _retryFrame;
        private double _progress;

        public FuelScheduleRefresh(string key) { _key = key; }

        private FuelSchedule Start(int frame, double alt, double mach, double ab)
        {
            if (string.IsNullOrEmpty(_key)) return FuelSchedule.Begin(alt, mach, ab);
            if (frame != _jobFrame) { Jobs.Clear(); _jobFrame = frame; }
            foreach (var job in Jobs)
            {
                var table = job.Value;
                if (table.Alt == alt && table.Mach == mach && table.AbFrac == ab && job.Key == _key)
                    return table;
            }
            var next = FuelSchedule.Begin(alt, mach, ab);
            Jobs.Add(new KeyValuePair<string, FuelSchedule>(_key, next));
            return next;
        }

        public FuelSchedule Step(ICycleSampler sampler, int frame, double dt, double alt, double mach, double ab)
        {
            // 大幅跳转后不交付旧工况的半成品；连续加力过渡仍允许完成一次扫描。
            if (_pending != null && (Math.Abs(alt - _pending.Alt) > 2000.0 || Math.Abs(mach - _pending.Mach) > 0.2))
                _pending = null;
            if (_pending == null && frame >= _retryFrame && (_current == null || _current.NeedsRefresh(alt, mach, ab)))
                _pending = Start(frame, alt, mach, ab);

            if (_pending != null && _pending.Advance(sampler, frame, sampler is GridSampler ? FuelSchedule.Points : 2))
            {
                // 只有完整表才能交接。失败时停止沿用过期表，沿用飞行层原有的杆位回退。
                _previous = _current;
                _current = _pending.Valid ? _pending : null;
                _pending = null;
                _progress = 0.0;
                if (_current == null) _retryFrame = frame + 30;
                // 自持区间发生变化时不可跨缺口混合。
                if (_current == null || (_previous != null && _previous.FirstValid != _current.FirstValid))
                    _previous = null;
            }
            if (_previous == null) return _current;
            _progress += Math.Max(0.0, dt) / 0.10;
            if (_progress >= 1.0) { _previous = null; return _current; }
            _blend.Blend(_previous, _current, _progress);
            return _blend;
        }
    }
}