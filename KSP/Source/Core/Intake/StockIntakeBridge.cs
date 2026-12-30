using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>
    /// 原版进气道（<c>ModuleResourceIntake</c>）与缩放 mod 的换算。
    ///
    /// 已知的 Squad 零件按内部名称和运行时 area 换算，保留原版 machCurve。
    /// intakeSpeed 表示低速吸气速度，不是飞行速度上限。
    /// 未知零件仍按外形和配置取小值，避免误把整段机身当作开口。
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
        /// 通用换算基准来自 Mk1 进气机身的 0.39 m² 与声明 area 0.0061。
        /// </summary>
        public const double KspAreaToPhysical = 64.0;

        /// <summary>小于这个口径（米）就不认为量到了外形，退回 cfg 面积。</summary>
        public const double MinMouthDiameter = 0.05;

        /// <summary>
        /// m/s → 马赫。**只给修过 cfg 的 mod 用**（它们真填了 m/s 为单位的上限字段）。
        /// 原版的 <c>intakeSpeed</c> 千万别往这里喂，它根本不是上限，见类注释。
        /// </summary>
        public static double SpeedToMach(double speedMS)
        {
            if (double.IsNaN(speedMS) || speedMS <= 0.0) return 0.0;
            return speedMS / SeaLevelSoundSpeed;
        }

        /// <summary>
        /// 换算后的捕获面积（m²）。两个口径都算出来，**取小的那个**。
        ///
        /// <paramref name="mouthDiameter"/> 是**已经算过缩放**的唇口直径（外形包围盒量出来的
        /// 就是这个数）；<paramref name="areaKps"/> 是 cfg 里那个游戏口径的面积，
        /// 不乘缩放平方（原版件的 rescaleFactor 已经含在它对应的尺寸里，见下）。
        /// </summary>
        public static double PhysicalCaptureArea(double areaKps, double scale, double mouthDiameter)
        {
            double fromMouth = 0.0;
            if (mouthDiameter > MinMouthDiameter && !double.IsNaN(mouthDiameter))
                fromMouth = Math.PI * 0.25 * mouthDiameter * mouthDiameter;

            double fromCfg = 0.0;
            if (!double.IsNaN(areaKps) && areaKps > 0.0)
            {
                // area 是运行时读数，缩放模组可能已经改过，不再乘缩放平方。
                fromCfg = areaKps * KspAreaToPhysical;
            }

            if (fromMouth > 0.0 && fromCfg > 0.0) return Math.Min(fromMouth, fromCfg);
            if (fromMouth > 0.0) return fromMouth;
            return fromCfg;
        }

        /// <summary>换算后的捕获直径（m）。</summary>
        public static double CaptureDiameterOf(double areaKps, double scale, double mouthDiameter)
        {
            double a = PhysicalCaptureArea(areaKps, scale, mouthDiameter);
            return a > 0.0 ? Math.Sqrt(4.0 * a / Math.PI) : 0.0;
        }

        /// <summary>把一件原版进气道换成我们的 <see cref="IntakeSpec"/>。</summary>
        public static IntakeSpec SpecOf(double areaKps, double scale, double mouthDiameter)
        {
            IntakeSpec sp = new IntakeSpec();
            sp.Kind = IntakeKind.Axial;
            sp.CaptureDiameter = CaptureDiameterOf(areaKps, scale, mouthDiameter);
            sp.ThroatRatio = DefaultThroatRatio;
            sp.FaceMachDesign = DefaultFaceMach;
            return sp;
        }

        /// <summary>
        /// 一件原版进气道 → 合成口径要的最小信息。
        /// <paramref name="machLimit"/> 只有修过 cfg 的 mod 才有（0 = 不限，原版全是 0）。
        /// </summary>
        public static IntakeUnit UnitOf(double areaKps, double scale, string name, double faceDiameter,
                                        double mouthDiameter = 0.0,
                                        Func<double, double> supply = null, string supplyStamp = "",
                                        double machLimit = 0.0)
        {
            IntakeSpec sp = SpecOf(areaKps, scale, mouthDiameter);
            double face = faceDiameter > 0.0 ? faceDiameter : Math.Max(sp.CaptureDiameter * DefaultThroatRatio, 0.05);
            return new IntakeUnit(sp, face, string.IsNullOrEmpty(name) ? Loc.T("原版进气道", "Stock intake") : name,
                                  machLimit > 0.0 ? machLimit : 0.0, 0.0, supply, supplyStamp);
        }

        // Calibrate a size-1 circular intake to 0.48 m² of effective capture.
        // Stock area ratios and Mach curves still distinguish the other parts.
        // Mesh bounds include the fuselage on some parts and only the thin side
        // of the opening on others. Use the live area once, including mod edits.
        private const double StockAreaFactor = 0.48 / 0.006;
        internal static bool StockKind(string id, out IntakeKind kind)
        {
            kind = IntakeKind.Axial;
            switch (id)
            {
                case "shockConeIntake":
                    kind = IntakeKind.Cone; return true;
                case "ramAirIntake":
                case "IntakeRadialLong":
                case "radialEngineBody":
                case "MK1IntakeFuselage":
                    kind = IntakeKind.Ramp; return true;
                case "CircularIntake":
                case "miniIntake":
                case "airScoop":
                case "nacelleBody":
                case "turboFanSize2":
                    return true;
                default:
                    return false;
            }
        }

        internal static IntakeUnit StockUnit(IntakeKind kind, double area, string name, double faceDiameter,
            Func<double, double> supply, string supplyStamp, double machLimit)
        {
            var spec = new IntakeSpec {
                Kind = kind,
                CaptureDiameter = Math.Sqrt(4.0 * area * StockAreaFactor / Math.PI),
                ThroatRatio = kind == IntakeKind.Axial ? 0.95 : DefaultThroatRatio,
                FaceMachDesign = IntakeSpec.DefaultFaceMach(kind)
            };
            double face = faceDiameter > 0 ? faceDiameter : spec.CaptureDiameter * Math.Sqrt(spec.ThroatRatio);
            return new IntakeUnit(spec, face, name, machLimit, 0.0, supply, supplyStamp);
        }

        // KSP FloatCurve uses tangents in units per Mach. Keep the sampled keys
        // independent of Unity objects so grid workers never touch the live curve.
        internal static double CurveSegment(double t, double width, double a, double b,
            double outSlope, double inSlope)
        {
            if (!GasState.IsFinite(outSlope) || !GasState.IsFinite(inSlope)) return t < 1 ? a : b;
            double u = 1 - t;
            return a + (b - a) * t * t * (3 - 2 * t) + t * u * width * (u * outSlope - t * inSlope);
        }

        /// <summary>这件原版进气道在这个马赫下还算不算在供气。</summary>
        public static bool SuppliesAt(double machLimit, double mach)
        {
            if (machLimit <= 0.0) return true;           // 没填上限 = 不限
            if (double.IsNaN(mach)) return false;
            return mach <= machLimit * 1.01;             // 留 1% 余量，别在边界上抖
        }

        /// <summary>
        /// 只有横纵坐标时按直线插值，范围外取端点值。游戏内有切线时使用 CurveSegment。
        /// </summary>
        public static Func<double, double> CurveOf(IList<double> machs, IList<double> values)
        {
            if (machs == null || values == null || machs.Count == 0 || values.Count != machs.Count)
                return null;

            double[] xs = new double[machs.Count];
            double[] ys = new double[machs.Count];
            for (int i = 0; i < machs.Count; i++) { xs[i] = machs[i]; ys[i] = values[i]; }
            for (int i = 1; i < xs.Length; i++)         // 节点保证升序，坏输入就丢掉
                if (xs[i] <= xs[i - 1]) return null;

            return delegate (double m)
            {
                if (double.IsNaN(m)) return ys[0];
                if (m <= xs[0]) return ys[0];
                if (m >= xs[xs.Length - 1]) return ys[ys.Length - 1];
                for (int i = 1; i < xs.Length; i++)
                {
                    if (m > xs[i]) continue;
                    double t = (m - xs[i - 1]) / (xs[i] - xs[i - 1]);
                    return ys[i - 1] + (ys[i] - ys[i - 1]) * t;
                }
                return ys[ys.Length - 1];
            };
        }

        /// <summary>曲线的指纹（存进 <see cref="IntakeUnit.SupplyStamp"/>，用来判缓存）。</summary>
        public static string CurveStamp(IList<double> machs, IList<double> values)
        {
            if (machs == null || values == null || machs.Count == 0 || values.Count != machs.Count) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder("curve");
            for (int i = 0; i < machs.Count; i++)
                sb.Append(':').Append(machs[i].ToString("R")).Append('=').Append(values[i].ToString("R"));
            return sb.ToString();
        }

        /// <summary>面板/日志用的一句话。</summary>
        public static string Describe(double areaKps, double scale, double mouthDiameter, string supplyStamp)
        {
            double capA = PhysicalCaptureArea(areaKps, scale, mouthDiameter);
            if (capA <= 0.0) return Loc.T("原版进气道：面积非法", "Stock intake: illegal area");
            string how = mouthDiameter > MinMouthDiameter ? Loc.T("量外形", "measured from the mesh") : string.Format(Loc.T("按 cfg×{0:F0}", "stock cfg x {0:F0}"), KspAreaToPhysical);
            return string.Format(Loc.T("原版进气道：cfg area {0:F4} × 缩放 {1:F2}｜{2} → 捕获 Ø{3:F3} m（{4:F3} m²）｜喉道比 {5:F2}｜{6}", "Stock intake: cfg area {0:F4} x scale {1:F2} | {2} -> capture D{3:F3} m ({4:F3} m2) | throat ratio {5:F2} | {6}"),
                areaKps, scale <= 1e-6 ? 1.0 : scale, how, CaptureDiameterOf(areaKps, scale, mouthDiameter), capA,
                DefaultThroatRatio, string.IsNullOrEmpty(supplyStamp) ? Loc.T("性能曲线：恒 1.0", "curve: constant 1.0") : Loc.T("性能曲线：按 cfg machCurve", "curve: per the stock machCurve"));
        }
    }
}