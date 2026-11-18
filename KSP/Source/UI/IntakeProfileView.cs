using System;
using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    /// <summary>
    /// 进气道型线的直接操作视图（侧视 / 俯视两页）。
    ///
    /// 为什么要有这个：以前改进气道是拖六根滑杆（捕获直径/喉道比/设计马赫/抽气/唇口/弯曲），
    /// 每根滑杆各自改一个"比例"，彼此之间没有几何关系——玩家没法回答"我这个唇口到底长什么样"。
    /// 现在改成：图上就是这条气道，**拖哪个点改哪件事**——
    ///   拖上下边缘 → 改这个截面的高（或宽，俯视页）
    ///   拖中心点   → 改这个截面的上下偏移（俯视页是左右偏移，S 弯靠它）
    ///   拖空白处   → 改这个截面的轴向位置
    /// 三件事都是"多自由度"的直接操控，不需要先理解七个参数分别叫什么。
    ///
    /// 实现上用的是"光栅化到一张贴图"而不是 GL 画线：窗口 OnGUI 里 GL 的裁剪与窗口不在同一坐标系，
    /// 一旦窗口拖动就会画到别处去；贴图方式与窗口天然同坐标系，且只要变了才重画。
    /// </summary>
    public sealed class IntakeProfileView
    {
        public int Selected = 0;

        /// <summary>正在拖什么：0 无、1 轴向、2 边缘（改尺寸）、3 中心（改偏移）。</summary>
        public int Drag = 0;

        /// <summary>false = 侧视（上下），true = 俯视（左右）。</summary>
        public bool TopView = false;

        private Texture2D _tex;
        private bool _dirty = true;
        private int _tw = 360, _th = 170;
        private IntakeProfile _last;

        private const int PadX = 10;
        private const int PadY = 12;

        public void MarkDirty() { _dirty = true; }

        /// <summary>
        /// 在 <paramref name="rect"/> 里画型线并处理鼠标。返回 true 表示这一帧改过型线（调用方据此重建网格）。
        /// </summary>
        public bool Draw(Rect rect, IntakeProfile p)
        {
            if (p == null || p.Sections == null || p.Sections.Count == 0)
            {
                GUI.Label(rect, "  型线还没有截面——按「加截面」先来两段");
                return false;
            }
            if (Selected >= p.Sections.Count) Selected = p.Sections.Count - 1;
            if (Selected < 0) Selected = 0;

            bool changed = HandleMouse(rect, p);
            if (changed) MarkDirty();
            if (_dirty || _last != p || _tex == null) Redraw(p);

            GUI.DrawTexture(rect, _tex);
            GUI.Label(new Rect(rect.x + 4f, rect.y + 2f, 200f, 18f),
                TopView ? "俯视（左右）×  截面 " + (Selected + 1) + "/" + p.Sections.Count
                        : "侧视（上下）×  截面 " + (Selected + 1) + "/" + p.Sections.Count);
            return changed;
        }

        /// <summary>世界坐标 → 屏幕。X 用 0..总长，竖直用 ±最大半径（两个视图共用同一比例，形变才看得见）。</summary>
        private void Map(IntakeProfile p, double x, double y, Rect r, out float sx, out float sy)
        {
            double x0 = p.Sections[0].X;
            double x1 = p.Sections[p.Sections.Count - 1].X;
            double span = Math.Max(x1 - x0, 0.05);
            double half = 0.05;
            for (int i = 0; i < p.Sections.Count; i++)
            {
                IntakeSection s = p.Sections[i];
                double ext = 0.5 * (TopView ? s.Width : s.Height) + Math.Abs(TopView ? s.OffsetZ : s.OffsetY);
                if (ext > half) half = ext;
            }
            half *= 1.15;
            sx = r.x + PadX + (float)((x - x0) / span) * (r.width - 2f * PadX);
            sy = r.y + r.height * 0.5f - (float)(y / half) * (r.height * 0.5f - PadY);
        }

        private void Unmap(IntakeProfile p, float px, float py, Rect r, out double x, out double y)
        {
            double x0 = p.Sections[0].X;
            double x1 = p.Sections[p.Sections.Count - 1].X;
            double span = Math.Max(x1 - x0, 0.05);
            double half = 0.05;
            for (int i = 0; i < p.Sections.Count; i++)
            {
                IntakeSection s = p.Sections[i];
                double ext = 0.5 * (TopView ? s.Width : s.Height) + Math.Abs(TopView ? s.OffsetZ : s.OffsetY);
                if (ext > half) half = ext;
            }
            half *= 1.15;
            x = x0 + (px - (r.x + PadX)) / Math.Max(r.width - 2f * PadX, 1f) * span;
            y = (r.y + r.height * 0.5f - py) / Math.Max(r.height * 0.5f - PadY, 1f) * half;
        }

        private bool HandleMouse(Rect r, IntakeProfile p)
        {
            Event e = Event.current;
            if (e == null) return false;
            if (!r.Contains(e.mousePosition) && Drag == 0) return false;

            double mx, my;
            Unmap(p, e.mousePosition.x, e.mousePosition.y, r, out mx, out my);
            IntakeSection sel = p.Sections[Selected];
            double halfSize = 0.5 * (TopView ? sel.Width : sel.Height);
            double center = TopView ? sel.OffsetZ : sel.OffsetY;

            if (e.type == EventType.MouseDown && e.button == 0)
            {
                // 命中判定按"离哪个手柄最近"，优先边缘/中心（它们更小），最后才认轴向拖动
                float sx, sy;
                Map(p, sel.X, center + halfSize, r, out sx, out sy);
                float cx, cy;
                Map(p, sel.X, center, r, out cx, out cy);
                float hx, hy;
                Map(p, sel.X, center - halfSize, r, out hx, out hy);
                Vector2 m = e.mousePosition;
                float tol = 8f;
                if (Vector2.Distance(m, new Vector2(sx, sy)) < tol || Vector2.Distance(m, new Vector2(hx, hy)) < tol)
                    Drag = 2;
                else if (Vector2.Distance(m, new Vector2(cx, cy)) < tol)
                    Drag = 3;
                else
                    Drag = 1;

                // 点到别的截面附近就切换选中（按轴向距离最近的那段）
                int best = Selected;
                double bestD = double.MaxValue;
                for (int i = 0; i < p.Sections.Count; i++)
                {
                    float px, py;
                    Map(p, p.Sections[i].X, 0.0, r, out px, out py);
                    double d = Math.Abs(e.mousePosition.x - px);
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (bestD < 12.0) Selected = best;
                e.Use();
                return false;
            }

            if (e.type == EventType.MouseDrag && Drag != 0)
            {
                bool fine = e.shift;                    // 按住 Shift 走 1/5 步，微调用
                double k = fine ? 0.2 : 1.0;
                if (Drag == 1)
                {
                    // 轴向：只改这一段自己的位置，且不许越过前后邻居（越过去截面顺序就乱了）
                    double lo = Selected > 0 ? p.Sections[Selected - 1].X + 0.02 : 0.0;
                    double hi = Selected < p.Sections.Count - 1 ? p.Sections[Selected + 1].X - 0.02 : sel.X + 2.0;
                    double nx = Math.Min(Math.Max(mx, lo), hi);
                    if (Math.Abs(nx - sel.X) > 1e-4) { sel.X = nx; e.Use(); return true; }
                }
                else if (Drag == 2)
                {
                    double size = Math.Max(Math.Abs(my - center) * 2.0, 0.04);
                    double cur = TopView ? sel.Width : sel.Height;
                    double target = fine ? cur + (size - cur) * k : size;
                    target = Math.Min(Math.Max(target, 0.04), 3.0);
                    if (TopView) sel.Width = target; else sel.Height = target;
                    e.Use(); return true;
                }
                else if (Drag == 3)
                {
                    double target = fine ? center + (my - center) * k : my;
                    target = Math.Min(Math.Max(target, -1.5), 1.5);
                    if (TopView) sel.OffsetZ = target; else sel.OffsetY = target;
                    e.Use(); return true;
                }
            }

            if (e.type == EventType.MouseUp)
            {
                if (Drag != 0) { Drag = 0; e.Use(); }
            }
            return false;
        }

        /// <summary>把这条气道画进贴图：半透明填充 + 上下边缘线 + 中轴线 + 每个截面的手柄。</summary>
        private void Redraw(IntakeProfile p)
        {
            if (_tex == null)
            {
                _tex = new Texture2D(_tw, _th, TextureFormat.RGBA32, false);
                _tex.filterMode = FilterMode.Bilinear;
            }
            Color32 bg = new Color32(22, 26, 32, 255);
            Color32 fill = new Color32(44, 74, 96, 255);
            Color32 edge = new Color32(130, 200, 235, 255);
            Color32 axis = new Color32(70, 84, 96, 255);
            Color32 handle = new Color32(255, 190, 90, 255);
            Color32 handleSel = new Color32(255, 240, 200, 255);

            Color32[] px = new Color32[_tw * _th];
            for (int i = 0; i < px.Length; i++) px[i] = bg;

            Rect r = new Rect(0f, 0f, _tw, _th);
            int N = 40;
            double x0 = p.Sections[0].X;
            double x1 = p.Sections[p.Sections.Count - 1].X;
            float[] topX = new float[N + 1], topY = new float[N + 1];
            float[] botX = new float[N + 1], botY = new float[N + 1];
            for (int i = 0; i <= N; i++)
            {
                IntakeSection s = p.Sample(x0 + (x1 - x0) * i / N);
                double c = TopView ? s.OffsetZ : s.OffsetY;
                double h = 0.5 * (TopView ? s.Width : s.Height);
                Map(p, s.X, c + h, r, out topX[i], out topY[i]);
                Map(p, s.X, c - h, r, out botX[i], out botY[i]);
            }
            for (int i = 0; i < N; i++)
            {
                FillBetween(px, topX[i], topY[i], botX[i], botY[i]);
                Line(px, topX[i], topY[i], topX[i + 1], topY[i + 1], edge);
                Line(px, botX[i], botY[i], botX[i + 1], botY[i + 1], edge);
            }
            // 中轴线
            float ax0, ay0, ax1, ay1;
            Map(p, x0, 0.0, r, out ax0, out ay0);
            Map(p, x1, 0.0, r, out ax1, out ay1);
            Line(px, ax0, ay0, ax1, ay1, axis);

            // 手柄：每个截面上边缘、中心、下边缘
            for (int i = 0; i < p.Sections.Count; i++)
            {
                IntakeSection s = p.Sections[i];
                double c = TopView ? s.OffsetZ : s.OffsetY;
                double h = 0.5 * (TopView ? s.Width : s.Height);
                float hx, hy;
                Color32 hc = i == Selected ? handleSel : handle;
                Map(p, s.X, c + h, r, out hx, out hy); Dot(px, hx, hy, hc, i == Selected ? 4 : 3);
                Map(p, s.X, c, r, out hx, out hy); Dot(px, hx, hy, hc, i == Selected ? 3 : 2);
                Map(p, s.X, c - h, r, out hx, out hy); Dot(px, hx, hy, hc, i == Selected ? 4 : 3);
            }

            _tex.SetPixels32(px);
            _tex.Apply(false);
            _dirty = false;
            _last = p;
        }

        // ---------- 光栅化小工具（都做边界裁剪，参数再离谱也不越界） ----------

        private void Px(Color32[] px, float fx, float fy, Color32 c)
        {
            int x = Mathf.RoundToInt(fx), y = Mathf.RoundToInt(fy);
            if (x < 0 || y < 0 || x >= _tw || y >= _th) return;
            px[y * _tw + x] = c;
        }

        private void Dot(Color32[] px, float cx, float cy, Color32 c, int rad)
        {
            for (int dy = -rad; dy <= rad; dy++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    if (dx * dx + dy * dy > rad * rad + 1) continue;
                    Px(px, cx + dx, cy + dy, c);
                }
        }

        private void Line(Color32[] px, float x0, float y0, float x1, float y1, Color32 c)
        {
            int steps = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
            if (steps <= 0) return;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                Px(px, x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, c);
            }
        }

        /// <summary>两条竖线之间的竖条填充（截面本身就画成竖条，这样"里面是空的"一眼看得出）。</summary>
        private void FillBetween(Color32[] px, float xa, float ya, float xb, float yb)
        {
            if (Math.Abs(xa - xb) > 1.5f) return;
            float lo = Math.Min(ya, yb), hi = Math.Max(ya, yb);
            Color32 fill = new Color32(40, 66, 86, 255);
            for (float y = lo; y <= hi; y += 1f) Px(px, xa, y, fill);
        }
    }
}