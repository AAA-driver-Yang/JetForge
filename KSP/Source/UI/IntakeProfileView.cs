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
        private Color32[] _flip;
        private bool _dirty = true;
        private int _tw = 360, _th = 170;
        private IntakeProfile _last;

        /// <summary>按下时锁住的段号：拖动期间一直改它，松手清 -1。</summary>
        private int _dragIndex = -1;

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

        /// <summary>
        /// 拖动时冻结的视野。为什么要冻结：`Map`/`Unmap` 的竖直量程是"整条型线里最大那个半尺寸"，
        /// 而这个最大值**正被手上这个点改变**——你往上拖边缘，量程跟着变大，同一个屏幕位置
        /// 对应的世界坐标就变小，于是算出来的尺寸反而往回缩，下一帧再反过来……
        /// 表现就是"小数在拖动时诡异乱跳"。冻结之后，拖动期间坐标换算是常数，
        /// 手在哪里就是多少，松手再按新的量程重画。
        /// </summary>
        private bool _boxFrozen;
        private double _boxX0, _boxSpan, _boxHalf;

        private void ComputeBox(IntakeProfile p, out double x0, out double span, out double half)
        {
            x0 = p.Sections[0].X;
            double x1 = p.Sections[p.Sections.Count - 1].X;
            span = Math.Max(x1 - x0, 0.05);
            half = 0.05;
            for (int i = 0; i < p.Sections.Count; i++)
            {
                IntakeSection s = p.Sections[i];
                double ext = 0.5 * (TopView ? s.Width : s.Height) + Math.Abs(TopView ? s.OffsetZ : s.OffsetY);
                if (ext > half) half = ext;
            }
            half *= 1.15;
        }

        private void FreezeBox(IntakeProfile p)
        {
            ComputeBox(p, out _boxX0, out _boxSpan, out _boxHalf);
            _boxFrozen = true;
        }

        /// <summary>
        /// 世界坐标 → 屏幕。**横竖同一个比例**：X 与 Y 各用各的比例会把 45° 的压缩面画成 30°，
        /// 玩家照着自己画的角度去选压缩角就永远对不上。所以取两方向里更紧的那个比例，
        /// 图在框里居中——宁可两边留白，也不让形状骗人。
        /// </summary>
        private void Box(IntakeProfile p, Rect r, out double x0, out double span, out double half, out double k)
        {
            if (_boxFrozen) { x0 = _boxX0; span = _boxSpan; half = _boxHalf; }
            else ComputeBox(p, out x0, out span, out half);
            double kw = (r.width - 2f * PadX) / Math.Max(span, 1e-6);
            double kh = (r.height - 2f * PadY) / Math.Max(2.0 * half, 1e-6);
            k = Math.Min(kw, kh);
            if (k < 0.0 || double.IsNaN(k)) k = 0.0;
        }

        private void Map(IntakeProfile p, double x, double y, Rect r, out float sx, out float sy)
        {
            double x0, span, half, k;
            Box(p, r, out x0, out span, out half, out k);
            double drawW = span * k;
            sx = r.x + (float)((r.width - drawW) * 0.5) + (float)((x - x0) * k);
            sy = r.y + r.height * 0.5f - (float)(y * k);
        }

        private void Unmap(IntakeProfile p, float px, float py, Rect r, out double x, out double y)
        {
            double x0, span, half, k;
            Box(p, r, out x0, out span, out half, out k);
            if (k <= 1e-9) { x = x0; y = 0.0; return; }
            double drawW = span * k;
            x = x0 + (px - (r.x + (r.width - drawW) * 0.5)) / k;
            y = (r.y + r.height * 0.5f - py) / k;
        }

        private bool HandleMouse(Rect r, IntakeProfile p)
        {
            Event e = Event.current;
            if (e == null) return false;
            if (!r.Contains(e.mousePosition) && Drag == 0) return false;

            double mx, my;
            Unmap(p, e.mousePosition.x, e.mousePosition.y, r, out mx, out my);

            if (e.type == EventType.MouseDown && e.button == 0)
            {
                // 先冻结视野再判定：拖动期间坐标换算必须是常数，否则"量程随手指变"会把数值抖起来。
                FreezeBox(p);

                // 先按轴向距离认"点中的是哪一段"，**不设门槛**。
                // 以前是"先拿旧选中段判手柄、再只在 12 px 内才切选中"，于是点在离任何截面
                // 都超过 12 px 的地方就不会切换，拖着走的一直是上一段——表现就是
                // "只有最后加的那段能动，别的点不动"。
                if (p.Sections.Count > 0)
                {
                    int best = Selected;
                    double bestD = double.MaxValue;
                    for (int i = 0; i < p.Sections.Count; i++)
                    {
                        float px, py;
                        Map(p, p.Sections[i].X, 0.0, r, out px, out py);
                        double d = Math.Abs(e.mousePosition.x - px);
                        if (d < bestD) { bestD = d; best = i; }
                    }
                    Selected = Mathf.Clamp(best, 0, p.Sections.Count - 1);
                }
                // 锁住要拖的那一段：拖动过程中哪怕 Selected 被别处改了，手上有力的仍然是这一段。
                _dragIndex = Selected;

                // 再判中心手柄（改偏移）；不挨着手柄就按改轴向位置处理。
                // **尺寸不在这两页改**——侧视/俯视只负责"这些截面摆在哪儿"，
                // 每个截面自己长什么样，在单截面 2D 页里改（那里才是改宽高的地方）。
                IntakeSection pick = p.Sections[Selected];
                double center = TopView ? pick.OffsetZ : pick.OffsetY;
                float cx, cy;
                Map(p, pick.X, center, r, out cx, out cy);
                Vector2 m = e.mousePosition;
                Drag = Vector2.Distance(m, new Vector2(cx, cy)) < 10f ? 3 : 1;

                e.Use();
                return false;
            }

            if (e.type == EventType.MouseDrag && Drag != 0 && p.Sections.Count > 0)
            {
                int idx = _dragIndex >= 0 && _dragIndex < p.Sections.Count ? _dragIndex : Selected;
                IntakeSection d = p.Sections[idx];
                double dCenter = TopView ? d.OffsetZ : d.OffsetY;
                bool fine = e.shift;                    // 按住 Shift 走 1/5 步，微调用
                double k = fine ? 0.2 : 1.0;
                if (Drag == 1)
                {
                    // 轴向：只改这一段自己的位置，且不许越过前后邻居（越过去截面顺序就乱了）
                    double lo = idx > 0 ? p.Sections[idx - 1].X + 0.02 : 0.0;
                    double hi = idx < p.Sections.Count - 1 ? p.Sections[idx + 1].X - 0.02 : d.X + 2.0;
                    double nx = Math.Min(Math.Max(mx, lo), hi);
                    if (Math.Abs(nx - d.X) > 1e-4) { d.X = nx; e.Use(); return true; }
                }
                else if (Drag == 3)
                {
                    double target = fine ? dCenter + (my - dCenter) * k : my;
                    target = Math.Min(Math.Max(target, -1.5), 1.5);
                    if (TopView) d.OffsetZ = target; else d.OffsetY = target;
                    e.Use(); return true;
                }
            }

            if (e.type == EventType.MouseUp)
            {
                if (Drag != 0)
                {
                    Drag = 0;
                    _dragIndex = -1;
                    _boxFrozen = false;      // 松手才按新的量程重画
                    MarkDirty();
                    e.Use();
                }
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

            // Unity 纹理行序自下而上，而这里坐标按"屏幕 y 向下"算 —— 不翻这一下，
            // 整张图上下颠倒，手柄看着在下、实际能点在上的位置（同一根因见 IntakeSectionView.Upload）。
            if (_flip == null || _flip.Length != px.Length) _flip = new Color32[px.Length];
            for (int y = 0; y < _th; y++)
                System.Array.Copy(px, y * _tw, _flip, (_th - 1 - y) * _tw, _tw);
            _tex.SetPixels32(_flip);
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