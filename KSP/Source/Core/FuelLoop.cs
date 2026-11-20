using System;

namespace JetForge.Core
{
    /// <summary>
    /// 油门 → 喷油量 →（解算器反查）目标转速。两种控制方式共用这一层。
    ///
    /// 为什么要把"油门"和"转速"之间的这层显式写出来：
    /// 以前油门直接就是转速目标，于是"慢车"是"推力占满油门多少"这种间接口径，
    /// 玩家想表达"我就给这么多油"却说不出话。真机上飞行员推的是燃油计量阀：
    ///
    ///   · **没有控制系统**（液压/机械）：杆位直接对应油量。
    ///     杆到底 = 最低可用喷油量（慢车），这就是"再少就留不住火"的那一档。
    ///   · **有 FADEC**：杆位对应**目标推力**，控制器自己决定烧多少油去凑这个推力。
    ///     凑不到（比如着陆慢车要 2% 而机器最低只能到 12%）它就一路减油——
    ///     减到火留不住，转速自己往下掉，这是控制器的选择造成的物理后果，不是判据。
    ///
    /// 关键点：**转速永远不是这里给的数**。这里只给油量，转速由 <see cref="FuelSchedule"/>
    /// 反查平衡点、再交给转子功率积分逼近。低于表底油量时反查返回 0，
    /// 转子就按惯量一路往下溜——掉多快、掉到哪儿，全由解算器每帧回答。
    /// </summary>
    public sealed class FuelLoop
    {
        /// <summary>FADEC 的积分增益（1/s）：每 1 秒把"归一化推力误差"转成多少归一化油量变化。</summary>
        public const double FadecGain = 3.0;

        /// <summary>满油门油量相对于慢车的倍数地板。表建不起来时的兜底。</summary>
        public const double FallbackFuelRatio = 8.0;

        public bool Fadec;

        /// <summary>最低可用喷油量（kg/s）——慢车档，来自求解器（`DesignConstants.IdleFuelFlow`）。</summary>
        public double IdleFuel;

        /// <summary>满转速稳态油量（kg/s），来自 <see cref="FuelSchedule.MaxFuel"/>。</summary>
        public double MaxFuel;

        /// <summary>FADEC 的积分量：归一化油量 0~1。</summary>
        public double Trim;

        /// <summary>这一帧实际给出的油量（kg/s）。</summary>
        public double Fuel;

        /// <summary>给油低于最低可用量——不是错误，是"火可能留不住"的如实标记。</summary>
        public bool BelowIdle;

        /// <summary>反查出来的目标转速（0 = 这个油量维持不了任何转速）。</summary>
        public double TargetSpool;

        public void Reset()
        {
            // FADEC 的初始油量落在慢车档：刚点火就该是慢车，而不是满油。
            Trim = MaxFuel > 0.0 ? Clamp(IdleFuel / MaxFuel, 0.0, 1.0) : 0.3;
            Fuel = IdleFuel;
            BelowIdle = false;
            TargetSpool = 0.0;
        }

        /// <summary>
        /// 推进一帧。
        /// </summary>
        /// <param name="throttle">抬底后的杆位 0~1。</param>
        /// <param name="dt">这一帧的物理步长（秒）。</param>
        /// <param name="sched">油量-转速表；为 null 或无效时退回"杆位即转速"的老口径。</param>
        /// <param name="demandThrustN">FADEC 的目标推力（N）。只在使用 FADEC 时读。</param>
        /// <param name="actualThrustN">上一帧的实际推力（N）。只在使用 FADEC 时读。</param>
        /// <param name="fullThrustN">满油门推力（N），把推力误差归一化用。</param>
        /// <returns>目标转速 0~1；返回 0 表示"这点油维持不了转速，让它自己掉"。</returns>
        public double Step(double throttle, double dt, FuelSchedule sched,
                           double demandThrustN = 0.0, double actualThrustN = 0.0, double fullThrustN = 0.0)
        {
            if (double.IsNaN(throttle)) throttle = 0.0;
            throttle = Clamp(throttle, 0.0, 1.0);

            double maxFuel = MaxFuel > 0.0 ? MaxFuel : (IdleFuel > 0.0 ? IdleFuel * FallbackFuelRatio : 0.0);
            if (maxFuel < IdleFuel) maxFuel = IdleFuel;

            double fuel;
            if (!Fadec)
            {
                // 液压/机械：杆位就是油量，杆到底就是慢车油量（不是 0）。
                fuel = IdleFuel + (maxFuel - IdleFuel) * throttle;
                Trim = maxFuel > IdleFuel ? (fuel - IdleFuel) / (maxFuel - IdleFuel) : 0.0;
            }
            else
            {
                // 数字控制：杆位是目标推力。误差按满推力归一化，再乘增益与 dt 积分。
                //
                // 杆位映射到 [慢车推力, 满推力]：杆放在底上不是"要 0 推力"（那等于
                // 让地面待机的发动机自己饿死），而是"要慢车推力"——真机的 FADEC
                // 也只在慢车与最大之间选点。低于慢车的油量只能从别处来：限温、喘振
                // 抑制、超转切油，或者玩家开的是无控机器。
                //
                // 注意油量范围是 **[0, 满油门]**，不是从慢车起算：控制器必须有能力把
                // 油压到慢车以下——"要 2%、机器最低只能到 12%"时，它就该一路减到
                // 火留不住为止。把下限钉死在慢车上，等于替物理宣布"这台机器饿不死"。
                double idleFrac = maxFuel > 0.0 ? Clamp(IdleFuel / maxFuel, 0.0, 1.0) : 0.0;
                double loN = fullThrustN > 1.0 ? fullThrustN * idleFrac : 0.0;
                double wantN = loN + Math.Max(fullThrustN - loN, 0.0) * throttle;
                double err = 0.0;
                if (fullThrustN > 1.0) err = (wantN - actualThrustN) / fullThrustN;
                Trim = Clamp(Trim + FadecGain * err * Math.Max(dt, 0.0), 0.0, 1.0);
                fuel = maxFuel * Trim;
            }

            if (double.IsNaN(dt) || dt < 0.0) dt = 0.0;
            Fuel = fuel;
            BelowIdle = IdleFuel > 0.0 && fuel < IdleFuel * 0.999;

            if (sched == null || !sched.Valid) { TargetSpool = throttle; return TargetSpool; }

            TargetSpool = sched.SpoolFor(fuel);
            return TargetSpool;
        }

        /// <summary>一行状态文字，面板与自检都读它。</summary>
        public string Describe()
        {
            return string.Format(Loc.T("{0}｜油量 {1:F3} kg/s（慢车 {2:F3}）｜目标转速 {3:F1}%{4}", "{0} | fuel {1:F3} kg/s (idle {2:F3}) | target speed {3:F1}%{4}"),
                Fadec ? Loc.T("FADEC 目标推力", "FADEC target thrust") : Loc.T("液压 直给油量", "hydraulic: throttle feeds fuel"),
                Fuel, IdleFuel, 100.0 * TargetSpool,
                BelowIdle ? Loc.T("｜低于最低油量", " | below minimum fuel flow") : "");
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v)) return lo;
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}