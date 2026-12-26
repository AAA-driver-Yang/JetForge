namespace JetForge.Core
{
    /// <summary>剖视图与导航共用页号。显示顺序独立于页号，隐藏页不改变跳转目标。</summary>
    public static class DesignTabs
    {
        public const int General = 0;
        public const int Fan = 1;
        public const int Compressor = 2;
        public const int Turbine = 3;
        public const int Burner = 4;
        public const int Exhaust = 5;
        public const int Readout = 6;
        public const int Library = 7;
        public const int Cutaway = 8;
        public const int Map = 9;
        public const int Power = 10;

        public static readonly int[] DetailedPages =
            { General, Power, Library, Fan, Compressor, Burner, Turbine, Exhaust, Cutaway, Map, Readout };
        public static readonly int[] SimplePages = { General, Power, Readout };

        private static string[] _names;
        private static Lang _namesLang;

        /// <summary>页名（按页号索引）。
        /// 按当前语言缓存一份：每帧画一遍标签，不能每帧重新拼两次字符串。</summary>
        public static string[] Names
        {
            get
            {
                if (_names == null || _namesLang != Loc.Current)
                {
                    _names = new[]
                    {
                        Loc.T("总体", "General"),
                        Loc.T("风扇", "Fan"),
                        Loc.T("压气机", "Compressor"),
                        Loc.T("涡轮", "Turbine"),
                        Loc.T("燃烧室", "Combustor"),
                        Loc.T("排气与加力", "Exhaust"),
                        Loc.T("性能", "Performance"),
                        Loc.T("设计库", "Library"),
                        Loc.T("剖视图", "Cutaway"),
                        Loc.T("压气机特性图", "Compressor map"),
                        Loc.T("取功与发电", "Shaft power")
                    };
                    _namesLang = Loc.Current;
                }
                return _names;
            }
        }

    }
}