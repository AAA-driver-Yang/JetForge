using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    public partial class JetForgeIntakeWindow
    {
        private const string HangarLock = "JetForge.Intake.Section";
        private static IntakeSection _clipboard;
        private bool _inHangar, _openHangar, _panelLocked;
        private bool? _leaveHangar;
        private void SetPanelLock(bool active)
        {
            if (active == _panelLocked) return;
            _panelLocked = active;
            if (active) InputLockManager.SetControlLock(ControlTypes.EDITOR_PAD_PICK_PLACE |
                ControlTypes.EDITOR_PAD_PICK_COPY | ControlTypes.EDITOR_ICON_PICK, HangarLock + ".Panel");
            else InputLockManager.RemoveControlLock(HangarLock + ".Panel");
        }

        private int _entryIndex;
        private IntakeProfile _entryProfile;
        private Rect _tools = new Rect(0, 86, 300, 1);
        private readonly IntakeSectionGizmo _gizmo = new IntakeSectionGizmo();
        private struct Snapshot
        {
            public IntakeProfile Profile;
            public int Index;
        }
        private readonly List<Snapshot> _history = new List<Snapshot>();
        private string _note = "";

        internal static bool CanPaste { get { return _clipboard != null; } }
        internal static void CopySection(IntakeSection s) { _clipboard = s.Clone(); }
        internal static void PasteSection(IntakeProfile profile, int index, bool outline)
        {
            profile.PasteSection(index, _clipboard, outline);
        }

        internal static string SectionLimitMessage()
        {
            return Loc.T("截面已达 24 个或间距不足", "24 sections reached or gap too small");
        }

        private void CloseEditor()
        {
            SetPanelLock(false);
            _openHangar = false;
            if (_inHangar) LeaveHangar(false);
            if (_edit != null)
            {
                JetForgeProfileWindow.CloseFor(_edit.Shape);
                JetForgeSectionWindow.CloseFor(_edit.Shape);
            }
            _visible = false;
        }

        private void OnDisable() { CloseEditor(); }
        private void OnApplicationFocus(bool focused)
        {
            if (!focused && _inHangar && _gizmo.Dragging)
            {
                _gizmo.Release();
                UndoSection();
            }
        }

        private void EnterHangar()
        {
            if (!Intake.HasProfile(_edit) || EditorLogic.fetch == null) return;
            if (EditorLogic.fetch.ship == null || !EditorLogic.fetch.ship.parts.Contains(_target.part))
            {
                _status = Loc.T("请先把进气道装到机体上", "Attach the intake first");
                return;
            }
            JetForgeProfileWindow.CloseFor(_edit.Shape);
            JetForgeSectionWindow.CloseFor(_edit.Shape);
            _view.Selected = Mathf.Clamp(_view.Selected, 0, _edit.Shape.Sections.Count - 1);
            _entryIndex = _view.Selected;
            _entryProfile = _edit.Shape;
            _edit.Shape = _entryProfile.Clone();
            _tools.x = Screen.width - 324;
            _gizmo.Mode = IntakeSectionGizmo.Tool.Size;
            _note = "";
            _inHangar = true;
            // Leave camera orbit, pan and zoom to KSP. Block the editor's
            // own picking before the first mouse-down on a mesh handle.
            InputLockManager.SetControlLock(ControlTypes.EDITOR_SOFT_LOCK | ControlTypes.EDITOR_UI_TOPRIGHT | ControlTypes.PAUSE, HangarLock);
            Preview();
        }

        private void LeaveHangar(bool apply)
        {
            _leaveHangar = null;
            _inHangar = false;
            InputLockManager.RemoveControlLock(HangarLock);
            _gizmo.Release();
            _history.Clear();
            if (!apply) { _edit.Shape = _entryProfile; _view.Selected = _entryIndex; }
            _entryProfile = null;
            _view.Selected = Mathf.Clamp(_view.Selected, 0, _edit.Shape.Sections.Count - 1);
            _view.MarkDirty();
            SyncProfile(_edit.Shape);
            if (_target == null || _target.part == null || !HighLogic.LoadedSceneIsEditor) return;
            if (apply)
            {
                ApplyToTarget();
                _status = Loc.T("已应用机库编辑", "Hangar edits applied");
                _shapeStamp = ShapeStamp();
                if (EditorLogic.fetch != null) EditorLogic.fetch.SetBackup();
            }
            else
            {
                _target.RefreshMesh();
                KSP.SymmetryCopy.PreviewIntake(_target, null, 0);
            }
        }

        private void Preview()
        {
            SyncProfile(_edit.Shape);
            JetForgeMeshBuilder.RefreshIntakeMesh(_target.part, _edit, _target.FaceDiameter, _editLength);
            KSP.SymmetryCopy.PreviewIntake(_target, _edit, _editLength);
            _gizmo.Invalidate();
        }

        private void Remember()
        {
            if (_history.Count == 32) _history.RemoveAt(0);
            _history.Add(new Snapshot { Profile = _edit.Shape.Clone(), Index = _view.Selected });
            _note = "";
        }

        private void UndoSection()
        {
            int i = _history.Count - 1;
            if (i < 0) return;
            _edit.Shape = _history[i].Profile;
            _view.Selected = _history[i].Index;
            _history.RemoveAt(i);
            Preview();
            _note = "";
        }

        private void DrawHangar()
        {
            if (EditorLogic.fetch == null) { CloseEditor(); return; }
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                e.Use();
                if (_gizmo.Dragging) { _gizmo.Release(); UndoSection(); }
                else _leaveHangar = false;
                return;
            }

            Camera camera = EditorLogic.fetch.editorCamera;
            Transform host = JetForgeMeshBuilder.HostFor(_target.part);
            Transform visual = host != null ? host.Find(JetForgeMeshBuilder.IntakeVisualName) : null;
            if (visual == null || camera == null)
            {
                LeaveHangar(false);
                _status = Loc.T("机库相机或进气道模型不可用", "Editor camera or intake mesh unavailable");
                return;
            }

            int index = _view.Selected;
            if (_gizmo.Draw(camera, visual, _edit.Shape, ref index, _tools, Remember)) Preview();
            _view.Selected = index;
            _tools = GUILayout.Window(0x4A54, _tools, DrawTools, Loc.T("JetForge  ·  机库截面", "JetForge  ·  Hangar sections"),
                                      GUILayout.Width(300f));
            _tools.x = Mathf.Clamp(_tools.x, 0, Mathf.Max(0, Screen.width - _tools.width));
            _tools.y = Mathf.Clamp(_tools.y, 0, Mathf.Max(0, Screen.height - _tools.height));
        }

        private void DrawTools(int id)
        {
            IntakeProfile p = _edit.Shape;
            int n = p.Sections.Count;
            int i = _view.Selected;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !_gizmo.Dragging;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(36))) _view.Selected = (i + n - 1) % n;
            GUILayout.Label(string.Format(Loc.T("截面 {0} / {1}    轴向 {2:F3} m", "Section {0} / {1}    X {2:F3} m"),
                i + 1, n, p.Sections[i].X));
            if (GUILayout.Button(">", GUILayout.Width(36))) _view.Selected = (i + 1) % n;
            GUILayout.EndHorizontal();

            i = _view.Selected;
            IntakeSection s = p.Sections[i];
            _gizmo.Mode = (IntakeSectionGizmo.Tool)GUILayout.Toolbar((int)_gizmo.Mode, new[] {
                Loc.T("宽高", "Size"), Loc.T("位置", "Move"), Loc.T("倾角", "Tilt"), Loc.T("顶点", "Points") });
            GUILayout.Label(_gizmo.Hint(s), GUILayout.Height(40));
            if (_gizmo.Mode == IntakeSectionGizmo.Tool.Points && !s.HasPolygon &&
                GUILayout.Button(Loc.T("转为自由多边形", "Convert to polygon")))
            {
                Remember();
                s.Polygon = s.ToPolygon(16);
                Preview();
            }
            double width, height;
            s.RealExtent(out width, out height);
            GUILayout.Label(string.Format(Loc.T("宽高  {0:F3} × {1:F3} m    {2:F3} m²\n偏移  {3:F3} / {4:F3} m\n俯仰  {5:F1}°     偏航  {6:F1}°",
                "Size  {0:F3} × {1:F3} m    {2:F3} m²\nOffset  {3:F3} / {4:F3} m\nPitch  {5:F1}°     Yaw  {6:F1}°"),
                width, height, s.Area, s.OffsetZ, s.OffsetY, s.TiltPitchDeg, s.TiltYawDeg));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("圆", "Circle"))) Preset(s, SectionPreset.Circle);
            if (GUILayout.Button(Loc.T("圆角矩形", "Rounded"))) Preset(s, SectionPreset.RoundedRect);
            if (GUILayout.Button(Loc.T("梯形", "Trapezoid"))) Preset(s, SectionPreset.Trapezoid);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("复制", "Copy")))
            {
                CopySection(s);
                _note = Loc.T("已复制截面 ", "Copied section ") + (i + 1);
            }
            GUI.enabled = enabled && !_gizmo.Dragging && CanPaste;
            if (GUILayout.Button(Loc.T("粘贴截面", "Paste section"))) { Remember(); PasteSection(p, i, false); Preview(); }
            if (GUILayout.Button(Loc.T("只贴轮廓", "Paste outline"))) { Remember(); PasteSection(p, i, true); Preview(); }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && !_gizmo.Dragging;
            if (GUILayout.Button(Loc.T("复制并插入", "Duplicate")))
            {
                Remember();
                int at = p.DuplicateSection(i);
                if (at >= 0) { _view.Selected = at; Preview(); }
                else { UndoSection(); _note = SectionLimitMessage(); }
            }
            GUI.enabled = enabled && !_gizmo.Dragging && n > IntakeProfile.MinSections;
            if (GUILayout.Button(Loc.T("删除", "Delete")))
            {
                Remember();
                p.Sections.RemoveAt(i);
                _view.Selected = Math.Min(i, n - 2);
                Preview();
            }
            GUI.enabled = enabled && !_gizmo.Dragging && _history.Count > 0;
            if (GUILayout.Button(Loc.T("撤销", "Undo"))) UndoSection();
            GUILayout.EndHorizontal();
            GUI.enabled = enabled && !_gizmo.Dragging;
            GUILayout.Label(Loc.T("点轮廓选段 · Shift 微调 · Esc 取消", "Click ring · Shift fine · Esc cancel"));
            GUILayout.Label(_gizmo.Warning.Length > 0 ? _gizmo.Warning : _note, GUILayout.Height(24));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("应用并返回", "Apply and return"))) _leaveHangar = true;
            if (GUILayout.Button(Loc.T("取消", "Cancel"))) _leaveHangar = false;
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }

        private void Preset(IntakeSection s, SectionPreset preset)
        {
            Remember();
            s.ApplyPreset(preset);
            Preview();
        }
    }
}
