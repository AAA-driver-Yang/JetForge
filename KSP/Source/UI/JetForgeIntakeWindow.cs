using System;
using System.Collections.Generic;
using JetForge.Core;
using JetForge.KSP;
using UnityEngine;

namespace JetForge.UI
{
    /// <summary>
    /// 独立进气道的**自己的**设计面板。
    ///
    /// 为什么不是发动机面板里加一页：那是"发动机的一个部件"。玩家要的是可以单独装、
    /// 单独调、单独拆的进气系统——一架飞机挂两件，各自型式不同、直径不同，这在一块
    /// 只能编辑"当前选中那台发动机"的面板里表达不出来。
    ///
    /// 面板改的是一份草稿（<see cref="_edit"/>），"应用"才写回零件；
    /// 取消/关闭会把草稿丢掉，与发动机设计器同一套规矩。
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class JetForgeIntakeWindow : MonoBehaviour
    {
        private const int WindowId = 0x4A51;
        private static JetForgeIntakeWindow _instance;

        private ModuleJetForgeIntake _target;
        private IntakeSpec _edit;
        private Rect _rect = new Rect(250f, 110f, 560f, 520f);
        private Vector2 _scroll;
        private bool _visible;
        private string _status = "";
        /// <summary>编辑中的长度（还没有应用）。</summary>
        private double _editLength = 1.2;
        /// <summary>边调边看：拖动滑杆就重建外形，不用非按「应用」。编辑器里才有意义。</summary>
        private bool _liveShape = true;
        private string _shapeStamp = "";
        /// <summary>型线的直接操作视图（侧视/俯视两页，拖点改几何）。</summary>
        private readonly IntakeProfileView _view = new IntakeProfileView();

        /// <summary>单截面 2D 页（改宽高与偏移的地方，见 <see cref="IntakeSectionView"/>）。</summary>
        private readonly IntakeSectionView _sectionView = new IntakeSectionView();
        /// <summary>数值框里"玩家打到一半"的原文（键 = 截面下标 + 字段），见 <see cref="Field"/>。</summary>
        private readonly Dictionary<string, string> _fieldBuf = new Dictionary<string, string>();

        // 「轴对称/皮托/斜板/锥体」这张型式表原本挂在面板上让玩家选，
        // 现在自定义件的几何来自型线，型式只剩原版件内部的反推口径（StockIntakeBridge），
        // 面板这里不再需要它——留着只会让人以为"选型式"还是件要做的事。
        private static readonly double[] ProbeMachs = { 0.0, 0.6, 0.9, 1.2, 1.6, 2.0 };

        public static void Open(ModuleJetForgeIntake target)
        {
            if (_instance == null)
            {
                GameObject go = new GameObject("JetForgeIntakeWindow");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<JetForgeIntakeWindow>();
            }
            _instance.Bind(target);
        }

        private void Bind(ModuleJetForgeIntake target)
        {
            _target = target;
            _edit = target != null && target.Spec != null ? target.Spec.Clone() : new IntakeSpec();
            _editLength = target != null && target.length > 0.05 ? target.length : 1.2;
            _shapeStamp = "";
            _visible = true;
        }

        private void Update()
        {
            // 零件被拆掉/飞船换掉时窗口不该继续指向一只空引用。
            if (_target == null || _target.part == null) { _visible = false; }
        }

        private void OnGUI()
        {
            if (!_visible || _target == null) return;
            if (!HighLogic.LoadedSceneIsEditor && !HighLogic.LoadedSceneIsFlight) return;
            _rect = GUILayout.Window(WindowId, _rect, Draw, "JetForge · 进气道设计器",
                                     HighLogic.Skin != null ? HighLogic.Skin.window : GUI.skin.window);
        }

        private void Draw(int id)
        {
            IntakeSpec sp = _edit;
            TechLevel tech = _target.Tech;

            GUILayout.BeginVertical();
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUILayout.ExpandHeight(true));

            Row(string.Format("零件：{0}｜技术代 {1}｜出口 Ø{2:F2} m", _target.DisplayName,
                _target.techName, _target.FaceDiameter));

            // ---- 型式：自定义件没有型式可选 ----
            // 「皮托/斜板/锥体/轴对称」是**原版进气道**的分类口径：原版件的形状是零件模型定死的，
            // 我们只能从它的 machCurve 与外形反推它属于哪一类。
            // 自定义件的形状由下面那条型线直接给出——有型线就不需要"我是哪一类"这个问题，
            // 压缩角、级数、喉道比全是量出来的。所以这里只留一行说明，不再给四个开关。
            sp.Model = RecoveryModel.Shock;
            if (_edit.Shape != null && _edit.Shape.Sections.Count >= IntakeProfile.MinSections)
            {
                Row(string.Format("  几何来自型线（压缩角 {0:F1}°、{1} 级、弯曲 {2:F1}°），不选型式",
                    _edit.Shape.CompressionDeg, _edit.Shape.CompressionStages, _edit.Shape.BendDeg));
            }
            else
            {
                Row("  还没有型线：下面按老口径兜底，建了型线之后这几项全部由型线量出来");
            }
            double dm = Intake.DesignMachOf(sp, double.NaN);
            Row(string.Format("  真激波（设计 M{0:F2}）：M2 的 θmax {1:F1}°、M1.5 只有 {2:F1}°，超过压缩角就脱体（恢复按正激波算）",
                dm, Shock.MaxDeflectionDeg(2.0), Shock.MaxDeflectionDeg(1.5)));

            // ---- 型线：拖点改几何（多自由度，不再是滑杆） ----
            //
            // 这里以前是七根滑杆（捕获直径/喉道比/弯曲角/…），每根各改一个"比例"，
            // 彼此之间没有几何关系——玩家没法回答"我这个唇口到底长什么样"。
            // 现在换成一条截面序列：拖边缘改粗细、拖中心改上下、横向拖改位置，
            // 捕获面积、喉道比、压缩角、弯曲角全部由这条型线**量**出来（IntakeProfile）。
            GUILayout.Space(6f);
            Row("—— 型线（拖边缘改尺寸｜拖中心改偏移｜横向拖改轴向｜Shift 微调）——");
            EnsureProfile();
            IntakeProfile prof = _edit.Shape;
            if (prof != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_view.TopView ? "看侧视" : "看俯视", GUILayout.Width(78f)))
                    _view.TopView = !_view.TopView;
                if (GUILayout.Button("加截面", GUILayout.Width(66f))) AddSection(prof);
                bool canDelete = prof.Sections.Count > IntakeProfile.MinSections;
                if (GUILayout.Button("删截面", GUILayout.Width(66f)) && canDelete)
                {
                    DeleteSection(prof);
                    SyncProfile(prof);
                }
                if (GUILayout.Button("重置型线", GUILayout.Width(76f)))
                {
                    _edit.Shape = IntakeProfile.Default(Math.Max(_editLength, 0.4), CaptureBase());
                    prof = _edit.Shape;
                    _view.Selected = 0;
                    SyncProfile(prof);
                }
                GUILayout.Label("拖完想按图纸对齐就用下面几格数值", GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();

                Rect viewRect = GUILayoutUtility.GetRect(360f, 170f, GUILayout.ExpandWidth(true));
                if (_view.Draw(viewRect, prof))
                {
                    ClearFieldBuffers();
                    SyncProfile(prof);
                }

                int sel = Mathf.Clamp(_view.Selected, 0, prof.Sections.Count - 1);
                IntakeSection sec = prof.Sections[sel];
                string kp = sel + ":";

                // 单截面 2D 页：骨架页只负责"摆在哪"，这里负责"长什么样"。
                // 拖右缘改宽、拖上缘改高、拖中心改偏移——三件事都在这一张图上直接做。
                GUILayout.Space(4f);
                GUILayout.Label("<b>这个截面的正面（朝下游看）</b>");
                Rect secRect = GUILayoutUtility.GetRect(240f, 200f, GUILayout.ExpandWidth(true));
                if (_sectionView.Draw(secRect, sec))
                {
                    if (sec.Shape == IntakeSectionShape.Circle) sec.Height = sec.Width;   // 圆就得一直是圆
                    ClearFieldBuffers();
                    SyncProfile(prof);
                }
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format("截面 {0}/{1}", sel + 1, prof.Sections.Count), GUILayout.Width(74f));
                Field(kp + "x", "轴向 m", ref sec.X, prof);
                Field(kp + "w", "宽 m", ref sec.Width, prof);
                Field(kp + "h", "高 m", ref sec.Height, prof);
                GUILayout.EndHorizontal();

                // 自由多边形：参数化圆/椭圆/超椭圆只当"初值"，想摆成什么形状就摆成什么形状。
                GUILayout.BeginHorizontal();
                if (!sec.HasPolygon)
                {
                    if (GUILayout.Button("转为自由多边形", GUILayout.Width(140f)))
                    {
                        sec.Polygon = sec.ToPolygon(24);
                        _sectionView.MarkDirty();
                        ClearFieldBuffers();
                        SyncProfile(prof);
                    }
                    GUILayout.Label("当前是参数化形状；转成多边形之后可以逐点拖动。");
                }
                else
                {
                    if (GUILayout.Button("+ 顶点", GUILayout.Width(64f)))
                    {
                        sec.InsertPolygonPoint(Math.Max(0, _sectionView.Vertex));
                        _sectionView.MarkDirty();
                        ClearFieldBuffers();
                        SyncProfile(prof);
                    }
                    if (GUILayout.Button("− 顶点", GUILayout.Width(64f)))
                    {
                        if (sec.RemovePolygonPoint(Math.Max(0, _sectionView.Vertex)))
                        {
                            _sectionView.Vertex = -1;
                            _sectionView.MarkDirty();
                            ClearFieldBuffers();
                            SyncProfile(prof);
                        }
                    }
                    if (GUILayout.Button("退回参数化", GUILayout.Width(96f)))
                    {
                        sec.Polygon = null;
                        _sectionView.Vertex = -1;
                        _sectionView.MarkDirty();
                        ClearFieldBuffers();
                        SyncProfile(prof);
                    }
                    GUILayout.Label(string.Format("{0} 个顶点｜拖顶点改形状", sec.Polygon.Count));
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                Field(kp + "y", "上下 m", ref sec.OffsetY, prof);
                Field(kp + "z", "左右 m", ref sec.OffsetZ, prof);
                if (GUILayout.Button(sec.Shape == IntakeSectionShape.Circle ? "圆"
                        : (sec.Shape == IntakeSectionShape.Ellipse ? "椭圆" : "超椭圆"), GUILayout.Width(64f)))
                {
                    sec.Shape = (IntakeSectionShape)(((int)sec.Shape + 1) % 3);
                    if (sec.Shape == IntakeSectionShape.Circle) { sec.Height = sec.Width; sec.Exponent = 2.0; }
                    ClearFieldBuffers();
                    SyncProfile(prof);
                }
                if (sec.Shape == IntakeSectionShape.Superellipse)
                    Field(kp + "n", "指数", ref sec.Exponent, prof);
                GUILayout.EndHorizontal();

                Row(string.Format("  量出来：捕获 Ø{0:F2} → 喉道 Ø{1:F2}（比 {2:F2}）→ 出口 Ø{3:F2}｜轴长 {4:F2} m",
                    prof.EquivalentCaptureDiameter,
                    2.0 * Math.Sqrt(Math.Max(prof.ThroatArea, 1e-9) / Math.PI), prof.ThroatRatio,
                    2.0 * Math.Sqrt(Math.Max(prof.ExitArea, 1e-9) / Math.PI), prof.Length));
                Row(string.Format("  压缩角 {0:F1}°（{1} 级）｜弯曲 {2:F1}°｜湿面积 {3:F2} m²｜{4}",
                    prof.CompressionDeg, prof.CompressionStages, prof.BendDeg, prof.WettedArea,
                    prof.HasSpinner ? string.Format("中心体 L{0:F2} m、半锥 {1:F1}°", prof.SpinnerLength, prof.SpinnerHalfAngleDeg)
                                    : "无中心体"));

                GUILayout.BeginHorizontal();
                Slider("中心体长度 m", 0.0, 3.0, ref prof.SpinnerLength, "F2", "（0 = 没有中心体）");
                Slider("中心体半锥 °", 2.0, 30.0, ref prof.SpinnerHalfAngleDeg, "F1", "（锥面压缩角，进激波模型）");
                GUILayout.EndHorizontal();
                SyncProfile(prof);
            }

            // ---- 独立于几何的几项 ----
            GUILayout.Space(6f);
            Slider("设计迎面马赫", 0.0, 0.85, ref sp.FaceMachDesign, "F2", "（0 = 按型式；只用来定设计点在哪，不定形状）");
            Slider("抽气比例", 0.0, 0.15, ref sp.BleedFrac, "F3", "（送给座舱/冷却，直接少这些流量）");
            Slider("唇口半径 m", 0.0, 0.20, ref sp.LipRadius, "F3", "（0 = 按捕获口径自动；只影响外形与超声速钝唇）");
            Slider("迎角 °", -20.0, 20.0, ref sp.AlphaDeg, "F0", "（抬机头为正）");
            Slider("侧滑角 °", -20.0, 20.0, ref sp.BetaDeg, "F0", "（侧滑的横向角只有迎角的 0.84 倍）");

            GUILayout.BeginHorizontal();
            _liveShape = GUILayout.Toggle(_liveShape, " 边调边看（拖动即重建外形）", GUILayout.Width(240f));
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            Row("出口（发动机面）");
            Slider("出口直径 m", 0.0, 3.0, ref _target.exitDiameter, "F2", "（0 = 按自己的喉道）");

            // ---- 实时读数：按机库里的设计高度/马赫算 ----
            GUILayout.Space(6f);
            Row("—— 这件进气道现在是什么样 ——");
            IntakeSolution s = IntakeSolver.SolvePart(_edit, FaceDiameterOf(0.0), tech, 0.0, 0.0, 0.0, double.NaN, _editLength);
            Row(string.Format("  捕获 Ø{0:F2} m（{1:F3} m²）｜喉道 {2:F3} m²｜出口 {3:F3} m²",
                s.CaptureArea > 1e-9 ? Math.Sqrt(4.0 * s.CaptureArea / Math.PI) : 0.0,
                s.CaptureArea, s.ThroatArea, s.FaceArea));
            Row(string.Format("  总压恢复 {0:F3}｜面马赫 {1:F2}｜畸变 {2:F3}", s.Tpr, s.FaceMach, s.DistortionIndex));
            Row(string.Format("  需求 {0:F1} kg/s｜可用 {1:F1} kg/s｜溢流 {2:F1} kg/s",
                s.RequiredMassFlow, s.AvailableMassFlow, s.SpillageMassFlow));
            // 这三个数以前算完就扔掉：喉道余量（负 = 喉道跟不上需求）、
            // 喉道/出口面积比（面马赫是被它卡住的）、进气道阻力（溢流按动量估的）。
            // 玩家看到"推力掉了"，答案多半在这三行里。
            Row(string.Format("  喉道余量 {0:P1}（{1}）｜喉道/出口 {2:F2}｜溢流阻力 {3:F0} N",
                s.ThroatMargin, s.ThroatChoked ? "壅塞" : "不壅塞",
                s.AreaRatioThroatFace, s.InletDrag));
            Row("  状态：" + StateText(s));
            for (int i = 0; i < s.Warnings.Count; i++) Row("  · " + s.Warnings[i]);

            // ---- 全包线 ----
            GUILayout.Space(6f);
            Row("—— 海平面全包线（静态）——");
            Row("  马赫   总压恢复   可用流量   面马赫   状态");
            for (int i = 0; i < ProbeMachs.Length; i++)
            {
                double m = ProbeMachs[i];
                IntakeSolution p = IntakeSolver.SolvePart(_edit, FaceDiameterOf(0.0), tech, 0.0, m, 0.0, double.NaN, _editLength);
                Row(string.Format("  M{0,-4:F1} {1,8:F3} {2,10:F1} {3,8:F2}   {4}",
                    m, p.Tpr, p.AvailableMassFlow, p.FaceMach, StateText(p)));
            }

            // ---- 与发动机的联系 ----
            GUILayout.Space(6f);
            Row("—— 装在机上之后 ——");
            int fed = IntakeLink.EnginesFedBy(_target.part);
            if (HighLogic.LoadedSceneIsFlight && _target.vessel != null)
            {
                double p0, t0;
                Gas.Isa((double)_target.vessel.altitude, out p0, out t0);
                double mach = _target.vessel.mach;
                IntakeSolution cur = IntakeSolver.SolvePart(_edit, FaceDiameterOf(0.0), tech,
                                                            (double)_target.vessel.altitude, mach,
                                                            0.0, double.NaN, _editLength);
                Row(string.Format("  当前 {0:F0} m / M{1:F2}：恢复 {2:F3}｜可用 {3:F1} kg/s｜{4}",
                    _target.vessel.altitude, mach, cur.Tpr, cur.AvailableMassFlow, StateText(cur)));
            }
            Row(fed > 0
                ? string.Format("  正在给 {0} 台发动机供气（{1:F0} m 以内算接上）", fed, IntakeLink.MaxDistance)
                : string.Format("  附近没有发动机：它现在只是一根管子（{0:F0} m 以内才算接上）", IntakeLink.MaxDistance));

            SyncLiveShape();

            GUILayout.EndScrollView();

            // ---- 底部按钮 ----
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_liveShape ? "应用（外形已同步）" : "应用", GUILayout.Width(_liveShape ? 180f : 100f)))
            {
                ApplyToTarget();
                _status = "已应用到这件进气道";
            }
            if (GUILayout.Button("还原", GUILayout.Width(80f)))
            {
                _edit = _target.Spec != null ? _target.Spec.Clone() : new IntakeSpec();
                _status = "已还原";
            }
            if (GUILayout.Button("同款一起改", GUILayout.Width(110f)))
            {
                ApplyToSameModel();
                _status = "同款进气道已一起改";
            }
            if (GUILayout.Button("关闭", GUILayout.Width(70f))) _visible = false;
            GUILayout.Label(_status, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        /// <summary>
        /// 同款一起改：对称放出来的每一件都是独立零件、各有各的 `Spec`，
        /// 不一起改的话玩家眼里就是"左右两个进气道一个粗一个细"。
        /// </summary>
        /// <summary>把草稿写回零件并重建外形。</summary>
        private void ApplyToTarget()
        {
            if (_target == null) return;
            _target.Spec = _edit.Clone();
            _target.length = _editLength;
            _target.RefreshMesh();
        }

        /// <summary>
        /// 草稿里还没有型线时按当前长度/口径建一条两段的默认型线。
        /// 老存档只有七个比例参数，第一次打开面板就是"把它变成一条看得见的气道"。
        /// </summary>
        private void EnsureProfile()
        {
            if (_edit.Shape != null && _edit.Shape.Sections.Count >= IntakeProfile.MinSections) return;
            _edit.Shape = IntakeProfile.Default(Math.Max(_editLength, 0.4), CaptureBase());
            _view.Selected = 0;
        }

        /// <summary>老比例参数算出来的捕获口径，用来做默认型线的起点。</summary>
        private double CaptureBase()
        {
            IntakeSpec sp = _edit.Resolved();
            if (sp.CaptureDiameter > 0.0) return sp.CaptureDiameter;
            if (_target != null && _target.exitDiameter > 0.0) return _target.exitDiameter / 0.9;
            return 0.6;
        }

        /// <summary>型线改完之后把派生量同步回草稿（长度、捕获口径、喉道比、弯曲角都由型线量）。</summary>
        private void SyncProfile(IntakeProfile prof)
        {
            if (prof == null || prof.Sections.Count < IntakeProfile.MinSections) return;
            string why;
            if (!prof.Validate(out why))
            {
                // 型线在中间状态下可能短暂非法（比如刚加了一段、位置还没调），
                // 这时候不要把垃圾写进草稿的性能参数，等它合法再说。
                _status = "型线还不能用：" + why;
                return;
            }
            _edit.Shape = prof;
            _editLength = prof.Length;
        }

        /// <summary>在前两段之间插一段（插在选中段之后，位置取中值），插完尺寸沿两邻居插值。</summary>
        private void AddSection(IntakeProfile prof)
        {
            if (prof == null || prof.Sections.Count >= IntakeProfile.MaxSections) return;
            int i = Mathf.Clamp(_view.Selected, 0, prof.Sections.Count - 2);
            IntakeSection a = prof.Sections[i];
            IntakeSection b = prof.Sections[i + 1];
            IntakeSection n = new IntakeSection(0.5 * (a.X + b.X), 0.5 * (a.Width + b.Width), 0.5 * (a.Height + b.Height));
            n.OffsetY = 0.5 * (a.OffsetY + b.OffsetY);
            n.OffsetZ = 0.5 * (a.OffsetZ + b.OffsetZ);
            n.Shape = a.Shape;
            n.Exponent = a.Exponent;
            prof.Sections.Insert(i + 1, n);
            _view.Selected = i + 1;
            SyncProfile(prof);
        }

        /// <summary>删掉选中段；至少要留两段，否则气道就连不起来了。</summary>
        private void DeleteSection(IntakeProfile prof)
        {
            if (prof == null || prof.Sections.Count <= IntakeProfile.MinSections) return;
            int i = Mathf.Clamp(_view.Selected, 0, prof.Sections.Count - 1);
            prof.Sections.RemoveAt(i);
            if (_view.Selected >= prof.Sections.Count) _view.Selected = prof.Sections.Count - 1;
            SyncProfile(prof);
        }

        /// <summary>
        /// 一格数值输入。
        ///
        /// 为什么要一格里还存一份文字：`GUILayout.TextField` 的显示内容是**我们每帧传进去的那个字符串**，
        /// 如果每帧都传 `value.ToString("F3")`，玩家打到一半的 "1." / "0.5" 会在下一帧被格式化回去，
        /// 表现是"怎么也打不进小数点"。所以打字过程中的原文留在 <c>_fieldBuf</c> 里，
        /// 只有解析成数字了才写回 value；拖动改了几何就清空缓冲，免得框里还显示旧值。
        /// </summary>
        private void Field(string key, string label, ref double value, IntakeProfile prof)
        {
            GUILayout.Label(label, GUILayout.Width(54f));
            string cur;
            if (!_fieldBuf.TryGetValue(key, out cur))
                cur = value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            string typed = GUILayout.TextField(cur, GUILayout.Width(62f));
            double v;
            if (double.TryParse(typed, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                if (Math.Abs(v - value) > 1e-9)
                {
                    value = v;
                    _fieldBuf[key] = typed;
                    SyncProfile(prof);
                }
                else
                {
                    // 打完了、和数值一致：把缓冲丢掉，下次改值（拖动）就会显示新数
                    _fieldBuf.Remove(key);
                }
            }
            else
            {
                _fieldBuf[key] = typed;   // 中间态（"-"、"0."）：留着，别格式化回去
            }
        }

        /// <summary>拖动改过几何之后清空输入框缓冲，让框里显示的是新的数。</summary>
        private void ClearFieldBuffers()
        {
            _fieldBuf.Clear();
        }

        /// <summary>
        /// 边调边看：参数一动就重建这件零件的外形。
        /// 只在编辑器里做——飞行中重建网格没有意义（已经吸进去的气不会重组）。
        /// </summary>
        private void SyncLiveShape()
        {
            if (!_liveShape || _target == null || !HighLogic.LoadedSceneIsEditor) return;
            IntakeSpec sp = _edit;
            string stamp = string.Format("{0}|{1:R}|{2:R}|{3:R}|{4:R}|{5:R}|{6:R}|{7:R}|{8}",
                (int)sp.Kind, sp.CaptureDiameter, sp.ThroatRatio, sp.FaceMachDesign,
                sp.LipRadius, sp.DuctBendDeg, _editLength, _target.FaceDiameter,
                IntakeSpecCodec.ProfileToString(sp.Shape));
            if (stamp == _shapeStamp) return;
            _shapeStamp = stamp;
            ApplyToTarget();
        }

        private void ApplyToSameModel()
        {
            if (_target == null || _target.part == null || _target.part.vessel == null) return;
            List<Part> parts = _target.part.vessel.parts;
            for (int i = 0; i < parts.Count; i++)
            {
                ModuleJetForgeIntake m = parts[i].FindModuleImplementing<ModuleJetForgeIntake>();
                if (m == null) continue;
                if (m.part.partInfo.name != _target.part.partInfo.name) continue;
                m.Spec = _edit.Clone();
                m.exitDiameter = _target.exitDiameter;
                m.techName = _target.techName;
            }
        }

        private double FaceDiameterOf(double fallback)
        {
            if (_target == null) return fallback > 0.0 ? fallback : 0.5;
            // 出口直径是编辑中的值（还没应用），用它算读数才是"改完会变成什么样"。
            if (_target.exitDiameter > 0.0) return _target.exitDiameter;
            IntakeSpec sp = _edit.Resolved();
            double capD = sp.CaptureDiameter > 0.0 ? sp.CaptureDiameter : 0.6;
            double ratio = Math.Min(Math.Max(sp.ThroatRatio, 0.2), 1.2);
            double throat = Math.PI * 0.25 * capD * capD * ratio;
            return Math.Sqrt(4.0 * throat / Math.PI);
        }

        private static string StateText(IntakeSolution s)
        {
            if (s == null || !s.Valid) return "解不出来";
            if (s.Unstarted) return "不起动";
            if (s.ThroatChoked) return "喉道壅塞";
            if (s.Spilling) return "有溢流";
            return "正常";
        }

        private static string HintOf(IntakeKind k)
        {
            switch (k)
            {
                case IntakeKind.Pitot: return "皮托：亚声速最省事，超声速靠正激波，M1.6 以上明显吃亏。";
                case IntakeKind.Ramp: return "斜板：二维外压缩，M1.2 以上开始回血，迎角敏感。";
                case IntakeKind.Cone: return "锥体：轴对称外压缩，外形干净，激波损失略大于斜板。";
                default: return "轴对称：什么都不靠，恢复系数按年代给，最容易配平。";
            }
        }

        // ---- 小工具（与主机设计器同风格，但不共享状态）----

        private static void Row(string text)
        {
            GUILayout.Label(text, GUILayout.ExpandWidth(true));
        }

        private static void Slider(string label, double min, double max, ref double v, string fmt, string hint)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110f));
            double nv = GUILayout.HorizontalSlider((float)v, (float)min, (float)max, GUILayout.Width(190f));
            if (Math.Abs(nv - v) > 1e-9) v = nv;
            GUILayout.Label(v.ToString(fmt), GUILayout.Width(62f));
            GUILayout.Label(hint, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }
    }
}