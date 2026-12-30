using System;
using System.Collections.Generic;
using JetForge.Core;

namespace JetForge.FX
{
    // Per design, built only on attach. All dimensional frequencies are in Hz.
    // Reference tones are calibrated in tools/gen_recorded_rotors.py.
    internal sealed class EngineAcoustics
    {
        public readonly float FanHz, BladeHz, TipMach, RowHz, Cold;
        public readonly int Blades;
        readonly int coreShaft, frontShaft;
        readonly float fanWeight, stageWeight, frontHz, shearWeight, size, rowWidth;
        readonly bool radial;

        static float Limit(double x, double lo, double hi)
        {
            return (float)(x > lo ? Math.Min(x, hi) : lo);
        }

        static int Spool(Dictionary<int, string> names, int shaft)
        {
            string n;
            if (!names.TryGetValue(shaft, out n)) return 2;
            return n == "N1" ? 1 : n == "N3" ? 3 : 2;
        }

        static float Rate(Dictionary<int, double> speeds, int shaft)
        {
            double rpm;
            return speeds.TryGetValue(shaft, out rpm) ? Limit(rpm / 60, 0, 4000) : 0;
        }

        // Axial blade counts are not design fields. Estimate a representative
        // row from annulus aspect ratio, independent of graphics detail level.
        static float RowOrder(CompressorSpec c)
        {
            if (c.Radial) return Limit(c.ImpellerBlades, 5, 48);
            return Limit(Math.Round(7.2 / Math.Max(.1, 1 - c.EquivalentHub())), 16, 48);
        }

        public EngineAcoustics(EngineDesignData d)
        {
            var speeds = Cycle.DesignShaftSpeeds(d, OffDesign.T0Sl);
            var names = Cycle.ShaftNames(d, new List<int>(speeds.Keys));
            var front = d.Lpc.Stages > 0 ? d.Lpc : d.Hpc;
            var core = d.Hpc.Stages > 0 ? d.Hpc : front;
            frontShaft = Spool(names, front.Shaft);
            coreShaft = Spool(names, core.Shaft);
            frontHz = Rate(speeds, front.Shaft);
            radial = core.Radial;
            RowHz = core.Stages > 0 ? Rate(speeds, core.Shaft) * RowOrder(core) : 0;
            int stages = d.Lpc.Stages + d.Hpc.Stages;
            stageWeight = stages == 0 ? 0 : Limit((.58 + .043 * stages) *
                Math.Sqrt(Math.Max(.1, core.PsiScale)), .38, 1.36);
            rowWidth = Limit(front.MaxTip(), .14, 2);
            size = d.HasFan ? Limit(d.Fan.Diameter, .12, 5) : rowWidth;
            Cold = d.HasFan ? Limit(d.BypassRatio() / 5.5, 0, 1) : 0;
            if (d.HasFan)
            {
                FanHz = Rate(speeds, d.Fan.Shaft) / (float)Math.Max(1, d.Fan.GearRatio);
                Blades = d.Fan.BladeCount > 0 ? Math.Max(6, Math.Min(60, d.Fan.BladeCount))
                    : Math.Max(12, Math.Min(38, (int)Math.Round((float)d.Fan.Diameter * 14f)));
                BladeHz = FanHz * Blades;
                TipMach = (float)(Math.PI * d.Fan.Diameter * FanHz / Gas.SoundSpeed(OffDesign.T0Sl));
                fanWeight = Limit((.19 + .78 * Cold) * Math.Sqrt(size / 1.65) *
                    Math.Sqrt(Math.Max(.25, 1 - d.Fan.HubTipRatio * d.Fan.HubTipRatio)) *
                    (.9 + .14 * d.Fan.Stages), .1, 1.26);
            }
            else TipMach = (float)(Math.PI * rowWidth * frontHz / Gas.SoundSpeed(OffDesign.T0Sl));
            shearWeight = (d.HasFan ? .52f * (1-Cold) : 1f) * Limit(.54 / rowWidth, .53, 1.3);
        }

        public float Speed(string role, float n1, float n2, float n3)
        {
            int spool;
            switch (role)
            {
                case "fanstart": case "fancoast": return n1;
                case "blade": case "buzz": case "fan": case "res50": return n1;
                case "res250": case "whine": spool = frontShaft; break;
                case "rundown": case "starter": case "row": spool = coreShaft; break;
                default: return n2;
            }
            return spool == 1 ? n1 : spool == 3 && n3 > 0 ? n3 : n2;
        }

        public float Gain(string role, float n, float load, float ab)
        {
            switch (role)
            {
                // Mechanical tones emerge during run-up. Broadband inlet noise takes over at load.
                // Crossfade a pneumatic core drive and an independent inlet rotor.
                // Keep the core audible on small fans and geared designs distinct at idle.
                case "starter": return (1.26f - .58f * Cold) * (1.14f - .42f * n);
                case "fanstart": return fanWeight * (.58f + .69f * Cold) * (.64f + .75f * n);
                case "rundown": return (1.11f - .63f * Cold) * (1.31f - .45f * n);
                case "fancoast": return fanWeight * (.66f + .59f * Cold) * (1.26f - .38f * n);
                case "blade": return BladeHz > 0 ? fanWeight * (1.19f - .29f * load) : 0;
                case "buzz": return fanWeight * Limit((n * TipMach - .92) / .29, 0, 1);
                case "row": return RowHz > 0 ? stageWeight * (radial ? 1.3f : 1f) *
                    (1.19f-.91f*Cold) * (1-.31f*load) * (1-.48f*ab) * Limit(7500 / Math.Max(1, RowHz*n), .2, 1) : 0;
                case "shear": return shearWeight * (.29f + .71f*load);
                case "fan": return BladeHz > 0 ? (.32f + .49f * Cold) * (.82f + .38f * load) : 0;
                case "res50": return .57f - .26f*Cold;
                case "res250": return (.54f - .40f*Cold) * (radial ? .6f : 1f);
                case "whine": return (.68f - .56f*Cold) * (radial ? .45f : 1f);
                case "air": return 1f - .49f*Cold;
                case "air2": return .83f - .44f*Cold;
                case "big180": return .74f - .32f*Cold;
                default: return 1;
            }
        }

        // New layers get absolute pitch, independent of the nozzle size law.
        public float Pitch(string role, float n, float load, float legacy)
        {
            double p;
            switch (role)
            {
                case "fanstart": p = (.24 + 1.65*n) * Limit(FanHz/55, .60, 1.58); break;
                case "fancoast": p = (.14 + 1.14*n) * Limit(FanHz/55, .60, 1.58); break;
                case "starter": p = (.23 + 1.46*n) * Limit(Math.Sqrt(RowHz/5400),.72,1.22); break;
                case "rundown": p = (.13 + 1.04*n) * Limit(Math.Sqrt(.64/rowWidth),.58,1.45); break;
                case "blade": p = BladeHz * n / 1200; break;
                case "buzz": p = FanHz * n / 80; break;
                case "row": p = RowHz * n / 4200; break;
                case "shear": p = (.58 + .63*load) * Math.Pow(.54 / rowWidth, .52); break;
                case "fan": p = (.36 + .62*n) * Math.Pow(1.45 / size, .45); break;
                case "whine": p = (.09 + .88*n) * Limit(frontHz / 220, .55, 1.89); break;
                case "res250": p = (.11 + 1.6*n) * Limit(frontHz / 190, .46, 1.58); break;
                case "res50": p = (.29 + .57*n) * Limit(Math.Sqrt(.78 / size), .54, 1.49); break;
                default: p = legacy; break;
            }
            return Limit(p, .12, 2.8);
        }
    }
}
