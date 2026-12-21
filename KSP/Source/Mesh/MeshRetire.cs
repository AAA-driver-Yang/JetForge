using System.Collections.Generic;
using UnityEngine;

namespace JetForge
{
    // Unity 克隆 MeshFilter 时也会复制此组件。用实际的 sharedMesh 判定引用，
    // 包括未激活的对称件、鼠标上尚未放置的零件和不在当前船列表里的撤销副本。
    public sealed class JetForgeMeshOwner : MonoBehaviour
    {
        public MeshFilter Filter;
        public MeshCollider Hull;
        public Mesh Generated;

        private void OnDestroy()
        {
            MeshRetire.Retire(Generated);
        }
    }

    // 在替换完成、Destroy 生效后再查引用。小批量、场景切换或暂时无法查询也会得到重试。
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public sealed class JetForgeMeshCleanup : MonoBehaviour
    {
        private int _nextCheck;

        private void LateUpdate()
        {
            if (MeshRetire.PendingCount == 0 || Time.frameCount < _nextCheck) return;
            _nextCheck = Time.frameCount + 60;
            MeshRetire.Flush();
        }
    }

    public static class MeshRetire
    {
        private static readonly HashSet<Mesh> Pending = new HashSet<Mesh>();
        private static readonly HashSet<Mesh> Live = new HashSet<Mesh>();
        private static readonly List<Mesh> Released = new List<Mesh>();

        public static int PendingCount { get { return Pending.Count; } }

        internal static bool IsPending(Mesh mesh) { return Pending.Contains(mesh); }

        internal static void Assign(MeshFilter filter, Mesh mesh, string prefix)
        {
            Mesh old = filter.sharedMesh;
            var owner = filter.GetComponent<JetForgeMeshOwner>();
            if (owner == null) owner = filter.gameObject.AddComponent<JetForgeMeshOwner>();
            owner.Filter = filter;
            owner.Generated = mesh;
            filter.sharedMesh = mesh;
            if (old != null && old != mesh && old.name.StartsWith(prefix, System.StringComparison.Ordinal))
                Retire(old);
        }

        public static void Retire(Mesh m)
        {
            if (m != null) Pending.Add(m);
        }

        public static int Flush()
        {
            if (Pending.Count == 0) return 0;
            Live.Clear();
            Released.Clear();
            try
            {
                // 只枚举带归属标记的程序化外形，不依赖 EditorLogic.fetch.ship 是否已就绪。
                // 飞行中改变开度、偏转均不入队，不触发查询。
                var owners = Resources.FindObjectsOfTypeAll<JetForgeMeshOwner>();
                if (owners == null) return 0;
                foreach (var owner in owners)
                {
                    if (owner == null) continue;
                    Mesh mesh = owner.Filter != null ? owner.Filter.sharedMesh :
                        owner.Hull != null ? owner.Hull.sharedMesh : null;
                    if (mesh != null) Live.Add(mesh);
                }
            }
            catch (System.Exception)
            {
                // 场景销毁过程中无法取得完整快照，保留整批等待下次检查。
                return 0;
            }
            int killed = 0;
            foreach (Mesh mesh in Pending)
            {
                if (mesh != null && Live.Contains(mesh)) continue;
                Released.Add(mesh);
                if (mesh == null) continue;
                UnityEngine.Object.Destroy(mesh);
                killed++;
            }
            foreach (Mesh mesh in Released) Pending.Remove(mesh);
            Released.Clear();
            Live.Clear();
            return killed;
        }
    }
}