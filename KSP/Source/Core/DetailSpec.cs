using System;

namespace JetForge.Core
{
    /// <summary>
    /// 细节级别：程序化几何要加多少东西。
    ///
    /// 为什么要有这一项，而不是"越多越好"：
    /// 每台发动机都是唯一网格，一台机器一万多三角，二十台就是几十万——
    /// 玩家造车队的机器上，KSP 的渲染线程会先疼。低档要能跑得动，
    /// 高档要给想截图的人看清楚"这台是几级压气机"。
    /// </summary>
    public enum DetailLevel
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    public static class DetailSpec
    {
        public static readonly string[] Names = { "低", "中", "高" };

        public static string Name(DetailLevel lv)
        {
            int i = (int)lv;
            return i >= 0 && i < Names.Length ? Names[i] : Names[1];
        }

        public static DetailLevel Parse(int i)
        {
            if (i <= 0) return DetailLevel.Low;
            if (i >= 2) return DetailLevel.High;
            return DetailLevel.Medium;
        }

        /// <summary>每排压气机转子叶片数（0 = 不生成）。</summary>
        public static int RotorBlades(DetailLevel lv)
        {
            switch (lv)
            {
                case DetailLevel.Low: return 0;
                case DetailLevel.Medium: return 14;
                default: return 22;
            }
        }

        /// <summary>每排静子叶片数（只有高档才有：静子夹在转子之间，三角数翻倍得最快）。</summary>
        public static int StatorVanes(DetailLevel lv)
        {
            return lv == DetailLevel.High ? 18 : 0;
        }

        /// <summary>每排涡轮叶片数。</summary>
        public static int TurbineBlades(DetailLevel lv)
        {
            switch (lv)
            {
                case DetailLevel.Low: return 0;
                case DetailLevel.Medium: return 16;
                default: return 24;
            }
        }

        /// <summary>机匣法兰（每级一道箍）：只有高档。</summary>
        public static bool Flanges(DetailLevel lv)
        {
            return lv == DetailLevel.High;
        }

        /// <summary>附件机匣与管路。</summary>
        public static bool Accessories(DetailLevel lv)
        {
            return lv != DetailLevel.Low;
        }

        /// <summary>点火器凸台。</summary>
        public static bool Igniters(DetailLevel lv)
        {
            return lv != DetailLevel.Low;
        }

        public static string Describe(DetailLevel lv)
        {
            switch (lv)
            {
                case DetailLevel.Low:
                    return "低：只有外形与主要部件，最省三角";
                case DetailLevel.Medium:
                    return "中：加压气机/涡轮叶片排、附件机匣、点火器";
                default:
                    return "高：再加静子叶排与机匣法兰，叶片数也加密";
            }
        }
    }
}