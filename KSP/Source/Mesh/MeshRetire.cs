using System.Collections.Generic;
using UnityEngine;

namespace JetForge
{
    /// <summary>
    /// 退役网格的延迟销毁。
    ///
    /// 为什么不能"重建时立刻 Destroy 掉旧网格"：KSP 在编辑器里按住 ALT 复制零件、
    /// 或者用对称模式放置时，是**克隆整个零件 GameObject**——克隆出来的那一件和我们
    /// 原来那件共用同一个 Mesh 资源。这时候任何一边重建，立刻 Destroy 掉那个 Mesh，
    /// 另一边手里的 MeshFilter 就指向一块已经销毁的资源：渲染器还在、材质还在、
    /// 三角面数是 0 → 玩家看到的就是"零件网格全部变透明"，而且只有重新读载具
    /// （两件都从零重建）才能恢复。
    ///
    /// 所以改成：先把旧网格挂到待销毁队列里，攒够一批再看"场景里还有没有别的
    /// MeshFilter 在用"：没人用才 Destroy，还有人用就放手（它已经名花有主，
    /// 跟着那个零件一起走）。
    /// </summary>
    public static class MeshRetire
    {
        private static readonly List<Mesh> Pending = new List<Mesh>(32);

        /// <summary>攒到这么多就先冲一次，免得飞行中一直攒着。</summary>
        private const int FlushAt = 24;

        public static int PendingCount { get { return Pending.Count; } }

        /// <summary>把一个"暂时不能确定是否独占"的网格挂起来。</summary>
        public static void Retire(Mesh m)
        {
            if (m == null) return;
            Pending.Add(m);
            if (Pending.Count >= FlushAt) Flush();
        }

        /// <summary>
        /// 冲一次队列：只销毁"场景里已经没有 MeshFilter 引用"的那些。
        /// 返回真的销毁了几个（自检用它证明"复制出来的两件都还看得见"）。
        /// </summary>
        public static int Flush()
        {
            if (Pending.Count == 0) return 0;

            MeshFilter[] all = null;
            try { all = Resources.FindObjectsOfTypeAll<MeshFilter>(); }
            catch (System.Exception) { all = null; }

            int killed = 0;
            for (int i = 0; i < Pending.Count; i++)
            {
                Mesh m = Pending[i];
                if (m == null) continue;
                bool used = false;
                if (all != null)
                {
                    for (int j = 0; j < all.Length; j++)
                    {
                        MeshFilter mf = all[j];
                        if (mf != null && mf.sharedMesh == m) { used = true; break; }
                    }
                }
                if (used) continue;
                UnityEngine.Object.Destroy(m);
                killed++;
            }
            Pending.Clear();
            return killed;
        }
    }
}