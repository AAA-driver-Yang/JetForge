using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    /// <summary>
    /// 按 **3D 型线**（<see cref="IntakeProfile"/>）生成进气道外形。
    ///
    /// 与 <c>JetForgeIntakeMesh.BuildIntake</c> 的老路子（回转体：内壁/外罩/唇口/中心锥四条剖面各自 Revolve）
    /// 的区别：老路子只能画圆，而且偏心、扁口、S 弯这三件事一件事都画不出来。
    /// 这里改成"沿轴取一串截面 → 逐段放样"：
    ///
    ///   内壁面 = 截面序列本身（法线朝轴心，衬里材质）
    ///   外罩面 = 每个截面按壁厚往外长（法线朝外，冷端材质）
    ///   唇口   = 第一对内/外环之间补一段圆角（不然从外面能看进气道的空腔）
    ///   后端面 = 最后一对内/外环之间的环形端面（不然零件是漏的）
    ///   中心体 = 锥/柱，走老的回转体工具（它本来就只需要一根圆剖面）
    ///
    /// 局部坐标沿用 KSP 零件约定：**Y 是串接轴**，X/Z 是横截面。
    /// 所以型线的 `X`（轴向）→ 局部 Y，`OffsetZ`/`Width` → 局部 X，`OffsetY`/`Height` → 局部 Z。
    /// 这一层映射必须和面板上的坐标提示一致，否则玩家拖的是上下、长出来的是左右。
    /// </summary>
    public static partial class JetForgeMeshBuilder
    {
        /// <summary>周向分段。多边形角点另外插入。</summary>
        private const int ProfileSegments = 48;

        /// <summary>型线进气道蒙皮平铺长度（米）。</summary>
        private const float ProfileTexWorld = 1.25f;

        /// <summary>有没有型线；没有就退回老的回转体外形。判据与 <see cref="JetForge.Core.Intake.HasProfile"/> 同一把尺，
        /// 否则"性能说没型线、网格说有"，会出现指哪打哪对不上的外形。</summary>
        public static bool HasProfileShape(IntakeSpec spec)
        {
            return JetForge.Core.Intake.HasProfile(spec);
        }

        /// <summary>按型线生成进气道网格。</summary>
        public static Mesh BuildProfileIntake(IntakeSpec spec, bool flip = false)
        {
            IntakeProfile p = spec.Shape;
            MeshAcc acc = new MeshAcc { IntakeSurface = true };

            List<IntakeSection> rings = p.LoftRings();
            double[] angles = LoftAngles(rings);
            var inner = new Vector3[rings.Count][];
            var outer = new Vector3[rings.Count][];
            // Match arbitrary polygons by their seam-aligned perimeter, even
            // with different corner counts. Keep each authored ring exact.
            int first = 0;
            var outline = UnitOutline(rings[0], angles);
            var mouth = outline;
            for (int station = 1; station < p.Sections.Count; station++)
            {
                int end = first + 1;
                while (end < rings.Count - 1 && rings[end].X < p.Sections[station].X) end++;
                var next = UnitOutline(rings[end], angles);
                bool morph = rings[first].HasPolygon || rings[end].HasPolygon;
                for (int i = first == 0 ? 0 : first + 1; i <= end; i++)
                {
                    Vector2[] section;
                    if (i == first) section = outline;
                    else if (i == end) section = next;
                    else if (!morph) section = UnitOutline(rings[i], angles);
                    else
                    {
                        float t = Mathf.SmoothStep(0, 1, (float)(i - first) / (end - first));
                        section = new Vector2[angles.Length];
                        for (int j = 0; j < section.Length; j++)
                            section[j] = Vector2.Lerp(outline[j], next[j], t);
                    }
                    inner[i] = PlaceRing(rings[i], section, 0);
                    outer[i] = PlaceRing(rings[i], section, rings[i].EffectiveWall);
                }
                first = end;
                outline = next;
            }
            int liner = acc.V.Count;
            Loft(acc, inner, SubInner, true, flip);
            // Measure from section centres, independent of tilt and loft density.
            var depths = new float[rings.Count];
            for (int i = 0; i < rings.Count; ++i)
                depths[i] = (float)(rings[i].X - rings[0].X);
            ShadeDuct(acc, liner, inner[0].Length, depths, (float)Math.Sqrt(4 * p.CaptureArea / Math.PI));
            Loft(acc, outer, SubCold, false, flip);
            Lip(acc, rings[0], mouth, inner[0], outer[0], flip);
            int last = rings.Count - 1;
            Cap(acc, rings[last], inner[last], outer[last], flip);

            if (p.HasSpinner) Spinner(acc, p, flip);

            // 型线坐标 → 零件坐标的最后一刀：型线的 X 是"从唇口往机尾量"的距离，
            // 而零件坐标系里 **唇口在 +Y、发动机面在 -Y**（老回转体外形就是这么摆的：
            // `IntakeGeometry.OfPart` 里 YFront = +L/2、YFace = -L/2）。
            //
            // 这一刀之前，放样出来的气道是"唇口在原点、往 +Y 长"，于是整件东西沿轴镜像了：
            // 外壳近乎对称看不出来，**只有中心锥看得出来**——锥尖本该朝前，结果朝着机尾。
            // 这个 bug 的外观就是"加了个气动锥体，它反了"，很容易被当成建锥的代码写错，
            // 其实是整条链的轴向约定不一致。所以修在最后一步：整块镜像 + 平移，一次改干净。
            MirrorToPartSpace(acc, ProfileMid(p));

            return acc.ToMesh("JetForgeIntake");
        }

        /// <summary>
        /// 把"唇口在原点、往 +Y 长"的型线空间，搬成零件空间（唇口 +L/2、发动机面 −L/2）。
        ///
        /// 镜像会翻转三角形绕序，所以这里必须把每个三角的后两个顶点换位，
        /// 否则整件东西背面朝外——在 KSP 里表现为"零件是半透明的、能看见内壁"。
        /// </summary>
        private static void MirrorToPartSpace(MeshAcc acc, float mid)
        {
            for (int i = 0; i < acc.V.Count; i++)
            {
                Vector3 v = acc.V[i];
                acc.V[i] = new Vector3(v.x, mid - v.y, v.z);
                Vector3 n = acc.N[i];
                acc.N[i] = new Vector3(n.x, -n.y, n.z);
            }
            for (int s = 0; s < acc.Subs.Length; s++)
            {
                List<int> t = acc.Subs[s];
                for (int k = 0; k + 2 < t.Count; k += 3)
                {
                    int tmp = t[k + 1];
                    t[k + 1] = t[k + 2];
                    t[k + 2] = tmp;
                }
            }
        }

        // Shared perimeter stations include polygon corners. Limit the union so
        // even a 24-station double-sided mesh fits Unity's 16-bit indices.
        internal static double[] LoftAngles(List<IntakeSection> sections)
        {
            var samples = new List<double>();
            for (int i = 0; i < ProfileSegments; i++) samples.Add((double)i / ProfileSegments);
            foreach (var s in sections)
            {
                if (!s.HasPolygon) continue;
                double seam = s.SeamFraction(), total = s.PolygonPerimeter(), dist = 0;
                for (int j = 0; j < s.Polygon.Count && samples.Count < 192; j++)
                {
                    double t = dist / total - seam;
                    t -= Math.Floor(t);
                    int pos = samples.BinarySearch(t);
                    if (pos < 0)
                    {
                        pos = ~pos;
                        double lo = pos == 0 ? 0 : samples[pos - 1];
                        double hi = pos == samples.Count ? 1 : samples[pos];
                        if (t - lo > 1e-5 && hi - t > 1e-5) samples.Insert(pos, t);
                    }
                    var a = s.Polygon[j];
                    var b = s.Polygon[(j + 1) % s.Polygon.Count];
                    double u = a.U - b.U, w = a.W - b.W;
                    dist += Math.Sqrt(u * u + w * w);
                }
            }
            return samples.ToArray();
        }

        internal static float ProfileMid(IntakeProfile p)
        {
            return (float)(0.5 * (p.Sections[0].X + p.Sections[p.Sections.Count - 1].X));
        }

        internal static Vector3 SectionPointLocal(IntakeSection s, double u, double w, float mid)
        {
            return new Vector3((float)(s.OffsetZ + u), mid - (float)(s.X + s.AxialShift(u, w)),
                               (float)(s.OffsetY + w));
        }

        /// <summary>
        /// 截面 → 一圈顶点。超椭圆参数化：|cosθ|^(2/n)、|sinθ|^(2/n)，
        /// n=2 退化成正圆/椭圆（2/n=1 正好是 cosθ、sinθ），所以一条公式管三种形状。
        /// </summary>
        private static Vector2[] UnitOutline(IntakeSection s, double[] angles)
        {
            var points = new Vector2[angles.Length];
            double seam = s.SeamFraction();
            for (int j = 0; j < angles.Length; j++)
            {
                double u, w;
                s.OutlinePoint(2 * Math.PI * (angles[j] + seam), out u, out w);
                points[j] = new Vector2((float)(2 * u / Math.Max(.001, s.Width)),
                                        (float)(2 * w / Math.Max(.001, s.Height)));
            }
            return points;
        }

        internal static Vector3[] RingPoints(IntakeSection s, bool outer, double[] angles)
        {
            return PlaceRing(s, UnitOutline(s, angles), outer ? s.EffectiveWall : 0);
        }

        private static Vector3[] PlaceRing(IntakeSection s, Vector2[] points, double grow, double shift = 0)
        {
            var v = new Vector3[points.Length];
            for (int j = 0; j < points.Length; j++)
            {
                double u = points[j].x * (s.Width * .5 + grow);
                double w = points[j].y * (s.Height * .5 + grow);
                v[j] = SectionPointLocal(s, u, w, 0f);
                v[j].y = -v[j].y + (float)shift;
            }
            return v;
        }

        private static bool RingIsCcw(Vector3[] ring)
        {
            if (ring == null || ring.Length < 3) return true;
            double sum = 0.0;
            for (int j = 0; j < ring.Length; j++)
            {
                Vector3 a = ring[j];
                Vector3 b = ring[(j + 1) % ring.Length];
                sum += (double)a.x * b.z - (double)b.x * a.z;
            }
            return sum >= 0.0;
        }

        /// <summary>
        /// 放样：把相邻两环之间连成一圈四边形。
        /// 法线用"相邻环之间求差分再叉乘"并做周向平均——直接按截面的法向近似在收扩处会翻面，
        /// 尤其是超椭圆拐角那几段。
        /// </summary>
        // Share the same circumferential coordinates down the duct. Average
        // measured edges keep panels aligned across ellipse/polygon transitions.
        private static float[] CircumferenceUV(Vector3[][] grid)
        {
            int m = grid[0].Length;
            var u = new float[m + 1];
            for (int j = 0; j < m; j++)
            {
                float length = 0;
                foreach (var row in grid) length += Vector3.Distance(row[j], row[(j + 1) % m]);
                u[j + 1] = u[j] + length / grid.Length;
            }
            float tiles = Mathf.Max(1, Mathf.Round(u[m] / ProfileTexWorld));
            for (int j = 1; j < m; j++) u[j] *= tiles / Mathf.Max(1e-6f, u[m]);
            u[m] = tiles;
            return u;
        }

        private static void Loft(MeshAcc acc, Vector3[][] grid, int submesh, bool inward, bool flip)
        {
            int n = grid.Length, m = grid[0].Length;
            bool reverse = inward ^ !RingIsCcw(grid[0]);
            int start = acc.V.Count;
            float[] u = CircumferenceUV(grid);
            float v = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3[] row = grid[i];
                if (i > 0)
                {
                    float distance = 0;
                    for (int j = 0; j < m; j++)
                        distance += Vector3.Distance(row[j], grid[i - 1][j]);
                    v += distance / (m * ProfileTexWorld);
                }
                // Duplicate the seam vertex so the final quad ends at an
                // integer repeat rather than interpolating backwards to zero.
                for (int k = 0; k <= m; k++)
                {
                    int j = k % m;
                    Vector3 axial = grid[Math.Min(i + 1, n - 1)][j] - grid[Math.Max(i - 1, 0)][j];
                    Vector3 around = (row[(j + 1) % m] - row[j]).normalized
                                   + (row[j] - row[(j + m - 1) % m]).normalized;
                    Vector3 normal = Vector3.Cross(axial, around).normalized;
                    if (normal.sqrMagnitude < .5f) normal = Vector3.forward;
                    acc.V.Add(row[j]);
                    acc.N.Add(reverse ? -normal : normal);
                    acc.Uv.Add(new Vector2(u[k], v));
                }
            }
            GridFaces(acc.Subs[submesh], start, n, m, reverse ^ flip);
        }

        private static void GridFaces(List<int> indices, int start, int rows, int edges, bool reverse)
        {
            int stride = edges + 1;
            for (int i = 0; i < rows - 1; i++)
                for (int j = 0; j < edges; j++)
                {
                    int a = start + i * stride + j, b = a + stride;
                    int left = reverse ? a + 1 : b, right = reverse ? b : a + 1;
                    indices.Add(a); indices.Add(left); indices.Add(b + 1);
                    indices.Add(a); indices.Add(b + 1); indices.Add(right);
                }
        }

        private static void Lip(MeshAcc acc, IntakeSection s, Vector2[] mouth,
                                Vector3[] inner, Vector3[] outer, bool flip)
        {
            const int steps = 8;
            var band = new Vector3[steps + 1][];
            band[0] = inner;
            band[steps] = outer;
            for (int i = 1; i < steps; i++)
            {
                double angle = Math.PI * i / steps;
                double radius = .5 * s.EffectiveWall;
                band[i] = PlaceRing(s, mouth, radius * (1 - Math.Cos(angle)), -radius * Math.Sin(angle));
            }
            Loft(acc, band, SubLip, false, flip);
        }

        private static void Cap(MeshAcc acc, IntakeSection s, Vector3[] inner, Vector3[] outer, bool flip)
        {
            int m = inner.Length, start = acc.V.Count;
            float[] u = CircumferenceUV(new[] { inner, outer });
            Vector3 normal = new Vector3(-(float)s.AxialShift(1, 0), 1f, -(float)s.AxialShift(0, 1)).normalized;
            for (int i = 0; i < 2; i++)
                for (int j = 0; j <= m; j++)
                {
                    acc.V.Add((i == 0 ? outer : inner)[j % m]);
                    acc.N.Add(normal);
                    acc.Uv.Add(new Vector2(u[j], i * (float)s.EffectiveWall / ProfileTexWorld));
                }
            GridFaces(acc.Subs[SubCold], start, 2, m, flip);
        }

        private static void Spinner(MeshAcc acc, IntakeProfile p, bool flip)
        {
            Profile pr = new Profile();
            const int K = 10;
            for (int k = 0; k <= K; k++)
            {
                double x = p.SpinnerTipX + p.SpinnerLength * k / (double)K;
                double r = p.SpinnerRadiusAt(x);
                pr.Add((float)x, (float)Math.Max(r, 0.0));
            }
            if (pr.Points.Count >= 2) acc.Revolve(pr, ProfileSegments, SubHot, false, flip);

            // 底面封口：锥底若敞开，从后面能顺着中心体看进零件内部
            double rMax = p.SpinnerRadius;
            if (rMax > 1e-4)
            {
                double xEnd = p.SpinnerTipX + p.SpinnerLength;
                Profile cap = new Profile();
                cap.Add((float)xEnd, (float)rMax);
                cap.Add((float)xEnd, 0.0005f);
                acc.Revolve(cap, ProfileSegments, SubHot, false, flip);
            }
        }
    }
}