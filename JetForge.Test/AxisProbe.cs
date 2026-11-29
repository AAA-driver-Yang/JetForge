using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static class AxisProbe
    {
        public static void Run()
        {
            string[] names = { "GTF1100", "RD-33", "J79", "J57", "J85" };
            double[] alts = { 0.0, 3000.0 };
            double[] machs = { 0.0, 0.6 };
            for (int k = 0; k < alts.Length; k++)
            {
                Console.WriteLine("==== alt {0:F0} m / M {1:F1} ====", alts[k], machs[k]);
                for (int n = 0; n < names.Length; n++)
                {
                    EngineDesignData d = Presets.Build(names[n]);
                    DesignConstants c = OffDesign.DeriveDesignConstants(d, null);
                    Console.WriteLine("-- {0} shafts {1} fanShaft {2} coreShaft {3}",
                        names[n], d.ShaftCount, d.HasFan ? d.Fan.Shaft : -1,
                        d.Hpc.Stages > 0 ? d.Hpc.Shaft : 0);
                    for (int i = 0; i <= 11; i++)
                    {
                        double thr = 0.02 + (1.0 - 0.02) * i / 11.0;
                        OffDesignResult r = OffDesign.Solve(d, alts[k], machs[k], thr, 0.0, c);
                        if (r == null || !r.Ok)
                        {
                            Console.WriteLine("   thr {0:F2}  no solution", thr);
                            continue;
                        }
                        double rFan = r.WFan > 1.0 ? r.CapLpt / r.WFan : double.NaN;
                        double rCore = r.WComp > 1.0 ? r.CapHpt / r.WComp : double.NaN;
                        Console.WriteLine("   thr {0:F2}  nc {1:F3}  N1 {2:F1}  N2 {3:F1}  Wfan {4:F0}  Wlpt {5:F0}  Wcomp {6:F0}  CapH {7:F0}  CapL {8:F0}  rFan {9:F3}  rCore {10:F3}",
                            thr, r.NCorrected, Pct(r, d, true), Pct(r, d, false),
                            r.WFan / 1000.0, r.WLpt / 1000.0, r.WComp / 1000.0,
                            r.CapHpt / 1000.0, r.CapLpt / 1000.0, rFan, rCore);
                    }
                }
            }
        }

        private static double Pct(OffDesignResult r, EngineDesignData d, bool fan)
        {
            int sh = fan && d.HasFan ? d.Fan.Shaft : (d.Hpc.Stages > 0 ? d.Hpc.Shaft : 0);
            double v;
            if (r.SpeedPct != null && r.SpeedPct.TryGetValue(sh, out v)) return v;
            return double.NaN;
        }
    }
}
