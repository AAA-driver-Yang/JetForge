using System;
using JetForge.Core;

namespace JetForge.Test
{
    /// <summary>
    /// 设计点自洽性探针（docs「设计点问题与修改方案」的验收用）。
    ///
    /// 一问：同一台机、同一个工况，(设计点算一次) 与 (变工况在这个工况跑一次)
    /// 给的是不是同一个流量。以前差 3 倍，根因是换算流量律少除以设计点自身的 δ/√θ。
    ///
    /// 跑法：JF_PROBE=design（JF_PRESET 指定单台；不指定就扫五台）
    /// </summary>
    internal static class DesignProbe
    {
        private static readonly string[] Names = { "GTF1100", "RD-33", "J79", "J57", "J85" };

        public static void Run()
        {
            string one = Environment.GetEnvironmentVariable("JF_PRESET");
            string[] names = string.IsNullOrEmpty(one) ? Names : new string[] { one };

            foreach (string name in names)
            {
                EngineDesignData sea = Presets.Build(name);
                if (sea == null) { Console.WriteLine("没有这个预设：" + name); continue; }

                // 海平面（预设原样）与巡航（只搬设计高度/马赫，几何不动）
                Row(name + " 海平面", sea);
                EngineDesignData cruise = sea.Clone();
                cruise.DesignAlt = 11340.0;
                cruise.DesignMach = 0.80;
                Row(name + " 巡航 ", cruise);
            }
        }

        private static void Row(string label, EngineDesignData d)
        {
            CycleResult r = Cycle.SolveDesignPoint(d);
            DesignConstants c = OffDesign.DeriveDesignConstants(d);
            OffDesignResult o = OffDesign.Solve(d, d.DesignAlt, d.DesignMach, 1.0, 0.0, c);

            double ratio = r.MdotAir > 1e-9 && o.MdotAir > 1e-9 ? o.MdotAir / r.MdotAir : 0.0;
            Console.WriteLine(string.Format(
                "{0,-14} 设计 mdot {1,7:F1} F {2,7:F2} opr {3,6:F2} ｜ 变工况 mdot {4,7:F1} F {5,7:F2} opr {6,6:F2} ｜ 流量比 {7,6:F3} ｜ δd {8:F4} √θd {9:F4} ｜ ok {10}",
                label, r.MdotAir, r.Thrust / 1000.0, r.Opr,
                o.MdotAir, o.NetThrust / 1000.0, o.Opr, ratio,
                c.DeltaDesign, c.SqrtThetaDesign, o.Ok));
            if (!o.Ok && o.Errors.Count > 0)
                Console.WriteLine("                   └─ " + string.Join(" | ", o.Errors));
        }
    }
}
