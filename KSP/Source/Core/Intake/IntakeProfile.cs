using System;
using System.Collections.Generic;

namespace JetForge.Core
{
    /// <summary>
    /// 进气道的截面形状。
    ///
    /// 以前一件进气道只有"型式"（皮托/轴对称/斜板/锥体）+ 三个比例数字，全是圆截面的变体——
    /// 想画一个"下唇包着机身、上唇是斜板、中段被压成扁椭圆"的进气口，模型里根本没有词。
    /// 这里改成：进气道是一条沿轴排开的截面序列，每个截面自己带形状、尺寸、偏移。
    /// 各截面之间双线性插值出事曲面，所以扁的、方的、偏到一边去的、拐弯的 S 形都能画出来。
    /// </summary>
    public enum IntakeSectionShape
    {
        /// <summary>正圆（宽=高时就是圆）。</summary>
        Circle = 0,

        /// <summary>椭圆（宽高不等）。</summary>
        Ellipse = 1,

        /// <summary>超椭圆：|x/a|^n+|y/b|^n=1。n=4 是"方中带圆"，n 越大越方。</summary>
        Superellipse = 2,
    }

    /// <summary>截面预设轮廓（截面编辑页的一排按钮）。</summary>
    public enum SectionPreset
    {
        Circle = 0,
        WideEllipse = 1,
        TallEllipse = 2,
        RoundedRect = 3,
        Rect = 4,
        Diamond = 5,
        Trapezoid = 6,
        Lens = 7,
        Barrel = 8,
    }

    /// <summary>
    /// 自由多边形的一个顶点，归一化坐标：U 横向、W 垂向，各自 ∈ [-1,1]，
    /// 乘半宽/半高才是米。归一化的好处是改宽高时形状不变、只是整体缩放。
    /// </summary>
    public sealed class SectionPoint
    {
        public double U;
        public double W;

        public SectionPoint() { }

        public SectionPoint(double u, double w) { U = u; W = w; }

        public SectionPoint Clone() { return new SectionPoint(U, W); }
    }

    /// <summary>
    /// 进气道的一个截面（气道的**内壁**，不含外罩：外罩按壁厚往外长）。
    ///
    /// 坐标：X 沿轴向后（0 = 进气口平面），Y 向上，Z 向右（和 KSP 一致，Y 是上下）。
    /// 六自由度都在这：X（轴向位置）、Y/Z（横向偏移，摆出 S 形或侧置进气口）、
    /// 宽/高（截面尺寸，各自独立 → 扁口）、圆角指数（方的还是圆的）。
    /// </summary>
    public sealed class IntakeSection
    {
        /// <summary>轴向位置（米，从进气口平面的中心算）。必须严格递增。</summary>
        public double X = 0.0;

        /// <summary>截面全宽（米，Z 方向）。</summary>
        public double Width = 0.6;

        /// <summary>截面全高（米，Y 方向）。</summary>
        public double Height = 0.6;

        /// <summary>垂直偏移（米，向上为正）。</summary>
        public double OffsetY = 0.0;

        /// <summary>横向偏移（米，向右为正）。</summary>
        public double OffsetZ = 0.0;

        /// <summary>圆角指数（2 = 椭圆，4 = 方中带圆，8 = 接近矩形）。</summary>
        public double Exponent = 2.0;

        /// <summary>形状选择：Circle/Ellipse 按宽高画椭圆，Superellipse 用 <see cref="Exponent"/>。</summary>
        public IntakeSectionShape Shape = IntakeSectionShape.Circle;

        /// <summary>壁厚（米）。外罩 = 内壁往法向长出去一个壁厚；不填按截面尺寸的 3%。</summary>
        public double Wall = 0.0;

        /// <summary>
        /// 自由多边形轮廓（归一化坐标：U/W ∈ [-1,1]，各自乘半宽/半高才是米）。
        ///
        /// 归一化是为了"改宽高而不改形状"：玩家在 2D 页里拖的是形状，宽高那两个数
        /// 仍然可以整体缩放它。为空表示用参数化圆/椭圆/超椭圆。
        /// </summary>
        public List<SectionPoint> Polygon = null;

        public bool HasPolygon
        {
            get { return Polygon != null && Polygon.Count >= 3; }
        }

        public IntakeSection() { }

        /// <summary>
        /// 真实外形宽高（米）。
        ///
        /// **和 Width/Height 不是一回事**：那两个数是归一化框，多边形只用到框的一部分。
        /// 鼓形 `r=(1+0.12cos2θ)/1.12` 的 W 最远只到 0.786，双凸透镜只到 0.55——
        /// 于是"宽 0.600 × 高 0.600 m"报出来的其实是那个框，量出来却是 0.471 m 高。
        /// 玩家看到"我的圆怎么面积对不上"就是这么来的：读数口径与实际外形脱了节。
        /// </summary>
        public void RealExtent(out double widthM, out double heightM)
        {
            if (!HasPolygon) { widthM = Width; heightM = Height; return; }
            double uMin = 1.0, uMax = -1.0, wMin = 1.0, wMax = -1.0;
            for (int i = 0; i < Polygon.Count; i++)
            {
                SectionPoint p = Polygon[i];
                if (p.U < uMin) uMin = p.U;
                if (p.U > uMax) uMax = p.U;
                if (p.W < wMin) wMin = p.W;
                if (p.W > wMax) wMax = p.W;
            }
            widthM = 0.5 * Width * (uMax - uMin);
            heightM = 0.5 * Height * (wMax - wMin);
        }

        public IntakeSection(double x, double width, double height)
        {
            X = x; Width = width; Height = height;
        }

        public IntakeSection Clone()
        {
            return new IntakeSection
            {
                X = X, Width = Width, Height = Height,
                OffsetY = OffsetY, OffsetZ = OffsetZ,
                Exponent = Exponent, Shape = Shape, Wall = Wall,
                Polygon = ClonePolygon(Polygon),
            };
        }

        /// <summary>
        /// 多边形一圈绕向的符号面积（归一化单位）。正 = 逆时针、负 = 顺时针。
        ///
        /// **为什么必须管这个**：放样网格的做法是"轴向差 × 周向差"求法线，再按 `rev` 决定三角绕序——
        /// 两者都默认顶点是逆时针排的。菱形/梯形/双凸透镜这些手写的预设偏偏是顺时针，
        /// 于是同一个截面在图上看着对、在 3D 里法线朝内、面朝里（外表面被背面剔除，看着像破洞）；
        /// 镜像（X/Y 取反）也会把绕向翻过来，所以"镜像之后形状就坏了"。
        /// 这里把绕向当成不变量：所有改顶点的入口最后都调一次，顺手把顺时针掰回逆时针。
        /// </summary>
        public double SignedArea
        {
            get
            {
                if (!HasPolygon) return 0.0;
                double sum = 0.0;
                for (int i = 0; i < Polygon.Count; i++)
                {
                    SectionPoint a = Polygon[i];
                    SectionPoint b = Polygon[(i + 1) % Polygon.Count];
                    sum += a.U * b.W - b.U * a.W;
                }
                return sum * 0.5;
            }
        }

        /// <summary>把绕向统一成逆时针（右上角看，顶点按逆时针排）。已经是逆时针就不动，返回 false。</summary>
        public bool EnsureCounterClockwise()
        {
            if (!HasPolygon || Polygon.Count < 3) return false;
            if (SignedArea >= 0.0) return false;
            Polygon.Reverse();
            return true;
        }

        /// <summary>
        /// 把多边形的**起点**转到"最右侧（U 最大），同样靠右时取更靠上"的那个顶点。
        ///
        /// **为什么非有不可**：放样采样是按"从第 0 个顶点起走过的周长比例"取的
        /// （`PolygonPoint`），参数化截面（圆/椭圆）却是从 θ=0（正右）开始。
        /// 两个截面的第 0 个点如果不在同一方位，相邻两环就是**错开一段**连起来的——
        /// 壳面上出现一道螺旋状的拧、中心体和内壁更明显；镜像会把顶点顺序倒过来，
        /// 于是"镜像一下反而正常了"。这正是玩家报的"预设最后四个 + X/Y 镜像时扭曲"。
        ///
        /// 把所有入口的起点都规整到同一处，环与环才对得上位。
        /// </summary>
        public void CanonicalStart()
        {
            if (!HasPolygon || Polygon.Count < 3) return;
            int best = 0;
            for (int i = 1; i < Polygon.Count; i++)
            {
                SectionPoint p = Polygon[i], b = Polygon[best];
                if (p.U > b.U + 1e-9 || (Math.Abs(p.U - b.U) <= 1e-9 && p.W > b.W)) best = i;
            }
            if (best == 0) return;
            List<SectionPoint> rot = new List<SectionPoint>(Polygon.Count);
            for (int i = 0; i < Polygon.Count; i++) rot.Add(Polygon[(best + i) % Polygon.Count]);
            Polygon = rot;
        }

        public static List<SectionPoint> ClonePolygon(List<SectionPoint> src)
        {
            if (src == null) return null;
            List<SectionPoint> dst = new List<SectionPoint>(src.Count);
            for (int i = 0; i < src.Count; i++)
                dst.Add(new SectionPoint { U = src[i].U, W = src[i].W });
            return dst;
        }

        /// <summary>把当前的参数化轮廓固化成多边形（32 点，逆时针）。</summary>
        public List<SectionPoint> ToPolygon(int points = 32)
        {
            List<SectionPoint> p = new List<SectionPoint>(Math.Max(8, points));
            double hw = Math.Max(Width, 1e-3) * 0.5;
            double hh = Math.Max(Height, 1e-3) * 0.5;
            for (int i = 0; i < points; i++)
            {
                double th = 2.0 * Math.PI * i / points;
                double u, w;
                OutlinePoint(th, out u, out w);
                p.Add(new SectionPoint { U = u / hw, W = w / hh });
            }
            return p;
        }

        /// <summary>实际用的圆角指数：Circle/Ellipse 一律 2。</summary>
        public double EffectiveExponent
        {
            get
            {
                if (Shape != IntakeSectionShape.Superellipse) return 2.0;
                return Math.Min(Math.Max(Exponent, 2.0), 16.0);
            }
        }

        /// <summary>这块截面的流通面积（平方米）。超椭圆有闭式解，不用数值积分。</summary>
        public double Area
        {
            get
            {
                double w = Math.Max(Width, 1e-4) * 0.5;
                double h = Math.Max(Height, 1e-4) * 0.5;
                if (HasPolygon)
                {
                    // 鞋带公式。多边形是归一化的，最后乘 hw·hh 换成平方米。
                    double sum = 0.0;
                    for (int i = 0; i < Polygon.Count; i++)
                    {
                        SectionPoint a = Polygon[i];
                        SectionPoint b = Polygon[(i + 1) % Polygon.Count];
                        sum += a.U * b.W - b.U * a.W;
                    }
                    return Math.Abs(sum) * 0.5 * w * h;
                }
                double n = EffectiveExponent;
                if (n <= 2.0001) return Math.PI * w * h;          // 椭圆
                return 4.0 * w * h * SuperellipseFactor(n);
            }
        }

        /// <summary>
        /// 截面上角度 θ 处的轮廓点（相对截面中心的横向/垂向偏移）。网格与面板都走这一个入口，
        /// 所以"图上那圈线"和"算面积用的那个形状"必然是同一个形状——两处各写一遍参数化，
        /// 迟早会出现图上是超椭圆、面积按椭圆算的错，而且从读数上看不出来。
        ///
        /// 超椭圆参数化：|cosθ|^(2/n)、|sinθ|^(2/n)。n=2 时指数正好是 1，退化成椭圆。
        /// </summary>
        public void OutlinePoint(double theta, out double u, out double w)
        {
            double a = Math.Max(Width, 1e-3) * 0.5;
            double b = Math.Max(Height, 1e-3) * 0.5;
            if (HasPolygon)
            {
                // 多边形按"周长比例"取点：θ 在这里是参数不是极角，采样沿轮廓均匀，
                // 放样网格不会在尖角处挤成一团。
                double t = theta / (2.0 * Math.PI);
                t -= Math.Floor(t);
                PolygonPoint(t, out u, out w);
                u *= a;
                w *= b;
                return;
            }
            double e = 2.0 / EffectiveExponent;
            double ct = Math.Cos(theta), st = Math.Sin(theta);
            u = Math.Sign(ct) * Math.Pow(Math.Abs(ct), e) * a;
            w = Math.Sign(st) * Math.Pow(Math.Abs(st), e) * b;
        }

        /// <summary>多边形轮廓一圈的长度（归一化单位，未乘半宽半高）。</summary>
        public double PolygonPerimeter()
        {
            double sum = 0.0;
            for (int i = 0; i < Polygon.Count; i++)
            {
                SectionPoint p = Polygon[i];
                SectionPoint q = Polygon[(i + 1) % Polygon.Count];
                double du = q.U - p.U, dw = q.W - p.W;
                sum += Math.Sqrt(du * du + dw * dw);
            }
            return Math.Max(sum, 1e-6);
        }

        /// <summary>多边形上按归一化弧长 s（0~1）取点，输出归一化坐标。</summary>
        public void PolygonPoint(double s, out double u, out double w)
        {
            double total = PolygonPerimeter();
            s -= Math.Floor(s);
            double want = s * total;
            double acc = 0.0;
            for (int i = 0; i < Polygon.Count; i++)
            {
                SectionPoint p = Polygon[i];
                SectionPoint q = Polygon[(i + 1) % Polygon.Count];
                double du = q.U - p.U, dw = q.W - p.W;
                double len = Math.Sqrt(du * du + dw * dw);
                if (len < 1e-12) continue;
                if (acc + len >= want || i == Polygon.Count - 1)
                {
                    double f = Math.Min(Math.Max((want - acc) / len, 0.0), 1.0);
                    u = p.U + du * f;
                    w = p.W + dw * f;
                    return;
                }
                acc += len;
            }
            u = Polygon[0].U;
            w = Polygon[0].W;
        }

        /// <summary>在第 index 条边的中点插一个顶点（面板上的"+ 顶点"）。</summary>
        public void InsertPolygonPoint(int index)
        {
            if (!HasPolygon) return;
            if (index < 0 || index >= Polygon.Count) index = Polygon.Count - 1;
            SectionPoint p = Polygon[index];
            SectionPoint q = Polygon[(index + 1) % Polygon.Count];
            Polygon.Insert(index + 1, new SectionPoint { U = 0.5 * (p.U + q.U), W = 0.5 * (p.W + q.W) });
            BakeMirrorBase();
        }

        /// <summary>删掉第 index 个顶点；少于 3 个就拒绝（三角形是最少的闭合形状）。</summary>
        public bool RemovePolygonPoint(int index)
        {
            if (!HasPolygon || Polygon.Count <= 3) return false;
            if (index < 0 || index >= Polygon.Count) return false;
            Polygon.RemoveAt(index);
            BakeMirrorBase();
            return true;
        }

        // ---------- 预设轮廓 ----------

        /// <summary>
        /// 换成某个常用截面。前五个只改参数化（形状+指数+长宽比），后四个直接给多边形。
        /// 注意"宽椭圆/竖椭圆"会动 Height——不然它跟"椭圆"是同一个东西，预设就没意义了。
        /// </summary>
        public void ApplyPreset(SectionPreset preset)
        {
            double w = Math.Max(Width, 0.02);
            switch (preset)
            {
                case SectionPreset.Circle:
                    Shape = IntakeSectionShape.Circle; Exponent = 2.0; Polygon = null;
                    Height = w;
                    break;
                case SectionPreset.WideEllipse:
                    Shape = IntakeSectionShape.Ellipse; Exponent = 2.0; Polygon = null;
                    Height = Math.Max(0.62 * w, 0.02);
                    break;
                case SectionPreset.TallEllipse:
                    Shape = IntakeSectionShape.Ellipse; Exponent = 2.0; Polygon = null;
                    Height = 1.60 * w;
                    break;
                case SectionPreset.RoundedRect:
                    Shape = IntakeSectionShape.Superellipse; Exponent = 6.0; Polygon = null;
                    break;
                case SectionPreset.Rect:
                    Shape = IntakeSectionShape.Superellipse; Exponent = 12.0; Polygon = null;
                    break;
                case SectionPreset.Diamond:
                    Polygon = new List<SectionPoint>
                    {
                        new SectionPoint { U = 0.0, W = 1.0 },
                        new SectionPoint { U = 1.0, W = 0.0 },
                        new SectionPoint { U = 0.0, W = -1.0 },
                        new SectionPoint { U = -1.0, W = 0.0 },
                    };
                    break;
                case SectionPreset.Trapezoid:
                    // 上窄下宽：机腹进气道那种"越往里越宽"的截面
                    Polygon = new List<SectionPoint>
                    {
                        new SectionPoint { U = -0.60, W = 1.0 },
                        new SectionPoint { U = 0.60, W = 1.0 },
                        new SectionPoint { U = 1.00, W = -1.0 },
                        new SectionPoint { U = -1.00, W = -1.0 },
                    };
                    break;
                case SectionPreset.Lens:
                    Polygon = LensPoints(14);
                    break;
                case SectionPreset.Barrel:
                    Polygon = BarrelPoints(24);
                    break;
            }
            // 预设里那几个手写的多边形按"左上→右上→右下"顺着写的，是顺时针；
            // 统一掰成逆时针，3D 法线才朝外（见 SignedArea 的注释）。
            EnsureCounterClockwise();
            // 起点也要规整：放样按"从第 0 个顶点走的周长比例"取样，起点不在正右，
            // 相邻两环就错开一段连起来，壳面上是一道螺旋状的拧（见 CanonicalStart 的注释）。
            CanonicalStart();
            // 换预设等于换了个形状，镜像基准跟着换，不然勾着的镜像会把它翻回去。
            BakeMirrorBase();
        }

        /// <summary>双凸透镜：上下各一段抛物线，两端收成尖角。</summary>
        private static List<SectionPoint> LensPoints(int n)
        {
            if (n < 3) n = 3;
            List<SectionPoint> pts = new List<SectionPoint>(n * 2);
            for (int i = 0; i < n; i++)
            {
                double t = -1.0 + 2.0 * i / (n - 1);
                pts.Add(new SectionPoint { U = t, W = 0.55 * (1.0 - t * t) });
            }
            // 回程跳过两个端点：t=±1 处上下两段重合，加上去就是零长度边
            // （顶点数比预期多两个、法线在尖角处退化成 0，模型上看着是一条亮线）。
            for (int i = n - 2; i >= 1; i--)
            {
                double t = -1.0 + 2.0 * i / (n - 1);
                pts.Add(new SectionPoint { U = t, W = -0.55 * (1.0 - t * t) });
            }
            return pts;
        }

        /// <summary>鼓形：两侧外凸到 ±1，上下收窄到约 ±0.79（径向函数 r = 1 + 0.12·cos2θ 再归一）。</summary>
        private static List<SectionPoint> BarrelPoints(int n)
        {
            if (n < 6) n = 6;
            List<SectionPoint> pts = new List<SectionPoint>(n);
            const double bulge = 0.12;
            for (int i = 0; i < n; i++)
            {
                double th = 2.0 * Math.PI * i / n;
                double r = (1.0 + bulge * Math.Cos(2.0 * th)) / (1.0 + bulge);
                pts.Add(new SectionPoint { U = r * Math.Cos(th), W = r * Math.Sin(th) });
            }
            return pts;
        }

        // ---------- 镜像 ----------

        private List<SectionPoint> _mirrorBase;
        private bool _mirrorX;
        private bool _mirrorY;

        /// <summary>X 轴镜像（上下翻）现在是"勾选"状态：勾上=W 取反，取消=回到基准。</summary>
        public bool MirrorXOn { get { return _mirrorX; } }

        /// <summary>Y 轴镜像（左右翻）的勾选状态。</summary>
        public bool MirrorYOn { get { return _mirrorY; } }

        /// <summary>
        /// 把当前轮廓记成"镜像基准"：之后两个镜像开关都以它为起点重新组合。
        ///
        /// **为什么要有基准**：以前每次按镜像都直接在顶点上取反，按第一次 W 反了、顺手把顶点顺序
        /// 掰回逆时针，按第二次 U 又反一次——两次下来不是"各自翻一次"，而是"翻转 + 旋转"，
        /// 玩家看到的是第一个开关被悄悄改掉了（"两个按钮叠在一起"）。
        /// 有基准之后，X、Y 是**两个独立的开关**：想要哪种组合，就把基准按那组符号重算一遍。
        /// 手工拖点、加减顶点、套预设之后要再调一次，否则勾着的镜像会把手改的形状抹掉。
        /// </summary>
        public void BakeMirrorBase()
        {
            _mirrorBase = HasPolygon ? ClonePolygon(Polygon) : null;
            _mirrorX = false;
            _mirrorY = false;
        }

        /// <summary>按两个开关重算轮廓；两个都关就等于回到基准。返回是否动作。</summary>
        public bool SetMirror(bool xAxis, bool yAxis)
        {
            if (!HasPolygon) return false;
            if (_mirrorBase == null || _mirrorBase.Count != Polygon.Count) BakeMirrorBase();
            if (_mirrorBase == null) return false;
            List<SectionPoint> p = new List<SectionPoint>(_mirrorBase.Count);
            for (int i = 0; i < _mirrorBase.Count; i++)
            {
                // xAxis = 绕 X 轴翻（上下翻）→ W 取反；yAxis = 绕 Y 轴翻（左右翻）→ U 取反。
                // 这里写反过一次：翻转的是"垂直于转轴"的那个坐标，X 轴镜像动的是 W。
                SectionPoint b = _mirrorBase[i];
                p.Add(new SectionPoint { U = yAxis ? -b.U : b.U, W = xAxis ? -b.W : b.W });
            }
            Polygon = p;
            EnsureCounterClockwise();
            CanonicalStart();
            _mirrorX = xAxis;
            _mirrorY = yAxis;
            return true;
        }

        /// <summary>X 轴镜像（上下翻）：把"上下翻"这个开关切一下，另一轴保持原样。</summary>
        public bool MirrorUpDown()
        {
            return SetMirror(!_mirrorX, _mirrorY);
        }

        /// <summary>Y 轴镜像（左右翻）：切"左右翻"，上下那个开关不受影响。</summary>
        public bool MirrorLeftRight()
        {
            return SetMirror(_mirrorX, !_mirrorY);
        }

        /// <summary>
        /// 1/4 镜像：只留第一象限（U≥0 且 W≥0）的顶点，再生成四份对称副本。
        /// 点数不够（象限里少于 2 个点）、或者生成的形状闭合不了，返回 false 且不动原形状。
        /// </summary>
        public bool MirrorQuarter()
        {
            string why;
            return MirrorQuarter(out why);
        }

        /// <summary>
        /// 1/4 镜像：只留第一象限（U≥0 且 W≥0）的顶点，再生成四份对称副本。
        ///
        /// **不只是"点数够不够"，还要问"拼回去还是原来那个形状吗"**：
        /// 梯形这种上下不对称的形状，折进第一象限再四份展开会变成一个近似的矩形——
        /// 面积变化不大，形状却已经不是玩家画的那个了（截图里那圈"看着还行、其实变了"就是这么来的）。
        /// 所以拼完先在 24 个方向上比一遍半径，走样超过 12% 就整体回滚、返回 false 并说明理由。
        /// </summary>
        public bool MirrorQuarter(out string why)
        {
            why = "";
            if (!HasPolygon) { why = "这不是自由多边形（圆/椭圆/超矩形本来就对称，不用拼）"; return false; }
            List<SectionPoint> before = new List<SectionPoint>(Polygon);
            bool usedFold = false;
            List<SectionPoint> basePts = new List<SectionPoint>();
            for (int i = 0; i < Polygon.Count; i++)
            {
                SectionPoint p = Polygon[i];
                if (p.U < -1e-6 || p.W < -1e-6) continue;
                double u = Math.Max(p.U, 0.0), w = Math.Max(p.W, 0.0);
                // 原点（型线中心）在四象限拼起来之后是内部点，留着会让轮廓凹进去一块，
                // 表现是"镜像完面积不是四倍，反而更小"。
                if (u < 1e-9 && w < 1e-9) continue;
                basePts.Add(new SectionPoint { U = u, W = w });
            }
            if (basePts.Count < 2)
            {
                // 第一象限里几乎没有点（比如用户只在下半平面画过）：把整条轮廓折进来再试一次。
                // 以前这里直接返回 false，界面上只是"点了没反应"，玩家会以为按钮坏了。
                List<SectionPoint> folded = new List<SectionPoint>(Polygon.Count);
                for (int i = 0; i < Polygon.Count; i++)
                {
                    SectionPoint p = Polygon[i];
                    double fu = Math.Abs(p.U), fw = Math.Abs(p.W);
                    if (fu < 1e-9 && fw < 1e-9) continue;
                    AddUnique(folded, fu, fw);
                }
                if (folded.Count < 2)
                {
                    why = "第一象限里的点不够（至少要 2 个），而且整圈折进来也不够";
                    return false;
                }
                basePts = folded;
                usedFold = true;
            }

            List<SectionPoint> pts = new List<SectionPoint>(basePts.Count * 4);
            for (int i = 0; i < basePts.Count; i++)
            {
                SectionPoint b = basePts[i];
                AddUnique(pts, b.U, b.W);
                AddUnique(pts, -b.U, b.W);
                AddUnique(pts, b.U, -b.W);
                AddUnique(pts, -b.U, -b.W);
            }
            if (pts.Count < 3) return false;

            // 按极角排序：绕一圈的顶点顺序才是闭合不自交的（乱序会让鞋带面积算成负数或零）。
            pts.Sort(delegate (SectionPoint a, SectionPoint b2)
            {
                return Math.Atan2(a.W, a.U).CompareTo(Math.Atan2(b2.W, b2.U));
            });

            // 同一个方向上如果有两个点（一个在外圈、一个在里圈），只能留外圈那个：
            // 沿射线来回跳会让轮廓自交，面积算出来偏小。
            List<SectionPoint> ring = new List<SectionPoint>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                SectionPoint p = pts[i];
                double ang = Math.Atan2(p.W, p.U);
                double rad = p.U * p.U + p.W * p.W;
                if (ring.Count > 0)
                {
                    SectionPoint last = ring[ring.Count - 1];
                    if (Math.Abs(Math.Atan2(last.W, last.U) - ang) < 1e-6)
                    {
                        if (rad > last.U * last.U + last.W * last.W) ring[ring.Count - 1] = p;
                        continue;
                    }
                }
                ring.Add(p);
            }
            if (ring.Count < 3) { Polygon = before; why = "拼出来的轮廓闭合不了（点数不够），没动形状"; return false; }
            Polygon = ring;
            // 极角升序本来就是逆时针，这里再兜一次底：以后有人改了排序方式也不会把绕向弄反。
            EnsureCounterClockwise();

            // 形状比对：四象限拼回来的轮廓，在 24 个方向上半径都要和原来差不多。
            // 只比面积会放过梯形这类"面积凑巧接近、形状已经变了"的情况。
            //
            // **走了折象限那条路就不比**：折进来的点集本来就只保留 |U|、|W|，
            // 拿它去跟折之前的原始轮廓（可能整条都在下半平面）比半径，必然差一大截，
            // 结果是"合法的折象限被自己判成不对称"。折象限的产物按构造就是四份对称的。
            if (!usedFold)
            {
                double worst = 0.0;
                for (int k = 0; k < 24; k++)
                {
                    double th = k * (2.0 * Math.PI / 24.0);
                    double r0 = RingRadius(before, th);
                    double r1 = RingRadius(Polygon, th);
                    if (r0 <= 1e-6) continue;
                    worst = Math.Max(worst, Math.Abs(r1 - r0) / r0);
                }
                if (worst > 0.12)
                {
                    Polygon = before;
                    why = string.Format("这个形状上下/左右不对称：拼成四象限后外轮廓最大偏了 {0:P0}，" +
                                        "已经不是原来那条线了。要么先用对称的预设，要么别开 XY 轴对称", worst);
                    return false;
                }
            }
            CanonicalStart();
            BakeMirrorBase();
            return true;
        }

        /// <summary>从原点沿 <paramref name="theta"/> 方向打到轮廓上的距离（找不到返回 0）。</summary>
        private static double RingRadius(List<SectionPoint> ring, double theta)
        {
            if (ring == null || ring.Count < 3) return 0.0;
            double du = Math.Cos(theta), dw = Math.Sin(theta);
            double best = double.MaxValue;
            for (int i = 0; i < ring.Count; i++)
            {
                SectionPoint a = ring[i], b = ring[(i + 1) % ring.Count];
                double eu = b.U - a.U, ew = b.W - a.W;
                // 联立 a + t·e = s·d，解出 s（t∈[0,1] 且 s>0 才算打到边上）
                double den = -eu * dw + du * ew;
                if (Math.Abs(den) < 1e-12) continue;
                double t = (a.U * dw - du * a.W) / den;
                double s = (-eu * a.W + a.U * ew) / den;
                if (t < -1e-9 || t > 1.0 + 1e-9 || s <= 1e-9) continue;
                if (s < best) best = s;
            }
            return best == double.MaxValue ? 0.0 : best;
        }

        private static void AddUnique(List<SectionPoint> into, double u, double w)
        {
            for (int i = 0; i < into.Count; i++)
                if (Math.Abs(into[i].U - u) < 1e-6 && Math.Abs(into[i].W - w) < 1e-6) return;
            into.Add(new SectionPoint { U = u, W = w });
        }

        /// <summary>湿周长（米，内壁一圈）。超椭圆用等面积椭圆的 Ramanujan 近似，误差 &lt;1%，够算摩擦与质量。</summary>
        public double Perimeter
        {
            get
            {
                double w = Math.Max(Width, 1e-4) * 0.5;
                double h = Math.Max(Height, 1e-4) * 0.5;
                if (HasPolygon)
                {
                    // 多边形：直接把每段斜边加起来（乘回米制）。
                    double sum = 0.0;
                    for (int i = 0; i < Polygon.Count; i++)
                    {
                        SectionPoint p = Polygon[i];
                        SectionPoint q = Polygon[(i + 1) % Polygon.Count];
                        double du = (q.U - p.U) * w, dw = (q.W - p.W) * h;
                        sum += Math.Sqrt(du * du + dw * dw);
                    }
                    return sum;
                }
                double n = EffectiveExponent;
                if (n > 2.0001)
                {
                    // 同面积椭圆：a·b = w·h/√(1/π·4·factor) —— 先把超椭圆折成等面积椭圆再量周长
                    double k = Math.Sqrt(SuperellipseFactor(n) * 4.0 / Math.PI);
                    w *= k; h *= k;
                }
                double a = Math.Max(w, h), b = Math.Min(w, h);
                double t = (a - b) / (a + b);
                return Math.PI * (a + b) * (1.0 + 3.0 * t * t / (10.0 + Math.Sqrt(4.0 - 3.0 * t * t)));
            }
        }

        /// <summary>壁厚：没填按截面平均尺寸的 3%，再夹到 1 mm~5 cm。</summary>
        public double EffectiveWall
        {
            get
            {
                if (Wall > 0.0) return Math.Min(Wall, 0.20);
                double mean = 0.5 * (Width + Height);
                return Math.Min(Math.Max(mean * 0.03, 0.001), 0.05);
            }
        }

        /// <summary>
        /// 超椭圆面积系数：area = 4ab·Γ(1+1/n)²/Γ(1+2/n) ÷ (4ab) —— 这里直接给 Γ 那一项。
        /// n=2 时 = π/4。写成静态是为了让 <see cref="Area"/> 与测试能各自调用。
        /// </summary>
        internal static double SuperellipseFactor(double n)
        {
            double g1 = Gamma(1.0 + 1.0 / n);
            double g2 = Gamma(1.0 + 2.0 / n);
            return g1 * g1 / g2;
        }

        /// <summary>Lanczos 近似的 Γ(x)（x&gt;0），7 项、双精度误差 &lt;1e-12，够用。</summary>
        internal static double Gamma(double x)
        {
            if (x <= 0.0) return double.NaN;
            double[] c =
            {
                0.99999999999980993, 676.5203681218851, -1259.1392167224028,
                771.32342877765313, -176.61502916214059, 12.507343278686905,
                -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
            };
            if (x < 0.5) return Math.PI / (Math.Sin(Math.PI * x) * Gamma(1.0 - x));
            x -= 1.0;
            double a = c[0];
            double t = x + 7.5;
            for (int i = 1; i < 9; i++) a += c[i] / (x + i);
            return Math.Sqrt(2.0 * Math.PI) * Math.Pow(t, x + 0.5) * Math.Exp(-t) * a;
        }
    }

    /// <summary>
    /// 一条进气道型线：一串截面 + 一根中心体（可选）。
    ///
    /// 性能要的东西全部从这条型线上**量**出来，不再由"型式"决定：
    ///   捕获面积 = 第一个截面；喉道面积 = 所有截面里最小的那个；出口面积 = 最后一个截面；
    ///   压缩角 = 内壁从捕获到喉道转过的角度 + 中心体的半锥角；
    ///   弯曲角 = 各截面中心偏移连起来的折线角。
    /// 所以"把唇口那个截面缩小一点"这件事会同时改图、改流量、改激波级数，不需要再去动别的数字。
    /// </summary>
    public sealed class IntakeProfile
    {
        public const int MinSections = 2;
        public const int MaxSections = 24;

        public List<IntakeSection> Sections = new List<IntakeSection>();

        /// <summary>中心体从前端面往后延伸的长度（米）。0 = 没有中心体（皮托/轴对称壳）。</summary>
        public double SpinnerLength = 0.0;

        /// <summary>中心体最大半径 / 进气口半高。1 = 把口堵满。</summary>
        public double SpinnerRadiusRatio = 0.0;

        /// <summary>中心体半锥角（度）。实际量出来的压角用它的一半（锥面转半角、侧板再转半角）。</summary>
        public double SpinnerHalfAngleDeg = 8.0;

        /// <summary>中心体顶点到口的轴向距离（米）：0 = 顶点就在口平面上。</summary>
        public double SpinnerTipX = 0.0;

        /// <summary>一件缺省的进气道：直筒 + 一点收缩，形状跟老"轴对称"差不多。</summary>
        public static IntakeProfile Default(double length, double captureDiameter)
        {
            double d = captureDiameter > 0.0 ? captureDiameter : 0.6;
            double L = length > 0.0 ? length : 1.0;
            IntakeProfile p = new IntakeProfile();
            // 四段而不是两段：唇口 → 喉道 → 扩压 → 发动机面。
            // 两段放样只有一个锥面，收扩的分界落在半路上、看上去就是"一根直筒外加一道折"；
            // 玩家自己加到四段才能得到的样子，没有理由让他每次手点两下。
            // 喉道放在 32% 处、收到 0.88，后面缓慢扩到发动机面——这是亚声速皮托扩压器的常见比例。
            p.Sections.Add(new IntakeSection(0.0, d, d));
            p.Sections.Add(new IntakeSection(0.32 * L, 0.88 * d, 0.88 * d));
            p.Sections.Add(new IntakeSection(0.66 * L, 0.96 * d, 0.96 * d));
            p.Sections.Add(new IntakeSection(L, d, d));
            return p;
        }

        // 只要给了长度就算有中心体：半径比没填时按 0.60 兜底。
        // 反过来（长度 0 而半径比非 0）不算——那是一条长度为 0 的锥，等于没有。
        // 面板上玩家拖的是「中心体长度」，拖出来的东西必须看得见，
        // 否则会出现"数值动了、模型没动"这种最难查的抱怨。
        public bool HasSpinner { get { return SpinnerLength > 1e-4; } }

        /// <summary>中心体半径比（半径 / 首段半高），没填按 0.60。</summary>
        public double EffectiveSpinnerRatio
        {
            get { return SpinnerRadiusRatio > 1e-3 ? Math.Min(SpinnerRadiusRatio, 0.95) : 0.60; }
        }

        public IntakeProfile Clone()
        {
            IntakeProfile p = new IntakeProfile
            {
                SpinnerLength = SpinnerLength,
                SpinnerRadiusRatio = SpinnerRadiusRatio,
                SpinnerHalfAngleDeg = SpinnerHalfAngleDeg,
                SpinnerTipX = SpinnerTipX,
            };
            for (int i = 0; i < Sections.Count; i++) p.Sections.Add(Sections[i].Clone());
            return p;
        }

        /// <summary>合法性检查。返回 false 时 <paramref name="why"/> 里是给人看的中文原因。</summary>
        public bool Validate(out string why)
        {
            if (Sections == null || Sections.Count < MinSections)
            {
                why = string.Format("型线至少要 {0} 个截面（现在 {1} 个），一个截面的气道没有长度", MinSections,
                    Sections == null ? 0 : Sections.Count);
                return false;
            }
            if (Sections.Count > MaxSections)
            {
                why = string.Format("截面最多 {0} 个（现在 {1} 个）", MaxSections, Sections.Count);
                return false;
            }
            for (int i = 0; i < Sections.Count; i++)
            {
                IntakeSection s = Sections[i];
                if (s == null) { why = string.Format("第 {0} 个截面是空的", i); return false; }
                if (!Finite(s.X) || !Finite(s.Width) || !Finite(s.Height) ||
                    !Finite(s.OffsetY) || !Finite(s.OffsetZ))
                {
                    why = string.Format("第 {0} 个截面有非有限数（NaN/Inf）", i);
                    return false;
                }
                if (s.Width <= 0.0 || s.Height <= 0.0)
                {
                    why = string.Format("第 {0} 个截面尺寸不是正数（{1:F2}×{2:F2} m），截面面积为 0 → 气道断开了", i, s.Width, s.Height);
                    return false;
                }
                if (s.Polygon != null)
                {
                    if (s.Polygon.Count < 3)
                    {
                        why = string.Format("第 {0} 个截面的多边形只有 {1} 个顶点，闭合不了", i, s.Polygon.Count);
                        return false;
                    }
                    for (int k = 0; k < s.Polygon.Count; k++)
                    {
                        SectionPoint p = s.Polygon[k];
                        if (p == null || !Finite(p.U) || !Finite(p.W))
                        {
                            why = string.Format("第 {0} 个截面的第 {1} 个顶点有非有限数", i, k);
                            return false;
                        }
                    }
                }
                if (i > 0 && s.X <= Sections[i - 1].X + 1e-6)
                {
                    why = string.Format("第 {0} 个截面的轴向位置 {1:F3} m 没有比前一个（{2:F3} m）更靠后：截面必须按顺序排",
                        i, s.X, Sections[i - 1].X);
                    return false;
                }
            }
            if (!Finite(SpinnerLength) || SpinnerLength < 0.0)
            {
                why = "中心体长度不是非负数";
                return false;
            }
            why = "";
            return true;
        }

        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // ---------- 量出来的几何 ----------

        public double Length
        {
            get
            {
                if (Sections == null || Sections.Count < 2) return 0.0;
                return Sections[Sections.Count - 1].X - Sections[0].X;
            }
        }

        /// <summary>捕获面积（第一个截面）。</summary>
        public double CaptureArea { get { return Sections != null && Sections.Count > 0 ? Sections[0].Area : 0.0; } }

        /// <summary>出口面积（最后一个截面）。</summary>
        public double ExitArea
        {
            get { return Sections != null && Sections.Count > 0 ? Sections[Sections.Count - 1].Area : 0.0; }
        }

        /// <summary>喉道截面下标（面积最小的那个）。</summary>
        public int ThroatIndex
        {
            get
            {
                if (Sections == null || Sections.Count == 0) return 0;
                int k = 0;
                double a = double.MaxValue;
                for (int i = 0; i < Sections.Count; i++)
                {
                    double s = Sections[i].Area;
                    if (s < a) { a = s; k = i; }
                }
                return k;
            }
        }

        public double ThroatArea
        {
            get
            {
                if (Sections == null || Sections.Count == 0) return 0.0;
                return Sections[ThroatIndex].Area;
            }
        }

        /// <summary>喉道/捕获。这个数直接就是老模型里的 <c>ThroatRatio</c>。</summary>
        public double ThroatRatio
        {
            get
            {
                double c = CaptureArea;
                return c > 1e-9 ? ThroatArea / c : 0.0;
            }
        }

        /// <summary>等面积圆直径（米）——给"口径"这种只认单个数字的地方用。</summary>
        public double EquivalentCaptureDiameter
        {
            get
            {
                double a = CaptureArea;
                return a > 0.0 ? 2.0 * Math.Sqrt(a / Math.PI) : 0.0;
            }
        }

        /// <summary>
        /// 压缩角：从捕获截面走到喉道，气道内壁转过多少度（折成"总转角"，与激波模型的口径一致）。
        ///
        /// 轴对称进气道这是外压缩锥的半锥角；扁口二维进气道这是上下唇的斜板角；
        /// 两者相加就是那道斜激波要吃掉的转角。没有中心体时只算内壁收缩。
        /// </summary>
        public double CompressionDeg
        {
            get
            {
                if (Sections == null || Sections.Count < 2) return 0.0;
                int k = ThroatIndex;
                if (k == 0) k = 1;
                IntakeSection a = Sections[0], b = Sections[k];
                double dx = b.X - a.X;
                if (dx <= 1e-6) return 0.0;
                // 用"半高"当特征半径：扁口看的是上下唇的收缩，不是等效圆
                double r0 = Math.Max(a.Height * 0.5, 1e-4);
                double r1 = Math.Max(b.Height * 0.5, 1e-4);
                double cowl = Math.Atan2(Math.Max(r0 - r1, 0.0), dx) * 180.0 / Math.PI;
                double spin = HasSpinner ? Math.Min(Math.Abs(SpinnerHalfAngleDeg), 30.0) : 0.0;
                return Math.Min(cowl + spin, 45.0);
            }
        }

        /// <summary>
        /// 压缩级数：内壁转角在某段上明显变陡的地方算一级。
        /// 为什么要分级：两级 6.5° 比一级 13° 省总压（激波弱、熵增小），
        /// 把"内壁有几个折点"直接变成"有几道斜激波"是最省事的物理映射。
        /// </summary>
        public int CompressionStages
        {
            get
            {
                if (Sections == null || Sections.Count < 3) return 1;
                int k = ThroatIndex;
                if (k < 2) return 1;
                int stages = 1;
                double prev = SegmentAngle(0, 1);
                for (int i = 1; i < k; i++)
                {
                    double cur = SegmentAngle(i, i + 1);
                    if (cur > prev * 1.35 + 0.75) stages++;   // 变陡 35%（且至少多半度）算一个折点
                    prev = cur;
                }
                return Math.Min(stages, 3);
            }
        }

        /// <summary>第 [i, i+1] 段内壁的收缩角（度，正值表示往里收）。</summary>
        public double SegmentAngle(int i, int j)
        {
            if (Sections == null || j >= Sections.Count || i < 0) return 0.0;
            IntakeSection a = Sections[i], b = Sections[j];
            double dx = b.X - a.X;
            if (dx <= 1e-6) return 0.0;
            double r0 = Math.Max(a.Height * 0.5, 1e-4);
            double r1 = Math.Max(b.Height * 0.5, 1e-4);
            return Math.Atan2(Math.Max(r0 - r1, 0.0), dx) * 180.0 / Math.PI;
        }

        /// <summary>管道弯曲角（度）：各截面中心连线转过的角度之和。</summary>
        public double BendDeg
        {
            get
            {
                if (Sections == null || Sections.Count < 3) return 0.0;
                double total = 0.0;
                for (int i = 1; i < Sections.Count - 1; i++)
                {
                    double ax = Sections[i].X - Sections[i - 1].X;
                    double ay = Sections[i].OffsetY - Sections[i - 1].OffsetY;
                    double az = Sections[i].OffsetZ - Sections[i - 1].OffsetZ;
                    double bx = Sections[i + 1].X - Sections[i].X;
                    double by = Sections[i + 1].OffsetY - Sections[i].OffsetY;
                    double bz = Sections[i + 1].OffsetZ - Sections[i].OffsetZ;
                    double la = Math.Sqrt(ax * ax + ay * ay + az * az);
                    double lb = Math.Sqrt(bx * bx + by * by + bz * bz);
                    if (la < 1e-6 || lb < 1e-6) continue;
                    double cos = (ax * bx + ay * by + az * bz) / (la * lb);
                    cos = Math.Min(Math.Max(cos, -1.0), 1.0);
                    total += Math.Acos(cos) * 180.0 / Math.PI;
                }
                return Math.Min(total, 90.0);
            }
        }

        /// <summary>湿面积（平方米）：各段按截头棱台侧面积算，再加中心体表面。质量与摩擦要用。</summary>
        public double WettedArea
        {
            get
            {
                double A = 0.0;
                if (Sections != null)
                {
                    for (int i = 1; i < Sections.Count; i++)
                    {
                        IntakeSection a = Sections[i - 1], b = Sections[i];
                        double dx = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.OffsetY - a.OffsetY, 2) +
                                              Math.Pow(b.OffsetZ - a.OffsetZ, 2));
                        A += 0.5 * (a.Perimeter + b.Perimeter) * dx;
                    }
                }
                if (HasSpinner)
                {
                    double r = SpinnerRadius * 0.5 * (Sections.Count > 0 ? Sections[0].Height : 0.6);
                    double l = Math.Sqrt(SpinnerLength * SpinnerLength + r * r);
                    A += Math.PI * r * l;      // 圆锥侧面（底面开口）
                }
                return A;
            }
        }

        /// <summary>中心体最大半径（米）。</summary>
        public double SpinnerRadius
        {
            get
            {
                if (!HasSpinner || Sections == null || Sections.Count == 0) return 0.0;
                return EffectiveSpinnerRatio * Sections[0].Height * 0.5;
            }
        }

        /// <summary>在 x 处插值出截面（给网格用）。超出范围夹到端点。</summary>
        public IntakeSection Sample(double x)
        {
            if (Sections == null || Sections.Count == 0) return new IntakeSection(0, 0.6, 0.6);
            if (Sections.Count == 1 || x <= Sections[0].X) return Sections[0].Clone();
            int last = Sections.Count - 1;
            if (x >= Sections[last].X) return Sections[last].Clone();
            for (int i = 1; i <= last; i++)
            {
                if (x <= Sections[i].X)
                {
                    IntakeSection a = Sections[i - 1], b = Sections[i];
                    double dx = b.X - a.X;
                    double t = dx > 1e-9 ? (x - a.X) / dx : 0.0;
                    return new IntakeSection
                    {
                        X = x,
                        Width = a.Width + (b.Width - a.Width) * t,
                        Height = a.Height + (b.Height - a.Height) * t,
                        OffsetY = a.OffsetY + (b.OffsetY - a.OffsetY) * t,
                        OffsetZ = a.OffsetZ + (b.OffsetZ - a.OffsetZ) * t,
                        Exponent = a.Exponent + (b.Exponent - a.Exponent) * t,
                        Shape = t < 0.5 ? a.Shape : b.Shape,
                        Wall = a.Wall + (b.Wall - a.Wall) * t,
                    };
                }
            }
            return Sections[last].Clone();
        }

        /// <summary>
        /// 中心体在 x 处的半径（米）。x 从 <see cref="SpinnerTipX"/> 起算，超过 <see cref="SpinnerLength"/> 就没了。
        /// 形状是"先锥后柱"：锥段按半锥角长半径，长到最大就变直。
        /// </summary>
        public double SpinnerRadiusAt(double x)
        {
            if (!HasSpinner) return 0.0;
            double t = x - SpinnerTipX;
            if (t <= 0.0 || t > SpinnerLength) return 0.0;
            double rMax = SpinnerRadius;
            double tip = Math.Tan(SpinnerHalfAngleDeg * Math.PI / 180.0) * t;
            // 锥长不够长到最大半径时就是一段锥；够长之后是柱
            return Math.Min(tip, rMax);
        }
    }
}