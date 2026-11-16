using System;

namespace JetForge.Core
{
    /// <summary>
    /// 喷口面积随加力档位怎么走。
    ///
    /// 真机的加力不是"往涡轮后面多喷油"就完了：加力一开，涡轮后总温从 900 K 级升到
    /// 1800~2000 K，同样的喉道能过的流量是原来的 1.3~1.5 倍。所以带加力的发动机
    /// 必须能把喷口撑开——F100 的 A8 从干态到满加力大约放大 25~40%。
    /// 固定收敛喷管没有这个能力，加力只能靠"憋着"烧，推力上不去，
    /// 这就是我们一直报的那句"固定收敛喷管憋住了"。
    ///
    /// 这里给的是一条调度曲线：A8(加力档位) = A8_干态 · (1 + k·档位)，
    /// k 取 0.24（真机 0.2~0.35 的中间偏保守）。可变与收扩喷管都按这条走；
    /// 固定收敛喷管折不折——它只能保持原面积，物理上就是憋住。
    /// </summary>
    public static class NozzleSchedule
    {
        /// <summary>满加力时喉道面积的增量。
        /// 物理线：同样的落压比下能过的流量 ∝ 1/sqrt(T7)，干态 T7≈1085 K、满加力≈2000 K，
        /// 所以要过同样的流量，喉道得开 sqrt(2000/1085) ≈ 1.36 倍——也就是 +36%。
        /// 真机 F100 的 A8 从干态到满加力放大 25~40%，正落在这个值附近。</summary>
        public const double AbAreaGain = 0.36;

        public static bool CanVary(NozzleKind kind)
        {
            return kind == NozzleKind.Variable || kind == NozzleKind.ConvergingDiverging;
        }

        /// <summary>当前加力档位下的喉道面积。</summary>
        public static double ThroatArea(EngineDesignData d, DesignConstants c, double abFrac)
        {
            if (d == null || c == null) return 0.0;
            double f = abFrac;
            if (f < 0.0) f = 0.0;
            if (f > 1.0) f = 1.0;
            if (!CanVary(d.Nozzle)) f = 0.0;
            return c.A8 * (1.0 + AbAreaGain * f);
        }

        /// <summary>收扩喷管的出口面积按同一比例跟着开，面积比保持不变。</summary>
        public static double AreaRatio(EngineDesignData d, DesignConstants c, double abFrac)
        {
            if (c == null) return 1.0;
            return Math.Max(c.NozzleAreaRatio, 1.0);
        }

        /// <summary>给判据/状态栏用的一句话。</summary>
        public static string Describe(EngineDesignData d)
        {
            if (d == null) return "";
            if (!CanVary(d.Nozzle)) return "固定收敛喷管：加力时喷口不能放大，推力会被憋掉一部分";
            return string.Format("可变喷口：满加力时喉道放大约 {0:P0}", AbAreaGain);
        }
    }
}