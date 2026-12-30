using System;
using System.Collections.Generic;
using System.Text;
using JetForge.Core;
using JetForge.KSP;
using UnityEngine;

namespace JetForge.UI
{
    /// <summary>
    /// 自定义发动机的独立设置页面。
    ///
    /// 为什么做成独立窗口而不是塞进右键菜单：这台机器的可调项有近三十个，
    /// 全部摊在 PAW 里会滚到看不见。FAR 和 B9 自定义机翼都是这个路子——
    /// 一个窗口、左侧标签分页、右侧实时读数，改哪一项立刻看到后果。
    ///
    /// 窗口不持有零件数据的所有权：它改的是一份草稿（_edit），点"应用"才写回零件。
    /// 这样玩家可以乱试参数而不弄坏已经飞起来的东西。
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public partial class JetForgeDesignerWindow : MonoBehaviour
    {
        private const int WindowId = 0x4A46;
        private static JetForgeDesignerWindow _instance;

        private ModuleJetForgeEngine _target;
        /// <summary>上次从零件读回来（或写回零件）的那两个设计对象。只比身份，不比字段。</summary>
        private EngineDesignData _boundDesign;
        private SimpleDesign _boundSimple;
        private EngineDesignData _edit;
        /// <summary>当前展开的压气机或涡轮。</summary>
        private object _stageEditor;
        private readonly DesignUndo _undo = new DesignUndo();
        private readonly SimpleUndo _simpleUndo = new SimpleUndo();
        private CycleResult _preview;
        private IntakeInstall _previewSource;
        private CheckReport _report;

        /// <summary>
        /// 慢车最低可用喷油量（kg/s）。跟着 `Recompute()` 一起更新——它要跑一遍非设计点反解，
        /// 不能放在 `OnGUI` 里每帧算。
        /// </summary>
        private double _idleFuel;
        private double _idleFrac;
        private double _idleFar;
        private double _idleT4;

        private Rect _rect = new Rect(100f, 54f, 1120f, 736f);
        private Vector2 _scroll;
        private int _tab;

        // 两档模式：详细模式改几何，简单模式改目标。草稿分开存，切来切去不互相覆盖。
        private bool _useSimple;
        private SimpleDesign _simpleEdit;
        private SimpleResult _simplePreview;
        private bool _visible;
        /// <summary>点了预设之后在页面上留一句这台机器的来路（含已知偏差）。</summary>
        private string _presetNote = "";

        private string _status = "";
        private string _cappedNote = "";
        private MassBreakdown _mass;
        private DesignVerdict _verdict;   // 设计评价（能不能用、差在哪），与 _preview 同一拍重算

        public static void Open(ModuleJetForgeEngine target)
        {
            if (target == null) return;
            if (_instance == null)
            {
                GameObject go = new GameObject("JetForgeDesigner");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<JetForgeDesignerWindow>();
            }
            _instance.Bind(target);
        }

        public void Bind(ModuleJetForgeEngine target)
        {
            _target = target;
            _tab = DesignTabs.General;
            _mapAlt = 11000;
            _mapMach = .85;
            _mapAb = false;
            _throttleIndex = PerformanceSweep.Steps;
            _scroll = _navScroll = _checksScroll = Vector2.zero;
            _checksOnly = false;
            _visible = true;
            ReloadFromPart(true);
        }

        /// <summary>
        /// 把零件上的设计读回草稿。
        ///
        /// 这不是"打开窗口时那一下"就够的：向导、对称件同步、从设计库载入都会**换掉零件上
        /// 那个设计对象**，而设计器这边是草稿。以前草稿只在这一行读一次，于是玩家点完向导的
        /// 「把这台初稿交给设计器」——零件上确实变了、屏幕上也写着"已生成"——可设计器手里
        /// 还是老草稿，随手拖一下滑杆就把它按老草稿写回去了。玩家看到的是"初稿无法应用到
        /// 发动机上"，真相比这更难查：它应用了，又被下一帧的草稿盖了。
        /// 判据用**对象身份**而不是字段比较：换设计一定是换了对象（ApplyDesign 收的是
        /// 一份 Clone），比字段便宜，而且不会因为"数字恰好一样"漏掉一次真正的替换。
        /// </summary>
        private void ReloadFromPart(bool quiet)
        {
            ReadPowerDraft();
            _useSimple = _target != null && _target.UseSimple;
            _edit = _target != null && _target.Design != null ? _target.Design.Clone() : new EngineDesignData();
            _simpleEdit = _target != null && _target.SimpleCfg != null ? _target.SimpleCfg.Clone() : new SimpleDesign();
            _boundDesign = _target != null ? _target.Design : null;
            _boundSimple = _target != null ? _target.SimpleCfg : null;
            _presetNote = _userMessage = _status = "";
            _compare = null;
            _history = _shared = _userEntries = null;
            _renamingPath = _selectedPath = _deletePath = null;
            _confirmSync = false;
            _stageEditor = null;
            if (_useSimple || (_tab == DesignTabs.Fan && _edit.Kind == EngineKind.Turbojet))
            {
                _tab = DesignTabs.General;
                _scroll = Vector2.zero;
            }
            Recompute();
            _undo.Reset(_edit);
            _simpleUndo.Reset(_simpleEdit);
            if (!quiet)
                _status = Loc.T("已从零件重新载入设计", "Reloaded the updated part design");
        }

        private void SwitchMode(bool simple)
        {
            _useSimple = simple;
            Navigate(DesignTabs.General);
            _navScroll = _checksScroll = Vector2.zero;
            Recompute();
            _status = Loc.T("两种模式分别保留草稿", "Each mode keeps its own draft");
        }

        private void Awake()
        {
            _instance = this;
        }

        // 编辑只更新草稿预览。性能采样器由零件在应用时更新。
        private void Recompute()
        {
            _sweep = null;
            _previewSource = _target != null ? _target.Install : null;
            IntakeInstall intake = null;
            DesignConstants dc = null;
            _status = "";
            _compare = null;
            _confirmSync = false;
            if (_useSimple)
            {
                if (_simpleEdit == null) _simpleEdit = new SimpleDesign();
                _simpleEdit.Normalize();
                _simplePreview = Simple.DesignPoint(_simpleEdit, _previewSource?.ForSampling(_simpleEdit.Tech));
                _report = Criteria.EvaluateSimple(_simpleEdit, _simplePreview.AsView(), 0.0);
            }
            else
            {
                if (_edit == null) return;
                intake = _previewSource?.ForSampling(_edit.Tech);
                dc = OffDesign.DeriveDesignConstants(_edit, intake, out _preview);
                ResultView v = Criteria.ViewOf(_preview);
                _report = Criteria.Evaluate(_edit, v, _edit.Tech, Gas.P0, 0.0);

                // 设计点那行是按热力学算的，但喉道是按"干态"定尺寸的。
                // 固定收敛喷管一开大加力就被自己的喉道憋住，玩家在这里看到的推力
                // 会比飞行中实际拿到的高——这里补一句"实际只有多少"。
                _cappedNote = "";
                try
                {
                    if (_edit.Afterburner.Enabled && !NozzleSchedule.CanVary(_edit.Nozzle))
                    {
                        OffDesignResult abr = OffDesign.Solve(_edit, _edit.DesignAlt, _edit.DesignMach, 1.0, 1.0, dc, install: intake);
                        if (abr != null && abr.Ok && abr.NozzleCapped)
                            _cappedNote = string.Format(
                                Loc.T("固定喉道限制加力流量。预计净推力 {0:F2} kN，进气量 {1:F1} kg/s。", "The fixed throat limits afterburner flow. Estimated net thrust is {0:F2} kN at {1:F1} kg/s."),
                                abr.NetThrust / 1000.0, abr.MdotAir);
                    }
                }
                catch { _cappedNote = ""; }
            }

            // 设计评价（Phase3 §6.3）：先给结论，再给数。打开这一页最想知道的是
            // "这台机器能不能用、差在哪"，逐条判据回答不了这个问题。
            try
            {
                if (!_useSimple)
                {
                    OffDesignResult vp = OffDesign.Solve(_edit, _edit.DesignAlt, _edit.DesignMach,
                        1.0, 0.0, dc, 60, install: intake);
                    _verdict = DesignVerdict.Of(_edit, vp, _report, _preview != null ? _preview.Thrust : double.NaN);
                }
                else _verdict = null;
            }
            catch { _verdict = null; }

            // 干重与造价：跟外形一起变，玩家一边拖滑杆一边就能看到推重比在掉
            try
            {
                EngineDesignData md = _useSimple ? ModuleJetForgeEngine.MeshDesignFromSimple(_simpleEdit) : _edit;
                _mass = MassCost.Estimate(md);
            }
            catch { _mass = null; }

            if (_useSimple) return;
            // 最低可用喷油量：校准一次设计常数顺手就能拿到（反解慢车那一档烧多少油）。
            // 失败了就留 0，面板不显示那一行——不显示比显示一个假数好。
            try
            {
                _idleFuel = dc != null && dc.Ok ? dc.IdleFuelFlow : 0.0;
                _idleFrac = dc != null && dc.Ok ? dc.IdleThrustFrac : 0.0;
                _idleFar = dc != null && dc.Ok ? dc.IdleFar : 0.0;
                _idleT4 = dc != null && dc.Ok ? dc.T4Idle : 0.0;
            }
            catch { _idleFuel = 0.0; _idleFrac = 0.0; _idleFar = 0.0; _idleT4 = 0.0; }
        }

        private void OnGUI()
        {
            if (!_visible || _edit == null) return;
            if (_target == null || _target.part == null) { _visible = false; return; }
            // 窗口在机库里开着的时候直接起飞？那就自己关掉。飞行中改设计不会重建外形，
            // 让玩家对着一个改不动的窗口点按钮，比直接关掉更糟。
            if (!HighLogic.LoadedSceneIsEditor) { _visible = false; return; }
            if (!ReferenceEquals(_previewSource, _target.Install)) Recompute();
            // 别处换了零件上的设计（向导 / 对称件同步 / 从库里载入）就先重读草稿，
            // 否则这一帧玩家拖的任何一根滑杆都会把那份设计写回去。
            if (_target != null
                && (!ReferenceEquals(_target.Design, _boundDesign) || !ReferenceEquals(_target.SimpleCfg, _boundSimple)))
                ReloadFromPart(false);
            GUISkin oldSkin = GUI.skin;
            GUI.skin = HighLogic.Skin;
            EventType t = Event.current.rawType;
            // Ctrl+Z 在设计器里撤销一步。窗口开着时才拦，且只拦这一条组合键——
            // 别的键照旧传给游戏（KSP 自己也用 Ctrl+Z 的地方不该被这个窗口吞掉）。
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Z
                && (Event.current.control || Event.current.command))
            {
                DoUndo();
                Event.current.Use();
            }
            // 小屏幕或者玩家把窗口拖出屏幕外时，别让窗口只能看见一半：进来先夹一次。
            _rect.width = Mathf.Min(1120f, Screen.width - 12f);
            _rect.height = Mathf.Min(736f, Screen.height - 12f);
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
            _rect = GUILayout.Window(WindowId, _rect, DrawWindow, Loc.T("JetForge · 发动机设计器", "JetForge · Engine designer"),
                GUILayout.Width(_rect.width), GUILayout.Height(_rect.height));
            GUI.skin = oldSkin;

            // 手松开或键松开时才拍快照：滑杆在拖动过程中每帧都变，逐帧记会把二十步
            // 全花在同一次拖动上。放在窗口画完之后，此时这一帧的改动都已经落到 _edit 上。
            if (t == EventType.MouseUp || t == EventType.KeyUp)
            {
                if (_useSimple) _simpleUndo.Bind(_simpleEdit);
                else _undo.Bind(_edit);
            }
        }

        private void DoUndo()
        {
            if (_useSimple ? !_simpleUndo.Has : !_undo.Has)
            {
                _status = Loc.T("没有可撤销的更改", "Nothing to undo");
                return;
            }
            if (_useSimple) _simpleEdit = _simpleUndo.Pop();
            else _edit = _undo.Pop();
            if (_tab == DesignTabs.Fan && _edit.Kind == EngineKind.Turbojet) Navigate(DesignTabs.General);
            _presetNote = "";
            Recompute();
            _status = Loc.T("已撤销上一步", "Last change undone");
        }

        private void DrawCutaway(float width)
        {
            Section(Loc.T("发动机剖视图", "Engine cutaway"));
            Note(Loc.T("悬停查看尺寸，点击图中部件或下方名称进行编辑。", "Hover for dimensions. Select a component in the drawing or the list to edit it."));
            EngineStations st = EngineGeometry.Of(_edit);
            float ratio = (float)(2.0 * st.MaxRadius / Math.Max(st.L, 0.1));
            float w = Mathf.Min(width - 8f, Mathf.Max(140f, _bodyHeight - 245f) / Mathf.Max(0.05f, ratio));
            GUILayout.Space(10f);
            Rect slot = GUILayoutUtility.GetRect(width - 8f, Mathf.Max(80f, w * ratio), GUILayout.ExpandWidth(true));
            Rect area = new Rect(slot.center.x - w / 2f, slot.y, w, slot.height);
            int jump = JetForgeCutaway.Draw(area, _edit);
            if (jump >= 0 && jump < DesignTabs.Names.Length) Navigate(jump);
            GUILayout.Label(JetForgeCutaway.Stats, _body);
            GUILayout.Space(8f);

            var shapes = JetForgeCutaway.VisibleParts;
            var names = new HashSet<string>();
            int columns = Mathf.Clamp((int)(width / 192f), 2, 4);
            float cell = Mathf.Floor((width - 8f) / columns) - 4f;
            int count = 0;
            foreach (var shape in shapes)
            {
                if (shape.Tab < 0 || shape.Tab >= DesignTabs.Names.Length || !names.Add(shape.Name)) continue;
                if (count % columns == 0) GUILayout.BeginHorizontal();
                if (GUILayout.Button(shape.Name, _button, GUILayout.Width(cell), GUILayout.MinHeight(30f))) Navigate(shape.Tab);
                if (++count % columns == 0) GUILayout.EndHorizontal();
            }
            if (count % columns != 0) GUILayout.EndHorizontal();
        }

        private void Apply()
        {
            ApplyPowerDraft();
            if (_useSimple) _target.ApplySimpleDesign(_simpleEdit.Clone());
            else _target.ApplyDesign(_edit.Clone());
            _boundDesign = _target.Design;
            _boundSimple = _target.SimpleCfg;
            _confirmSync = false;
            _status = Loc.T("已应用到零件", "Design applied to part");
        }

        // ---------- 各页 ----------

        private void DrawGeneral()
        {
            Section(Loc.T("基本设置", "Engine setup"));
            _edit.DesignName = TextField(Loc.T("名称", "Name"), _edit.DesignName);
            EngineType(ref _edit.Kind);
            TechSelector();
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(Loc.T("轴数", "Shafts")), _body, GUILayout.Width(116f));
            for (int i = 1; i <= 3; i++)
            {
                if (OptionButton(_edit.ShaftCount == i, i.ToString()) && _edit.ShaftCount != i)
                {
                    _edit.ShaftCount = i;
                    Recompute();
                }
            }
            GUILayout.EndHorizontal();

            Section(Loc.T("设计工况", "Design conditions"));
            Slider(Loc.T("设计马赫数", "Design Mach"), ref _edit.DesignMach, 0f, 2.5f, "F2", "", true);
            Slider(Loc.T("设计高度", "Design altitude"), ref _edit.DesignAlt, 0f, 20000f, "F0", " m", true);

            Section(Loc.T("尺寸与流道", "Geometry and flow path"));
            Slider(Loc.T("机匣入口直径", "Casing inlet diameter"), ref _edit.InletDiameter, 0.2f, 3f, "F2", " m", true);
            Slider(Loc.T("核心机入口直径", "Core inlet diameter"), ref _edit.CoreInletDiameter, 0f, 2f, "F2", " m", true, 0);
            if (_edit.Kind == EngineKind.Turbofan)
                Slider(Loc.T("涵道比", "Bypass ratio"), ref _edit.OverrideBpr, 0f, 12f, "F2", "", true, 0);
            Note(string.Format(Loc.T("整机长 {0:F2} m   ·   核心机入口直径 {1:F2} m", "Length {0:F2} m   ·   Core inlet diameter {1:F2} m"),
                _edit.EffectiveLength, _edit.CoreFlowDiameter));

            Section(Loc.T("发动机控制", "Engine control"));
            ControlKind eraMax = ControlSystem.Allowed(_edit.Tech);
            if (ControlSelector()) Recompute();
            if (ControlSystem.Rank(_edit.Control) > ControlSystem.Rank(eraMax))
                GUILayout.Label(string.Format(Loc.T("<color=#ffcb70>{0} 技术水平下将使用{1}。</color>", "<color=#ffcb70>The {0} technology limit applies. Effective control is {1}.</color>"),
                    _edit.TechName, ControlBtnName(eraMax)), _body);
            else if (_edit.Control == ControlKind.None)
                Note(Loc.T("油门直接控制供油量。请留意温度、转速和喘振裕度。", "Throttle directly controls fuel flow. Monitor temperature, shaft speed and surge margin."));
            else if (_edit.Control == ControlKind.Fadec)
                Note(Loc.T("数字控制按转速、温度和压气机裕度调节供油，并联动可调静子与放气活门。", "FADEC uses speed, temperature and compressor margins to coordinate fuel, variable vanes and bleed."));

            else if (_edit.Control == ControlKind.Mechanical)
                Note(Loc.T("机械调速器按转速调节供油，静子与放气按转速调度。", "Mechanical governor with speed-scheduled fuel, vanes and bleed."));
            else
                Note(Loc.T("按推力需求计量燃油，限温、限转。静子与放气按转速调度。", "Thrust-based fuel metering with temperature and speed protection. Speed-scheduled vanes and bleed."));

            Section(Loc.T("外观与声音", "Appearance and sound"));
            Selector(Loc.T("模型细节", "Model detail"), ref _edit.Detail, DetailSpec.Names);
            Slider(Loc.T("音效音量", "Sound volume"), ref _edit.SoundGain, 0f, 2f, "F2", " ×", true);
        }

        private void DrawSync()
        {
            if (_target == null || _target.UseSimple != _useSimple || !_target.HasSameTypePeer()) return;
            if (_useSimple ? _target.SimpleCfg == null : _target.Design == null) return;
            string name = _useSimple ? _target.SimpleCfg.Name : _target.Design.DesignName;
            Section(Loc.T("同型发动机", "Matching engines"));
            Note(string.Format(Loc.T("使用已应用的「{0}」覆盖本机其他同型发动机，包括单独调整过的设计。", "Overwrite all other engines of this part type on the craft with the applied design “{0}”, including customized engines."), name));
            if (!_confirmSync)
            {
                if (GUILayout.Button(Loc.T("同步已应用的设计…", "Sync applied design…"), _button)) _confirmSync = true;
                return;
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("确认覆盖", "Overwrite designs"), _button))
            {
                int count = _target.SyncToSameType();
                _status = string.Format(Loc.T("已同步 {0} 台发动机", "Updated engines  {0}"), count);
                _confirmSync = false;
            }
            if (GUILayout.Button(Loc.T("取消", "Cancel"), _button)) _confirmSync = false;
            GUILayout.EndHorizontal();
        }

        private void DrawFan()
        {
            Section(Loc.T("风扇几何", "Fan geometry"));
            Slider(Loc.T("风扇直径", "Fan diameter"), ref _edit.Fan.Diameter, 0.2f, 3.0f, "F2", " m", true);
            SliderI(Loc.T("风扇级数", "Fan stages"), ref _edit.Fan.Stages, 1, 4);
            Slider(Loc.T("轮毂比", "Hub-to-tip ratio"), ref _edit.Fan.HubTipRatio, 0.2f, 0.75f, "F2", "", true);
            Slider(Loc.T("风扇压比", "Fan pressure ratio (FPR)"), ref _edit.Fan.PressureRatio, 0.0f, 3.0f, "F2", "", true, 0);
            SliderI(Loc.T("连接轴", "Drive shaft"), ref _edit.Fan.Shaft, 1, _edit.ShaftCount);
            SliderI(Loc.T("叶片数", "Blade count"), ref _edit.Fan.BladeCount, 0, 48, true);

            Section(Loc.T("风扇传动", "Fan drive"));
            Slider(Loc.T("减速齿轮比", "Gear ratio"), ref _edit.Fan.GearRatio, 1.0f, 4.0f, "F2", "", true);
            if (_edit.Fan.GearRatio > 1.0001f)
            {
                Slider(Loc.T("齿轮效率", "Gear efficiency"), ref _edit.Fan.GearEta, 0.0f, 1.0f, "F3", "", true, 0);
                Note(string.Format(Loc.T("减速比 {0:F2}   ·   齿轮箱质量 {1:F0} kg", "Reduction ratio {0:F2}   ·   Gearbox mass {1:F0} kg"),
                    _edit.Fan.GearRatio, _mass != null ? _mass.Gearbox : 0.0));
                // 柔度跟在质量后面：同一个箱体，两个数说的是两件事（多重、多软）。
                // 扭角只有设计点解出来才有；没解出来就明说没解，不给一个看着像 0 的数。
                if (_preview != null && _preview.GearboxTorsionPresent)
                    Note(string.Format(Loc.T("扭矩 {0:F0} kN·m   ·   扭转角 {1:F3}°   ·   扭振频率 {2:F0} Hz", "Torque {0:F0} kN·m   ·   Twist {1:F3}°   ·   Frequency {2:F0} Hz"),
                        _preview.GearboxTorque / 1000.0, _preview.GearboxTwistDeg, _preview.GearboxFreqHz));
            }
            Note(string.Format(Loc.T("叶片 {0} 片   ·   涵道比 {1:F2}   ·   核心机入口直径 {2:F2} m", "{0} blades   ·   Bypass ratio {1:F2}   ·   Core inlet diameter {2:F2} m"),
                JetForgeMeshBuilder.BladesOf(_edit), _edit.BypassRatio(), _edit.CoreFlowDiameter));
        }

        private void DrawCompressors()
        {
            DrawComp(Loc.T("低压压气机 LPC", "Low-pressure compressor (LPC)"), _edit.Lpc);
            GUILayout.Space(6f);
            DrawComp(Loc.T("高压压气机 HPC", "High-pressure compressor (HPC)"), _edit.Hpc);
        }

        private void DrawComp(string title, CompressorSpec c)
        {
            Section(title);
            SliderI(Loc.T("级数", "Stages"), ref c.Stages, 0, 16);
            if (c.Stages == 0) return;
            Selector(Loc.T("压气机类型", "Compressor type"), ref c.Kind, new[] { Loc.T("轴流", "Axial"), Loc.T("离心", "Centrifugal") });
            Slider(c.Radial ? Loc.T("叶轮出口直径", "Exit diameter") : Loc.T("叶尖直径", "Tip diameter"), ref c.TipDiameter, 0.1f, 1.6f, "F2", " m", true);
            Slider(Loc.T("轮毂比", "Hub-to-tip ratio"), ref c.HubTipRatio, 0.3f, 0.92f, "F2", "", true);
            Slider(Loc.T("载荷系数倍率", "Loading factor"), ref c.PsiScale, 0.3f, 1.6f, "F2", "", true);
            SliderI(Loc.T("连接轴", "Drive shaft"), ref c.Shaft, 1, _edit.ShaftCount);
            if (c.Radial)
            {
                Slider(Loc.T("进口直径比", "Eye ratio"), ref c.EyeRatio, 0.55f, 0.9f, "F2", "", true);
                Slider(Loc.T("叶片后弯角", "Backsweep"), ref c.BacksweepDeg, 0f, 50f, "F1", "°", true);
                SliderI(Loc.T("叶轮叶片数", "Impeller blades"), ref c.ImpellerBlades, 8, 32);
                Slider(Loc.T("进口预旋角", "Prewhirl"), ref c.PrewhirlDeg, -20f, 30f, "F1", "°", true);
                Slider(Loc.T("扩压器恢复系数", "Diffuser recovery"), ref c.DiffuserRecovery, 0.6f, 0.98f, "P1", "", true);
                double rpm;
                if (_preview != null && _preview.Rpm.TryGetValue(c.Shaft, out rpm))
                {
                    string part = ReferenceEquals(c, _edit.Hpc) ? "HPC" : "LPC";
                    double pr = 1;
                    int stages = 0;
                    foreach (StageRow row in _preview.Stages)
                        if (row.Part == part) { pr *= row.Pi; stages++; }
                    if (stages == c.Stages)
                    {
                        var wheel = new Centrifugal.Wheel(c, 0);
                        Note(string.Format(Loc.T("首级进口 {0:F3} m   ·   轮缘速度 {1:F0} m/s   ·   滑移系数 {2:F3}   ·   级组压比 {3:F2}",
                            "First eye {0:F3} m   ·   Rim {1:F0} m/s   ·   Slip {2:F3}   ·   Group PR {3:F2}"),
                            c.EyeDiameter, Cycle.TipSpeed(wheel.Diameter, rpm), wheel.Slip, pr));
                        double maxRim = 0;
                        for (int i = 0; i < c.Stages; i++)
                            maxRim = Math.Max(maxRim, Cycle.TipSpeed(c.TipOf(i), rpm));
                        double rimLimit = Centrifugal.RimLimit(_edit.Tech);
                        double eyeLimit = _edit.Tech.MaxTipMachComp * Gas.SoundSpeed(_preview.T1) / c.EyeRatio;
                        string limiter = maxRim < .999 * Math.Min(rimLimit, eyeLimit)
                            ? Loc.T("同轴部件", "another rotor on this shaft")
                            : eyeLimit < rimLimit ? Loc.T("叶轮进口马赫数", "inducer Mach") : Loc.T("轮缘速度", "rim speed");
                        Note(string.Format(Loc.T("设计转速 {0:F0} rpm   ·   限制因素为{1}", "Design speed {0:F0} rpm   ·   Limited by {1}"), rpm, limiter));
                        if (_preview.CompressorFlowLimited)
                            Note(string.Format(Loc.T("叶轮进口限流，整机进气量 {0:F1} kg/s。可增大进口或减小轮毂比。",
                                "Eye limits airflow to {0:F1} kg/s. Widen the eye or reduce the hub ratio."), _preview.MdotAir));
                    }
                }
            }
            if (c.Stages >= 4 && c.Kind == CompressorKind.Axial)
            {
                GUILayout.BeginHorizontal();
                Toggle(ref c.Vigv, Loc.T("可调进口导叶", "Variable inlet guide vanes"), 2);
                Toggle(ref c.Bleed, Loc.T("中间级放气", "Interstage bleed"), 2);
                GUILayout.EndHorizontal();
                if (c.Bleed && c.BleedFrac > 1e-6)
                    Slider(Loc.T("放气比例", "Bleed fraction"), ref c.BleedFrac, 0.01f, 0.25f, "P1", "", true);
                else if (c.Bleed)
                    Note(Loc.T("自动放气在转速低于 92% 时开启，放气比例最高为 12%。", "Automatic bleed opens below 92% speed and diverts up to 12% of the airflow."));
            }
            DrawCompStages(c);
        }

        // 四个按钮都按部件基准直径和轮毂比生成，重复点击不会累积变形。
        private void DrawAnnulusButtons(System.Collections.Generic.List<double> tips,
            System.Collections.Generic.List<double> hubs, double diameter, double ratio, double scale)
        {
            AnnulusMode? mode = null;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(scale < 1 ? Loc.T("生成收敛流道", "Taper inward") : Loc.T("生成扩张流道", "Taper outward"), _button))
                mode = AnnulusMode.ConstantRatio;
            if (GUILayout.Button(Loc.T("等外径", "Fixed OD"), _button)) mode = AnnulusMode.Outer;
            if (GUILayout.Button(Loc.T("等中径", "Fixed mean"), _button)) mode = AnnulusMode.Mean;
            if (GUILayout.Button(Loc.T("等内径", "Fixed ID"), _button)) mode = AnnulusMode.Inner;
            GUILayout.EndHorizontal();
            if (!mode.HasValue) return;
            StageAnnulus.Generate(tips, hubs, diameter, ratio, scale * scale, mode.Value);
            Recompute();
        }

        private void DrawCompStages(CompressorSpec c)
        {
            if (c.Stages <= 0) return;
            c.SyncStages();
            GUILayout.BeginHorizontal();
            bool expanded = ReferenceEquals(_stageEditor, c);
            if (OptionButton(expanded, expanded ? Loc.T("收起逐级编辑", "Hide stages") : Loc.T("逐级编辑", "Edit stages")))
                _stageEditor = expanded ? null : c;
            if (!expanded) { GUILayout.EndHorizontal(); return; }
            if (GUILayout.Button(Loc.T("重置各级", "Reset stages"), _button))
            {
                c.StageHub.Clear();
                c.StageTip.Clear();
                c.StagePsi.Clear();
                c.SyncStages();
                Recompute();
            }
            GUILayout.EndHorizontal();
            DrawAnnulusButtons(c.StageTip, c.StageHub, c.TipDiameter, c.HubTipRatio, c.Radial ? .94 : .72);
            for (int i = 0; i < c.Stages; i++)
            {
                double tip = c.StageTip[i] > 0.0 ? c.StageTip[i] : c.TipDiameter;
                if (Slider(Loc.T("叶尖直径", "Tip diameter") + " · " + (i + 1), ref tip, 0.03f, 1.85f, "F3", " m", false))
                {
                    c.StageTip[i] = tip;
                    Recompute();
                }
                double hub = c.HubOf(i);
                if (Slider(Loc.T("轮毂比", "Hub-to-tip ratio") + " · " + (i + 1), ref hub, .10f, .99f, "F3", "", false))
                {
                    c.StageHub[i] = hub;
                    Recompute();
                }
                Row(Loc.T("有效通流面积", "Flow area") + " · " + (i + 1), OffDesign.AnnulusArea(tip * (c.Radial ? c.EyeRatio : 1.0), hub), "m²", "F5");
                double psi = c.StagePsi[i] > 0.0 ? c.StagePsi[i] : c.PsiScale;
                if (Slider(Loc.T("载荷系数倍率", "Loading factor") + " · " + (i + 1), ref psi, 0.20f, 1.60f, "F3", "", false))
                {
                    c.StagePsi[i] = psi;
                    Recompute();
                }
            }
        }

        private void DrawTurbines()
        {
            DrawTurb(Loc.T("高压涡轮 HPT", "High-pressure turbine (HPT)"), _edit.Hpt);
            GUILayout.Space(4f);
            DrawTurb(Loc.T("中压涡轮 IPT", "Intermediate-pressure turbine (IPT)"), _edit.Ipt);
            GUILayout.Space(4f);
            DrawTurb(Loc.T("低压涡轮 LPT", "Low-pressure turbine (LPT)"), _edit.Lpt);
        }

        private void DrawTurb(string title, TurbineSpec t)
        {
            Section(title);
            SliderI(Loc.T("级数", "Stages"), ref t.Stages, 0, 8);
            if (t.Stages == 0) return;
            Slider(Loc.T("叶尖直径", "Tip diameter"), ref t.TipDiameter, 0.1f, 1.6f, "F2", " m", true);
            Slider(Loc.T("轮毂比", "Hub-to-tip ratio"), ref t.HubTipRatio, 0.45f, 0.92f, "F2", "", true);
            Slider(Loc.T("载荷系数倍率", "Loading factor"), ref t.PsiScale, 0.3f, 1.6f, "F2", "", true);
            SliderI(Loc.T("驱动轴", "Driven shaft"), ref t.Shaft, 1, _edit.ShaftCount);
            DrawTurbStages(t);
        }

        /// <summary>涡轮流道反过来是**外扩**的（越往后气流体积越大），缺省按 1.12 倍铺开。</summary>
        private void DrawTurbStages(TurbineSpec t)
        {
            if (t.Stages <= 0) return;
            t.SyncStages();
            GUILayout.BeginHorizontal();
            bool expanded = ReferenceEquals(_stageEditor, t);
            if (OptionButton(expanded, expanded ? Loc.T("收起逐级编辑", "Hide stages") : Loc.T("逐级编辑", "Edit stages")))
                _stageEditor = expanded ? null : t;
            if (!expanded) { GUILayout.EndHorizontal(); return; }
            if (GUILayout.Button(Loc.T("重置各级", "Reset stages"), _button))
            {
                t.StageHub.Clear();
                t.StageTip.Clear();
                t.StagePsi.Clear();
                t.SyncStages();
                Recompute();
            }
            GUILayout.EndHorizontal();
            DrawAnnulusButtons(t.StageTip, t.StageHub, t.TipDiameter, t.HubTipRatio, 1.12);
            for (int i = 0; i < t.Stages; i++)
            {
                double tip = t.StageTip[i] > 0.0 ? t.StageTip[i] : t.TipDiameter;
                if (Slider(Loc.T("叶尖直径", "Tip diameter") + " · " + (i + 1), ref tip, 0.03f, 1.85f, "F3", " m", false))
                {
                    t.StageTip[i] = tip;
                    Recompute();
                }
                double hub = t.HubOf(i);
                if (Slider(Loc.T("轮毂比", "Hub-to-tip ratio") + " · " + (i + 1), ref hub, .10f, .99f, "F3", "", false))
                {
                    t.StageHub[i] = hub;
                    Recompute();
                }
                Row(Loc.T("有效通流面积", "Flow area") + " · " + (i + 1), OffDesign.AnnulusArea(tip, hub), "m²", "F5");
                double psi = t.StagePsi[i] > 0.0 ? t.StagePsi[i] : t.PsiScale;
                if (Slider(Loc.T("载荷系数倍率", "Loading factor") + " · " + (i + 1), ref psi, 0.20f, 1.60f, "F3", "", false))
                {
                    t.StagePsi[i] = psi;
                    Recompute();
                }
            }
        }

        private void DrawBurner()
        {
            Section(Loc.T("燃烧室设置", "Combustor setup"));
            BurnerSpec b = _edit.Burner;
            Selector(Loc.T("燃烧室类型", "Combustor type"), ref b.Kind, new[]
            {
                Loc.T("罐式", "Can"), Loc.T("罐环式", "Can-annular"), Loc.T("环形", "Annular"), Loc.T("短环形", "Short annular")
            });
            Slider(Loc.T("长度", "Length"), ref b.Length, 0.10f, 1.20f, "F2", " m", true);
            Slider(Loc.T("出口温度 T4", "Exit temperature T4"), ref b.ExitTemp, 700f, 2200f, "F0", " K", true);
            Slider(Loc.T("总压损失 ΔP/P", "Pressure loss ΔP/P"), ref b.DpRatio, -1f, 0.15f, "P1", "", true, -1);
            Slider(Loc.T("燃烧效率", "Combustion efficiency"), ref b.EtaComb, -1f, 1f, "P1", "", true, -1);
            Slider(Loc.T("火焰筒长高比 L/H", "Liner ratio L/H"), ref b.LinerLd, 0f, 6f, "F2", "", true, 0);
            if (b.Kind == BurnerKind.Can || b.Kind == BurnerKind.Cannular)
                SliderI(Loc.T("火焰筒数量", "Can count"), ref b.CanCount, 0, 20, true);

            Cycle.BurnerPerf bp = Cycle.BurnerPerformance(b);
            Section(Loc.T("计算结果", "Effective values"));
            Row(Loc.T("总压损失", "Total pressure loss"), 1.0 - bp.Sigma, "", "P1");
            Row(Loc.T("燃烧效率", "Combustion efficiency"), bp.Eta, "", "P1");
            Row("L/H", bp.Ld, "", "F2");
            if (bp.Cans > 0) Row(Loc.T("火焰筒数量", "Can count"), bp.Cans, "", "F0");
            Row(Loc.T("出口温度不均匀度", "Exit temperature pattern factor"), bp.PatternFactor, "", "F2");
            Row(Loc.T("热点温升估计", "Estimated hot spot rise"), bp.PatternFactor * b.ExitTemp, "K", "F0");
        }

        private static string[] NozzleNames
        {
            get { return new[] { Loc.T("固定收敛", "Convergent"), Loc.T("可变面积", "Variable area"), Loc.T("收扩", "C-D") }; }
        }

        private void DrawNozzle()
        {
            Section(Loc.T("喷管与推力矢量", "Nozzle and thrust vectoring"));
            Selector(Loc.T("喷管", "Nozzle"), ref _edit.Nozzle, NozzleNames);
            if (_edit.Nozzle == NozzleKind.Converging)
            {
                // A saved draft may still request vectoring after changing nozzle type.
                if (_edit.ThrustVectoring)
                    Toggle(ref _edit.ThrustVectoring, Loc.T("启用推力矢量", "Enable thrust vectoring"));
                Note(Loc.T("推力矢量需要可变面积或收扩喷管。", "Thrust vectoring requires a variable-area or convergent-divergent nozzle."));
                return;
            }
            Toggle(ref _edit.ThrustVectoring, Loc.T("启用推力矢量", "Enable thrust vectoring"));
            if (!_edit.ThrustVectoring) return;
            Slider(Loc.T("最大偏转角", "Maximum deflection"), ref _edit.GimbalMaxDeg, 0f, 25f, "F0", "°", true);
            GUILayout.BeginHorizontal();
            Toggle(ref _edit.VectorPitch, Loc.T("俯仰", "Pitch"), 3);
            Toggle(ref _edit.VectorYaw, Loc.T("偏航", "Yaw"), 3);
            Toggle(ref _edit.VectorRoll, Loc.T("滚转", "Roll"), 3);
            GUILayout.EndHorizontal();
            double radians = _edit.GimbalMaxDeg * Math.PI / 180;
            Note(string.Format(Loc.T("最大偏转时轴向推力为 {0:P1}，侧向推力为 {1:P1}。滚转需要偏心力臂。",
                "At maximum deflection, axial thrust is {0:P1} and lateral thrust is {1:P1}. Roll requires an offset thrust line."),
                Math.Cos(radians), Math.Sin(radians)));
        }

        private void DrawAfterburner()
        {
            Section(Loc.T("加力燃烧室", "Afterburner"));
            AfterburnerSpec ab = _edit.Afterburner;
            Toggle(ref ab.Enabled, Loc.T("安装加力燃烧室", "Fit an afterburner"));
            if (!ab.Enabled) return;
            Selector(Loc.T("喷油方式", "Injection"), ref ab.Kind, new[] { Loc.T("环形", "Ring"), Loc.T("喷雾环", "Spray ring"), Loc.T("直喷", "Direct") });
            Slider(Loc.T("加力段长度", "Afterburner length"), ref ab.Length, 0f, 3f, "F2", " m", true, 0);
            Slider(Loc.T("加力油气比", "Afterburner fuel ratio"), ref ab.FuelRatio, 0f, 0.045f, "F4", "", true, 0);
            Slider(Loc.T("加力出口温度 T7", "Exit temperature T7"), ref ab.ExitTemp, 1200f, 2200f, "F0", " K", true);
            Toggle(ref ab.AutoLight, Loc.T("随油门自动点火", "Automatic ignition"));
            if (ab.AutoLight)
            {
                Slider(Loc.T("点火油门", "Ignition threshold"), ref ab.LightThrottle, 0.30f, 0.95f, "P0", "", true);
                Note(Loc.T("超过点火油门后，加力随油门线性增加至全加力。", "Above the threshold, afterburner fuel rises linearly to full throttle."));
            }
            else Note(Loc.T("在飞行中手动开关加力。", "Switch the afterburner on or off manually in flight."));
            if (_edit.Nozzle == NozzleKind.Converging)
                GUILayout.Label(Loc.T("<color=#ffcb70>固定喉道可能限制加力推力。建议使用可变面积或收扩喷管。</color>",
                    "<color=#ffcb70>A fixed throat can limit afterburning thrust. Consider a variable-area or C-D nozzle.</color>"), _body);
        }

        /// <summary>
        /// 控制系统选择器。`Selector` 是按下标映射枚举值的，而 `ControlKind` 的数值顺序
        /// （None 0、Hydro 1、Fadec 2、Mechanical 3、Analog 4）是为了存档兼容才长成这样，
        /// 跟能力高低不是一回事——照值摆按钮会把"纯机械调速器"排在"全权限数字"右边。
        /// 所以这里按能力顺序自己摆，按钮上写的是人话。
        /// </summary>
        private bool ControlSelector()
        {
            JetForge.Core.ControlKind[] order =
            {
                JetForge.Core.ControlKind.None,
                JetForge.Core.ControlKind.Mechanical,
                JetForge.Core.ControlKind.Hydro,
                JetForge.Core.ControlKind.Analog,
                JetForge.Core.ControlKind.Fadec
            };
            GUILayout.BeginHorizontal();
            bool changed = false;
            for (int i = 0; i < order.Length; i++)
            {
                bool on = _edit.Control == order[i];
                if (OptionButton(on, ControlBtnName(order[i])) && !on)
                {
                    _edit.Control = order[i];
                    changed = true;
                }
            }
            GUILayout.EndHorizontal();
            return changed;
        }

        private static string ControlBtnName(JetForge.Core.ControlKind k)
        {
            switch (k)
            {
                case JetForge.Core.ControlKind.Mechanical: return Loc.T("机械", "Mechanical");
                case JetForge.Core.ControlKind.Hydro: return Loc.T("液压", "Hydraulic");
                case JetForge.Core.ControlKind.Analog: return Loc.T("模拟", "Analog");
                case JetForge.Core.ControlKind.Fadec: return Loc.T("数字 FADEC", "FADEC");
                default: return Loc.T("手动", "Manual");
            }
        }

        private bool PreviewOk
        {
            get { return _useSimple ? _simplePreview != null && _simplePreview.Ok : _preview != null && _preview.Ok; }
        }

        // Thrust is net in CycleResult and gross in SimpleResult.
        private double NetThrust { get { return _useSimple ? _simplePreview.NetThrust : _preview.Thrust; } }
        private double Sfc { get { return _useSimple ? _simplePreview.Sfc : _preview.Sfc; } }

        private void DrawReadout()
        {
            Section(Loc.T("设计点性能", "Design-point performance"));
            if (!PreviewOk)
            {
                Note(Loc.T("无法计算设计点，请查看设计检查。", "Design point unavailable. Review the design checks."));
                return;
            }
            Row(Loc.T("净推力", "Net thrust"), NetThrust / 1000.0, "kN", "F2");
            if (!_useSimple && !string.IsNullOrEmpty(_cappedNote))
                GUILayout.Label("<color=#ffcb70>" + _cappedNote + "</color>", _body);
            Row(Loc.T("单位推力", "Specific thrust"), _useSimple ? _simplePreview.FnPerMdot : _preview.FnPerMdot, "N/(kg/s)", "F0");
            Row(Loc.T("耗油率 SFC", "Specific fuel consumption"), Sfc, "kg/(N·h)", "F4");
            Row(Loc.T("耗油率（英制）", "SFC (imperial)"), Sfc / 0.10197, "lb/(lbf·h)", "F3");
            Row(Loc.T("燃油流量", "Fuel flow"), _useSimple ? _simplePreview.FuelFlow : _preview.FuelFlow, "kg/s", "F3");
            Row(Loc.T("进气量", "Intake airflow"), _useSimple ? _simplePreview.MdotAir : _preview.MdotAir, "kg/s", "F1");
            Row(Loc.T("核心流量", "Core airflow"), _useSimple ? _simplePreview.MdotCore : _preview.MdotCore, "kg/s", "F1");
            Row(Loc.T("总压比", "Overall pressure ratio"), _useSimple ? _simplePreview.Opr : _preview.Opr, "", "F2");
            if ((_useSimple ? _simpleEdit.Kind : _edit.Kind) == EngineKind.Turbofan)
            {
                Row(Loc.T("涵道比", "Bypass ratio"), _useSimple ? _simplePreview.Bpr : _preview.Bpr, "", "F2");
                Row(Loc.T("风扇压比", "Fan pressure ratio"), _useSimple ? _simplePreview.Fpr : _preview.Fpr, "", "F2");
            }

            Section(Loc.T("温度与压力", "Temperatures and pressure"));
            Row(Loc.T("压气机出口 T3", "Compressor exit T3"), _useSimple ? _simplePreview.T3 : _preview.T3, "K", "F0");
            Row(Loc.T("涡轮入口 T4", "Turbine inlet T4"), _useSimple ? _simplePreview.T4 : _preview.T4, "K", "F0");
            Row(Loc.T("涡轮出口 T5", "Turbine exit T5"), _useSimple ? _simplePreview.T5 : _preview.T5, "K", "F0");
            Row(Loc.T("压气机出口 P3", "Compressor exit P3"), (_useSimple ? _simplePreview.P3 : _preview.P3) / 1000.0, "kPa", "F1");
            if (_useSimple ? _simplePreview.FarAb > 0.0 : _edit.Afterburner.Enabled)
                Row(Loc.T("加力出口 T7", "Afterburner exit T7"), _useSimple ? _simplePreview.T7 : _preview.T7, "K", "F0");

            Section(Loc.T("转轴与功率", "Shafts and power"));
            bool sustained = _useSimple ? _simplePreview.SelfSustaining : _preview.SelfSustaining;
            Note(sustained ? Loc.T("可自持运转", "Self-sustaining") : Loc.T("无法自持运转", "Cannot sustain operation"));
            if (_useSimple)
            {
                Row("N1", _simplePreview.N1Rpm, "rpm", "F0");
                Row("N2", _simplePreview.N2Rpm, "rpm", "F0");
                Row("N1", _simplePreview.N1Pct, "%", "F1");
                Row("N2", _simplePreview.N2Pct, "%", "F1");
                if (_simplePreview.TurbineLimited)
                    Note(Loc.T("涡轮落压比达到上限，输出功率不足。", "Turbine pressure ratio is at its limit. Shaft power is insufficient."));
            }
            else
            {
                foreach (var kv in _preview.Spool)
                {
                    bool percent = kv.Key.EndsWith("%");
                    Row(kv.Key.TrimEnd('%'), kv.Value, percent ? "%" : "rpm", percent ? "F1" : "F0");
                }
                Row(Loc.T("压气机功率", "Compressor power"), _preview.WComp / 1e6, "MW", "F2");
                if (_edit.HasFan) Row(Loc.T("风扇功率", "Fan power"), _preview.WFan / 1e6, "MW", "F2");
                var load = StageLoadReport.Of(_preview.Stages);
                if (load.Ok)
                    Note(string.Format(Loc.T("最高级负荷为平均值的 {0:F2} 倍（{1}）。", "Peak stage loading is {0:F2} times the mean ({1})."), load.WorstVsMean, load.WorstStage));

                Section(Loc.T("管道总压损失", "Duct pressure losses"));
                Row(Loc.T("进气段", "Inlet"), _preview.DuctInletLoss, "", "P2");
                Row(Loc.T("核心机", "Core"), _preview.DuctCoreLoss, "", "P2");
                Row(Loc.T("排气段", "Exhaust"), _preview.DuctExhaustLoss, "", "P2");
                if (_edit.HasFan) Row(Loc.T("外涵道", "Bypass duct"), _preview.DuctBypassLoss, "", "P2");

                Section(Loc.T("慢车工况", "Idle conditions"));
                if (_idleFuel > 1e-6)
                {
                    Row(Loc.T("慢车温度 T4", "Idle T4"), _idleT4, "K", "F0");
                    Row(Loc.T("油气比", "Fuel-air ratio"), _idleFar, "", "F4");
                    Row(Loc.T("最低燃油流量", "Minimum fuel flow"), _idleFuel, "kg/s", "F3");
                    Row(Loc.T("慢车推力占比", "Fraction of full thrust"), _idleFrac, "", "P1");
                }
                else Note(Loc.T("无法确定慢车工况。", "Idle conditions unavailable."));
            }
            DrawMassBlock();
            if (_verdict != null)
            {
                Section(Loc.T("无加力全油门估算", "Full dry thrust estimate"));
                GUILayout.Label(_verdict.Headline, _body);
                foreach (string line in _verdict.Lines) Note(line);
            }
        }

        private void DrawSimpleParams()
        {
            Section(Loc.T("基本设置", "Engine setup"));
            _simpleEdit.Name = TextField(Loc.T("名称", "Name"), _simpleEdit.Name);
            EngineType(ref _simpleEdit.Kind);
            TechSelector();
            Slider(Loc.T("发动机直径", "Engine diameter"), ref _simpleEdit.Diameter, 0.2f, 3f, "F2", " m", true);

            Section(Loc.T("循环目标", "Cycle targets"));
            if (_simpleEdit.Kind == EngineKind.Turbofan)
            {
                Slider(Loc.T("涵道比 BPR", "Bypass ratio (BPR)"), ref _simpleEdit.Bpr, 0f, 12f, "F2", "", true);
                Slider(Loc.T("风扇压比 FPR", "Fan pressure ratio"), ref _simpleEdit.Fpr, 0f, 3f, "F2", "", true, 0);
                if (_simpleEdit.Fpr <= 0)
                    Note(string.Format(Loc.T("按涵道比估算的风扇压比为 {0:F2}。", "Estimated fan pressure ratio from bypass ratio is {0:F2}."), Simple.FprFromBpr(_simpleEdit.Bpr)));
            }
            Slider(Loc.T("总压比 OPR", "Overall pressure ratio"), ref _simpleEdit.Opr, 2f, 45f, "F1", "", true);
            Slider(Loc.T("燃烧室出口温度 T4", "Combustor exit T4"), ref _simpleEdit.T4, 800f, 2200f, "F0", " K", true);
            Slider(Loc.T("慢车温度 T4", "Idle T4"), ref _simpleEdit.T4Idle, 0f, 1800f, "F0", " K", true, 0);

            Section(Loc.T("排气与加力", "Exhaust and afterburner"));
            Selector(Loc.T("喷管", "Nozzle"), ref _simpleEdit.Nozzle, NozzleNames);
            Slider(Loc.T("排气温度 T7", "Exhaust temperature T7"), ref _simpleEdit.TExhaust, 0f, 2200f, "F0", " K", true);
            Slider(Loc.T("加力油气比", "Afterburner fuel ratio"), ref _simpleEdit.AbFuelRatio, 0f, 0.045f, "F4", "", true);
            if (_simpleEdit.AbFuelRatio > 0 || _simpleEdit.TExhaust > 0)
                Slider(Loc.T("点火油门", "Ignition threshold"), ref _simpleEdit.AbThrottle, 0.5f, 1f, "P0", "", true);
            else Note(Loc.T("排气温度和加力油气比均为 0 时，关闭加力。", "Set both exhaust temperature and afterburner fuel ratio to zero to disable afterburning."));

            Section(Loc.T("设计工况", "Design conditions"));
            Slider(Loc.T("设计马赫数", "Design Mach"), ref _simpleEdit.DesignMach, 0f, 2.5f, "F2", "", true);
            Slider(Loc.T("设计高度", "Design altitude"), ref _simpleEdit.DesignAlt, 0f, 20000f, "F0", " m", true);
            Slider(Loc.T("非设计点效率折减 k", "Off-design loss factor"), ref _simpleEdit.EtaOffdesignK, 0f, 1.5f, "F2", "", true);
        }

        private void DrawAnalysisTools()
        {
            Section(Loc.T("性能分析", "Performance analysis"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("性能热力图", "Performance map"), _button, GUILayout.Width(162f)))
                JetForgeHeatmapWindow.Open(_target, _edit);
            GUILayout.Space(6f);
            Note(Loc.T("按高度和马赫数查看净推力、压比、效率和裕度。", "Explore thrust, pressure ratio, efficiency and margins by altitude and Mach."));
            GUILayout.EndHorizontal();

            if (!_target.UseSimple && _target.Design != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(Loc.T("发动机测试台", "Test bench"), _button, GUILayout.Width(162f)))
                    JetForgeBenchWindow.Open(_target);
                GUILayout.Space(6f);
                Note(string.Format(Loc.T("使用已应用的「{0}」测试单点或扫描工况。", "Test the applied design “{0}” at one point or across a range."), _target.Design.DesignName));
                GUILayout.EndHorizontal();
            }
            else Note(Loc.T("应用详细模式设计后即可使用测试台。", "Apply a detailed design to use the test bench."));
        }

        private void DrawMassBlock()
        {
            Section(Loc.T("质量与造价", "Mass and cost"));
            if (_mass == null) { Note(Loc.T("无法估算质量。", "Mass estimate unavailable.")); return; }
            Row(Loc.T("干重", "Dry mass"), _mass.TotalDry, "kg", "F0");
            if (_mass.TotalDry > 0) Row(Loc.T("推重比", "Thrust-to-weight ratio"), NetThrust / (_mass.TotalDry * 9.80665), "", "F2");
            Row(Loc.T("造价", "Cost"), _mass.Cost, Loc.T("资金", "funds"), "N0");
            if (_mass.Fan > 0) Row(Loc.T("风扇", "Fan"), _mass.Fan, "kg", "F0");
            if (_mass.Gearbox > 0) Row(Loc.T("齿轮箱", "Gearbox"), _mass.Gearbox, "kg", "F0");
            Row(Loc.T("压气机", "Compressor"), _mass.Compressor, "kg", "F0");
            Row(Loc.T("燃烧室", "Combustor"), _mass.Burner, "kg", "F0");
            Row(Loc.T("涡轮", "Turbine"), _mass.Turbine, "kg", "F0");
            Row(Loc.T("转轴", "Shafts"), _mass.Shaft, "kg", "F0");
            Row(Loc.T("机匣", "Casing"), _mass.Casing, "kg", "F0");
            Row(Loc.T("喷管及作动机构", "Nozzle and actuators"), _mass.Nozzle + _mass.NozzleActuator, "kg", "F0");
            if (_mass.Afterburner > 0) Row(Loc.T("加力段", "Afterburner"), _mass.Afterburner, "kg", "F0");
            Row(Loc.T("附件", "Accessories"), _mass.Accessory, "kg", "F0");
        }

        private void DrawSummary(Rect rect)
        {
            BeginPane(rect, ref _checksScroll, Rail);
            Section(Loc.T("设计点预览", "Design point"));
            if (PreviewOk)
            {
                Row(Loc.T("净推力", "Net thrust"), NetThrust / 1000.0, "kN", "F2");
                Row(Loc.T("耗油率", "SFC"), Sfc, "kg/(N·h)", "F4");
                if (_mass != null) Row(Loc.T("干重", "Dry mass"), _mass.TotalDry, "kg", "F0");
                if (!_useSimple) Row(Loc.T("整机长度", "Length"), _edit.EffectiveLength, "m", "F2");
            }
            else Note(Loc.T("设计点求解失败", "Design point failed to solve"));

            Section(Loc.T("设计检查", "Design checks"));
            if (_report != null)
            {
                int passed = _report.OkCount;
                GUILayout.Label(string.Format(Loc.T("<color=#ff8585>未通过 {0}</color>   <color=#ffcb70>警告 {1}</color>   <color=#8bdfb3>通过 {2}</color>",
                    "<color=#ff8585>Failed {0}</color>   <color=#ffcb70>Warnings {1}</color>   <color=#8bdfb3>Passed {2}</color>"),
                    _report.Fails.Count, _report.Warns.Count, passed), _body);
                if (passed > 0)
                    _showPassed = GUILayout.Toggle(_showPassed, Loc.T("显示已通过的项目", "Show passed checks"), GUILayout.Width(_contentWidth - 8f));
                foreach (Finding f in _report.Ordered(!_showPassed))
                {
                    GUILayout.Space(3f);
                    string level = f.LevelValue == Level.Fail ? Loc.T("未通过", "Failed")
                        : f.LevelValue == Level.Warn ? Loc.T("警告", "Warning") : Loc.T("通过", "Passed");
                    GUILayout.Label("<color=" + ColorOf(f.LevelValue) + ">" + level + "</color>  " + f.Message, _body);
                }
            }
            EndPane();
        }

        private static string ColorOf(string level)
        {
            if (level == Level.Fail) return "#ff5555";
            if (level == Level.Warn) return "#ffcc44";
            return "#77dd77";
        }

        // ---------- 选项提示 ----------

        /// <summary>
        /// IMGUI 的悬停提示只有一条通路：控件被画出来时用带 tooltip 的 GUIContent，
        /// 鼠标压上去 Unity 就把那句 tooltip 塞进 GUI.tooltip。所以标签一律走 H()，
        /// 末尾再在鼠标旁边把 GUI.tooltip 画成一个小框。
        ///
        /// 说明文字集中在这一张表里而不是散在四十个调用点：改文案只改一处，
        /// 也顺手逼着每条说明都写成"玩家看得懂的一句话"，而不是代码注释的复述。
        /// 匹配用"精确 → 包含"，所以带缩进的子项（"  级数"）不用重复登记。
        /// </summary>
        private static Dictionary<string, string> Hints;
        private static Lang _hintLang;

        private static void EnsureHints()
        {
            if (Hints != null && _hintLang == Loc.Current) return;
            _hintLang = Loc.Current;
            Hints = new Dictionary<string, string>
            {
                { Loc.T("名称", "Name"), Loc.T("保存草稿时用作设计文件名。", "Used as the file name when saving the draft.") },
                { Loc.T("技术年代", "Technology era"), Loc.T("决定材料耐温、部件效率、控制系统上限与造价。", "Sets material limits, component efficiencies, available controls and cost.") },
                { Loc.T("机匣入口直径", "Casing inlet diameter"), Loc.T("机匣与进气道对接处的直径。捕获面积在进气道零件上设置。", "Diameter at the intake connection. Set capture area on the intake part.") },
                { Loc.T("整机长度", "Overall length"), Loc.T("由各部件的轴向长度决定。", "Sum of the axial lengths of the components.") },
                { Loc.T("核心机入口直径", "Core inlet diameter"), Loc.T("最左端为自动。含离心级时使用首个级组的进口直径。", "Fully left selects automatic sizing. Radial designs use the first group inlet.") },
                { Loc.T("设计马赫数", "Design Mach"), Loc.T("设定设计点的飞行马赫数，用于计算进气总温和总压。", "Flight Mach number used to compute inlet total temperature and pressure at the design point.") },
                { Loc.T("设计高度", "Design altitude"), Loc.T("决定设计点的大气温度和压力。", "Sets ambient temperature and pressure at the design point.") },
                { Loc.T("涵道比", "Bypass ratio"), Loc.T("外涵道与核心机的空气流量之比。最左端按风扇和核心机入口面积计算。", "Bypass flow divided by core flow. Move fully left to calculate it from fan and core inlet areas.") },
                { Loc.T("模型细节", "Model detail"), Loc.T("影响叶片和附件的显示细节，不影响气动计算。", "Adjusts visible blade and accessory detail without affecting performance.") },
                { Loc.T("音效音量", "Sound volume"), Loc.T("调整 JetForge 音效的音量倍率。", "Adjusts the volume of JetForge sound effects.") },
                { Loc.T("风扇直径", "Fan diameter"), Loc.T("风扇叶尖直径，影响通流面积和转速。", "Fan tip diameter affects flow area and shaft speed.") },
                { Loc.T("风扇级数", "Fan stages"), Loc.T("级数影响风扇压比、长度和质量。", "Stage count affects fan pressure ratio, length and mass.") },
                { Loc.T("轮毂比", "Hub-to-tip ratio"), Loc.T("轮毂半径与叶尖半径之比。提高该值会减小通流面积。", "Hub radius divided by tip radius. A larger ratio reduces the flow area.") },
                { Loc.T("风扇压比", "Fan pressure ratio (FPR)"), Loc.T("最左端按风扇叶尖速度和载荷系数估算压比。", "Move fully left to estimate pressure ratio from fan tip speed and loading.") },
                { Loc.T("连接轴", "Drive shaft"), Loc.T("指定驱动该部件的转轴。转轴数量在总体页设置。", "Select the shaft driving this component. Set the shaft count in General.") },
                { Loc.T("叶片数", "Blade count"), Loc.T("仅影响外观。最左端按直径自动确定。", "Visual detail only. Move fully left to set blade count from diameter.") },
                { Loc.T("减速齿轮比", "Gear ratio"), Loc.T("设为 1 时直驱。提高减速比能降低风扇转速，但会增加齿轮箱质量。", "Set to 1 for direct drive. Reduction gearing lowers fan speed and adds gearbox mass.") },
                { Loc.T("齿轮效率", "Gear efficiency"), Loc.T("最左端采用默认效率 0.995。效率越低，传动损失越大。", "Move fully left for the default efficiency of 0.995. Lower efficiency increases transmission losses.") },
                { Loc.T("压气机类型", "Compressor type"), Loc.T("离心式的单级压比较高。轴流式适合多级压缩。", "Centrifugal stages offer a higher pressure ratio per stage. Axial compressors suit multistage designs.") },
                { Loc.T("级数", "Stages"), Loc.T("设为 0 时移除此部件。", "Set to zero to omit this component.") },
                { Loc.T("叶轮出口直径", "Exit diameter"), Loc.T("离心叶轮外径，决定出口圆周速度。", "Impeller outer diameter sets rim speed at a given rpm.") },
                { Loc.T("进口直径比", "Eye ratio"), Loc.T("叶轮进口外径与出口外径之比。增大进口可提高通流能力。", "Eye diameter divided by exit diameter. A wider eye admits more flow.") },
                { Loc.T("叶片后弯角", "Backsweep"), Loc.T("从径向量起。后弯角越大，出口旋流和做功通常越小。", "Measured from radial. More backsweep generally reduces exit swirl and work.") },
                { Loc.T("叶轮叶片数", "Impeller blades"), Loc.T("叶片数影响滑移系数和出口旋流。", "Blade count affects slip and exit swirl.") },
                { Loc.T("进口预旋角", "Prewhirl"), Loc.T("正值表示气流顺着叶轮旋转，降低叶轮做功。", "Positive prewhirl follows rotation and reduces impeller work.") },
                { Loc.T("扩压器恢复系数", "Diffuser recovery"), Loc.T("恢复系数越高，扩压器内损失的动压越少。", "Higher recovery reduces the fraction of exit dynamic pressure lost in diffusion.") },
                { Loc.T("叶尖直径", "Tip diameter"), Loc.T("转子外径。逐级编辑时，数字表示级序号。", "Rotor tip diameter. In the stage editor the number identifies the stage.") },
                { Loc.T("载荷系数倍率", "Loading factor"), Loc.T("缩放该级的做功系数，影响温度和压力变化。", "Scales stage work and the resulting temperature and pressure changes.") },
                { Loc.T("驱动轴", "Driven shaft"), Loc.T("指定接收该涡轮输出功率的转轴。", "Select the shaft receiving power from this turbine.") },
                { Loc.T("放气比例", "Bleed fraction"), Loc.T("从压气机抽出的空气占入口流量的比例。", "Fraction of inlet airflow bled from the compressor.") },
                { Loc.T("长度", "Length"), Loc.T("燃烧室的轴向长度，影响整机长度。", "Axial length of the combustor, included in overall engine length.") },
                { Loc.T("出口温度 T4", "Exit temperature T4"), Loc.T("燃烧室出口总温，也是涡轮入口温度。", "Combustor exit total temperature at the turbine inlet.") },
                { Loc.T("总压损失 ΔP/P", "Pressure loss ΔP/P"), Loc.T("燃烧室总压降占入口总压的比例。最左端按类型自动设置。", "Fraction of inlet total pressure lost in the combustor. Move fully left for the default by type.") },
                { Loc.T("燃烧效率", "Combustion efficiency"), Loc.T("最左端按燃烧室类型取值。火焰筒过短会降低有效效率。", "Move fully left for the default by combustor type. A short liner can reduce effective efficiency.") },
                { Loc.T("火焰筒长高比 L/H", "Liner ratio L/H"), Loc.T("火焰筒长度与流道高度之比。最左端按类型自动设置。", "Liner length divided by passage height. Move fully left for the default by type.") },
                { Loc.T("火焰筒数量", "Can count"), Loc.T("最左端按燃烧室类型取默认数量。", "Move fully left for the default number of cans for this combustor type.") },
                { Loc.T("喷管", "Nozzle"), Loc.T("固定收敛喷管的喉道面积不变。可变面积喷管随工况调节，收扩喷管适合较高压比。", "The convergent nozzle has a fixed throat. Variable area adjusts to operating conditions. C-D means convergent-divergent and suits higher pressure ratios.") },
                { Loc.T("最大偏转角", "Maximum deflection"), Loc.T("偏转角越大，侧向推力越大，轴向推力越小。", "A larger angle increases lateral thrust and reduces axial thrust.") },
                { Loc.T("加力段长度", "Afterburner length"), Loc.T("涡轮出口到喷管之间的长度。最左端按核心机尺寸确定。", "Length between turbine exit and nozzle. Move fully left to size it from the core.") },
                { Loc.T("加力油气比", "Afterburner fuel ratio"), Loc.T("加力燃油流量与空气流量之比。设为 0 时，按出口温度确定供油量。", "Afterburner fuel flow divided by airflow. Set to zero to derive fuel flow from the exhaust temperature.") },
                { Loc.T("加力出口温度 T7", "Exit temperature T7"), Loc.T("自动供油时，按目标出口总温计算加力油气比。", "Automatic fueling uses this target exit temperature to calculate afterburner fuel flow.") },
                { Loc.T("点火油门", "Ignition threshold"), Loc.T("自动点火时，油门超过该值后启用加力。", "Throttle setting above which the afterburner lights automatically.") },
                { Loc.T("发动机直径", "Engine diameter"), Loc.T("用于估算空气流量、外形和质量。", "Used to estimate airflow, dimensions and mass.") },
                { Loc.T("涵道比 BPR", "Bypass ratio (BPR)"), Loc.T("外涵道空气流量与核心机空气流量之比。", "Bypass airflow divided by core airflow.") },
                { Loc.T("风扇压比 FPR", "Fan pressure ratio"), Loc.T("最左端根据涵道比估算风扇压比。", "Move fully left to estimate fan pressure ratio from bypass ratio.") },
                { Loc.T("总压比 OPR", "Overall pressure ratio"), Loc.T("设计点压气机出口总压与发动机入口总压之比。", "Compressor exit total pressure divided by engine inlet total pressure at the design point.") },
                { Loc.T("燃烧室出口温度 T4", "Combustor exit T4"), Loc.T("设计点的涡轮入口总温。", "Turbine inlet total temperature at the design point.") },
                { Loc.T("慢车温度 T4", "Idle T4"), Loc.T("最左端按设计点 T4 的 55% 设置慢车温度。", "Move fully left for an idle temperature of 55% of design T4.") },
                { Loc.T("排气温度 T7", "Exhaust temperature T7"), Loc.T("加力油气比为 0 时用作目标温度。手动设定油气比时用作温度上限。", "Target temperature when the afterburner fuel ratio is zero. With a manual fuel ratio, this sets the temperature limit.") },
                { Loc.T("非设计点效率折减 k", "Off-design loss factor"), Loc.T("数值越大，偏离设计转速时的效率损失越大。", "Higher values increase the efficiency loss away from design speed.") },
            };
        }

        private static string HintOf(string label)
        {
            // 逻辑在 Core/HintIndex.cs：那里能进回归，"英文界面提示消失"这种缺陷不用等进游戏才发现。
            EnsureHints();
            string hint;
            if (string.IsNullOrEmpty(label)) return null;
            if (Hints.TryGetValue(label, out hint)) return hint;
            // Reuse the schema description for fields without a designer-specific tooltip.
            foreach (FieldSpec spec in DesignSchema.All())
                if (spec.Label == label && !string.IsNullOrEmpty(spec.Hint)) return spec.Hint;
            return HintIndex.Find(Hints, label);
        }

        private static GUIContent H(string label)
        {
            string t = HintOf(label);
            return t == null ? new GUIContent(label) : new GUIContent(label, t);
        }

        /// <summary>给自检用：这张表本身在 Unity 里，但"某个标签挂不挂得上提示"是纯查表逻辑。</summary>
        public static string HintOfPublic(string label) { return HintOf(label); }

        /// <summary>提示表条数（自检对数用）。</summary>
        public static int HintCount { get { EnsureHints(); return Hints.Count; } }

        /// <summary>提示表里所有中文键（自检用：按中文键找英文标签，再看提示还挂不挂得上）。</summary>
        public static List<string> HintKeys()
        {
            EnsureHints();
            List<string> keys = new List<string>();
            foreach (KeyValuePair<string, string> kv in Hints) keys.Add(Loc.Canonical(kv.Key));
            return keys;
        }

        /// <summary>
        /// 给自检用：提示表本身没法在命令行里测（这个类依赖 UnityEngine），
        /// 但"标签能不能对上提示"是个纯逻辑问题，可以在游戏里跑一遍再写进 selftest.log。
        /// 特意把"长度"和"整机长度"一起探——两者都含"长度"，先包含匹配就会串。
        /// </summary>
        public static string DescribeHints()
        {
            EnsureHints();
            string[] probe = { Loc.T("机匣入口直径", "Casing inlet diameter"), Loc.T("级数", "Stages"), Loc.T("长度", "Length"), Loc.T("整机长度", "Overall length"), Loc.T("点火油门", "Ignition threshold"), Loc.T("喷管", "Nozzle"), "完全没登记的项" };
            StringBuilder sb = new StringBuilder();
            sb.Append(Loc.T("提示表 ", "hint table ")).Append(Hints.Count).Append(" 条｜抽样 ");
            for (int i = 0; i < probe.Length; i++)
            {
                string h = HintOf(probe[i]);
                sb.Append(probe[i].Trim()).Append('=');
                sb.Append(h == null ? Loc.T("（没有）", "(none)") : h.Substring(0, Math.Min(8, h.Length)) + "…");
                if (i < probe.Length - 1) sb.Append("｜");
            }
            return sb.ToString();
        }

        // ---------- 控件 ----------

        private string TextField(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), _body, GUILayout.Width(116f));
            string result = GUILayout.TextField(value ?? "", GUILayout.Width(_contentWidth - 136f));
            GUILayout.EndHorizontal();
            if (result != value) _status = "";
            return result;
        }

        private void EngineType(ref EngineKind kind)
        {
            bool fan = kind == EngineKind.Turbofan;
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(Loc.T("发动机类型", "Engine type")), _body, GUILayout.Width(116f));
            if (OptionButton(fan, Loc.T("涡扇", "Turbofan")) && !fan) { kind = EngineKind.Turbofan; Recompute(); }
            if (OptionButton(!fan, Loc.T("涡喷", "Turbojet")) && fan) { kind = EngineKind.Turbojet; Recompute(); }
            GUILayout.EndHorizontal();
        }

        private static readonly string[] Eras = { "1940s", "1960s", "1970s", "1990s", "2010s" };

        private void TechSelector()
        {
            string cur = _useSimple ? (_simpleEdit.Tech != null ? _simpleEdit.Tech.Name : "1970s") : _edit.TechName;
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(Loc.T("技术年代", "Technology era")), _body, GUILayout.Width(116f));
            foreach (string era in Eras)
            {
                if (!OptionButton(cur == era, era) || cur == era) continue;
                if (_useSimple) _simpleEdit.Tech = TechLevel.Get(era);
                else _edit.TechName = era;
                Recompute();
            }
            GUILayout.EndHorizontal();
        }

        private void Toggle(ref bool value, string label, int columns = 1)
        {
            // The stock toggle skin only allocates space for the indicator.
            bool next = GUILayout.Toggle(value, label, GUILayout.Width(_contentWidth / columns - 8f));
            if (next == value) return;
            value = next;
            Recompute();
        }

        private float SliderTrack(string label, float current, float min, float max, string display)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), _body, GUILayout.Width(Mathf.Min(186f, _contentWidth * 0.4f)), GUILayout.MinHeight(21f));
            float next = GUILayout.HorizontalSlider(current, min, max, GUILayout.ExpandWidth(true));
            GUILayout.Label(display, _value, GUILayout.Width(84f), GUILayout.MinHeight(21f));
            GUILayout.EndHorizontal();
            return next;
        }

        private bool Slider(string label, ref double value, float min, float max, string fmt, string unit, bool live,
            double autoValue = double.NaN)
        {
            // Reserve a short stop for the -1 sentinel instead of spending most of the track on invalid values.
            bool sentinel = autoValue < 0;
            bool auto = sentinel ? value < 0 : value == autoValue;
            float low = sentinel ? -max * 0.06f : min;
            float start = sentinel && auto ? low : (float)value;
            float next = SliderTrack(label, start, low, max, auto ? Loc.T("自动", "Auto") : value.ToString(fmt) + unit);
            if (next == start) return false;
            double result = sentinel && next < 0 ? autoValue : next;
            if (result == value) return false;
            value = result;
            if (live) Recompute();
            return true;
        }

        private void SliderI(string label, ref int value, int min, int max, bool autoZero = false)
        {
            if (min == max && value == min) return;
            string display = autoZero && value == 0 ? Loc.T("自动", "Auto") : value.ToString();
            int next = Mathf.RoundToInt(SliderTrack(label, value, min, max, display));
            if (next == value) return;
            value = next;
            Recompute();
        }

        private void Selector<T>(string label, ref T value, string[] names) where T : struct, Enum
        {
            bool twoRows = names.Length > 3 || _contentWidth < 420f;
            if (!twoRows) GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), _body, GUILayout.Width(twoRows ? _contentWidth - 10f : 132f));
            if (twoRows) GUILayout.BeginHorizontal();
            int current = Convert.ToInt32(value);
            for (int i = 0; i < names.Length; i++)
            {
                if (!OptionButton(i == current, names[i]) || i == current) continue;
                value = (T)Enum.ToObject(typeof(T), i);
                Recompute();
            }
            GUILayout.EndHorizontal();
        }

        private void Row(string label, double value, string unit, string fmt)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _body, GUILayout.ExpandWidth(true));
            GUILayout.Label(value.ToString(fmt) + (string.IsNullOrEmpty(unit) ? "" : " " + unit), _value);
            GUILayout.EndHorizontal();
        }

    }
}