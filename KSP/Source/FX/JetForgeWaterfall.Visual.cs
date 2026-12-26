using System;
using System.Collections;
using System.Reflection;
using System.Text;
using UnityEngine;
using JetForge.Core;

namespace JetForge.FX
{

    /// <summary>Waterfall visible emission. Refraction and smoke keep the template materials.</summary>
    public sealed partial class JetForgeWaterfall
    {
        public void SetSurge(bool active, double phase01, double strength)
        {
            bool changed = active != _surgeOn;
            _surgeOn = active;
            _surgePhase = active ? (float)(phase01 - Math.Floor(phase01)) : 0f;
            _surgeStrength = active ? (float)Clamp01(strength) : 0f;
            if (changed) _visT7 = -1.0;   // 刚进/刚出喘振，下一帧必须重画
        }

        /// <summary>
        /// 一拍里的闪烁系数（纯函数，自检直接验）：0 = 平稳，1 = 砰的那一下最亮。
        /// 前 45% 起亮、45~70% 衰减、之后为空——拍长与占空比取自 Surge 的同一套比例。
        /// </summary>
        public static float Flicker(double phase01, double strength)
        {
            float p = (float)(phase01 - Math.Floor(phase01));
            float v;
            if (p < 0.45f) v = p / 0.45f;
            else if (p < 0.70f) v = 1f - (p - 0.45f) / 0.25f;
            else v = 0f;
            return Mathf.Clamp01(v) * (float)Clamp01(strength);
        }

        private float SurgeFlicker()
        {
            if (!_surgeOn) return 0f;
            return Flicker(_surgePhase, _surgeStrength);
        }

        public void SetVisualState(double t7, double thrustN, double refThrustN,
                                   double ab, double exitMach, double peOverAmbient)
        {
            if (!Attached || _design == null) return;
            if (!_allowWet || ab <= 0.02)
            {
                _visT7 = -1;
                _visNote = DryClass == PlumeClass.DryOld ? Loc.T("热浪 / 尾烟", "Heat haze and smoke") : Loc.T("干态热流", "Dry exhaust");
                return;
            }
            var burner = _design.Afterburner;
            var light = PlumeLight.At(_isTurbojet, DryClass == PlumeClass.DryOld,
                burner != null ? burner.Kind : AfterburnerKind.Ring, t7,
                thrustN / Math.Max(1, refThrustN), ab, exitMach, peOverAmbient);
            float flick = SurgeFlicker();
            int slot = (int)WetClass;
            if (!_known[slot] || !_isOn[slot]) return;
            if (_visSlot == slot && _visWritten > 0 && Math.Abs(t7 - _visT7) < 8
                && Math.Abs(light.Glow - _visGlow) < 0.015f && Math.Abs(light.Cells - _visCells) < 0.02f
                && Math.Abs(light.Cool - _visCool) < 0.01f && Math.Abs(flick - _visFlick) < 0.04f) return;
            _visSlot = slot;
            _visT7 = t7;
            _visGlow = light.Glow;
            _visFlick = flick;
            _visCool = light.Cool;
            _visCells = light.Cells;
            _visWritten = Paint(FxList(_mods[slot]), light, flick);
            _visNote = string.Format(Loc.T("T7 {0:F0} K｜冷色 {1:P0}｜亮 {2:F2}×｜激波 {3:P0}｜着色 {4}",
                "T7 {0:F0} K | cool {1:P0} | glow {2:F2}x | shocks {3:P0} | tinted {4}"),
                t7, light.Cool, light.Glow, light.Cells, _visWritten);
        }

        // Do not write _Brightness: Waterfall owns its throttle and altitude modifiers.
        internal static void Tint(string name, PlumeLight light, float flick, out Color start, out Color end)
        {
            Color body = Color.Lerp(new Color(1f, .405f, .10f), new Color(.26f, .47f, 1f), light.Cool);
            Color tail = Color.Lerp(new Color(.89f, .38f, .17f), new Color(.28f, .42f, .82f), light.Cool);
            float scale = light.Glow * (1f + 1.35f * flick);
            if (name == "plume-core")
            {
                body = Color.Lerp(new Color(1f, .80f, .45f), new Color(.81f, .92f, 1f), light.Cool);
                tail = Color.Lerp(new Color(1f, .37f, .095f), new Color(.49f, .36f, 1f), light.Cool);
                scale *= .68f;
            }
            else if (name == "core" || name == "edgeCore")
            {
                body = Color.Lerp(body, new Color(1f, .95f, .85f), .72f);
                tail = Color.Lerp(body, tail, .43f);
                scale *= name == "core" ? 1.05f : .58f;
            }
            else if (name.StartsWith("shock", StringComparison.Ordinal))
            {
                int index = name.Length == 6 ? Mathf.Clamp(name[5] - '1', 0, 4) : 0;
                body = Color.Lerp(body, Color.white, .63f);
                tail = Color.Lerp(tail, body, .45f);
                // Do not expose the far cylinder caps when pressure mismatch is slight.
                float contrast = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.06f, .86f, light.Cells));
                scale *= contrast * (1.02f - .19f * index);
            }
            else
            {
                if (name == "edgePlume")
                {
                    body = Color.Lerp(new Color(.86f, .48f, .26f), new Color(.44f, .60f, .84f), light.Cool);
                    scale *= .46f;
                }
                else scale *= .46f;
                tail *= .27f;
            }
            start = Color.Lerp(body, new Color(1f,.86f,.62f), flick) * scale;
            end = Color.Lerp(tail, new Color(1f,.35f,.12f), flick) * scale;
            start.a = end.a = 1f;
        }

        private int _visSlot = -1;
        private float _visCells, _visCool;
        private double _visT7 = -1.0;
        private float _visGlow = -1f;
        private float _visFlick = -1f;
        private bool _surgeOn;
        private float _surgePhase;
        private float _surgeStrength;
        private int _visWritten;
        private string _visNote = "还没着色";

        /// <summary>自检用：最近一次着色的温度档、亮度倍数、写到几个渲染体。</summary>
        public string VisualNote { get { return _visNote; } }

        /// <summary>只写当前加力模板的发光材质。</summary>
        private static int Paint(IList fxList, PlumeLight light, float flick)
        {
            if (fxList == null) return 0;
            int n = 0;
            foreach (object fx in fxList)
            {
                if (fx == null) continue;
                try
                {
                    string name = FxName(fx);
                    if (string.IsNullOrEmpty(name) || name == "refraction" || name == "exitSmoke") continue;
                    Color start, end;
                    Tint(name, light, flick, out start, out end);
                    FieldInfo mf = fx.GetType().GetField("effectRendererMaterials",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    IList mats = mf != null ? mf.GetValue(fx) as IList : null;
                    if (mats == null) continue;
                    foreach (object o in mats)
                    {
                        Material m = o as Material;
                        if (m == null) continue;
                        // SetColor 对不存在的属性是静默无效，但有 HasProperty 就先问一句，
                        // 免得"写了但没生效"又被当成成功。
                        bool ok = false;
                        if (m.HasProperty("_StartTint")) { m.SetColor("_StartTint", start); ok = true; }
                        if (m.HasProperty("_EndTint")) { m.SetColor("_EndTint", end); ok = true; }
                        // 热浪：只有折射那一片材质有这个属性，羽流本体的材质问一句就跳过。
                        if (ok) n++;
                    }
                }
                // 探测豁免：材质属性探测：羽流本体材质没有这个属性，问一句就跳过
                catch { }
            }
            return n;
        }

        private static double Clamp01(double v) { return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v); }

        /// <summary>加力满开时干羽流退掉多少。留 0.15 是让喷口那点亮还在。</summary>
        public const double DryFadeWithAb = 0.85;

        /// <summary>
        /// 干态羽流强度该给多少。没有加力燃烧室的机器一律 0：
        /// 它连加力都没有，干态那条"火焰"就只是模板带出来的东西，不该出现。
        /// 真机在高空的干态尾迹是一股近乎透明的热流，看得见的是热浪（refraction），不是火。
        /// </summary>
        public static double DryLevel(EngineDesignData d, double throttle, double abFrac)
        {
            if (d == null || d.Afterburner == null || !d.Afterburner.Enabled) return 0.0;
            if (throttle < 0.0) throttle = 0.0;
            if (throttle > 1.0) throttle = 1.0;
            if (abFrac < 0.0) abFrac = 0.0;
            if (abFrac > 1.0) abFrac = 1.0;
            return throttle * (1.0 - DryFadeWithAb * abFrac);
        }

        /// <summary>
        /// 没有加力燃烧室时喂给干模块的数——它只驱动热浪那一层。
        ///
        /// 为什么不是 0：模板里热浪的强度曲线（`tStrength`）横轴就是 throttle 控制器，
        /// 灌 0 等于把热浪钉死在"最小"档，玩家看到的是"关车了还在、也不随油门变"。
        /// 为什么不是 throttle：慢车就能看见一圈热气本来就不对，真机慢车的热浪很淡。
        /// 所以取 0.35·油门^0.8 这条，慢车几乎看不见，满油门到 0.35 档。
        /// </summary>
        public static double HazeLevel(double throttle)
        {
            if (throttle < 0.0) throttle = 0.0;
            if (throttle > 1.0) throttle = 1.0;
            return 0.35 * Math.Pow(throttle, 0.8);
        }

        /// <summary>兼容旧调用：干湿不再整模块互切（那样点火瞬间会闪），改成强度过渡。</summary>
        public void Toggle(bool wet) { }

        public string Describe()
        {
            if (!Available()) return "Waterfall：未安装（没有羽流）";
            return string.Format("Waterfall：{0}｜干={1}｜加力={2}｜缩放 {3:F2}｜等效羽流 {4:F1} m｜{5}",
                Attached ? "已挂" : "未挂",
                TemplateOf(DryClass),
                TemplateOf(WetClass),
                ScaleR, ScaleL, Note);
        }

        /// <summary>
        /// PAW 上那一行只留玩家能用上的数：这束火多长、多粗。
        /// 模板名、控制器归属、"灌进去没有"这些是我们的排查口径，全部走日志（见 flight.log 与 KSP.log）。
        /// 玩家每次点开零件都读一遍"jetforge_wet_fan_mid"，除了让人以为出了故障没有别的用。
        /// </summary>
        public string Short()
        {
            if (!Available()) return "没有 Waterfall";
            if (!Attached) return "未挂上（看日志）";
            return string.Format("{0:F1} m｜{1:F2}×", ScaleL, ScaleR);
        }
    }
}
