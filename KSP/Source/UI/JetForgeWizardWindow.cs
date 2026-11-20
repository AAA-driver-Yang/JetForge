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
        private static readonly string[] Roles = { "战斗机", "截击机", "轰炸机", "教练机", "运输机" };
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
            _rect = GUILayout.Window(WindowId, _rect, Draw, "JetForge · 设计向导",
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
                ? string.Format("目标零件：{0}", _target.part.partInfo != null ? _target.part.partInfo.title : _target.part.name)
                : "目标零件：没有");
            Row("填目标，不要填部件。生成后每一项初值的来源都写在下面，改完仍走正常设计页。");
            if (_target == null || _target.Design == null)
            {
                Row("先在编辑器里选中一台 JetForge 发动机，再打开这个窗口。");
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
                GUI.DragWindow();
                return;
            }

            GUILayout.Space(4f);
            Row("用途");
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
            Row(string.Format("设计马赫 {0:F2}", _mach));
            _mach = GUILayout.HorizontalSlider((float)_mach, 0.2f, 3.2f);
            _machText = TextField("马赫", _machText, ref _mach);

            Row(string.Format("设计高度 {0:F1} km", _altKm));
            _altKm = GUILayout.HorizontalSlider((float)_altKm, 0f, 18f);
            _altText = TextField("高度", _altText, ref _altKm);

            Row(string.Format("设计推力 {0:F0} kN（有加力时指加力推力）", _thrustKn));
            _thrustKn = GUILayout.HorizontalSlider((float)_thrustKn, 5f, 200f);
            _thrustText = TextField("推力", _thrustText, ref _thrustKn);

            GUILayout.Space(4f);
            Row("技术年代");
            int ti = GUILayout.Toolbar(_techIndex, Techs);
            if (ti != _techIndex) { _techIndex = ti; _result = null; }

            GUILayout.Space(2f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("加力：", GUILayout.Width(50f));
            if (Button("按用途", _abOverride == null)) SetAb(null);
            if (Button("开", _abOverride == true)) SetAb(true);
            if (Button("关", _abOverride == false)) SetAb(false);
            string abText = _abOverride.HasValue
                ? (_abOverride.Value ? "强制开" : "强制关")
                : (DesignWizard.DefaultAfterburner(_role) ? "按用途：开" : "按用途：关");
            GUILayout.Label(abText);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            if (GUILayout.Button("生成初稿（实算推力并对目标）", GUILayout.Height(26f))) Generate();
            if (_status.Length > 0) Row(_status);

            if (_result != null)
            {
                GUILayout.Space(6f);
                if (!_result.Ok)
                {
                    Row("生成失败：" + _result.Failure);
                }
                else
                {
                    Row(string.Format("起手 {0}｜实算 {1:F1} kN / 目标 {2:F0} kN｜风扇 Ø{3:F2} m\n全长 {4:F2} m",
                        _result.Basis, _result.ThrustKN, _result.TargetKN,
                        _result.Design.Fan.Diameter, _result.Design.EffectiveLength));
                    GUILayout.Space(2f);
                    Row("每个数是哪来的：");
                    for (int i = 0; i < _result.Notes.Count; i++) Row("  · " + _result.Notes[i]);
                    if (_result.Conflicts.Count > 0)
                    {
                        GUILayout.Space(2f);
                        Row("这个组合先天的矛盾（不阻止你这么做，但要知道代价）：");
                        for (int i = 0; i < _result.Conflicts.Count; i++) Row("  · " + _result.Conflicts[i]);
                    }
                    GUILayout.Space(6f);
                    if (GUILayout.Button("把这台初稿交给设计器", GUILayout.Height(26f))) Apply();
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
                ? string.Format("生成完毕（{0} ms）", sw.ElapsedMilliseconds)
                : "没生成出来，原因写在下面";
        }

        private void Apply()
        {
            if (_result == null || !_result.Ok || _result.Design == null || _target == null) return;
            _target.ApplyDesign(_result.Design.Clone(), true);
            _status = "已交给设计器：可以在设计页里继续微调，网格也跟着换了";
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
                    if (id == "推力") value = Math.Min(400.0, Math.Max(3.0, v));
                    else if (id == "马赫") value = Math.Min(3.5, Math.Max(0.2, v));
                    else value = Math.Min(25.0, Math.Max(0.0, v));
                }
            }
            GUILayout.Label(id == "推力" ? "kN" : (id == "马赫" ? "Ma" : "km"));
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