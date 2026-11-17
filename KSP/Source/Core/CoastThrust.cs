using System;

namespace JetForge.Core
{
    /// <summary>
    /// 熄火瞬间的残余推力。
    ///
    /// 火一灭，转速不会立刻归零（那是 Core/Spool.cs 的事，几十秒量级），
    /// 但推力更不会"这一帧还有、下一帧就没有"——燃烧室里已经烧好的那点气还在往外冲，
    /// 只是几百毫秒就冲完了。
    ///
    /// 这两条时间尺度差了两个数量级：推力 0.2 s 级、转速 5 s 级。
    /// 上一版把两件事都交给转速，结果就是玩家说的"转速不降、推力突变"——
    /// 因为推力其实是被一帧抹平的，而转速根本没被碰到。
    ///
    /// 单独抽出来是因为它必须能被命令行回归量：模块里的那一帧改对了没有，
    /// 只有把"往下溜多久、溜到多少算没了"变成纯函数才验得动。
    /// </summary>
    public static class CoastThrust
    {
        /// <summary>推力衰减的时间常数（秒）。真机熄火到推力基本消失约 0.3~0.5 s。</summary>
        public const double TauSeconds = 0.22;

        /// <summary>低于这个推力（kN）就当没有了——再往下玩家也看不见，留着还白喂油。</summary>
        public const double FloorKN = 0.02;

        /// <summary>
        /// 走一步衰减。`prevKN` 是上一帧的残余推力（第一帧传熄火那一刻的推力），
        /// `dt` 是这一帧的步长。返回值可能是 0：那就是彻底没了。
        /// </summary>
        public static double Step(double prevKN, double dt)
        {
            if (double.IsNaN(prevKN) || prevKN <= 0.0) return 0.0;
            if (double.IsNaN(dt) || dt <= 0.0) return prevKN;
            double v = prevKN * Math.Exp(-dt / TauSeconds);
            return v < FloorKN ? 0.0 : v;
        }

        /// <summary>
        /// 与推力同步衰减的油耗（t/s）。KSP 的推力只能由「油量 × Isp × g」算出来，
        /// 不给油就一点推力也显示不出来，所以残余推力必须带一股残余油。
        /// 总量：10 kN / 5000 s 的机器按 0.22 s 衰减，累计不到 1 克。
        /// </summary>
        public static double StepFuel(double prevTps, double dt)
        {
            if (double.IsNaN(prevTps) || prevTps <= 0.0) return 0.0;
            if (double.IsNaN(dt) || dt <= 0.0) return prevTps;
            return prevTps * Math.Exp(-dt / TauSeconds);
        }

        public static string Describe(double fromKN)
        {
            return string.Format("残余推力 {0:F2} kN 起，{1:F2} s 时间常数衰减，低于 {2:F2} kN 归零",
                fromKN, TauSeconds, FloorKN);
        }
    }
}