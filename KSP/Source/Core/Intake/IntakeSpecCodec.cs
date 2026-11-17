using System;
using System.Globalization;

namespace JetForge.Core
{
    /// <summary>
    /// <see cref="IntakeSpec"/> 的 ConfigNode 读写。
    ///
    /// 为什么单独拆一份：进气道现在能装成**独立的零件**，它自己也要存一份 IntakeSpec。
    /// 要是发动机存档和进气道零件各写一遍键名，总有一天会出现"发动机读 `throatRatio`、
    /// 零件读 `throat`"这种谁也没报错、只是读出来是缺省的坑。所以键名只有这一份。
    ///
    /// 键名沿用 §85 定下来的那套（`kind`/`captureDiameter`/`throatRatio`/`faceMach`/`bleed`/
    /// `lipRadius`/`ductBend`/`alpha`/`beta`），老存档照样读得回来。
    /// </summary>
    public static class IntakeSpecCodec
    {
        /// <summary>设计节点名。发动机存档里是 JETFORGE_DESIGN 下的子节点 INTAKE。</summary>
        public const string NodeName = "INTAKE";

        public static void Save(ConfigNode node, IntakeSpec spec)
        {
            if (node == null) return;
            IntakeSpec sp = spec != null ? spec : new IntakeSpec();
            node.SetValue("kind", sp.Kind.ToString(), true);
            node.SetValue("captureDiameter", F(sp.CaptureDiameter), true);
            node.SetValue("throatRatio", F(sp.ThroatRatio), true);
            node.SetValue("faceMach", F(sp.FaceMachDesign), true);
            node.SetValue("bleed", F(sp.BleedFrac), true);
            node.SetValue("lipRadius", F(sp.LipRadius), true);
            node.SetValue("ductBend", F(sp.DuctBendDeg), true);
            node.SetValue("alpha", F(sp.AlphaDeg), true);
            node.SetValue("beta", F(sp.BetaDeg), true);
            // 新键：老存档里没有它 = 走 Empirical（缺省），所以读回来还是老曲线，读数不变
            node.SetValue("recoveryModel", sp.Model.ToString(), true);
        }

        /// <summary>
        /// 读盘。<paramref name="fallback"/> 原样返回（不克隆）：调用点已经持有它，
        /// 老存档没有这个节点时"保持原样"比"用 new 覆盖"安全——后者会悄悄清掉玩家刚填的值。
        /// </summary>
        public static IntakeSpec Load(ConfigNode node, IntakeSpec fallback)
        {
            if (node == null) return fallback;
            IntakeSpec sp = fallback != null ? fallback : new IntakeSpec();
            sp.Kind = ParseKind(node.GetValue("kind"), sp.Kind);
            sp.CaptureDiameter = D(node, "captureDiameter", sp.CaptureDiameter);
            sp.ThroatRatio = D(node, "throatRatio", sp.ThroatRatio);
            sp.FaceMachDesign = D(node, "faceMach", sp.FaceMachDesign);
            sp.BleedFrac = D(node, "bleed", sp.BleedFrac);
            sp.LipRadius = D(node, "lipRadius", sp.LipRadius);
            sp.DuctBendDeg = D(node, "ductBend", sp.DuctBendDeg);
            sp.AlphaDeg = D(node, "alpha", sp.AlphaDeg);
            sp.BetaDeg = D(node, "beta", sp.BetaDeg);
            sp.Model = ParseModel(node.GetValue("recoveryModel"), sp.Model);
            return sp;
        }

        public static RecoveryModel ParseModel(string s, RecoveryModel fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            try { return (RecoveryModel)Enum.Parse(typeof(RecoveryModel), s.Trim(), true); }
            catch { return fallback; }
        }

        public static IntakeKind ParseKind(string s, IntakeKind fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            try { return (IntakeKind)Enum.Parse(typeof(IntakeKind), s.Trim(), true); }
            catch { return fallback; }
        }

        private static string F(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) v = 0.0;
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static double D(ConfigNode n, string key, double def)
        {
            string s = n.GetValue(key);
            if (string.IsNullOrEmpty(s)) return def;
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return def;
            if (double.IsNaN(v) || double.IsInfinity(v)) return def;
            return v;
        }
    }
}