using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    public sealed partial class IntakeProfile
    {
        // Duplicate towards the exit, or into the preceding gap at the exit.
        // The original endpoints and the overall length stay put.
        public int DuplicateSection(int index)
        {
            if (index < 0 || index >= Sections.Count || Sections.Count < 2 || Sections.Count >= MaxSections)
                return -1;
            int at = Math.Min(index + 1, Sections.Count - 1);
            double a = Sections[at - 1].X, b = Sections[at].X;
            double x = a + (b - a) * 0.5;
            if (!(x > a + 1e-6 && b > x + 1e-6)) return -1;
            IntakeSection copy = Sections[index].Clone();
            copy.X = x;
            Sections.Insert(at, copy);
            return at;
        }

        public void PasteSection(int index, IntakeSection source, bool outlineOnly)
        {
            IntakeSection old = Sections[index], copy = source.Clone();
            copy.X = old.X;
            if (outlineOnly)
            {
                copy.OffsetY = old.OffsetY;
                copy.OffsetZ = old.OffsetZ;
                copy.TiltPitchDeg = old.TiltPitchDeg;
                copy.TiltYawDeg = old.TiltYawDeg;
                copy.Wall = old.Wall;
            }
            Sections[index] = copy;
        }

        // The part origin is halfway between the end stations. Moving an end
        // therefore needs twice the change in X for the same travel in space.
        public double MovedStation(int index, double startX, double travel)
        {
            int last = Sections.Count - 1;
            double x = startX + travel * (index == 0 || index == last ? 2 : 1);
            if (index > 0)
            {
                double prev = Sections[index - 1].X;
                x = Math.Max(x, prev + Math.Min(0.002, startX - prev));
            }
            if (index < last)
            {
                double next = Sections[index + 1].X;
                x = Math.Min(x, next - Math.Min(0.002, next - startX));
            }
            return x;
        }

        // Exact control rings plus intermediate dimensions. Polygon outlines
        // are blended on the mesh's common perimeter grid, not by vertex index.
        public List<IntakeSection> LoftRings()
        {
            var result = new List<IntakeSection>();
            int steps = Math.Max(20, Sections.Count * 2);
            for (int i = 0; i < Sections.Count; i++)
            {
                IntakeSection a = Sections[i];
                if (i > 0)
                {
                    IntakeSection b = Sections[i - 1];
                    int n = Math.Max(3, (int)Math.Ceiling(steps * (a.X - b.X) / Length));
                    double tilt = Math.Max(Math.Abs(a.TiltYawDeg - b.TiltYawDeg), Math.Abs(a.TiltPitchDeg - b.TiltPitchDeg));
                    n = Math.Max(n, (int)Math.Ceiling(tilt / 8));
                    for (int k = 1; k < n; k++)
                        result.Add(Sample(b.X + (a.X - b.X) * k / n));
                }
                var station = a.Clone();
                station.EnsureCounterClockwise();
                result.Add(station);
            }
            return result;
        }
    }

    public sealed partial class IntakeSection
    {
        // Match the seam of a polygon to the positive horizontal radius
        // of the other rings, even when vertex zero is a corner.
        public double SeamFraction()
        {
            if (!HasPolygon) return 0;
            double acc = 0, best = double.NegativeInfinity, seam = 0;
            for (int i = 0; i < Polygon.Count; i++)
            {
                SectionPoint a = Polygon[i], b = Polygon[(i + 1) % Polygon.Count];
                double du = b.U - a.U, dw = b.W - a.W;
                double len = Math.Sqrt(du * du + dw * dw);
                if (a.W <= 0 && b.W > 0)
                {
                    double f = -a.W / dw, u = a.U + f * du;
                    if (u > best) { best = u; seam = acc + f * len; }
                }
                acc += len;
            }
            return seam / Math.Max(acc, 1e-6);
        }

        private static double Side(SectionPoint a, SectionPoint b, SectionPoint p)
        {
            return (b.U - a.U) * (p.W - a.W) - (b.W - a.W) * (p.U - a.U);
        }

        // Reject a collapsed edge, flipped winding or crossed non-adjacent
        // edges before replacing the last usable drag preview.
        public bool SimpleOutline()
        {
            if (!HasPolygon) return true;
            if (!(SignedArea > 1e-6)) return false;
            int n = Polygon.Count;
            for (int i = 0; i < n; i++)
            {
                SectionPoint a = Polygon[i], b = Polygon[(i + 1) % n];
                if (Math.Abs(a.U - b.U) + Math.Abs(a.W - b.W) < 1e-6) return false;
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    SectionPoint c = Polygon[j], d = Polygon[(j + 1) % n];
                    if (Math.Max(a.U,b.U) < Math.Min(c.U,d.U) || Math.Max(c.U,d.U) < Math.Min(a.U,b.U) ||
                        Math.Max(a.W,b.W) < Math.Min(c.W,d.W) || Math.Max(c.W,d.W) < Math.Min(a.W,b.W)) continue;
                    if (Side(a,b,c) * Side(a,b,d) <= 0 && Side(c,d,a) * Side(c,d,b) <= 0) return false;
                }
            }
            return true;
        }
    }
}
