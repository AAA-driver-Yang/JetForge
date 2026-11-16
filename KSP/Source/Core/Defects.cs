using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>
    /// 设计缺陷在飞行中的兑现。
    ///
    /// 到这里之前，判据只是设计器里的一行字：玩家看到"高压压气机级负荷过高"，
    /// 然后照样满油门飞。真机不是这样——级负荷高了会喘振，涡轮超温了会烧，
    /// 燃烧室太短会在高空熄火。这一层把判据翻译成"你今天这趟飞得成什么样"。
    ///
    /// 三条原则：
    /// 1) 只兑现能感知的后果（推力掉、油耗涨、熄火、降额），不做隐藏系数；
    /// 2) 确定性：不用随机数，喘振用相位计时器，这样命令行回归能断言；
    /// 3) 不掩盖原因：状态栏必须说出是哪一条判据在咬人。
    /// </summary>
    public sealed class DefectRuntime
    {
        /// <summary>热端累计损伤 0~1，1 = 烧蚀降额。</summary>
        public double Damage;
        /// <summary>本轮喘振剩余时间（秒）。</summary>
        public double SurgeTimer;
        /// <summary>喘振相位（秒），用于周期性起伏。</summary>
        public double SurgePhase;
        /// <summary>刚触发熄火（模块读一次就清）。</summary>
        public bool JustBlownOut;
        /// <summary>本次评估的推力乘子。</summary>
        public double ThrustScale = 1.0;
        /// <summary>本次评估的油耗乘子（喘振时燃烧效率掉，油耗相对上升）。</summary>
        public double FuelScale = 1.0;
        /// <summary>状态栏一句话。</summary>
        public string State = "正常";
        /// <summary>最严重的那条判据的键。</summary>
        public string Cause = "";
        /// <summary>是否处于喘振中。</summary>
        public bool Surging;

        public void Reset()
        {
            Damage = 0.0; SurgeTimer = 0.0; SurgePhase = 0.0;
            JustBlownOut = false; ThrustScale = 1.0; FuelScale = 1.0;
            State = "正常"; Cause = ""; Surging = false;
        }
    }

    public static class Defects
    {
        /// <summary>喘振一个周期多长（秒）。真机喘振是间歇性的"砰—砰"，不是持续抖。</summary>
        public const double SurgePeriod = 0.55;
        /// <summary>一个周期里喘振占多久。</summary>
        public const double SurgeDuty = 0.55;
        /// <summary>喘振时推力还剩多少。</summary>
        public const double SurgeThrust = 0.45;
        /// <summary>涡轮超温多少倍开始累积损伤。</summary>
        public const double DamageGrace = 1.00;
        /// <summary>满超温（=限值 12%）下多久把涡轮烧到降额（秒）。</summary>
        public const double DamageSeconds = 90.0;
        /// <summary>烧蚀后的永久降额。</summary>
        public const double BurntDerate = 0.85;

        /// <summary>把判据列表折成一个"风险档案"：哪一类缺陷、有多严重（0~1）。</summary>
        public sealed class Risk
        {
            public double Surge;      // 喘振/失速
            public double OverTemp;   // 超温
            public double Blowout;    // 贫油熄火
            public double Overspeed;  // 叶尖超速
            public string SurgeCause = "";
            public string TempCause = "";
            public string BlowCause = "";
            public string SpeedCause = "";
        }

        public static Risk Read(List<Finding> findings)
        {
            Risk r = new Risk();
            if (findings == null) return r;
            for (int i = 0; i < findings.Count; i++)
            {
                Finding f = findings[i];
                if (f == null) continue;
                if (f.LevelValue == Level.Ok) continue;
                // 余量越负越严重：-10% 给 0.5，-30% 给 1.0
                double sev = Math.Max(0.0, Math.Min(1.0, -f.MarginFrac * 3.0));
                // 已经是 FAIL 的判据至少算"实打实的风险"——哪怕数字上只差一点点，
                // 它也是设计者不该忽略的那一行。以前按余量线性算，一条 FAIL 只拿到 0.05，
                // 飞行里等于没有后果，判据就白写了。
                if (f.LevelValue == Level.Fail) sev = Math.Max(sev, 0.30);
                // WARN 封顶：踩线的设计可以飞，只是没余量。给它 0.30 以上就等于
                // 让一台"能用但不宽裕"的发动机天天喘——玩家会把这当成 bug。
                else sev = Math.Min(sev, 0.25);
                if (sev <= 0.0) sev = 0.05;   // 只是"踩线"，给一点底噪
                string k = f.Key ?? "";
                if (k.EndsWith(".surge", StringComparison.Ordinal)
                    || k.EndsWith(".phi_high", StringComparison.Ordinal)
                    || k.EndsWith(".stagepi", StringComparison.Ordinal)
                    || k.EndsWith(".stages", StringComparison.Ordinal))
                {
                    if (sev > r.Surge) { r.Surge = sev; r.SurgeCause = f.Message; }
                }
                else if (k == "T4" || k == "EGT" || k == "T3" || k.EndsWith(".temp", StringComparison.Ordinal))
                {
                    if (sev > r.OverTemp) { r.OverTemp = sev; r.TempCause = f.Message; }
                }
                else if (k == "LBO" || k == "burner.liner" || k == "rich" || k == "far")
                {
                    if (sev > r.Blowout) { r.Blowout = sev; r.BlowCause = f.Message; }
                }
                else if (k.EndsWith(".tip_speed", StringComparison.Ordinal)
                         || k.EndsWith(".overspeed", StringComparison.Ordinal)
                         || k.EndsWith(".ncor", StringComparison.Ordinal))
                {
                    if (sev > r.Overspeed) { r.Overspeed = sev; r.SpeedCause = f.Message; }
                }
            }
            return r;
        }

        /// <summary>
        /// 推进一步。dt ≤ 0 当作"初始化"，只算静态度、不推进计时。
        /// </summary>
        public static void Step(Risk risk, DefectRuntime rt, double dt,
                                double throttle, double t4, double t4Limit,
                                double far, double alt)
        {
            if (rt == null) return;
            rt.JustBlownOut = false;
            rt.ThrustScale = 1.0;
            rt.FuelScale = 1.0;
            rt.Surging = false;
            rt.Cause = "";
            rt.State = "正常";

            if (risk == null) return;

            // ① 喘振：只在高功率区间犯病。真机慢车不会喘（低压比、大裕度），
            //    所以这里用一个"功率门槛"而不是全程概率——否则玩家慢车也在抖，没法开。
            bool highPower = throttle > 0.55;
            bool hotEnough = t4 > t4Limit * 0.80;
            if (risk.Surge > 0.05 && highPower && hotEnough)
            {
                if (rt.SurgeTimer > 0.0)
                {
                    rt.SurgeTimer -= Math.Max(dt, 0.0);
                }
                else
                {
                    // 相位推进：风险越高，喘振占空比越大，但周期不变（这是"砰—砰"的节奏）
                    rt.SurgePhase += Math.Max(dt, 0.0);
                    if (rt.SurgePhase >= SurgePeriod * (1.0 - SurgeDuty))
                    {
                        rt.SurgePhase = 0.0;
                        if (risk.Surge > 0.25)
                            rt.SurgeTimer = SurgePeriod * SurgeDuty * Math.Min(1.0, risk.Surge + 0.2);
                    }
                }

                if (rt.SurgeTimer > 0.0)
                {
                    rt.Surging = true;
                    rt.ThrustScale = SurgeThrust;
                    // 喘振时燃烧没停，但推力没了——油照样烧，所以 SFC 会暴涨。
                    rt.FuelScale = 1.0 / SurgeThrust;
                    rt.State = "喘振";
                    rt.Cause = risk.SurgeCause;
                }
                else
                {
                    // 只有风险确实不小才报"边缘"。否则一条无关痛痒的 WARN 就让状态栏
                    // 常年挂着"喘振边缘"，玩家会把它当装饰看，真喘起来反而不信了。
                    if (risk.Surge > 0.30)
                    {
                        rt.State = "喘振边缘";
                        if (risk.SurgeCause.Length > 0) rt.Cause = risk.SurgeCause;
                    }
                }
            }

            // ② 涡轮超温：不是"立刻烧穿"，是累计损伤。烧穿了就永久降额。
            if (risk.OverTemp > 0.05 || (t4Limit > 0.0 && t4 > t4Limit * DamageGrace))
            {
                double over = t4Limit > 0.0 ? Math.Max(0.0, t4 / t4Limit - DamageGrace) : 0.0;
                double rate = over / 0.12 / DamageSeconds;   // 超温 12% → 90 秒烧穿
                if (rate > 0.0)
                {
                    rt.Damage = Math.Min(1.0, rt.Damage + rate * Math.Max(dt, 0.0));
                    if (rt.Damage < 1.0)
                    {
                        rt.State = rt.Surging ? "喘振" : "涡轮超温";
                        rt.Cause = rt.Cause.Length > 0 ? rt.Cause : risk.TempCause;
                    }
                }
            }

            // ③ 烧穿之后：永久降额，且再也不会回到满推力
            if (rt.Damage >= 1.0)
            {
                rt.ThrustScale *= BurntDerate;
                rt.State = rt.Surging ? "喘振（涡轮已烧蚀）" : "涡轮烧蚀降额";
                if (risk.TempCause.Length > 0) rt.Cause = risk.TempCause;
            }

            // ④ 贫油熄火：只有"燃烧室太短"或"设计点贫油"这类缺陷才会在高空犯。
            //    不用随机数——用"高度 + 贫油度"算一个确定性判据，玩家能学会避开。
            bool leanEnough = far > 0.0 && far < 0.0055;
            bool thinAir = alt > 9000.0;
            if (risk.Blowout > 0.05 && leanEnough && thinAir && throttle < 0.75)
            {
                rt.JustBlownOut = true;
                rt.ThrustScale = 0.0;
                rt.State = "贫油熄火";
                rt.Cause = risk.BlowCause;
            }

            // ⑤ 叶尖超速：不熄火，但效率和寿命都掉——推力打个折，油耗升。
            if (risk.Overspeed > 0.05 && !rt.Surging && rt.Damage < 1.0 && !rt.JustBlownOut)
            {
                rt.ThrustScale *= 1.0 - 0.10 * risk.Overspeed;
                rt.FuelScale *= 1.0 + 0.10 * risk.Overspeed;
                if (rt.State == "正常")
                {
                    rt.State = "叶尖超速";
                    rt.Cause = risk.SpeedCause;
                }
            }
        }

        /// <summary>给状态栏和日志用的一句话。</summary>
        public static string Describe(Risk risk, DefectRuntime rt)
        {
            if (rt == null) return "缺陷：未评估";
            string s = string.Format("缺陷：{0}｜推力 ×{1:F2}｜油耗 ×{2:F2}｜损伤 {3:P0}",
                rt.State, rt.ThrustScale, rt.FuelScale, rt.Damage);
            if (rt.Cause.Length > 0) s += "｜起因：" + rt.Cause;
            return s;
        }
    }
}