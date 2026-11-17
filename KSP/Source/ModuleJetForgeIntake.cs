using System;
using JetForge.Core;
using JetForge.UI;
using UnityEngine;

namespace JetForge.KSP
{
    /// <summary>
    /// 独立的进气道零件。
    ///
    /// 玩家要的是"能装在飞机上的、不同于发动机的部件"：它有自己的零件、自己的质量造价、
    /// 自己的存档节点、自己的设计面板，**不是**发动机里的一个字段。
    ///
    /// 与发动机的联系走 <see cref="IntakeLink"/>：发动机每帧按距离把附近的进气道合起来算
    /// （总面积、加权总压恢复、最差畸变、合计可用流量），进气道自己完全不知道被谁在用。
    /// 所以拆掉进气道发动机能飞（退回自带口径），拆掉发动机进气道也还在。
    /// </summary>
    public class ModuleJetForgeIntake : PartModule, IPartMassModifier, IPartCostModifier
    {
        /// <summary>存档节点名。与发动机的 JETFORGE_DESIGN 是**两个不同的**节点。</summary>
        public const string NodeName = "JETFORGE_INTAKE";

        [KSPField(isPersistant = true)]
        public string intakeName = "JF 进气道";

        /// <summary>这件进气道出口（发动机面）直径。0 = 按自己的喉道。</summary>
        [KSPField(isPersistant = true)]
        public double exitDiameter = 0.0;

        /// <summary>进气道长度（米）。外形和"唇口到发动机面"的轴长都由它定。</summary>
        [KSPField(isPersistant = true)]
        public double length = 1.2;

        /// <summary>技术代：决定恢复系数曲线（与发动机同代才谈得上匹配）。</summary>
        [KSPField(isPersistant = true)]
        public string techName = "1970s";

        /// <summary>这件进气道的设计。与发动机设计里的 IntakeSpec 是两份独立数据。</summary>
        public IntakeSpec Spec = new IntakeSpec();

        public TechLevel Tech { get { return TechLevel.Get(techName); } }

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(intakeName) ? "JF 进气道" : intakeName; }
        }

        /// <summary>补齐缺省之后的规格（玩家没填的项按型式给）。</summary>
        public IntakeSpec ResolvedSpec
        {
            get { return Spec != null ? Spec.Resolved() : new IntakeSpec().Resolved(); }
        }

        /// <summary>捕获直径。零件没填就按 0.6 m（不与发动机外形挂钩——它本来就不在发动机里）。</summary>
        public double CaptureDiameter
        {
            get
            {
                double d = ResolvedSpec.CaptureDiameter;
                return d > 0.0 ? d : 0.6;
            }
        }

        public double CaptureArea
        {
            get { double d = CaptureDiameter; return Math.PI * 0.25 * d * d; }
        }

        public double ThroatArea
        {
            get
            {
                double ratio = Math.Min(Math.Max(ResolvedSpec.ThroatRatio, 0.2), 1.2);
                return CaptureArea * ratio;
            }
        }

        /// <summary>发动机面直径：没填就按喉道（一件管子只送气，不逼玩家填第二个直径）。</summary>
        public double FaceDiameter
        {
            get
            {
                if (exitDiameter > 0.0 && !double.IsNaN(exitDiameter)) return exitDiameter;
                double a = ThroatArea;
                return a > 1e-9 ? Math.Sqrt(4.0 * a / Math.PI) : 0.2;
            }
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            if (Spec == null) Spec = new IntakeSpec();
            RefreshMesh();
        }

        /// <summary>
        /// 按当前参数重建外形。面板每次「应用」都调它——拖滑杆就是边拖边长出来，
        /// 这是"3D 化编辑"的全部意义：改喉道比能看见喉道真的收紧了。
        /// </summary>
        public void RefreshMesh()
        {
            if (part == null) return;
            JetForgeMeshBuilder.RefreshIntakeMesh(part, Spec, FaceDiameter, length);
        }

        /// <summary>几何（型线）——面板与自检读它，和网格同一份数。</summary>
        public IntakeShape Shape
        {
            get { return IntakeGeometry.OfPart(Spec, FaceDiameter, length); }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            ConfigNode n = node.GetNode(NodeName);
            if (n == null) return;
            if (Spec == null) Spec = new IntakeSpec();
            IntakeSpecCodec.Load(n, Spec);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            // 先删再写：同一个 module 节点会被反复存档，不删会越存越多份。
            node.RemoveNodes(NodeName);
            ConfigNode n = node.AddNode(NodeName);
            IntakeSpecCodec.Save(n, Spec ?? new IntakeSpec());
        }

        /// <summary>在给定高度/马赫下这件进气道自己的解。</summary>
        public IntakeSolution Solve(double alt, double mach)
        {
            return IntakeSolver.SolvePart(Spec, FaceDiameter, Tech, alt, mach, 0.0, double.NaN, length);
        }

        // ---------- 质量与造价：按自己的尺寸算，不跟发动机分摊 ----------

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit)
        {
            // 按表面积粗估：捕获面积 × 长度量级 —— 与发动机那套"按环面积×壁厚"同一个思路，
    // 但进气道是薄壁管，系数低得多。
            double capA = CaptureArea;
            return (float)(40.0 * capA + 60.0 * ThroatArea + 55.0 * Math.Max(capA, 0.0) * Math.Max(length, 0.1));
        }

        public ModifierChangeWhen GetModuleMassChangeWhen() { return ModifierChangeWhen.FIXED; }

        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit)
        {
            return (float)(1200.0 * (CaptureArea + ThroatArea) + 400.0);
        }

        public ModifierChangeWhen GetModuleCostChangeWhen() { return ModifierChangeWhen.FIXED; }

        // ---------- 面板 ----------

        [KSPEvent(guiName = "进气道设计器", guiActiveEditor = true, guiActive = false,
                  guiActiveUnfocused = true, unfocusedRange = 8f)]
        public void OpenDesigner()
        {
            // 和发动机同一个理由：飞行中改进气道的设计没有意义（面积变了但已经吸进去的气不会重组），
            // 编辑器里改才是设计。
            if (!HighLogic.LoadedSceneIsEditor)
            {
                ScreenMessages.PostScreenMessage("进气道设计器只能在机库里用。飞行中改设计不会重建外形。",
                                                 4f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            JetForgeIntakeWindow.Open(this);
        }

        public override string GetInfo()
        {
            IntakeSpec sp = Spec != null ? Spec.Resolved() : new IntakeSpec().Resolved();
            string kind = Intake.KindNameOf(sp.Kind);
            return string.Format(
                "进气道（独立部件）\n{0}\n捕获 Ø{1:F2} m｜喉道 {2:F3} m²（喉道/捕获 {3:F2}）\n出口 Ø{4:F2} m｜技术代 {5}\n可抽出：{6:F2} kg",
                kind, CaptureDiameter, ThroatArea, sp.ThroatRatio, FaceDiameter,
                techName, GetModuleMass(0f, ModifierStagingSituation.CURRENT));
        }
    }
}