using System.Collections.Generic;
using JetForge.Core;

namespace JetForge.KSP
{
    /// <summary>
    /// 独立进气道零件与发动机之间**唯一的**联系通道。
    ///
    /// 关系是"这台发动机吸的是那几件进气道送过来的气"，不是"进气道是发动机的一部分"：
    /// 零件各存各的存档、各有各的面板、各有各的质量与造价，拆掉任何一边另一边照旧成立
    /// （拆了进气道，发动机退回自己设计里那份 IntakeSpec；拆了发动机，进气道只是一根管子）。
    ///
    /// 判"接上"的规则只有两条，都能在编辑器里一眼看出来：
    /// ① 同一艘船；② 两个零件的直线距离在 <see cref="MaxDistance"/> 以内。
    /// 不看节点连接：现实中进气道可以挂在机身侧面，靠 S 形管道把气送到后面的核心机，
    /// 强求节点相连会把最常见的那种装机排除掉。
    /// </summary>
    public static class IntakeLink
    {
        /// <summary>算"接上"的最大距离（米）。大约是一个机身段的长度。</summary>
        public const double MaxDistance = 12.0;

        /// <summary>把一件进气道包成合计口径要的最小信息。</summary>
        public static IntakeUnit UnitOf(ModuleJetForgeIntake m)
        {
            return new IntakeUnit(m.Spec, m.FaceDiameter, m.DisplayName);
        }

        /// <summary>某台发动机附近装着的进气道（按距离由近到远排序，离得近的先吃）。</summary>
        public static List<ModuleJetForgeIntake> Near(Part enginePart, double maxDistance)
        {
            List<ModuleJetForgeIntake> found = new List<ModuleJetForgeIntake>();
            if (enginePart == null || enginePart.vessel == null) return found;

            double max2 = maxDistance * maxDistance;
            List<Part> parts = enginePart.vessel.parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p == enginePart) continue;
                ModuleJetForgeIntake m = p.FindModuleImplementing<ModuleJetForgeIntake>();
                if (m == null) continue;
                double d2 = (p.transform.position - enginePart.transform.position).sqrMagnitude;
                if (d2 <= max2) found.Add(m);
            }
            // 近的先算：合计是加权平均，顺序不影响结果，但"最近的先"能让读数的解释更直观。
            found.Sort(delegate (ModuleJetForgeIntake a, ModuleJetForgeIntake b)
            {
                double da = (a.part.transform.position - enginePart.transform.position).sqrMagnitude;
                double db = (b.part.transform.position - enginePart.transform.position).sqrMagnitude;
                return da.CompareTo(db);
            });
            return found;
        }

        /// <summary>
        /// 这台发动机在 (alt, mach) 上接到的进气道合计口径。
        /// 一件都没挂时返回 <see cref="IntakeInstall.None"/>（Present=false，上层走自带口径）。
        /// </summary>
        public static IntakeInstall For(Part enginePart, TechLevel tech, double alt, double mach,
                                        double maxDistance = MaxDistance)
        {
            List<ModuleJetForgeIntake> ms = Near(enginePart, maxDistance);
            if (ms.Count == 0) return IntakeInstall.None;

            List<IntakeUnit> units = new List<IntakeUnit>(ms.Count);
            for (int i = 0; i < ms.Count; i++) units.Add(UnitOf(ms[i]));
            return IntakeInstall.Aggregate(units, tech, alt, mach);
        }

        /// <summary>
        /// 装机指纹：附近那几件进气道是谁、各是什么参数。
        /// 发动机每帧拿它跟上次的比，变了就把性能网格标脏——装/拆/改一件进气道
        /// 都得让发动机重新构表，否则飞行中读到的还是旧表。
        /// </summary>
        public static string Stamp(Part enginePart, double maxDistance = MaxDistance)
        {
            List<ModuleJetForgeIntake> ms = Near(enginePart, maxDistance);
            if (ms.Count == 0) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ms.Count; i++)
            {
                ModuleJetForgeIntake m = ms[i];
                IntakeSpec sp = m.ResolvedSpec;
                sb.Append(m.part.flightID).Append(':').Append((int)sp.Kind).Append('|')
                  .Append(m.CaptureDiameter.ToString("R")).Append('|')
                  .Append(sp.ThroatRatio.ToString("R")).Append('|')
                  .Append(sp.FaceMachDesign.ToString("R")).Append('|')
                  .Append(sp.BleedFrac.ToString("R")).Append('|')
                  .Append(sp.LipRadius.ToString("R")).Append('|')
                  .Append(sp.DuctBendDeg.ToString("R")).Append('|')
                  .Append(m.FaceDiameter.ToString("R")).Append(';');
            }
            return sb.ToString();
        }

        /// <summary>这件进气道在喂几台发动机（给进气道面板显示"我到底接没接上"）。</summary>
        public static int EnginesFedBy(Part intakePart, double maxDistance = MaxDistance)
        {
            if (intakePart == null || intakePart.vessel == null) return 0;
            int n = 0;
            double max2 = maxDistance * maxDistance;
            List<Part> parts = intakePart.vessel.parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p == intakePart) continue;
                if (p.FindModuleImplementing<ModuleJetForgeEngine>() == null) continue;
                if ((p.transform.position - intakePart.transform.position).sqrMagnitude <= max2) n++;
            }
            return n;
        }
    }
}