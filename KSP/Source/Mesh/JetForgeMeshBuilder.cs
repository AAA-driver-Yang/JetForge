using System;
using System.Collections.Generic;
using System.Text;
using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    /// <summary>
    /// 按设计参数程序化生成发动机外形。
    ///
    /// 原则：**一台发动机一个网格**。风扇直径、核心机直径、燃烧室长度、涡轮级数、
    /// 有没有加力、喷管是固定收敛还是收扩——这些都直接改外形，所以不能靠贴图假装，
    /// 必须真的把几何算出来。
    ///
    /// 做法：所有部件都是"回转体"——给定一条 (轴向位置, 半径) 剖面线，绕轴转一圈就是面。
    /// 分部件各自生成，再合进一个 Mesh（顶点/三角/法线/UV 顺序拼接）。这样设置页里能
    /// 分开检视每个部件，装到船上时又是一个整件。
    /// </summary>
    // partial：二维剖视模型在 Mesh/JetForgeCutawayModel.cs 里。
    // 它复用这里的 Measure() 与各段剖面——共用同一份私有实现，
    // 才不会有"剖视图上的比例"和"模型上的比例"两套数。
    public static partial class JetForgeMeshBuilder
    {
        public const int Segments = 48;

        /// <summary>
        /// 一张贴图在世界里代表多少米见方。UV 按世界尺寸平铺，不按 0..1 拉满：
        /// 拉满的话，一台 3 m 长的发动机和一台 0.8 m 长的发动机用同一张图，
        /// 前者的面板线会被拉成后者的一半宽——同一个设计换个尺寸就像换了台机器。
        /// 这个数必须与 tools/gen_textures.py 里的 TEX_WORLD 一致。
        /// </summary>
        public const float UvWorldSize = 0.5f;

        /// <summary>
        /// 子网格序号：0 = 冷端（短舱/风扇/核心机匣），1 = 热端（喷管外壁/涡轮/排气锥），
        /// 2 = 喷管内壁（从喷口看进去的那一圈，单独一张更黑的贴图）。
        /// 分开是因为这三处的"脏法"完全不同：机匣是擦过但干净，喷口外壁是烧变色，内壁是一直熏着的。
        /// </summary>
        public const int SubCold = 0;
        public const int SubHot = 1;
        public const int SubInner = 2;
        // 机匣（砂面铸铁 + 螺栓圈 + 油迹）与进气唇口（抛光钢 + 车削纹）单开两槽。
        //
        // 为什么值得多开两个子网格：以前"机匣箍、机匣对接箍、机匣法兰、进气唇口、短舱、核心机"
        // 全是同一张冷端蒙皮图，整台机器糊成一根灰管子，玩家看不出这台机器有几层结构。
        // 子网格多两个的代价是索引多存几 KB，换来的是"一眼分得清哪段是壳、哪段是箍、哪圈是唇口"。
        public const int SubCasing = 3;
        public const int SubLip = 4;

        /// <summary>
        /// ToMesh 在出口处掰正的三角累计数。这个数字说明"有多少生成器的绕序写反了"，
        /// 自检把它打出来：涨到几百说明新加的部件手性不对（虽然图上看不出来）。
        /// </summary>
        public static int WindingFixes;
        public static int TakeWindingFixes() { int n = WindingFixes; WindingFixes = 0; return n; }

        public sealed class Piece
        {
            public string Name;
            public Mesh Mesh;
        }

        /// <summary>剖面线：每个点 = (轴向位置 y, 半径 r)。y 从 +半长（进气口）到 -半长（喷口）。</summary>
        public sealed class Profile
        {
            public readonly List<Vector2> Points = new List<Vector2>();
            public bool CapStart, CapEnd;
            public Profile Add(float y, float r) { Points.Add(new Vector2(y, Mathf.Max(r, 0.0005f))); return this; }
        }

        // ---------- 外形尺寸的推导 ----------

        internal struct Dims
        {
            public float L, YIn, YOut;      // 长度与两端
            public float RFan, RCore, RIn;  // 风扇半径、核心机半径、进气口半径
            public float YFan;              // 风扇所在轴向位置
            public float YCoreStart;        // 核心机开始位置
            public bool HasFan, HasAb, HasIpt;
            public float RNoz;
            /// <summary>高涵道（BPR &gt; 2.5）：短而粗的风扇舱 + 露在外面的细核心机，跟军机那种"一根筒子"是两回事。</summary>
            public bool HighBypass;
            public float YBypass;           // 外涵喷口（风扇舱后缘）位置
            public float RBypass;           // 外涵喷口半径
            /// <summary>加力段长度（涡轮出口到喷管之间那段独立筒体）。没有加力时为 0。</summary>
            public float AbLen;
            /// <summary>加力段起点（涡轮出口）。没有加力时等于喷管起点。</summary>
            public float YAb;
            /// <summary>喷管起点。有加力时它被加力段往后顶。</summary>
            public float YNoz;
        }

        /// <summary>
        /// 站位表 → 网格用的 Dims。**这里不再做任何算术**：所有比例都在 Core.EngineGeometry 里，
        /// 剖视图、网格、质量/造价读的是同一份数。以前这套公式只活在网格里，
        /// 界面想画个剖面就得抄一遍——抄的那份迟早跟这份对不上。
        /// </summary>
        private static Dims Measure(EngineDesignData d)
        {
            EngineStations s = EngineGeometry.Of(d);
            Dims m = new Dims();
            m.L = (float)s.L;
            m.YIn = (float)s.YIn;
            m.YOut = (float)s.YOut;
            m.RFan = (float)s.RFan;
            m.RCore = (float)s.RCore;
            m.RIn = (float)s.RIn;
            m.RNoz = (float)s.RNoz;
            m.YFan = (float)s.YFan;
            m.YCoreStart = (float)s.YCoreStart;
            m.YBypass = (float)s.YBypass;
            m.RBypass = (float)s.RBypass;
            m.AbLen = (float)s.AbLen;
            m.YAb = (float)s.YAb;
            m.YNoz = (float)s.YNoz;
            m.HasFan = s.HasFan;
            m.HasAb = s.HasAb;
            m.HasIpt = s.HasIpt;
            m.HighBypass = s.HighBypass;
            return m;
        }

        // ---------- 对外暴露的喷口几何（尾焰要挂在喷口上） ----------

        public static float NozzleExitY(EngineDesignData d)
        {
            return Measure(d).YOut;
        }

        public static float NozzleExitRadius(EngineDesignData d)
        {
            Dims m = Measure(d);
            return NozzleExitR(m, d);
        }

        /// <summary>羽流该有多粗。
        ///
        /// 干态涡轮风扇的尾迹是"风扇那股冷气流包着核心那根热柱"，从后面看最外圈是
        /// 外涵喷口，所以干态用风扇舱后缘半径；一旦点加力，火光只是核心那一根，
        /// 直径必须跟着**核心/加力段出口**走——以前两种情况都拿核心喷口算，
        /// 大涵道机器干态偏细；而如果反过来一律用外径，加力就会烧成一整个大圆圈。
        /// </summary>
        public static float PlumeRadius(EngineDesignData d, bool ab)
        {
            if (d == null) return 0f;
            Dims m = Measure(d);
            if (ab) return NozzleExitR(m, d);
            if (m.HighBypass && m.RBypass > 0f) return m.RBypass * 0.98f;
            return NozzleExitR(m, d);
        }

        /// <summary>羽流不许越过花瓣：可变喷管收起来时，实际出口比唇口还小。</summary>
        public static float PlumeRadiusLimited(EngineDesignData d, bool ab, float openFrac)
        {
            float r = PlumeRadius(d, ab);
            if (d == null || d.Nozzle == NozzleKind.Converging) return r;
            Dims m = Measure(d);
            // 花瓣装在核心喷管上：只有从核心出来的那根羽流受它约束。
            // 大涵道干态的羽流是外涵那股冷气流，跟核心喷管的花瓣没有关系。
            if (!ab && m.HighBypass) return r;
            float petal = PetalExitFactor(openFrac, NozzleExitR(m, d));
            // 0.94 而不是 0.96：花瓣之间的缝里也能看到一点羽流，玩家捡的就是这条缝。
            return Mathf.Min(r, r * petal * 0.94f);
        }

        /// <summary>进气唇口内缘半径（正面看进去，这是第一个会挡住叶尖的东西）。</summary>
        public static float IntakeThroatRadius(EngineDesignData d)
        {
            Dims m = Measure(d);
            // 玩家填了捕获直径，喉道就是几何里那个真喉道（可能收得很狠 → 会压住叶尖，自检会报）。
            // 没填就还是老口径 0.968RIn，老存档的外形与读数一分不动。
            if (d != null && d.Intake != null && d.Intake.CaptureDiameter > 0.0)
                return (float)JetForge.Core.IntakeGeometry.Of(d).RThroat;
            return m.RIn * 0.968f;
        }

        /// <summary>风扇叶尖半径。</summary>
        public static float FanTipRadius(EngineDesignData d)
        {
            Dims m = Measure(d);
            return m.HasFan ? m.RFan * 0.962f : 0f;
        }

        /// <summary>加力段实际长度（0 = 没有加力）。</summary>
        public static float AbLengthOf(EngineDesignData d)
        {
            return Measure(d).AbLen;
        }

        /// <summary>喷管起点（加力机的喷管被加力段往后顶）。</summary>
        public static float NozzleStartY(EngineDesignData d)
        {
            return Measure(d).YNoz;
        }

        /// <summary>排气锥尖端轴向位置。它必须比加力段起点更靠前，否则从喷口能看见锥子。</summary>
        public static float TailConeTipY(EngineDesignData d)
        {
            Dims m = Measure(d);
            return m.HasAb ? m.YAb : m.YOut - m.L * 0.018f;
        }

        /// <summary>
        /// 花瓣式喷口：可变/收扩喷管的出口一圈外翻叶片（参考原版 J-404"黑豹"的喷口）。
        ///
        /// 这不是纯装饰：固定收敛喷管真的没有这一圈（它就是个锥），
        /// 可变喷管必须靠这圈叶片撑开喉道——几何上把设计差别摆出来，
        /// 比在设置页写一行"可变喷管"更直观。
        /// </summary>
        private const int PetalCount = 16;

        /// <summary>
        /// 花瓣喷口的开口程度 → 出口半径的那条映射。
        /// 0 = 收到底（低油门/干态收油门时喉道最小），1 = 开到最大（加力全开）。
        /// 真机可调喷管就是这么动的：A8 随油门和加力开关变，叶片跟着张开。
        /// </summary>
        public static float PetalExitFactor(float openFrac)
        {
            return PetalExitFactor(openFrac, 1.0f);
        }

        /// <summary>同一个几何的唯一出口：羽流要让开花瓣时调这里，别自己再写一条曲线。</summary>
        public static float PetalExitFactor(float openFrac, float rExit)
        {
            return (float)Core.NozzleVisual.ExitFactor(openFrac, rExit);
        }

        private static void AddNozzlePetals(MeshAcc acc, Dims m, EngineDesignData d, bool flip, float openFrac,
                                           float pitchDeg, float yawDeg)
        {
            if (d.Nozzle == NozzleKind.Converging) return;
            float rExit = NozzleExitR(m, d);
            // 铰链环在出口唇前一点：真机叶片是挂在环形作动环上的，不是从唇口"长"出来的。
            float y0 = m.YOut + m.L * 0.030f;
            float r0 = rExit * 0.975f;
            float len = (float)Core.NozzleVisual.PetalLength(rExit);
            float tilt = (float)(Core.NozzleVisual.TiltOf(openFrac) * Math.PI / 180.0);
            float y1 = y0 - len * Mathf.Cos(tilt);
            float r1 = r0 + len * Mathf.Sin(tilt);
            float step = Mathf.PI * 2f / PetalCount;
            float halfArc = step * 0.43f;          // 留缝，才看得出是一片一片的
            // 叶片要**有厚度**。上一版是一片零厚度的四边形，双面网格一开，从侧面看就是
            // 一张纸——玩家说的"像被撕开的铁皮"就是这个。真叶片是 2~4 mm 的耐热合金板，
            // 按喷口尺度取 1.8% 出口半径（0.26 m 的喷口 → 4.7 mm）。
            float thick = Mathf.Max(0.002f, rExit * 0.018f);
            // 三个轴向站：铰链、中段、梢部。中段微鼓，叶片才有弧度（直板看着像刀片）。
            const int Stations = 3;
            for (int i = 0; i < PetalCount; i++)
            {
                float a = step * i;
                float a0 = a - halfArc, a1 = a + halfArc;
                Vector3[] outer = new Vector3[Stations * 2];
                Vector3[] inner = new Vector3[Stations * 2];
                Vector3[] nOut = new Vector3[Stations * 2];
                for (int s = 0; s < Stations; s++)
                {
                    float t = s / (float)(Stations - 1);
                    float bulge = 1f + 0.012f * Mathf.Sin(t * Mathf.PI);   // 中段 1.2% 外鼓
                    float ys = Mathf.Lerp(y0, y1, t);
                    float rs = Mathf.Lerp(r0, r1, t) * bulge;
                    Vector3 pA = RingPoint(ys, rs, a0);
                    Vector3 pB = RingPoint(ys, rs, a1);
                    Vector3 nrm = new Vector3(Mathf.Cos(a), -0.10f, Mathf.Sin(a)).normalized;
                    if (Mathf.Abs(pitchDeg) > 0.01f || Mathf.Abs(yawDeg) > 0.01f)
                    {
                        pA = GimbalPoint(pA, y0, pitchDeg, yawDeg);
                        pB = GimbalPoint(pB, y0, pitchDeg, yawDeg);
                        nrm = GimbalDir(nrm, pitchDeg, yawDeg);
                    }
                    outer[s * 2] = pA; outer[s * 2 + 1] = pB;
                    nOut[s * 2] = nrm; nOut[s * 2 + 1] = nrm;
                    Vector3 inw = -nrm;
                    inner[s * 2] = pA + inw * thick;
                    inner[s * 2 + 1] = pB + inw * thick;
                }
                // UV：周向按弧长、轴向按 t，跟着世界尺寸走（0.5 m 一张，与其它部件一致）
                for (int s = 0; s < Stations - 1; s++)
                {
                    float ts = s / (float)(Stations - 1), tn = (s + 1) / (float)(Stations - 1);
                    Vector2 uv00 = new Vector2(a0 * r0 / UvWorldSize, Mathf.Lerp(y0, y1, ts) / UvWorldSize);
                    Vector2 uv01 = new Vector2(a1 * r0 / UvWorldSize, Mathf.Lerp(y0, y1, ts) / UvWorldSize);
                    Vector2 uv11 = new Vector2(a1 * r0 / UvWorldSize, Mathf.Lerp(y0, y1, tn) / UvWorldSize);
                    Vector2 uv10 = new Vector2(a0 * r0 / UvWorldSize, Mathf.Lerp(y0, y1, tn) / UvWorldSize);
                    // 外表面
                    acc.AddQuad(outer[s * 2], outer[s * 2 + 1], outer[(s + 1) * 2 + 1], outer[(s + 1) * 2],
                                nOut[s * 2], nOut[s * 2 + 1], nOut[(s + 1) * 2 + 1], nOut[(s + 1) * 2],
                                uv00, uv01, uv11, uv10, SubHot, flip);
                    // 内表面（法线朝里）
                    Vector3 in0 = -nOut[s * 2], in1 = -nOut[s * 2 + 1];
                    Vector3 in2 = -nOut[(s + 1) * 2 + 1], in3 = -nOut[(s + 1) * 2];
                    acc.AddQuad(inner[(s + 1) * 2], inner[(s + 1) * 2 + 1], inner[s * 2 + 1], inner[s * 2],
                                in3, in2, in1, in0, uv10, uv11, uv01, uv00, SubHot, flip);
                }
                // 两条侧边 + 梢部封口：把两层连起来，侧后方看过去才是一块板
                for (int s = 0; s < Stations - 1; s++)
                {
                    for (int edge = 0; edge < 2; edge++)
                    {
                        int e = s * 2 + edge, f = (s + 1) * 2 + edge;
                        Vector3 side = edge == 0
                            ? new Vector3(-Mathf.Sin(a0), 0f, Mathf.Cos(a0))
                            : new Vector3(Mathf.Sin(a1), 0f, -Mathf.Cos(a1));
                        acc.AddQuad(outer[e], inner[e], inner[f], outer[f],
                                    side, side, side, side,
                                    new Vector2(0f, 0f), new Vector2(1f, 0f),
                                    new Vector2(1f, 1f), new Vector2(0f, 1f), SubHot, flip);
                    }
                }
                int tip = (Stations - 1) * 2;
                Vector3 tipN = new Vector3(Mathf.Cos(a) * Mathf.Cos(tilt), -Mathf.Sin(tilt), Mathf.Sin(a) * Mathf.Cos(tilt)).normalized;
                acc.AddQuad(outer[tip], outer[tip + 1], inner[tip + 1], inner[tip],
                            tipN, tipN, tipN, tipN,
                            new Vector2(0f, 0f), new Vector2(1f, 0f),
                            new Vector2(1f, 1f), new Vector2(0f, 1f), SubHot, flip);
            }
        }

        /// <summary>绕喷口铰链环转一点——视觉上的矢量偏转。</summary>
        private static Vector3 GimbalPoint(Vector3 p, float y0, float pitchDeg, float yawDeg)
        {
            Vector3 pivot = new Vector3(0f, y0, 0f);
            return pivot + GimbalRot(pitchDeg, yawDeg) * (p - pivot);
        }

        private static Vector3 GimbalDir(Vector3 v, float pitchDeg, float yawDeg)
        {
            return GimbalRot(pitchDeg, yawDeg) * v;
        }

        /// <summary>
        /// 与 <see cref="Core.ThrustVector"/> 同一个约定：俯仰绕零件 X、偏航绕零件 Z。
        /// 两处必须一致，否则"喷口往上看、推力往下去"。
        /// </summary>
        private static Quaternion GimbalRot(float pitchDeg, float yawDeg)
        {
            return Quaternion.Euler(-pitchDeg, 0f, -yawDeg);
        }

        /// <summary>
        /// 花瓣单独一个网格（不并进机身）。
        ///
        /// 并进去的话想让它动就得整台机器重建——那是每帧 3000 个三角。
        /// 单独一个 16 片的网格只有 128 顶点，改开口程度直接重建它，代价可以忽略。
        /// </summary>
        public static Mesh BuildPetals(EngineDesignData d, bool flip, float openFrac)
        {
            return BuildPetals(d, flip, openFrac, 0f, 0f);
        }

        public static Mesh BuildPetals(EngineDesignData d, bool flip, float openFrac, float pitchDeg, float yawDeg)
        {
            Dims m = Measure(d);
            MeshAcc acc = new MeshAcc();
            AddNozzlePetals(acc, m, d, flip, openFrac, pitchDeg, yawDeg);
            Mesh mesh = acc.ToMesh("JetForgePetals");
            mesh.name = "JetForgePetals";
            return mesh;
        }

        public const string PetalsName = "JetForgePetals";

        /// <summary>花瓣开口程度的缓存：变了才重建网格。</summary>
        public sealed class PetalState : MonoBehaviour
        {
            public float Open = -1f;
            public float Pitch = -999f;
            public float Yaw = -999f;
            public string Sig = "";
            /// <summary>
            /// 上一次算指纹时用的那份设计对象。指纹是整份设计的逐字段文本（几千字符），
            /// 而这里每帧都被调一次——只要设计对象没换（换设计必是新对象，见 ApplyDesign
            /// 里的 Clone），指纹就不可能变，没必要每帧重拼一遍。
            /// </summary>
            public EngineDesignData Design;
        }

        /// <summary>按开度更新花瓣网格。openFrac 0=收到底，1=全开。</summary>
        public static void UpdatePetals(Part part, EngineDesignData d, float openFrac)
        {
            UpdatePetals(part, d, openFrac, 0f, 0f);
        }

        /// <summary>按开度 + 矢量偏转更新花瓣网格。</summary>
        public static void UpdatePetals(Part part, EngineDesignData d, float openFrac, float pitchDeg, float yawDeg)
        {
            if (part == null || d == null) return;
            if (d.Nozzle == NozzleKind.Converging) return;
            try
            {
                Transform host = HostFor(part);
                Transform t = host != null ? host.Find(PetalsName) : null;
                if (t == null)
                {
                    GameObject go = new GameObject(PetalsName);
                    AlignToPart(go.transform, part, host);
                    go.AddComponent<MeshFilter>();
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    Material[] mats = PickMaterials(part);
                    if (mats != null && mats.Length > SubHot) mr.sharedMaterial = mats[SubHot];
                    else if (mats != null && mats.Length > 0) mr.sharedMaterial = mats[0];
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    t = go.transform;
                }
                PetalState ps = t.GetComponent<PetalState>();
                if (ps == null) ps = t.gameObject.AddComponent<PetalState>();
                string sig;
                if (ReferenceEquals(ps.Design, d) && !string.IsNullOrEmpty(ps.Sig))
                {
                    // 设计对象还是同一份，指纹不可能变 —— 不必每帧重拼那几千字符
                    sig = ps.Sig;
                }
                else
                {
                    try { sig = DesignSignature.Of(d); } catch { sig = ""; }
                    ps.Design = d;
                }
                if (Mathf.Abs(ps.Open - openFrac) < 0.004f
                    && Mathf.Abs(ps.Pitch - pitchDeg) < 0.05f
                    && Mathf.Abs(ps.Yaw - yawDeg) < 0.05f
                    && ps.Sig == sig) return;
                ps.Open = openFrac;
                ps.Pitch = pitchDeg;
                ps.Yaw = yawDeg;
                ps.Sig = sig;
                MeshFilter mf = t.GetComponent<MeshFilter>();
                if (mf == null) mf = t.gameObject.AddComponent<MeshFilter>();
                // 旧网格可能正被 ALT 复制/对称件共用，不能立刻销毁（见 MeshRetire 的注释）
                if (mf.sharedMesh != null) MeshRetire.Retire(mf.sharedMesh);
                mf.sharedMesh = BuildPetals(d, false, openFrac, pitchDeg, yawDeg);
            }
            catch (Exception ex)
            {
                Debug.LogError("[JetForge] 花瓣重建失败：" + ex);
            }
        }

        private static Vector3 RingPoint(float y, float r, float a)
        {
            return new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a));
        }

        /// <summary>进气口半径——风车阻力要拿它算迎风面积（πR²），跟外形是同一份几何。</summary>
        public static float InletRadius(EngineDesignData d)
        {
            return Measure(d).RIn;
        }

        public static string VisualObjectName { get { return VisualName; } }

        // ---------- 各部件剖面 ----------

        /// <summary>短舱：进气口唇 → 风扇罩 → 逐渐收向喷口。有风扇时是包住核心机的整圈外壳。</summary>
        /// <summary>
        /// 后缘厚度：把剖面最后一个点折回来一小段，蒙皮才有"边"而不是一张纸。
        ///
        /// 双面网格虽然不会透底，但零厚度的边缘在掠射角下会闪一条亮线——看着像穿模。
        /// 折回来的那一段朝前（y 增大），正好是唇口内缘，真机也是这么折的。
        /// </summary>
        private static void FoldEdge(Profile p, float yEdge, float rEdge, float depth, float thickness)
        {
            if (depth <= 0f) return;
            p.Add(yEdge + depth * 0.18f, rEdge * (1f - thickness));
            p.Add(yEdge + depth, rEdge * (1f - thickness) * 1.004f);
        }

        private static Profile NacelleProfile(Dims m)
        {
            Profile p = new Profile();
            float rOut = m.RIn * 1.03f;
            p.Add(m.YIn, m.RIn);
            p.Add(m.YIn - m.L * 0.015f, rOut);
            p.Add(m.YIn - m.L * 0.06f, rOut * 0.995f);
            p.Add(m.YFan, m.RFan * 1.045f);

            if (m.HighBypass)
            {
                // 高涵道：风扇舱到外涵喷口就结束，后缘一圈薄唇。
                // 这一段后面露出来的是核心机——BPR 5 和 BPR 0.5 一眼能分开，靠的就是这个长度差。
                p.Add(m.YFan - m.L * 0.08f, m.RFan * 1.015f);
                p.Add(m.YBypass + m.L * 0.02f, m.RBypass * 1.06f);
                p.Add(m.YBypass, m.RBypass * 1.03f);
                p.Add(m.YBypass - m.L * 0.006f, m.RBypass * 0.985f);   // 唇口往里翻
                FoldEdge(p, m.YBypass - m.L * 0.006f, m.RBypass * 0.985f, m.L * 0.055f, 0.020f);
                return p;
            }

            if (m.HasFan)
            {
                // 低涵道：外壳一直包到尾部，末端收口，露出后面的喷管。
                float yMid = Mathf.Lerp(m.YFan, m.YOut, 0.55f);
                p.Add(yMid, m.RFan * 0.92f);
                float yTail = m.YOut + m.L * 0.16f;
                float rTail = Mathf.Max(m.RNoz * 1.10f, m.RCore * 1.03f);
                p.Add(yTail, rTail);
                float rEnd = Mathf.Max(m.RNoz * 1.04f, m.RCore * 0.99f);
                p.Add(m.YOut + m.L * 0.12f, rEnd);
                FoldEdge(p, m.YOut + m.L * 0.12f, rEnd, m.L * 0.040f, 0.022f);
                return p;
            }

            // 涡喷：一根筒子，尾部同样收口，让喷管露在外面
            p.Add(Mathf.Lerp(m.YFan, m.YOut, 0.5f), m.RCore * 1.10f);
            p.Add(m.YOut + m.L * 0.16f, m.RNoz * 1.06f);
            float rEndJ = m.RNoz * 1.00f;
            p.Add(m.YOut + m.L * 0.12f, rEndJ);
            FoldEdge(p, m.YOut + m.L * 0.12f, rEndJ, m.L * 0.036f, 0.024f);
            return p;
        }

        /// <summary>
        /// 机匣对接箍：压在"冷端机匣 / 热端机匣"的分界站位上。
        ///
        /// 那条分界本来是硬缝——两边贴图色调不同，中间凭空一刀，看着像贴图错了。
        /// 真机这个位置就是一道连接法兰（燃烧室机匣跟压气机机匣对接），
        /// 给它加一圈箍，颜色变化就有了物理理由。箍本身走热端。
        /// </summary>
        private static Profile CasingJointProfile(Dims m, EngineDesignData d)
        {
            const float Grow = 1.035f;
            float y = CoreSplitY(m);
            float r = CasingAt(CoreProfile(m, d), y) * Grow;
            Profile p = new Profile();
            float h = m.L * 0.009f;
            // 两道法兰盘 + 中间一道槽：真机对接是两片法兰拿一圈螺栓夹起来的，中间那道槽
            // 就是夹缝。以前只有一个鼓包，配上机匣的砂面贴图看着像个胀起来的环。
            p.Add(y + h, r * 0.985f);
            p.Add(y + h * 0.78f, r);
            p.Add(y + h * 0.30f, r);
            p.Add(y + h * 0.16f, r * 0.972f);        // 槽口
            p.Add(y - h * 0.16f, r * 0.972f);
            p.Add(y - h * 0.30f, r);
            p.Add(y - h * 0.78f, r);
            p.Add(y - h, r * 0.985f);
            return p;
        }

// ---------- 进气口与风扇 ----------

        /// <summary>
        /// 进气唇口：五点圆唇（喉道 → 唇口前缘 → 外唇）。
        ///
        /// 短舱剖面原来从 RIn 一步跳到 1.03RIn，侧壁上像被刀切了一刀，圆唇才有那道高光。
        /// 现在半径不再写死成 0.968/1.032 倍：捕获半径、喉道比、唇口倒圆
        /// 都从 `IntakeGeometry` 读——玩家把喉道比调到 0.7，剖面里那条内壁就真的往里收。
        /// </summary>
        private static Profile IntakeLipProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            var shape = JetForge.Core.IntakeGeometry.Of(d);
            float rc = (float)shape.RCapture;
            float rt = (float)shape.RThroat;
            float lip = (float)Math.Max(shape.LipRadius, 0.002);
            float y = m.YIn;

            p.Add(y + m.L * 0.022f, rt);                              // 内唇起点（喉道侧）
            p.Add(y + m.L * 0.016f, Mathf.Lerp(rt, rc, 0.45f));
            p.Add(y + m.L * 0.008f + lip * 0.35f, rc - lip * 0.15f);   // 前缘内侧
            p.Add(y + m.L * 0.002f, rc);                               // 最前一点（唇口）
            p.Add(y - m.L * 0.010f - lip * 0.35f, rc + lip * 0.85f);
            p.Add(y - m.L * 0.028f, Mathf.Max(rc + lip * 0.60f, m.RIn * 1.02f)); // 外唇，交给短舱
            return p;
        }

        /// <summary>
        /// 进气中心锥 / 斜板（锥体与斜板才有；轴对称与皮托没有）。
        /// 剖面从锥尖到喉道，回转体——斜板在这里是"一圈斜板"的近似，界面上有说明。
        /// </summary>
        private static Profile IntakeCenterBodyProfile(Dims m, EngineDesignData d)
        {
            var shape = JetForge.Core.IntakeGeometry.Of(d);
            Profile p = new Profile();
            if (!shape.HasCenterBody || shape.CenterBody.Count < 2) return p;
            for (int i = 0; i < shape.CenterBody.Count; i++)
            {
                float r = (float)shape.CenterBody[i].R;
                // 实心体：外沿走一遍，再沿轴封回去
                p.Add((float)shape.CenterBody[i].Y, Mathf.Max(r, 0.004f));
            }
            return p;
        }

        /// <summary>
        /// 风扇叶片数。<c>Fan.BladeCount</c> 为 0 时按直径自动估：宽弦风扇大约每米半径 28 片。
        /// 自动档只是缺省值，真机这个数跟"宽弦还是薄弦"强相关（CFM56-7B 1.55 m 只有 22 片宽弦，
        /// PW4000 2.54 m 有 38 片薄弦），所以必须允许玩家自己压过它。
        /// </summary>
        public static int BladesOf(EngineDesignData d)
        {
            if (d == null || d.Fan == null) return 0;
            if (d.Fan.BladeCount > 0) return Mathf.Clamp(d.Fan.BladeCount, 6, 60);
            float r = (float)(d.Fan.Diameter * 0.5);
            return Mathf.Clamp(Mathf.RoundToInt(r * 28f), 12, 38);
        }

        /// <summary>
        /// 风扇叶片：每片两段四边形，根 0.30、尖 0.962 RFan，弦 0.07L。
        /// 扭转靠把前缘偏移一个角度（camber），叶根转得多、叶尖转得少；前缘再往后掠一点。
        /// 这三样缺一样，叶片看上去就是一片片直板贴在轴上。
        /// </summary>
        private static void AddFanBlades(MeshAcc acc, Dims m, EngineDesignData d, bool flip)
        {
            if (!m.HasFan) return;
            int blades = BladesOf(d);
            float rHub = m.RFan * 0.30f;
            float rTip = m.RFan * 0.962f;
            float yLead = m.YFan + m.L * 0.010f;
            float chord = Mathf.Clamp(m.L * 0.070f, 0.05f, 0.20f);
            float[] frac = { 0f, 0.55f, 1f };

            for (int i = 0; i < blades; i++)
            {
                float a = (i + 0.5f) / blades * Mathf.PI * 2f;
                Vector3[] lead = new Vector3[3];
                Vector3[] trail = new Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    float t = frac[k];
                    float r = Mathf.Lerp(rHub, rTip, t);
                    // 扭转：叶根前缘转得多（迎角大），叶尖转得少
                    float camber = Mathf.Lerp(0.40f, 0.14f, t) * chord / Mathf.Max(r, 0.05f);
                    float sweep = chord * (0.08f + 0.40f * t);   // 前缘后掠
                    lead[k] = new Vector3(r * Mathf.Cos(a + camber), yLead - sweep, r * Mathf.Sin(a + camber));
                    trail[k] = new Vector3(r * Mathf.Cos(a - camber * 0.55f),
                                           yLead - sweep - chord * (1f - 0.16f * t),
                                           r * Mathf.Sin(a - camber * 0.55f));
                }
                for (int k = 0; k < 2; k++)
                {
                    Vector3 n = new Vector3(Mathf.Cos(a) * 0.25f, 1f, Mathf.Sin(a) * 0.25f).normalized;
                    float r0 = Mathf.Lerp(rHub, rTip, frac[k]);
                    float r1 = Mathf.Lerp(rHub, rTip, frac[k + 1]);
                    float u0 = a * r0 / UvWorldSize;
                    float u1 = a * r1 / UvWorldSize;
                    acc.AddQuad(lead[k], lead[k + 1], trail[k + 1], trail[k],
                                n, n, n, n,
                                new Vector2(u0, 0f), new Vector2(u1, 0f),
                                new Vector2(u1, chord / UvWorldSize),
                                new Vector2(u0, chord / UvWorldSize), SubCold, flip);
                }
            }
        }

        // ---------- 燃烧室外部件 ----------

        /// <summary>燃油总管：燃烧室外面一圈凸环，真机的燃油从这里分到各个喷嘴。</summary>
        private static Profile FuelManifoldProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float y = Mathf.Lerp(m.YCoreStart, m.YAb, 0.545f);
            float r = m.RCore * BurnerShellFactor(d);
            float h = m.L * 0.013f;
            p.Add(y + h, r * 0.999f);
            p.Add(y + h * 0.45f, r * 1.028f);
            p.Add(y - h * 0.45f, r * 1.028f);
            p.Add(y - h, r * 0.999f);
            return p;
        }

        /// <summary>
        /// 燃油喷嘴支管：环式 8 根，罐式按罐数取 4~18 根。
        /// 只画凸台（两片交叉四边形），不画内部油路——那些在机匣里看不见。
        /// </summary>
        private static void AddFuelNozzles(MeshAcc acc, Dims m, EngineDesignData d, bool flip)
        {
            int n = BurnerCans(d);
            if (n <= 0) n = 8;
            n = Mathf.Clamp(n, 4, 18);
            float y = Mathf.Lerp(m.YCoreStart, m.YAb, 0.545f);
            float r = m.RCore * BurnerShellFactor(d) * 1.028f;
            float len = m.L * 0.020f;
            float half = m.L * 0.006f;

            for (int i = 0; i < n; i++)
            {
                float a = (i + 0.5f) / n * Mathf.PI * 2f;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 tang = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));
                Vector3 p0 = new Vector3(radial.x * r, y, radial.z * r);
                Vector3 p1 = new Vector3(radial.x * (r + len), y, radial.z * (r + len));
                Vector3 nrm = radial;

                acc.AddQuad(p0 - tang * half, p0 + tang * half, p1 + tang * half, p1 - tang * half,
                            nrm, nrm, nrm, nrm,
                            Vector2.zero, new Vector2(half * 2f / UvWorldSize, 0f),
                            new Vector2(half * 2f / UvWorldSize, len / UvWorldSize),
                            new Vector2(0f, len / UvWorldSize), SubCold, flip);
                Vector3 up = Vector3.up * half;
                acc.AddQuad(p0 + up, p0 - up, p1 - up, p1 + up,
                            Vector3.up, Vector3.up, Vector3.up, Vector3.up,
                            Vector2.zero, new Vector2(half * 2f / UvWorldSize, 0f),
                            new Vector2(half * 2f / UvWorldSize, len / UvWorldSize),
                            new Vector2(0f, len / UvWorldSize), SubCold, flip);
            }
        }

        /// <summary>外涵出口环（只有高涵道才加）：外圈写到内圈，轴向切向朝后，法线朝后。</summary>
        private static Profile BypassDuctRing(Dims m)
        {
            Profile p = new Profile();
            p.Add(m.YBypass, m.RBypass * 0.985f);
            p.Add(m.YBypass, m.RCore * 1.02f);
            return p;
        }
        private static Profile NacelleBandProfile(Dims m)
        {
            Profile p = new Profile();
            float y = Mathf.Lerp(m.YIn, m.HasFan ? m.YFan : m.YOut, 0.62f);
            float r = m.HighBypass ? m.RBypass * 1.02f : (m.HasFan ? m.RFan * 1.03f : m.RCore * 1.08f);
            float h = m.L * 0.010f;
            // 卡箍带宽 + 中间一道凸筋：以前是个光滑鼓包，跟短舱的弧度连在一起看不出来是箍。
            // 现在有 0.016R 的台阶落差，掠射角下能看见一条硬边，材质又和蒙皮不同，就分得开了。
            p.Add(y + h, r * 0.995f);
            p.Add(y + h * 0.74f, r * 1.010f);
            p.Add(y + h * 0.30f, r * 1.010f);
            p.Add(y + h * 0.20f, r * 1.028f);        // 凸筋
            p.Add(y - h * 0.20f, r * 1.028f);
            p.Add(y - h * 0.30f, r * 1.010f);
            p.Add(y - h * 0.74f, r * 1.010f);
            p.Add(y - h, r * 0.995f);
            return p;
        }

        /// <summary>核心机机匣：从风扇后到涡轮出口。</summary>
        /// <summary>机匣上"冷变热"的站位：燃烧室起点。再往后的机匣挨着火焰筒和涡轮，会烧出回火色。</summary>
        private static float CoreSplitY(Dims m)
        {
            return Mathf.Lerp(m.YCoreStart, m.YAb, 0.60f);
        }

        /// <summary>
        /// 把一个回转剖面在某站位切成两段。
        ///
        /// 为什么要切：贴图是分冷/热/内壁三套的，以前整台核心机都算冷端，
        /// 于是涡轮外面的那截机匣跟风扇舱一个颜色——真机那里早就烧成蓝紫色了。
        /// 切在燃烧室起点（0.60），后半段走热端贴图。
        ///
        /// 两段共用同一个边界点，接缝处半径一致；除了盖面限制（只留外端），没有别的特殊处理。
        /// </summary>
        private static void SplitProfile(Profile src, float y, out Profile front, out Profile rear)
        {
            front = new Profile();
            rear = new Profile();
            if (src == null || src.Points.Count < 2) { front = src; rear = null; return; }

            // 站位的 y 在本工程里是**从前往后递减**的（YIn 大、YOut 小），
            // 所以不能写 `pt.x <= y` 这种带方向的判断——第一次就是这么写的，
            // 第一点就判"越过分界"，去取 Points[-1]，自检里炸成 ArgumentOutOfRange。
            // 改成只问"这一点和上一点在分界的同一侧吗"。
            bool put = false;
            for (int i = 0; i < src.Points.Count; i++)
            {
                Vector2 pt = src.Points[i];
                if (put) { rear.Add(pt.x, pt.y); continue; }

                front.Add(pt.x, pt.y);
                if (i == 0) continue;

                Vector2 prev = src.Points[i - 1];
                bool prevAhead = prev.x > y;
                bool curAhead = pt.x > y;
                if (prevAhead == curAhead) continue;   // 同侧

                float t = Mathf.Approximately(pt.x, prev.x) ? 0f : (y - prev.x) / (pt.x - prev.x);
                float ry = Mathf.Lerp(prev.y, pt.y, t);
                front.Add(y, ry);
                rear.Add(y, ry);
                rear.Add(pt.x, pt.y);
                put = true;
            }
            if (!put || front.Points.Count < 2 || rear.Points.Count < 2) { front = src; rear = null; return; }
            front.CapStart = src.CapStart;
            front.CapEnd = false;
            rear.CapStart = false;
            rear.CapEnd = src.CapEnd;
        }

        private static Profile CoreProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float rStart = m.HasFan ? m.RCore * 0.96f : m.RIn * 0.92f;
            p.Add(m.YCoreStart, rStart);
            p.Add(m.YCoreStart - m.L * 0.05f, m.RCore);
            // 压气机段略微收缩（真实机匣是前粗后细）
            float yComp = Mathf.Lerp(m.YCoreStart, m.YAb, 0.45f);
            p.Add(yComp, m.RCore * 0.97f);
            // 燃烧室段：罐式要多包一圈筒体（真机 J79 有 10 个单罐），环形最瘦
            float yBurn = Mathf.Lerp(m.YCoreStart, m.YAb, 0.60f);
            p.Add(yBurn, m.RCore * BurnerShellFactor(d));
            float yTurb = Mathf.Lerp(m.YCoreStart, m.YAb, 0.80f);
            p.Add(yTurb, m.RCore * 1.01f);
            p.Add(m.YAb, m.RCore * (m.HasAb ? 1.06f : 0.99f));
            // 没有加力段时，机匣自己一路收到喷管；有加力时交给 AbDuctProfile 接下去
            if (!m.HasAb) p.Add(m.YOut + m.L * 0.06f, m.RNoz);
            return p;
        }

        /// <summary>加力筒体的半径（比核心机粗一圈：里面有筒衬 + 火焰稳定器）。</summary>
        private static float AbRadius(Dims m, EngineDesignData d)
        {
            if (d == null || d.Afterburner == null) return m.RCore * 1.12f;
            switch (d.Afterburner.Kind)
            {
                case AfterburnerKind.Ring: return m.RCore * 1.20f;      // 径向环：筒子最粗
                case AfterburnerKind.SprayRing: return m.RCore * 1.14f;
                default: return m.RCore * 1.12f;
            }
        }

        /// <summary>
        /// 加力段筒体：涡轮出口 → 喷管起点。
        ///
        /// 真机的加力段是一整节：外筒 + 隔热筒衬 + 火焰稳定器（V 形环或径向喷油环），
        /// 燃气在这里二次燃烧，然后才进喷管。我们的模型以前把它压缩成"核心机后段粗 12%"，
        /// 于是排气锥一路戳到喷口上——玩家从后面看到一根锥子插在喷口里，确实不像现实。
        /// </summary>
        private static Profile AbDuctProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float r = AbRadius(m, d);
            p.Add(m.YAb, m.RCore * 1.06f);
            p.Add(m.YAb - m.AbLen * 0.16f, r);
            p.Add(m.YNoz + m.AbLen * 0.12f, r * 1.01f);
            p.Add(m.YNoz, m.RNoz * 1.05f);
            return p;
        }

        /// <summary>
        /// 火焰稳定器：加力段里 2~3 圈比流道略小的薄环，从喷口往里看能看见。
        /// 真机是 V 形槽环（J79 是环形稳定器 + 喷油环），不是实心的。
        /// </summary>
        private static void AddAbFlameHolders(List<Profile> into, Dims m, EngineDesignData d)
        {
            if (d == null || !m.HasAb || m.AbLen <= 0f) return;
            float r = AbRadius(m, d) * 0.80f;
            float half = m.AbLen * 0.030f;
            for (int i = 0; i < 3; i++)
            {
                float y = m.YAb - m.AbLen * (0.26f + 0.16f * i);
                Profile p = new Profile();
                p.Add(y + half, r * 0.94f);
                p.Add(y + half * 0.5f, r);
                p.Add(y - half * 0.5f, r);
                p.Add(y - half, r * 0.94f);
                into.Add(p);
            }
        }

        /// <summary>
        /// 燃烧室让机匣粗多少。罐式要一圈独立的火焰筒，罐环介于中间，
        /// 环形只有一个通道——真机拿 J79（罐式）和 J85（环形）比外径，差别一眼可见。
        /// </summary>
        public static float BurnerShellFactor(EngineDesignData d)
        {
            if (d == null || d.Burner == null) return 1.0f;
            switch (d.Burner.Kind)
            {
                case BurnerKind.Can: return 1.13f;
                case BurnerKind.Cannular: return 1.08f;
                case BurnerKind.ShortAnnular: return 0.97f;
                default: return 1.00f;
            }
        }

        /// <summary>
        /// 喷口外套环：机匣收向喷管那一圈外翻的唇。
        ///
        /// 参考原版 J-404"黑豹"的尾巴：喷管不是直接从机匣上"长出来"的，
        /// 中间有一圈明显的翻边，花瓣/作动筒都从这个环里伸出去。
        /// 没有它，机匣到喷管是一段没有交代的收缩面，玩家看到的"穿模"
        /// 有很大一部分其实是这里缺了一圈边界。
        /// </summary>
        private static Profile NozzleShroudProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float rRoot = m.HasAb ? m.RNoz * 1.05f : m.RCore * 1.00f;
            float yStart = m.YNoz;
            p.Add(yStart + m.L * 0.030f, rRoot * 1.005f);
            p.Add(yStart + m.L * 0.012f, rRoot * 1.055f);
            p.Add(yStart - m.L * 0.004f, rRoot * 1.085f);   // 外翻唇
            p.Add(yStart - m.L * 0.010f, rRoot * 1.075f);   // 唇口厚度
            p.Add(yStart - m.L * 0.002f, rRoot * 1.030f);   // 折回来压在机匣上
            return p;
        }

        /// <summary>尾喷管：收敛锥 + 喷口外翻唇边；收扩喷管会先缩到喉道再扩出去。</summary>
        private static Profile NozzleProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float yStart = m.YNoz;
            float rThroat = m.RNoz * 0.94f;
            float rRoot = m.HasAb ? m.RNoz * 1.05f : m.RCore * 1.00f;
            p.Add(yStart, rRoot);
            p.Add(yStart - m.L * 0.001f, rRoot * 0.995f);

            if (d.Nozzle == NozzleKind.ConvergingDiverging || d.Nozzle == NozzleKind.Variable)
            {
                p.Add(Mathf.Lerp(yStart, m.YOut, 0.55f), rThroat);
                float rExit = NozzleExitR(m, d);
                p.Add(m.YOut + m.L * 0.01f, rExit / 1.01f);
                p.Add(m.YOut, rExit);
            }
            else
            {
                p.Add(m.YOut + m.L * 0.01f, rThroat);
                p.Add(m.YOut, rThroat * 0.99f);
            }
            return p;
        }

        /// <summary>喷口出口半径（外壁最后一点）。尾焰、内壁、花瓣都用它，别各算各的。</summary>
        private static float NozzleExitR(Dims m, EngineDesignData d)
        {
            float rThroat = m.RNoz * 0.94f;
            if (d.Nozzle == NozzleKind.ConvergingDiverging) return rThroat * 1.22f;
            if (d.Nozzle == NozzleKind.Variable) return rThroat * 1.02f;
            return rThroat * 0.99f;
        }

        /// <summary>
        /// 喷管内壁：从唇口往里收，接到排气锥根部。
        ///
        /// 以前只有外壁一层壳，从正后方看进去是**空的**——能看到对面的内表面，
        /// 这就是"转视角一半面片消失"被修好之后露出来的第二个问题：
        /// 玩家在机库里会从后面看发动机，那里必须有一条真正的内通道。
        /// </summary>
        private static Profile NozzleInnerProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float rExit = NozzleExitR(m, d);
            // 内通道起点半径：有加力时它得比稳焰环大，否则环会穿进内壁里去
            float rRoot = m.HasAb
                ? Mathf.Min(AbRadius(m, d) * 0.92f, m.RNoz * 1.02f)
                : m.RCore * 0.56f;
            float yBack = m.YAb;                     // 内通道的"底"：加力机封在火焰稳定器前
            // 剖面仍按"从前往后"写（轴向递减），inward=true 再把法线与绕序一起翻过来
            //
            // 头两点必须同轴向位置：这是封底的一圈盘面。没有它，内通道就是一节两头通
            // 的管子——从正后方看进去能直接看到前面的地形，"喷口透明"就是这么来的。
            // 真机那儿是涡轮后机匣/加力筒的实心面，不是一个洞。
            p.Add(yBack, 0.012f);
            p.Add(yBack, rRoot * 0.96f);
            p.Add(m.YNoz, rRoot);
            p.Add(m.YNoz - m.L * 0.02f, Mathf.Lerp(rRoot, rExit, 0.35f));
            p.Add(m.YOut + m.L * 0.03f, Mathf.Lerp(rRoot, rExit, 0.78f));
            p.Add(m.YOut, rExit * 0.985f);
            return p;
        }

        /// <summary>
        /// 涡轮叶环：给每一级做一圈箍在机匣外的薄环。
        ///
        /// 涡轮级数以前只影响"喷口半径松一点"，外形上完全看不出来。
        /// 真机数级数最直观：高压涡轮一级两级的机匣很短，低压涡轮三四级的机匣一段一段往下排。
        /// 高压涡轮贴着燃烧室（粗），低压涡轮往后越走越粗（流道面积要放大）。
        /// </summary>
        private static void AddTurbineRings(List<Profile> into, Dims m, EngineDesignData d)
        {
            if (d == null) return;
            if (d.Hpt != null && d.Hpt.Stages > 0)
                AddTurbineRow(into, m, Mathf.Lerp(m.YCoreStart, m.YAb, 0.74f), d.Hpt, 1.045f, 0.019f);
            if (m.HasIpt && d.Ipt != null && d.Ipt.Stages > 0)
                AddTurbineRow(into, m, Mathf.Lerp(m.YCoreStart, m.YAb, 0.84f), d.Ipt, 1.065f, 0.017f);
            if (d.Lpt != null && d.Lpt.Stages > 0)
                AddTurbineRow(into, m, Mathf.Lerp(m.YCoreStart, m.YAb, 0.93f), d.Lpt, 1.095f, 0.021f);
        }

        private static void AddTurbineRow(List<Profile> into, Dims m, float yCenter, TurbineSpec spec,
                                          float bump, float half)
        {
            int n = Mathf.Clamp(spec.Stages, 1, 4);
            float pitch = half * 2.35f;
            float y0 = yCenter + pitch * (n - 1) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float y = y0 - pitch * i;
                // 逐级直径：玩家填了就以他的为准（相对部件缺省直径的比值），
                // 没填时比值恒为 1，与上一版逐位相同。
                float ratio = spec.HasStageEdit()
                    ? (float)(spec.TipOf(i) / Math.Max(1e-6, spec.TipDiameter)) : 1f;
                ratio = Mathf.Clamp(ratio, 0.70f, 1.35f);
                float rBase = m.RCore * 0.99f;
                float rTop = m.RCore * bump * (n > 1 ? 1f : 1.02f) * ratio;
                Profile p = new Profile();
                p.Add(y + half, rBase);
                p.Add(y + half * 0.45f, rTop);
                p.Add(y - half * 0.45f, rTop);
                p.Add(y - half, rBase);
                into.Add(p);
            }
        }

        // 风扇盘（原来的"从轮毂到叶尖的环面"）已删除：
        // 那张面正好盖在叶片正前方，从进气口看进去就是一个实心圆盘，
        // 等于给整排叶片扣了个罩子。现在前面只有整流罩（SpinnerProfile）+ 叶片本身。

        /// <summary>整流罩：风扇前面的锥。</summary>
        private static Profile SpinnerProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            float rHub = m.RFan * (float)Mathf.Clamp((float)d.Fan.HubTipRatio, 0.2f, 0.75f);
            p.Add(m.YFan + m.L * 0.075f, 0.005f);
            p.Add(m.YFan + m.L * 0.04f, rHub * 0.55f);
            p.Add(m.YFan + m.L * 0.004f, rHub);
            p.CapEnd = false;
            return p;
        }

        /// <summary>
        /// 排气内锥。从内通道的底一直伸到出口稍后，尖端露出喷口一点点——
        /// 真机（尤其带加力的）从后面能看见那个锥尖，这也是"不是个空管子"的第二个证据。
        /// </summary>
        private static Profile TailConeProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            if (m.HasAb)
            {
                // 有加力段：锥体在加力段之前就收完，喷口里看到的是筒衬和火焰稳定器。
                // （玩家原话："喷口处有个锥体这不符合现实"——真机加力机的锥体也确实
                //   止于涡轮后机匣，不会伸进加力筒，更不会露在出口上。）
                p.Add(m.YAb + m.AbLen * 0.30f, m.RCore * 0.58f);
                p.Add(m.YAb + m.AbLen * 0.10f, m.RCore * 0.40f);
                p.Add(m.YAb, m.RCore * 0.26f);
                // 尖端正好停在加力段起点：它得把内通道封底那圈小孔堵上（半径 0.012），
                // 但不能往后多伸一公分——多伸就又是"喷口里插着一根锥子"。
                p.Add(m.YAb, 0.02f);
                return p;
            }
            p.Add(m.YOut + m.L * 0.21f, m.RCore * 0.54f);
            p.Add(m.YOut + m.L * 0.12f, m.RCore * 0.40f);
            p.Add(m.YOut, m.RCore * 0.13f);
            p.Add(m.YOut - m.L * 0.018f, 0.012f);
            return p;
        }

        // ---------- 回转与合并 ----------

        private sealed class MeshAcc
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> Uv = new List<Vector2>();
            /// <summary>三套三角：0 冷端、1 热端、2 喷管内壁。分开是为了让它们各用一张贴图。</summary>
            public readonly List<int>[] Subs =
            {
                new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>()
            };

            /// <summary>
            /// 绕零件的 Y 轴回转。剖面点 (y, r)：y 是轴向位置，r 是半径。
            /// 顶点 = (r·cosθ, y, r·sinθ)；法线取剖面切线的垂直方向再绕轴展开，
            /// 这样收扩喷管那种大曲率处的着色才不会翻。
            /// </summary>
            /// <param name="inward">
            /// true = 法线朝轴心（喷管内壁）。内壁和外壁是同一条剖面的两面，
            /// 不能靠"把外壁也画一遍"糊过去：那样从喷口看进去还是空的。
            /// </param>
            /// <param name="flip">
            /// true = 整体翻转绕序。给对称模式（镜像零件）用：镜像变换的行列式是负的，
            /// 投影后三角形绕序会被翻过来，Unity 就按背面剔掉了——表现是"对称出来的那台看不见"。
            /// </param>
            public void Revolve(Profile p, int segments, int submesh = SubCold, bool inward = false, bool flip = false)
            {
                int n = p.Points.Count;
                if (n < 2) return;
                int start = V.Count;
                List<int> T = Subs[submesh];
                // 法线朝内 ⇔ 绕序反着来；镜像零件同理。两者叠加等于不翻。
                bool rev = inward ^ flip;

                // 弧长参数化 UV.v，长段上的贴图才不会被拉花
                float[] arc = new float[n];
                for (int i = 1; i < n; i++) arc[i] = arc[i - 1] + Vector2.Distance(p.Points[i - 1], p.Points[i]);

                // 周向用平均半径算周长，贴图密度才与真实尺寸一致
                float rSum = 0f;
                for (int i = 0; i < n; i++) rSum += p.Points[i].y;
                float circum = 2f * Mathf.PI * Mathf.Max(rSum / n, 0.01f);

                // 2D 剖面法线（切线旋转 90°），朝外为正
                Vector2[] nrm = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    Vector2 t;
                    if (i == 0) t = p.Points[1] - p.Points[0];
                    else if (i == n - 1) t = p.Points[n - 1] - p.Points[n - 2];
                    else t = p.Points[i + 1] - p.Points[i - 1];
                    // 剖面 (y, r)：切线 (dy, dr)，外侧法线 = (dr, -dy) 归一化。
                    // 注意这个 2D 法线是 (轴向分量, 径向分量)——绕轴展开时径向要走 ca/sa，
                    // 轴向直接当 Y。接反了整台机器的法线会变成"顺着轴线指"，光照平得像块板。
                    Vector2 nn = new Vector2(t.y, -t.x);
                    nrm[i] = nn.sqrMagnitude > 1e-8f ? nn.normalized : new Vector2(0f, 1f);
                    if (inward) nrm[i] = -nrm[i];
                }

                for (int i = 0; i < n; i++)
                {
                    Vector2 pt = p.Points[i];
                    float r = pt.y;                 // 注意：Profile.Add(y, r) → Vector2(y, r)
                    for (int s = 0; s <= segments; s++)
                    {
                        float a = s / (float)segments * Mathf.PI * 2f;
                        float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        V.Add(new Vector3(r * ca, pt.x, r * sa));
                        Uv.Add(new Vector2(s / (float)segments * (circum / UvWorldSize), arc[i] / UvWorldSize));
                        // nrm.x 是轴向分量、nrm.y 是径向分量（上面那行注释），别接反
                        N.Add(new Vector3(nrm[i].y * ca, nrm[i].x, nrm[i].y * sa));
                    }
                }

                for (int i = 0; i < n - 1; i++)
                    for (int s = 0; s < segments; s++)
                    {
                        int a0 = start + i * (segments + 1) + s;
                        int a1 = a0 + 1;
                        int b0 = a0 + (segments + 1);
                        int b1 = b0 + 1;
                        // 绕序必须与法线同向（Unity 正面 = 顺时针）。
                        // 剖面是从前往后走的，轴向 y 递减；用 (a0,b0,a1) 那种顺序算出来的
                        // 几何法线指向轴心，整台机器就成了内翻的壳——从外面看是透明的，
                        // 只能看见对面内壁。这正是"一半面片消失、转视角换另一半"的原因。
                        if (!rev)
                        {
                            T.Add(a0); T.Add(a1); T.Add(b0);
                            T.Add(a1); T.Add(b1); T.Add(b0);
                        }
                        else
                        {
                            // 每个三角按反序写一遍就是反面朝上
                            T.Add(a0); T.Add(b0); T.Add(a1);
                            T.Add(a1); T.Add(b0); T.Add(b1);
                        }
                    }
            }

            /// <summary>
            /// 加一片四边形（花瓣式喷口用）。绕序按"正面朝外"给，传进来的四个角
            /// 要按顺时针排列（从外面看）。
            /// </summary>
            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                                Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                                Vector2 uva, Vector2 uvb, Vector2 uvc, Vector2 uvd,
                                int submesh, bool flip = false)
            {
                int s = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d);
                N.Add(na); N.Add(nb); N.Add(nc); N.Add(nd);
                Uv.Add(uva); Uv.Add(uvb); Uv.Add(uvc); Uv.Add(uvd);
                List<int> T = Subs[submesh];
                if (!flip)
                {
                    T.Add(s); T.Add(s + 1); T.Add(s + 2);
                    T.Add(s); T.Add(s + 2); T.Add(s + 3);
                }
                else
                {
                    T.Add(s); T.Add(s + 2); T.Add(s + 1);
                    T.Add(s); T.Add(s + 3); T.Add(s + 2);
                }
            }

            public Mesh ToMesh(string name)
            {
                Mesh m = new Mesh();
                m.name = name;

                // 绕序对账：凡是几何法线与顶点法线反向的三角，交换两个顶点把它掰正。
                //
                // 为什么要在出口处统一做一次，而不是指望每个生成器都写对：
                // 回转体的绕序方向取决于"剖面是从前往后走还是从后往前走"，四边形片
                // 又另外有一套手推的角序。这两套我一共写错过三次（816 个透明面片、
                // 402 个反法线），每次症状都只是"看着有点暗"或者"半边没了"。
                // 让出口这一道按几何自己说话，就不必再靠人记住每个生成器的手性。
                for (int s = 0; s < Subs.Length; s++)
                {
                    List<int> tris = Subs[s];
                    for (int i = 0; i + 2 < tris.Count; i += 3)
                    {
                        int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                        Vector3 g = Vector3.Cross(V[i1] - V[i0], V[i2] - V[i0]);
                        Vector3 sm = N[i0] + N[i1] + N[i2];
                        if (g.sqrMagnitude < 1e-12f || sm.sqrMagnitude < 1e-12f) continue;
                        if (Vector3.Dot(g, sm) < 0f)
                        {
                            tris[i + 1] = i2;
                            tris[i + 2] = i1;
                            WindingFixes++;
                        }
                    }
                }

                // 双面：每个子网格再挂一遍反向副本（顶点复制、法线取反）。
                //
                // 为什么宁可多一倍三角：Unity 对"负缩放变换"（对称件的镜像副本）到底
                // 会不会自动翻绕序，这件事没有可靠文档，而我在这上面已经让玩家看到过
                // 两次"面片透明/里外翻"。花瓣本来就是单层薄片，单面永远有一侧看不见。
                // 双面之后，无论镜像件怎么变换、无论从哪边看，都不会再出现透底。
                // 代价：顶点与三角各翻一倍（3 千 → 6 千），对这个尺寸的零件无关紧要。
                int vBase = V.Count;
                for (int i = 0; i < vBase; i++)
                {
                    V.Add(V[i]);
                    N.Add(-N[i]);
                    Uv.Add(Uv[i]);
                }
                for (int s = 0; s < Subs.Length; s++)
                {
                    List<int> tris = Subs[s];
                    int cnt = tris.Count;
                    for (int i = 0; i < cnt; i += 3)
                    {
                        tris.Add(tris[i] + vBase);
                        tris.Add(tris[i + 2] + vBase);
                        tris.Add(tris[i + 1] + vBase);
                    }
                }

                m.SetVertices(V);
                m.SetNormals(N);
                m.SetUVs(0, Uv);
                // 槽位顺序必须与 PickMaterials 返回的材质数组一一对应（槽 0 冷端 … 槽 4 唇口）。
                // 末尾空槽直接不发：子网格数与材质数不一致在 Unity 里不报错，只是静默少画一块，
                // 而这种"少画一块"在机库里看就是某个部件神秘失踪——所以宁可少发槽，也不留空槽错位。
                int subs = Subs.Length;
                while (subs > 1 && Subs[subs - 1].Count == 0) subs--;
                m.subMeshCount = subs;
                for (int s = 0; s < subs; s++) m.SetTriangles(Subs[s], s);
                // 不要调 RecalculateNormals：那会把剖面拐角处的法线按面片平均掉，
                // 收扩喷管的大曲率就糊了。法线是我们自己按剖面切线算好的（永远朝外）。
                // 法线贴图要靠切线空间，没有切线只能用 UV 导数硬算，边缘会发脏
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        // ---------- 对外 ----------

        /// <summary>分部件生成，供设置页做"先分部件、再合并"的检视。</summary>
        /// <summary>
        /// 离心压气机是"盘"，轴流是"鼓"。同一个核心机剖面下，离心级会鼓出一圈——
        /// 这不是装饰：真机的离心叶轮直径就是比同级轴流大，玩家一眼能看出形式差别。
        /// </summary>
        private static void AddCompressorDisks(List<Profile> into, Dims m, EngineDesignData d)
        {
            if (d == null) return;
            int lpc = d.Lpc != null && d.Lpc.Kind == CompressorKind.Centrifugal ? d.Lpc.Stages : 0;
            int hpc = d.Hpc != null && d.Hpc.Kind == CompressorKind.Centrifugal ? d.Hpc.Stages : 0;
            if (lpc <= 0 && hpc <= 0) return;
            if (lpc > 0) AddDiskRow(into, m, Mathf.Lerp(m.YCoreStart, m.YOut, 0.18f), d.Lpc);
            if (hpc > 0) AddDiskRow(into, m, Mathf.Lerp(m.YCoreStart, m.YOut, 0.34f), d.Hpc);
        }

        private static void AddDiskRow(List<Profile> into, Dims m, float yCenter, CompressorSpec spec)
        {
            int n = Mathf.Clamp(spec.Stages, 1, 4);
            float half = m.L * 0.026f;
            float pitch = half * 2.4f;
            float y0 = yCenter + pitch * (n - 1) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float y = y0 - pitch * i;
                float ratio = spec.HasStageEdit()
                    ? (float)(spec.TipOf(i) / Math.Max(1e-6, spec.TipDiameter)) : 1f;
                ratio = Mathf.Clamp(ratio, 0.70f, 1.35f);
                float r0 = m.RCore * 0.99f;
                float r1 = m.RCore * (n > 1 ? 1.13f : 1.16f) * ratio;
                Profile p = new Profile();
                p.Add(y + half, r0);
                p.Add(y + half * 0.55f, r1);
                p.Add(y - half * 0.55f, r1);
                p.Add(y - half, r0);
                into.Add(p);
            }
        }

        public static List<Piece> BuildComponents(EngineDesignData d, bool flip = false)
        {
            Dims m = Measure(d);
            List<Piece> list = new List<Piece>();

            list.Add(Single("短舱", NacelleProfile(m), SubCold, false, flip));
            // 风扇盘撤了：它从轮毂一直盖到叶尖，正对进气口就是一块实心圆盘。
            if (m.HasFan) list.Add(Single("整流罩", SpinnerProfile(m, d), SubCold, false, flip));
            {
                Profile coreF, coreR;
                SplitProfile(CoreProfile(m, d), CoreSplitY(m), out coreF, out coreR);
                list.Add(Single("核心机", coreF, SubCold, false, flip));
                if (coreR != null) list.Add(Single("核心机后段", coreR, SubHot, false, flip));
                list.Add(Single("机匣对接箍", CasingJointProfile(m, d), SubCasing, false, flip));
            }
            list.Add(Single("机匣箍", NacelleBandProfile(m), SubCasing, false, flip));
            list.Add(Single("进气唇口", IntakeLipProfile(m, d), SubLip, false, flip));
            // 中心锥/斜板：锥体与斜板才有，独立成件（玩家拆开看能看到它）
            if (IntakeCenterBodyProfile(m, d).Points.Count >= 2)
                list.Add(Single("进气中心锥", IntakeCenterBodyProfile(m, d), SubHot, false, flip));
            // 气道内壁撤掉了：有叶片之后，那层内壁挡在进气口前面，等于给风扇盖个罩子。
            // 真机从进气口看进去看到的就是叶片本身，不是一圈管子。
            if (m.HasFan) list.Add(SingleQuads("风扇叶片", delegate (MeshAcc a) { AddFanBlades(a, m, d, flip); }, SubCold));
            // 外涵出口导叶（OGV）也撤了：玩家说的是"发动机中部叶片不要"，
            // 那圈叶片在短舱和核心机之间的缝里，远看就是一排多余的板子。
            list.Add(Single("燃油总管", FuelManifoldProfile(m, d), SubCold, false, flip));
            list.Add(SingleQuads("燃油喷嘴", delegate (MeshAcc a) { AddFuelNozzles(a, m, d, flip); }, SubCold));
            List<Profile> disks = new List<Profile>();
            AddCompressorDisks(disks, m, d);
            foreach (Profile dp in disks) list.Add(Single("离心盘", dp, SubCold, false, flip));
            List<Profile> turb = new List<Profile>();
            AddTurbineRings(turb, m, d);
            foreach (Profile tp in turb) list.Add(Single("涡轮", tp, SubHot, false, flip));
            // 加力段：独立筒体 + 筒里的火焰稳定器（只在装了加力时存在）
            if (m.HasAb && m.AbLen > 0f)
            {
                list.Add(Single("加力筒体", AbDuctProfile(m, d), SubHot, false, flip));
                List<Profile> holders = new List<Profile>();
                AddAbFlameHolders(holders, m, d);
                foreach (Profile hp in holders) list.Add(Single("稳焰环", hp, SubHot, false, flip));
            }
            list.Add(Single("喷口外套", NozzleShroudProfile(m, d), SubHot, false, flip));
            list.Add(Single("尾喷管", NozzleProfile(m, d), SubHot, false, flip));
            list.Add(Single("喷管内壁", NozzleInnerProfile(m, d), SubInner, true, flip));
            list.Add(Single("排气锥", TailConeProfile(m, d), SubHot, false, flip));
            if (m.HighBypass) list.Add(Single("外涵出口", BypassDuctRing(m), SubCold, false, flip));
            // 细节件单独成件：玩家拆开看的时候，"叶片""法兰""附件"各是一坨，而不是糊在核心机上
            List<Profile> flanges = DetailFlangeProfiles(m, d);
            if (flanges.Count > 0) { foreach (Profile fp in flanges) list.Add(Single("机匣法兰", fp, SubCasing, false, flip)); }
            if (JetForge.Core.DetailSpec.RotorBlades(d.Detail) > 0
                || JetForge.Core.DetailSpec.TurbineBlades(d.Detail) > 0)
            {
                list.Add(SingleQuads("叶片", delegate (MeshAcc a) { AddBladeDetail(a, m, d, flip); }, SubCold));
            }
            if (JetForge.Core.DetailSpec.Accessories(d.Detail))
            {
                list.Add(SingleQuads("附件", delegate (MeshAcc a) { AddAccessoryDetail(a, m, d, flip); }, SubCold));
            }
            if (JetForge.Core.DetailSpec.Igniters(d.Detail))
            {
                list.Add(SingleQuads("点火器", delegate (MeshAcc a) { AddIgniterDetail(a, m, d, flip); }, SubHot));
            }
            if (ActuatorCount(d) > 0)
            {
                list.Add(SingleQuads("喷口作动筒", delegate (MeshAcc a) { AddNozzleActuators(a, m, d, flip); }, SubHot));
            }
            return list;
        }

        private static Piece Single(string name, Profile p, int submesh = SubCold, bool inward = false, bool flip = false)
        {
            MeshAcc acc = new MeshAcc();
            acc.Revolve(p, Segments, submesh, inward, flip);
            return new Piece { Name = name, Mesh = acc.ToMesh("JF_" + name) };
        }

        /// <summary>不是回转体的部件（叶片、导叶、喷嘴支管）：交给调用方往累加器里塞四边形。</summary>
        private static Piece SingleQuads(string name, Action<MeshAcc> fill, int submesh = SubCold)
        {
            MeshAcc acc = new MeshAcc();
            fill(acc);
            return new Piece { Name = name, Mesh = acc.ToMesh("JF_" + name) };
        }

        /// <summary>
        /// 细部清单，供自检。带每个部件的三角数——"某个部件是空的"这种错
        /// 只有把数字打出来才看得见（空网格不报错，只是看不见）。
        /// </summary>
        public static string DescribeDetails(EngineDesignData d)
        {
            if (d == null) return "细部：没有设计";
            TakeWindingFixes();
            List<Piece> ps = BuildComponents(d);
            Dims m = Measure(d);
            StringBuilder sb = new StringBuilder();
            int tris = 0;
            for (int i = 0; i < ps.Count; i++)
            {
                int t = ps[i].Mesh != null ? ps[i].Mesh.triangles.Length / 3 : 0;
                tris += t;
                if (i > 0) sb.Append(" / ");
                int rev = CountReversed(ps[i].Mesh);
                sb.Append(ps[i].Name).Append(" ").Append(t);
                if (rev > 0) sb.Append("(反").Append(rev).Append(")");
            }
            int blades = m.HasFan ? BladesOf(d) : 0;
            return string.Format("细部：分部件 {0} 个、三角 {1}（出口处掰正绕序 {2} 个）｜风扇叶片 {3} 片｜燃油喷嘴 {4} 根｜{5}",
                ps.Count, tris, TakeWindingFixes(), blades,
                (d.Burner != null && d.Burner.CanCount > 0 && BurnerShellFactor(d) > 1.05f)
                    ? Mathf.Clamp(d.Burner.CanCount, 4, 18) : 8,
                sb.ToString());
        }

        /// <summary>
        /// 尺寸比例体检：把"这台机器看着像不像真机"变成几个比值。
        ///
        /// 这些都是玩家一眼能看出别扭、但代码里没有任何一处会报错的东西：
        /// 整机细长得像根棍、核心机粗得像个球、加力段占掉半台机器、喷口比风扇还大。
        /// 参考区间来自真机（见文档 §66 的表），不是拍脑袋定的。
        /// </summary>
        public static string DescribeProportions(EngineDesignData d)
        {
            if (d == null) return "比例：没有设计";
            Dims m = Measure(d);
            // 参考口径取"拿尺子能量到的最大外径"，不是风扇直径——涡喷根本没风扇，
            // 拿核心机当参考会把 L/D 算出 6.8 这种数字，只不过是把"细"换了个说法。
            float dia = 2f * Mathf.Max(m.RIn, Mathf.Max(m.RFan, m.RCore));
            float ld = m.L / Mathf.Max(dia, 0.01f);
            float coreRatio = m.RCore / Mathf.Max(dia * 0.5f, 0.01f);
            float abFrac = m.L > 0f ? m.AbLen / m.L : 0f;
            float nozRatio = (m.RNoz * 2f) / Mathf.Max(dia, 0.01f);
            return string.Format("比例：整机 L/D {0:F2}｜最大外径 {1:F2} m｜核心机/外径 {2:F2}｜喷口/外径 {3:F2}｜加力段占长 {4:P0}｜叶片 {5} 片{6}",
                ld, dia, coreRatio, nozRatio, abFrac, BladesOf(d),
                d.Fan != null && d.Fan.BladeCount > 0 ? "(手动)" : "(自动)");
        }

        /// <summary>合并成一个整件网格。</summary>
        public static Mesh Build(EngineDesignData d, bool flip = false)
        {
            Dims m = Measure(d);
            List<List<Profile>> groups = new List<List<Profile>>();
            List<string> names = new List<string>();
            List<int> subs = new List<int>();

            AddGroup(groups, names, subs, "短舱", SubCold, NacelleProfile(m));
            AddGroup(groups, names, subs, "机匣箍", SubCasing, NacelleBandProfile(m));
            // 唇口留着，内壁撤了——有叶片之后内壁只会挡住叶片
            AddGroup(groups, names, subs, "进气唇口", SubLip, IntakeLipProfile(m, d));
            if (IntakeCenterBodyProfile(m, d).Points.Count >= 2)
                AddGroup(groups, names, subs, "进气中心锥", SubHot, IntakeCenterBodyProfile(m, d));
            if (m.HasFan)
            {
                AddGroup(groups, names, subs, "整流罩", SubCold, SpinnerProfile(m, d));
            }
            {
                Profile coreF, coreR;
                SplitProfile(CoreProfile(m, d), CoreSplitY(m), out coreF, out coreR);
                AddGroup(groups, names, subs, "核心机", SubCold, coreF);
                // 燃烧室与涡轮外面的机匣会烧出回火色，走热端贴图
                if (coreR != null) AddGroup(groups, names, subs, "核心机后段", SubHot, coreR);
                AddGroup(groups, names, subs, "机匣对接箍", SubCasing, CasingJointProfile(m, d));
            }
            // 每级之间一道箍（只有高档才有）：真机压气机机匣就是一级一段、靠法兰连起来
            List<Profile> flanges = DetailFlangeProfiles(m, d);
            if (flanges.Count > 0)
            {
                AddGroup(groups, names, subs, "机匣法兰", SubCasing, flanges.ToArray());
            }
            AddGroup(groups, names, subs, "燃油总管", SubCold, FuelManifoldProfile(m, d));
            List<Profile> disks = new List<Profile>();
            AddCompressorDisks(disks, m, d);
            if (disks.Count > 0)
            {
                List<Profile> dg = new List<Profile>(disks);
                AddGroup(groups, names, subs, "离心盘", SubCold, dg.ToArray());
            }
            // 涡轮段接着燃烧室往后，它自己也是热的：环箍用热端贴图
            List<Profile> turb = new List<Profile>();
            AddTurbineRings(turb, m, d);
            if (turb.Count > 0)
            {
                List<Profile> tg = new List<Profile>(turb);
                AddGroup(groups, names, subs, "涡轮", SubHot, tg.ToArray());
            }
            // 加力段：独立筒体 + 火焰稳定器。它比核心机粗一圈，也是热的
            if (m.HasAb && m.AbLen > 0f)
            {
                AddGroup(groups, names, subs, "加力筒体", SubHot, AbDuctProfile(m, d));
                List<Profile> holders = new List<Profile>();
                AddAbFlameHolders(holders, m, d);
                if (holders.Count > 0)
                {
                    List<Profile> hg = new List<Profile>(holders);
                    AddGroup(groups, names, subs, "稳焰环", SubHot, hg.ToArray());
                }
            }
            // 喷管外壁、内壁、排气锥都算热端——它们直接看着燃气
            AddGroup(groups, names, subs, "喷口外套", SubHot, NozzleShroudProfile(m, d));
            AddGroup(groups, names, subs, "尾喷管", SubHot, NozzleProfile(m, d));
            AddGroup(groups, names, subs, "喷管内壁", SubInner, NozzleInnerProfile(m, d));
            AddGroup(groups, names, subs, "排气锥", SubHot, TailConeProfile(m, d));
            // 高涵道才有外涵出口那圈环形封板
            if (m.HighBypass) AddGroup(groups, names, subs, "外涵出口", SubCold, BypassDuctRing(m));

            MeshAcc acc = new MeshAcc();
            for (int i = 0; i < groups.Count; i++)
            {
                bool inward = names[i] == "喷管内壁";
                foreach (Profile p in groups[i])
                    acc.Revolve(p, Segments, subs[i], inward, flip);
            }
            // 叶片与喷嘴支管不是回转体，直接在同一个累加器上补四边形。
            // 外涵导叶不再生成（玩家要求撤掉中部叶片）。
            if (m.HasFan) AddFanBlades(acc, m, d, flip);
            AddFuelNozzles(acc, m, d, flip);
            // 程序化细节：压气机/涡轮叶片排、附件机匣与管路、点火器凸台。
            // 全部由 DetailLevel 控制，低档一台都不加。
            AddBladeDetail(acc, m, d, flip);
            AddNozzleActuators(acc, m, d, flip);
            AddAccessoryDetail(acc, m, d, flip);
            AddIgniterDetail(acc, m, d, flip);

            // 花瓣不并进来：它是会动的（可变喷管收放），单独一个网格由 UpdatePetals 重建

            Mesh mesh = acc.ToMesh("JetForgeBody");
            // 子网格分组结果记录在名字里，供调试与后续材质分配使用
            mesh.name = "JetForgeBody[" + string.Join("|", names.ToArray()) + "]";
            return mesh;
        }

        /// <summary>
        /// 零件是不是镜像出来的（对称模式）。镜像变换的行列式是负的：
        /// 投影之后我们手算的绕序会被翻过来，Unity 就把它当背面剔掉——
        /// 症状是"正对着看的那台是空的，对称出来的那台才是实的"。
        /// 处理办法是按面积符号判断，再生成一份绕序相反的同形网格。
        /// </summary>
        public static bool IsMirrored(Part part)
        {
            if (part == null) return false;
            Vector3 s = part.transform.lossyScale;
            return s.x * s.y * s.z < 0f;
        }

        public static string DescribeSymmetry(Part part)
        {
            if (part == null) return "对称：没有零件";
            Vector3 s = part.transform.lossyScale;
            int n = part.symmetryCounterparts != null ? part.symmetryCounterparts.Count : 0;
            return string.Format("对称：对手 {0} 台｜lossyScale={1:F2}/{2:F2}/{3:F2}｜镜像={4}",
                                 n, s.x, s.y, s.z, IsMirrored(part) ? "是" : "否");
        }

        private static void AddGroup(List<List<Profile>> g, List<string> names, List<int> subs,
                                     string name, int submesh, params Profile[] ps)
        {
            names.Add(name);
            subs.Add(submesh);
            g.Add(new List<Profile>(ps));
        }

        // ---------- 装到零件上 ----------

        private const string VisualName = "JetForgeBody";

        /// <summary>
        /// 我们自己那些节点该挂在哪个父物体下。
        ///
        /// 必须是 part.transform 里那个叫 "model" 的子物体，**不能**直接挂 part.transform。
        /// Part.FindModelTransform 的实现（反射读到的 IL）是：
        ///     partTransform.Find("model")  →  在它的子树里按名字搜
        /// 挂在 model 外面的节点，它一辈子找不到。于是长出两个症状：
        ///   · RefreshPartMesh 每次刷新都以为"还没有"，新建一个 JetForgeBody——
        ///     旧的那台还立在原地，机库里就是两台发动机叠着；
        ///   · Waterfall 的 overrideParentTransform="JetForgeThrust" 同样找不到，
        ///     羽流父节点是 null，"模块挂上了但什么都没画"。
        /// 一个父节点挂错，两个完全不相干的报障。这种错最费时间。
        /// </summary>
        /// <summary>
        /// 把一个我们自己造的节点摆到"零件坐标系"的原点上，位置/朝向/缩放都由 part.transform 决定。
        ///
        /// 父节点是原版 .mu 实例化出来的 `model` 物体，它不一定是单位变换
        /// （KSP 给导入模型套的那层常带旋转/缩放）。以前我们写的是
        /// `localPosition=0, localRotation=identity`，等于把外形交给爸妈的坐标系去解释：
        /// 单看一台看不出来，一开对称（负缩放）就整台前后错开。
        /// </summary>
        private static void AlignToPart(Transform t, Part part, Transform host)
        {
            t.SetParent(host, false);
            t.localRotation = Quaternion.Inverse(host.rotation) * part.transform.rotation;
            t.localPosition = host.InverseTransformPoint(part.transform.position);
            Vector3 hs = host.lossyScale;
            t.localScale = new Vector3(
                1f / Mathf.Max(Mathf.Abs(hs.x), 1e-4f),
                1f / Mathf.Max(Mathf.Abs(hs.y), 1e-4f),
                1f / Mathf.Max(Mathf.Abs(hs.z), 1e-4f));
        }

        public static Transform HostFor(Part part)
        {
            if (part == null) return null;
            Transform t = part.transform.Find("model");
            return t != null ? t : part.transform;
        }

        /// <summary>
        /// 把生成的网格挂到零件上。做法是新建一个子物体放我们自己的 MeshRenderer，
        /// 并把原版的渲染器关掉——这样随时可以切回去（比如调试原版贴图）。
        /// </summary>
        public static void RefreshPartMesh(Part part, EngineDesignData design)
        {
            if (part == null || design == null) return;
            try
            {
                Transform host = HostFor(part);
                // 不再按"镜像与否"翻绕序：网格是双面的，翻不翻都能看见。
                // 之前那条路让玩家在对称件上看到里外翻——Unity 对负缩放的绕序约定
                // 没有可靠文档，与其猜，不如两面都挂。
                Mesh mesh = Build(design);

                // 先找旧的。挂在 part.transform 下的老版本节点顺手搬进来，
                // 再清掉同名但非本体的残留——不清理就是"更新一次多一台"。
                Transform t = host.Find(VisualName);
                if (t == null)
                {
                    Transform legacy = part.transform.Find(VisualName);
                    if (legacy != null) { legacy.SetParent(host, false); t = legacy; }
                }
                foreach (MeshFilter stray in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (stray != null && stray.gameObject.name == VisualName && (t == null || stray.transform != t))
                        UnityEngine.Object.Destroy(stray.gameObject);
                }

                GameObject go;
                if (t == null)
                {
                    go = new GameObject(VisualName);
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
                // 不管新旧都归位，而且是**归到零件原点**，不是归到父节点的"零位"。
                //
                // 父节点是原版 .mu 实例化出来的 `model` 物体，它不一定是个单位变换
                // （KSP 给导入模型套的那层常带旋转/缩放）。以前这里写的是
                // `localPosition=0, localRotation=identity`，等于把我们 3 m 长的外形
                // 交给爸妈的坐标系去解释——原地看不出来，一开对称（负缩放）就整台
                // 前后错开。改成先求"零件坐标系"再换算回父节点，模型就必然
                // 正好长在零件原点上，谁当爹都一样。
                go.transform.SetParent(host, false);
                AlignToPart(go.transform, part, host);

                MeshFilter mf = go.GetComponent<MeshFilter>();
                if (mf == null) mf = go.AddComponent<MeshFilter>();
                if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("JetForgeBody"))
                        MeshRetire.Retire(mf.sharedMesh);
                mf.sharedMesh = mesh;
                // 给这份网格盖个章："这是哪一件的"。
                //
                // ALT 复制 / 对称放置出来的是**克隆零件**，克隆的那一份 MeshFilter 直接
                // 引用了原来那件的 Mesh 实例（同一个对象）。于是"我这份外形其实是别人的"
                // 这件事在场景里没有任何痕迹可查——以前只能靠重建一遍碰运气。
                // 名字里带上自己的 instanceID 之后，谁在借谁的网格一眼就能判出来，
                // OnUpdate 里那个自愈就能准确地在"借来的"时候重建一份自己的。
                try { mesh.name = VisualName + "#" + part.GetInstanceID(); } catch (System.Exception) { }
                MeshRenderer mr2 = go.GetComponent<MeshRenderer>();
                if (mr2 == null) mr2 = go.AddComponent<MeshRenderer>();
                if (mr2.sharedMaterial == null) mr2.sharedMaterials = PickMaterials(part);

                // 每次刷新都关一遍原版模型：编辑器里重新进场景时它会自己启用回来
                HideOriginals(part);

                EnsureThrustTransform(part, design);

                // 可变喷管的花瓣是独立网格：机库里先给个半开的样子，飞行中由模块按开度重建
                UpdatePetals(part, design, 0.55f);

                // 每一份外形（含对称复制出来的那些）留一行：哪个零件、缩放多少、
                // 是不是镜像件、几个顶点。对称模式出问题时，这行是唯一能分辨
                // "镜像件根本没建" 与 "建了但朝向不对" 的东西。
                Debug.Log(string.Format("[JetForge] 外形 {0}#{1} {2}｜顶点 {3} 三角 {4}｜网格 y {5:F2}~{6:F2}｜零件世界位置 {7:F2}/{8:F2}/{9:F2}｜父节点 {10}",
                    part.partInfo != null ? part.partInfo.name : "?",
                    part.flightID, DescribeSymmetry(part),
                    mesh.vertexCount, mesh.triangles.Length / 3,
                    mesh.bounds.min.y, mesh.bounds.max.y,
                    part.transform.position.x, part.transform.position.y, part.transform.position.z,
                    (go.transform.parent != null ? go.transform.parent.name : "(无)")
                        + (go.transform.parent != null && go.transform.parent.parent != null
                           ? "<" + go.transform.parent.parent.name + ">" : "")
                        + string.Format(" 父变换 位移{0} 旋转{1} 缩放{2}｜本节点世界旋转{3}",
                            host.localPosition.ToString("F2"),
                            host.localEulerAngles.ToString("F0"),
                            host.lossyScale.ToString("F2"),
                            go.transform.eulerAngles.ToString("F0"))));
            }
            catch (Exception ex)
            {
                Debug.LogError("[JetForge] 生成外形失败：" + ex);
            }
        }

        /// <summary>
        /// 施力节点名。故意不叫 "thrustTransform"。
        ///
        /// 原版 OnLoad 时用 part.FindModelTransforms("thrustTransform") 填 thrustTransforms，
        /// 会深搜整个模型层级——cfg 占位模型（stock turboFanSize1）里那个喷口节点就叫这个名字。
        /// 我们把自己的节点也起同名的话，自检、日志、FindModelTransform 都分不清抓到的是谁的，
        /// 上一轮就是这么把力写成 45° 斜的（改了别人的节点，而别人的父节点带旋转）。
        /// 换个唯一名字，自己的东西自己认。
        /// </summary>
        public const string ThrustTransformName = "JetForgeThrust";

        /// <summary>
        /// 造一个名叫 thrustTransform 的空物体，放在喷口中心、朝后。
        ///
        /// 这不是装饰。原版 ModuleEngines.ThrustUpdate 里施力那一句是：
        ///     part.AddForceAtPosition(-t.forward * finalThrust * mult, t.position)
        /// 而 t 来自 thrustTransforms —— 那个列表是 **ModuleEngines.OnLoad 时**
        /// 用 part.FindModelTransforms("thrustTransform") 填的。
        /// 我们的外形是运行时才生成的，OnLoad 那一刻零件上什么都没有，
        /// 所以列表是空的、循环一次都不跑、推力一分都施不出去。
        /// 数字全对，飞机不动。
        /// </summary>
        public static Transform EnsureThrustTransform(Part part, EngineDesignData design)
        {
            if (part == null || design == null) return null;
            // 只认零件根下的直接子物体（就是我们自己造的那个）。
            // 以前用的是 part.FindModelTransform("thrustTransform")，它会往模型层级里深搜，
            // cfg 占位模型（stock turboFanSize1）里的喷口节点也叫这个名字，于是抓到的是别人的。
            // 那个节点的父节点带 45° 旋转，localPosition/localRotation 全被带着歪：
            // 飞行日志里 thrustTransform 在零件坐标的 forward 是 (0, 0.71, 0.71)，
            // 力被劈成"向下 + 向后"，飞机被推着倒走、还往地面里压。
            Transform host = HostFor(part);
            Transform t = host.Find(ThrustTransformName);
            if (t == null)
            {
                // 老存档里这个节点在我们改父节点之前挂在 part.transform 下，搬进来而不是再造一个
                Transform legacy = part.transform.Find(ThrustTransformName);
                if (legacy != null) { legacy.SetParent(host, false); t = legacy; }
            }
            if (t == null)
            {
                GameObject go = new GameObject(ThrustTransformName);
                go.transform.SetParent(host, false);
                t = go.transform;
            }
            // 用世界坐标落位：父节点（model）自己万一带偏移或旋转，pid 算出来的 local 就会歪。
            // 喷口在 -Y 方向出气 → 推力朝 +Y。原版施的是 -forward，所以 forward 必须朝 -Y。
            t.position = part.transform.TransformPoint(new Vector3(0f, NozzleExitY(design), 0f));
            t.rotation = part.transform.rotation * Quaternion.FromToRotation(Vector3.forward, Vector3.down);
            t.localScale = Vector3.one;
            // 留一行证据：零件坐标里的 forward 必须是 (0,-1,0)，否则力的方向就是歪的。
            Vector3 fwdLocal = part.transform.InverseTransformDirection(t.forward);
            if (fwdLocal.y > -0.95f || Mathf.Abs(fwdLocal.x) > 0.1f || Mathf.Abs(fwdLocal.z) > 0.1f)
                Debug.LogWarning(string.Format(
                    "[JetForge] 施力朝向不对：零件坐标 forward={0:F2}/{1:F2}/{2:F2}（应为 0/-1/0），父节点={3}",
                    fwdLocal.x, fwdLocal.y, fwdLocal.z, t.parent == null ? "(无)" : t.parent.name));
            return t;
        }

        /// <summary>
        /// 把施力朝向设成给定的**世界坐标推力方向**。
        ///
        /// 原版施的是 `-t.forward`，所以想让推力朝 dir，就得让 forward 朝 -dir。
        /// 不偏转时传 `part.transform.up`（喷口在 -Y、推力朝 +Y），结果与
        /// <see cref="EnsureThrustTransform"/> 里的基准姿态逐位相同。
        /// </summary>
        public static void SetThrustDirection(Transform t, Vector3 worldForceDir)
        {
            if (t == null) return;
            if (worldForceDir.sqrMagnitude < 1e-8f) return;
            t.rotation = Quaternion.FromToRotation(Vector3.forward, -worldForceDir.normalized);
        }

        private static void HideOriginals(Part part)
        {
            Transform host = HostFor(part);
            if (host == null) return;
            // 先把话说死：**自家外形不在、或者三角面是 0，就不许关原版。**
            // 否则任何一次建网格失败（最典型的是 ALT 复制/对称放置出来的新件，
            // 它的网格是共享的、可能已经被另一边重建时退役掉）都会把零件变成
            // "原版关了、自家的还没有"——玩家看到的就是一整个透明零件。
            if (!HasOurVisual(host)) return;
            foreach (MeshRenderer r in host.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null) continue;
                // 只关原版模型，别把自家生成的东西（机身、尾焰）一起关掉。
                if (r.gameObject.name != null && r.gameObject.name.StartsWith("JetForge")) continue;
                r.enabled = false;
            }
        }

        /// <summary>把原版渲染器放回来（自家外形建失败时的退路：宁可看见占位模型，也别看见空气）。</summary>
        public static void ShowOriginals(Part part)
        {
            Transform host = HostFor(part);
            if (host == null) return;
            foreach (MeshRenderer r in host.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null) continue;
                if (r.gameObject.name != null && r.gameObject.name.StartsWith("JetForge")) continue;
                r.enabled = true;
            }
        }

        /// <summary>host 底下有没有"我们建出来的、真有三角面的"外形。</summary>
        public static bool HasOurVisual(Transform host)
        {
            if (host == null) return false;
            foreach (MeshFilter mf in host.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                string n = mf.gameObject.name;
                if (n != null && n.StartsWith("JetForge") && mf.sharedMesh.vertexCount > 0) return true;
            }
            return false;
        }

        /// <summary>
        /// 这一件手里的外形是不是**它自己的**（不是从 ALT 复制/对称克隆那边继承来的共享网格）。
        /// 判据是网格名字里盖的那个 instanceID 章，见 RefreshPartMesh。
        /// </summary>
        public static bool OwnsVisual(Part part, Transform t, string baseName)
        {
            if (part == null || t == null || baseName == null) return false;
            MeshFilter mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0) return false;
            return mf.sharedMesh.name == (baseName + "#" + part.GetInstanceID());
        }

        // ---------- 材质 ----------

        private static Material _coldMat;
        private static Material _hotMat;
        private static Material _innerMat;
        private static Material _casingMat;
        private static Material _lipMat;
        private static Material[] _engineMats;
        private static Material[] _intakeMats;

        /// <summary>
        /// 发动机的五套材质：冷端蒙皮 / 热端 / 喷管内壁 / 机匣 / 唇口。
        /// 贴图是我们自己画的（见 tools/gen_textures_hd.py，1024² 程序化生成）：
        /// 原版那两张 dds 是按它自己的 UV 岛摆的，套到我们的回转面上只会出马赛克。
        /// 材质做成静态缓存——几十台发动机共用同一份，别每次都新建。
        /// </summary>
        private static Material[] PickMaterials(Part part)
        {
            // 进气道零件用自己的三套（外罩漆面 / 抗侵蚀衬里 / 抛光唇口）。
            // 别再让它借用发动机的冷端图：那样进气道和机身那段发动机一眼就是同一张贴图，
            // 玩家分不清"这段是进气道"还是"机身包着发动机"。
            bool isIntake = false;
            try
            {
                isIntake = part != null &&
                           part.FindModuleImplementing<JetForge.KSP.ModuleJetForgeIntake>() != null;
            }
            catch (Exception) { isIntake = false; }
            if (isIntake)
            {
                if (_intakeMats == null)
                {
                    Material outer = BuildSurface(part, "JetForge_Intake_Outer", 0.14f);
                    Material duct = BuildSurface(part, "JetForge_Intake_Inner", 0.06f);
                    Material lip = BuildSurface(part, "JetForge_Lip", 0.55f);
                    // 槽位顺序 = 槽号：0 冷端(外罩) / 1 热端(压缩面) / 2 内壁(流道) / 3 机匣(外罩) / 4 唇口
                    _intakeMats = new Material[] { outer, duct, duct, outer, lip };
                    Debug.Log("[JetForge] 进气道材质就绪：" + DescribeSurface(part));
                }
                return _intakeMats;
            }
            if (_coldMat == null)
            {
                _coldMat = BuildSurface(part, "JetForge_Cold", 0.16f);
                _hotMat = BuildSurface(part, "JetForge_Hot", 0.10f);
                _innerMat = BuildSurface(part, "JetForge_Inner", 0.05f);
                _casingMat = BuildSurface(part, "JetForge_Casing", 0.09f);
                _lipMat = BuildSurface(part, "JetForge_Lip", 0.55f);
                // 材质只在编辑器里第一次造零件时才会真正生成，自检里量到的是"退路版"。
                // 打一行真话：着色器是谁的、贴图有没有挂上、环绕是不是 Repeat。
                Debug.Log("[JetForge] 材质就绪：" + DescribeSurface(part));
            }
            if (_engineMats == null)
                _engineMats = new Material[] { _coldMat, _hotMat, _innerMat, _casingMat, _lipMat };
            return _engineMats;
        }

        private static Material BuildSurface(Part part, string baseName, float shininess)
        {
            // 优先用自带法线的那个 shader。
            //
            // 量过了（自检的 shader 探针）：原版喷气机件的材质是 `KSP/Emissive/Specular`，
            // 它**没有 _BumpMap** —— 克隆它就等于把法线贴图丢掉，表面看着就是一块平板；
            // 反过来自己 new 出来的材质没有"美术调好的高光"，之前那版一片死白就是这么来的。
            // 所以：shader 用 KSP/Bumped Specular（有 _BumpMap），颜色/高光我们自己显式写死，
            // 只有在原版件本身就是这个 shader 时才抄它的属性。
            Shader wanted = Shader.Find("KSP/Bumped Specular");
            if (wanted == null) wanted = Shader.Find("KSP/Bumped");
            if (wanted == null) wanted = Shader.Find("KSP/Specular");

            Material src = null;
            if (part != null)
                foreach (MeshRenderer r in part.FindModelComponents<MeshRenderer>())
                    if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null)
                    {
                        src = r.sharedMaterial;
                        break;
                    }

            Material m;
            if (wanted != null && src != null && src.shader == wanted)
            {
                m = new Material(wanted);
                m.CopyPropertiesFromMaterial(src);
            }
            else if (wanted != null)
            {
                m = new Material(wanted);
            }
            else if (src != null)
            {
                m = new Material(src.shader);
                m.CopyPropertiesFromMaterial(src);
            }
            else
            {
                return null;
            }

            m.name = "JetForge_" + baseName;
            Texture2D tex = LoadTex(baseName, false);
            if (tex != null) m.mainTexture = tex;
            Texture2D nrm = LoadTex(baseName + "_N", true);
            if (nrm != null && m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", nrm);
                m.EnableKeyword("_NORMALMAP");
            }
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            // 原版材质可能带自发光（比如喷口的红），换到我们身上就是死白，一律清零
            if (m.HasProperty("_Emissive")) m.SetColor("_Emissive", Color.black);
            if (m.HasProperty("_RimFalloff")) m.SetFloat("_RimFalloff", 1f);
            if (m.HasProperty("_Shininess")) m.SetFloat("_Shininess", shininess);
            if (m.HasProperty("_SpecColor")) m.SetColor("_SpecColor", new Color(0.22f, 0.22f, 0.23f, 1f));
            return m;
        }

        private static Texture2D LoadTex(string name, bool normalMap)
        {
            try
            {
                Texture2D t = GameDatabase.Instance.GetTexture("JetForge/Textures/" + name, normalMap) as Texture2D;
                if (t == null) return null;
                // UV 走 0~7 圈，必须是 Repeat；Clamp 会把边缘像素铺满整台机器（一片纯色）
                t.wrapMode = TextureWrapMode.Repeat;
                t.filterMode = FilterMode.Trilinear;
                t.anisoLevel = 4;
                return t;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 供自检/调试：三角形的绕序是否与法线同向。Unity 正面是顺时针，
        /// 而我们的绕序是手写的——写反了整台机器就内翻，从外面看是透明的。
        /// 这条断言本该在"贴图"阶段一开始就写，能省掉两轮返工。
        /// </summary>
        public static string DescribeWinding(Mesh m)
        {
            if (m == null) return "绕序：没有网格";
            int total, bad;
            CountWinding(m, out total, out bad);
            return string.Format("绕序：{0} 个三角里 {1} 个与法线反向", total, bad);
        }

        /// <summary>绕序体检的单件版：分部件模式下要能一句话指出"是哪个部件反了"。</summary>
        public static int CountReversed(Mesh m)
        {
            int total, bad;
            CountWinding(m, out total, out bad);
            return bad;
        }

        private static void CountWinding(Mesh m, out int total, out int bad)
        {
            total = 0; bad = 0;
            if (m == null) return;
            Vector3[] v = m.vertices;
            Vector3[] n = m.normals;
            for (int sub = 0; sub < m.subMeshCount; sub++)
            {
                int[] t = m.GetTriangles(sub);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 g = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    Vector3 s = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                    if (g.sqrMagnitude < 1e-12f || s.sqrMagnitude < 1e-12f) continue;
                    total++;
                    if (Vector3.Dot(g, s) < 0f) bad++;
                }
            }
        }

        /// <summary>
        /// 供自检：几何是不是关于 x=0 左右对称。
        ///
        /// 对称模式（VAB 里镜像放置）出的问题有两种，长得完全不一样：
        ///   · **朝向**——镜像件的面片被 Unity 反面剔除，看起来一半透明（已用双面网格解决）；
        ///   · **位置**——镜像件整体偏了一段。后者只要几何本身关于 x=0 对称就**不可能**发生：
        ///     镜像变换把 x 变成 −x，一个 x 对称的几何映射回自己，位置不可能动。
        /// 所以量这一条能一句话分清"是我们的几何错"还是"是别的东西（羽流节点/施力点）偏"。
        /// </summary>
        public static string DescribeMirrorSymmetry(Mesh m)
        {
            if (m == null) return "镜像几何：没有网格";
            Vector3[] v = m.vertices;
            var set = new HashSet<long>();
            for (int i = 0; i < v.Length; i++)
                set.Add(KeyOf(Mathf.RoundToInt(v[i].x * 1000f), Mathf.RoundToInt(v[i].y * 1000f), Mathf.RoundToInt(v[i].z * 1000f)));
            int miss = 0;
            for (int i = 0; i < v.Length; i++)
            {
                int kx = Mathf.RoundToInt(-v[i].x * 1000f), ky = Mathf.RoundToInt(v[i].y * 1000f), kz = Mathf.RoundToInt(v[i].z * 1000f);
                // 毫米格上取整会有边界抖动（正好落半格时 x 与 −x 落到相邻两格），
                // 所以查邻居 27 格——只差 1 mm 的配对算对称。
                bool hit = false;
                for (int dx = -1; dx <= 1 && !hit; dx++)
                for (int dy = -1; dy <= 1 && !hit; dy++)
                for (int dz = -1; dz <= 1 && !hit; dz++)
                    if (set.Contains(KeyOf(kx + dx, ky + dy, kz + dz))) hit = true;
                if (!hit) miss++;
            }
            return string.Format("镜像几何：{0} 个顶点里 {1} 个找不到左右对称的同位点（0 = 镜像件不可能位置偏移）",
                v.Length, miss);
        }

        private static long KeyOf(int x, int y, int z)
        {
            long xi = (long)x + 100000L, yi = (long)y + 100000L, zi = (long)z + 100000L;
            return (xi * 1000003L + yi) * 1000003L + zi;
        }

        /// <summary>
        /// 供自检：外形在轴向是不是正好居中在零件原点上。
        ///
        /// 玩家报的"对称模式下整体向机头方向前后偏移"——如果外形本身相对零件原点有偏移，
        /// 那么镜像件（负缩放）和原件的偏移**方向相反**，一眼看就是"一台前一台后"。
        /// 这条量的是"外形中点在不在 y=0"，和对接点（±L/2）对不对得上。
        /// </summary>
        public static string DescribeCentering(Mesh m, EngineDesignData d)
        {
            if (m == null) return "居中：没有网格";
            float half = Mathf.Max((float)d.EffectiveLength, 0.4f) * 0.5f;
            float lo = m.bounds.min.y, hi = m.bounds.max.y;
            float mid = (lo + hi) * 0.5f;
            return string.Format("居中：外形 y {0:F2}~{1:F2}（长 {2:F2}）｜零件原点偏轴 {3:F2} m｜对接点 ±{4:F2}（±½L）",
                lo, hi, hi - lo, mid, half);
        }

        /// <summary>
        /// 供自检：某个 shader 支持哪些属性、关键默认值是什么。
        /// 上个版本"一片死白"就是没量这个就自己 new 材质——默认值猜错一个就过曝。
        /// </summary>
        public static string DescribeShader(string shaderName)
        {
            try
            {
                Shader s = Shader.Find(shaderName);
                if (s == null) return "shader探针：" + shaderName + " 不存在";
                Material m = new Material(s);
                string[] probe = { "_MainTex", "_BumpMap", "_Color", "_SpecColor", "_Shininess",
                                   "_Emissive", "_RimColor", "_RimFalloff", "_Opacity" };
                string has = "";
                foreach (string p in probe)
                {
                    if (!m.HasProperty(p)) { has += p + "=无 "; continue; }
                    if (p == "_MainTex" || p == "_BumpMap")
                        has += p + "=贴图 ";
                    else
                    {
                        Color c = m.GetColor(p);
                        has += string.Format("{0}=RGBA({1:F2},{2:F2},{3:F2}) ", p, c.r, c.g, c.b);
                    }
                }
                return "shader探针：" + shaderName + "｜" + has;
            }
            catch (Exception ex)
            {
                return "shader探针失败：" + shaderName + " " + ex.Message;
            }
        }

        /// <summary>
        /// 供自检/调试：材质到底成不成立。着色器找不到时上面那段会静默退回原版材质，
        /// 看着"有贴图"但其实是素的——所以这里把真正的 shader 名也打出来。
        /// </summary>
        public static string DescribeSurface(Part part = null)
        {
            try
            {
                Material m = _coldMat != null ? _coldMat : BuildSurface(part, "JetForge_Cold", 0.16f);
                if (m == null) return "材质：没造出来";
                Texture bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                string src = part == null && _coldMat == null ? "（没有原版材质可克隆，这是退路）" : "";
                Color em = m.HasProperty("_Emissive") ? m.GetColor("_Emissive") : Color.black;
                return string.Format("材质：着色器={0}｜贴图={1}｜法线={2}｜自发光={3}｜环绕={4}{5}",
                    m.shader != null ? m.shader.name : "无",
                    m.mainTexture != null ? m.mainTexture.width + "x" + m.mainTexture.height : "无",
                    bump != null ? "有" : "无",
                    em,
                    m.mainTexture != null ? m.mainTexture.wrapMode.ToString() : "无",
                    src);
            }
            catch (Exception ex)
            {
                return "材质：失败 " + ex.Message;
            }
        }

        /// <summary>供自检/调试：当前外形用了几套材质、贴图有没有找到。</summary>
        /// <summary>
        /// 子网格审计：冷/热/内壁三套材质各分到多少三角。
        ///
        /// 分错的后果不是报错，是"那块地方颜色不对"——玩家看得出丑，看不出是代码分错还是贴图难看。
        /// 以前整台核心机算冷端，涡轮外面那截机匣跟风扇舱一个颜色；现在从燃烧室起点切开，
        /// 这条审计就是防止将来加新部件时又忘给子网格。
        /// </summary>
        /// <summary>喷口作动筒根数：收敛喷管没有花瓣，也就没有拉杆。</summary>
        public static int NozzleActuatorCount(EngineDesignData d)
        {
            return ActuatorCount(d);
        }

        public static string DescribeSubmeshes(Mesh m)
        {
            if (m == null) return "子网格：没有网格";
            string[] role = { "冷端", "热端", "内壁" };
            int[] cnt = new int[m.subMeshCount];
            int total = 0;
            for (int i = 0; i < m.subMeshCount; i++)
            {
                cnt[i] = m.GetTriangles(i).Length / 3;
                total += cnt[i];
            }
            StringBuilder sb = new StringBuilder("子网格：");
            for (int i = 0; i < cnt.Length; i++)
            {
                if (i > 0) sb.Append("｜");
                sb.AppendFormat("{0} {1} 三角（{2:P0}）",
                    i < role.Length ? role[i] : "第" + i,
                    cnt[i], total > 0 ? (double)cnt[i] / total : 0.0);
            }
            return sb.ToString();
        }

        /// <summary>子网格三角数，供断言用；缺失的返回 0。</summary>
        public static int SubmeshTriangles(Mesh m, int submesh)
        {
            if (m == null || submesh < 0 || submesh >= m.subMeshCount) return 0;
            return m.GetTriangles(submesh).Length / 3;
        }

        public static string DescribeMaterials(Part part)
        {
            try
            {
                // 七套都挨个报尺寸：哪一套没被打包进来（缺）比"颜色不对"难查得多，
                // 尤其分件之后，缺一张就是某个部件变成默认白模。
                string cold = TexSize("JetForge_Cold");
                string hot = TexSize("JetForge_Hot");
                string inner = TexSize("JetForge_Inner");
                string casing = TexSize("JetForge_Casing");
                string lip = TexSize("JetForge_Lip");
                string iOut = TexSize("JetForge_Intake_Outer");
                string iIn = TexSize("JetForge_Intake_Inner");
                int ok = CountPresent("JetForge_Cold", "JetForge_Hot", "JetForge_Inner",
                                      "JetForge_Casing", "JetForge_Lip",
                                      "JetForge_Intake_Outer", "JetForge_Intake_Inner");
                return string.Format(
                    "贴图：冷端 {0}｜热端 {1}｜内壁 {2}｜机匣 {3}｜唇口 {4}｜进气道外罩 {5}｜进气道内壁 {6}｜七套齐 {7}｜世界平铺 {8:F2} m",
                    cold, hot, inner, casing, lip, iOut, iIn, ok == 7 ? "True" : "False", UvWorldSize);
            }
            catch (Exception ex)
            {
                return "贴图：读取失败 " + ex.Message;
            }
        }

        private static string TexSize(string baseName)
        {
            try
            {
                Texture t = GameDatabase.Instance.GetTexture("JetForge/Textures/" + baseName, false);
                Texture n = GameDatabase.Instance.GetTexture("JetForge/Textures/" + baseName + "_N", true);
                if (t == null) return "缺";
                return string.Format("{0}²{1}", t.width, n != null ? " +N" : " 无法线");
            }
            catch (Exception)
            {
                return "缺";
            }
        }

        private static int CountPresent(params string[] names)
        {
            int n = 0;
            for (int i = 0; i < names.Length; i++)
                try
                {
                    if (GameDatabase.Instance.GetTexture("JetForge/Textures/" + names[i], false) != null) n++;
                }
                catch (Exception) { }
            return n;
        }
    }
}