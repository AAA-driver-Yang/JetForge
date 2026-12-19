using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunStationCases()
        {
            foreach (string key in new[] { "J79", "J57", "J85", "RD-33", "GTF1100" })
            {
                var d = Presets.Build(key);
                foreach (bool auto in new[] { false, true })
                {
                    d.LengthAuto = auto;
                    d.Afterburner.Enabled = true;
                    d.Afterburner.Length = .85;
                    var a = EngineLength.Layout(d);
                    var s = EngineGeometry.Of(d);
                    var stations = new[] { s.YIn, s.YFan, s.YFanEnd, s.YCoreStart, s.YLpcEnd, s.YHpcStart,
                        s.YComp, s.YBurnStart, s.YBurnEnd, s.YHptEnd, s.YIptEnd, s.YAb, s.YNoz, s.YOut };
                    bool ordered = true;
                    for (int j = 1; j < stations.Length; j++)
                        ordered &= stations[j] <= stations[j-1] + 1e-9;
                    ExpectTrue(key + " 站位闭合 " + auto, ordered && Math.Abs(s.YIn-s.YOut-d.EffectiveLength)<1e-9
                        && Math.Abs(s.YIptEnd-s.YAb-a.Lpt*s.L/a.Total)<1e-9
                        && Math.Abs(s.AbLen-.85*s.L/a.Total)<1e-9);
                }
            }
            var jet = Presets.Build("J79");
            jet.LengthAuto = true;
            double initial = jet.EffectiveLength;
            jet.Fan.Stages = 7;
            ExpectTrue("涡喷无风扇占长", initial == jet.EffectiveLength);
            string stamp = RefreshStamps.EngineGeometry(jet);
            jet.Hpc.StageTip.Add(1.1);
            ExpectTrue("逐级直径影响轴长和网格", jet.EffectiveLength > initial && stamp != RefreshStamps.EngineGeometry(jet));
            initial = jet.EffectiveLength;
            jet.Hpc.Kind = CompressorKind.Centrifugal;
            ExpectTrue("径向回流段占长", jet.EffectiveLength > initial);
            double dry = NozzleVisual.FlightOpen(.3,NozzleVisual.PetalLength(.3),NozzleKind.Variable,1,0,1);
            double wet = NozzleVisual.FlightOpen(.3,NozzleVisual.PetalLength(.3),NozzleKind.Variable,1.25,0,0);
            double ratio = NozzleVisual.ExitFactor(wet,.3)/NozzleVisual.ExitFactor(dry,.3);
            ExpectTrue("花瓣跟随实际面积", Math.Abs(ratio*ratio-1.25)<1e-8);
            ExpectTrue("查表花瓣跟随作动筒", NozzleVisual.FlightOpen(.3,NozzleVisual.PetalLength(.3),NozzleKind.Variable,0,1,1)>dry);
            foreach (var kind in new[] { NozzleKind.Variable, NozzleKind.ConvergingDiverging })
            {
                jet.Nozzle = kind;
                var st = EngineGeometry.Of(jet);
                double root = st.HasAb ? st.RNoz * 1.05 : st.RTail;
                double radius = st.RBarrel, span = st.YNoz - st.YOut;
                ExpectTrue(kind + " 扩肩直筒", radius > 1.2 * root && radius < st.MaxRadius);
                foreach (double f in new[] { .6, 1, 1.8 })
                {
                    double len = NozzleVisual.InstalledLength(radius, span, f);
                    double idle = NozzleVisual.PetalOpening(radius,len,kind,1,.7,0,0);
                    double mid = NozzleVisual.PetalOpening(radius,len,kind,1,.9,0,.5);
                    double fullDry = NozzleVisual.PetalOpening(radius,len,kind,1,1,0,1);
                    double lit = NozzleVisual.PetalOpening(radius,len,kind,1 + NozzleSchedule.AbAreaGain,1,1,1);
                    double angle = NozzleVisual.TiltOf(idle) * Math.PI / 180;
                    ExpectTrue(kind + " 收口与全开 " + f, idle < mid && mid < fullDry && fullDry < lit
                        && Math.Abs(NozzleVisual.TiltOf(lit)) < 1e-6 && angle < -.5
                        && radius + len * Math.Sin(angle) > 0 && len < span * .66);
                }
            }
            jet.Nozzle = NozzleKind.Converging;
            ExpectTrue("固定喷管不增加直筒", EngineGeometry.Of(jet).RBarrel == 0);
        }
    }
}
