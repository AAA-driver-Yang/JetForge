using System;
using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    public partial class JetForgeDesignerWindow
    {
        private CompressorChart _map;
        private PerformanceSweep _sweep;
        private string _mapInstall;
        private PerformancePoint[] _reference, _operating;
        private bool _lowMap, _etaMap, _mapAb, _cachedAb;
        private double _mapAlt = 11000, _mapMach = .85, _cachedAlt, _cachedMach;
        private int _speedIndex = 10;
        private int _throttleIndex = PerformanceSweep.Steps;
        private static readonly Color ReferenceColor = new Color(.8f, .65f, 1f);
        private static readonly Color SurgeColor = new Color(1f, .48f, .39f);
        private static readonly Color ChokeColor = new Color(.99f, .76f, .27f);
        private static readonly Color WorkColor = new Color(.46f, .94f, .67f);

        private void LoadMap()
        {
            IntakeInstall install = _target != null ? _target.Install : null;
            string signature = install != null ? install.Signature : "";
            if (_sweep == null || signature != _mapInstall)
            {
                _sweep = new PerformanceSweep(_edit, install);
                _mapInstall = signature;
                _reference = _operating = null;
            }
            CompressorChart next = _sweep.Chart(_lowMap);
            if (next != null && next != _map)
            {
                double speed = _map != null ? _map.Lines[_speedIndex].Nc : 1;
                _speedIndex = next.Lines.IndexOf(next.LineFor(speed));
            }
            _map = next;
            if (_map == null) return;
            if (_reference == null || _mapAb != _cachedAb)
            {
                _reference = _sweep.Line(_edit.DesignAlt, _edit.DesignMach, _mapAb);
                _cachedAb = _mapAb;
                _operating = null;
            }
            if (_operating == null || _cachedAlt != _mapAlt || _cachedMach != _mapMach)
            {
                _operating = _edit.DesignAlt == _mapAlt && _edit.DesignMach == _mapMach
                    ? _reference : _sweep.Line(_mapAlt, _mapMach, _mapAb);
                _cachedAlt = _mapAlt;
                _cachedMach = _mapMach;
            }
        }

        private CompressorReading Reading(PerformancePoint sample)
        {
            return _lowMap ? sample.Low : sample.High;
        }

        private void DrawCompressorMap()
        {
            Section(Loc.T("压气机特性图", "Compressor map"));
            bool hasLow = _edit.Lpc.Stages > 0, hasHigh = _edit.Hpc.Stages > 0;
            if (!PreviewOk || !(hasLow || hasHigh))
            {
                Note(Loc.T("需要有效设计点和至少一级压气机。", "A valid design point and at least one compressor stage are required."));
                return;
            }
            bool low = hasLow && (!hasHigh || _lowMap);
            GUILayout.BeginHorizontal();
            if (hasLow && OptionButton(low, Loc.T("低压 LPC", "LPC"))) low = true;
            if (hasHigh && OptionButton(!low, Loc.T("高压 HPC", "HPC"))) low = false;
            GUILayout.Space(18f);
            if (OptionButton(!_etaMap, Loc.T("压比", "Pressure ratio"))) _etaMap = false;
            if (OptionButton(_etaMap, Loc.T("效率", "Efficiency"))) _etaMap = true;
            _lowMap = low;
            if (_edit.Afterburner != null && _edit.Afterburner.Enabled)
            {
                if (OptionButton(_mapAb, Loc.T("加力", "Afterburner"))) _mapAb = !_mapAb;
            }
            else _mapAb = false;
            if (GUILayout.Button(Loc.T("性能热力图", "Performance map"), _button))
                JetForgeHeatmapWindow.OpenMargins(_target, _edit, _lowMap, _throttleIndex, _mapAb, _mapAlt, _mapMach);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            float conditionWidth = Mathf.Max(70f, (_contentWidth - 264f) / 2);
            GUILayout.Label(Loc.T("高度", "Altitude"), _body, GUILayout.Width(62));
            float alt = GUILayout.HorizontalSlider((float)_mapAlt, 0, 40000, GUILayout.Width(conditionWidth));
            if (alt != (float)_mapAlt) _mapAlt = Math.Round(alt / 250) * 250;
            GUILayout.Label(_mapAlt.ToString("F0") + " m", _value, GUILayout.Width(76));
            GUILayout.Space(12);
            GUILayout.Label(Loc.T("马赫数", "Mach"), _body, GUILayout.Width(48));
            float mach = GUILayout.HorizontalSlider((float)_mapMach, 0, 5, GUILayout.Width(conditionWidth));
            if (mach != (float)_mapMach) _mapMach = Math.Round(mach * 100) / 100;
            GUILayout.Label(_mapMach.ToString("F2"), _value, GUILayout.Width(45));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("油门", "Throttle"), _body);
            _throttleIndex = Mathf.RoundToInt(GUILayout.HorizontalSlider(_throttleIndex, 0, PerformanceSweep.Steps, GUILayout.ExpandWidth(true)));
            GUILayout.Label(((double)_throttleIndex / PerformanceSweep.Steps).ToString("P0"), _value, GUILayout.Width(62));
            if (GUILayout.Button(Loc.T("海平面", "Sea level"), _button)) { _mapAlt = 0; _mapMach = 0; }
            if (GUILayout.Button(Loc.T("巡航", "Cruise"), _button)) { _mapAlt = 11000; _mapMach = .85; }
            if (GUILayout.Button(Loc.T("设计工况", "Design"), _button)) { _mapAlt = _edit.DesignAlt; _mapMach = _edit.DesignMach; }
            GUILayout.EndHorizontal();
            LoadMap();
            if (_map == null || _map.Lines.Count == 0)
            {
                Note(Loc.T("当前级组没有可用特性图。", "No map available for this compressor."));
                return;
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("换算转速线 Nc", "Speed line Nc"), _heading, GUILayout.Width(124));
            _speedIndex = Mathf.Clamp(_speedIndex, 0, _map.Lines.Count - 1);
            _speedIndex = Mathf.RoundToInt(GUILayout.HorizontalSlider(_speedIndex, 0, _map.Lines.Count - 1, GUILayout.ExpandWidth(true)));
            GUILayout.Label(_map.Lines[_speedIndex].Nc.ToString("P0"), _value, GUILayout.Width(64));
            GUILayout.EndHorizontal();
            string legend = Loc.T("<color=#ff7a64>喘振</color>    <color=#fdc246>堵塞</color>    <color=#75efab>当前工作线</color>    白框  设计点",
                "<color=#ff7a64>Surge</color>    <color=#fdc246>Choke</color>    <color=#75efab>Operating line</color>    White square  Design point");
            if (_reference != _operating)
                legend += string.Format(Loc.T("    <color=#cca6ff>对照线  {0:F0} m / Ma {1:F2}</color>", "    <color=#cca6ff>Reference  {0:F0} m / Mach {1:F2}</color>"), _edit.DesignAlt, _edit.DesignMach);
            GUILayout.Label(legend, _body);
            Rect box = GUILayoutUtility.GetRect(_contentWidth - 8, Mathf.Max(230, _bodyHeight - 284), GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) PlotMap(box);
            PerformancePoint selected = _operating[_throttleIndex];
            CompressorReading r = Reading(selected);
            if (selected.TwinAttempted)
            {
                string status = selected.TwinBalanced ? Loc.T("双轴平衡", "Balanced") : Loc.T("双轴估算，未满足全部约束", "Estimate, constraints not met");
                GUILayout.Label(string.Format("N1 {0:F1}%     N2 {1:F1}%     {2}", selected.N1, selected.N2, status), _body);
            }
            if (r.Valid)
            {
                MapPoint op = r.Point;
                string eta = r.OnMap ? op.Eta.ToString("P1") : Loc.T("图外", "Off map");
                GUILayout.Label(string.Format(Loc.T("Nc {0:P1}     Wc {1:F2} kg/s     压比 {2:F2}     图示效率 {3}", "Nc {0:P1}     Wc {1:F2} kg/s     Pressure ratio {2:F2}     Map efficiency {3}"), op.Nc, op.Wc, op.Pr, eta), _body);
                GUILayout.Label(string.Format(Loc.T("喘振裕度 {0:F1}%     堵塞裕度 {1:F1}%", "Surge margin {0:F1}%     Choke margin {1:F1}%"), r.Surge, r.Choke), _body);
            }
            else if ((r.Flags & (CompressorChart.ChartFlags.NcAboveMap | CompressorChart.ChartFlags.NcBelowMap)) != 0)
                Note(Loc.T("换算转速超出图谱范围。请调整油门或飞行工况。", "Corrected speed is outside the map. Adjust throttle or flight conditions."));
            else Note(Loc.T("当前油门下工作点不可用。请调整油门或飞行工况。", "No point available at this throttle. Change the throttle or flight conditions."));
            if (_map.IsCentrifugal)
                Note(string.Format(Loc.T("离心级   ·   设计压比 {0:F2}   ·   首级轮缘速度 {1:F0} m/s   ·   合成边界仅供参考。",
                    "Centrifugal   ·   Design PR {0:F2}   ·   First rim {1:F0} m/s   ·   Synthetic limits."), _map.DesignPr, _map.DesignTipSpeed));
            else Note(Loc.T("工作线从慢车扫至全油门。压比取自循环计算，效率按 Nc 和 Wc 查图。合成图仅供趋势比较。", "Idle to full throttle. Pressure ratio comes from the cycle and efficiency from Nc and Wc. Synthetic maps show trends only."));
        }

        private static void Segment(Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 d = b - a;
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - thickness / 2, d.magnitude + 1, thickness), color);
            GUI.matrix = matrix;
        }

        private void PlotMap(Rect box)
        {
            Fill(box, Rail);
            Rect plot = new Rect(box.x + 60, box.y + 30, box.width - 91, box.height - 78);
            double xmax = 0, ymax = 0, ymin = 1;
            var lines = _map.Lines;
            foreach (SpeedLine line in lines)
                foreach (MapPoint p in line.Points)
                {
                    xmax = Math.Max(xmax, p.Wc);
                    ymax = Math.Max(ymax, _etaMap ? p.Eta : p.Pr);
                    ymin = Math.Min(ymin, _etaMap ? p.Eta : p.Pr);
                }
            void Include(PerformancePoint[] samples)
            {
                foreach (PerformancePoint sample in samples)
                {
                    var r = Reading(sample);
                    if (!r.Valid || (_etaMap && !r.OnMap)) continue;
                    xmax = Math.Max(xmax, r.Point.Wc);
                    ymax = Math.Max(ymax, _etaMap ? r.Point.Eta : r.Point.Pr);
                    ymin = Math.Min(ymin, _etaMap ? r.Point.Eta : r.Point.Pr);
                }
            }
            Include(_operating);
            if (_reference != _operating) Include(_reference);
            xmax *= 1.06;
            double xmin = Math.Min(lines[0].Surge.Wc, _map.DesignWc * _map.NcMin * .75) * .85;
            double pad = Math.Max(.001, (ymax - ymin) * .08);
            ymax += pad;
            ymin -= pad;
            Vector2 XY(MapPoint p) => new Vector2(plot.x + (float)((p.Wc - xmin) / (xmax - xmin)) * plot.width,
                plot.yMax - (float)(((_etaMap ? p.Eta : p.Pr) - ymin) / (ymax - ymin)) * plot.height);
            Color grid = new Color(.22f,.29f,.36f);
            GUI.Label(new Rect(box.x+8, box.y+2, 240, 22), _etaMap ? Loc.T("效率", "Efficiency") : Loc.T("压比", "Pressure ratio"), _body);
            GUI.Label(new Rect(plot.center.x-85, box.yMax-25, 230, 22), Loc.T("换算流量 Wc (kg/s)", "Corrected flow Wc (kg/s)"), _body);
            for (int k=0; k<=5; k++)
            {
                float t=k/5f;
                float y=plot.yMax-t*plot.height, x=plot.x+t*plot.width;
                Fill(new Rect(plot.x,y,plot.width,1),grid);
                Fill(new Rect(x,plot.y,1,plot.height),grid);
                GUI.Label(new Rect(box.x,y-10,55,20),(ymin+t*(ymax-ymin)).ToString(_etaMap?"P1":"F2"),_value);
                GUI.Label(new Rect(x-16,plot.yMax+1,60,21),(xmin+t*(xmax-xmin)).ToString("F1"),_note);
            }
            float best=16*16;
            MapPoint hover=default(MapPoint);
            Vector2 mouse=Event.current.mousePosition;
            for(int i=0;i<lines.Count;i++)
            {
                SpeedLine line=lines[i];
                for(int j=0;j<line.Points.Count;j++)
                {
                    MapPoint p=line.Points[j];
                    Vector2 v=XY(p);
                    if(j>0) Segment(XY(line.Points[j-1]),v,i == _speedIndex ? Accent : new Color(.39f,.56f,.71f),i == _speedIndex ? 2.5f : 1.5f);
                    float dist=(v-mouse).sqrMagnitude;
                    if(dist<best){ best=dist; hover=p; }
                }
                if(i>0)
                {
                    Segment(XY(lines[i-1].Surge),XY(line.Surge),SurgeColor,2);
                    Segment(XY(lines[i-1].Choke),XY(line.Choke),ChokeColor,2);
                }
            }
            string prefix = "";
            void PlotLine(PerformancePoint[] samples, Color color, bool current)
            {
                Vector2 previous = default(Vector2);
                bool connect = false;
                for (int i = 0; i < samples.Length; i++)
                {
                    var r = Reading(samples[i]);
                    if (!r.Valid || (_etaMap && !r.OnMap)) { connect = false; continue; }
                    Vector2 dot = XY(r.Point);
                    if (connect) Segment(previous, dot, color, current ? 2.5f : 2f);
                    previous = dot;
                    connect = true;
                    float radius = i == _throttleIndex ? (current ? 5 : 4) : 2;
                    Fill(new Rect(dot.x-radius, dot.y-radius, 2*radius, 2*radius), color);
                    float dist = (dot-mouse).sqrMagnitude;
                    if (dist <= best)
                    {
                        hover = r.Point;
                        best = dist;
                        prefix = (current ? Loc.T("油门", "Throttle") : Loc.T("对照油门", "Reference throttle"))
                            + " " + ((double)i / PerformanceSweep.Steps).ToString("P0") + "\n";
                    }
                }
            }
            if (_reference != _operating) PlotLine(_reference, ReferenceColor, false);
            PlotLine(_operating, WorkColor, true);
            Vector2 dp=XY(new MapPoint(1,_map.DesignWc,_map.DesignPr,_map.DesignEta));
            foreach(int sign in new[]{-1,1})
            {
                Fill(new Rect(dp.x-7,dp.y+7*sign,15,1),Color.white);
                Fill(new Rect(dp.x+7*sign,dp.y-7,1,15),Color.white);
            }
            if(hover.Wc>0 && plot.Contains(mouse))
            {
                Vector2 v=XY(hover);
                Fill(new Rect(v.x-3,v.y-3,6,6),Color.white);
                GUI.Label(box,new GUIContent("",prefix + string.Format("Nc {0:P1}    Wc {1:F2} kg/s    PR {2:F2}    η {3}",hover.Nc,hover.Wc,hover.Pr,double.IsNaN(hover.Eta) ? "—" : hover.Eta.ToString("P1"))),GUIStyle.none);
            }
        }
    }
}
