using System;
using System.Collections.Generic;
using System.Text;

namespace JetForge.Core
{
    /// <summary>
    /// 设计评价（Phase3 §6.3）：把一堆判据换成"这台机器现在能不能用、差在哪"。
    ///
    /// 和判据的分工：判据逐条查（28 条），回答"哪个数越界了"；评价回答"那我该怎么办"。
    /// 所以它不说"喘振裕度 12%"，而说"喘振裕度只剩 12%，先把高压压气机加一级或者降点压比"。
    ///
    /// 不做评分。一个 0~100 的分既不能告诉你哪里不行，又会被拿去比大小——
    /// 而这里每一个数背后都是不同的物理量，本来就不能相加。
    /// </summary>
    public sealed class DesignVerdict
    {
        /// <summary>一句话结论：能不能飞。</summary>
        public string Headline = "";

        /// <summary>分组说明，每行一件玩家真正能动手改的事。</summary>
        public List<string> Lines = new List<string>();

        /// <summary>最差等级（Ok / Warn / Fail），与判据同一套词。</summary>
        public string Worst = Level.Ok;

        /// <summary>按"性能 → 热力 → 气路 → 尺寸 → 判据"的顺序拼出来。
        /// `paperThrust` 是设计闭式算出来的纸面推力（设计页那一栏），给了就顺手把
        /// "纸上"和"满油门实飞"的差说清楚——两个数差 8% 而不解释，比不显示更糟。</summary>
        public static DesignVerdict Of(EngineDesignData d, OffDesignResult p, CheckReport rep, double paperThrust = double.NaN)
        {
            DesignVerdict v = new DesignVerdict();
            if (d == null)
            {
                v.Headline = Loc.T("还没有设计", "No design yet");
                v.Worst = Level.Warn;
                return v;
            }
            if (p == null || !p.Ok)
            {
                v.Headline = Loc.T("满油门工况求解失败，请检查参数。", "The full-throttle calculation failed. Check the design inputs.");
                v.Worst = Level.Fail;
                if (p != null)
                    foreach (string e in p.Errors) v.Lines.Add(e);
                return v;
            }
            if (rep != null) v.Worst = rep.Worst;

            // 算得"通过"但推力和进气都是 0，等于什么都没设计。这种情况以前会
            // 落进"能飞，判据全过"那一支——最容易被信的一句错话。手册第 0 页就写着：
            // 空对象算出来的 0 不是性能，是没填。
            if (!(p.NetThrust > 0.0) || !(p.MdotAir > 0.0))
            {
                v.Headline = Loc.T("净推力或进气量不足，请检查入口尺寸和设计工况。", "Insufficient thrust or airflow. Check inlet dimensions and design conditions.");
                v.Worst = Level.Fail;
                v.Lines.Add(string.Format(Loc.T("净推力 {0:F1} kN   ·   进气量 {1:F2} kg/s", "Net thrust {0:F1} kN   ·   Airflow {1:F2} kg/s"),
                    p.NetThrust / 1000.0, p.MdotAir));
                return v;
            }

            int fails = rep != null ? rep.Fails.Count : 0;
            int warns = rep != null ? rep.Warns.Count : 0;
            if (fails > 0)
                v.Headline = string.Format(Loc.T("设计检查未通过 {0} 项，另有 {1} 项警告。", "Failed checks {0}   ·   Warnings {1}"), fails, warns);
            else if (warns > 0)
                v.Headline = string.Format(Loc.T("设计检查有 {0} 项警告。", "Design checks returned {0} warnings."), warns);
            else
                v.Headline = Loc.T("设计检查全部通过。", "All design checks passed.");

            // ---- 性能 ----
            v.Lines.Add(string.Format(Loc.T("性能估算   ·   净推力 {0:F1} kN   ·   耗油率 {1:F4} kg/(N·h)   ·   总压比 {2:F2}", "Net thrust {0:F1} kN   ·   SFC {1:F4} kg/(N·h)   ·   OPR {2:F2}"),
                p.NetThrust / 1000.0, p.Sfc, p.Opr));
            // 纸面推力来自设计闭式，满油门那个数来自部件地图迭代。两条路差得明显时
            // 必须说出来，否则玩家按纸面数配飞机，飞起来差 8% 会以为哪里坏了。
            if (paperThrust > 0.0 && GasState.IsFinite(paperThrust))
            {
                double gap = (p.NetThrust - paperThrust) / paperThrust;
                if (Math.Abs(gap) > 0.03)
                    v.Lines.Add(string.Format(
                        Loc.T("设计点 {0:F1} kN，满油门无加力估算 {1:F1} kN（{2:+0.0;-0.0}%）。两者采用不同工况与流量约束。", "Design point {0:F1} kN. Full dry thrust estimate {1:F1} kN ({2:+0.0;-0.0}%). Operating conditions and flow constraints differ."),
                        paperThrust / 1000.0, p.NetThrust / 1000.0, 100.0 * gap));
            }
            if (!d.HasFan && p.NetThrust < 20e3)
                v.Lines.Add(Loc.T("如需提高涡喷推力，可尝试增大进气口径。", "For more turbojet thrust, try increasing the inlet diameter."));

            // ---- 热力 ----
            // 涡前温度的上限在 TechLevel.T4Limit（材料的账记在年代上），不在燃烧室规格里
            double t4Lim = d.Tech != null ? d.Tech.T4Limit : 0.0;
            string t4Note = t4Lim > 0.0 && p.T4 > t4Lim * 0.98 ? Loc.T("（接近上限）", " (near limit)") : "";
            v.Lines.Add(string.Format(Loc.T("涡轮入口 {0:F0} K{1}   ·   涡轮出口 {2:F0} K   ·   N1 {3:F0}%", "Turbine inlet {0:F0} K{1}   ·   Turbine exit {2:F0} K   ·   N1 {3:F0}%"),
                p.T4, t4Note, p.T5, p.N1Pct));
            if (t4Note.Length > 0)
                v.Lines.Add(string.Format(Loc.T("材料温度上限为 {0:F0} K。可降低 T4 或选择耐温更高的技术年代。", "Material temperature limit is {0:F0} K. Reduce T4 or choose an era with a higher limit."), t4Lim));

            // ---- 气路 ----
            // 喘振裕度只有特性图算得出来；设计点这条路径上没有图，就跳过这一行，
            // 不写"裕度未知"这种没用的字——判据里本来就有喘振那一条。
            if (p.IntakeLimited)
                v.Lines.Add(Loc.T("进气道喉道限流。可增大捕获直径或喉道面积比。", "The intake throat limits flow. Increase capture diameter or throat area ratio."));
            if (p.NozzleCapped)
                v.Lines.Add(Loc.T("喷管喉道限流。可选用可变面积喷管或降低加力油气比。", "The nozzle throat limits flow. Try a variable-area nozzle or reduce the afterburner fuel ratio."));
            if (p.A8OpenRatio > 1.15)
                v.Lines.Add(string.Format(Loc.T("喷管开度超出需求 {0:P0}，可能降低压力推力。", "Nozzle opening exceeds demand by {0:P0}, which may reduce pressure thrust."), p.A8OpenRatio - 1.0));

            // ---- 尺寸与重量 ----
            double mass = 0.0;
            try { MassBreakdown m = MassCost.Estimate(d); mass = m.TotalDry; } catch { mass = 0.0; }
            double len = d.EffectiveLength;
            double dia = d.HasFan && d.Fan != null ? d.Fan.Diameter : d.InletDiameter;
            if (mass > 0.0 && dia > 0.0)
                v.Lines.Add(string.Format(Loc.T("尺寸：长 {0:F2} m｜最大 Ø{1:F2} m｜{2:F0} kg", "Size: {0:F2} m long | max dia {1:F2} m | {2:F0} kg"), len, dia, mass));
            if (len > 0.0 && dia > 0.0 && len / dia > 8.0)
                v.Lines.Add(string.Format(Loc.T("长径比为 {0:F1}，可减少级数或增大直径。", "Length-to-diameter ratio is {0:F1}. Consider fewer stages or a larger diameter."), len / dia));

            return v;
        }

        /// <summary>给日志/自检用的一行版。</summary>
        public string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Headline);
            if (Lines.Count > 0) sb.Append("｜").Append(Lines[0]);
            return sb.ToString();
        }
    }
}