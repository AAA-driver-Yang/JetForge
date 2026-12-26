using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    /// <summary>
    /// 二维剖视模型（设计器的可视化编辑用）。
    ///
    /// 和三维网格共用同一个 `Measure()` 和各段剖面——**尺寸不是"照着模型再画一遍"，
    /// 是同一份数**。玩家在剖视图上量到风扇占机长多少，模型上就是多少；
    /// 以后改了几何，两张图一起变，不会一张对一张错。
    ///
    /// 每个部件都带一个 `Tab`：点它就跳到那一页去改。
    /// </summary>
    public static partial class JetForgeMeshBuilder
    {
        /// <summary>
        /// 剖视图里的一个部件。`Poly` 是 (轴向位置 y, 半径 r) 的闭合多边形，
        /// 渲染时上下各画一份（发动机是回转体，剖面左右对称）。
        /// </summary>
        public sealed class CutawayShape
        {
            public string Name;
            /// <summary>点击后跳到设计器的哪一页（-1 = 不可点）。</summary>
            public int Tab;
            public Color32 Fill;
            /// <summary>悬停时显示的一行尺寸。</summary>
            public string Info;
            public readonly List<Vector2> Poly = new List<Vector2>();

            public float YFront
            {
                get { float y = -1e9f; for (int i = 0; i < Poly.Count; i++) if (Poly[i].x > y) y = Poly[i].x; return y; }
            }
            public float YBack
            {
                get { float y = 1e9f; for (int i = 0; i < Poly.Count; i++) if (Poly[i].x < y) y = Poly[i].x; return y; }
            }
            public float RMax
            {
                get { float r = 0f; for (int i = 0; i < Poly.Count; i++) if (Poly[i].y > r) r = Poly[i].y; return r; }
            }
        }

        /// <summary>把一条剖面线加厚成"板"：外沿正走、内沿倒走，围成闭合多边形。</summary>
        private static List<Vector2> Band(Profile p, float t)
        {
            List<Vector2> poly = new List<Vector2>(p.Points.Count * 2);
            for (int i = 0; i < p.Points.Count; i++)
                poly.Add(new Vector2(p.Points[i].x, p.Points[i].y));
            for (int i = p.Points.Count - 1; i >= 0; i--)
                poly.Add(new Vector2(p.Points[i].x, Mathf.Max(p.Points[i].y - t, 0.004f)));
            return poly;
        }

        /// <summary>轴向一段 × 径向一圈的方块（叶片排、级、火焰筒都是这个形状）。</summary>
        private static List<Vector2> Box(float yFront, float yBack, float rIn, float rOut)
        {
            List<Vector2> poly = new List<Vector2>(4);
            poly.Add(new Vector2(yFront, rOut));
            poly.Add(new Vector2(yBack, rOut));
            poly.Add(new Vector2(yBack, rIn));
            poly.Add(new Vector2(yFront, rIn));
            return poly;
        }

        private static CutawayShape Shape(string name, int tab, Color32 fill, string info, List<Vector2> poly)
        {
            CutawayShape s = new CutawayShape();
            s.Name = name;
            s.Tab = tab;
            s.Fill = fill;
            s.Info = info;
            s.Poly.AddRange(poly);
            return s;
        }

        private static string CompressorName(CompressorSpec c)
        {
            if (c == null) return Loc.T("无", "none");
            switch (c.Kind)
            {
                case CompressorKind.Centrifugal: return Loc.T("离心", "centrifugal");
                default: return Loc.T("轴流", "axial");
            }
        }

        /// <summary>
        /// 生成剖视图的部件表。顺序 = 绘制顺序（后面的压在前面的上面）。
        ///
        /// 只画"能看懂的简化形"：叶片画成一片环带、压气机画成一段带轮毂的环带、
        /// 涡轮每级一环、燃烧室罐式就画一圈罐子、加力段画筒体 + 三道稳焰环。
        /// **但每个尺寸都是真值**（叶尖直径、级数、机长比例、加力段长度都取自设计与站位表），
        /// 所以"各部件的尺寸占比"是对的。
        /// </summary>
        public static List<CutawayShape> Cutaway(EngineDesignData d)
        {
            List<CutawayShape> list = new List<CutawayShape>();
            if (d == null) return list;
            Dims m = Measure(d);
            Profile core, nacelle;
            FitCasings(ref m, d, out core, out nacelle);
            float t = Mathf.Max(m.RCore * .065f, .002f);
            int shafts = Mathf.Clamp(d.ShaftCount, 1, 3);
            float shaft = m.RCore * .055f;
            for (int i = 0; i < shafts; i++)
            {
                float start = i == 0 ? m.YFan : i == shafts - 1 ? m.YHpcStart : m.YCoreStart;
                float end = i == 0 ? m.YAb : i == shafts - 1 ? m.YHptEnd : m.YIptEnd;
                list.Add(Shape(Loc.T("同轴转子", "Shafts"), DesignTabs.General,
                    new Color32((byte)(128 + 31*i), (byte)(167 - 15*i), (byte)(190 - 34*i), 255),
                    string.Format(Loc.T("第 {0} 轴 · 轴段 {1:F2} m", "Spool {0} · span {1:F2} m"), i+1, start-end),
                    Box(start, end, shaft * (i + .18f), shaft * (i + .92f))));
            }

            IntakeSpec sp = d.Intake != null ? d.Intake.Resolved() : new IntakeSpec().Resolved();

            // ① 外壳：涡扇是短舱，涡喷是一根筒子
            list.Add(Shape(Loc.T("机匣外壳", "Nacelle shell"), DesignTabs.General, new Color32(158, 161, 166, 255),
                string.Format(Loc.T("长 {0:F2} m｜外径 {1:F2} m", "length {0:F2} m | OD {1:F2} m"), m.L, PeakRadius(nacelle) * 2f),
                Band(nacelle, Wall(m))));

            // ② 进气道：唇口 → 喉道 → 发动机面，型线从 IntakeGeometry 来（和网格同一份）
            //
            // 这一截是**发动机自带兜底外形**：真正的进气道是独立零件，装在哪、多大口径都由
            // 零件自己决定。所以点它跳"总体"页（说明兜底口径），不再跳一个已经不存在的进气道页。
            {
                IntakeShape ish = IntakeGeometry.Of(d);
                Profile ip = new Profile();
                for (int i = 0; i < ish.Duct.Count; i++)
                    ip.Add((float)ish.Duct[i].Y, Mathf.Max((float)ish.Duct[i].R, 0.004f));
                list.Add(Shape(Loc.T("进气口", "Inlet"), DesignTabs.General, new Color32(122, 128, 136, 255),
                    string.Format(Loc.T("{0}｜捕获半径 {1:F3} m｜喉道半径 {2:F3} m｜发动机面半径 {3:F3} m｜装了进气道零件时以零件为准",
                        "{0} | capture R {1:F3} m | throat R {2:F3} m | engine face R {3:F3} m | an intake part overrides this"),
                        IntakeSpec.KindName(sp.Kind), ish.RCapture, ish.RThroat, ish.RFace),
                    Band(ip, m.HasFan ? .012f * m.RFan : Wall(m))));
                Profile lip = IntakeLipProfile(m, d);
                lip.Add(m.YIn - (m.YIn - m.YFan)*.30f, (float)ish.RCapture);
                list.Add(Shape(Loc.T("进气唇口", "Intake lip"), DesignTabs.General,
                    new Color32(193,208,218,255), string.Format("R {0:F3} m",ish.LipRadius), lip.Points));
                if (ish.HasCenterBody)
                {
                    List<Vector2> cb = new List<Vector2>();
                    for (int i = 0; i < ish.CenterBody.Count; i++)
                        cb.Add(new Vector2((float)ish.CenterBody[i].Y, Mathf.Max((float)ish.CenterBody[i].R, 0.004f)));
                    cb.Add(new Vector2(cb[cb.Count - 1].x, 0.004f));
                    list.Add(Shape(ish.Kind == IntakeKind.Ramp ? Loc.T("进气斜板", "Intake ramp") : Loc.T("进气中心锥", "Intake cone"),
                        DesignTabs.General, new Color32(150, 132, 116, 255),
                        string.Format(Loc.T("{0:F1}° 压缩角｜长 {1:F2} m", "{0:F1} deg ramp | length {1:F2} m"), ish.RampAngleDeg,
                            Math.Abs(ish.CenterBody[0].Y - ish.CenterBody[ish.CenterBody.Count - 1].Y)),
                        cb));
                }
            }

            // ③ 核心机匣（压气机 → 涡轮那一整段的外壳）
            list.Add(Shape(Loc.T("核心机匣", "Core casing"), DesignTabs.Compressor, new Color32(132, 136, 142, 255),
                string.Format(Loc.T("核心机匣最大半径 {0:F3} m｜燃烧室处 {1:F3} m", "Maximum casing radius {0:F3} m | {1:F3} m at the combustor"), PeakRadius(core), CasingAt(core, m.YBurn)),
                Band(core, Wall(m))));

            // ④ 风扇：叶根到叶尖的一排叶片
            if (m.HasFan)
            {
                list.Add(Shape(Loc.T("风扇机匣", "Fan casing"), DesignTabs.Fan, new Color32(132, 151, 164, 255),
                    string.Format(Loc.T("风扇机匣半径 {0:F3} m", "Fan casing radius {0:F3} m"), .986f * m.RFan),
                    Band(FanCase(m), .012f * m.RFan)));
                string fan = Loc.T("风扇", "Fan");
                float hub = m.RFan * Mathf.Clamp((float)d.Fan.HubTipRatio, .2f, .75f);
                int stages = Mathf.Clamp(d.Fan.Stages, 1, 16);
                for (int i = 0; i < stages; i++)
                    Stage(list, fan, DesignTabs.Fan, m.YFan, m.YFanEnd, i, stages, hub, m.RFan * .962f,
                        shaft, new Color32(94, 176, 198, 255), false, false,
                        string.Format(Loc.T("直径 {0:F2} m · {1} 片", "Diameter {0:F2} m · {1} blades"), m.RFan * 2, BladesOf(d)));
                Profile spin = SpinnerProfile(m, d);
                spin.Add(m.YFan, shaft);
                list.Add(Shape(fan, DesignTabs.Fan, new Color32(118, 145, 166, 255),
                    Loc.T("风扇整流锥", "Spinner"), spin.Points));
                if (m.YFanEnd > m.YCoreStart)
                {
                    string gear = Loc.T("减速箱", "Gearbox");
                    for (int i = 0; i < 3; i++)
                        list.Add(Shape(gear, DesignTabs.Fan, new Color32(212, 169, 92, 255),
                            string.Format(Loc.T("减速比 {0:F2}", "Gear ratio {0:F2}"), d.Fan.GearRatio),
                            Box(m.YFanEnd, m.YCoreStart, shaft + hub * .25f*i, shaft + hub * (.25f*i + .21f))));
                }
                if (m.HighBypass)
                    list.Add(Shape(Loc.T("外涵出口", "Bypass outlet"), DesignTabs.Fan,
                        new Color32(112, 175, 186, 255), Loc.T("外涵喷口", "Bypass nozzle"), Band(BypassDuctRing(m), t)));
            }
            AddCompShape(list, m, Loc.T("低压压气机 LPC", "LP compressor LPC"), d.Lpc, m.YCoreStart, m.YLpcEnd, new Color32(87, 162, 204, 255));
            AddCompShape(list, m, Loc.T("高压压气机 HPC", "HP compressor HPC"), d.Hpc, m.YHpcStart, m.YComp, new Color32(104, 139, 204, 255));

            float r = m.RCore, shell = r * BurnerShellFactor(d);
            float linerHub = .34f * r;
            var inner = new Profile().Add(m.YComp,linerHub*1.6f).Add(m.YBurnStart,linerHub)
                .Add(m.YBurnEnd,linerHub);
            list.Add(Shape(Loc.T("内机匣", "Inner casing"), DesignTabs.Burner,
                new Color32(145,155,173,255), Loc.T("燃烧室内环", "Combustor inner annulus"), Band(inner,t)));
            Profile diffuser = new Profile().Add(m.YComp, .88f*r).Add(m.YBurnStart, shell*.96f);
            list.Add(Shape(Loc.T("扩压器", "Diffuser"), DesignTabs.Burner, new Color32(162, 174, 186, 255),
                string.Format("{0:F3} m", m.YComp - m.YBurnStart), Band(diffuser,Wall(m))));
            AddLiner(list, m, d, shell, t);

            AddTurbShape(list, m, Loc.T("高压涡轮 HPT", "HP turbine HPT"), d.Hpt, m.YBurnEnd, m.YHptEnd, new Color32(222, 120, 87, 255));
            AddTurbShape(list, m, Loc.T("中压涡轮 IPT", "IP turbine IPT"), d.Ipt, m.YHptEnd, m.YIptEnd, new Color32(197, 108, 94, 255));
            AddTurbShape(list, m, Loc.T("低压涡轮 LPT", "LP turbine LPT"), d.Lpt, m.YIptEnd, m.YAb, new Color32(180, 105, 118, 255));

            if (m.HasAb)
            {
                list.Add(Shape(Loc.T("加力燃烧室", "Afterburner"), DesignTabs.Exhaust, new Color32(136, 112, 96, 255),
                    string.Format(Loc.T("长 {0:F2} m｜{1}｜限温 {2:F0} K", "length {0:F2} m | {1} | temp limit {2:F0} K"), m.AbLen,
                        AfterburnerTypeName(d), d.Afterburner.ExitTemp),
                    Band(AbDuctProfile(m, d), Wall(m))));

                float rHold = AbRadius(m, d) * 0.80f;
                for (int i = 0; i < 3; i++)
                {
                    float y = m.YAb - m.AbLen * (0.26f + 0.16f * i);
                    list.Add(Shape(Loc.T("火焰稳定器", "Flame holder"), DesignTabs.Exhaust, new Color32(190, 158, 122, 255),
                        Loc.T("加力段的 V 形环：燃气在这里二次燃烧", "V-shaped ring in the afterburner where the gas burns again"),
                        Box(y + m.AbLen * 0.015f, y - m.AbLen * 0.015f, rHold * 0.94f, rHold)));
                }
            }

            // ⑨ 尾喷管
            list.Add(Shape(Loc.T("尾喷管", "Exhaust nozzle"), DesignTabs.Exhaust, new Color32(120, 106, 100, 255),
                string.Format(m.PetalLength > 0 ? Loc.T("{0}｜直筒 R{1:F3} m", "{0} | barrel R{1:F3} m")
                    : Loc.T("{0}｜出口 R{1:F3} m", "{0} | exit R{1:F3} m"), NozzleTypeName(d), NozzleExitR(m, d)),
                Band(NozzleProfile(m, d), Wall(m))));

            // ⑩ 排气锥（实心，从内通道底收到尖）
            {
                Profile tc = TailConeProfile(m, d);
                List<Vector2> poly = new List<Vector2>();
                for (int i = 0; i < tc.Points.Count; i++) poly.Add(tc.Points[i]);
                poly.Add(new Vector2(tc.Points[tc.Points.Count - 1].x, 0.004f));
                poly.Add(new Vector2(tc.Points[0].x, 0.004f));
                list.Add(Shape(Loc.T("排气锥", "Tail cone"), DesignTabs.Exhaust, new Color32(104, 96, 92, 255),
                    Loc.T("把内通道封底，燃气只能从外圈走", "Closes off the inner duct so the gas can only leave through the outer ring"), poly));
            }
            if (m.PetalLength > 0)
            {
                var tip = new PetalTip(m, (float)NozzleVisual.IdleOpening, 0, 0);
                string name = Loc.T("调节片", "Nozzle petals");
                string info = string.Format(Loc.T("{0} 片 · 弦长 {1:F3} m · 慢车 / 全开 R{2:F3} / {3:F3} m",
                    "{0} petals · chord {1:F3} m · idle / open R{2:F3} / {3:F3} m"), PetalsOf(d), m.PetalLength, tip.Radius, m.RBarrel);
                var leaf = new Profile().Add(m.YHinge, m.RBarrel).Add(tip.Center.y, tip.Radius);
                list.Add(Shape(name, DesignTabs.Exhaust, new Color32(200, 156, 115, 255), info, Band(leaf, t*.7f)));
                for (int i = 0; i < 4; i++)
                    list.Add(Shape(Loc.T("全开位置", "Fully open"), DesignTabs.Exhaust, new Color32(129, 184, 209, 255), info,
                        Box(m.YHinge - m.PetalLength * (i+.32f)/4, m.YHinge - m.PetalLength * (i+1)/4,
                            m.RBarrel-t*.45f, m.RBarrel)));
                if (DetailSpec.Accessories(d.Detail))
                    list.Add(Shape(name, DesignTabs.Exhaust, new Color32(181, 189, 194, 255), info,
                        Box(BarrelStart(m),m.YHinge,m.RBarrel,m.RBarrel*1.04f)));
            }
            return list;
        }

        private static void AddCompShape(List<CutawayShape> list, Dims m, string name, CompressorSpec c,
            float yFront, float yBack, Color32 fill)
        {
            if (c == null || c.Stages <= 0) return;
            if (yFront - yBack < 1e-4f) return;
            int n = Mathf.Min(c.Stages, 64);
            for (int i = 0; i < n; i++)
            {
                float tip = CompressorTip(c, i);
                float hub = CompressorHub(c, i, tip);
                Stage(list, name, DesignTabs.Compressor, yFront, yBack, i, n, hub, tip, m.RCore*.055f,
                    fill, false, c.Radial, CompressorName(c));
            }
        }

        private static void AddTurbShape(List<CutawayShape> list, Dims m, string name, TurbineSpec spec,
            float front, float back, Color32 fill)
        {
            if (spec == null || spec.Stages <= 0) return;
            int n = Mathf.Min(spec.Stages, 16);
            for (int i = 0; i < n; i++)
            {
                float tip = (float)spec.TipOf(i)*.5f;
                Stage(list, name, DesignTabs.Turbine, front, back, i, n, tip*(float)spec.HubOf(i), tip,
                    m.RCore*.055f, fill, true, false, string.Format("ψ {0:F2}", spec.PsiOf(i)));
            }
        }

        private static void Stage(List<CutawayShape> list, string name, int tab, float front, float back,
            int i, int count, float hub, float tip, float shaft, Color32 color, bool turbine, bool radial, string detail)
        {
            float pitch = (front-back)/count;
            float y = front - pitch*i;
            string info = string.Format(Loc.T("第 {0}/{1} 级 · 叶尖 R{2:F3} m · {3}", "Stage {0}/{1} · tip R{2:F3} m · {3}"),
                i+1, count, tip, detail);
            float c = y - pitch * (turbine ? TurbineRotorStation : CompressorRotorStation);
            float h = .19f*pitch;
            float root = Mathf.Min(hub*.84f, shaft*(tab == DesignTabs.Fan ? 1 : 3));
            var disk = new Profile().Add(c+h,root).Add(c+h*.56f,hub*.80f).Add(c+pitch*.28f,hub)
                .Add(c-pitch*.28f,hub).Add(c-h*.56f,hub*.80f).Add(c-h,root);
            list.Add(Shape(name,tab,new Color32(103,117,132,255),info,disk.Points));
            if (radial)
            {
                var wheel = new Profile().Add(y,hub).Add(c,hub).Add(y-.64f*pitch,tip)
                    .Add(y-.9f*pitch,tip).Add(y-.74f*pitch,hub*.72f).Add(c,root);
                list.Add(Shape(name,tab,color,info,wheel.Points));
                return;
            }
            float lean = (turbine ? -.11f : .14f)*pitch;
            var blade = new Profile().Add(c+h,hub).Add(c+h*.63f-lean,tip)
                .Add(c-h*.63f-lean,tip).Add(c-h,hub);
            list.Add(Shape(name,tab,color,info,blade.Points));
            float v = y - pitch * (turbine ? .26f : CompressorStatorStation);
            var vane = new Profile().Add(v+h*.7f,tip).Add(v-h*.7f,tip)
                .Add(v-h*.38f-lean*.60f,hub*1.02f).Add(v+h*.38f-lean*.60f,hub*1.02f);
            list.Add(Shape(name,tab,new Color32(168,183,195,255),info+Loc.T(" · 静叶", " · stator"),vane.Points));
        }

        private static void AddLiner(List<CutawayShape> list, Dims m, EngineDesignData d, float shell, float t)
        {
            float a = m.YBurnStart, b = m.YBurnEnd, len = a-b;
            string name = BurnerTypeName(d);
            string info = string.Format(Loc.T("燃烧室 · 长 {0:F3} m · 出口 {1:F0} K", "Combustor · length {0:F3} m · exit {1:F0} K"),
                len, d.Burner.ExitTemp);
            int cans = BurnerCans(d);
            if (cans > 1) info += string.Format(Loc.T(" · {0} 罐", " · {0} cans"), cans);
            float mid = shell*.64f;
            float span = shell * (d.Burner.Kind == BurnerKind.Can ? .21f : .28f);
            var body = new Profile().Add(a,mid).Add(a-len*.16f,mid+span).Add(a-len*.66f,mid+span*.97f)
                .Add(b,mid+span*.68f).Add(b,mid-span*.65f).Add(a-len*.6f,mid-span)
                .Add(a-len*.16f,mid-span);
            list.Add(Shape(name,DesignTabs.Burner,new Color32(145,73,46,255),info,body.Points));
            foreach (int side in new[] { -1, 1 })
            {
                var wall = new Profile().Add(a,mid).Add(a-len*.16f,mid+side*span)
                    .Add(a-len*.64f,mid+side*span).Add(b,mid+side*span*.67f);
                list.Add(Shape(name,DesignTabs.Burner,new Color32(240,171,98,255),info,Band(wall,t*.65f)));
                for (int j = 0; j < 5; j++)
                {
                    float pos = a-len*(.24f+.09f*j);
                    list.Add(Shape(name,DesignTabs.Burner,new Color32(54,52,50,255),info,
                        Box(pos,pos-.028f*len,mid+side*span-t*.8f,mid+side*span+t*.18f)));
                }
            }
            list.Add(Shape(name,DesignTabs.Burner,new Color32(239,202,136,255),Loc.T("燃油喷嘴", "Fuel injector"),
                Box(a+len*.065f,a-len*.23f,mid-t,mid+t)));
        }

        private static int BurnerCans(EngineDesignData d)
        {
            if (d == null || d.Burner == null) return 0;
            if (d.Burner.Kind != BurnerKind.Can) return 0;
            return d.Burner.CanCount > 0 ? d.Burner.CanCount : 8;
        }

        public static string BurnerTypeName(EngineDesignData d)
        {
            if (d == null || d.Burner == null) return Loc.T("环形", "annular");
            switch (d.Burner.Kind)
            {
                case BurnerKind.Can: return Loc.T("罐式", "can");
                case BurnerKind.Cannular: return Loc.T("罐环", "can-annular");
                case BurnerKind.ShortAnnular: return Loc.T("短环形", "short annular");
                default: return Loc.T("环形", "annular");
            }
        }

        public static string AfterburnerTypeName(EngineDesignData d)
        {
            if (d == null || d.Afterburner == null) return Loc.T("无", "none");
            switch (d.Afterburner.Kind)
            {
                case AfterburnerKind.Ring: return Loc.T("径向环", "radial ring");
                case AfterburnerKind.SprayRing: return Loc.T("喷油环", "spray ring");
                default: return Loc.T("筒式", "barrel");
            }
        }

        public static string NozzleTypeName(EngineDesignData d)
        {
            if (d == null) return Loc.T("固定收敛", "fixed convergent");
            switch (d.Nozzle)
            {
                case NozzleKind.Variable: return Loc.T("可变面积", "variable area");
                case NozzleKind.ConvergingDiverging: return Loc.T("收扩 C-D", "converging-diverging");
                default: return Loc.T("固定收敛", "fixed convergent");
            }
        }

        /// <summary>
        /// 剖视模型自检：部件数、页面映射、轴向与径向范围是否与站位表一致。
        /// 这几条数就是"尺寸占比正确"的证据——图上的机长和机匣半径必须等于模型上的。
        /// </summary>
        public static string DescribeCutaway(EngineDesignData d)
        {
            List<CutawayShape> list = Cutaway(d);
            if (list.Count == 0) return Loc.T("剖视：没有部件", "Cutaway: no parts");
            float yFront = -9e9f, yBack = 9e9f, rMax = 0f;
            int badTab = 0, degenerate = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CutawayShape s = list[i];
                if (s.Tab < 0 || s.Tab > DesignTabs.Cutaway) badTab++;
                if (s.Poly.Count < 3) degenerate++;
                if (s.YFront > yFront) yFront = s.YFront;
                if (s.YBack < yBack) yBack = s.YBack;
                if (s.RMax > rMax) rMax = s.RMax;
            }
            Dims m = Measure(d);
            return string.Format(
                Loc.T("剖视：画了 {0} 个部件｜占轴向 {1:F2}~{2:F2} m（机长 {3:F2} m）｜最粗处半径 {4:F3} m（进气口 {5:F3} m）｜落到图纸外面的部件 {6} 个｜形状压成一条线的 {7} 个",
                    "Cutaway: {0} parts | axial {1:F2} to {2:F2} m (engine {3:F2} m) | fattest radius {4:F3} m (inlet {5:F3} m) | off-page parts {6} | flattened shapes {7}"),
                list.Count, yBack, yFront, m.L, rMax, m.RIn, badTab, degenerate);
        }
    }
}