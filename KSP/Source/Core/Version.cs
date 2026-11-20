using System;

namespace JetForge.Core
{
    /// <summary>
    /// 版本号的唯一来源。改版本只改这里一个数，然后跑 `tools/make_release.sh`。
    ///
    /// 为什么要集中：KSP 的 `.version` 文件（CKAN / AVC 读的那个）、程序集版本、
    /// 发布包的目录名，三处必须一致，否则 CKAN 会因为"包里的版本与索引不符"拒装，
    /// 而 KSP 会在日志里显示一个和包名不一样的版本。分三处手写迟早会分叉。
    /// </summary>
    public static class JetForgeVersion
    {
        /// <summary>语义化版本：主.次.修订。</summary>
        public const string Number = "1.0.0";

        /// <summary>给界面标题用的短串。</summary>
        public const string Display = "v" + Number;

        /// <summary>KSP 的目标版本区间（.version 文件里 KSP_VERSION 那一段）。</summary>
        public const string KspVersion = "1.12.5";

        public const string KspVersionMin = "1.8.0";
        public const string KspVersionMax = "1.12.99";

        public static readonly string[] Authors = { "JetForge" };
    }
}