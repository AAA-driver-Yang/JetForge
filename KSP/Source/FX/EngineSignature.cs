using System;
using JetForge.Core;

namespace JetForge.FX
{
    // Relative layer amplitudes, not absolute SPL. Positive cosine faces the inlet.
    // Separate axes let the jet turn with the petals without turning the compressor.
    internal struct DirectionalMix
    {
        private float fan, whine, res250, res50, body, air, air2, roar, screech, crackle;

        private static float Lobe(float x, float center, float width)
        {
            double d = (x - center) / width;
            return (float)Math.Exp(-0.5 * d * d);
        }

        public static DirectionalMix At(float inletCos, float jetCos, float load, float ab,
                                        bool turbojet, float bypass)
        {
            float front = 0.5f + 0.5f * inletCos;
            float side = 1f - jetCos * jetCos;
            float rear = 0.5f - 0.5f * jetCos;
            float cold = Math.Min(1f, Math.Max(0f, bypass / 5f));
            // Broad at low power. Peak moves from ~150 deg toward ~125 deg
            // under reheat. Small turbojets keep a more axial dry jet.
            float center = -0.87f + (turbojet ? 0.08f : 0.16f) * load + 0.16f * ab;
            float jet = Lobe(jetCos, center, 0.34f - 0.12f * load + 0.10f * cold);
            float low = Lobe(jetCos, center - 0.09f, 0.27f + 0.09f * cold);
            float hot = Math.Max(load, ab);
            float drive = Math.Max(0, (load - 0.57f) / 0.43f);
            return new DirectionalMix {
                fan = (0.34f + 0.91f * front * front) * (1f - 0.20f * ab),
                whine = (0.25f + 0.88f * front + 0.15f * (1f - inletCos * inletCos)) * (1f - 0.30f * hot),
                res250 = (0.40f + 0.57f * front + 0.24f * (1f - inletCos * inletCos)) * (1f - 0.35f * ab),
                res50 = 0.48f + 0.26f * rear + 0.38f * low,
                body = 0.28f + 0.27f * rear + 0.63f * low,
                air = 0.22f + 0.28f * rear + (0.38f + 0.31f * hot) * jet + 0.18f * cold,
                air2 = 0.19f + 0.41f * side + 0.35f * jet + 0.12f * front,
                roar = 0.08f + 0.15f * rear + 0.99f * jet,
                screech = (0.12f + 0.48f * side + 0.32f * jet) * (turbojet ? 1f : 0.74f),
                crackle = (0.19f * drive * drive + 0.81f * ab) * (1f - 0.95f * cold)
                    * (0.025f + 1.15f * Lobe(jetCos, center + 0.025f, 0.19f))
            };
        }

        public float Gain(string role)
        {
            switch (role)
            {
                case "starter": return .46f + .68f * whine;
                case "rundown": return .44f + .42f * fan + .20f * air;
                case "fanstart": case "fancoast": case "blade": return fan;
                case "buzz": return fan * fan * .83f;
                case "row": return whine;
                case "shear": return .67f * air + .33f * air2;
                case "fan": return fan;
                case "whine": return whine;
                case "res250": return res250;
                case "res50": return res50;
                case "big180": return body;
                case "air": return air;
                case "air2": return air2;
                case "ab_roar": return roar;
                case "ab_screech": return screech;
                case "crackle": return crackle;
                default: return 1f;
            }
        }
    }

    // Artistic estimates for visible emission. Temperature mainly changes
    // brightness. The solver has no species or soot mass-fraction field.
    internal struct PlumeLight
    {
        public float Cool, Glow, Cells;
        private static float Unit(double x) { return x > 0 ? (float)Math.Min(x, 1) : 0f; }

        public static PlumeLight At(bool turbojet, bool early, AfterburnerKind burner,
            double t7, double load, double reheat, double exitMach, double pressureRatio)
        {
            float ab = Unit(reheat);
            float heat = Unit((t7 - 850) / 1250);
            float mix = burner == AfterburnerKind.SprayRing ? 0.20f :
                        burner == AfterburnerKind.Dump ? -0.24f : 0f;
            float mismatch = exitMach >= 0.999 && pressureRatio > 0
                ? Unit((Math.Abs(Math.Log(pressureRatio)) - 0.025) / 0.36) : 0;
            return new PlumeLight {
                Cool = Unit((turbojet ? 0.06 : 0.60) + mix - (early ? 0.13 : 0)
                            + 0.13 * heat + 0.10 * ab),
                Glow = ab <= 0.02f ? 0f : (0.42f + 0.58f * Unit(load) + 0.31f * heat)
                                    * (float)Math.Sqrt(ab),
                Cells = mismatch * ab
            };
        }
    }
}
