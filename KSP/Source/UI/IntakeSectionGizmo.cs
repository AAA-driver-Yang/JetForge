using System;
using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    // Project the part-local rings onto the editor camera. The inverse mapping
    // uses that same visual transform, including mirrored model hierarchies.
    internal sealed class IntakeSectionGizmo
    {
        internal enum Tool { Size, Move, Tilt, Points }
        private enum Kind { Center, Width, Height, Axial, Lateral, Vertical, Pitch, Yaw, Vertex }
        private struct Handle
        {
            internal Kind Kind;
            internal Vector3 Local;
            internal Vector2 Pixel;
            internal int Index;
            internal double Arm;
            internal Color Tint;
        }

        private static readonly Color Mint = new Color(0.25f, 1f, 0.82f);
        private static readonly Color Amber = new Color(1f, 0.73f, 0.22f);
        private static readonly Color Blue = new Color(0.3f, 0.76f, 1f);
        private static readonly Color Ghost = new Color(0.78f, 0.91f, 1f, 0.52f);
        private readonly List<Handle> _handles = new List<Handle>();
        private Vector3[][] _rings;
        private Camera _camera;
        private Transform _visual;
        private int _control;
        private Handle _drag;
        private IntakeSection _start;
        private Vector2 _last;
        private Vector3 _total;

        internal Tool Mode;
        internal string Warning = "";
        internal bool Dragging { get { return _start != null; } }
        internal void Invalidate() { _rings = null; }

        internal string Hint(IntakeSection s)
        {
            switch (Mode)
            {
                case Tool.Move: return Loc.T("拖中心平移，橙色沿轴，绿色左右，蓝色上下。", "Drag centre to offset. Gold moves along duct, green across, blue up.");
                case Tool.Tilt: return Loc.T("沿气道拖动边点，蓝色改俯仰，绿色改偏航。", "Drag along duct. Blue changes pitch, green changes yaw.");
                case Tool.Points: return s.HasPolygon ? Loc.T("拖动橙色顶点。斜看截面可对照机身。", "Drag gold vertices. Orbit for a clearer view.") :
                    Loc.T("转成多边形后可逐点拖动。", "Convert to edit individual vertices.");
                default: return Loc.T("绿点改宽，蓝点改高，拖中心平移。", "Green sets width, blue height. Drag centre to offset.");
            }
        }

        internal void Release()
        {
            if (_control != 0 && Event.current != null && GUIUtility.hotControl == _control) GUIUtility.hotControl = 0;
            _control = 0;
            _start = null;
            _camera = null;
            _visual = null;
            Warning = "";
        }

        internal bool Draw(Camera camera, Transform visual, IntakeProfile p, ref int selected, Rect panel, Action remember)
        {
            int id = GUIUtility.GetControlID(0x4A55, FocusType.Passive);
            var e = Event.current;
            _camera = camera;
            _visual = visual;
            if (Dragging)
            {
                if ((e.rawType == EventType.MouseUp && e.button == 0) || e.type == EventType.Ignore ||
                    GUIUtility.hotControl != _control || (e.type == EventType.Repaint && !Input.GetMouseButton(0)))
                {
                    Release();
                    if (e.type == EventType.MouseUp) e.Use();
                    return false;
                }
                if (e.type == EventType.MouseDrag && e.button == 0)
                {
                    bool changed = Drag(p, selected, e.mousePosition, e.shift);
                    e.Use();
                    return changed;
                }
            }

            bool paint = e.type == EventType.Repaint;
            bool pick = e.type == EventType.MouseDown && e.button == 0 && GUIUtility.hotControl == 0;
            if (!paint && !pick) return false;
            bool overPanel = panel.Contains(e.mousePosition);
            if (pick && overPanel) return false;
            float mid = JetForgeMeshBuilder.ProfileMid(p);
            if (_rings == null)
            {
                double[] angles = JetForgeMeshBuilder.LoftAngles(p.Sections);
                _rings = new Vector3[p.Sections.Count][];
                for (int i = 0; i < p.Sections.Count; i++)
                {
                    Vector3[] ring = JetForgeMeshBuilder.RingPoints(p.Sections[i], false, angles);
                    for (int j = 0; j < ring.Length; j++) ring[j].y = mid - ring[j].y;
                    _rings[i] = ring;
                }
            }

            int hit = -1;
            float near = 7f * 7f;
            for (int i = 0; i < _rings.Length; i++)
            {
                Vector3[] ring = _rings[i];
                Vector2 a, b;
                bool visible = Project(ring[ring.Length - 1], out a);
                for (int j = 0; j < ring.Length; j++)
                {
                    bool next = Project(ring[j], out b);
                    if (visible && next)
                    {
                        if (paint)
                        {
                            if (i == selected) Line(a, b, new Color(0f, 0.08f, 0.1f, 0.78f), 4.5f);
                            Line(a, b, i == selected ? Mint : Ghost, i == selected ? 2.5f : 1.5f);
                        }
                        Vector2 ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(e.mousePosition - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
                        float d = (e.mousePosition - a - t * ab).sqrMagnitude;
                        if (d < near) { near = d; hit = i; }
                    }
                    a = b;
                    visible = next;
                }
            }
            IntakeSection s = p.Sections[selected];
            Vector3 origin = JetForgeMeshBuilder.SectionPointLocal(s, 0, 0, mid);
            Handles(s, origin, mid);
            int hover = -1;
            near = 10f * 10f;
            for (int i = 0; i < _handles.Count; i++)
            {
                float d = (e.mousePosition - _handles[i].Pixel).sqrMagnitude;
                if (!overPanel && d < near) { near = d; hover = i; }
            }
            if (paint)
            {
                Vector2 center;
                bool show = Project(origin, out center);
                if (show && Mode == Tool.Move)
                    foreach (Handle h in _handles) Line(center, h.Pixel, h.Tint, 2);
                foreach (Handle h in _handles)
                {
                    bool active = Dragging ? _drag.Kind == h.Kind && _drag.Index == h.Index :
                        hover >= 0 && _handles[hover].Pixel == h.Pixel;
                    Dot(h.Pixel, active ? Color.white : h.Tint, active ? 13 : 9);
                }
                if (!overPanel && !Dragging && hover < 0 && hit >= 0)
                    GUI.Box(new Rect(e.mousePosition.x + 16, e.mousePosition.y + 12, 52, 24), "#" + (hit + 1));
            }
            if (pick && hover >= 0)
            {
                remember();
                _drag = _handles[hover];
                _last = e.mousePosition;
                _total = Vector3.zero;
                _start = s.Clone();
                GUIUtility.hotControl = _control = id;
                e.Use();
            }
            else if (pick && hit >= 0)
            {
                selected = hit;
                Warning = "";
                e.Use();
            }
            return false;
        }

        private bool Project(Vector3 local, out Vector2 pixel)
        {
            Vector3 screen = _camera.WorldToScreenPoint(_visual.TransformPoint(local));
            pixel = new Vector2(screen.x, Screen.height - screen.y);
            return screen.z > _camera.nearClipPlane;
        }

        private void Add(Kind kind, Vector3 local, Color color, int index = 0, double arm = 0)
        {
            Vector2 pixel;
            if (Project(local, out pixel))
                _handles.Add(new Handle { Kind = kind, Pixel = pixel, Local = local, Tint = color, Index = index, Arm = arm });
        }

        private void Handles(IntakeSection s, Vector3 center, float mid)
        {
            _handles.Clear();
            if (Mode == Tool.Move || Mode == Tool.Size) Add(Kind.Center, center, Amber);
            if (Mode == Tool.Move)
            {
                // Stable on-screen reach even when the part is very small.
                Vector3 screen = _camera.WorldToScreenPoint(_visual.TransformPoint(center));
                float reach = Vector3.Distance(_camera.ScreenToWorldPoint(screen),
                    _camera.ScreenToWorldPoint(screen + Vector3.right * 64));
                Add(Kind.Axial, center + Vector3.down * reach, Amber);
                Add(Kind.Lateral, center + Vector3.right * reach, Mint);
                Add(Kind.Vertical, center + Vector3.forward * reach, Blue);
            }
            else if (Mode == Tool.Points)
            {
                if (!s.HasPolygon) return;
                for (int i = 0; i < s.Polygon.Count; i++)
                {
                    SectionPoint v = s.Polygon[i];
                    Add(Kind.Vertex, JetForgeMeshBuilder.SectionPointLocal(s, v.U * s.Width / 2, v.W * s.Height / 2, mid), Amber, i);
                }
            }
            else
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    EdgeHandle(s, mid, sign, true);
                    EdgeHandle(s, mid, sign, false);
                }
            }
        }

        // Intersect a polygon with each handle axis. The actual wall can be
        // well inside the normalisation box (e.g. a biconvex lens).
        private void EdgeHandle(IntakeSection s, float mid, int sign, bool horizontal)
        {
            double u = horizontal ? sign : 0, w = horizontal ? 0 : sign;
            if (s.HasPolygon)
            {
                double best = 0;
                for (int i = 0; i < s.Polygon.Count; i++)
                {
                    SectionPoint a = s.Polygon[i], b = s.Polygon[(i + 1) % s.Polygon.Count];
                    double from = horizontal ? a.W : a.U, to = horizontal ? b.W : b.U;
                    if ((from > 0) == (to > 0)) continue;
                    double t = -from / (to - from);
                    double extent = horizontal ? a.U + t * (b.U - a.U) : a.W + t * (b.W - a.W);
                    if (sign * extent > best) best = sign * extent;
                }
                if (best > 1e-3) { u *= best; w *= best; }
            }
            double arm = horizontal ? u : w;
            if (Math.Abs(arm) < 1e-3) return;
            Kind kind = horizontal ? (Mode == Tool.Size ? Kind.Width : Kind.Yaw)
                                   : (Mode == Tool.Size ? Kind.Height : Kind.Pitch);
            Add(kind, JetForgeMeshBuilder.SectionPointLocal(s, u * s.Width / 2, w * s.Height / 2, mid),
                horizontal ? Mint : Blue, sign, arm);
        }

        // Resolve a pointer ray in mesh coordinates. For a scalar handle use
        // the closest point on its axis, for a free handle intersect the actual
        // section plane. Reject near-parallel views instead of jumping in depth.
        private bool At(Vector2 pixel, out Vector3 local)
        {
            Ray r = _camera.ScreenPointToRay(new Vector3(pixel.x, Screen.height - pixel.y, 0));
            Vector3 d = _visual.InverseTransformVector(r.direction).normalized;
            Vector3 o = _visual.InverseTransformPoint(r.origin) - _drag.Local;
            Vector3 u = new Vector3(1, -(float)_start.AxialShift(1, 0), 0);
            Vector3 w = new Vector3(0, -(float)_start.AxialShift(0, 1), 1);
            Vector3 axis;
            local = Vector3.zero;
            switch (_drag.Kind)
            {
                case Kind.Center:
                case Kind.Vertex:
                    Vector3 normal = _drag.Kind == Kind.Center ? Vector3.up : Vector3.Cross(w, u).normalized;
                    float denom = Vector3.Dot(normal, d);
                    if (Mathf.Abs(denom) < 0.12f) return false;
                    local = o - d * (Vector3.Dot(normal, o) / denom);
                    return true;
                case Kind.Width: axis = u.normalized; break;
                case Kind.Height: axis = w.normalized; break;
                case Kind.Vertical: axis = Vector3.forward; break;
                case Kind.Lateral: axis = Vector3.right; break;
                default: axis = Vector3.down; break;
            }
            Vector3 projected = axis - d * Vector3.Dot(d, axis);
            if (projected.sqrMagnitude < 0.015f) return false;
            local = axis * (Vector3.Dot(projected, o) / projected.sqrMagnitude);
            return true;
        }

        private bool Drag(IntakeProfile p, int index, Vector2 mouse, bool fine)
        {
            Vector3 a, b;
            bool ok = At(_last, out a);
            _last = mouse;
            if (!ok || !At(mouse, out b))
            {
                Warning = Loc.T("请转动视角后再拖动", "Orbit for a clearer drag angle");
                return false;
            }
            _total += (b - a) * (fine ? 0.2f : 1f);
            var s = _start.Clone();
            switch (_drag.Kind)
            {
                case Kind.Width:
                case Kind.Height:
                    if (_drag.Kind == Kind.Width) s.Width = Math.Max(0.02, s.Width + 2 * _total.x / _drag.Arm);
                    else s.Height = Math.Max(0.02, s.Height + 2 * _total.z / _drag.Arm);
                    if (!s.HasPolygon && s.Shape == IntakeSectionShape.Circle) s.Shape = IntakeSectionShape.Ellipse;
                    break;
                case Kind.Axial:
                    s.X = p.MovedStation(index, s.X, -_total.y);
                    break;
                case Kind.Pitch:
                    s.TiltPitchDeg = Tilt(s.TiltPitchDeg, -2 * _total.y / _drag.Arm / s.Height);
                    break;
                case Kind.Yaw:
                    s.TiltYawDeg = Tilt(s.TiltYawDeg, -2 * _total.y / _drag.Arm / s.Width);
                    break;
                case Kind.Vertex:
                    SectionPoint v = s.Polygon[_drag.Index];
                    v.U += 2 * _total.x / s.Width;
                    v.W += 2 * _total.z / s.Height;
                    if (!s.SimpleOutline())
                    {
                        Warning = Loc.T("顶点重合或轮廓交叉", "Collapsed or crossing edges");
                        return false;
                    }
                    break;
                default:
                    s.OffsetZ += _total.x;
                    s.OffsetY += _total.z;
                    break;
            }
            Warning = "";
            IntakeSection old = p.Sections[index];
            p.Sections[index] = s;
            string why;
            if (p.Validate(out why)) return true;
            p.Sections[index] = old;
            Warning = why;
            return false;
        }

        private static double Tilt(double degrees, double delta)
        {
            return IntakeSection.ClampTilt(Math.Atan(Math.Tan(degrees * Math.PI / 180) + delta) * 180 / Math.PI);
        }

        private static void Line(Vector2 a, Vector2 b, Color tint, float width)
        {
            Vector2 v = b - a;
            if (v.sqrMagnitude < 0.01f) return;
            Matrix4x4 m = GUI.matrix;
            Color old = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg, a);
            GUI.color = tint;
            GUI.DrawTexture(new Rect(a.x, a.y - width / 2, v.magnitude, width), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.matrix = m;
        }

        private static void Dot(Vector2 p, Color tint, float width)
        {
            Color old = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(p.x - width / 2 - 2, p.y - width / 2 - 2, width + 4, width + 4), Texture2D.whiteTexture);
            GUI.color = tint;
            GUI.DrawTexture(new Rect(p.x - width / 2, p.y - width / 2, width, width), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
