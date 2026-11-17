using System;

namespace JetForge.Core
{
    /// <summary>
    /// 原版进气道（<c>ModuleResourceIntake</c>）与缩放 mod 的换算。
    ///
    /// 原版那套和我们的进气道模型不是同一个口径：
    /// · 原版只认一个 <c>area</c>（m²，捕获面积），没有喉道、没有面马赫、没有恢复系数曲线，
    ///   它的"性能"是 KSP 内部按 area 和 <c>machLimit</c> 直接给的；
    /// · 我们的解算要三块面积（捕获 / 喉道 / 发动机面）+ 一个型式。
    ///
    /// 所以这里做的是**一次诚实的换算**，不是假装两者的物理一样：
    /// · 捕获面积 = area × 缩放系数²（缩放 mod 缩的是线尺寸，面积按平方走）；
    /// · 按轴对称处理（原版进气道基本都是轴对称或皮托式，喉道几乎是全开）；
    /// · 喉道比 0.90 —— 比我们自己的轴对称缺省 0.85 略大，因为原版那类进气道
    ///   没有内压缩段，画面上就是一截短管；
    /// · <c>machLimit</c> 原样带上：超过它原版就不给进气了，我们也别替它硬撑。
    ///   注意这个 KSP 版本里真字段叫 <c>intakeSpeed</c>（m/s），换算见 <see cref="SpeedToMach"/>。
    ///
    /// 这个文件只做算术，不碰 Unity / KSP 类型，所以能在回归里直接验。
    /// </summary>
    public static class StockIntakeBridge
    {
        /// <summary>原版进气道在捕获面积之外的喉道收缩比。</summary>
        public const double DefaultThroatRatio = 0.90;

        /// <summary>缺省迎面马赫（原版不填，取我们皮托式的那个 0.45 太保守，用 0.50）。</summary>
        public const double DefaultFaceMach = 0.50;

        /// <summary>海平面标准声速（m/s）。原版给的是 m/s，我们比的是马赫，只能在这里换算。</summary>
        public const double SeaLevelSoundSpeed = 340.29;

        /// <summary>
        /// m/s → 马赫。
        ///
        /// 原版 <c>ModuleResourceIntake.intakeSpeed</c> 的单位是 **m/s**（比的是真空速），
        /// 不是马赫数。我们的解算全程用马赫，所以这里必须换算一次。
        /// 用海平面声速意味着高空会偏保守（11 km 处 4 马赫只相当于 295 m/s，
        /// 而原版允许到 400 m/s）——宁可早一点不给气，也不要凭空多给。
        /// </summary>
        public static double SpeedToMach(double speedMS)
        {
            if (double.IsNaN(speedMS) || speedMS <= 0.0) return 0.0;
            return speedMS / SeaLevelSoundSpeed;
        }

        /// <summary>换算后的捕获面积（m²）。行不通时返回 0。</summary>
        public static double CaptureAreaOf(double area, double scale)
        {
            if (double.IsNaN(area) || double.IsNaN(scale)) return 0.0;
            if (area <= 0.0) return 0.0;
            double s = scale > 1e-6 ? scale : 1.0;      // 缩放系数非法时按原件算
            return area * s * s;
        }

        /// <summary>换算后的捕获直径（m）。</summary>
        public static double CaptureDiameterOf(double area, double scale)
        {
            double a = CaptureAreaOf(area, scale);
            return a > 0.0 ? Math.Sqrt(4.0 * a / Math.PI) : 0.0;
        }

        /// <summary>
        /// 把一件原版进气道换成我们的 <see cref="IntakeSpec"/>。
        /// <paramref name="faceDiameter"/> 是发动机进口直径，用来定"面"有多大（0 = 由喉道反推）。
        /// </summary>
        public static IntakeSpec SpecOf(double area, double scale, double machLimit)
        {
            IntakeSpec sp = new IntakeSpec();
            sp.Kind = IntakeKind.Axial;
            sp.CaptureDiameter = CaptureDiameterOf(area, scale);
            sp.ThroatRatio = DefaultThroatRatio;
            sp.FaceMachDesign = DefaultFaceMach;
            sp.BleedFrac = 0.0;
            return sp;
        }

        /// <summary>
        /// 一件原版进气道 → 合成口径要的最小信息。
        /// <paramref name="machLimit"/> &gt; 0 时超过这个马赫就不算它供气（原版就是这么干的）。
        /// </summary>
        public static IntakeUnit UnitOf(double area, double scale, string name, double faceDiameter,
                                        double machLimit = 0.0)
        {
            double capD = CaptureDiameterOf(area, scale);
            if (capD <= 0.0) return new IntakeUnit(new IntakeSpec(), 0.0, name ?? "原版进气道", 0.0);

            IntakeSpec sp = SpecOf(area, scale, machLimit);
            double face = faceDiameter > 0.0 ? faceDiameter : Math.Max(sp.CaptureDiameter * DefaultThroatRatio, 0.05);
            return new IntakeUnit(sp, face, string.IsNullOrEmpty(name) ? "原版进气道" : name,
                                  machLimit > 0.0 ? machLimit : 0.0);
        }

        /// <summary>这件原版进气道在这个马赫下还算不算在供气。</summary>
        public static bool SuppliesAt(double machLimit, double mach)
        {
            if (machLimit <= 0.0) return true;           // 没填上限 = 不限
            if (double.IsNaN(mach)) return false;
            return mach <= machLimit * 1.01;             // 留 1% 余量，别在边界上抖
        }

        /// <summary>面板/日志用的一句话。</summary>
        public static string Describe(double area, double scale, double machLimit)
        {
            double capA = CaptureAreaOf(area, scale);
            if (capA <= 0.0) return "原版进气道：面积非法";
            return string.Format("原版进气道：area {0:F3} m² × 缩放 {1:F2} → 捕获 Ø{2:F3} m（{3:F3} m²）｜喉道比 {4:F2}｜马赫上限 {5}",
                area, scale <= 1e-6 ? 1.0 : scale, CaptureDiameterOf(area, scale), capA,
                DefaultThroatRatio, machLimit > 0.0 ? machLimit.ToString("F2") : "无");
        }
    }
}