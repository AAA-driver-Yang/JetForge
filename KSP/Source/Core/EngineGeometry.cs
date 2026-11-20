using System;

namespace JetForge.Core
{
    /// <summary>
    /// 一台发动机的"站位表"：每个部件在轴向哪儿、半径多大。
    ///
    /// 这层是为可视化编辑抽出来的：剖视图、三维网格、重量/造价都得从同一份站位算，
    /// 各算各的就会出现"图上风扇在 30%、模型里在 34%"这种对不上的事。
    /// 纯数学，不引用 UnityEngine——命令行回归也要能用它做断言。
    /// </summary>
    public sealed class EngineStations
    {
        /// <summary>机长（m）。</summary>
        public double L;
        /// <summary>进气口 / 喷口的轴向位置（机头为 +L/2）。</summary>
        public double YIn, YOut;
        /// <summary>风扇叶尖半径、核心机匣半径、进气口内半径、喷口半径。</summary>
        public double RFan, RCore, RIn, RNoz;
        /// <summary>风扇、核心机起点、外涵喷口（风扇舱后缘）、加力段起点、喷管起点。</summary>
        public double YFan, YCoreStart, YBypass, YNoz, YAb;
        /// <summary>外涵喷口半径、加力段长度。</summary>
        public double RBypass, AbLen;
        public bool HasFan, HasAb, HasIpt, HighBypass;

        /// <summary>压气机段末尾（核心机匣开始收窄处）。</summary>
        public double YComp { get { return YCoreStart + (YAb - YCoreStart) * 0.45; } }
        /// <summary>燃烧室中心。</summary>
        public double YBurn { get { return YCoreStart + (YAb - YCoreStart) * 0.60; } }
        /// <summary>涡轮段中心。</summary>
        public double YTurb { get { return YCoreStart + (YAb - YCoreStart) * 0.80; } }
        /// <summary>轴向某个比例处的 y（0 = 核心机起点，1 = 涡轮出口）。</summary>
        public double CoreY(double f) { return YCoreStart + (YAb - YCoreStart) * f; }

        /// <summary>外形最大半径（画图与包围盒用）。</summary>
        public double MaxRadius
        {
            get
            {
                double r = Math.Max(RIn, RCore);
                if (HasFan) r = Math.Max(r, RFan);
                if (HighBypass) r = Math.Max(r, RBypass);
                if (HasAb) r = Math.Max(r, RCore * 1.20);
                return r * 1.06;   // 短舱外皮再厚一点
            }
        }

        public string Summary()
        {
            return string.Format(
                "长 {0:F2} m｜风扇 R{1:F3}｜核心 R{2:F3}｜进气 R{3:F3}｜喷口 R{4:F3}｜{5}{6}{7}{8}",
                L, RFan, RCore, RIn, RNoz,
                HasFan ? "有风扇 " : "无风扇 ",
                HasAb ? "有加力 " : "",
                HasIpt ? "有中压涡轮 " : "",
                HighBypass ? "高涵道" : "");
        }
    }

    public static class EngineGeometry
    {
        /// <summary>
        /// 从设计算出站位表。公式与三维网格的 Measure() 完全同一套——
        /// 这里算出来的数就是模型上量得出来的数，剖视图才谈得上"尺寸占比正确"。
        /// </summary>
        public static EngineStations Of(EngineDesignData d)
        {
            EngineStations s = new EngineStations();
            if (d == null) { s.L = 3.0; s.RCore = 0.2; s.RFan = 0.2; s.RIn = 0.2; s.RNoz = 0.18; return s; }

            s.L = Math.Max((double)d.EffectiveLength, 0.4);
            s.YIn = s.L * 0.5;
            s.YOut = -s.L * 0.5;
            s.HasFan = d.HasFan;
            s.HasAb = d.Afterburner != null && d.Afterburner.Enabled;
            s.HasIpt = d.Ipt != null && d.Ipt.Stages > 0;

            s.RCore = Math.Max((double)d.CoreInletD * 0.5, 0.06);
            s.RFan = s.HasFan
                ? Math.Max((double)d.Fan.Diameter * 0.5, s.RCore * 1.05)
                : s.RCore;
            s.RIn = s.HasFan
                // 1.02 是"叶尖不许被唇口压住"的下限（唇口内缘 0.968RIn，叶尖 0.962RFan）
                ? Math.Max((double)d.InletDiameter * 0.5, s.RFan * 1.02)
                : Math.Max((double)d.InletDiameter * 0.5, s.RCore * 0.95);
            if (d.NacelleDiameter > 0.0)
                s.RIn = Math.Max(s.RIn, (double)d.NacelleDiameter * 0.5);
            // 玩家给了捕获直径，短舱就得跟着长：唇口是捕获面积，短舱比唇口还细是穿模。
            // 长到"面积口径的捕获半径"（喉道比折算后），而不是直径的一半，否则唇口还是会被短舱夹。
            // 没填（=0）时一个数都不动，老存档外形不变。
            if (d.Intake != null && d.Intake.CaptureDiameter > 0.0)
                s.RIn = Math.Max(s.RIn, Math.Sqrt(Math.Max(Intake.CaptureAreaOf(d), 0.0) / Math.PI));

            s.YFan = s.YIn - s.L * 0.10;
            s.YCoreStart = s.YFan - s.L * (s.HasFan ? 0.14 : 0.05);

            int stages = d.Lpt.Stages + d.Hpt.Stages + d.Ipt.Stages;
            double grow = 1.0 + Math.Max(0, Math.Min(12, stages)) * 0.008;
            s.RNoz = s.RCore * 0.88 * grow;
            if (s.HasAb) s.RNoz *= 1.06;

            s.YNoz = s.YOut + s.L * 0.10;
            s.AbLen = 0.0;
            if (s.HasAb)
            {
                double want = d.Afterburner.Length > 0.0 ? (double)d.Afterburner.Length : s.RCore * 3.4;
                // 不许把核心机吃掉：核心段最多让出 32%
                double room = Math.Max(0.06, (s.YCoreStart - s.YNoz) * 0.32);
                s.AbLen = Math.Max(0.06, Math.Min(want, Math.Min(room, s.L * 0.45)));
            }
            s.YAb = s.YNoz + s.AbLen;

            double bpr = 0.0;
            // 探测豁免：算不出涵道比就当 0（按"不是高涵道比"排布外形），比抛异常让整个零件没网格好。
            try { bpr = d.BypassRatio(); } catch { }
            s.HighBypass = s.HasFan && bpr > 2.5;
            if (s.HighBypass)
            {
                s.YBypass = s.YFan - s.L * 0.26;
                s.RBypass = Math.Min(s.RFan * 0.86, s.RCore * 1.72);
                if (s.RBypass < s.RCore * 1.15) s.RBypass = s.RCore * 1.15;
            }
            else
            {
                s.YBypass = s.YFan - s.L * 0.26;
                s.RBypass = s.RFan * 0.86;
            }
            return s;
        }
    }
}