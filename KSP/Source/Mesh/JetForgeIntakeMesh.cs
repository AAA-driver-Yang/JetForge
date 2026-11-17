using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    /// <summary>
    /// 进气道零件的程序化外形（partial：和发动机共用同一套回转面工具）。
    ///
    /// 以前进气道零件挂的是原版圆形进气道的 .mu——参数改了形状不变，账上算 0.7 喉道
    /// 而图里画的是一个固定模型，玩家看不出自己改了什么。这里改成按
    /// <see cref="IntakeShape"/> 当场生成：
    ///
    ///   气道内壁（朝轴心，喷管那套内壁材质）
    ///   唇口倒圆（把内壁前端和外罩前端连起来；钝唇/锐唇就差这一段）
    ///   外罩（朝外，冷端材质）
    ///   中心锥 / 斜板（锥体、斜板才有；斜板在回转体上只能画成"一圈板"）
    ///
    /// 型线一律来自 <see cref="IntakeGeometry.OfPart"/>，性能那边（<c>IntakeSolver.SolvePart</c>）
    /// 用的是同一组三块面积——所以"面板上把喉道比从 0.85 调到 0.70"这件事，
    /// 图、账、质量造价三处会同时动。
    /// </summary>
    public static partial class JetForgeMeshBuilder
    {
        /// <summary>进气道外形节点名。以 JetForge 开头，<see cref="HideOriginals"/> 才不会把它关掉。</summary>
        public const string IntakeVisualName = "JetForgeIntakeBody";

        /// <summary>型线 → 剖面（(y, r) 直接对应 Profile.Add）。</summary>
        private static Profile ProfileOf(List<IntakePoint> pts)
        {
            Profile p = new Profile();
            if (pts == null) return p;
            for (int i = 0; i < pts.Count; i++) p.Add((float)pts[i].Y, (float)pts[i].R);
            return p;
        }

        /// <summary>
        /// 唇口：内壁前端 → 外罩前端的一段圆弧。
        /// 半径就是 <c>LipRadius</c>：填 0.002 是接近刀口，填 0.05 是圆钝的亚声速唇。
        /// 这一段别省——没有它，内壁和外罩在前面是两个断开的圆环，从外面能看进去。
        /// </summary>
        private static Profile LipProfile(IntakeShape s)
        {
            Profile p = new Profile();
            double rIn = Math.Max(s.RCapture - s.LipRadius * 0.55, s.RThroat * 0.9);
            double rOut = s.RCapture + s.LipRadius;
            double lip = Math.Max(s.LipRadius, 0.002);
            // 半圆：从内缘经唇尖到外缘，唇尖在唇口平面上（YFront）
            const int N = 6;
            for (int i = 0; i <= N; i++)
            {
                double t = i / (double)N;                      // 0 = 内缘，1 = 外缘
                double a = Math.PI * t;                        // 0..π
                double r = (rIn + rOut) * 0.5
                           + (rIn - rOut) * 0.5 * Math.Cos(a) * -1.0;
                double y = s.YFront + Math.Sin(a) * lip;
                p.Add((float)y, (float)r);
            }
            return p;
        }

        /// <summary>按 Spec 生成进气道外形网格（不含材质）。</summary>
        public static Mesh BuildIntake(IntakeSpec spec, double faceDiameter, double length, bool flip = false)
        {
            IntakeShape s = IntakeGeometry.OfPart(spec, faceDiameter, length);
            MeshAcc acc = new MeshAcc();

            Profile duct = ProfileOf(s.Duct);
            if (duct.Points.Count >= 2) acc.Revolve(duct, Segments, SubInner, true, flip);

            Profile cowl = ProfileOf(s.Cowl);
            if (cowl.Points.Count >= 2) acc.Revolve(cowl, Segments, SubCold, false, flip);

            Profile lip = LipProfile(s);
            if (lip.Points.Count >= 2) acc.Revolve(lip, Segments, SubLip, false, flip);

            if (s.HasCenterBody)
            {
                Profile cb = ProfileOf(s.CenterBody);
                if (cb.Points.Count >= 2) acc.Revolve(cb, Segments, SubHot, false, flip);
            }

            return acc.ToMesh("JetForgeIntake");
        }

        /// <summary>
        /// 把外形挂到进气道零件上（做法与发动机那套一致：自己的节点、关掉原版渲染器）。
        /// 参数一变就重建，所以面板上拖滑杆是"边拖边长出来"。
        /// </summary>
        public static void RefreshIntakeMesh(Part part, IntakeSpec spec, double faceDiameter, double length)
        {
            if (part == null) return;
            try
            {
                Transform host = HostFor(part);
                if (host == null) return;
                Mesh mesh = BuildIntake(spec, faceDiameter, length);

                Transform t = host.Find(IntakeVisualName);
                if (t == null)
                {
                    Transform legacy = part.transform.Find(IntakeVisualName);
                    if (legacy != null) { legacy.SetParent(host, false); t = legacy; }
                }
                // 清掉同名残留：不然改一次参数多一层壳
                foreach (MeshFilter stray in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (stray != null && stray.gameObject.name == IntakeVisualName && (t == null || stray.transform != t))
                        UnityEngine.Object.Destroy(stray.gameObject);
                }

                GameObject go;
                if (t == null)
                {
                    go = new GameObject(IntakeVisualName);
                    go.transform.SetParent(host, false);
                    go.AddComponent<MeshFilter>();
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = PickMaterials(part);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                else
                {
                    go = t.gameObject;
                }

                go.transform.SetParent(host, false);
                AlignToPart(go.transform, part, host);

                MeshFilter mf = go.GetComponent<MeshFilter>();
                if (mf == null) mf = go.AddComponent<MeshFilter>();
                if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("JetForgeIntake"))
                    UnityEngine.Object.Destroy(mf.sharedMesh);
                mf.sharedMesh = mesh;

                MeshRenderer mr2 = go.GetComponent<MeshRenderer>();
                if (mr2 == null) mr2 = go.AddComponent<MeshRenderer>();
                if (mr2.sharedMaterial == null) mr2.sharedMaterials = PickMaterials(part);

                HideOriginals(part);
            }
            catch (Exception e)
            {
                Debug.LogError("[JetForge] 进气道外形生成失败：" + e.Message);
            }
        }

        /// <summary>进气道零件当前的捕获直径（给质量/造价与面板用，一处口径）。</summary>
        public static double IntakeCaptureDiameterOf(IntakeSpec spec, double faceDiameter)
        {
            IntakeShape s = IntakeGeometry.OfPart(spec, faceDiameter, 0.4);
            return s.CaptureDiameter;
        }
    }
}