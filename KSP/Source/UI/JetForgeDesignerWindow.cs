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
    public class JetForgeDesignerWindow : MonoBehaviour
    {
        private const int WindowId = 0x4A46;
        private static JetForgeDesignerWindow _instance;

        private ModuleJetForgeEngine _target;
        private EngineDesignData _edit;
        /// <summary>逐级编辑面板展开着没有。一条共用，切页不丢。</summary>
        private bool _showStages;
        private CycleResult _preview;
        private CheckReport _report;

        // 1020×700：残酷模式一页里有五到七个滑杆加两三行读数，
        // 760×560 的时候中栏只有 336 px 宽，"核心机进口直径（0=自动）"这种标签
        // 会和滑杆挤在一起。宽度按"标签 190 + 滑杆 150 + 读数 70"给的。
        private Rect _rect = new Rect(200f, 70f, 1020f, 700f);
        private Vector2 _scroll;
        private int _tab;
        private int _gridTab;

        // 两档模式：残酷模式改几何，简单模式改目标。草稿分开存，切来切去不互相覆盖。
        private bool _useSimple;
        private SimpleDesign _simpleEdit;
        private SimpleResult _simplePreview;
        private bool _visible;
        /// <summary>点了预设之后在页面上留一句这台机器的来路（含已知偏差）。</summary>
        private string _presetNote = "";

        // 我的设计：存在 GameData/JetForge/UserDesigns 下。
        // 设计原本只活在零件的存档节点里，换一艘船要同一台发动机就只能复制零件；
        // 存成文件之后，换飞船、重开存档都还在。
        private List<UserDesignEntry> _userEntries;
        private string _userMessage = "";
        private string _status = "";
        private double _previewSeconds;
        private string _cappedNote = "";
        private MassBreakdown _mass;

        private static readonly string[] TabNames = JetForge.Core.DesignTabs.Names;

        /// <summary>"剖视"那一页的编号。页号统一定义在 Core/DesignTabs.cs，
        /// 别在这里再写一遍数字——剖视图靠页号跳转，漏改一处就跳错页。</summary>
        private const int TabCutaway = JetForge.Core.DesignTabs.Cutaway;

        private static readonly string[] TabNamesSimple =
        {
            "简单参数", "读数", "性能网格"
        };

        private string[] CurrentTabs { get { return _useSimple ? TabNamesSimple : TabNames; } }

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
            _useSimple = target.UseSimple;
            _edit = target.Design != null ? target.Design.Clone() : new EngineDesignData();
            _simpleEdit = target.SimpleCfg != null ? target.SimpleCfg.Clone() : new SimpleDesign();
            _tab = 0;
            _visible = true;
            Recompute();
        }

        private void SwitchMode(bool simple)
        {
            _useSimple = simple;
            _tab = 0;
            _scroll = Vector2.zero;
            _status = simple ? "已切到简单模式（草稿，点应用才写回零件）" : "已切到残酷模式（草稿，点应用才写回零件）";
            Recompute();
        }

        private void Awake()
        {
            _instance = this;
        }

        private void OnDestroy()
        {
        }

        /// <summary>
        /// 预览只跑设计点 + 判据（约 1 ms）。不在每次滑杆拖动时重建整张网格——
        /// 那是 0.2~1.5 秒的事，手感会废掉。网格由"性能网格"页手动重建。
        /// </summary>
        private void Recompute()
        {
            DateTime t0 = DateTime.UtcNow;
            if (_useSimple)
            {
                if (_simpleEdit == null) _simpleEdit = new SimpleDesign();
                _simpleEdit.Normalize();
                _simplePreview = Simple.DesignPoint(_simpleEdit);
                _report = Criteria.EvaluateSimple(_simpleEdit, _simplePreview.AsView(), 0.0);
            }
            else
            {
                if (_edit == null) return;
                _preview = Cycle.SolveDesignPoint(_edit);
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
                        OffDesignResult abr = OffDesign.Solve(_edit, _edit.DesignAlt, _edit.DesignMach, 1.0, 1.0);
                        if (abr != null && abr.Ok && abr.NozzleCapped)
                            _cappedNote = string.Format(
                                "喷口憋住了：实际 {0:F2} kN（进气 {1:F1} kg/s，喉道按干态定）",
                                abr.NetThrust / 1000.0, abr.MdotAir);
                    }
                }
                catch { _cappedNote = ""; }
            }

            // 干重与造价：跟外形一起变，玩家一边拖滑杆一边就能看到推重比在掉
            try
            {
                EngineDesignData md = _useSimple ? ModuleJetForgeEngine.MeshDesignFromSimple(_simpleEdit) : _edit;
                _mass = MassCost.Estimate(md);
            }
            catch { _mass = null; }

            _previewSeconds = (DateTime.UtcNow - t0).TotalMilliseconds;
        }

        private void OnGUI()
        {
            if (!_visible || _edit == null) return;
            // 窗口在机库里开着的时候直接起飞？那就自己关掉。飞行中改设计不会重建外形，
            // 让玩家对着一个改不动的窗口点按钮，比直接关掉更糟。
            if (!HighLogic.LoadedSceneIsEditor) { _visible = false; return; }
            GUI.skin = HighLogic.Skin;
            // 小屏幕或者玩家把窗口拖出屏幕外时，别让窗口只能看见一半：进来先夹一次。
            float maxW = Mathf.Max(700f, Screen.width - 40f);
            float maxH = Mathf.Max(420f, Screen.height - 40f);
            _rect.width = Mathf.Clamp(_rect.width, 700f, maxW);
            _rect.height = Mathf.Clamp(_rect.height, 420f, maxH);
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
            _rect = GUILayout.Window(WindowId, _rect, DrawWindow, "JetForge · 发动机设计器");
        }

        /// <summary>中栏滚动的可见高度：窗口高 700 时给 490，窗口被拖大也就跟着长。</summary>
        private float BodyH { get { return Mathf.Clamp(_rect.height - 210f, 280f, 900f); } }

        /// <summary>
        /// 把当前悬停项的说明画在鼠标旁边。这里必须自己画：KSP 的 GUI.skin 没有
        /// 帮你实现 tooltip 的绘制，GUI.tooltip 只是个字符串，不画出来玩家就永远看不到。
        /// </summary>
        private void DrawHoverHint()
        {
            string text = GUI.tooltip;
            if (string.IsNullOrEmpty(text)) return;
            GUIStyle st = new GUIStyle(GUI.skin.box);
            st.wordWrap = true;
            // 不对齐成 UpperLeft：TextAnchor 在 UnityEngine.TextRenderingModule 里，
            // 这个工程没引那个 dll（只为了居中一行字加一条引用不值）。
            st.fontSize = 11;
            st.padding = new RectOffset(8, 8, 6, 6);
            float w = 320f;
            float h = st.CalcHeight(new GUIContent(text), w - 16f) + 12f;
            Vector2 mp = Event.current.mousePosition;
            Rect r = new Rect(mp.x + 18f, mp.y + 20f, w, h);
            if (r.xMax > _rect.width - 6f) r.x = Mathf.Max(6f, _rect.width - w - 6f);
            if (r.yMax > _rect.height - 6f) r.y = Mathf.Max(6f, mp.y - h - 12f);
            GUI.Box(r, text, st);
        }

        private void DrawWindow(int id)
        {
            // 模式切换放在最上面：它决定了下面所有标签页的含义，
            // 埋在某一页里会让人不知道自己在改什么。
            GUILayout.BeginHorizontal();
            GUILayout.Label("模式", GUILayout.Width(40f));
            if (OptionButton(!_useSimple, "残酷模式", GUILayout.Width(88f)) && _useSimple)
                SwitchMode(false);
            if (OptionButton(_useSimple, "简单模式", GUILayout.Width(88f)) && !_useSimple)
                SwitchMode(true);
            GUILayout.Label(_useSimple
                ? "只填目标：涵道比 / 增压比 / 燃烧室温度 / 排气温度 / 直径"
                : "填几何：级数 / 叶尖直径 / 轴连接，性能由能量平衡涌现", GUILayout.Width(520f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();

            // 左：标签
            string[] tabs = CurrentTabs;
            GUILayout.BeginVertical(GUILayout.Width(104f));
            for (int i = 0; i < tabs.Length; i++)
                if (OptionButton(_tab == i, tabs[i]))
                {
                    if (_tab != i) { _tab = i; _scroll = Vector2.zero; }
                }
            GUILayout.FlexibleSpace();
            GUILayout.Label(_target != null ? "零件：" + _target.part.partInfo.title : "", GUILayout.Width(90f));
            GUILayout.EndVertical();

            // 剖视页占满"参数 + 判据"两栏：一张图看得清比多两行读数有用。
            // 判据不显示是因为它一直显示在别的页上，而这里要的是面积。
            bool wideCutaway = !_useSimple && _tab == TabCutaway;

            // 中：参数
            GUILayout.BeginVertical(GUILayout.Width(wideCutaway ? 736f : 432f));
            if (wideCutaway)
            {
                DrawCutaway(732f);
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
                DrawBottomBar();
                return;
            }
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(BodyH), GUILayout.Width(428f));
            if (_useSimple)
            {
                switch (_tab)
                {
                    case 0: DrawSimpleParams(); break;
                    case 1: DrawSimpleReadout(); break;
                    case 2: DrawGrid(); break;
                }
            }
            else
            {
                switch (_tab)
                {
                    case JetForge.Core.DesignTabs.General: DrawGeneral(); break;
                    case JetForge.Core.DesignTabs.Intake: DrawIntake(); break;
                    case JetForge.Core.DesignTabs.Fan: DrawFan(); break;
                    case JetForge.Core.DesignTabs.Compressor: DrawCompressors(); break;
                    case JetForge.Core.DesignTabs.Turbine: DrawTurbines(); break;
                    case JetForge.Core.DesignTabs.Burner: DrawBurner(); break;
                    case JetForge.Core.DesignTabs.Afterburner: DrawAfterburner(); break;
                    case JetForge.Core.DesignTabs.Readout: DrawReadout(); break;
                    case JetForge.Core.DesignTabs.Grid: DrawGrid(); break;
                    case JetForge.Core.DesignTabs.Cutaway: break;   // 剖视走上面那条宽栏分支
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // 右：判据
            GUILayout.BeginVertical(GUILayout.Width(300f));
            DrawChecks();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            DrawBottomBar();
        }

        /// <summary>底部按钮 + 状态 + 提示框 + 拖动区。剖视页与普通页共用这一份，
        /// 否则"两套底部"迟早一套有按钮一套没有。</summary>
        private void DrawBottomBar()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("应用并重建网格", GUILayout.Height(28f))) Apply(true);
            if (GUILayout.Button("只应用（不重建）", GUILayout.Height(28f))) Apply(false);
            if (GUILayout.Button("还原", GUILayout.Height(28f)))
            {
                if (_target != null)
                {
                    if (_useSimple) { _simpleEdit = _target.SimpleCfg != null ? _target.SimpleCfg.Clone() : new SimpleDesign(); }
                    else { _edit = _target.Design.Clone(); }
                    Recompute();
                    _status = "已还原到零件上的设计";
                }
            }
            if (GUILayout.Button("关闭", GUILayout.Height(28f))) _visible = false;
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status);

            // 提示框要最后画，才压在所有控件上面。
            DrawHoverHint();

            GUI.DragWindow(new Rect(0f, 0f, _rect.width, 22f));
        }

        /// <summary>
        /// 剖视页：一张二维剖面 + 部件清单。
        ///
        /// 图上的比例取自 `EngineGeometry`（三维网格用的同一份站位表），
        /// 所以"风扇占机长多少"在图上和模型上是一个数——这正是玩家要的"尺寸占比正确"。
        /// 参数一变（滑杆在任何一页动过）这张图自己就重画，不必点应用。
        /// </summary>
        private void DrawCutaway(float width)
        {
            GUILayout.Label("<b>剖视</b>　点部件跳到那一页去改；参数一动，这张图就重画。");

            EngineStations st = EngineGeometry.Of(_edit);
            double aspect = 2.0 * st.MaxRadius / Math.Max(st.L, 0.1);
            float w = width;
            float h = (float)(w * aspect);
            float maxH = Mathf.Max(BodyH - 96f, 140f);
            if (h > maxH) { h = maxH; w = (float)(h / Math.Max(aspect, 0.05)); }
            if (h < 130f) h = 130f;

            Rect area = GUILayoutUtility.GetRect(w, h);
            int jump = JetForgeCutaway.Draw(area, _edit);
            if (jump >= 0 && jump < TabNames.Length && jump != _tab)
            {
                _tab = jump;
                _scroll = Vector2.zero;
            }

            GUILayout.Label(JetForgeCutaway.Stats + "。悬停读尺寸，点一下跳页。");
            GUILayout.Space(4f);

            // 部件清单：图上太窄点不到的东西（单级涡轮、稳焰环）从这里进。
            List<JetForgeMeshBuilder.CutawayShape> shapes = JetForgeMeshBuilder.Cutaway(_edit);
            List<string> names = new List<string>();
            List<int> tabs = new List<int>();
            for (int i = 0; i < shapes.Count; i++)
            {
                if (names.Contains(shapes[i].Name)) continue;
                names.Add(shapes[i].Name);
                tabs.Add(shapes[i].Tab);
            }
            GUILayout.Label("部件：" + names.Count + " 个（括号里是页号，点一下过去）");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0 && i % 4 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                string label = tabs[i] >= 0 && tabs[i] < TabNames.Length
                    ? names[i] : names[i];
                if (GUILayout.Button(label, GUILayout.Height(20f)) && tabs[i] >= 0 && tabs[i] < TabNames.Length)
                {
                    _tab = tabs[i];
                    _scroll = Vector2.zero;
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("进气道 / 机匣 / 外形 → 总体页｜风扇 → 风扇页｜压气机 → 压气机页｜"
                + "燃烧室 → 燃烧室页｜涡轮 → 涡轮页｜加力 → 加力页｜喷管与排气锥 → 读数页（喷管型式在那儿）");
        }

        private void Apply(bool rebuildGrid)
        {
            if (_target == null) { _status = "没有绑定零件"; return; }
            DateTime t0 = DateTime.UtcNow;
            if (_useSimple) _target.ApplySimpleDesign(_simpleEdit.Clone(), rebuildGrid);
            else _target.ApplyDesign(_edit.Clone(), rebuildGrid);
            double ms = (DateTime.UtcNow - t0).TotalMilliseconds;
            _status = string.Format("已应用（{0:F0} ms{1}）", ms, rebuildGrid ? "，网格已重建" : "");
            if (rebuildGrid && _target.Grid != null) _status += "：" + _target.Grid.Summary();
            Recompute();
        }

        // ---------- 各页 ----------

        /// <summary>把一套真机参数装进草稿。只改草稿，不碰零件——玩家点「应用」才生效。</summary>
        private void LoadPreset(PresetInfo p)
        {
            _edit = Presets.Build(p.Key);
            _presetNote = p.Label + "　" + p.Note;
            Recompute();
        }

        /// <summary>玩家自存设计放哪儿。用 KSPUtil 而不是相对路径——游戏的工作目录不一定是 KSP 根目录。</summary>
        internal static string UserDesignDir
        {
            get { return KSPUtil.ApplicationRootPath + "GameData/JetForge/UserDesigns"; }
        }

        private void RefreshUserList()
        {
            _userEntries = UserLibrary.List(UserDesignDir);
        }

        private void SaveCurrentAsUserDesign()
        {
            string path = UserLibrary.Save(UserDesignDir, _edit.DesignName, _edit.Clone());
            if (path == null)
            {
                _userMessage = "保存失败：目录写不进去（只读或磁盘满）";
            }
            else
            {
                _userMessage = "已存到 UserDesigns" + System.IO.Path.DirectorySeparatorChar
                    + System.IO.Path.GetFileName(path);
            }
            RefreshUserList();
        }

        private void LoadUserDesign(UserDesignEntry e)
        {
            string err;
            EngineDesignData loaded = UserLibrary.Load(e.Path, out err);
            if (loaded == null)
            {
                _userMessage = "读不了「" + e.Name + "」：" + err;
                return;
            }
            _edit = loaded;
            _presetNote = "";
            _userMessage = "已载入「" + e.Name + "」（还没应用到零件，点「应用」才生效）";
            Recompute();
        }

        private void DrawGeneral()
        {
            GUILayout.Label("<b>总体</b>");

            // 从真机起步：空白页面前面先放四台真实发动机。
            // 参数是照真机抄几何 + 把涡轮 psi 拟合到真机 OPR 得出来的（见 Core/Presets.cs），
            // 不是随手调的近似值——玩家点一下就能看到一台 1955 年的涡喷长什么样。
            GUILayout.Label("从真机起步（点一下换整套参数，之后随便改）");
            GUILayout.BeginHorizontal();
            IList<PresetInfo> presets = Presets.All;
            for (int i = 0; i < presets.Count; i++)
            {
                if (GUILayout.Button(presets[i].Key, GUILayout.Height(22f))) LoadPreset(presets[i]);
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_presetNote)) GUILayout.Label(_presetNote);

            // 我的设计：把当前草稿存成文件，换飞船也能装同一台。
            if (_userEntries == null) RefreshUserList();
            GUILayout.Space(4f);
            GUILayout.Label("我的设计（存文件，换飞船和重开存档都还在）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存当前为「" + UserLibrary.Sanitize(_edit.DesignName) + "」", GUILayout.Height(22f)))
                SaveCurrentAsUserDesign();
            if (GUILayout.Button("刷新", GUILayout.Width(56f), GUILayout.Height(22f))) RefreshUserList();
            if (!string.IsNullOrEmpty(_userMessage)) GUILayout.Label(_userMessage);
            GUILayout.EndHorizontal();

            if (_userEntries.Count == 0)
            {
                GUILayout.Label("（还没有。调好一台点上面的保存，之后在别的飞船上也能载入。）");
            }
            else
            {
                GUILayout.BeginHorizontal();
                for (int i = 0; i < _userEntries.Count; i++)
                {
                    if (i > 0 && i % 3 == 0)
                    {
                        GUILayout.EndHorizontal();
                        GUILayout.BeginHorizontal();
                    }
                    UserDesignEntry e = _userEntries[i];
                    if (GUILayout.Button(e.Name, GUILayout.Height(20f))) LoadUserDesign(e);
                    if (GUILayout.Button("×", GUILayout.Width(24f), GUILayout.Height(20f)))
                    {
                        _userMessage = UserLibrary.Delete(e.Path) ? "已删除「" + e.Name + "」" : "删不掉「" + e.Name + "」";
                        RefreshUserList();
                        break;
                    }
                }
                GUILayout.EndHorizontal();
            }

            _edit.DesignName = Text("名称", _edit.DesignName);
            _edit.TechName = TechSelector();
            bool turbofan = _edit.Kind == EngineKind.Turbofan;
            GUILayout.BeginHorizontal();
            if (OptionButton(turbofan, "涡扇（含风扇与涵道）") && !turbofan)
            {
                _edit.Kind = EngineKind.Turbofan;
                Recompute();
            }
            if (OptionButton(!turbofan, "涡喷（无风扇）") && turbofan)
            {
                _edit.Kind = EngineKind.Turbojet;
                Recompute();
            }
            GUILayout.EndHorizontal();

            // 控制系统：按年代解锁，不是玩家的自由选择。
            // 1940s 的机器没有调节器，油门就是油量；1970s 才有液压调速；
            // 1990s 之后才有把 T4、转速、喘振裕度一起闭环的数字控制。
            // 选了超年代的东西**不替你改回去**——留着让你看见判据在说什么，
            // 运行时按年代上限生效（Effective），免得"设计里写着数字控制"却跑不出数字控制的手感。
            GUILayout.Space(4f);
            ControlKind eraMax = JetForge.Core.ControlSystem.Allowed(_edit.Tech);
            if (Selector("控制系统", ref _edit.Control, ControlNames)) Recompute();
            if (_edit.Control > eraMax)
            {
                GUILayout.Label("  ⚠ " + _edit.TechName + " 造不出「" + JetForge.Core.ControlSystem.KindName(_edit.Control)
                    + "」，实际按「" + JetForge.Core.ControlSystem.KindName(eraMax) + "」跑。");
            }
            GUILayout.Label("  无控：油门就是油量，超温、超转、喘振全靠飞行员自己躲。" +
                            "有控：限温、限转、加速度限幅；数字的还会在喘振裕度见底时压住油门。");

            // 细节等级：只影响外形，不参与气动。低档一台叶片都不加（省三角），
            // 高档连静子、法兰、附件机匣都画出来——同一台机器摆二十个时，这笔三角数是要算的。
            GUILayout.Space(4f);
            if (Selector("细节等级", ref _edit.Detail, DetailNames)) Recompute();
            GUILayout.Label("  " + JetForge.Core.DetailSpec.Describe(_edit.Detail)
                            + "（只影响外形，不参与气动）");

            if (Slider("进气道直径 a", ref _edit.InletDiameter, 0.2f, 3.0f, "F2", " m", true)) { }
            if (Slider("整机长度", ref _edit.Length, 0.5f, 10.0f, "F2", " m", true)) { }
            if (Slider("核心机进口直径（0=自动）", ref _edit.CoreInletDiameter, 0.0f, 2.0f, "F2", " m", true)) { }
            if (Slider("设计马赫", ref _edit.DesignMach, 0.0f, 2.5f, "F2", "", true)) { }
            if (Slider("设计高度", ref _edit.DesignAlt, 0.0f, 20000.0f, "F0", " m", true)) { }
            GUILayout.Label("设计点是整台机器的标定点：冲压升温、进气总压恢复、流量都按它算。");

            GUILayout.Space(4f);
            GUILayout.Label(string.Format("轴数：{0}", _edit.ShaftCount));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 轴")) { _edit.ShaftCount = 1; Recompute(); }
            if (GUILayout.Button("2 轴")) { _edit.ShaftCount = 2; Recompute(); }
            if (GUILayout.Button("3 轴")) { _edit.ShaftCount = 3; Recompute(); }
            GUILayout.EndHorizontal();

            GUILayout.Space(2f);
            GUILayout.Label(string.Format("涵道比（由几何推出）：{0:F2}", _edit.BypassRatio()));
            if (Slider("涵道比覆盖（0=自动）", ref _edit.OverrideBpr, 0.0f, 12.0f, "F2", "", true)) { }

            // 慢车：这是燃油调节器的设计选择，不是热力学算出来的。
            // 真机落在满油门推力的 6~8%，但老式大涵道机能做到 15% 以上，
            // 高性能机又能压到 4%——所以它必须是可调的。
            GUILayout.Space(4f);
            GUILayout.Label("<b>慢车</b>");
            if (Slider("慢车推力占满油门", ref _edit.IdleThrustFrac, 0.0f, 0.40f, "P1", "", true)) { }
            if (_edit.IdleThrustFrac <= 0.0005)
            {
                if (Slider("慢车 N2 目标", ref _edit.IdleN2Pct, 0.30f, 0.95f, "P0", "", true)) { }
                GUILayout.Label("  按 N2 定：真机慢车 N2 在 55~65%。");
            }
            else
            {
                GUILayout.Label("  按推力定：真机 6~8%；填 0 改成按 N2 定。");
            }
            GUILayout.Label("  慢车 T4 由核在标定设计常数时反解，飞行里油门 0 就是它。" +
                            "改这里会连同慢车转速、慢车油耗一起变。");
        }

        private static readonly string[] IntakeKindNames = { "轴对称 axial", "皮托 pitot", "斜板 ramp", "锥体 cone" };
        private static readonly string[] RecoveryModelNames = { "经验曲线（老口径）", "真激波（θ-β-M）" };

        /// <summary>
        /// 进气道：独立零件，独立一页。
        ///
        /// 以前它只是"总体"页里的一个直径滑杆，性能靠 TechLevel 一个恢复系数函数顺带算出来；
        /// 现在它是自己的零件：捕获面积/喉道面积/面马赫/抽气/唇口/弯曲各有自己的量纲，
        /// 而且**必须**能单独看到"这个工况它能给多少气"——否则玩家改了半天喉道比，
        /// 只会在别处看到一句"推力掉了"，根本不知道是进气道的锅。
        /// </summary>
        private void DrawIntake()
        {
            IntakeSpec sp = _edit.Intake ?? (_edit.Intake = new IntakeSpec());

            GUILayout.Label("<b>进气道</b>");
            GUILayout.Label("进气道的活是减速增压：把来流的冲压变成压气机面能吃的总压。");
            GUILayout.Space(3f);

            Selector("  型式", ref sp.Kind, IntakeKindNames);
            GUILayout.Label("  " + Intake.KindNameOf(sp.Kind) + "：" + IntakeKindHint(sp.Kind));

            // 超声速模型：缺省经验曲线是为了让老存档读数一个数都不动，
            // 想按真激波算得玩家自己按一下——换了之后 Ma1.5 以上的恢复会明显低一截，那是物理。
            Selector("  超声速模型", ref sp.Model, RecoveryModelNames);
            double dMach = Intake.DesignMachOf(sp, _edit.DesignMach);
            if (sp.Model == RecoveryModel.Shock)
            {
                double halfDeg = Intake.RampHalfAngleDeg(sp.Kind, dMach);
                GUILayout.Label(string.Format("    真激波：正激波 + 斜激波系（θ-β-M）+ 结尾正激波。压缩角 {0:F1}°（按设计 M{1:F2} 定）",
                    halfDeg, dMach));
                GUILayout.Label(string.Format("    θmax：M1.5 {0:F1}°｜M2 {1:F1}°｜M3 {2:F1}°——压缩角超过它激波就脱体，恢复按正激波算",
                    Shock.MaxDeflectionDeg(1.5), Shock.MaxDeflectionDeg(2.0), Shock.MaxDeflectionDeg(3.0)));
            }
            else
            {
                GUILayout.Label("    经验曲线：MIL-E-5008B 拟合。Ma1.5 以上偏乐观（真激波会低一截），但老存档读数逐位不变");
            }

            GUILayout.Space(6f);
            GUILayout.Label("尺寸");
            Slider("  捕获直径", ref sp.CaptureDiameter, 0.0f, 3.0f, "F2", " m", true);
            IntakeShape ish = IntakeGeometry.Of(_edit);
            float capD = (float)ish.CaptureDiameter;
            GUILayout.Label(string.Format("    实际捕获直径 {0:F2} m（{1}）｜喉道 Ø{2:F2}｜面 Ø{3:F2}",
                capD, sp.CaptureDiameter > 0.0 ? "手动" : "按风扇/进气口径",
                ish.ThroatDiameter, ish.FaceDiameter));

            Slider("  喉道/捕获", ref sp.ThroatRatio, 0.0f, 1.20f, "F3", "", true);
            double ratio = sp.ThroatRatio > 0.0 ? sp.ThroatRatio : IntakeSpec.DefaultThroatRatio(sp.Kind);
            GUILayout.Label(string.Format("    实际喉道比 {0:F3}（{1}）", ratio,
                sp.ThroatRatio > 0.0 ? "手动" : "按型式"));

            GUILayout.Space(6f);
            GUILayout.Label("工况");
            Slider("  设计迎面马赫", ref sp.FaceMachDesign, 0.0f, 0.85f, "F2", " Ma", true);
            double fm = sp.FaceMachDesign > 0.0 ? sp.FaceMachDesign : IntakeSpec.DefaultFaceMach(sp.Kind);
            GUILayout.Label(string.Format("    实际迎面马赫 {0:F2}（{1}）", fm,
                sp.FaceMachDesign > 0.0 ? "手动" : "按型式"));

            Slider("  抽气比例", ref sp.BleedFrac, 0.0f, 0.15f, "F3", "", true);
            Slider("  唇口半径", ref sp.LipRadius, 0.0f, 0.20f, "F3", " m", true);
            Slider("  管道弯曲", ref sp.DuctBendDeg, 0.0f, 60.0f, "F0", " °", true);
            Slider("  迎角", ref sp.AlphaDeg, -20.0f, 20.0f, "F0", " °", true);
            Slider("  侧滑角", ref sp.BetaDeg, -20.0f, 20.0f, "F0", " °", true);
            double crossNow = Intake.CrossflowDeg(sp.AlphaDeg, sp.BetaDeg);
            GUILayout.Label(crossNow > 0.01
                ? string.Format("    横向角 {0:F1}°：总压恢复 ×{1:F3}（{2}）",
                    crossNow, Intake.IncidenceLossFactor(sp.Kind, crossNow),
                    (sp.Kind == IntakeKind.Ramp || sp.Kind == IntakeKind.Cone) ? "激波系对角度敏感" : "薄唇口还能兜住")
                : "    横向角 0：正对来流（缺省，一个数都不动）");

            GUILayout.Space(6f);
            GUILayout.Label("设计点能给的");

            IntakeSolution s = IntakeSolver.Solve(_edit, _edit.DesignMach, 0.0);
            if (!s.Ok)
            {
                GUILayout.Label("  <color=#ff8a65>进气道解不出来：" + s.FailureCode + "</color>");
            }
            Row("  总压恢复", s.Tpr, "", "F4");
            Row("  迎面马赫", s.FaceMach, " Ma", "F3");
            Row("  捕获面积", s.CaptureArea, " m²", "F3");
            Row("  喉道面积", s.ThroatArea, " m²", "F3");
            Row("  发动机面", s.FaceArea, " m²", "F3");
            Row("  需求流量", s.RequiredMassFlow, " kg/s", "F1");
            Row("  可用流量", s.AvailableMassFlow, " kg/s", "F1");
            Row("  溢流流量", s.SpillageMassFlow, " kg/s", "F1");
            Row("  溢流阻力", s.InletDrag, " N", "F0");
            Row("  进气畸变", s.DistortionIndex, "", "F3");
            GUILayout.Label(string.Format("  {0}｜喉道/面 {1:F2}｜唇口 R{2:F3} m",
                ish.HasCenterBody ? (ish.Kind == IntakeKind.Ramp ? "斜板 " : "中心锥 ") + ish.RampAngleDeg.ToString("F1") + "°"
                                  : "无中心锥",
                ish.ContractionRatio, ish.LipRadius));

            string state;
            if (s.Unstarted) state = "<color=#ff8a65>不起动：超声速正激波被顶到唇口外</color>";
            else if (s.ThroatChoked) state = "<color=#ffd54f>喉道壅塞：再多气也进不来</color>";
            else if (s.Spilling) state = "有溢流（唇口自己吞不下需求流量）";
            else state = "正常：喉道没卡住，也没有溢流";
            GUILayout.Label("  状态：" + state);
            foreach (string w in s.Warnings) GUILayout.Label("  <color=#ffd54f>? " + w + "</color>");

            string mismatch = Intake.Mismatch(_edit, sp);
            if (!string.IsNullOrEmpty(mismatch))
                GUILayout.Label("  <color=#ffd54f>? " + mismatch + "</color>");

            GUILayout.Space(8f);
            GUILayout.Label("<b>全包线</b>（设计高度，迎面马赫按型式/手填）");
            GUILayout.Label("  马赫   总压恢复   可用流量 kg/s   面马赫   状态");
            double[] probe = { 0.0, 0.6, 0.9, 1.0, 1.2, 1.6, 2.0 };
            for (int i = 0; i < probe.Length; i++)
            {
                IntakeSolution sw = IntakeSolver.Solve(_edit, probe[i], 0.0);
                string flag = sw.Unstarted ? "不起动" : (sw.ThroatChoked ? "壅塞" : (sw.Spilling ? "溢流" : "-"));
                GUILayout.Label(string.Format("  {0,4:F1}   {1,6:F3}   {2,10:F1}   {3,6:F3}   {4}",
                    probe[i], sw.Tpr, sw.AvailableMassFlow, sw.FaceMach, flag));
            }
        }

        private static string IntakeKindHint(IntakeKind k)
        {
            switch (k)
            {
                case IntakeKind.Pitot: return "正激波 + 亚声速扩压，结构最简单；超声速损失大（Ma2 只剩六成总压）";
                case IntakeKind.Ramp: return "二维斜板外压缩，靠几道斜激波把气流先压一道；Ma1.5 以上才划算";
                case IntakeKind.Cone: return "轴对称锥体外压缩，同样吃斜激波，迎角特性比斜板好";
                default: return "轴对称亚声速扩压，涡喷/涡扇最常用的低调方案";
            }
        }

        private void DrawFan()
        {
            GUILayout.Label("<b>风扇</b>");
            if (_edit.Kind == EngineKind.Turbojet)
            {
                GUILayout.Label("涡喷没有风扇。要在总体页改成涡扇。");
                return;
            }
            Slider("风扇直径", ref _edit.Fan.Diameter, 0.2f, 3.0f, "F2", " m", true);
            _edit.Fan.Stages = (int)SliderI("叶片级数", _edit.Fan.Stages, 1, 4);
            Slider("轮毂/叶尖比", ref _edit.Fan.HubTipRatio, 0.2f, 0.75f, "F2", "", true);
            Slider("风扇压比（0=自动）", ref _edit.Fan.PressureRatio, 0.0f, 3.0f, "F2", "", true);
            _edit.Fan.Shaft = (int)SliderI("挂在第几轴", _edit.Fan.Shaft, 1, _edit.ShaftCount);
            _edit.Fan.BladeCount = (int)SliderI("叶片数（0=按直径自动）", _edit.Fan.BladeCount, 0, 48);
            int autoBlades = JetForgeMeshBuilder.BladesOf(_edit);
            GUILayout.Label(string.Format("实际叶片 {0} 片{1}",
                autoBlades, _edit.Fan.BladeCount > 0 ? "（手动）" : "（自动）"));
            GUILayout.Space(3f);
            GUILayout.Label(string.Format("涵道比 {0:F2}　核心机进口 {1:F2} m",
                _edit.BypassRatio(), _edit.CoreInletD));
        }

        private void DrawCompressors()
        {
            GUILayout.Label("<b>压气机</b>");
            DrawComp("低压压气机 LPC", _edit.Lpc);
            GUILayout.Space(6f);
            DrawComp("高压压气机 HPC", _edit.Hpc);
        }

        private static readonly string[] CompressorKindNames = { "轴流 axial", "离心 centrifugal" };

        private void DrawComp(string title, CompressorSpec c)
        {
            GUILayout.Label(title);
            if (Selector("  形式", ref c.Kind, CompressorKindNames)) { }
            c.Stages = (int)SliderI("  级数", c.Stages, 0, 16);
            Slider("  叶尖直径", ref c.TipDiameter, 0.1f, 1.6f, "F2", " m", true);
            Slider("  轮毂/叶尖比", ref c.HubTipRatio, 0.3f, 0.92f, "F2", "", true);
            Slider("  载荷系数 ×", ref c.PsiScale, 0.3f, 1.6f, "F2", "", true);
            c.Shaft = (int)SliderI("  挂在第几轴", c.Shaft, 1, _edit.ShaftCount);
            DrawCompStages(c);
        }

        /// <summary>
        /// 逐级编辑：每一级自己的叶尖直径与载荷系数。
        ///
        /// 为什么值得做：真机的压气机流道是**收敛**的（气流越压越窄），一台九级机
        /// 从第一级到最后一级叶尖能缩掉三成；这里以前只有一个叶尖直径，等于把九级
        /// 画成一样粗。改了以后求解器逐级算压比与温升，网格也逐级画环。
        /// </summary>
        private void DrawCompStages(CompressorSpec c)
        {
            if (c.Stages <= 0) return;
            c.SyncStages();
            GUILayout.BeginHorizontal();
            _showStages = GUILayout.Toggle(_showStages, "  逐级编辑", GUILayout.Width(90f));
            if (GUILayout.Button("按收敛填满", GUILayout.Width(90f)))
            {
                // 轴流：叶尖从大到小（0.72 倍收口）；离心：一级一个叶轮，几乎不收。
                double taper = c.Kind == CompressorKind.Centrifugal ? 0.94 : 0.72;
                for (int i = 0; i < c.Stages; i++)
                {
                    double f = c.Stages <= 1 ? 1.0 : (double)i / (c.Stages - 1);
                    c.StageTip[i] = c.TipDiameter * (1.0 + (taper - 1.0) * f);
                    c.StagePsi[i] = 0.0;
                }
                Recompute();
            }
            if (GUILayout.Button("清空", GUILayout.Width(60f)))
            {
                c.StageTip.Clear();
                c.StagePsi.Clear();
                c.SyncStages();
                Recompute();
            }
            GUILayout.EndHorizontal();
            if (!_showStages) return;
            for (int i = 0; i < c.Stages; i++)
            {
                double tip = c.StageTip[i] > 0.0 ? c.StageTip[i] : c.TipDiameter;
                if (Slider("  第 " + (i + 1) + " 级叶尖", ref tip, 0.05f, 1.60f, "F3", " m", false))
                {
                    c.StageTip[i] = tip;
                    Recompute();
                }
                double psi = c.StagePsi[i] > 0.0 ? c.StagePsi[i] : c.PsiScale;
                if (Slider("  第 " + (i + 1) + " 级载荷 ×", ref psi, 0.20f, 1.60f, "F3", "", false))
                {
                    c.StagePsi[i] = psi;
                    Recompute();
                }
            }
        }

        private void DrawTurbines()
        {
            GUILayout.Label("<b>涡轮</b>");
            DrawTurb("高压涡轮 HPT", _edit.Hpt);
            GUILayout.Space(4f);
            DrawTurb("中压涡轮 IPT（0 级=没有）", _edit.Ipt);
            GUILayout.Space(4f);
            DrawTurb("低压涡轮 LPT", _edit.Lpt);
        }

        private void DrawTurb(string title, TurbineSpec t)
        {
            GUILayout.Label(title);
            t.Stages = (int)SliderI("  级数", t.Stages, 0, 8);
            Slider("  叶尖直径", ref t.TipDiameter, 0.1f, 1.6f, "F2", " m", true);
            Slider("  轮毂/叶尖比", ref t.HubTipRatio, 0.45f, 0.92f, "F2", "", true);
            Slider("  载荷系数 ×", ref t.PsiScale, 0.3f, 1.6f, "F2", "", true);
            t.Shaft = (int)SliderI("  驱动第几轴", t.Shaft, 1, _edit.ShaftCount);
            DrawTurbStages(t);
        }

        /// <summary>涡轮流道反过来是**外扩**的（越往后气流体积越大），缺省按 1.12 倍铺开。</summary>
        private void DrawTurbStages(TurbineSpec t)
        {
            if (t.Stages <= 0) return;
            t.SyncStages();
            GUILayout.BeginHorizontal();
            _showStages = GUILayout.Toggle(_showStages, "  逐级编辑", GUILayout.Width(90f));
            if (GUILayout.Button("按外扩填满", GUILayout.Width(90f)))
            {
                for (int i = 0; i < t.Stages; i++)
                {
                    double f = t.Stages <= 1 ? 0.0 : (double)i / (t.Stages - 1);
                    t.StageTip[i] = t.TipDiameter * (1.0 + 0.12 * f);
                    t.StagePsi[i] = 0.0;
                }
                Recompute();
            }
            if (GUILayout.Button("清空", GUILayout.Width(60f)))
            {
                t.StageTip.Clear();
                t.StagePsi.Clear();
                t.SyncStages();
                Recompute();
            }
            GUILayout.EndHorizontal();
            if (!_showStages) return;
            for (int i = 0; i < t.Stages; i++)
            {
                double tip = t.StageTip[i] > 0.0 ? t.StageTip[i] : t.TipDiameter;
                if (Slider("  第 " + (i + 1) + " 级叶尖", ref tip, 0.05f, 1.60f, "F3", " m", false))
                {
                    t.StageTip[i] = tip;
                    Recompute();
                }
                double psi = t.StagePsi[i] > 0.0 ? t.StagePsi[i] : t.PsiScale;
                if (Slider("  第 " + (i + 1) + " 级载荷 ×", ref psi, 0.20f, 1.60f, "F3", "", false))
                {
                    t.StagePsi[i] = psi;
                    Recompute();
                }
            }
        }

        private static readonly string[] BurnerNames = { "罐式 can", "罐环式 cannular", "环形 annular", "短环形 short_annular" };

        private void DrawBurner()
        {
            GUILayout.Label("<b>燃烧室</b>");
            if (Selector("形式", ref _edit.Burner.Kind, BurnerNames)) { }
            Slider("长度", ref _edit.Burner.Length, 0.10f, 1.20f, "F2", " m", true);
            Slider("出口温度 T4", ref _edit.Burner.ExitTemp, 700.0f, 2200.0f, "F0", " K", true);
            Slider("总压损失 ΔP/P（-1=按型查表）", ref _edit.Burner.DpRatio, -1.0f, 0.15f, "F3", "", true);
            Slider("燃烧效率（-1=按型查表）", ref _edit.Burner.EtaComb, -1.0f, 1.0f, "F3", "", true);
            Slider("火焰筒长径比 L/H（0=按型）", ref _edit.Burner.LinerLd, 0.0f, 6.0f, "F2", "", true);
            _edit.Burner.CanCount = (int)SliderI("罐数（0=按型，环形无罐）", _edit.Burner.CanCount, 0, 20);

            Cycle.BurnerPerf bp = Cycle.BurnerPerformance(_edit.Burner);
            GUILayout.Label(string.Format("实际采用：ΔP/P={0:F3}　η_b={1:F3}　L/H={2:F2}　罐数={3}",
                1.0 - bp.Sigma, bp.Eta, bp.Ld, bp.Cans));
            GUILayout.Label(string.Format("出口温度不均匀度 {0:F2}（涡轮热点 ≈ +{1:F0} K）",
                bp.PatternFactor, bp.PatternFactor * _edit.Burner.ExitTemp));
        }

        private static readonly string[] AbNames = { "环形 ring", "喷雾环 spray_ring", "直喷 dump" };

        private void DrawAfterburner()
        {
            GUILayout.Label("<b>加力燃烧室</b>");
            _edit.Afterburner.Enabled = GUILayout.Toggle(_edit.Afterburner.Enabled, "配备加力");
            if (!_edit.Afterburner.Enabled)
            {
                GUILayout.Label("没有加力时，喷油量输入无效。");
                return;
            }
            if (Selector("形式", ref _edit.Afterburner.Kind, AbNames)) { }
            // 加力段是独立的一节筒体：太短燃气烧不完，太长白占机身长度
            double abLen = _edit.Afterburner.Length;
            Slider("加力段长度（0=按核心机自适应）", ref abLen, 0.0f, 3.0f, "F2", " m", true);
            _edit.Afterburner.Length = abLen;
            Slider("喷油量 far_ab（0=按温度）", ref _edit.Afterburner.FuelRatio, 0.0f, 0.045f, "F4", "", true);
            Slider("加力出口温度 T7", ref _edit.Afterburner.ExitTemp, 1200.0f, 2200.0f, "F0", " K", true);

            GUILayout.Space(3f);
            _edit.Afterburner.AutoLight = GUILayout.Toggle(_edit.Afterburner.AutoLight,
                "油门过线自动点亮（AJE 式）");
            if (_edit.Afterburner.AutoLight)
            {
                double lt = _edit.Afterburner.LightThrottle;
                Slider("点亮油门", ref lt, 0.30f, 0.95f, "P0", "", true);
                _edit.Afterburner.LightThrottle = lt;
                GUILayout.Label(string.Format(
                    "油门 {0:P0} 以下纯军推；往上线性注入，100% 油门才是满加力。\n"
                    + "飞行中那个「加力」按钮仍然能强制点亮。",
                    _edit.Afterburner.LightThrottle));
            }
            else
            {
                GUILayout.Label("关闭自动点亮：只能靠飞行中的「加力」按钮开，全开全关。");
            }

            if (_edit.Nozzle == NozzleKind.Converging)
                GUILayout.Label("<color=#ffcc44>加力机的喷管会被气流卡住——建议改成可变面积或收扩喷管。</color>");
        }

        private static readonly string[] NozzleNames = { "固定收敛", "可变面积", "收扩 C-D" };
        private static readonly string[] ControlNames = { "无控", "机械液压", "全权限数字" };
        private static readonly string[] DetailNames = { "低", "中", "高" };

        private void DrawReadout()
        {
            GUILayout.Label("<b>设计点读数</b>");
            if (Selector("喷管", ref _edit.Nozzle, NozzleNames)) { }
            GUILayout.BeginHorizontal();
            bool vec = GUILayout.Toggle(_edit.ThrustVectoring, " 矢量喷口", GUILayout.Width(110f));
            if (vec != _edit.ThrustVectoring) _edit.ThrustVectoring = vec;
            GUILayout.Label(_edit.Nozzle == NozzleKind.Converging
                ? "<color=#ffcc44>收敛喷管没有可动段，偏不了</color>"
                : "跟着飞控的俯仰/偏航指令偏", GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            if (_edit.ThrustVectoring && _edit.Nozzle != NozzleKind.Converging)
            {
                Slider("最大偏转角", ref _edit.GimbalMaxDeg, 0.0f, 25.0f, "F0", " °", true);
                // 三个方向的开关：偏航那一轴最容易被 SAS 噪声带得发抖，
                // 关掉它喷口就只做俯仰。装在轴线上时滚转本来就没有力臂，开关留着但会写明。
                GUILayout.BeginHorizontal();
                GUILayout.Label("  跟着偏的轴", GUILayout.Width(96f));
                bool vp = GUILayout.Toggle(_edit.VectorPitch, " 俯仰", GUILayout.Width(70f));
                if (vp != _edit.VectorPitch) _edit.VectorPitch = vp;
                bool vy = GUILayout.Toggle(_edit.VectorYaw, " 偏航", GUILayout.Width(70f));
                if (vy != _edit.VectorYaw) _edit.VectorYaw = vy;
                bool vr = GUILayout.Toggle(_edit.VectorRoll, " 滚转", GUILayout.Width(70f));
                if (vr != _edit.VectorRoll) _edit.VectorRoll = vr;
                GUILayout.EndHorizontal();
                GUILayout.Label("指令带 4% 死区与限速率：SAS 的微抖不会再让花瓣颤。滚转只有喷口偏离质心轴线时才有力矩。");
                GUILayout.Label(string.Format(
                    "偏满时轴向推力 {0:P1}、侧向 {1:P1}——偏转只换方向，不增加推力。",
                    System.Math.Cos(_edit.GimbalMaxDeg * System.Math.PI / 180.0),
                    System.Math.Sin(_edit.GimbalMaxDeg * System.Math.PI / 180.0)));
            }
            Slider("音效音量", ref _edit.SoundGain, 0.0f, 2.0f, "F2", " ×", true);
            GUILayout.Space(4f);
            if (_preview == null)
            {
                GUILayout.Label("没有结果。");
                return;
            }
            if (!_preview.Ok)
            {
                foreach (string e in _preview.Errors) GUILayout.Label("<color=#ff6666>✗ " + e + "</color>");
                foreach (string w in _preview.Warnings) GUILayout.Label("<color=#ffcc44>! " + w + "</color>");
                return;
            }

            Row("推力", _preview.Thrust / 1000.0, "kN", "F2");
            if (!string.IsNullOrEmpty(_cappedNote))
                GUILayout.Label("<color=#ff9933>! " + _cappedNote + "</color>");
            Row("单位推力", _preview.FnPerMdot, "N/(kg/s)", "F0");
            Row("SFC", _preview.Sfc, "kg/(N·h)", "F4");
            Row("SFC", _preview.Sfc / 0.10197, "lb/(lbf·h)", "F3");
            Row("燃油流量", _preview.FuelFlow, "kg/s", "F3");
            GUILayout.Space(3f);
            Row("进气量", _preview.MdotAir, "kg/s", "F1");
            Row("核心流量", _preview.MdotCore, "kg/s", "F1");
            Row("涵道比", _preview.Bpr, "", "F2");
            Row("总增压比", _preview.Opr, "", "F2");
            Row("风扇压比", _preview.Fpr, "", "F2");
            GUILayout.Space(3f);
            Row("T3", _preview.T3, "K", "F0");
            Row("T4", _preview.T4, "K", "F0");
            Row("T5 / EGT", _preview.T5, "K", "F0");
            if (_edit.Afterburner.Enabled) Row("T7", _preview.T7, "K", "F0");
            Row("P3", _preview.P3 / 1000.0, "kPa", "F1");
            GUILayout.Space(3f);
            foreach (KeyValuePair<string, double> kv in _preview.Spool)
                Row(kv.Key, kv.Value, "%", "F1");
            GUILayout.Label(_preview.SelfSustaining ? "自持：是" : "<color=#ff6666>自持：否</color>");
            Row("压气机功", _preview.WComp / 1e6, "MW", "F2");
            Row("风扇功", _preview.WFan / 1e6, "MW", "F2");
            DrawMassBlock();
            GUILayout.Label(string.Format("设计点求解 {0:F1} ms", _previewSeconds));
        }

        // ---------- 简单模式页 ----------

        /// <summary>
        /// 简单模式只让玩家填「目标」：涵道比、增压比、燃烧室温度、排气温度、直径。
        /// 风扇压比不填——它由涵道比的统计关系给出（见 Simple.FprFromBpr），
        /// 让玩家手填风扇压比只会得到一堆打不着配合的数。
        /// </summary>
        private void DrawSimpleParams()
        {
            GUILayout.Label("<b>简单模式参数</b>");
            GUILayout.Label("只给目标，不给几何。适合快速试一台机器能不能跑。");

            _simpleEdit.Name = Text("名称", _simpleEdit.Name);
            SimpleTechSelector();

            bool turbofan = _simpleEdit.Kind == EngineKind.Turbofan;
            GUILayout.BeginHorizontal();
            if (OptionButton(turbofan, "涡扇（含风扇与涵道）") && !turbofan)
            {
                _simpleEdit.Kind = EngineKind.Turbofan;
                _simpleEdit.Normalize();
                Recompute();
            }
            if (OptionButton(!turbofan, "涡喷（无风扇）") && turbofan)
            {
                _simpleEdit.Kind = EngineKind.Turbojet;
                _simpleEdit.Normalize();
                Recompute();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            Slider("发动机直径", ref _simpleEdit.Diameter, 0.2f, 3.0f, "F2", " m", true);

            GUILayout.Space(6f);
            GUILayout.Label("<b>进气道</b>");
            if (Selector("  型式", ref _simpleEdit.IntakeKind, IntakeKindNames))
            {
                _simpleEdit.Normalize();
                Recompute();
            }
            GUILayout.Label("  " + IntakeKindHint(_simpleEdit.IntakeKind));
            Slider("喉道/捕获（0=不限流）", ref _simpleEdit.IntakeThroatRatio, 0.0f, 1.2f, "F2", "", true);
            GUILayout.Label("　简单模式没有独立捕获直径——最大直径就是捕获直径。"
                            + "填了喉道比才会在高马赫下按最小截面卡流量（真机就是这么被憋住的）。");
            Slider("抽气比例", ref _simpleEdit.IntakeBleedFrac, 0.0f, 0.15f, "F3", "", true);
            Slider("管道弯曲角", ref _simpleEdit.IntakeDuctBendDeg, 0.0f, 60.0f, "F0", "°", true);
            GUILayout.Label("　每 10° 弯曲掉约 0.8% 总压：S 形进气道是真实的坑，不是凑数。");

            GUILayout.Space(6f);
            GUILayout.Label("<b>循环目标</b>");
            if (_simpleEdit.Kind == EngineKind.Turbofan)
            {
                Slider("涵道比 BPR", ref _simpleEdit.Bpr, 0.0f, 12.0f, "F2", "", true);
                GUILayout.Label(string.Format("　风扇压比按统计式：{0:F2}（可下面覆盖）",
                    Simple.FprFromBpr(_simpleEdit.Bpr)));
                Slider("风扇压比覆盖（0=自动）", ref _simpleEdit.Fpr, 0.0f, 3.0f, "F2", "", true);
            }
            Slider("总增压比 OPR", ref _simpleEdit.Opr, 2.0f, 45.0f, "F1", "", true);
            Slider("燃烧室出口温度 T4", ref _simpleEdit.T4, 800.0f, 2200.0f, "F0", " K", true);
            if (Slider("慢车 T4（0=自动 55%）", ref _simpleEdit.T4Idle, 0.0f, 1800.0f, "F0", " K", true)) { }

            GUILayout.Space(6f);
            GUILayout.Label("<b>排气与加力</b>");
            Slider("排气温度 T7 / EGT 上限", ref _simpleEdit.TExhaust, 0.0f, 2200.0f, "F0", " K", true);
            GUILayout.Label("　不配加力时它是 EGT 上限；配了加力它就是 T7。");
            Slider("加力喷油量 far_ab（0=不加力）", ref _simpleEdit.AbFuelRatio, 0.0f, 0.045f, "F4", "", true);
            if (_simpleEdit.AbFuelRatio > 0.0)
                Slider("加力油门门槛", ref _simpleEdit.AbThrottle, 0.5f, 1.0f, "F2", "", true);

            GUILayout.Space(6f);
            GUILayout.Label("<b>设计点与环境</b>");
            Slider("设计马赫", ref _simpleEdit.DesignMach, 0.0f, 2.5f, "F2", "", true);
            Slider("设计高度", ref _simpleEdit.DesignAlt, 0.0f, 20000.0f, "F0", " m", true);
            if (Selector("喷管", ref _simpleEdit.Nozzle, NozzleNames)) { }
            Slider("非设计点效率折减 k", ref _simpleEdit.EtaOffdesignK, 0.0f, 1.5f, "F2", "", true);
        }

        private void DrawSimpleReadout()
        {
            GUILayout.Label("<b>设计点读数</b>");
            if (_simplePreview == null)
            {
                GUILayout.Label("没有结果。");
                return;
            }
            if (!_simplePreview.Ok)
            {
                foreach (string e in _simplePreview.Errors) GUILayout.Label("<color=#ff6666>✗ " + e + "</color>");
                return;
            }
            foreach (string w in _simplePreview.Warnings) GUILayout.Label("<color=#ffcc44>! " + w + "</color>");

            Row("推力", _simplePreview.Thrust / 1000.0, "kN", "F2");
            Row("单位推力", _simplePreview.FnPerMdot, "N/(kg/s)", "F0");
            Row("SFC", _simplePreview.Sfc, "kg/(N·h)", "F4");
            Row("SFC", _simplePreview.Sfc / 0.10197, "lb/(lbf·h)", "F3");
            Row("燃油流量", _simplePreview.FuelFlow, "kg/s", "F3");
            GUILayout.Space(3f);
            Row("进气量", _simplePreview.MdotAir, "kg/s", "F1");
            Row("核心流量", _simplePreview.MdotCore, "kg/s", "F1");
            Row("涵道比", _simplePreview.Bpr, "", "F2");
            Row("总增压比", _simplePreview.Opr, "", "F2");
            Row("风扇压比", _simplePreview.Fpr, "", "F2");
            GUILayout.Space(3f);
            Row("T3", _simplePreview.T3, "K", "F0");
            Row("T4", _simplePreview.T4, "K", "F0");
            Row("T5 / EGT", _simplePreview.T5, "K", "F0");
            if (_simplePreview.T7 > 0.0) Row("T7", _simplePreview.T7, "K", "F0");
            Row("P3", _simplePreview.P3 / 1000.0, "kPa", "F1");
            GUILayout.Space(3f);
            Row("N1", _simplePreview.N1Pct, "%", "F1");
            Row("N2", _simplePreview.N2Pct, "%", "F1");
            Row("N1 转速", _simplePreview.N1Rpm, "rpm", "F0");
            Row("N2 转速", _simplePreview.N2Rpm, "rpm", "F0");
            GUILayout.Label(_simplePreview.SelfSustaining ? "自持：是" : "<color=#ff6666>自持：否</color>");
            if (_simplePreview.TurbineLimited)
                GUILayout.Label("<color=#ffcc44>涡轮落压比已到可用上限，涡轮少抽了功。</color>");
            DrawMassBlock();
            GUILayout.Label(string.Format("设计点求解 {0:F1} ms", _previewSeconds));
        }

        private void SimpleTechSelector()
        {
            string[] techs = { "1940s", "1960s", "1970s", "1990s", "2010s" };
            string cur = _simpleEdit.Tech != null ? _simpleEdit.Tech.Name : "1970s";
            GUILayout.BeginHorizontal();
            GUILayout.Label(H("技术年代"), GUILayout.Width(130f));
            foreach (string t in techs)
                if (OptionButton(cur == t, t, GUILayout.Width(54f)) && cur != t)
                {
                    _simpleEdit.Tech = TechLevel.Get(t);
                    Recompute();
                }
            GUILayout.EndHorizontal();
        }

        private void DrawGrid()
        {
            GUILayout.Label("<b>性能网格</b>");
            GUILayout.Label("飞行中不跑求解器，只在这张表里三线性内插。");

            GUILayout.BeginHorizontal();
            int mode = GUILayout.Toolbar(_gridTab, new[] { "推力", "SFC" });
            if (mode != _gridTab) { _gridTab = mode; }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("构建网格"))
            {
                if (_target != null)
                {
                    DateTime t0 = DateTime.UtcNow;
                    if (_useSimple)
                    {
                        _target.SimpleCfg = _simpleEdit.Clone();
                        _target.UseSimple = true;
                        _target.SimpleConsts = null;
                    }
                    else
                    {
                        _target.Design = _edit.Clone();
                        _target.UseSimple = false;
                        _target.Consts = null;
                    }
                    _target.GridDirty = true;
                    _target.EnsureReady();
                    _target.RebuildGrid();
                    _status = "网格：" + (_target.Grid != null ? _target.Grid.Summary() : "构建失败");
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("热力图（独立窗口）", GUILayout.Width(160f)))
            {
                // 用草稿而不是已提交的设计：滑杆一动就能重算，不必先"构建网格"。
                // 图里每一格都是一次真实解算，所以它和飞行中看到的数是同一套口径。
                if (_target != null && _edit != null) JetForgeHeatmapWindow.Open(_target, _edit.Clone());
            }
            GUILayout.Label("按当前油门算一张高度×速度的推力图，鼠标移上去读点。", GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            if (_target != null && _target.Grid != null)
            {
                GUILayout.Label(_target.Grid.Summary());
                GUILayout.Label("旧网格只在本页保留作对照；飞行中已改走实时解算。");
            }
        }

        /// <summary>干重/推重比/造价一栏。数字来自几何，所以拖滑杆时它会跟着动——这就是"每台发动机一个模型"的另一半。</summary>
        private void DrawMassBlock()
        {
            if (_mass == null) { GUILayout.Label("质量：估算失败"); return; }
            GUILayout.Space(6);
            GUILayout.Label(string.Format("干重 {0:F0} kg   ·   推重比 {1:F2}   ·   造价 {2:N0} funds",
                _mass.TotalDry, _mass.ThrustToWeight, _mass.Cost));
            GUILayout.Label(string.Format("风扇 {0:F0} · 压气机 {1:F0} · 涡轮 {2:F0} · 机匣 {3:F0} · 燃烧室 {4:F0} · 附件 {5:F0} kg",
                _mass.Fan, _mass.Compressor, _mass.Turbine, _mass.Casing, _mass.Burner, _mass.Accessory),
                GUILayout.ExpandWidth(false));
        }

        private void DrawChecks()
        {
            GUILayout.Label("<b>判据</b>");
            if (_report == null) { GUILayout.Label("无"); return; }

            string worst = _report.Worst;
            GUILayout.Label(string.Format("总体：<color={0}>{1}</color>（{2} 条警告 / {3} 条不合格）",
                ColorOf(worst), worst, _report.Warns.Count, _report.Fails.Count));

            _scroll2 = GUILayout.BeginScrollView(_scroll2, GUILayout.Height(400f));
            foreach (Finding f in _report.Findings)
            {
                if (f.LevelValue == Level.Ok && _report.Fails.Count + _report.Warns.Count > 0) continue;
                GUILayout.Label(string.Format("<color={0}>[{1}]</color> {2}", ColorOf(f.LevelValue), f.LevelValue, f.Message));
            }
            GUILayout.EndScrollView();
        }

        private Vector2 _scroll2;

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
        private static readonly Dictionary<string, string> Hints = new Dictionary<string, string>
        {
            { "技术年代", "决定一整组常数：材料耐温、压气机与涡轮效率、燃烧室压损、造价。同一份几何换个年代，性能会差一截。" },
            { "进气道直径 a", "唇口直径。设计点流量 = 面积 × 面马赫数 × 密度，改它等于换一台更小的机器。" },
            { "整机长度", "唇口到喷口的总长。只影响外形、质量与造价，不参与循环计算。" },
            { "核心机进口直径（0=自动）", "压气机进口直径。0 = 按设计点流量与面马赫 0.5 自动反算。" },
            { "设计马赫", "标定点马赫。冲压升温、进气总压恢复、换算流量都按它算——不是飞行时的马赫。" },
            { "设计高度", "标定点高度，ISA 温度压力从这里取。改它会把整台机器的标定点搬到天上。" },
            { "涵道比覆盖（0=自动）", "0 = 由风扇与核心机流量比自动算。填了就强制用它，用于试「这台的涵道比再大一点会怎样」。" },
            { "风扇直径", "风扇叶尖直径。叶尖速度被马赫上限锁住，所以直径越大转速越低、流量越大。" },
            { "叶片级数", "风扇级数。多一级多一份压比，也多一份质量与阻力。" },
            { "轮毂/叶尖比", "轮毂半径/叶尖半径。越小叶片越长、涵道越薄；太大会让气流通道扁得没有流量。" },
            { "叶片数（0=按直径自动）", "只改外形，不改性能。自动档按每米半径 28 片估（CFM56-7B 1.55 m 是 22 片宽弦，PW4000 2.54 m 是 38 片薄弦）。" },
            { "装了自己的声音", "默认让 RSE 放基础层（两套循环叠一起会打拍）。RSE 是按零件名打补丁的第三方模组，哪天它不认这台机器了，勾上这个就由我们三层全放。" },
            { "音效音量", "三层声音（气流轰鸣/压气机啸叫/加力轰爆）的总音量。装了 RSE 时基础层让给 RSE，我们只补加力层。" },
            { "风扇压比（0=自动）", "0 = 按叶尖速度与载荷系数算。压比越高外涵射流越快，加力增益越小。" },
            { "  形式", "轴流：级数多、单级压比小、效率高。离心：单级压比大但最多 2 级，效率低一点。" },
            { "  级数", "级数只约束「这台机器能不能吃掉这份压比/温降」，不直接给推力。0 级 = 不存在。" },
            { "  叶尖直径", "转子叶尖直径。叶尖速度被马赫上限锁死，所以改直径改的是转速，不是功率。" },
            { "  轮毂/叶尖比", "轮毂比越大，通流面积越小、轴向速度越高，流量系数 φ 跟着变。" },
            { "  载荷系数 ×", "ψ，这一级的做功系数。温升 ∝ ψU²，所以调它等于加强或削弱这一级。" },
            { "  挂在第几轴", "这一级由哪根轴带着转。轴数在总体页改。" },
            { "  驱动第几轴", "这台涡轮给哪根轴供功。和压气机对不上就会出现「轴带不动自己」。" },
            { "长度", "火焰筒长度。太短油滴烧不完（效率掉、油耗涨），太长掺混压损涨。" },
            { "出口温度 T4", "涡轮前温度。设计点锁住它，所以效率的代价落在油耗上而不是推力上。" },
            { "总压损失 ΔP/P（-1=按型查表）", "-1 = 按型式查表：罐式约 7.5%、罐环 6%、环形 4.5%、短环形 5.5%。" },
            { "燃烧效率（-1=按型查表）", "-1 = 按型式查表。火焰筒太短会在这个值上打折。" },
            { "火焰筒长径比 L/H（0=按型）", "0 = 按型式。低于 1.6 油滴来不及烧完，超过 3.5 压损开始明显涨。" },
            { "罐数（0=按型，环形无罐）", "罐式/罐环的火焰筒个数。0 = 按型式（罐式 8、罐环 10）。环形没有罐。" },
            { "喷油量 far_ab（0=按温度）", "0 = 按加力出口温度反算。填了就强制用它，可以和出口温度对不上。" },
            { "加力段长度（0=按核心机自适应）", "涡轮出口到喷管之间那一节独立筒体。0 = 按核心机半径自动给（约 3.4 倍半径）。它只改外形与质量，不改推力。" },
            { "加力出口温度 T7", "加力段出口温度。它同时决定尾焰分档（暖/中/热）与涡轮后的热负荷。" },
            { "点亮油门", "自动档下油门超过这个比例才开始点加力，之后按比例线性开到满——AJE 那种感觉。" },
            { "喷管", "收敛：简单、干态够用，加力会被自己喉道憋住。可变：面积随油门放大。收扩：只有落压比够高才值。" },
            { "发动机直径", "简单模式的整机直径，用来估流量、外形与质量。" },
            { "涵道比 BPR", "外涵/内涵流量比。0 = 涡喷，5 以上是民航大涵道。" },
            { "风扇压比覆盖（0=自动）", "0 = 由单级风扇的叶尖速度算。大涵道民航机的风扇压比通常在 1.5~1.7。" },
            { "总增压比 OPR", "设计点总压比，决定核心机要做多少功、排多少热。现代战斗机发动机 25~35。" },
            { "燃烧室出口温度 T4", "简单模式直接给涡轮前温度。它和 OPR 一起决定这台机器的推力上限。" },
            { "慢车 T4（0=自动 55%）", "0 = 满油门 T4 的 55%。慢车推力占满油门 5~8% 才算像真的。" },
            { "排气温度 T7 / EGT 上限", "排气温度上限，判据用它算超温与寿命。0 = 按技术年代算。" },
            { "加力喷油量 far_ab（0=不加力）", "0 = 这台机器没有加力。填了就是加力段的油气比。" },
            { "加力油门门槛", "简单模式的加力门槛：油门过这个值就点火，全开全关。" },
            { "非设计点效率折减 k", "偏离设计点后效率随转速掉多少。0 = 不掉（偏乐观），1 以上偏狠。" },
            { "  捕获直径", "唇口内缘那个圆的直径。0 = 按风扇直径（没风扇就按核心机进气口径）。它是三块面积里唯一由玩家直接定的那块。" },
            { "  喉道/捕获", "喉道面积 ÷ 捕获面积。小于 0.6 是憋气（流量上不去、唇口易分离），大于 1.05 是喇叭口（超声速时溢流、阻力大）。0 = 按型式。" },
            { "  设计迎面马赫", "压气机面前想减到多慢。它只影响流量按多大面马赫算，不改总压恢复。别当成飞行马赫。" },
            { "  抽气比例", "附面层抽吸/放气。抽掉的气不参与做功，等于进气量打折；本模型还不给喘振裕度好处。" },
            { "  唇口半径", "唇口倒圆半径。0 = 按捕获直径的 4%。圆唇低速好、尖唇超声速阻力小：只进外形。" },
            { "  管道弯曲", "捕获口到压气机面的拐弯角。每 10° 掉约 0.8% 总压，还会加畸变——隐身机把风扇藏起来的代价。" },
            { "  迎角", "抬机头为正。机翼要升力就有迎角，进气道从此不再正对来流：压缩型式每度掉约 0.35% 总压，亚声速约 0.12%。" },
            { "  侧滑角", "机头偏出航向。和迎角合成横向角（侧滑打七折），同样掉总压、加畸变。" },
            { "管道弯曲角", "简单模式的弯管。每 10° 掉约 0.8% 总压。M0.9 下 60° 会让净推力掉一成半——推力是两个大数相减，别以为是算错。" },
            { "喉道/捕获（0=不限流）", "给简单模式的机器加个喉道。0 = 不加，等于老行为；小于 0.6 会在高马赫下憋住流量并报壅塞。" },
        };

        private static string HintOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            string s = label.Trim();
            if (s.Length == 0) return null;
            // 先精确认：子项的键带缩进（"  级数"），标签也带缩进，两边都 trim 才比得上。
            // 精确优先是必须的——"长度"（燃烧室）和"整机长度"都含"长度"，先包含匹配会串。
            foreach (KeyValuePair<string, string> kv in Hints)
                if (kv.Key.Trim() == s) return kv.Value;
            foreach (KeyValuePair<string, string> kv in Hints)
            {
                string k = kv.Key.Trim();
                if (k.Length > 0 && s.Contains(k)) return kv.Value;
            }
            return null;
        }

        private static GUIContent H(string label)
        {
            string t = HintOf(label);
            return t == null ? new GUIContent(label) : new GUIContent(label, t);
        }

        /// <summary>
        /// 给自检用：提示表本身没法在命令行里测（这个类依赖 UnityEngine），
        /// 但"标签能不能对上提示"是个纯逻辑问题，可以在游戏里跑一遍再写进 selftest.log。
        /// 特意把"长度"和"整机长度"一起探——两者都含"长度"，先包含匹配就会串。
        /// </summary>
        public static string DescribeHints()
        {
            string[] probe = { "进气道直径 a", "  级数", "长度", "整机长度", "点亮油门", "喷管", "完全没登记的项" };
            StringBuilder sb = new StringBuilder();
            sb.Append("提示表 ").Append(Hints.Count).Append(" 条｜抽样 ");
            for (int i = 0; i < probe.Length; i++)
            {
                string h = HintOf(probe[i]);
                sb.Append(probe[i].Trim()).Append('=');
                sb.Append(h == null ? "（没有）" : h.Substring(0, Math.Min(8, h.Length)) + "…");
                if (i < probe.Length - 1) sb.Append("｜");
            }
            return sb.ToString();
        }

        // ---------- 控件 ----------

        private static bool Text(ref string s, string v) { s = v; return true; }

        private static string TextField(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), GUILayout.Width(190f));
            string r = GUILayout.TextField(value ?? "", GUILayout.Width(180f));
            GUILayout.EndHorizontal();
            return r;
        }

        private string Text(string label, string value)
        {
            return TextField(label, value);
        }

        private string TechSelector()
        {
            string[] techs = { "1940s", "1960s", "1970s", "1990s", "2010s" };
            GUILayout.BeginHorizontal();
            GUILayout.Label(H("技术年代"), GUILayout.Width(130f));
            string cur = _edit.TechName;
            foreach (string t in techs)
                if (OptionButton(cur == t, t, GUILayout.Width(54f)) && cur != t)
                { cur = t; Recompute(); }
            GUILayout.EndHorizontal();
            return cur;
        }

        /// <summary>滑杆一旦动了就重算设计点，这样玩家拖的时候能看到读数跟着走。</summary>
        private bool Slider(string label, ref double value, float min, float max, string fmt, string unit, bool live)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), GUILayout.Width(190f));
            double v = GUILayout.HorizontalSlider((float)value, min, max, GUILayout.Width(140f));
            GUILayout.Label(value.ToString(fmt) + unit, GUILayout.Width(74f));
            GUILayout.EndHorizontal();
            if (Math.Abs(v - value) > 1e-9)
            {
                value = v;
                if (live) Recompute();
                return true;
            }
            return false;
        }

        private float SliderI(string label, int value, int min, int max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), GUILayout.Width(190f));
            float v = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(140f));
            int iv = Mathf.RoundToInt(v);
            GUILayout.Label(iv.ToString(), GUILayout.Width(48f));
            GUILayout.EndHorizontal();
            if (iv != value) { Recompute(); return iv; }
            return value;
        }

        private bool Selector<T>(string label, ref T value, string[] names) where T : struct, IConvertible
        {
            if (!typeof(T).IsEnum) return false;
            GUILayout.BeginHorizontal();
            GUILayout.Label(H(label), GUILayout.Width(130f));
            int cur = Convert.ToInt32(value);
            int next = cur;
            int count = Mathf.Min(names.Length, Enum.GetValues(typeof(T)).Length);
            for (int i = 0; i < count; i++)
                if (OptionButton(cur == i, names[i], GUILayout.Width(84f))) next = i;
            GUILayout.EndHorizontal();
            if (next != cur)
            {
                value = (T)Enum.ToObject(typeof(T), next);
                Recompute();
                return true;
            }
            return false;
        }

        /// <summary>
        /// 一组互斥选项里的一个。用 Button 而不是 Toggle。
        ///
        /// Toggle 的返回值是"点完之后的状态"：点已选中的那个返回 false，
        /// 看起来就像"点了没反应"；而 IMGUI 里同一帧内多个 Toggle 的返回值还会互相打架，
        /// 于是出现"选了 A 之后再也点不回 B"这种怪症。Button 每次点击都返回 true，
        /// 没有状态，也就没有这个坑。当前选中项用 ▣ 标出来。
        /// </summary>
        private static bool OptionButton(bool selected, string label, params GUILayoutOption[] opts)
        {
            return GUILayout.Button((selected ? "▣ " : "") + label, opts);
        }

        private static void Row(string label, double value, string unit, string fmt)
        {
            GUILayout.Label(string.Format("{0,-14}{1} {2}", label, value.ToString(fmt), unit));
        }

    }
}