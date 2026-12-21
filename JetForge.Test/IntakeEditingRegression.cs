using System;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void TestHangarSections()
        {
            var smooth = IntakeProfile.Default(1.2, .8);
            var peak = smooth.Sections[1];
            peak.X = .12;
            peak.OffsetZ = .31;
            peak.ApplyPreset(SectionPreset.RoundedRect);
            var middle = smooth.Sample(.06);
            ExpectTrue("圆口到圆角矩形的指数连续", Math.Abs(middle.EffectiveExponent - 4) < 1e-6);
            var loft = smooth.LoftRings();
            ExpectTrue("短段放样不越过控制截面", loft.TrueForAll(r => r.OffsetZ >= 0 && r.OffsetZ <= .31));
            ExpectTrue("偏移极值两侧切线平缓", Math.Abs(smooth.Sample(.11999).OffsetZ - smooth.Sample(.12001).OffsetZ) < 1e-7);
            var p = IntakeProfile.Default(1.2, 0.8);
            IntakeSection src = p.Sections[1];
            src.ApplyPreset(SectionPreset.Trapezoid);
            src.Wall = 0.014;
            src.TiltPitchDeg = 21;
            src.TiltYawDeg = -8;
            src.OffsetZ = 0.13;
            src.OffsetY = -0.02;
            src.X = 0.377;
            string why;
            var rings = p.LoftRings();
            Expect("机库放样经过非等距多边形控制站", rings.Exists(r => r.X == src.X && r.HasPolygon)
                && p.Sample(src.X).HasPolygon, true);
            Expect("机库放样保留完整轮廓和倾角", rings.Find(r => r.X == src.X).Area == src.Area
                && rings.Find(r => r.X == src.X).TiltYawDeg == -8, true);
            double u, w;
            src.PolygonPoint(src.SeamFraction(), out u, out w);
            Expect("机库多边形接缝对准正横轴", u > 0 && Math.Abs(w) < 1e-9, true);
            int at = p.DuplicateSection(1);
            var copy = p.Sections[at];
            Expect("机库复制保留壁厚、偏移和双倾角", at == 2 && copy.Wall == src.Wall &&
                copy.TiltPitchDeg == 21 && copy.TiltYawDeg == -8 && copy.OffsetY == -0.02 &&
                copy.OffsetZ == 0.13 && p.Validate(out why), true);
            copy.Polygon[0].W += 0.21;
            Expect("机库副本顶点独立", src.Polygon[0].W != copy.Polygon[0].W, true);
            int lastCopy = p.DuplicateSection(4);
            Expect("机库复制末站插在前一间隔", lastCopy == 4 && p.Length == 1.2 && p.Validate(out why), true);
            p.PasteSection(0, src, true);
            Expect("机库只贴轮廓保留目标位置、倾角和壁厚", p.Sections[0].X == 0 && p.Sections[0].Wall == 0 &&
                p.Sections[0].OffsetZ == 0 && p.Sections[0].TiltPitchDeg == 0 && p.Sections[0].HasPolygon, true);
            p.PasteSection(0, src, false);
            Expect("机库整段粘贴保留目标站位", p.Sections[0].X == 0 && p.Sections[0].TiltPitchDeg == 21 &&
                p.Sections[0].Polygon[0] != src.Polygon[0], true);
            var rect = new IntakeSection();
            rect.ApplyPreset(SectionPreset.RoundedRect);
            p.PasteSection(0, rect, false);
            Expect("机库粘贴参数化截面清除旧顶点", !p.Sections[0].HasPolygon && p.Sections[0].Exponent == 6, true);
            string encoded = IntakeSpecCodec.ProfileToString(p);
            Expect("机库复制后存档往返", IntakeSpecCodec.ProfileToString(IntakeSpecCodec.ParseProfile(encoded)) == encoded, true);
            Expect("机库轴向一端移动按中心重定位补偿", p.MovedStation(0, 0, 0.1) == 0.2, true);
            Expect("机库拖动不会穿过相邻站位", p.MovedStation(1, src.X, -1) > 0 &&
                p.MovedStation(1, src.X, 2) < copy.X, true);
            var poly = src.Clone();
            Expect("机库正常梯形可编辑", poly.SimpleOutline(), true);
            poly.Polygon[0] = poly.Polygon[1].Clone();
            Expect("机库重合点被拒绝", poly.SimpleOutline(), false);
            poly.Polygon = new System.Collections.Generic.List<SectionPoint> {
                new SectionPoint(0,0), new SectionPoint(2,2), new SectionPoint(0,2), new SectionPoint(1,0) };
            Expect("机库正面积自交轮廓被拒绝", poly.SignedArea > 0 && !poly.SimpleOutline(), true);
            var spec = new IntakeSpec { Shape = p };
            string stamp = RefreshStamps.IntakeGeometry(spec, 1, 1);
            src.TiltYawDeg++;
            Expect("机库单独改倾角使网格失效", RefreshStamps.IntakeGeometry(spec, 1, 1) != stamp, true);
            while (p.Sections.Count < IntakeProfile.MaxSections)
            {
                int widest = 0;
                for (int j = 1; j < p.Sections.Count - 1; j++)
                    if (p.Sections[j + 1].X - p.Sections[j].X > p.Sections[widest + 1].X - p.Sections[widest].X)
                        widest = j;
                if (p.DuplicateSection(widest) < 0) break;
            }
            Expect("机库达到上限后拒绝插入", p.Sections.Count == 24 && p.DuplicateSection(0) < 0 && p.Validate(out why), true);
            var narrow = IntakeProfile.Default(1, 1);
            narrow.Sections[1].X = 1.5e-6;
            Expect("机库间距不足不插入", narrow.DuplicateSection(0) < 0 && narrow.Sections.Count == 4, true);
        }
    }
}
