using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    public partial class JetForgeDesignerWindow
    {
        private Vector2 _navScroll;
        private Vector2 _checksScroll;
        private bool _checksOnly;
        private bool _showPassed;
        private bool _confirmSync;
        private float _contentWidth;
        private float _bodyHeight;
        private GUISkin _skin;
        private GUIStyle _body, _heading, _note, _value, _singleLine, _button, _selected, _tooltip;
        private static readonly Color Ink = new Color(0.89f, 0.93f, 0.96f);
        private static readonly Color Accent = new Color(0.45f, 0.87f, 0.96f);
        private static readonly Color Panel = new Color(0.075f, 0.105f, 0.135f, 0.95f);
        private static readonly Color Rail = new Color(0.055f, 0.078f, 0.102f, 0.96f);

        private void PrepareStyles()
        {
            if (_skin == GUI.skin && _body != null) return;
            _skin = GUI.skin;
            _body = new GUIStyle(_skin.label)
            {
                fontSize = 14, richText = true, wordWrap = true,
                alignment = TextAnchor.MiddleLeft, padding = new RectOffset(2, 2, 2, 2),
                margin = new RectOffset(2, 2, 3, 3)
            };
            _body.normal.textColor = Ink;
            _heading = new GUIStyle(_body) { fontStyle = FontStyle.Bold, fontSize = 15 };
            _heading.normal.textColor = Accent;
            _note = new GUIStyle(_body) { fontSize = 13 };
            _note.normal.textColor = new Color(0.71f, 0.78f, 0.83f);
            _value = new GUIStyle(_body) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            _value.normal.textColor = new Color(0.94f, 0.97f, 1f);
            _singleLine = new GUIStyle(_body) { richText = false, wordWrap = false, clipping = TextClipping.Clip };
            _tooltip = new GUIStyle(_body) { padding = new RectOffset(10, 10, 7, 7), fontSize = 13 };
            _button = new GUIStyle(_skin.button)
            {
                fontSize = 14, fixedHeight = 0f, wordWrap = true, richText = false,
                padding = new RectOffset(5, 5, 6, 6), margin = new RectOffset(2, 2, 2, 2)
            };
            _selected = new GUIStyle(_button) { fontStyle = FontStyle.Bold };
            _selected.normal.textColor = Color.white;
        }

        private static void Fill(Rect area, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Section(string title)
        {
            GUILayout.Space(8f);
            GUILayout.Label(title, _heading);
            Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            Fill(line, new Color(0.3f, 0.56f, 0.67f, 0.46f));
            GUILayout.Space(4f);
        }

        private void Note(string text) { GUILayout.Label(text, _note); }

        private bool OptionButton(bool selected, string label, params GUILayoutOption[] opts)
        {
            Color old = GUI.backgroundColor;
            if (selected) GUI.backgroundColor = new Color(0.25f, 0.83f, 1f);
            bool clicked = GUILayout.Button(label, selected ? _selected : _button, opts);
            GUI.backgroundColor = old;
            return clicked;
        }

        private void Navigate(int tab, bool checksOnly = false)
        {
            _tab = tab;
            _checksOnly = checksOnly;
            _scroll = Vector2.zero;
            _confirmSync = false;
            GUI.FocusControl(null);
        }

        private void DrawWindow(int id)
        {
            PrepareStyles();
            // BeginArea children do not contribute to GUILayout.Window's measured size.
            RectOffset padding = GUI.skin.window.padding;
            GUILayoutUtility.GetRect(_rect.width - padding.horizontal, _rect.height - padding.vertical,
                GUILayout.ExpandWidth(false), GUILayout.ExpandHeight(false));
            float width = _rect.width - 20f;
            _bodyHeight = _rect.height - 119f;
            bool compact = width < 940f;
            if (!compact) _checksOnly = false;
            bool wide = _tab == DesignTabs.Map || _tab == DesignTabs.Cutaway || _tab == DesignTabs.Library;
            float navWidth = compact ? 138f : 150f;
            float rightWidth = compact || wide ? 0f : Mathf.Clamp(width * 0.30f, 282f, 342f);
            Rect nav = new Rect(10f, 68f, navWidth, _bodyHeight);
            Rect main = new Rect(nav.xMax + 7f, nav.y, width - navWidth - 7f - (rightWidth > 0 ? rightWidth + 7f : 0f), nav.height);

            DrawHeader(new Rect(10f, 26f, width, 36f));
            DrawNavigation(nav, compact);
            if (_checksOnly) DrawSummary(main);
            else
            {
                BeginPane(main, ref _scroll, Panel);
                DrawPage();
                EndPane();
                if (rightWidth > 0f)
                    DrawSummary(new Rect(main.xMax + 7f, nav.y, rightWidth, nav.height));
            }
            DrawBottomBar(new Rect(10f, nav.yMax + 6f, width, 35f));
            DrawHoverHint();
            GUI.DragWindow(new Rect(0f, 0f, _rect.width, 22f));
        }

        private void DrawHeader(Rect rect)
        {
            Fill(rect, Rail);
            GUILayout.BeginArea(new Rect(rect.x + 6f, rect.y + 2f, rect.width - 12f, rect.height - 4f));
            GUILayout.BeginHorizontal();
            if (OptionButton(!_useSimple, Loc.T("详细模式", "Detailed"), GUILayout.Width(102f), GUILayout.Height(28f)) && _useSimple)
                SwitchMode(false);
            if (OptionButton(_useSimple, Loc.T("简单模式", "Simple"), GUILayout.Width(96f), GUILayout.Height(28f)) && !_useSimple)
                SwitchMode(true);
            GUILayout.Space(10f);
            string name = _useSimple ? _simpleEdit.Name : _edit.DesignName;
            string part = _target != null && _target.part != null && _target.part.partInfo != null ? _target.part.partInfo.title : "";
            GUILayout.Label(new GUIContent(Loc.T("草稿  ", "Draft  ") + name, part + "  ·  JetForge " + JetForgeVersion.Display), _singleLine,
                GUILayout.Width(rect.width - 382f), GUILayout.Height(28f));
            GUILayout.FlexibleSpace();
            if (!_useSimple && GUILayout.Button(Loc.T("设计向导…", "Design wizard…"), _button, GUILayout.Width(136f), GUILayout.Height(28f)))
                JetForgeWizardWindow.Open(_target);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void RestoreDraft()
        {
            ReadPowerDraft();
            if (_useSimple)
            {
                _simpleEdit = _target.SimpleCfg != null ? _target.SimpleCfg.Clone() : new SimpleDesign();
                _simpleUndo.Reset(_simpleEdit);
            }
            else
            {
                _edit = _target.Design != null ? _target.Design.Clone() : new EngineDesignData();
                _undo.Reset(_edit);
                _userMessage = _presetNote = "";
                _stageEditor = null;
            }
            Recompute();
            if (_tab == DesignTabs.Fan && _edit.Kind == EngineKind.Turbojet) Navigate(DesignTabs.General);
            _status = Loc.T("已还原当前模式的草稿", "Draft restored for this mode");
        }

        private void DrawNavigation(Rect rect, bool compact)
        {
            Fill(rect, Rail);
            GUILayout.BeginArea(new Rect(rect.x + 4f, rect.y + 5f, rect.width - 8f, rect.height - 10f));
            _navScroll = GUILayout.BeginScrollView(_navScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            int[] pages = _useSimple ? DesignTabs.SimplePages : DesignTabs.DetailedPages;
            string[] names = DesignTabs.Names;
            bool groupLabels = rect.height >= 430f;
            for (int i = 0; i < pages.Length; i++)
            {
                int page = pages[i];
                if (page == DesignTabs.Fan && _edit.Kind == EngineKind.Turbojet) continue;
                if (groupLabels && page == DesignTabs.General) Note(Loc.T("设计", "Design"));
                if (groupLabels && (page == DesignTabs.Fan || (page == DesignTabs.Compressor && _edit.Kind == EngineKind.Turbojet)))
                {
                    GUILayout.Space(10f);
                    Note(Loc.T("部件", "Components"));
                }
                if (groupLabels && (page == DesignTabs.Cutaway || (_useSimple && page == DesignTabs.Readout)))
                {
                    GUILayout.Space(10f);
                    Note(Loc.T("分析", "Analysis"));
                }

                string label = _useSimple && page == DesignTabs.General ? Loc.T("参数", "Parameters") : names[page];
                bool selected = !_checksOnly && _tab == page;
                if (OptionButton(selected, label, GUILayout.Height(31f)) && !selected) Navigate(page);
            }
            if (compact && OptionButton(_checksOnly, Loc.T("设计检查", "Checks"), GUILayout.Height(31f)))
                Navigate(_tab, true);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // Explicit pane bounds keep the window and action bar fixed even when a list grows.
        private void BeginPane(Rect rect, ref Vector2 scroll, Color color)
        {
            Fill(rect, color);
            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 16f, rect.height - 12f));
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            _contentWidth = rect.width - 24f - Mathf.Max(20f, GUI.skin.verticalScrollbar.fixedWidth + 4f);
            GUILayout.BeginVertical(GUILayout.Width(_contentWidth));
        }

        private static void EndPane()
        {
            GUILayout.Space(8f);
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawPage()
        {
            switch (_tab)
            {
                case DesignTabs.General:
                    if (_useSimple) DrawSimpleParams();
                    else DrawGeneral();
                    DrawSync();
                    break;
                case DesignTabs.Power: DrawPowerPage(); break;
                case DesignTabs.Library: DrawLibrary(); break;
                case DesignTabs.Fan: DrawFan(); break;
                case DesignTabs.Compressor: DrawCompressors(); break;
                case DesignTabs.Burner: DrawBurner(); break;
                case DesignTabs.Turbine: DrawTurbines(); break;
                case DesignTabs.Exhaust: DrawNozzle(); DrawAfterburner(); break;
                case DesignTabs.Readout:
                    if (!_useSimple) DrawAnalysisTools();
                    DrawReadout();
                    break;
                case DesignTabs.Map: DrawCompressorMap(); break;
                case DesignTabs.Cutaway: DrawCutaway(_contentWidth); break;
            }
        }

        private void DrawBottomBar(Rect rect)
        {
            Fill(rect, Rail);
            GUILayout.BeginArea(new Rect(rect.x + 5f, rect.y + 1f, rect.width - 10f, rect.height - 2f));
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            int steps = _useSimple ? _simpleUndo.Count : _undo.Count;
            GUI.enabled = enabled && steps > 0;
            if (GUILayout.Button(new GUIContent(Loc.T("撤销", "Undo") + (steps > 0 ? " (" + steps + ")" : ""), "Ctrl+Z"),
                _button, GUILayout.Width(92f), GUILayout.Height(29f))) DoUndo();
            GUI.enabled = enabled;
            if (GUILayout.Button(Loc.T("还原草稿", "Revert draft"), _button, GUILayout.Width(112f), GUILayout.Height(29f)))
                RestoreDraft();
            GUILayout.Space(6f);
            string message = string.IsNullOrEmpty(_status)
                ? Loc.T("应用后更新零件", "Apply to update the part") : _status;
            GUILayout.Label(new GUIContent(message, message), _singleLine, GUILayout.Width(rect.width - 462f), GUILayout.Height(29f));
            GUILayout.FlexibleSpace();
            if (OptionButton(true, Loc.T("应用", "Apply"), GUILayout.Width(126f), GUILayout.Height(29f))) Apply();
            if (GUILayout.Button(Loc.T("关闭", "Close"), _button, GUILayout.Width(86f), GUILayout.Height(29f))) _visible = false;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawHoverHint()
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(GUI.tooltip)) return;
            GUIContent content = new GUIContent(GUI.tooltip);
            float w = Mathf.Min(320f, _rect.width - 12f);
            float h = _tooltip.CalcHeight(content, w);
            Vector2 mp = Event.current.mousePosition;
            float x = Mathf.Clamp(mp.x + 16f, 6f, _rect.width - w - 6f);
            float y = mp.y + h + 22f > _rect.height ? mp.y - h - 12f : mp.y + 16f;
            Rect r = new Rect(x, Mathf.Max(6f, y), w, h);
            Fill(r, new Color(0.025f, 0.045f, 0.065f, 0.99f));
            GUI.Label(r, content, _tooltip);
        }
    }
}
