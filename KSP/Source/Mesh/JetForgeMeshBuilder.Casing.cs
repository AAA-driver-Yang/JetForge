using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    public static partial class JetForgeMeshBuilder
    {
        // 级内轴向位置以级距为单位，三维叶排与剖视共用。
        private const float CompressorRotorStation = .32f, CompressorStatorStation = .78f;
        private const float TurbineRotorStation = .69f;

        // 设计直径、显示壁厚、叶尖余量分开处理。机匣随逐级外径变化，不缩放设计本身。
        private static float Wall(Dims m) => .025f * m.RCore;

        private static float CompressorTip(CompressorSpec c, int i)
        {
            return (float)c.TipOf(i) * .5f;
        }

        private static float CompressorHub(CompressorSpec c, int i, float tip)
        {
            return tip * (float)(c.HubOf(i) * (c.Radial ? c.EyeRatio : 1.0));
        }

        // 相邻级共用端点，两侧取大值。相同站位的无长度过渡不能产生竖直折返。
        private static void RequireRadius(Profile p, float y, float radius)
        {
            int i = p.Points.Count - 1;
            if (i >= 0 && y >= p.Points[i].x - .000001f)
                p.Points[i] = new Vector2(p.Points[i].x, Mathf.Max(p.Points[i].y, radius));
            else p.Add(y, radius);
        }

        private static void FitStages(Profile p, Dims m, float front, float back,
                                      CompressorSpec compressor, TurbineSpec turbine)
        {
            int count = compressor != null ? compressor.Stages : turbine != null ? Mathf.Min(16, turbine.Stages) : 0;
            if (front <= back) return;
            for (int i = 0; i < count; i++)
            {
                float tip = compressor != null ? CompressorTip(compressor, i) : .5f * (float)turbine.TipOf(i);
                float clearance = Mathf.Max(.018f * m.RCore, .023f * tip);
                float r = Mathf.Max(.79f * m.RCore, tip + clearance + Wall(m));
                RequireRadius(p, Mathf.Lerp(front, back, (float)i / count), r);
                RequireRadius(p, Mathf.Lerp(front, back, (i + 1f) / count), r);
            }
        }

        // 限制局部斜率时只向外抬升。去掉共线点可避免每一级都多生成一个回转环。
        private static void FairShell(Profile profile, int start, float slope)
        {
            var pts = profile.Points;
            for (int pass = 0; pass < 2; pass++)
            {
                int step = pass == 0 ? 1 : -1;
                for (int i = pass == 0 ? start + 1 : pts.Count - 2; i >= start && i < pts.Count; i += step)
                {
                    Vector2 a = pts[i - step], b = pts[i];
                    b.y = Mathf.Max(b.y, a.y - slope * Mathf.Abs(a.x - b.x));
                    pts[i] = b;
                }
            }
            for (int i = pts.Count - 2; i > start; --i)
            {
                Vector2 a = pts[i - 1], b = pts[i], c = pts[i + 1];
                float r = Mathf.Lerp(a.y, c.y, Mathf.InverseLerp(a.x, c.x, b.x));
                if (Mathf.Abs(b.y - r) < .00001f) pts.RemoveAt(i);
            }
        }

        private static Profile CoreProfile(Dims m, EngineDesignData d)
        {
            Profile p = new Profile();
            RequireRadius(p, m.YCoreStart, .90f * m.RCore);
            FitStages(p, m, m.YCoreStart, m.YLpcEnd, d.Lpc, null);
            FitStages(p, m, m.YHpcStart, m.YComp, d.Hpc, null);
            RequireRadius(p, m.YComp, .935f * m.RCore);
            float burner = m.RCore * BurnerShellFactor(d);
            RequireRadius(p, m.YBurnStart, burner);
            RequireRadius(p, m.YBurn, burner);
            RequireRadius(p, m.YBurnEnd, burner);
            FitStages(p, m, m.YBurnEnd, m.YHptEnd, null, d.Hpt);
            FitStages(p, m, m.YHptEnd, m.YIptEnd, null, d.Ipt);
            FitStages(p, m, m.YIptEnd, m.YAb, null, d.Lpt);
            RequireRadius(p, m.YAb, m.RTail);
            FairShell(p, 0, .42f);
            return p;
        }

        // 风扇机匣是沿叶尖布置的筒壁，和短舱外蒙皮之间可以有厚度。
        // 首级之前不加封板。高涵道接外涵出口，低涵道限于风扇段，后方是混合通道。
        private static Profile FanCase(Dims m)
        {
            Profile p = new Profile();
            p.Add(m.YFan, m.RFan);
            p.Add(Mathf.Lerp(m.YFan, m.YFanEnd, .08f), .986f * m.RFan);
            p.Add(m.YFanEnd, .986f * m.RFan);
            if (m.HighBypass)
            {
                float y = m.YBypass + .035f * m.L;
                if (y < m.YFanEnd)
                    p.Add(y, m.RBypass * .978f);
            }
            return p;
        }

        private static float PeakRadius(Profile p)
        {
            float r = 0;
            foreach (var v in p.Points) r = Mathf.Max(r, v.y);
            return r;
        }

        // 合并网格、拆件预览和剖视图共用此入口。只在造型时改外壁衔接半径，
        // 不改变喷管出口、矢量铰点、循环计算或存档中的设计值。
        private static void FitCasings(ref Dims m, EngineDesignData d, out Profile core, out Profile nacelle)
        {
            core = CoreProfile(m, d);
            if (m.HighBypass)
            {
                float required = m.RBypass;
                foreach (var v in core.Points)
                    if (v.x >= m.YBypass - .006f * m.L) required = Mathf.Max(required, v.y + .12f * m.RCore);
                required = Mathf.Max(required, CasingAt(core, m.YBypass) + .12f * m.RCore);
                m.RBypass = required;
            }
            nacelle = NacelleProfile(m, core);
            Profile tail = m.HighBypass ? core : nacelle;
            m.RTail = tail.Points[tail.Points.Count - 1].y;
        }
    }
}
