using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>一种燃料的热力口径。</summary>
    public struct FuelSpec
    {
        /// <summary>资源名（KSP 里那个 <c>RESOURCE_DEFINITION</c> 的 name）。</summary>
        public string Name;
        /// <summary>低热值 J/kg。</summary>
        public double Lhv;
        /// <summary>密度 kg/单位（RealFuels 的燃料按升算，所以 1 单位≈1 L）。</summary>
        public double DensityKgPerUnit;
        /// <summary>一句人话，面板与自检里显示。</summary>
        public string Note;

        public FuelSpec(string name, double lhv, double densityKgPerUnit, string note)
        {
            Name = name; Lhv = lhv; DensityKgPerUnit = densityKgPerUnit; Note = note;
        }

        public bool IsValid { get { return !string.IsNullOrEmpty(Name) && Lhv > 1.0e5; } }
    }

    /// <summary>
    /// 燃料目录：名字 → 热值 / 密度。
    ///
    /// 为什么要有这张表：我们的模型里"油耗"是**质量流量**（kg/s），能量来自 `Gas.LhvJet`。
    /// 换燃料不是换个名字，是换这两件事——液氢 120 MJ/kg 比煤油 43 MJ/kg 高近三倍，
    /// 同一个 T4 只要三分之一的油量。装 RealFuels 时它的燃料在 KSP 里是普通资源
    /// （只是按体积计），所以我们不去猜 RealFuels 的内部结构：
    /// 看船上/资源库里**有哪个名字**，按名字查表，查不到就老实退回煤油。
    ///
    /// 这张表是纯数据、不含 Unity 依赖，所以回归工程能直接测。
    /// </summary>
    public static class FuelCatalog
    {
        /// <summary>没有 RealFuels 时的燃料名（KSP 原版喷气燃料）。</summary>
        public const string StockName = "LiquidFuel";

        private static readonly FuelSpec[] Known =
        {
            new FuelSpec("Kerosene",        43.0e6, 0.80, "煤油（RealFuels 常用名）"),
            new FuelSpec("RP-1",            43.1e6, 0.81, "RP-1 精炼煤油"),
            new FuelSpec("LiquidFuel",      43.0e6, 0.80, "KSP 原版喷气燃料"),
            new FuelSpec("AvGas",           43.5e6, 0.72, "航空汽油"),
            new FuelSpec("Methane",         50.0e6, 0.42, "液态甲烷"),
            new FuelSpec("LqdMethane",      50.0e6, 0.42, "液态甲烷（RealFuels 命名）"),
            new FuelSpec("LqdHydrogen",    120.0e6, 0.07, "液氢：热值最高、密度最低，油箱会大得离谱"),
            new FuelSpec("Aviadvigatel",    43.0e6, 0.80, "老存档/自定义燃料名兜底"),
        };

        /// <summary>都查不到时用的那一档。</summary>
        public static FuelSpec Fallback { get { return new FuelSpec(StockName, Gas.LhvJetBaseline, 0.80, "查不到燃料名，按煤油算"); } }

        /// <summary>按名字查（大小写不敏感）。</summary>
        public static bool TryGet(string name, out FuelSpec spec)
        {
            spec = Fallback;
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < Known.Length; i++)
            {
                if (string.Equals(Known[i].Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    spec = Known[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 从一堆可用资源名里挑一种燃料。
        ///
        /// 优先级就是表里那个顺序：煤油 → RP-1 → 原版 → 汽油 → 甲烷 → 液氢。
        /// 理由：这是**喷气发动机**，能烧煤油就别烧液氢（液氢的油箱体积是煤油的 11 倍，
        /// 换上去飞机直接变成飞不动的气球）。玩家真想烧液氢，就把煤油卸掉。
        /// </summary>
        public static FuelSpec Pick(IList<string> available, out bool recognised)
        {
            recognised = false;
            if (available == null || available.Count == 0) return Fallback;
            for (int k = 0; k < Known.Length; k++)
            {
                for (int i = 0; i < available.Count; i++)
                {
                    if (string.Equals(Known[k].Name, (available[i] ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        recognised = true;
                        return Known[k];
                    }
                }
            }
            return Fallback;
        }

        /// <summary>质量流量（kg/s）→ 资源单位流量（单位/s）。RealFuels 按体积装油，所以这一步必须换。</summary>
        public static double UnitsPerSecond(FuelSpec spec, double kgPerSecond)
        {
            if (!spec.IsValid || spec.DensityKgPerUnit <= 1e-9) return kgPerSecond / 0.80;
            return kgPerSecond / spec.DensityKgPerUnit;
        }

        /// <summary>资源单位流量 → 质量流量。</summary>
        public static double KgPerSecond(FuelSpec spec, double unitsPerSecond)
        {
            if (!spec.IsValid || spec.DensityKgPerUnit <= 1e-9) return unitsPerSecond * 0.80;
            return unitsPerSecond * spec.DensityKgPerUnit;
        }
    }
}