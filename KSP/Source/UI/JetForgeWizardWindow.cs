using System;
using System.Collections.Generic;
using JetForge.Core;
using JetForge.KSP;
using UnityEngine;

namespace JetForge.UI
{
    /// <summary>
    /// 设计向导窗口：玩家只填目标（用途/马赫/高度/推力/年代），拿回一台能直接编辑的初稿。
    ///
    /// 这里刻意不做"一键最优解"：生成之后每一条初值都写在下面（从哪台真机起手、缩放了
    /// 多少、级数动没动、实算推力差多少），矛盾也照实列出来。向导的职责是把"空白设计页"
    /// 变成"有依据的草稿"，不是替玩家拍板。
    /// </summary>
    public class JetForgeWizardWindow : MonoBehaviour
    {
        private const int WindowId = 0x4A53;
        private static JetForgeWizardWindow _instance;

        private ModuleJetForgeEngine _target;
        private Rect _rect = new Rect(280f, 110f, 560f, 560f);
        private Vector2 _scroll;
        private bool _visible;

        private WizardRole _role = WizardRole.Fighter;
        private double _mach = 2.0;
        private double _altKm = 11.0;
        private double _thrustKn = 80.0;
        private int _techIndex;
        private string _thrustText = "80";
        private string _machText = "2.0";
        private string _altText = "11.0";
        private bool? _abOverride;
        private WizardResult _result;
        private string _status = "";

        private static readonly string[] Techs = { "1950s", "1960s", "1970s", "1980s", "1990s", "2000s", "2010s" };
        private static readonly string[] Roles = { Loc.T("战斗机", "Fighter"), Loc.T("截击机", "Interceptor"), Loc.T("轰炸机", "Bomber"), Loc.T("教练机", "Trainer"), Loc.T("运输机", "Transport") };
        private static readonly WizardRole[] RoleValues =
        {
            WizardRole.Fighter, WizardRole.Interceptor, WizardRole.Bomber, WizardRole.Trainer, WizardRole.Transport
        };

        public static void Open(ModuleJetForgeEngine target)
        {
            if (_instance == null)
            {
                GameObject go = new GameObject("JetForgeWizardWindow");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<JetForgeWizardWindow>();
            }
            _instance.Bind(target);
        }

        private void Bind(ModuleJetForgeEngine target)
        {
            _target = target;
            _visible = true;
            if (target != null && target.Design != null)
            {
                // 已经有设计就按它当前的口径预填，玩家改一个数就能出"邻近方案"
                _mach = target.Design.DesignMach > 0.0 ? target.Design.DesignMach : 2.0;
                _altKm = target.Design.DesignAlt > 0.0 ? target.Design.DesignAlt / 1000.0 : 11.0;
                _techIndex = IndexOfTech(target.Design.TechName);
            }
            SyncText();
        }

        private static int IndexOfTech(string name)
        {
            for (int i = 0; i < Techs.Length; i++)
                if (string.Equals(Techs[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return 3;
        }

        private void SyncText()
        {
            _thrustText = _thrustKn.ToString("0.#");
            _machText = _mach.ToString("0.00");
            _altText = _altKm.ToString("0.#");
        }

        private void Update()
        {
            if (_target == null || _target.part == null) _visible = false;
        }

        private void OnGUI()
        {
            if (!_visible) return;
            if (!HighLogic.LoadedSceneIsEditor && !HighLogic.LoadedSceneIsFlight) return;
            _rect = GUILayout.Window(WindowId, _rect, Draw, Loc.T("JetForge · 设计向导", "JetForge - Design wizard"),
                                     HighLogic.Skin != null ? HighLogic.Skin.window : GUI.skin.window,
                                     GUILayout.MinWidth(480f));
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        private void Draw(int id)
        {
            GUILayout.BeginVertical();
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUILayout.ExpandHeight(true));

            Row(_target != null && _target.part != null
                ? string.Format(Loc.T("目标零件：{0}", "Target part: {0}"), _target.part.partInfo != null ? _target.part.partInfo.title : _target.part.name)
                : Loc.T("目标零件：没有", "Target part: none"));
            Row(Loc.T("填目标，不要填部件。生成后每一项初值的来源都写在下面，改完仍走正常设计页。", "Give a target, not a part. After generating, every initial value says where it came from below; afterwards you keep editing on the normal design page."));
            if (_target == null || _target.Design == null)
            {
                Row(Loc.T("先在编辑器里选中一台 JetForge 发动机，再打开这个窗口。", "Select a JetForge engine in the editor first, then open this window."));
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
                GUI.DragWindow();
                return;
            }

            GUILayout.Space(4f);
            Row(Loc.T("用途", "Role"));
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Roles.Length; i++)
            {
                bool on = RoleValues[i] == _role;
                if (GUILayout.Toggle(on, Roles[i], GUI.skin.button) != on)
                {
                    _role = RoleValues[i];
                    _abOverride = null;
                    _result = null;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            Row(string.Format(Loc.T("设计马赫 {0:F2}", "Design Mach {0:F2}"), _mach));
            _mach = GUILayout.HorizontalSlider((float)_mach, 0.2f, 3.2f);
            _machText = TextField(Loc.T("马赫", "Mach"), _machText, ref _mach);

            Row(string.Format(Loc.T("设计高度 {0:F1} km", "Design altitude {0:F1} km"), _altKm));
            _altKm = GUILayout.HorizontalSlider((float)_altKm, 0f, 18f);
            _altText = TextField(Loc.T("高度", "Altitude"), _altText, ref _altKm);

            Row(string.Format(Loc.T("设计推力 {0:F0} kN（有加力时指加力推力）", "Design thrust {0:F0} kN (afterburner thrust when fitted)"), _thrustKn));
            _thrustKn = GUILayout.HorizontalSlider((float)_thrustKn, 5f, 200f);
            _thrustText = TextField(Loc.T("推力", "Thrust"), _thrustText, ref _thrustKn);

            GUILayout.Space(4f);
            Row(Loc.T("技术年代", "Technology era"));
            int ti = GUILayout.Toolbar(_techIndex, Techs);
            if (ti != _techIndex) { _techIndex = ti; _result = null; }

            GUILayout.Space(2f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("加力：", "Afterburner:"), GUILayout.Width(50f));
            if (Button(Loc.T("按用途", "By role"), _abOverride == null)) SetAb(null);
            if (Button(Loc.T("开", "On"), _abOverride == true)) SetAb(true);
            if (Button(Loc.T("关", "Off"), _abOverride == false)) SetAb(false);
            string abText = _abOverride.HasValue
                ? (_abOverride.Value ? Loc.T("强制开", "Force on") : Loc.T("强制关", "Force off"))
                : (DesignWizard.DefaultAfterburner(_role) ? Loc.T("按用途：开", "By role: on") : Loc.T("按用途：关", "By role: off"));
            GUILayout.Label(abText);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            if (GUILayout.Button(Loc.T("生成初稿（实算推力并对目标）", "Generate draft (solves thrust against the target)"), GUILayout.Height(26f))) Generate();
            if (_status.Length > 0) Row(_status);

            if (_result != null)
            {
                GUILayout.Space(6f);
                if (!_result.Ok)
                {
                    Row(Loc.T("生成失败：", "Generation failed: ") + _result.Failure);
                }
                else
                {
                    Row(string.Format(Loc.T("起手 {0}｜实算 {1:F1} kN / 目标 {2:F0} kN｜风扇 Ø{3:F2} m\n全长 {4:F2} m", "Starting point {0} | solved {1:F1} kN / target {2:F0} kN | fan dia {3:F2} m\noverall length {4:F2} m"),
                        _result.Basis, _result.ThrustKN, _result.TargetKN,
                        _result.Design.Fan.Diameter, _result.Design.EffectiveLength));
                    GUILayout.Space(2f);
                    Row(Loc.T("每个数是哪来的：", "Where each number came from:"));
                    for (int i = 0; i < _result.Notes.Count; i++) Row("  · " + _result.Notes[i]);
                    if (_result.Conflicts.Count > 0)
                    {
                        GUILayout.Space(2f);
                        Row(Loc.T("这个组合先天的矛盾（不阻止你这么做，但要知道代价）：", "This combination refuses to agree with itself (nothing stops you, but know the price):"));
                        for (int i = 0; i < _result.Conflicts.Count; i++) Row("  · " + _result.Conflicts[i]);
                    }
                    GUILayout.Space(6f);
                    if (GUILayout.Button(Loc.T("把这台初稿交给设计器", "Hand this draft to the designer"), GUILayout.Height(26f))) Apply();
                }
            }

            GUILayout.Space(6f);
            if (GUILayout.Button("关闭")) _visible = false;

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void SetAb(bool? v) { _abOverride = v; _result = null; }

        private void Generate()
        {
            _status = "";
            _result = null;
            WizardInput input = new WizardInput
            {
                Role = _role,
                DesignMach = _mach,
                DesignAlt = _altKm * 1000.0,
                ThrustKN = _thrustKn,
                Tech = Techs[_techIndex],
                Afterburner = _abOverride
            };
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            _result = DesignWizard.Build(input);
            sw.Stop();
            _status = _result.Ok
                ? string.Format(Loc.T("生成完毕（{0} ms）", "Generated in {0} ms"), sw.ElapsedMilliseconds)
                : Loc.T("没生成出来，原因写在下面", "Nothing was generated; the reason is below");
        }

        private void Apply()
        {
            if (_result == null || !_result.Ok || _result.Design == null || _target == null) return;
            _target.ApplyDesign(_result.Design.Clone(), true);
            _status = Loc.T("已交给设计器：可以在设计页里继续微调，网格也跟着换了", "Handed to the designer: keep tuning on the design page, the mesh followed too");
            _visible = false;
        }

        /// <summary>滑杆与输入框两种改法：输入框失焦时以输入框为准。</summary>
        private string TextField(string id, string text, ref double value)
        {
            GUILayout.BeginHorizontal();
            string got = GUILayout.TextField(text, GUILayout.Width(70f));
            if (got != text)
            {
                double v;
                if (double.TryParse(got, out v))
                {
                    if (id == Loc.T("推力", "Thrust")) value = Math.Min(400.0, Math.Max(3.0, v));
                    else if (id == Loc.T("马赫", "Mach")) value = Math.Min(3.5, Math.Max(0.2, v));
                    else value = Math.Min(25.0, Math.Max(0.0, v));
                }
            }
            GUILayout.Label(id == Loc.T("推力", "Thrust") ? "kN" : (id == Loc.T("马赫", "Mach") ? "Ma" : "km"));
            GUILayout.EndHorizontal();
            return got;
        }

        private static void Row(string s)
        {
            GUILayout.Label(s, GUILayout.ExpandWidth(true));
        }

        private static bool Button(string s, bool on)
        {
            return GUILayout.Toggle(on, s, GUI.skin.button);
        }
    }
}