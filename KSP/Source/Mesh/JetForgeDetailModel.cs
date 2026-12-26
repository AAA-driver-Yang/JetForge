using System;
using System.Collections.Generic;
using UnityEngine;
using JetForge.Core;

namespace JetForge
{
    /// <summary>
    /// 程序化细节：叶片排、静子、机匣法兰、喷口作动筒、点火器。
    ///
    /// 这些东西一个都不参与气动，纯粹是"让玩家看出这台机器有几个级"。
    /// 所以它们全部受 DetailLevel 控制：低档一台都不加，高档才有静子和法兰。
    /// </summary>
    public static partial class JetForgeMeshBuilder
    {
        // ---------- 叶片排 ----------

        // 覆盖整段叶弦及其间的折点。机匣是内接多边形，旋转时叶尖也要避开平面中点。
        // 只限制渲染半径，逐级直径仍由设计和循环计算使用。
        private static float BladeClearance(Profile shell, float front, float back)
        {
            var pts = shell.Points;
            float radius = float.PositiveInfinity;
            for (int i = 1; i < pts.Count; ++i)
            {
                Vector2 a = pts[i - 1], b = pts[i];
                // 只取外壁与叶弦重叠的段，跳过短舱尾唇向前折回的内边。
                if (a.x <= b.x || b.x > front || a.x < back) continue;
                float y = a.y < b.y ? front : back;
                radius = Mathf.Min(radius, Mathf.Lerp(a.y, b.y, Mathf.InverseLerp(a.x, b.x, y)));
            }
            if (float.IsInfinity(radius)) return 0f;
            return radius * Mathf.Cos(Mathf.PI / Segments) * .985f;
        }

        /// <summary>
        /// 一排叶片。每片 2 段（根—中—尖），4 个顶点一个四边形，成本 2 个三角。
        ///
        /// 叶片的"扭转"用前后缘周向错开来表示：camber 越大，前缘比后缘更靠周向一边。
        /// 真机转子从根到尖扭转角变小（尖部线速度大），所以 camber 随半径往下收。
        /// </summary>
        private static void AddBladeRow(MeshAcc acc, Profile shell, float yCenter, float rHub, float rTip,
                                        int count, float chord, float camber, int submesh,
                                        bool flip, float phase)
        {
            if (count <= 0) return;
            // 前缘最靠前处在叶根，后缘最靠后处在叶尖，均计入后掠。
            float limit = BladeClearance(shell, yCenter + .40f * chord, yCenter - .88f * chord);
            if (rTip > limit)
            {
                rHub *= limit / rTip;
                rTip = limit;
            }
            float span = rTip - rHub;
            if (span < 0.008f || chord < 0.004f) return;

            float[] frac = { 0f, 0.5f, 1f };
            Vector3[] lead = new Vector3[3];
            Vector3[] trail = new Vector3[3];
            Vector3[] nrm = new Vector3[3];

            for (int i = 0; i < count; i++)
            {
                float ang = (i + phase) / count * Mathf.PI * 2f;
                for (int k = 0; k < 3; k++)
                {
                    float t = frac[k];
                    float r = Mathf.Lerp(rHub, rTip, t);
                    float tw = camber * chord / Mathf.Max(r, 0.05f);
                    float sweep = chord * (0.10f + 0.28f * t);
                    float yLead = yCenter + chord * 0.5f - sweep;
                    lead[k] = new Vector3(r * Mathf.Cos(ang + tw), yLead, r * Mathf.Sin(ang + tw));
                    trail[k] = new Vector3(r * Mathf.Cos(ang - tw * 0.55f), yLead - chord,
                                           r * Mathf.Sin(ang - tw * 0.55f));
                    // 薄板法线取周向（叶片像一片立着的plate），双面网格会补另一侧。
                    nrm[k] = new Vector3(-Mathf.Sin(ang), 0.10f, Mathf.Cos(ang)).normalized;
                }
                float u = chord / UvWorldSize;
                for (int k = 0; k < 2; k++)
                {
                    float v0 = Mathf.Lerp(rHub, rTip, frac[k]) / UvWorldSize;
                    float v1 = Mathf.Lerp(rHub, rTip, frac[k + 1]) / UvWorldSize;
                    acc.AddQuad(lead[k], trail[k], trail[k + 1], lead[k + 1],
                                nrm[k], nrm[k], nrm[k + 1], nrm[k + 1],
                                new Vector2(0f, v0), new Vector2(u, v0),
                                new Vector2(u, v1), new Vector2(0f, v1),
                                submesh, flip);
                }
            }
        }

        /// <summary>一组压气机：转子每级一排，静子夹在级间（只有高档才有）。</summary>
        private static int AddCompressorSet(MeshAcc acc, Profile core, EngineDesignData d, CompressorSpec spec,
                                            float yFront, float yBack, bool flip, MeshAcc rotor)
        {
            if (spec == null || spec.Stages <= 0) return 0;
            float span = yBack - yFront;
            if (Mathf.Abs(span) < 0.02f) return 0;

            int blades = DetailSpec.RotorBlades(d.Detail);
            int vanes = DetailSpec.StatorVanes(d.Detail);

            int n = spec.Stages;
            float pitch = span / n;
            int rows = 0;

            for (int i = 0; i < n; i++)
            {
                float y = yFront + pitch * (i + CompressorRotorStation);
                float rTip = CompressorTip(spec, i);
                float rHub = CompressorHub(spec, i, rTip);
                float chord = Mathf.Min(Mathf.Abs(pitch) * .41f, .05f);

                if (blades > 0)
                {
                    AddBladeRow(rotor ?? acc, core, y, rHub, rTip, blades, chord, 0.34f, SubCold, flip, 0.0f);
                    rows++;
                }
                if (vanes > 0 && i < n - 1)
                {
                    float yv = yFront + pitch * (i + CompressorStatorStation);
                    AddBladeRow(acc, core, yv, rHub, rTip, vanes, chord * 0.80f, -0.22f, SubCold, flip, 0.5f);
                    rows++;
                }
            }
            return rows;
        }

        /// <summary>涡轮转子位于每级导向器之后，后缘留在本级内。</summary>
        private static int AddTurbineSet(MeshAcc acc, Profile core, EngineDesignData d, TurbineSpec spec,
                                         float front, float back, bool flip)
        {
            if (spec == null || spec.Stages <= 0) return 0;
            int blades = DetailSpec.TurbineBlades(d.Detail);
            if (blades <= 0) return 0;

            int rowsN = Mathf.Min(spec.Stages, 16);
            float pitch = (front - back) / rowsN;
            float chord = Mathf.Min(pitch * .32f, .04f);
            int rows = 0;
            for (int i = 0; i < rowsN; i++)
            {
                float y = front - pitch * (i + TurbineRotorStation);
                float rTip = (float)spec.TipOf(i) * .5f;
                float rHub = rTip * (float)spec.HubOf(i);
                // 涡轮叶片弯得比压气机厉害：一个是把气流拧着加速，一个是被气流拧着转。
                AddBladeRow(acc, core, y, rHub, rTip, blades, chord, 0.55f, SubHot, flip, 0.0f);
                rows++;
            }
            return rows;
        }

        /// <summary>把压气机与涡轮的叶片排都加进网格，返回加了排数（供自检对账）。</summary>
        private static int AddBladeDetail(MeshAcc acc, Dims m, EngineDesignData d, Profile core, Profile nacelle,
                                          bool flip, MeshAcc rotor = null)
        {
            DetailLevel lv = d.Detail;
            if (DetailSpec.RotorBlades(lv) <= 0 && DetailSpec.TurbineBlades(lv) <= 0)
                return 0;

            int rows = 0;

            if (m.HasFan && d.Fan.Stages > 1)
            {
                int stages = Mathf.Min(16, d.Fan.Stages);
                float pitch = (m.YFan - m.YFanEnd) / stages;
                for (int i = 1; i < stages; i++)
                {
                    AddBladeRow(rotor ?? acc, nacelle, m.YFan - (i + .5f) * pitch, m.RFan * (float)d.Fan.HubTipRatio,
                        m.RFan * .962f, BladesOf(d), pitch * .5f, .36f, SubCold, flip, .5f);
                    rows++;
                }
            }
            rows += AddCompressorSet(acc, core, d, d.Lpc, m.YCoreStart, m.YLpcEnd, flip, rotor);
            rows += AddCompressorSet(acc, core, d, d.Hpc, m.YHpcStart, m.YComp, flip, m.HasFan || (d.Lpc != null && d.Lpc.Stages > 0) ? null : rotor);

            if (d.Hpt != null) rows += AddTurbineSet(acc, core, d, d.Hpt, m.YBurnEnd, m.YHptEnd, flip);
            if (m.HasIpt && d.Ipt != null) rows += AddTurbineSet(acc, core, d, d.Ipt, m.YHptEnd, m.YIptEnd, flip);
            if (d.Lpt != null) rows += AddTurbineSet(acc, core, d, d.Lpt, m.YIptEnd, m.YAb, flip);
            return rows;
        }

        // ---------- 机匣法兰 ----------

        /// <summary>在给定站位上插值出机匣半径（CoreProfile 的点列是 y 单调的）。</summary>
        private static float CasingAt(Profile core, float y)
        {
            List<Vector2> pts = core.Points;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float y0 = pts[i].x, y1 = pts[i + 1].x;
                if ((y <= y0 && y >= y1) || (y >= y0 && y <= y1))
                {
                    float t = Mathf.Approximately(y1, y0) ? 0f : (y - y0) / (y1 - y0);
                    return Mathf.Lerp(pts[i].y, pts[i + 1].y, t);
                }
            }
            return pts.Count > 0 ? pts[0].y : 0.2f;
        }

        private static void AddFlangeRow(List<Profile> into, Profile core, float y, float half, float grow)
        {
            float r0 = CasingAt(core, y);
            float r1 = r0 * grow;
            Profile p = new Profile();
            p.Add(y + half, r0 * 1.001f);
            p.Add(y + half * 0.55f, r1);
            p.Add(y - half * 0.55f, r1);
            p.Add(y - half, r0 * 1.001f);
            into.Add(p);
        }

        /// <summary>每级之间一道箍：真机压气机机匣就是一级一段、靠法兰连起来的。</summary>
        internal static List<Profile> DetailFlangeProfiles(Dims m, EngineDesignData d, Profile core)
        {
            List<Profile> list = new List<Profile>();
            if (!DetailSpec.Flanges(d.Detail)) return list;


            float half = Mathf.Max(m.L * 0.0035f, 0.002f);
            int made = 0;
            made += AddFlangeSet(list, core, d.Lpc, m.YCoreStart, m.YLpcEnd, half, 6);
            made += AddFlangeSet(list, core, d.Hpc, m.YHpcStart, m.YComp, half, 6);
            if (made == 0)
            {
                // 没有压气机级数（不该发生）也不画假的：宁可一道都没有。
            }
            return list;
        }

        private static int AddFlangeSet(List<Profile> into, Profile core, CompressorSpec spec,
                                        float yFront, float yBack, float half, int maxFlanges)
        {
            if (spec == null || spec.Stages <= 0) return 0;
            int n = Mathf.Min(spec.Stages, maxFlanges);
            float pitch = (yBack - yFront) / spec.Stages;
            if (Mathf.Abs(pitch) < 0.004f) return 0;
            for (int i = 1; i <= n; i++)
            {
                AddFlangeRow(into, core, yFront + pitch * i, half, 1.014f);
            }
            return n;
        }

        // ---------- 喷管作动杆与点火器 ----------

        /// <summary>一根方管（4 面），够看清就行——真机那些管子在这个尺度上也就是几像素。</summary>
        private static void AddPipe(MeshAcc acc, Vector3 a, Vector3 b, float radius, int sides,
                                    int submesh, bool flip)
        {
            if (sides < 3) sides = 3;
            Vector3 axis = (b - a);
            if (axis.sqrMagnitude < 1e-8f) return;
            axis = axis.normalized;
            Vector3 up = Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(axis, up).normalized * radius;
            Vector3 v = Vector3.Cross(axis, u).normalized * radius;

            for (int i = 0; i < sides; i++)
            {
                float a0 = i / (float)sides * Mathf.PI * 2f;
                float a1 = (i + 1) / (float)sides * Mathf.PI * 2f;
                Vector3 o0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                Vector3 o1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                Vector3 n0 = o0.normalized, n1 = o1.normalized;
                acc.AddQuad(a + o0, a + o1, b + o1, b + o0, n0, n1, n1, n0,
                            new Vector2(0f, 0f), new Vector2(0.2f, 0f),
                            new Vector2(0.2f, 0.2f), new Vector2(0f, 0.2f), submesh, flip);
            }
        }

        /// <summary>点火器凸台：燃烧室两侧各一个，真机也就这么两个。</summary>
        private static int AddIgniterDetail(MeshAcc acc, Dims m, EngineDesignData d, Profile core, bool flip)
        {
            if (!DetailSpec.Igniters(d.Detail)) return 0;

            // 按局部机匣半径缩放，根部埋入机匣，避免细长发动机上出现悬空方块。
            float shell = CasingAt(core, m.YBurn);
            float half = Mathf.Min(shell * .038f, (m.YBurnStart - m.YBurnEnd) * .12f);
            if (half <= 0f) return 0;
            for (int i = 0; i < 2; i++)
            {
                float a = 1.05f + i * Mathf.PI;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 seat = Vector3.up * m.YBurn + radial * shell;
                Vector3 head = seat + radial * (half * .75f);
                AddPipe(acc, seat - radial * half, head, half, 6, SubHot, flip);
                // 六边形端面由两个四边形封闭，与管壁使用同一组局部轴。
                Vector3 u = Vector3.Cross(radial, Vector3.up).normalized * half;
                Vector3 v = Vector3.Cross(radial, u) * .8660254f;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 offset = side * v;
                    acc.AddQuad(head + u, head + u * .5f + offset, head - u * .5f + offset, head - u,
                        radial, radial, radial, radial, Vector2.right, Vector2.one, Vector2.up, Vector2.zero,
                        SubHot, flip);
                }
            }
            return 2;
        }

        /// <summary>
        /// 喷口作动筒：可变/收扩喷管上，每片花瓣背后都有一根拉杆。
        ///
        /// 真机这个位置最显眼（从后面看就是一圈斜杆），而它一点物理都不影响。
        /// 画的是"机匣外壁 → 花瓣铰点"的静态杆：铰点钉在 0.975·rExit 上不动，
        /// 花瓣绕它转，所以杆不需要跟着开度动画走——把它塞进花瓣网格反而会每帧重建。
        /// </summary>
        private static int AddNozzleActuators(MeshAcc acc, Dims m, EngineDesignData d, bool flip)
        {
            if (!DetailSpec.Accessories(d.Detail)) return 0;
            if (d.Nozzle == NozzleKind.Converging) return 0;

            float yRoot = BarrelStart(m);
            float yHinge = Mathf.Lerp(m.YNoz, m.YHinge, .95f);
            float rad = m.RBarrel * .023f;
            float rootR = m.RBarrel + rad * .5f;
            float hingeR = m.RBarrel + rad;
            const int Rods = 6;

            for (int i = 0; i < Rods; i++)
            {
                float a = i / (float)Rods * Mathf.PI * 2f;
                Vector3 root = new Vector3(Mathf.Cos(a) * rootR, yRoot, Mathf.Sin(a) * rootR);
                Vector3 tip = new Vector3(Mathf.Cos(a) * hingeR, yHinge, Mathf.Sin(a) * hingeR);
                // 杆在尾段，跟着涡轮和喷管一起烤，走热端
                AddPipe(acc, root, tip, rad, 4, SubHot, flip);
            }
            return Rods;
        }

        /// <summary>作动筒根数（自检打这个数，免得"改了条件忘了改计数"）。</summary>
        internal static int ActuatorCount(EngineDesignData d)
        {
            if (!DetailSpec.Accessories(d.Detail)) return 0;
            if (d.Nozzle == NozzleKind.Converging) return 0;
            return 6;
        }

        // ---------- 自述 ----------

        internal static string DescribeDetail(EngineDesignData d)
        {
            DetailLevel lv = d.Detail;
            int rot = DetailSpec.RotorBlades(lv);
            int van = DetailSpec.StatorVanes(lv);
            int tur = DetailSpec.TurbineBlades(lv);
            int compStages = (d.Lpc != null ? d.Lpc.Stages : 0) + (d.Hpc != null ? d.Hpc.Stages : 0);
            int turbStages = (d.Hpt != null ? Mathf.Min(d.Hpt.Stages, 4) : 0)
                           + (d.Lpt != null ? Mathf.Min(d.Lpt.Stages, 4) : 0)
                           + (d.Ipt != null ? Mathf.Min(d.Ipt.Stages, 4) : 0);
            int statorRows = van > 0 ? Mathf.Max(0, compStages - ((d.Lpc != null && d.Lpc.Stages > 0 ? 1 : 0)
                                                                 + (d.Hpc != null && d.Hpc.Stages > 0 ? 1 : 0))) : 0;
            return string.Format(
                "细节：{0}｜压气机叶排 {1} 排 × {2} 片｜静子 {3} 排 × {4} 片｜涡轮叶排 {5} 排 × {6} 片｜法兰 {7}｜喷口作动筒 {8}｜点火器 {9}",
                DetailSpec.Name(lv),
                compStages, rot, statorRows, van, turbStages, tur,
                DetailSpec.Flanges(lv) ? "有" : "无",
                ActuatorCount(d),
                DetailSpec.Igniters(lv) ? "有" : "无");
        }
    }
}