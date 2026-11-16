using System;
using System.Collections.Generic;
using System.IO;

namespace JetForge.Core
{
    /// <summary>
    /// 玩家自己存下来的发动机。真机预设（Presets）是固定的四台起点，
    /// 这里是"我调出来的那台"——存成文件，换飞船、重开存档都还在。
    ///
    /// 为什么要有：设计目前只活在零件的存档节点里。想在另一枚火箭上装"同一台发动机"，
    /// 除了复制零件没有别的办法，而复制零件得先进 VAB 找到那台、再拆下来。
    /// </summary>
    public sealed class UserDesignEntry
    {
        public string Name;
        public string Path;
        public DateTime Modified;
    }

    public static class UserLibrary
    {
        public const string Extension = ".cfg";
        public const int MaxNameLength = 40;

        /// <summary>
        /// 文件名不能直接用玩家起的名字：Windows 不允许 \ / : * ? " &lt; &gt; |，
        /// 而且 Unity 下路径非法会在写文件时抛异常——那时候玩家的设计已经点过「应用」了，来不及。
        /// </summary>
        public static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "未命名";
            char[] bad = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = true;
                for (int k = 0; k < bad.Length; k++) if (bad[k] == c) { ok = false; break; }
                if (c == '\\' || c == '/' || c == ':' || c == '*' || c == '?'
                    || c == '"' || c == '<' || c == '>' || c == '|') ok = false;
                sb.Append(ok ? c : '_');
            }
            string s = sb.ToString().Trim();
            if (s.Length == 0) return "未命名";
            if (s.Length > MaxNameLength) s = s.Substring(0, MaxNameLength);
            return s;
        }

        public static void EnsureDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }

        public static List<UserDesignEntry> List(string dir)
        {
            List<UserDesignEntry> o = new List<UserDesignEntry>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return o;
            string[] files;
            try { files = Directory.GetFiles(dir, "*" + Extension); }
            catch (Exception) { return o; }

            for (int i = 0; i < files.Length; i++)
            {
                UserDesignEntry e = new UserDesignEntry();
                e.Path = files[i];
                e.Name = Path.GetFileNameWithoutExtension(files[i]);
                try { e.Modified = File.GetLastWriteTime(files[i]); }
                catch (Exception) { e.Modified = DateTime.MinValue; }
                o.Add(e);
            }
            o.Sort(delegate (UserDesignEntry a, UserDesignEntry b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return o;
        }

        /// <summary>存一份。同名直接覆盖（玩家改完再存一次是最常见的动作）。</summary>
        public static string Save(string dir, string name, EngineDesignData design)
        {
            if (design == null) return null;
            EnsureDir(dir);
            string path = Path.Combine(dir, Sanitize(name) + Extension);
            try
            {
                ConfigNode root = new ConfigNode("JETFORGE_USER");
                ConfigNode node = root.AddNode(EngineDesignData.NodeName);
                design.Save(node);
                root.Save(path);
                return path;
            }
            catch (Exception)
            {
                // 玩家点「保存」的那一刻不能抛：磁盘满、目录只读、名字撞上系统保留名，
                // 这些都只该让按钮旁边多一行红字。
                return null;
            }
        }

        /// <summary>
        /// 读一份。失败不抛异常——文件可能是手改坏的、旧版本写的、或者干脆不是我们的文件。
        /// 读取失败只返回 null 并给出原因，绝不能让设计器窗口崩在打开的那一刻。
        /// </summary>
        public static EngineDesignData Load(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                error = "文件不存在";
                return null;
            }
            try
            {
                ConfigNode root = ConfigNode.Load(path);
                if (root == null)
                {
                    error = "不是有效的 cfg";
                    return null;
                }
                ConfigNode node = root.GetNode(EngineDesignData.NodeName);
                if (node == null)
                {
                    error = "文件里没有 " + EngineDesignData.NodeName + " 节点";
                    return null;
                }
                return EngineDesignData.Load(node);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        public static bool Delete(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}