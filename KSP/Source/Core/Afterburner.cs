using System;

namespace JetForge.Core
{
    /// <summary>加力为什么不着。顺序即判据顺序：先看命令，再看贫富油，最后看压力。</summary>
    public enum AbLightStatus
    {
        Off,          // 玩家没开
        Lit,          // 正常点着
        TooLean,      // 油太少：掺混后低于贫油熄火极限
        TooRich,      // 油太多：富油吹熄（真机上是"放炮"然后灭）
        LowPressure   // 燃烧室压力太低：高原/高空点不着
    }

    public struct AbResult
    {
        public AbLightStatus Status;
        public double Far;          // 加力段油气比（相对主流空气质量）
        public double DuctKPa;      // 加力段压力估计（kPa）
        public string Note;         // 给人看的一句话

        public bool Lit { get { return Status == AbLightStatus.Lit; } }
    }

    /// <summary>
    /// 加力点火边界。此前模型里只要有油就一定点着——玩家一路拉到 25 km 按加力照样推，
    /// 而真机在高空加力会点不着（压力太低）或用多了直接把火吹熄（富油）。
    ///
    /// 三个边界都是**量级拟合**，不是燃烧化学：
    ///  · 贫油熄火 FAR ≈ 0.004（约当量比 0.06，火焰留不住）
    ///  · 富油吹熄 FAR ≈ 0.065（约当量比 0.95，再高就缺氧）
    ///  · 加力段压力低于 ≈25 kPa 点不着（真机加力高度上限大致 16~19 km，按这里的压力模型换算就是 25 kPa）
    /// </summary>
    public static class AfterburnerLight
    {
        public const double FarLean = 0.004;
        public const double FarRich = 0.065;
        public const double MinDuctKPa = 25.0;

        /// <summary>加力段压力 ≈ 环境压力 × 该系数。运行中的核心机喷管落压比大致 1.5~3，取 2.0。</summary>
        public const double DuctOverAmbient = 2.0;

        /// <summary>玩家没直接给油气比时，按加力形式取缺省值（与 Cycle.AbTypes 一致）。</summary>
        public static double DefaultFar(AfterburnerSpec ab)
        {
            switch (ab.Kind)
            {
                case AfterburnerKind.SprayRing: return 0.040;
                case AfterburnerKind.Dump: return 0.055;
                default: return 0.030;
            }
        }

        /// <summary>实际进燃烧室的油气比：玩家拧了喷油量就用它，否则按形式缺省。</summary>
        public static double EffectiveFar(AfterburnerSpec ab)
        {
            return ab.FuelRatio > 0.0 ? ab.FuelRatio : DefaultFar(ab);
        }

        public static AbResult Check(EngineDesignData d, double alt, double mach, bool commanded)
        {
            AbResult r = new AbResult();
            if (d == null || d.Afterburner == null || !d.Afterburner.Enabled)
            {
                r.Status = AbLightStatus.Off;
                r.Note = "这台没配加力";
                return r;
            }
            if (!commanded)
            {
                r.Status = AbLightStatus.Off;
                r.Note = "加力关";
                return r;
            }

            r.Far = EffectiveFar(d.Afterburner);

            double pAmb, tAmb;
            Gas.Isa(alt, out pAmb, out tAmb);
            // 加力段压力：环境压力 × 2（核心机喷管落压比的量级），再按马赫抬高冲压。
            double ram = 1.0 + 0.2 * mach * mach;
            r.DuctKPa = pAmb * DuctOverAmbient * Math.Pow(ram, 3.5) / 1000.0;

            if (r.Far < FarLean)
            {
                r.Status = AbLightStatus.TooLean;
                r.Note = string.Format("油气比 {0:F4} 低于贫油熄火极限 {1:F3}，火焰留不住", r.Far, FarLean);
                return r;
            }
            if (r.Far > FarRich)
            {
                r.Status = AbLightStatus.TooRich;
                r.Note = string.Format("油气比 {0:F4} 高于富油吹熄极限 {1:F3}，会把火吹灭", r.Far, FarRich);
                return r;
            }
            if (r.DuctKPa < MinDuctKPa)
            {
                r.Status = AbLightStatus.LowPressure;
                r.Note = string.Format("加力段只有 {0:F1} kPa（低于 {1:F0} kPa 点不着），高度 {2:F0} m 太高了",
                    r.DuctKPa, MinDuctKPa, alt);
                return r;
            }

            r.Status = AbLightStatus.Lit;
            r.Note = string.Format("油气比 {0:F4}，加力段 {1:F0} kPa", r.Far, r.DuctKPa);
            return r;
        }

        /// <summary>这台机器在当前形式下能点火的高度上限（静止大气，供界面提示用）。</summary>
        public static double CeilingMeters(EngineDesignData d, double mach)
        {
            double lo = 0.0, hi = 30000.0;
            for (int i = 0; i < 40; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Check(d, mid, mach, true).Lit) lo = mid; else hi = mid;
            }
            return lo;
        }
    }
}