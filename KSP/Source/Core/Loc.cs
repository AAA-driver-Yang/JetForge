using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>玩家可见文字的语言。</summary>
    public enum Lang
    {
        Chinese = 0,
        English = 1,
    }

    /// <summary>
    /// 中英双语：给玩家看的每一句都要有英文，日志可以只有中文。
    ///
    /// 为什么用 `T("中文", "English")` 这种"原文成对"的写法，而不是 `T("key")` 查表：
    /// 这个 mod 里四千多条玩家可见文字，做成键值表意味着每个调用点要起一个键名，
    /// 改文案时还得两头对——那正是最容易漏一处、然后游戏里冒出半句中文的地方。
    /// 原文成对之后，调用点自己就是完整的一句，漏翻一眼就能看出来（英文参数空着）。
    ///
    /// **这一个文件不碰 KSP 类型**（测试工程不引用 Assembly-CSharp，要能一起编译）。
    /// 从游戏设置里识别语言的动作放在 <see cref="LocKsp"/>，它给这里挂一个探测器。
    /// </summary>
    public static class Loc
    {
        private static Lang _current = Lang.Chinese;
        private static bool _ready;
        private static int _fallbacks;
        private static Func<Lang?> _probe;

        /// <summary>
        /// 语言探测器：返回 null 表示"不知道"，那就保持当前值。
        /// 由 KSP 侧在启动时挂上（见 LocKsp.Install）。
        /// </summary>
        public static Func<Lang?> Probe
        {
            set { _probe = value; _ready = false; }
        }

        public static Lang Current
        {
            get { EnsureReady(); return _current; }
            set { _current = value; _ready = true; }
        }

        public static bool IsEnglish { get { return Current == Lang.English; } }

        /// <summary>英文参数为空的次数。自检里念出来：漏翻是"看不见的错"，得有个数。</summary>
        public static int Fallbacks { get { return _fallbacks; } }

        public static string T(string zh, string en)
        {
            if (!IsEnglish) return zh;
            if (string.IsNullOrEmpty(en)) { _fallbacks++; return zh; }
            return en;
        }

        public static string Name(Lang l) { return l == Lang.English ? "English" : "中文"; }

        private static void EnsureReady()
        {
            if (_ready) return;
            _ready = true;
            if (_probe == null) return;
            Lang? l = null;
            try { l = _probe(); }
            // 探测豁免：识别语言失败不是错误，保持中文是正确回落。
            catch (Exception) { }
            if (l.HasValue) _current = l.Value;
        }

        /// <summary>一行状态，自检与日志用。</summary>
        public static string Report()
        {
            return string.Format("语言 {0}｜漏翻 {1} 句", Name(Current), Fallbacks);
        }
    }
}