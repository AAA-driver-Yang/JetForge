using System;

namespace JetForge.Core
{
    /// <summary>
    /// 语言识别（KSP 侧）。核心的 <see cref="Loc"/> 不碰 KSP 类型，
    /// 这里负责两件事：读游戏语言、读 `GameData/JetForge/Loc.cfg` 的手动覆盖。
    ///
    /// 为什么要手动覆盖：做截图、录视频、给英文论坛做演示时，
    /// 不方便为了看一眼英文界面去改整个游戏的设置。
    /// </summary>
    public static class LocKsp
    {
        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            Loc.Probe = Detect;
        }

        private static Lang? Detect()
        {
            string forced = Forced();
            if (forced == "en") return Lang.English;
            if (forced == "zh") return Lang.Chinese;

            try
            {
                // KSP 1.8+：Localizer.CurrentLanguage 是 "English" / "简体中文" 这类字面量。
                // 用反射取，避免把 mod 编译绑定到某个具体版本的 Assembly-CSharp。
                Type t = Type.GetType("KSP.Localization.Localizer, Assembly-CSharp");
                if (t != null)
                {
                    var p = t.GetProperty("CurrentLanguage");
                    if (p != null)
                    {
                        string s = (p.GetValue(null, null) as string) ?? "";
                        if (s.Length > 0) return HasHan(s) ? Lang.Chinese : Lang.English;
                    }
                }
            }
            // 探测豁免：拿不到游戏语言就交回 null（保持中文），不是错误。
            catch (Exception) { }

            return null;
        }

        private static string Forced()
        {
            try
            {
                var db = GameDatabase.Instance;
                if (db == null) return "";
                // GameDatabase 没有 GetConfig(单数)：按 url 拿一组，取第一条。
                UrlDir.UrlConfig[] hits = db.GetConfigs("JetForge/Loc");
                if (hits == null || hits.Length == 0) return "";
                ConfigNode cfg = hits[0].config;
                if (cfg == null) return "";
                string f = cfg.GetValue("forceLang");
                if (string.IsNullOrEmpty(f)) return "";
                f = f.Trim().ToLowerInvariant();
                if (f.StartsWith("en")) return "en";
                if (f.StartsWith("zh") || f.StartsWith("cn") || f.StartsWith("中")) return "zh";
            }
            // 探测豁免：没有 Loc.cfg 就是"不覆盖"。
            catch (Exception) { }
            return "";
        }

        private static bool HasHan(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (s[i] >= 0x4E00 && s[i] <= 0x9FFF) return true;
            return false;
        }
    }
}