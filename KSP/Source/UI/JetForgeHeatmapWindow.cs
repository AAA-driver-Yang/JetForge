using System;
using UnityEngine;
using JetForge.Core;
using JetForge.KSP;

namespace JetForge.UI
{
    /// <summary>
    /// 按草稿和进气道快照分帧采样，切换指标时只重绘贴图。
    /// 每个采样点均使用 OffDesign.Solve，悬停显示该点的计算值。
    /// </summary>
    public class JetForgeHeatmapWindow : MonoBehaviour
    {
        private static JetForgeHeatmapWindow _instance;

        // 72×56 是折中：再密一格就 2 px 宽，再疏看不出"推力包线"的形状。
        private const int Nx = 72;
        private const int Ny = 56;

        private const int BudgetPerFrame = 400;

        private Rect _rect = new Rect(250f, 80f, 780f, 640f);
        private bool _visible;
        private bool _hasAfterburner;

        private double _throttle = 1;
        private bool _ab;
        private double _altMax = 25000.0;
        private double _machMax = 2.5;

        private PerformanceSweep _sweep;
        private PerformancePoint[] _samples;
        private PerformanceMetric _metric;
        private bool _low;
        private Texture2D _tex;
        private int _done;
        private bool _reportedError;
        private double _lo, _hi;
        private string _note = "";
        private string _stats = "";
        private bool IsMargin => _metric == PerformanceMetric.SurgeMargin || _metric == PerformanceMetric.ChokeMargin;

        public static void OpenMargins(ModuleJetForgeEngine target, EngineDesignData design,
            bool low, int step, bool ab, double altitude, double mach)
        {
            if (design == null) return;
            Open(target, design);
            _instance._low = low;
            _instance._metric = PerformanceMetric.SurgeMargin;
            _instance._throttle = (double)step / PerformanceSweep.Steps;
            _instance._ab = ab;
            _instance._altMax = Math.Max(_instance._altMax, altitude);
            _instance._machMax = Math.Max(_instance._machMax, mach);
        }

        public static void Open(ModuleJetForgeEngine target, EngineDesignData design)
        {
            if (design == null) return;
            if (_instance == null)
            {
                GameObject go = new GameObject("JetForgeHeatmap");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<JetForgeHeatmapWindow>();
            }
            _instance.Bind(target, design);
        }

        private void Awake() { _instance = this; }

        private void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
        }

        public void Bind(ModuleJetForgeEngine target, EngineDesignData design)
        {
            _hasAfterburner = design != null && design.Afterburner != null && design.Afterburner.Enabled;
            _sweep = design != null ? new PerformanceSweep(design, target != null ? target.Install : null) : null;
            _visible = _sweep != null;
            _metric = PerformanceMetric.Thrust;
            _low = _visible && _sweep.Chart(false) == null;
            _ab = _hasAfterburner;
            Invalidate();
        }

        private void Invalidate()
        {
            _done = 0;
            _reportedError = false;
            _stats = _note = "";
        }

        private void Update()
        {
            if (!_visible || _sweep == null || _done >= Nx * Ny) return;
            if (_samples == null) _samples = new PerformancePoint[Nx * Ny];
            float deadline = Time.realtimeSinceStartup + .012f;
            int end = Math.Min(_done + BudgetPerFrame, Nx * Ny);
            while (_done < end)
            {
                int k = _done++;
                try { _samples[k] = _sweep.At(Altitude(k), Mach(k), _throttle, _ab); }
                catch (Exception ex)
                {
                    _samples[k] = default(PerformancePoint);
                    if (!_reportedError)
                    {
                        Debug.LogWarning("[JetForge] Heatmap sample " + k + ": " + ex.Message);
                        _reportedError = true;
                    }
                }
                if (Time.realtimeSinceStartup >= deadline) break;
            }
            if (_done == Nx * Ny) Finish();
        }

        private double Altitude(int k) => (double)(k / Nx) / (Ny - 1) * _altMax;
        private double Mach(int k) => (double)(k % Nx) / (Nx - 1) * _machMax;
        private double Value(int k) => _samples[k].Value(_metric, _low);

        private string FormatValue(double v)
        {
            if (double.IsNaN(v)) return "—";
            if (_metric == PerformanceMetric.Thrust) return v.ToString("F2") + " kN";
            if (_metric == PerformanceMetric.PressureRatio) return v.ToString("F2");
            return v.ToString("F1") + "%";
        }

        private Color32 Shade(double value)
        {
            if (double.IsNaN(value)) return new Color32(53, 61, 71, 255);
            if (!IsMargin) return Heat(_hi > _lo ? (value - _lo) / (_hi - _lo) : .5);
            // Keep zero at yellow even when the range spans just one side of the boundary.
            return Color.Lerp(new Color(1f, .84f, .29f),
                value < 0 ? new Color(.92f, .17f, .12f) : new Color(.04f, .65f, .5f),
                (float)(Math.Abs(value) / Math.Max(.01, value < 0 ? -_lo : _hi)));
        }

        private void Finish()
        {
            _lo = double.MaxValue;
            _hi = double.MinValue;
            int valid = 0, best = -1, worst = -1;
            _note = _stats = "";
            for (int k = 0; k < Nx * Ny; k++)
            {
                double v = Value(k);
                if (double.IsNaN(v)) continue;
                valid++;
                if (v < _lo) { _lo = v; worst = k; }
                if (v > _hi) { _hi = v; best = k; }
            }
            if (valid == 0)
            {
                _note = Loc.T("当前图层无有效数据。请调整油门、飞行范围或指标。", "No data for this layer. Adjust throttle, flight range or metric.");
                return;
            }
            if (_tex == null)
            {
                _tex = new Texture2D(Nx, Ny, TextureFormat.RGBA32, false);
                _tex.filterMode = FilterMode.Point;
                _tex.wrapMode = TextureWrapMode.Clamp;
            }
            for (int k = 0; k < Nx * Ny; k++)
                _tex.SetPixel(k % Nx, k / Nx, Shade(Value(k)));
            _tex.Apply();
            int key = IsMargin ? worst : best;
            _stats = (IsMargin ? Loc.T("最小裕度", "Minimum margin") : Loc.T("最大值", "Maximum")) +
                string.Format(Loc.T("  {0}    ·    高度 {1:F1} km    ·    马赫数 {2:F2}    ·    有效点 {3}/{4}",
                    "  {0}    ·    Altitude {1:F1} km    ·    Mach {2:F2}    ·    Valid {3}/{4}"),
                    FormatValue(Value(key)), Altitude(key) / 1000, Mach(key), valid, Nx * Ny);
        }

        private static string Caption(PerformanceMetric metric)
        {
            switch (metric)
            {
                case PerformanceMetric.Thrust: return Loc.T("净推力", "Net thrust");
                case PerformanceMetric.PressureRatio: return Loc.T("压比", "Pressure ratio");
                case PerformanceMetric.Efficiency: return Loc.T("图示效率", "Map efficiency");
                case PerformanceMetric.SurgeMargin: return Loc.T("喘振裕度", "Surge margin");
                default: return Loc.T("堵塞裕度", "Choke margin");
            }
        }

        private static bool Choice(string text, bool active)
        {
            Color old = GUI.backgroundColor;
            if (active) GUI.backgroundColor = new Color(.25f, .83f, 1f);
            bool clicked = GUILayout.Button(text);
            GUI.backgroundColor = old;
            return clicked && !active;
        }

        private void DrawLayers()
        {
            PerformanceMetric previous = _metric;
            bool low = _low;
            GUILayout.BeginHorizontal();
            for (int i = 0; i <= (int)PerformanceMetric.ChokeMargin; i++)
            {
                var layer = (PerformanceMetric)i;
                if (Choice(Caption(layer), layer == _metric)) _metric = layer;
            }
            GUILayout.Space(12);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && _metric != PerformanceMetric.Thrust;
            if (_sweep.Chart(true) != null && Choice("LPC", _low)) _low = true;
            if (_sweep.Chart(false) != null && Choice("HPC", !_low)) _low = false;
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (_done == Nx * Ny && (previous != _metric || low != _low)) Finish();
        }

        private void OnGUI()
        {
            if (!_visible || _sweep == null) return;
            // 只在编辑器里开：这是设计工具，飞行中拿它没有意义。
            if (!HighLogic.LoadedSceneIsEditor) { _visible = false; return; }

            GUI.skin = HighLogic.Skin;
            _rect.width = Mathf.Min(780f, Screen.width - 12f);
            _rect.height = Mathf.Min(640f, Screen.height - 12f);
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
            _rect = GUILayout.Window(0x4A47, _rect, DrawWindow, Loc.T("JetForge · 性能热力图", "JetForge - Performance map"));
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("油门", "Throttle"), GUILayout.Width(82f));
            float t = GUILayout.HorizontalSlider((float)_throttle, 0f, 1f, GUILayout.ExpandWidth(true));
            double throttle = Math.Round(t * 100) / 100;
            if (throttle != _throttle) { _throttle = throttle; Invalidate(); }
            GUILayout.Label(string.Format("{0:P0}", _throttle), GUILayout.Width(62f));
            if (_hasAfterburner)
            {
                bool ab = GUILayout.Toggle(_ab, Loc.T("加力", "Afterburner"), GUILayout.Width(132f));
                if (ab != _ab) { _ab = ab; Invalidate(); }
            }
            if (GUILayout.Button(Loc.T("关闭", "Close"), GUILayout.Width(80f))) _visible = false;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("高度上限", "Max altitude"), GUILayout.Width(110f));
            float alt = GUILayout.HorizontalSlider((float)_altMax, 5000f, 40000f, GUILayout.ExpandWidth(true));
            double altitude = Math.Round(alt / 100) * 100;
            if (alt != (float)_altMax && altitude != _altMax) { _altMax = altitude; Invalidate(); }
            GUILayout.Label(string.Format("{0:F1} km", _altMax / 1000.0), GUILayout.Width(76f));
            GUILayout.Label(Loc.T("马赫数上限", "Max Mach"), GUILayout.Width(96f));
            float mach = GUILayout.HorizontalSlider((float)_machMax, 0.8f, 5f, GUILayout.ExpandWidth(true));
            double maxMach = Math.Round(mach * 100) / 100;
            if (maxMach != _machMax) { _machMax = maxMach; Invalidate(); }
            GUILayout.Label(_machMax.ToString("F2"), GUILayout.Width(54f));
            GUILayout.EndHorizontal();

            DrawLayers();
            if (_done < Nx * Ny)
                GUILayout.Label(string.Format(Loc.T("正在计算工况　{0}/{1}", "Computing conditions  {0}/{1}"), _done, Nx * Ny));
            else if (!string.IsNullOrEmpty(_note)) GUILayout.Label(_note);
            else
            {
                GUILayout.Label(_stats);
                DrawMap();
                GUILayout.BeginHorizontal();
                GUILayout.Label(FormatValue(_lo), GUILayout.Width(102));
                Rect bar = GUILayoutUtility.GetRect(90, 14, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                {
                    Color old = GUI.color;
                    for (int i = 0; i < 80; i++)
                    {
                        GUI.color = Shade(_lo + (_hi - _lo) * i / 79);
                        GUI.DrawTexture(new Rect(bar.x + i * bar.width / 80, bar.y + 4, bar.width / 80 + 1, bar.height), Texture2D.whiteTexture);
                    }
                    GUI.color = old;
                }
                GUILayout.Label(FormatValue(_hi), GUILayout.Width(102));
                GUILayout.Label(IsMargin ? Loc.T("黄为零，灰为缺测", "Yellow at zero, grey if missing") : Loc.T("灰色为缺测", "Grey if missing"));
                GUILayout.EndHorizontal();
            }
            GUI.DragWindow(new Rect(0f, 0f, _rect.width, 22f));
        }

        /// <summary>把贴图画在给定的矩形里，下面再铺一串刻度。</summary>
        private void DrawMap()
        {
            const float padL = 64f, padB = 30f;
            Rect area = GUILayoutUtility.GetRect(200f, Mathf.Max(120f, _rect.height - 198f), GUILayout.ExpandWidth(true));
            Rect map = new Rect(area.x + padL, area.y, area.width - padL - 22f, area.height - padB);
            if (_tex != null) GUI.DrawTexture(map, _tex);

            // 边框：贴图与背景同色时会分不清边界
            GUI.color = new Color(1f, 1f, 1f, 0.25f);
            GUI.DrawTexture(new Rect(map.x, map.y, map.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(map.x, map.yMax, map.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(map.x, map.y, 1f, map.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(map.xMax, map.y, 1f, map.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // 纵轴：高度（底 = 0，顶 = 上限）
            for (int i = 0; i <= 5; i++)
            {
                float frac = i / 5f;
                float y = map.yMax - frac * map.height;
                GUI.Label(new Rect(area.x, y - (i == 0 ? 18f : 8f), padL - 6f, 18f),
                    string.Format("{0:F1} km", frac * _altMax / 1000.0));
            }
            GUI.Label(new Rect(area.x, map.yMax + 6, padL, 20), Loc.T("马赫数", "Mach"));
            // 横轴：马赫
            for (int j = 0; j <= 5; j++)
            {
                float frac = j / 5f;
                float x = map.x + frac * map.width - 12f;
                GUI.Label(new Rect(x, map.yMax + 6f, 44f, 18f),
                    string.Format("{0:F2}", frac * _machMax));
            }

            // 悬停：把鼠标位置换算成格点，读数直接给"该格"的真实解算值。
            // 不做双线性插值——图上每一格都是一个真解，插出来的数反而会骗人。
            Event e = Event.current;
            if (e != null && map.Contains(e.mousePosition) && _samples != null)
            {
                int j = Mathf.Clamp((int)((e.mousePosition.x - map.x) / map.width * Nx), 0, Nx - 1);
                int i = Mathf.Clamp((int)((map.yMax - e.mousePosition.y) / map.height * Ny), 0, Ny - 1);
                int k = i * Nx + j;

                // 十字准线：不描一下，玩家不知道自己读的是哪一格
                float cx = map.x + (j + 0.5f) / Nx * map.width;
                float cy = map.yMax - (i + 0.5f) / Ny * map.height;
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
                GUI.DrawTexture(new Rect(cx, map.y, 1f, map.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(map.x, cy, map.width, 1f), Texture2D.whiteTexture);
                GUI.color = Color.white;

                var r = _low ? _samples[k].Low : _samples[k].High;
                string text = Caption(_metric) + "   " + FormatValue(Value(k)) +
                    string.Format("\\n{0:F2} km   /   Ma {1:F3}", Altitude(k) / 1000, Mach(k));
                if (_metric != PerformanceMetric.Thrust && r.Valid)
                    text += string.Format("\\nNc {0:P1}   Wc {1:F2} kg/s", r.Point.Nc, r.Point.Wc);
                if (_samples[k].TwinAttempted && !_samples[k].TwinBalanced)
                    text += Loc.T("\\n双轴受限或未收敛，仅供估算", "\\nTwin-spool estimate only");
                float bw = 252f, bh = 104f;
                float bx = e.mousePosition.x + 14f;
                if (bx + bw > map.xMax) bx = e.mousePosition.x - bw - 14f;
                float by = Mathf.Min(e.mousePosition.y + 12f, map.yMax - bh - 2f);
                GUI.color = new Color(.06f, .09f, .12f, .96f);
                GUI.DrawTexture(new Rect(bx, by, bw, bh), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(bx + 6f, by + 4f, bw - 12f, bh - 8f), text);
            }
        }

        private static Color32 Heat(double t)
        {
            // 蓝 → 青 → 绿 → 黄 → 红
            t = Mathf.Clamp01((float)t);
            if (t < 0.25) return new Color32((byte)(20 * t / 0.25), (byte)(120 * t / 0.25), (byte)(200), 255);
            if (t < 0.5) return new Color32(20, (byte)(120 + 100 * (t - 0.25) / 0.25), (byte)(200 - 120 * (t - 0.25) / 0.25), 255);
            if (t < 0.75) return new Color32((byte)(20 + 220 * (t - 0.5) / 0.25), 220, (byte)(80 - 80 * (t - 0.5) / 0.25), 255);
            return new Color32(240, (byte)(220 - 200 * (t - 0.75) / 0.25), 20, 255);
        }

        /// <summary>自检和文本摘要使用牛顿，窗口显示千牛。</summary>
        public struct StatsResult
        {
            public bool Ok;
            public double MaxThrust, LoThrust, MaxAlt, MaxMach;
            public int Valid, Total;
        }

        /// <summary>
        /// 不解窗口也能算出一张图的统计量。窗口依赖 GUI 与编辑器场景，自检跑在加载期，
        /// 两者都通过 OffDesign.Solve 采样，使用同一套有效性判据。
        /// </summary>
        public static StatsResult Compute(EngineDesignData d, double throttle, double abFrac,
            double altMax, double machMax, int nx, int ny, DesignConstants consts = null)
        {
            StatsResult r0 = new StatsResult();
            r0.Total = nx * ny;
            r0.LoThrust = double.MaxValue;
            if (d == null || nx < 2 || ny < 2) return r0;
            if (consts == null) { try { consts = OffDesign.DeriveDesignConstants(d); } catch { return r0; } }
            int bestI = -1, bestJ = -1;
            for (int i = 0; i < ny; i++)
            {
                double alt = (double)i / (ny - 1) * altMax;
                for (int j = 0; j < nx; j++)
                {
                    double mach = (double)j / (nx - 1) * machMax;
                    OffDesignResult r;
                    try { r = OffDesign.Solve(d, alt, mach, throttle, abFrac, consts); }
                    catch { continue; }
                    if (r == null || !r.Ok || !r.Converged || r.Windmill || !(r.NetThrust > 1.0)) continue;
                    r0.Valid++;
                    if (r.NetThrust > r0.MaxThrust) { r0.MaxThrust = r.NetThrust; bestI = i; bestJ = j; }
                    if (r.NetThrust < r0.LoThrust) r0.LoThrust = r.NetThrust;
                }
            }
            r0.Ok = r0.Valid > 0;
            if (r0.Ok)
            {
                r0.MaxAlt = (double)bestI / (ny - 1) * altMax;
                r0.MaxMach = (double)bestJ / (nx - 1) * machMax;
            }
            if (r0.LoThrust == double.MaxValue) r0.LoThrust = 0.0;
            return r0;
        }

        public static string Stats(EngineDesignData d, double throttle, double abFrac,
            double altMax, double machMax, int nx, int ny)
        {
            StatsResult r = Compute(d, throttle, abFrac, altMax, machMax, nx, ny);
            if (!r.Ok) return Loc.T("无有效数据", "No valid data");
            return string.Format(Loc.T("最大 {0:F2} kN @ {1:F1} km / Ma {2:F2}｜有效 {3}/{4}", "Max {0:F2} kN @ {1:F1} km / Ma {2:F2} | valid {3}/{4}"),
                r.MaxThrust / 1000.0, r.MaxAlt / 1000.0, r.MaxMach, r.Valid, r.Total);
        }
    }
}