namespace JetForge.Core
{
    /// <summary>
    /// 设计器页号。
    ///
    /// 以前这些数字是散落在 UI 与网格/剖视里的裸字面量（剖视图里"点部件跳页"、
    /// 自检里"页号不许超过剖视页"，各自写死一个 8）。加一页就得同时改四五处，
    /// 漏一处就是"点了进气道跳到风扇去"这种没人会立刻发现的错。
    /// 现在只有这一份，谁要用谁引用。
    /// </summary>
    public static class DesignTabs
    {
        public const int General = 0;
        public const int Intake = 1;      // 进气道：独立零件，独立页
        public const int Fan = 2;
        public const int Compressor = 3;
        public const int Turbine = 4;
        public const int Burner = 5;
        public const int Afterburner = 6;
        public const int Readout = 7;
        public const int Grid = 8;
        public const int Cutaway = 9;

        /// <summary>页名（与设计器左侧标签顺序一致）。</summary>
        public static readonly string[] Names =
        {
            "总体", "进气道", "风扇", "压气机", "涡轮", "燃烧室", "加力", "读数", "性能网格", "剖视"
        };

        public static string NameOf(int tab)
        {
            if (tab < 0 || tab >= Names.Length) return "?";
            return Names[tab];
        }
    }
}