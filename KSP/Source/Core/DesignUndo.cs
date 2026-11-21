using System;
using System.Collections.Generic;
using System.Text;

namespace JetForge.Core
{
    /// <summary>
    /// 设计器里拖动滑杆的撤销栈。
    ///
    /// 导轨（`WizardUndo`）只管"按一下向导，整台机器换掉"那一步；设计器里那几十根滑杆
    /// 一根都没有退路——玩家拖错了一根、或者想试试"缩短两厘米会怎样"，只能凭记忆把数拖回去。
    /// 而这个模组最要紧的玩法恰恰是"调一格看读数怎么变"，也就是会大量地试错。
    ///
    /// 做法：**不拦每一次改动，只在手松开的时候看一眼有没有真的变**。
    /// 拖动一根滑杆时 `GUILayout.HorizontalSlider` 每帧都返回新值，逐帧记录会把二十步
    /// 全花在同一次拖动上；等 `MouseUp`/`KeyUp` 再比一次快照，一次拖动就只记一步。
    /// "有没有真的变"用存档格式算指纹——设计有 58 个字段，逐个手写比较迟早会漏，
    /// 而 `Save` 到 `ConfigNode` 再取字符串本来就覆盖了全部字段（新加字段自动跟上）。
    ///
    /// 只留二十步：撤销栈不是版本管理，玩家要的是"刚才那下拖错了"。
    /// </summary>
    public sealed class DesignUndo
    {
        /// <summary>最多记几步。</summary>
        public const int Depth = 20;

        private readonly List<EngineDesignData> _stack = new List<EngineDesignData>();

        /// <summary>上一次记下来的那份（用来在真正改动时当作"改之前"）。</summary>
        private EngineDesignData _known;

        /// <summary>上一次记下来时的指纹；null 表示还没起过。</summary>
        private string _sig;

        public int Count { get { return _stack.Count; } }

        public bool Has { get { return _stack.Count > 0; } }

        /// <summary>换机器、换存档、载入预设之后调用：以前那些步不再属于这台机器。</summary>
        public void Reset(EngineDesignData now)
        {
            _stack.Clear();
            _known = now != null ? now.Clone() : null;
            _sig = Fingerprint(now);
        }

        /// <summary>
        /// 手松开时调一次。返回 true 表示这一步记进去了（调用方可以用它来提示"能撤销了"）。
        /// </summary>
        public bool Bind(EngineDesignData now)
        {
            if (now == null) return false;
            string sig = Fingerprint(now);
            if (_sig == null)
            {
                _known = now.Clone();
                _sig = sig;
                return false;
            }
            if (string.Equals(sig, _sig, StringComparison.Ordinal)) return false;

            // 记的是"改之前"那份，不是当前这份。
            _stack.Insert(0, _known != null ? _known.Clone() : now.Clone());
            while (_stack.Count > Depth) _stack.RemoveAt(_stack.Count - 1);
            _known = now.Clone();
            _sig = sig;
            return true;
        }

        /// <summary>退回上一步，返回那份设计的克隆；栈空返回 null。</summary>
        public EngineDesignData Pop()
        {
            if (_stack.Count == 0) return null;
            EngineDesignData d = _stack[0];
            _stack.RemoveAt(0);
            EngineDesignData back = d != null ? d.Clone() : null;
            _known = back != null ? back.Clone() : null;
            _sig = Fingerprint(back);
            return back;
        }

        public void Clear()
        {
            _stack.Clear();
            _known = null;
            _sig = null;
        }

        /// <summary>
        /// 设计的指纹。走存档格式而不是手写字段列表：
        /// 手写的比较表跟字段表是两份真相，加字段时只改一处就漏。
        /// </summary>
        public static string Fingerprint(EngineDesignData d)
        {
            if (d == null) return "";
            try
            {
                ConfigNode n = new ConfigNode("design");
                d.Save(n);
                StringBuilder sb = new StringBuilder(1024);
                Dump(n, sb);
                return sb.ToString();
            }
            catch (Exception)
            {
                // 算不出指纹不该让设计器崩：退回"这次不算改动"，宁可少记一步。
                return null;
            }
        }

        /// <summary>
        /// 自己走一遍节点：`ConfigNode.ToString()` 在这个 KSP 版本里**没有被重写**，
        /// 返回的是类型名 "ConfigNode"——拿它当指纹，任何两份设计都"一样"。
        /// （第 111 段的 `DumpDesign` 一直这么比，所以那条"逐字段一致"是空断言。）
        /// </summary>
        private static void Dump(ConfigNode n, StringBuilder sb)
        {
            sb.Append('[').Append(n.name).Append(']');
            foreach (ConfigNode.Value v in n.values)
            {
                sb.Append(v.name).Append('=').Append(v.value).Append(';');
            }
            foreach (ConfigNode c in n.nodes) Dump(c, sb);
        }

        /// <summary>按钮上那句话；没有可撤销的返回空串。</summary>
        public string Describe()
        {
            if (!Has) return Loc.T("撤销（没有可退的）", "Undo (nothing to undo)");
            return string.Format(Loc.T("撤销（还能退 {0} 步）", "Undo ({0} step(s) left)"), Count);
        }
    }
}