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

        private static readonly string[] KindNames =
        {
            "轴对称 axial", "皮托 pitot", "斜板 ramp", "锥体 cone"
        };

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

            // ---- 型式 ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("型式", GUILayout.Width(90f));
            int kind = (int)sp.Kind;
            if (GUILayout.Toggle(kind == 0, KindNames[0], GUILayout.Width(100f))) kind = 0;
            if (GUILayout.Toggle(kind == 1, KindNames[1], GUILayout.Width(100f))) kind = 1;
            if (GUILayout.Toggle(kind == 2, KindNames[2], GUILayout.Width(100f))) kind = 2;
            if (GUILayout.Toggle(kind == 3, KindNames[3], GUILayout.Width(100f))) kind = 3;
            sp.Kind = (IntakeKind)kind;
            GUILayout.EndHorizontal();
            Row("  " + HintOf(sp.Kind));

            // ---- 超声速模型 ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("超声速模型", GUILayout.Width(90f));
            bool empirical = sp.Model == RecoveryModel.Empirical;
            if (GUILayout.Toggle(empirical, "经验曲线", GUILayout.Width(100f))) sp.Model = RecoveryModel.Empirical;
            if (GUILayout.Toggle(!empirical, "真激波", GUILayout.Width(100f))) sp.Model = RecoveryModel.Shock;
            GUILayout.EndHorizontal();
            double dm = Intake.DesignMachOf(sp, double.NaN);
            Row(sp.Model == RecoveryModel.Shock
                ? string.Format("  真激波：压缩角 {0:F1}°（按设计 M{1:F2} 定）｜M2 的 θmax {2:F1}°、M1.5 只有 {3:F1}°，超了就脱体",
                    Intake.RampHalfAngleDeg(sp.Kind, dm), dm,
                    Shock.MaxDeflectionDeg(2.0), Shock.MaxDeflectionDeg(1.5))
                : "  经验曲线：MIL-E-5008B 拟合，Ma1.5 以上明显偏乐观（真激波会低一截）");

            // ---- 几何与损失 ----
            Slider("捕获直径 m", 0.0, 3.0, ref sp.CaptureDiameter, "F2", "（0 = 缺省 0.6 m）");
            Slider("喉道/捕获", 0.0, 1.2, ref sp.ThroatRatio, "F2", "（0 = 按型式：皮托 0.95/斜板 0.90/锥体 0.88/轴对称 0.85）");
            Slider("设计迎面马赫", 0.0, 0.85, ref sp.FaceMachDesign, "F2", "（0 = 按型式）");
            Slider("抽气比例", 0.0, 0.15, ref sp.BleedFrac, "F3", "（送给座舱/冷却，直接少这些流量）");
            Slider("唇口半径 m", 0.0, 0.20, ref sp.LipRadius, "F3", "（0 = 按捕获直径自动；只影响外形与超声速钝唇）");
            Slider("管道弯曲 °", 0.0, 60.0, ref sp.DuctBendDeg, "F0", "（每 10° 约 0.8% 总压损失，还把畸变推高）");
            Slider("迎角 °", -20.0, 20.0, ref sp.AlphaDeg, "F0", "（抬机头为正）");
            Slider("侧滑角 °", -20.0, 20.0, ref sp.BetaDeg, "F0", "（侧滑的横向角只有迎角的 0.84 倍）");
            Slider("进气道长度 m", 0.2, 6.0, ref _editLength, "F2", "（唇口到发动机面的轴长，外形跟着它长）");

            GUILayout.BeginHorizontal();
            _liveShape = GUILayout.Toggle(_liveShape, " 边调边看（拖动即重建外形）", GUILayout.Width(240f));
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            Row("出口（发动机面）");
            Slider("出口直径 m", 0.0, 3.0, ref _target.exitDiameter, "F2", "（0 = 按自己的喉道）");

            // ---- 外形：型线来自 IntakeGeometry，和网格是同一份数 ----
            GUILayout.Space(6f);
            Row("—— 外形（3D 模型按这份型线长出来）——");
            IntakeShape shape = IntakeGeometry.OfPart(_edit, FaceDiameterOf(0.0), _editLength);
            Row(string.Format("  唇口 Ø{0:F2} → 喉道 Ø{1:F2} → 面 Ø{2:F2}｜轴长 {3:F2} m",
                shape.CaptureDiameter, shape.ThroatDiameter, shape.FaceDiameter, shape.Length));
            Row(string.Format("  唇口倒圆 R{0:F3} m｜{1}", shape.LipRadius,
                shape.HasCenterBody
                    ? string.Format("中心锥/斜板 压缩角 {0:F1}°（回转近似）", shape.RampAngleDeg)
                    : "无中心锥"));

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
        /// 边调边看：参数一动就重建这件零件的外形。
        /// 只在编辑器里做——飞行中重建网格没有意义（已经吸进去的气不会重组）。
        /// </summary>
        private void SyncLiveShape()
        {
            if (!_liveShape || _target == null || !HighLogic.LoadedSceneIsEditor) return;
            IntakeSpec sp = _edit;
            string stamp = string.Format("{0}|{1:R}|{2:R}|{3:R}|{4:R}|{5:R}|{6:R}|{7:R}",
                (int)sp.Kind, sp.CaptureDiameter, sp.ThroatRatio, sp.FaceMachDesign,
                sp.LipRadius, sp.DuctBendDeg, _editLength, _target.FaceDiameter);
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