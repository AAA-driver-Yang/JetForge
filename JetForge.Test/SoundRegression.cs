using System;
using JetForge.FX;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void CheckRotorTransitions()
        {
            var times = new double[2];
            var tails = new double[2];
            int index = 0;
            foreach (string name in new[] { "J85", "GTF1100" })
            {
                var design = JetForge.Core.Presets.Build(name);
                var shaft = new JetForge.Core.RotorTransition();
                shaft.Configure(JetForge.Core.SpoolDynamics.Inertia(design),
                    JetForge.Core.SpoolDynamics.DesignOmega(design), design.HasFan);
                var audio = new EngineSoundState();
                double previous = 0;
                bool smooth = true;
                for (int i = 1; i <= 500; i++)
                {
                    shaft.Step(.02, true, .73, .86);
                    smooth &= shaft.Low >= previous && shaft.Low - previous < .02;
                    previous = shaft.Low;
                    if (shaft.Delivery >= .999 && times[index] == 0) times[index] = i*.02;
                }
                Expect(name + " 启动连续到慢车", smooth && times[index] > 0 &&
                    shaft.Low == .73 && shaft.High == .86 && shaft.Delivery == 1, true);
                previous = .86;
                for (int i = 1; i <= 1200; i++)
                {
                    shaft.Step(.02, false, .73, .86, new JetForge.Core.WindmillState {
                        Valid=true, Q=0, N1Pct=6.9, N2Pct=6 });
                    audio.Step(.02, false, shaft, 0);
                    smooth &= audio.N2 <= previous && Math.Abs(audio.N1-shaft.Low) < .00001;
                    previous = audio.N2;
                    if (shaft.Low == 0 && shaft.High == 0 && tails[index] == 0) tails[index] = i*.02;
                }
                Expect(name + " 关车轴音无回跳，地面完全停转", smooth && tails[index] > 0 &&
                    shaft.CoastFraction == 0 && shaft.Delivery == 0, true);
                Console.WriteLine("  {0} 同目标转速起动 {1:F2}s，滑停 {2:F2}s", name,times[index],tails[index]);
                index++;
            }
            Expect("惯量不同的发动机启停耗时不同", times[1] > times[0] && tails[1] > tails[0], true);
            var air = new JetForge.Core.RotorTransition();
            var wind = new JetForge.Core.WindmillState { Valid=true, Q=900, N1Pct=23, N2Pct=20 };
            for (int i=0;i<300;i++) air.Step(.02,false,0,0,wind);
            Expect("风车维持转速但不产生驱动推力", Math.Abs(air.Low-.23)<.001 &&
                Math.Abs(air.High-.20)<.001 && air.Delivery==0, true);
            air.Step(.02,true,.75,.87);
            Expect("再点火接续风车转速", air.Low > .23 && air.Low < .25 && air.High > .2 && air.High < .22, true);
            var solo = new JetForge.Core.RotorTransition();
            solo.Step(.02,true,.81,0,resume:true);
            for (int i=0; i<500; ++i) solo.Step(.02,false,0,0,wind);
            Expect("单轴风车无虚假 N2 和残推", solo.Low > .2 && solo.High == 0 &&
                solo.CoreSpeed == solo.Low && solo.CoastFraction == 0, true);
            solo.Step(.02,true,.23,0);
            Expect("高速再点火不瞬出推力", solo.Delivery > 0 && solo.Delivery < .05, true);
            var resume = new JetForge.Core.RotorTransition();
            resume.Step(.02,true,.91,0,resume:true);
            Expect("飞行读档不从静止起动，单轴音高跟随 N1", resume.Delivery==1 && resume.CoreSpeed==.91,true);
        }

        private static void RunSoundRegression()
        {
            Console.WriteLine("== 发动机声音：启动、负载、惰转与再点火 ==");
            CheckRotorTransitions();
            // R11F-300: high idle RPM used to put most volume curves on their
            // full-power plateau. Also test a higher modeled idle thrust fraction.
            foreach (double dt in new[] { 0.02, 0.04, 0.1 })
            {
                var s = new EngineSoundState();
                var shafts = new JetForge.Core.RotorTransition();
                void TickSound(double seconds, bool lit, double low, double high, double load)
                {
                    shafts.Step(seconds, lit, low, high);
                    s.Step(seconds, lit, shafts, load);
                }
                TickSound(dt, false, 0.73, 0.86, 0.2);
                Expect("未启动时不使用残留轴速", s.N1 == 0 && s.N2 == 0 && s.Load == 0, true);
                TickSound(dt, true, 0.73, 0.86, 0.135);
                Expect("冷启动从低音开始", s.N1 > 0 && s.N2 > s.N1 && s.N2 < 0.1, true);
                int second = (int)Math.Round(1.0 / dt);
                for (int i = 0; i < 3 * second; i++) TickSound(dt, true, 0.73, 0.86, 0.135);
                float jet = s.DryGain("air");
                float shaft = s.DryGain("whine");
                Expect("慢车保留轴音、气流更轻", jet > 0.08 && jet < 0.2 && shaft > jet, true);
                Expect("低高压轴独立", s.Speed("fan") == 0.73f && s.Speed("whine") == 0.86f, true);
                for (int i = 0; i < 2 * second; i++) TickSound(dt, true, 0.78, 0.89, 0.3);
                float heavyIdle = s.DryGain("air");
                for (int i = 0; i < 3 * second; i++) TickSound(dt, true, 1, 1, 1);
                Expect("满推与慢车气流增益差异", s.DryGain("air") > 0.99 &&
                    s.DryGain("air") > 3 * heavyIdle && s.DryGain("whine") > 2 * shaft, true);
                TickSound(dt, false, 0, 0, 0);
                Expect("满推关车转子声连续", s.N1 > 0.95 && s.N2 > 0.95 && s.DryGain("whine") > 0.65, true);
                for (int i = 1; i < second; i++) TickSound(dt, false, 0, 0, 0);
                Expect("断油后气流先衰减", s.DryGain("air") < 0.05 && s.DryGain("whine") > 0.12, true);
                float before = s.N2;
                TickSound(dt, true, 0.73, 0.86, 0.135);
                Expect("热启动接续惰转音高", s.N2 > before && s.N2 - before <= 1.21 * dt, true);
                for (int i = 0; i < 3 * second; i++) TickSound(dt, true, 0.73, 0.86, 0.135);
                bool down = true;
                for (int i = 0; i < 8 * second; i++)
                {
                    before = s.N2;
                    TickSound(dt, false, 0, 0, 0);
                    down &= s.N2 <= before;
                    if (i == 2 * second) Expect("慢车关车两秒后仍有尾音", s.DryGain("whine") > 0.04, true);
                }
                Expect("惰转持续降调并结束", down && s.N1 == 0 && s.N2 == 0 && s.Load == 0, true);
            }
        }
    }
}
