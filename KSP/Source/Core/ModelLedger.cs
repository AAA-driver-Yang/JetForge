using System;
using System.Collections.Generic;
using System.Text;

namespace JetForge.Core
{
    /// <summary>
    /// 模型的证据等级（Phase3 文档 §9）。分类**按实际实现定，不许为了宣传往高里写**：
    ///
    /// - A：守恒方程 + 明确边界条件（质量/动量/能量都能对账）。
    /// - B：工程关联式或经验模型（有公式，但系数是拟合的）。
    /// - C：用公开真机数据标定过（数对得上，机理是近似的）。
    /// - D：为游戏体验服务的简化近似（能玩，但别当物理）。
    ///
    /// 这张表存在的唯一目的：防止后来的开发把 B 级经验式当成 A 级守恒解，
    /// 也防止玩家把 D 级的估算当成图纸。
    /// </summary>
    public enum ModelGrade
    {
        A = 0,
        B = 1,
        C = 2,
        D = 3,
    }

    /// <summary>一条模型档案。</summary>
    public sealed class ModelEntry
    {
        /// <summary>代码里用来对账的键，改成别的要同步改引用处。</summary>
        public string Key = "";
        /// <summary>玩家能看懂的名字。</summary>
        public string Name = "";
        public ModelGrade Grade = ModelGrade.D;
        /// <summary>主要方程或经验式（一句话，写到能照着复现）。</summary>
        public string Equations = "";
        /// <summary>假设与边界条件。</summary>
        public string Assumptions = "";
        /// <summary>适用范围与失效方式。</summary>
        public string Limits = "";
        /// <summary>数据来源或标定方法。</summary>
        public string Source = "";
        /// <summary>已知误差（有数就给数，没数就说没验证过）。</summary>
        public string KnownError = "";

        public string GradeName()
        {
            switch (Grade)
            {
                case ModelGrade.A: return "A 守恒解";
                case ModelGrade.B: return "B 经验式";
                case ModelGrade.C: return "C 真机标定";
                default: return "D 游戏近似";
            }
        }

        public string Describe()
        {
            return string.Format("{0}｜{1}｜误差 {2}", Name, GradeName(), KnownError);
        }

        public string DescribeFull()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Name).Append("（").Append(GradeName()).Append("）").Append('\n');
            sb.Append("  算法：").Append(Equations).Append('\n');
            sb.Append("  假设：").Append(Assumptions).Append('\n');
            sb.Append("  边界：").Append(Limits).Append('\n');
            sb.Append("  来源：").Append(Source).Append('\n');
            sb.Append("  误差：").Append(KnownError);
            return sb.ToString();
        }
    }

    /// <summary>
    /// 全部物理模型的档案表。**新增一个会输出数字的模型，就要在这里登记一条**——
    /// 回归第 98 段会检查必需的键都在，漏登记会红，这样"这个数是怎么来的"不会丢。
    /// </summary>
    public static class ModelLedger
    {
        private static List<ModelEntry> _entries;

        public static IList<ModelEntry> Entries
        {
            get
            {
                if (_entries == null) Build();
                return _entries;
            }
        }

        public static ModelEntry Get(string key)
        {
            IList<ModelEntry> all = Entries;
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Key, key, StringComparison.OrdinalIgnoreCase)) return all[i];
            return null;
        }

        /// <summary>某一级的条数（给读数栏那一行用）。</summary>
        public static int CountOf(ModelGrade g)
        {
            int n = 0;
            IList<ModelEntry> all = Entries;
            for (int i = 0; i < all.Count; i++) if (all[i].Grade == g) n++;
            return n;
        }

        /// <summary>一句话汇总：A 几条、B 几条……</summary>
        public static string Summary()
        {
            return string.Format("A {0} 条｜B {1} 条｜C {2} 条｜D {3} 条",
                CountOf(ModelGrade.A), CountOf(ModelGrade.B),
                CountOf(ModelGrade.C), CountOf(ModelGrade.D));
        }

        /// <summary>回归与自检要求的键：少一个就说明有新模型没登记。</summary>
        public static readonly string[] RequiredKeys =
        {
            "intake.recovery", "intake.ductloss", "intake.distortion", "compressor.map",
            "compressor.work", "compressor.bleed", "burner.heat", "turbine.work",
            "nozzle.flow", "nozzle.area", "thrust.split", "mass.cost", "length.estimate",
            "control.spool", "fuel.schedule", "gearbox", "variable.geometry", "jet.mixing",
        };

        private static void Build()
        {
            _entries = new List<ModelEntry>();

            // ---- 进气道 ----
            Add("intake.recovery", "进气道总压恢复（激波模式）", ModelGrade.B,
                "逐级斜激波 θ-β-M 弱解 + 结尾正激波；锥体用等偏角斜激波并乘 1.25 损失",
                "来流均匀、无粘附面层、单锥/单楔，忽略溢流与边界层抽吸的细节",
                "Ma>1 才有意义；超过 θmax 判脱体按正激波算；Ma>3 的离解与真实气体效应未建模",
                "斜激波关系式取自标准气动教材；正激波总压比与 M2 与教科书数值逐位核对（回归第 61 段）",
                "经验模式 ±5%（真机 0.93~0.97），激波模式比经验值低 5~20%，属机理更严、数更保守");

            Add("intake.ductloss", "进气道管道损失", ModelGrade.B,
                "0.0060·L/(2R) + 0.030·(√(捕获/喉道)−1)，夹 [0.80,1.0]",
                "圆管摩擦 + 突然扩张，忽略弯头分离与二次流",
                "短扩压器（L/D<4）可用；大弯角（>45°）会低估损失",
                "内流管道损失的量级取自工程手册的摩擦系数与扩压效率",
                "±2 个百分点；L/D 越大越接近上界");

            Add("intake.distortion", "进气畸变与迎角侧滑", ModelGrade.D,
                "横向角 √(α²+0.7β²)，每度 0.35%（压缩型式）/0.12%（亚声速），夹 [0.80,1.0]",
                "把畸变折算成一个等效总压损失，不区分周向/径向分布",
                "±20° 以内；再大就是真失速，本模型只会继续掉恢复",
                "系数是按「真机迎角试飞掉 1~2% 总压」的量级取的，没有逐台标定",
                "没有实验对照，属游戏化简化；只影响裕度与推力 1~3%");

            // ---- 压气机 ----
            Add("compressor.map", "压气机特性图与工作点", ModelGrade.C,
                "φ→π 沿等转速线插值，喘振线 φ_stall 与堵塞线 φ_choke 由设计点 φ 按比例给出",
                "各级合成一条等转速线；相对流量系数口径（φ/φ_design），不是绝对 φ",
                "Nc 0.3~1.05；超出按端点外推；无逐级特性，故「哪一级先失速」不预测",
                "预设按公开压比-流量曲线拟合；喘振裕度定义与 MIL-E-5007 同口径",
                "喘振边界 ±10%，堵塞流量 ±5%；J79 设计点裕度 33.3%（真机 25~35%）");

            Add("compressor.work", "压气机压缩功", ModelGrade.A,
                "逐级 w = ṁ·¼(cp(T1)+2cp(T2)+cp(T2'))·ΔT/η_mech（中点比热）",
                "级间无换热、比热按温度多项式、等熵效率由技术代给定",
                "Tt 到 1100 K 内比热多项式精度足够；再高误差上升",
                "能量守恒；比热取 Gas 模块的同一份多项式（全项目共用）",
                "对设计点功率的记账误差 <0.3%");

            Add("compressor.bleed", "中间级放气", ModelGrade.B,
                "在第 n/2 级后扣掉 ṁ·b，出口按剩余流量继续压",
                "放气从级间抽走，不影响前面已完成的压缩功",
                "只在高压压气机生效（低压抽气会让预设标定整体漂移，是校准不是物理）",
                "真机放气位置与比例来自公开手册的典型值（3~8%）",
                "放气对裕度的好处本模型不给（如实承认），只算流量与功率");

            // ---- 燃烧与涡轮 ----
            Add("burner.heat", "燃烧室加热", ModelGrade.B,
                "按目标 T4 反解油气比：far = cp(T4−T3)/(η_b·LHV − cp·T4)",
                "定压燃烧、LHV 与效率按技术代给定、忽略离解与不完全燃烧",
                "T4 到 2000 K 内可用；贫油下限由贫油熄火比约束",
                "LHV 取 43.0 MJ/kg（煤油公开值）；燃烧效率按技术代 0.96~0.995",
                "油气比 ±2%；T4 由玩家设定，不引入模型误差");

            Add("turbine.work", "涡轮膨胀与功率提取", ModelGrade.A,
                "Tt_out = Tt_in − w/(cp·ṁ)；落压比由涡轮效率与功需求反解（等熵关系）",
                "绝热膨胀、单级落压比上限按技术代、冷却气不单独建模",
                "落压比超单级上限会报错（级数不足），不会硬算",
                "能量守恒 + 等熵关系；与压气机功率逐轴对账（TorqueBalance）",
                "功率记账误差 <0.5%；涡轮效率本身是 B 级输入");

            // ---- 喷管与推力 ----
            Add("nozzle.flow", "喷管流动与壅塞", ModelGrade.A,
                "一维等熵 + 正激波：npr ≥ ((γ+1)/2)^(γ/(γ−1)) 且喉道真被灌满才算壅塞；出口面积由几何（面积比×A8）给",
                "一维定常、γ=1.4、无粘；分离按压力比判据（不是激波分离）",
                "落压比 1~12；过膨胀分离的精确位置不预测，只用「出口面积退回喉道」近似",
                "质量/动量/能量守恒；喉道灌满率 = ṁ/ChokedFlow(A8) 直接可查（回归第 90 段）",
                "壅塞流量 ±1%（γ 取常数带来的偏差）；分离工况推力 ±5%");

            Add("nozzle.area", "可变喷口喉道面积", ModelGrade.C,
                "A8 = A8_design·f(Nc)·√(T7/T7_design)，作动筒位置与需求分开报",
                "作动筒按加力指令开环动作；需求只用于诊断，不闭环",
                "行程 0.3~1.36 倍设计面积；喷口开得比需要大时如实告警",
                "真机 A8 行程与全加力开度量级取自公开资料（1.3~1.5 倍）",
                "开度 ±10%；气动上只是「过不过得去」的门槛，不改压比");

            Add("thrust.split", "推力分项", ModelGrade.A,
                "F = ṁ·Ve + (Pe−Pa)·Ae；核心与涵道分开算再相加",
                "无安装损失、无外流阻力（进气溢流阻力单独记）",
                "整机净推力；安装推力与机体干扰未建模",
                "动量与压力两项相加必须等于总推力（回归第 90 段钉 split_err）",
                "分项记账误差 <1e-9 相对");

            // ---- 整机 ----
            Add("mass.cost", "质量与造价估算", ModelGrade.D,
                "按各部件的湿面积/直径/长度乘单位重量系数，加齿轮箱、加力、作动、加强",
                "同一技术代用同一组密度；不含紧固件、管路、线束、附件机匣细节",
                "1~200 kN 量级；更小会被下限压住，更大线性外推",
                "系数按五台真机（J79/J57/J85/RD-33/PW1100G）的干重反推",
                "±15%；RD-33 干态 1177 kg 对真机 1055 kg（+11.6%）");

            Add("length.estimate", "整机长度估算", ModelGrade.C,
                "逐段叠长：压气机 0.06D+0.08 每级、涡轮每级按直径、燃烧室按停留时间",
                "各段同轴直排，不含中介机匣与齿轮箱的转角",
                "0.5~8 m；超过 6.5 m 后管道损失显著",
                "四台真机标定（J79/J57/J85/RD-33 误差 ±8%）",
                "±10%；加齿轮箱会额外加一节（GTF 已计入）");

            // ---- 控制与燃油 ----
            Add("control.spool", "转速控制与加减速限制", ModelGrade.D,
                "一阶惯性追目标转速；液压 0.90/1.40、FADEC 2.20/3.50 的加减速不对称；超转切油并锁存 0.6 s",
                "把执行机构与燃油系统合成一个时间常数",
                "慢车以上；起动过程未建模",
                "时间常数取自公开的真机加速时间（慢车到全加力约 3~5 s）",
                "加速时间 ±30%；属体验优先的简化");

            Add("fuel.schedule", "油量-转速表", ModelGrade.D,
                "9 点查表（油量↔转速），强制单调；无控模式油门直给油量，FADEC 用推力闭环",
                "稳态查表 + 一阶滤波，不含燃烧动态（啸叫、熄火边界）",
                "慢车以上；低于表底按 0 处理（于是转速自发衰减）",
                "按各预设的慢车/额定/最大三点反推九点表",
                "±10%；熄火判定是「转速掉光」，不是真实的贫油熄火边界");

            // ---- 结构与机构 ----
            Add("gearbox", "齿轮传动风扇（GTF）", ModelGrade.B,
                "风扇转速 = 低压轴转速/比；重量 40+0.0055·风扇功率·比；功率多扣 1/η；轴向长一节",
                "单级行星齿轮、效率按 0.99/级，不建模扭振与滑油系统",
                "比 2.0~3.5（真机 3.0 左右）",
                "PW1100G 的公开数据标定（推力 102.6/110 kN、BPR 6.8）",
                "风扇直径 ±8%；BPR 6.8 对真机 12.5 的差异来自核心通流面积口径，已注明");

            Add("variable.geometry", "可调压缩面与可调中心锥", ModelGrade.C,
                "Ma 1.20 起按行程收窄喉道，到 2.60 收 18%；可调锥另给喉道系数",
                "作动是即时的（速率未建模），机构重量按捕获面积加",
                "斜板/锥体；皮托与轴对称上这个开关不起作用（会告警）",
                "真机（F-15 斜板、SR-71 锥）的行程与收益量级取自公开资料",
                "收益 ±20%；机构重量 ±30%");

            Add("jet.mixing", "喷流掺混与外流干扰", ModelGrade.D,
                "不建模：喷流按一维出口速度离开，不与环境气流掺混",
                "推力全部由喷管出口状态给出",
                "任何工况；低速时影响小，高速时真实射流会有一点冲压恢复",
                "无来源，是明确的简化",
                "未验证；属已知缺口，写在 §9 的未完成清单里");
        }

        private static void Add(string key, string name, ModelGrade grade,
                                string eq, string assume, string limits, string src, string err)
        {
            _entries.Add(new ModelEntry
            {
                Key = key, Name = name, Grade = grade,
                Equations = eq, Assumptions = assume, Limits = limits,
                Source = src, KnownError = err,
            });
        }
    }
}