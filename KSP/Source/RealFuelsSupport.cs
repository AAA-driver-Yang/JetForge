using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge.KSP
{
    /// <summary>
    /// RealFuels 自动检测与燃料切换。
    ///
    /// 为什么"自动"就够了：装了 RealFuels 的存档里，喷气燃料就不再叫 LiquidFuel，
    /// 而叫 Kerosene / RP-1 / LqdHydrogen 这些按体积计的燃料。我们不去依赖它的类
    /// （那会让编译绑死在一个具体版本上），只看两件事实：
    ///
    /// ① 船上的资源库里有哪个燃料名 —— 用它当"玩家想烧什么"；
    /// ② 那名字对应的热值与密度 —— <see cref="FuelCatalog"/> 里的表。
    ///
    /// 换燃料要动两处，少一处就是错：
    /// · `Gas.LhvJet`：热值一变，同样 T4 需要的油量就变（液氢只要煤油的三分之一）；
    /// · 发动机的资源名：不然烧的是瓶里没有的东西，原版那层会报"缺资源"。
    /// 质量流量口径不变（原版 `maxFuelFlow` 就是 t/s 的质量口径），所以推力链路不用改。
    /// </summary>
    public static class RealFuelsSupport
    {
        /// <summary>装没装 RealFuels。只认程序集名，不认类型名——版本之间类名会改。</summary>
        public static bool Present
        {
            get
            {
                if (_present.HasValue) return _present.Value;
                bool found = false;
                try
                {
                    for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
                    {
                        string n = AssemblyLoader.loadedAssemblies[i].name ?? "";
                        if (n.IndexOf("RealFuels", StringComparison.OrdinalIgnoreCase) >= 0) { found = true; break; }
                    }
                }
                catch { found = false; }
                _present = found;
                return found;
            }
        }

        private static bool? _present;

        /// <summary>上一次选定的燃料（没装 RealFuels 时是 LiquidFuel）。</summary>
        public static FuelSpec Current = FuelCatalog.Fallback;

        /// <summary>判定结果给面板/日志用的一句话。</summary>
        public static string Note = "没装 RealFuels，按原版燃料算";

        /// <summary>
        /// 初始化：选燃料、改热值。可以重复调用（每台发动机 OnStart 都会调一次），
        /// 只在 RealFuels 真在的时候才动手。
        /// </summary>
        public static void Initialize()
        {
            if (!Present)
            {
                if (Current.Name != FuelCatalog.StockName) Current = FuelCatalog.Fallback;
                Gas.Lhv = Gas.LhvJetBaseline;
                Note = "没装 RealFuels，按原版燃料算";
                return;
            }

            List<string> names = AvailableFuelNames();
            bool recognised;
            FuelSpec spec = FuelCatalog.Pick(names, out recognised);
            Current = spec;
            // 热值进物理：油气比、T4、油耗全都跟着它走。
            Gas.Lhv = spec.IsValid ? spec.Lhv : Gas.LhvJetBaseline;
            Note = recognised
                ? string.Format("RealFuels：烧 {0}（热值 {1:F1} MJ/kg，密度 {2:F2} kg/L）", spec.Name, spec.Lhv / 1e6, spec.DensityKgPerUnit)
                : string.Format("RealFuels 在，但没找到认得的燃料（只有 {0}），按煤油算", names.Count == 0 ? "无" : string.Join("/", names.ToArray()));
        }

        /// <summary>
        /// 船上资源库里出现的、我们认得的燃料名。
        ///
        /// 不看零件 cfg：RealFuels 切换燃料是在飞行前改 cfg 的，我们读到的可能是旧值。
        /// 资源库是"这艘船现在真能装什么"的权威。
        /// </summary>
        public static List<string> AvailableFuelNames()
        {
            List<string> names = new List<string>();
            try
            {
                if (PartResourceLibrary.Instance == null || PartResourceLibrary.Instance.resourceDefinitions == null) return names;
                foreach (PartResourceDefinition def in PartResourceLibrary.Instance.resourceDefinitions)
                {
                    if (def == null || string.IsNullOrEmpty(def.name)) continue;
                    FuelSpec probe;
                    if (FuelCatalog.TryGet(def.name, out probe) && probe.IsValid)
                    {
                        if (!names.Contains(def.name)) names.Add(def.name);
                    }
                }
            }
            catch { }
            return names;
        }

        /// <summary>
        /// 把一台发动机的燃料资源换成选定的那种。
        ///
        /// 只改名字不改比例：我们的 `maxFuelFlow` 是质量口径，同质量的热值差异已经在
        /// `Gas.LhvJet` 里算过一遍了，这里再动比例就会算两遍。
        /// 失败不抛——换不了就继续烧原来的，日志里留一句，别让一台发动机拖垮整艘船。
        /// </summary>
        public static bool ApplyTo(Part part)
        {
            if (part == null || !Present) return false;
            if (!Current.IsValid || Current.Name == FuelCatalog.StockName) return false;
            bool touched = false;
            try
            {
                ModuleEngines eng = part.FindModuleImplementing<ModuleEngines>();
                if (eng == null || eng.propellants == null) return false;
                for (int i = 0; i < eng.propellants.Count; i++)
                {
                    Propellant p = eng.propellants[i];
                    if (p == null) continue;
                    // 只换"喷气燃料"那一项：IntakeAir 之类的进气资源不能动。
                    if (string.Equals(p.name, FuelCatalog.StockName, StringComparison.OrdinalIgnoreCase))
                    {
                        p.name = Current.Name;
                        touched = true;
                    }
                }
                if (touched)
                {
                    // 原版缓存的推进剂质量/流量是按旧资源算的，得让它重算。
                    // 这个名字在不同 KSP 版本里一会儿在 ModuleEngines、一会儿在它的 resHandler 上，
                    // 而且可能是 internal —— 所以用反射试一遍，找不到就算了（下一帧它自己也会重算）。
                    RefreshPropellantCache(eng);
                    Note = string.Format("RealFuels：{0} 已换成 {1}", part.partInfo != null ? part.partInfo.title : part.partName, Current.Name);
                }
            }
            catch (Exception e) { Note = "换燃料失败（继续烧原来的）：" + e.Message; }
            return touched;
        }

        /// <summary>
        /// 让原版重算推进剂缓存。名字与访问级别随 KSP 版本变，所以反射试几个位置：
        /// 先试 <see cref="ModuleEngines"/> 自己，再试它的 <c>resHandler</c>。都找不到就静默跳过——
        /// 下一帧原版自己也会按新的 propellants 重算，最坏是慢一帧。
        /// </summary>
        private static void RefreshPropellantCache(ModuleEngines eng)
        {
            try
            {
                const System.Reflection.BindingFlags F =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                System.Reflection.MethodInfo m = eng.GetType().GetMethod("UpdatePropellantMass", F);
                if (m != null && m.GetParameters().Length == 0) { m.Invoke(eng, null); return; }
                object rh = null;
                System.Reflection.FieldInfo fi = eng.GetType().GetField("resHandler", F);
                if (fi != null) rh = fi.GetValue(eng);
                if (rh == null) return;
                m = rh.GetType().GetMethod("UpdatePropellantMass", F);
                if (m != null && m.GetParameters().Length == 0) m.Invoke(rh, null);
            }
            catch { }
        }

        /// <summary>给面板读的一行字。</summary>
        public static string Describe()
        {
            return string.Format("{0}｜热值 {1:F1} MJ/kg", Note, Gas.LhvJet / 1e6);
        }
    }
}