using System;
using System.Collections.Generic;
using System.Text;

namespace JetForge.Core
{
    /// <summary>一件装在机上的进气道（零件给过来的最小信息）。</summary>
    public struct IntakeUnit
    {
        public IntakeSpec Spec;
        public double FaceDiameter;   // 这件进气道出口（发动机面）直径
        public string Name;
        /// <summary>这件进气道自己的马赫上限（原版进气道才填；0 = 不限）。超过就退出供气。</summary>
        public double MaxMach;
        /// <summary>
        /// 唇口到发动机面的管道长度（米）。0 = 不按形状扣管道损失。
        /// 原版零件读不到内部管长，就给 0——它的面积已经由 cfg 自己声明了。
        /// </summary>
        public double Length;

        public IntakeUnit(IntakeSpec spec, double faceDiameter, string name)
        {
            Spec = spec; FaceDiameter = faceDiameter; Name = name; MaxMach = 0.0; Length = 0.0;
        }

        public IntakeUnit(IntakeSpec spec, double faceDiameter, string name, double maxMach)
        {
            Spec = spec; FaceDiameter = faceDiameter; Name = name; MaxMach = maxMach; Length = 0.0;
        }

        public IntakeUnit(IntakeSpec spec, double faceDiameter, string name, double maxMach, double length)
        {
            Spec = spec; FaceDiameter = faceDiameter; Name = name; MaxMach = maxMach; Length = length;
        }
    }

    /// <summary>
    /// 一台发动机**实际接在什么进气道后面**。
    ///
    /// 进气道装成独立零件以后，发动机就不能再拿"自己设计里那个 IntakeSpec"当唯一真相了：
    /// 一架飞机可以挂两个 Ø1.2 的进气道去喂一个 Ø0.6 的核心机，也可以一个都不挂
    /// （那就回到发动机自带的那份口径）。
    ///
    /// 这一层只做算术，不碰 Unity：把 N 件进气道的解按流量加权合成一个"等效进气道"，
    /// 再包成 <see cref="IntakeSolution"/> 让老路径（OffDesign / EngineNetwork）原样消费。
    /// 合成口径：
    /// · 面积直接相加（两件 Ø1.2 就是一件 Ø1.697 的捕获面积）；
    /// · 总压恢复与面马赫按流量加权（一件好一件差，喂进去的气按各自流量掺着算）；
    /// · 畸变取最差那件（流场不匀不会因为并联就变匀）；
    /// · 溢流与进气阻力相加（两件都溢就是两份阻力）。
    ///
    /// **解是按工况现算的**：几何（面积、型式）不随高度马赫变，但恢复系数、面马赫、
    /// 溢流、畸变都变。所以这里存的是"零件清单 + 技术代"，每次 <see cref="ToSolution"/>
    /// 都按传进来的 (alt, mach) 重算一遍——一张 0.2 s 建完的性能网格跨 18 个高度、
    /// 14 个马赫，拿单一工况的解去填全表会错得很离谱。
    /// </summary>
    public sealed class IntakeInstall
    {
        public bool Present;                 // 装了独立进气道零件
        public int Count;
        public readonly List<string> Names = new List<string>();

        // ---- 几何（与工况无关，构造时算一次） ----
        public double CaptureArea, ThroatArea, FaceArea;
        public double BleedFrac;
        public int DistinctKinds;
        public IntakeKind UniformKind = IntakeKind.Axial;

        // ---- 当前工况下的解（由 Refresh 填） ----
        public double Altitude, Mach;
        public double Tpr = 1.0, Pt2, Tt2, FaceMach;
        public double CapturedMassFlow, AvailableMassFlow, SpillageMassFlow, BleedMassFlow, InletDrag;
        public double Distortion = 0.02;
        public double CrossflowDeg;
        public bool ThroatChoked, Spilling, Started = true, Valid;
        public readonly List<string> Warnings = new List<string>();

        private readonly List<IntakeUnit> _units = new List<IntakeUnit>();
        private readonly List<string> _names = new List<string>();
        private TechLevel _tech;
        private string _signature = "";

        /// <summary>"什么都没装"：调用点拿它当缺省，present=false 时上层走发动机自带口径。</summary>
        public static readonly IntakeInstall None = new IntakeInstall();

        /// <summary>
        /// 把若干件进气道合成一个。
        /// <paramref name="units"/> 为空 = 没装独立零件（返回 <see cref="None"/>）。
        /// </summary>
        public static IntakeInstall Aggregate(IList<IntakeUnit> units, TechLevel tech, double alt, double mach)
        {
            if (units == null || units.Count == 0) return None;

            IntakeInstall ins = new IntakeInstall();
            ins.Present = true;
            ins.Count = units.Count;
            ins._tech = tech;

            bool firstKind = true;
            StringBuilder sig = new StringBuilder();
            for (int i = 0; i < units.Count; i++)
            {
                IntakeUnit u = units[i];
                IntakeUnit copy = new IntakeUnit(u.Spec != null ? u.Spec.Clone() : new IntakeSpec(),
                                                u.FaceDiameter,
                                                string.IsNullOrEmpty(u.Name) ? string.Format("进气道 {0}", i + 1) : u.Name,
                                                u.MaxMach);
                ins._units.Add(copy);
                ins._names.Add(copy.Name);

                if (firstKind) { ins.UniformKind = copy.Spec.Kind; firstKind = false; }
                else if (copy.Spec.Kind != ins.UniformKind) { ins.DistinctKinds++; }
                else { /* 同型式 */ }
                sig.Append(copy.Spec.Kind).Append('/').Append(copy.FaceDiameter.ToString("R")).Append('/')
                   .Append(copy.Spec.CaptureDiameter.ToString("R")).Append('/')
                   .Append(copy.Spec.ThroatRatio.ToString("R")).Append('/')
                   .Append(copy.Spec.FaceMachDesign.ToString("R")).Append('/')
                   .Append(copy.Spec.BleedFrac.ToString("R")).Append('/')
                   .Append(copy.Spec.LipRadius.ToString("R")).Append('/')
                   .Append(copy.Spec.DuctBendDeg.ToString("R")).Append('/')
                   .Append(copy.Spec.AlphaDeg.ToString("R")).Append('/')
                   .Append(copy.Spec.BetaDeg.ToString("R")).Append('/')
                   .Append(copy.MaxMach.ToString("R")).Append(';');
            }
            ins._signature = sig.ToString();

            ins.Refresh(alt, mach);
            return ins;
        }

        /// <summary>
        /// 网格缓存的键：同型号发动机 + 同几何进气道才该共用同一张表。
        /// 不含工况——表本身就是跨工况的。
        /// </summary>
        public string Signature { get { return Present ? _signature : ""; } }

        /// <summary>按给定工况重算这一组进气道的合计解。</summary>
        public void Refresh(double alt, double mach)
        {
            Altitude = alt; Mach = mach;
            Names.Clear(); Names.AddRange(_names);

            CaptureArea = 0.0; ThroatArea = 0.0; FaceArea = 0.0;
            CapturedMassFlow = 0.0; AvailableMassFlow = 0.0; SpillageMassFlow = 0.0;
            BleedMassFlow = 0.0; InletDrag = 0.0;
            Tpr = 0.0; FaceMach = 0.0; Pt2 = 0.0; Tt2 = 0.0; BleedFrac = 0.0;
            Distortion = 0.02; CrossflowDeg = 0.0;
            ThroatChoked = false; Spilling = false; Started = true;
            Warnings.Clear();

            double wsum = 0.0;
            for (int i = 0; i < _units.Count; i++)
            {
                IntakeUnit u = _units[i];

                // 原版进气道自带马赫上限：过了这个数它原本就不进气了，我们不替它硬撑。
                if (u.MaxMach > 0.0 && !StockIntakeBridge.SuppliesAt(u.MaxMach, mach))
                {
                    Warnings.Add(string.Format("{0}：M{1:F2} 超过它的马赫上限 M{2:F2}，这件不供气",
                        u.Name, mach, u.MaxMach));
                    continue;
                }

                IntakeSolution s = IntakeSolver.SolvePart(u.Spec, u.FaceDiameter, _tech, alt, mach, 0.0, double.NaN, u.Length);
                if (s == null || !s.Valid) continue;

                CaptureArea += s.CaptureArea;
                ThroatArea += s.ThroatArea;
                FaceArea += s.FaceArea;
                CapturedMassFlow += s.CapturedMassFlow;
                AvailableMassFlow += s.AvailableMassFlow;
                SpillageMassFlow += s.SpillageMassFlow;
                BleedMassFlow += s.BleedMassFlow;
                InletDrag += s.InletDrag;

                double w = Math.Max(s.CapturedMassFlow, 1e-6);
                Tpr += s.Tpr * w;
                FaceMach += s.FaceMach * w;
                Pt2 += s.Pt2 * w;
                Tt2 += s.Tt2 * w;
                BleedFrac += (s.CapturedMassFlow > 1e-9 ? s.BleedMassFlow / s.CapturedMassFlow : 0.0) * w;
                wsum += w;

                if (s.DistortionIndex > Distortion) Distortion = s.DistortionIndex;
                if (s.CrossflowDeg > CrossflowDeg) CrossflowDeg = s.CrossflowDeg;
                ThroatChoked |= s.ThroatChoked;
                Spilling |= s.Spilling;
                Started &= s.Started;

                // 只搬各件自己的告警，前面缀上是谁在报——"喉道壅塞"落在哪一件上是两回事。
                for (int k = 0; k < s.Warnings.Count; k++)
                    Warnings.Add(string.Format("{0}：{1}", u.Name, s.Warnings[k]));
            }

            if (wsum > 1e-9)
            {
                Tpr /= wsum; FaceMach /= wsum; Pt2 /= wsum; Tt2 /= wsum; BleedFrac /= wsum;
            }
            else
            {
                Tpr = 0.0; Pt2 = 0.0; Tt2 = 0.0;
            }

            Valid = ThroatArea > 1e-9 && CaptureArea > 1e-9 && FaceArea > 1e-9 && wsum > 1e-9;
            if (!Valid) Warnings.Add("装上的进气道一件都没解出流量（面积非法或高度/马赫超范围）");
        }

        /// <summary>
        /// 包成等价解，喂给 OffDesign / EngineNetwork 那两条老路径。
        ///
        /// 注意 `LegacyMassFlow`：发动机的流量口径一直是"喉道 + 来流总压 + 面马赫"，
        /// 那是为缺省轴对称逐位对齐过的老公式。这里按同样口径给合计值，
        /// 所以装了独立进气道之后，设计点也不会因为换了套算法而莫名其妙地跳一截。
        /// </summary>
        public IntakeSolution ToSolution(double alt, double mach)
        {
            Refresh(alt, mach);

            IntakeSolution s = new IntakeSolution();
            s.Valid = Valid;
            s.Altitude = alt;
            s.Mach = mach;
            s.Tpr = Tpr;
            s.Pt2 = Pt2;
            s.Tt2 = Tt2;
            s.FaceMach = FaceMach;
            s.FaceArea = FaceArea;
            s.CaptureArea = CaptureArea;
            s.ThroatArea = ThroatArea;
            s.AreaRatioThroatFace = FaceArea > 1e-9 ? ThroatArea / FaceArea : 0.0;
            s.CapturedMassFlow = CapturedMassFlow;
            s.AvailableMassFlow = AvailableMassFlow;
            s.SpillageMassFlow = SpillageMassFlow;
            s.BleedMassFlow = BleedMassFlow;
            s.InletDrag = InletDrag;
            s.DistortionIndex = Distortion;
            s.CrossflowDeg = CrossflowDeg;
            s.ThroatChoked = ThroatChoked;
            s.Spilling = Spilling;
            s.Started = Started;
            s.Unstarted = !Started;

            double p0, t0;
            Gas.Isa(alt, out p0, out t0);
            s.AmbientPressure = p0;
            s.AmbientTemperature = t0;
            s.FlightVelocity = mach * Gas.SoundSpeed(t0);
            double pt0, tt0;
            if (mach > 0.0) Gas.Total(p0, t0, mach, out pt0, out tt0);
            else { pt0 = p0; tt0 = t0; }
            s.Pt0 = pt0; s.Tt0 = tt0;

            s.ThroatMargin = 0.0;
            s.RequiredMassFlow = CapturedMassFlow;
            s.LegacyMassFlow = IntakeSolver.MassFlowAt(ThroatArea, pt0, tt0, FaceMach)
                             * (1.0 - Math.Min(Math.Max(BleedFrac, 0.0), 0.25));
            for (int i = 0; i < Warnings.Count; i++) s.Warn(Warnings[i]);
            return s;
        }

        /// <summary>
        /// 面积等价的单一 IntakeSpec：给网格/剖视/几何这些"要画一个圈"的地方用。
        /// 型式只在全部相同时沿用（不同型式混着挂，画面上只能画成轴对称）。
        /// </summary>
        public IntakeSpec EquivalentSpec(IntakeKind uniformKind, bool kindsMatch)
        {
            IntakeSpec sp = new IntakeSpec();
            sp.Kind = kindsMatch ? uniformKind : IntakeKind.Axial;
            sp.CaptureDiameter = CaptureArea > 1e-9 ? Math.Sqrt(4.0 * CaptureArea / Math.PI) : 0.0;
            sp.ThroatRatio = CaptureArea > 1e-9 ? Math.Min(Math.Max(ThroatArea / CaptureArea, 0.2), 1.2) : 0.0;
            sp.FaceMachDesign = FaceMach;
            sp.BleedFrac = Math.Min(Math.Max(BleedFrac, 0.0), 0.15);
            return sp;
        }

        public string Describe()
        {
            if (!Present) return "接在自己的进气道上（没装独立进气道零件）";
            return string.Format("接 {0} 件独立进气道：捕获 {1:F3} m²｜喉道 {2:F3} m²｜可用 {3:F1} kg/s｜总压恢复 {4:F3}｜畸变 {5:F3}｜{6}",
                Count, CaptureArea, ThroatArea, AvailableMassFlow, Tpr, Distortion,
                ThroatChoked ? "喉道壅塞" : (Spilling ? "有溢流" : "正常"));
        }
    }
}