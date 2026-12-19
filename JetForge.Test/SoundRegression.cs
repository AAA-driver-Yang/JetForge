using System;
using JetForge.FX;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunSoundRegression()
        {
            Console.WriteLine("== 发动机声音：启动、负载、惰转与再点火 ==");
            // R11F-300: high idle RPM used to put most volume curves on their
            // full-power plateau. Also test a higher modeled idle thrust fraction.
            foreach (double dt in new[] { 0.02, 0.04, 0.1 })
            {
                var s = new EngineSoundState();
                s.Step(dt, false, 0.73, 0.86, 0.2);
                Expect("未启动时不使用残留轴速", s.N1 == 0 && s.N2 == 0 && s.Load == 0, true);
                s.Step(dt, true, 0.73, 0.86, 0.135);
                Expect("冷启动从低音开始", s.N1 > 0 && s.N2 > s.N1 && s.N2 < 0.1, true);
                int second = (int)Math.Round(1.0 / dt);
                for (int i = 0; i < 3 * second; i++) s.Step(dt, true, 0.73, 0.86, 0.135);
                float jet = s.DryGain("air");
                float shaft = s.DryGain("whine");
                Expect("慢车保留轴音、气流更轻", jet > 0.08 && jet < 0.2 && shaft > jet, true);
                Expect("低高压轴独立", s.Speed("fan") == 0.73f && s.Speed("whine") == 0.86f, true);
                for (int i = 0; i < 2 * second; i++) s.Step(dt, true, 0.78, 0.89, 0.3);
                float heavyIdle = s.DryGain("air");
                for (int i = 0; i < 3 * second; i++) s.Step(dt, true, 1, 1, 1);
                Expect("满推与慢车气流增益差异", s.DryGain("air") > 0.99 &&
                    s.DryGain("air") > 3 * heavyIdle && s.DryGain("whine") > 2 * shaft, true);
                s.Step(dt, false, 0, 0, 0);
                Expect("满推关车转子声连续", s.N1 > 0.95 && s.N2 > 0.95 && s.DryGain("whine") > 0.65, true);
                for (int i = 1; i < second; i++) s.Step(dt, false, 0, 0, 0);
                Expect("断油后气流先衰减", s.DryGain("air") < 0.05 && s.DryGain("whine") > 0.12, true);
                float before = s.N2;
                s.Step(dt, true, 0.73, 0.86, 0.135);
                Expect("热启动接续惰转音高", s.N2 > before && s.N2 - before <= 1.21 * dt, true);
                for (int i = 0; i < 3 * second; i++) s.Step(dt, true, 0.73, 0.86, 0.135);
                bool down = true;
                for (int i = 0; i < 8 * second; i++)
                {
                    before = s.N2;
                    s.Step(dt, false, 0, 0, 0);
                    down &= s.N2 <= before;
                    if (i == 2 * second) Expect("慢车关车两秒后仍有尾音", s.DryGain("whine") > 0.04, true);
                }
                Expect("惰转持续降调并结束", down && s.N1 == 0 && s.N2 == 0 && s.Load == 0, true);
            }
        }
    }
}
