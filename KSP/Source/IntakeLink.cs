using System;
using System.Collections.Generic;
using System.Reflection;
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
    ///
    /// **原版进气道也算数**：原版那类零件（<c>ModuleResourceIntake</c>）没有我们的参数，
    /// 但有面积和马赫上限，换算见 <see cref="StockIntakeBridge"/>。用了 TweakScale 之类
    /// 缩放 mod 的也照样认——缩放系数按模块反射读，不硬依赖任何一个 mod 的程序集。
    /// </summary>
    public static class IntakeLink
    {
        /// <summary>算"接上"的最大距离（米）。大约是一个机身段的长度。</summary>
        public const double MaxDistance = 12.0;

        /// <summary>把一件进气道包成合计口径要的最小信息。</summary>
        public static IntakeUnit UnitOf(ModuleJetForgeIntake m)
        {
            return new IntakeUnit(m.Spec, m.FaceDiameter, m.DisplayName, 0.0, m.length);
        }

        /// <summary>某台发动机附近装着的我们自己的进气道（按距离由近到远排序）。</summary>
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
            // 近的先算：合计是加权平均，顺序不影响数值，但"最近的先"能让读数的解释更直观。
            found.Sort(delegate (ModuleJetForgeIntake a, ModuleJetForgeIntake b)
            {
                double da = (a.part.transform.position - enginePart.transform.position).sqrMagnitude;
                double db = (b.part.transform.position - enginePart.transform.position).sqrMagnitude;
                return da.CompareTo(db);
            });
            return found;
        }

        /// <summary>
        /// 附近所有算得上进气道的零件：我们自己的 + 原版（含被缩放 mod 改过尺寸的）。
        /// 顺序按距离由近到远——加权平均不看顺序，但告警列表读起来是这个顺序。
        /// </summary>
        public static List<IntakeUnit> UnitsOf(Part enginePart, double maxDistance = MaxDistance)
        {
            List<IntakeUnit> units = new List<IntakeUnit>();
            if (enginePart == null || enginePart.vessel == null) return units;

            double max2 = maxDistance * maxDistance;
            List<Part> near = new List<Part>();
            List<Part> parts = enginePart.vessel.parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p == enginePart) continue;
                if ((p.transform.position - enginePart.transform.position).sqrMagnitude > max2) continue;
                near.Add(p);
            }
            near.Sort(delegate (Part a, Part b)
            {
                double da = (a.transform.position - enginePart.transform.position).sqrMagnitude;
                double db = (b.transform.position - enginePart.transform.position).sqrMagnitude;
                return da.CompareTo(db);
            });

            for (int i = 0; i < near.Count; i++)
            {
                Part p = near[i];
                ModuleJetForgeIntake m = p.FindModuleImplementing<ModuleJetForgeIntake>();
                if (m != null) { units.Add(UnitOf(m)); continue; }

                IntakeUnit su;
                if (TryStockUnit(p, enginePart, out su)) units.Add(su);
            }
            return units;
        }

        /// <summary>
        /// 一件原版进气道 → 我们的口径。不是进气道、或者面积读不出来就返回 false。
        /// 面积/马赫上限都用反射读，字段名在版本之间改过也无所谓。
        /// </summary>
        public static bool TryStockUnit(Part p, Part enginePart, out IntakeUnit unit)
        {
            unit = new IntakeUnit();
            if (p == null) return false;
            ModuleResourceIntake mri = p.FindModuleImplementing<ModuleResourceIntake>();
            if (mri == null) return false;

            // 只认吸空气的：原版还有吸 IntakeAtm / 其他资源的，那些不喂喷气发动机。
            string res = StringField(mri, "resourceName");
            if (!string.IsNullOrEmpty(res) && res != "IntakeAir" && res != "IntakeAtm") return false;

            double area = FloatField(mri, "area", 0.0);
            if (area <= 0.0) area = FloatField(mri, "unitScalar", 0.0);
            if (area <= 0.0) return false;

            // 速度上限：这个 KSP 版本里 ModuleResourceIntake 的字段是 **intakeSpeed**，
            // 单位 m/s，不是马赫（自检会把这几个真字段名打进 selftest.log 核对）。
            // 早先按 machLimit 读，字段根本不存在 → 静默变成"没有上限"，
            // 表现是装了原版进气道以后发动机到了原版该断气的速度还在吃气。
            // machLimit（马赫）/ maxIntakeSpeed（m/s）留着兜 mod 的改版。
            double machLimit = 0.0;
            double speedMS = FloatField(mri, "intakeSpeed", 0.0);
            if (speedMS > 0.0) machLimit = StockIntakeBridge.SpeedToMach(speedMS);
            if (machLimit <= 0.0) machLimit = FloatField(mri, "machLimit", 0.0);
            if (machLimit <= 0.0) machLimit = StockIntakeBridge.SpeedToMach(FloatField(mri, "maxIntakeSpeed", 0.0));

            double scale = PartScaleOf(p);
            string name = p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.title) ? p.partInfo.title : p.partName;

            // 出口直径按发动机面来：原版进气道是"送多少算多少"，不限制发动机进口尺寸。
            double face = 0.0;
            ModuleJetForgeEngine eng = enginePart != null ? enginePart.FindModuleImplementing<ModuleJetForgeEngine>() : null;
            if (eng != null && eng.Design != null) face = eng.Design.EngineFaceDiameter();

            unit = StockIntakeBridge.UnitOf(area, scale, name, face, machLimit);
            return unit.Spec != null && unit.Spec.CaptureDiameter > 0.0;
        }

        /// <summary>
        /// 这台发动机在 (alt, mach) 上接到的进气道合计口径。
        /// 一件都没挂时返回 <see cref="IntakeInstall.None"/>（Present=false，上层走自带口径）。
        /// </summary>
        public static IntakeInstall For(Part enginePart, TechLevel tech, double alt, double mach,
                                        double maxDistance = MaxDistance)
        {
            List<IntakeUnit> units = UnitsOf(enginePart, maxDistance);
            if (units.Count == 0) return IntakeInstall.None;
            return IntakeInstall.Aggregate(units, tech, alt, mach);
        }

        /// <summary>
        /// 装机指纹：附近那几件进气道是谁、各是什么参数。
        /// 发动机每帧拿它跟上次的比，变了就把性能网格标脏——装/拆/改一件进气道
        /// 都得让发动机重新构表，否则飞行中读到的还是旧表。
        /// </summary>
        public static string Stamp(Part enginePart, double maxDistance = MaxDistance)
        {
            if (enginePart == null || enginePart.vessel == null) return "";
            List<IntakeUnit> units = UnitsOf(enginePart, maxDistance);
            if (units.Count == 0) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < units.Count; i++)
            {
                IntakeUnit u = units[i];
                IntakeSpec sp = u.Spec ?? new IntakeSpec();
                sb.Append((int)sp.Kind).Append('|')
                  .Append(sp.CaptureDiameter.ToString("R")).Append('|')
                  .Append(sp.ThroatRatio.ToString("R")).Append('|')
                  .Append(sp.FaceMachDesign.ToString("R")).Append('|')
                  .Append(sp.BleedFrac.ToString("R")).Append('|')
                  .Append(sp.LipRadius.ToString("R")).Append('|')
                  .Append(sp.DuctBendDeg.ToString("R")).Append('|')
                  .Append(u.FaceDiameter.ToString("R")).Append('|')
                  .Append(u.MaxMach.ToString("R")).Append(';');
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

        // ---- 缩放 mod 与反射读字段 -------------------------------------------------

        /// <summary>
        /// 零件被缩放 mod 改过多少倍。找不到任何缩放模块就是 1.0。
        /// 只按名字找 `currentScale` / `scaleFactor` / `scale`，不引用任何 mod 的程序集
        /// （TweakScale 没装、装了别的、版本改字段，都不该让这里崩）。
        /// </summary>
        public static double PartScaleOf(Part p)
        {
            if (p == null) return 1.0;
            for (int i = 0; i < p.Modules.Count; i++)
            {
                PartModule m = p.Modules[i];
                if (m == null) continue;
                string cn = m.ClassName;
                if (string.IsNullOrEmpty(cn)) cn = m.GetType().Name;
                if (cn.IndexOf("TweakScale", StringComparison.OrdinalIgnoreCase) < 0 &&
                    cn.IndexOf("Scale", StringComparison.OrdinalIgnoreCase) < 0) continue;

                double v = NumberMember(m, "currentScale");
                if (v > 0.0) return v;
                v = NumberMember(m, "scaleFactor");
                if (v > 0.0) return v;
                v = NumberMember(m, "scale");
                if (v > 0.0) return v;
            }
            return 1.0;
        }

        private static double NumberMember(object o, string name)
        {
            if (o == null) return 0.0;
            Type t = o.GetType();
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null)
            {
                object v = f.GetValue(o);
                if (v is float) return (float)v;
                if (v is double) return (double)v;
                if (v is int) return (int)v;
            }
            PropertyInfo pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanRead)
            {
                object v = pr.GetValue(o, null);
                if (v is float) return (float)v;
                if (v is double) return (double)v;
                if (v is int) return (int)v;
            }
            return 0.0;
        }

        private static double FloatField(object o, string name, double fallback)
        {
            double v = NumberMember(o, name);
            return v > 0.0 ? v : fallback;
        }

        private static string StringField(object o, string name)
        {
            if (o == null) return null;
            FieldInfo f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f == null) return null;
            object v = f.GetValue(o);
            return v as string;
        }
    }
}