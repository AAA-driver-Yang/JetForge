using System;
using JetForge.FX;
using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void CheckRotorTransitions()
        {
            var flow = new PerformanceGrid.Sample { MassFlow = 150, MdotCore = 15 };
            double primaryAir, fuel;
            Expect("GTF core FAR excludes bypass", Math.Abs(flow.PrimaryFar(.00045, out primaryAir, out fuel)-.03)<1e-9, true);
            flow.AbFuelFlow = .4;
            Expect("Reheat cannot mask lean core", flow.PrimaryFar(.00045, out primaryAir, out fuel)<.005 && Math.Abs(fuel-.05)<1e-9, true);
            flow.MdotCore = flow.AbFuelFlow = 0;
            Expect("Legacy total-air fallback", Math.Abs(flow.PrimaryFar(.00045, out primaryAir, out fuel)-.003)<1e-9, true);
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
                float crankPeak = 0, coastPeak = 0;
                for (int i = 1; i <= 500; i++)
                {
                    shaft.Step(.02, true, .73, .86);
                    audio.Step(.02,true,shaft,.1);
                    crankPeak = Math.Max(crankPeak,audio.Starter);
                    smooth &= shaft.Low >= previous && shaft.Low - previous < .02;
                    previous = shaft.Low;
                    if (shaft.Delivery >= .999 && times[index] == 0) times[index] = i*.02;
                }
                Expect(name + " 启动连续到慢车", smooth && times[index] > 0 &&
                    shaft.Low == .73 && shaft.High == .86 && shaft.Delivery == 1, true);
                Expect(name + " starter releases at idle", crankPeak>.7f && audio.Starter==0 && audio.Rundown==0,true);
                previous = .86;
                for (int i = 1; i <= 1200; i++)
                {
                    shaft.Step(.02, false, .73, .86, new JetForge.Core.WindmillState {
                        Valid=true, Q=0, N1Pct=6.9, N2Pct=6 });
                    audio.Step(.02, false, shaft, 0);
                    coastPeak = Math.Max(coastPeak,audio.Rundown);
                    smooth &= audio.N2 <= previous && Math.Abs(audio.N1-shaft.Low) < .00001;
                    previous = audio.N2;
                    if (shaft.Low == 0 && shaft.High == 0 && tails[index] == 0) tails[index] = i*.02;
                }
                Expect(name + " rundown fades at rest",coastPeak>.7f && audio.Rundown==0 && audio.Starter==0,true);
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
            var resumedAudio = new EngineSoundState();
            resumedAudio.Step(.02,true,resume,.85);
            Expect("Resume suppresses starter",resumedAudio.Starter==0,true);
            resume.Step(.02,false,0,0);
            resumedAudio.Step(.02,false,resume,0);
            resume.Step(.02,true,.91,0);
            resumedAudio.Step(.02,true,resume,.85);
            Expect("Hot relight suppresses starter",resumedAudio.Starter==0,true);
            resume = new JetForge.Core.RotorTransition();
            resume.Step(.02,true,.91,0,resume:true);
            Expect("飞行读档不从静止起动，单轴音高跟随 N1", resume.Delivery==1 && resume.CoreSpeed==.91,true);
        }

        private static void CheckAcoustics()
        {
            var g = Presets.Build("GTF1100");
            var fan = new EngineAcoustics(g);
            var small = new EngineAcoustics(Presets.Build("J85"));
            var military = new EngineAcoustics(Presets.Build("RD-33"));
            var rpm = Cycle.DesignShaftSpeeds(g, OffDesign.T0Sl)[g.Fan.Shaft];
            Expect("Fan order follows gearbox and blade count", Math.Abs(fan.BladeHz - rpm/60/3*18)<.01,true);
            Expect("Fan tone tracks N1 independently", Math.Abs(fan.Pitch("blade",fan.Speed("blade",.65f,.92f,0),1,1)*1200-fan.BladeHz*.65)<.01 &&
                fan.Speed("row",.65f,.92f,0)==.92f,true);
            Expect("No fan harmonics on J85",small.Gain("blade",1,1,0)==0 && small.Gain("buzz",1,1,0)==0,true);
            Expect("Dry jet texture contrast", small.Gain("shear",1,1,0)>military.Gain("shear",1,1,0) &&
                fan.Gain("shear",1,1,0)==0,true);
            Expect("Fan dominance",fan.Gain("blade",1,1,0)>3*military.Gain("blade",1,1,0) &&
                small.Gain("row",1,1,0)>fan.Gain("row",1,1,0),true);
            Expect("Subsonic idle no buzz",fan.Gain("buzz",.3f,0,0)==0,true);
            Expect("No inlet fan bed on a turbojet", small.Gain("fan", .8f, 1, 0) == 0 &&
                fan.Gain("fan", .8f, 1, 0) > 0, true);
            Expect("Gear fan and small jet rundown differ",
                fan.Pitch("rundown", .65f, 0, 1) < small.Pitch("rundown", .65f, 0, 1), true);
            Expect("Starter fades as the compressor takes over",
                fan.Gain("starter", .2f, 0, 0) > fan.Gain("starter", .65f, 0, 0), true);
            var changedHub = g.Clone();
            changedHub.Hpc.SyncStages();
            for (int i = 0; i < changedHub.Hpc.Stages; ++i) changedHub.Hpc.StageHub[i] = .55;
            Expect("Stage annulus affects compressor tone",
                Math.Abs(new EngineAcoustics(changedHub).RowHz - fan.RowHz) > .01, true);
            foreach (string role in new[] { "fanstart", "fancoast" })
            {
                Expect(role + " absent on turbojets", small.Gain(role,.45f,0,0)==0, true);
                Expect(role + " geared fan stronger than fighter", fan.Gain(role,.45f,0,0) >
                    2*military.Gain(role,.45f,0,0), true);
                Expect(role + " follows low spool", fan.Speed(role,.27f,.61f,0)==.27f, true);
            }
            Expect("Core rundown follows core even if fan remains fast",
                fan.Speed("rundown",.65f,.31f,0)==.31f,true);
            Expect("Light jet has stronger core start", small.Gain("starter",.4f,0,0) >
                fan.Gain("starter",.4f,0,0),true);
            g.Fan.BladeCount *= 2;
            Expect("Double blades double tone", Math.Abs(new EngineAcoustics(g).BladeHz-2*fan.BladeHz)<.01,true);
            g.Fan.Diameter *= .8;
            Expect("Diameter changes inlet spectrum", new EngineAcoustics(g).Gain("blade",1,1,0)<fan.Gain("blade",1,1,0),true);
            g.Hpc.Kind = CompressorKind.Centrifugal;
            g.Hpc.ImpellerBlades = 14;
            var wheel = new EngineAcoustics(g);
            g.Hpc.ImpellerBlades = 21;
            Expect("Impeller order", Math.Abs(new EngineAcoustics(g).RowHz-wheel.RowHz*1.5)<.02,true);
            var forward = DirectionalMix.At(1,1,1,0,true,0);
            var aft = DirectionalMix.At(-.7f,-.7f,1,0,true,0);
            Expect("Rotor and jet have separate directivity", forward.Gain("blade")>aft.Gain("blade") &&
                forward.Gain("buzz")>aft.Gain("buzz") && forward.Gain("row")>aft.Gain("row") &&
                forward.Gain("shear")<aft.Gain("shear"), true);
        }

        private static void CheckDirectionalEffects()
        {
            var front = DirectionalMix.At(1,1,1,1,false,.5f);
            var side = DirectionalMix.At(0,0,1,1,false,.5f);
            var aft = DirectionalMix.At(-.57f,-.57f,1,1,false,.5f);
            var tail = DirectionalMix.At(-.94f,-.94f,1,1,false,.5f);
            var idle = DirectionalMix.At(-.57f,-.57f,.15f,0,false,.5f);
            var dry = DirectionalMix.At(-.57f,-.57f,1,0,false,.5f);
            var high = DirectionalMix.At(-.57f,-.57f,1,0,false,8);
            var jet = DirectionalMix.At(-.57f,-.57f,1,0,true,0);
            Expect("前向机械音突出", front.Gain("fan") > 2*aft.Gain("fan") &&
                   front.Gain("whine") > aft.Gain("whine"),true);
            Expect("侧向气流对比", side.Gain("air2") > front.Gain("air2"),true);
            Expect("加力主瓣与轴后衰减", aft.Gain("ab_roar") > 3*side.Gain("ab_roar") &&
                   aft.Gain("ab_roar") > tail.Gain("ab_roar"),true);
            Expect("裂响随功率变化", idle.Gain("crackle")==0 && dry.Gain("crackle")>0 &&
                   aft.Gain("crackle") > 4*dry.Gain("crackle"),true);
            Expect("涵道抑制裂响", high.Gain("crackle") < dry.Gain("crackle")*.2 &&
                   jet.Gain("big180") != dry.Gain("big180"),true);
            var turn = DirectionalMix.At(0,-.57f,1,1,false,.5f);
            Expect("矢量只移动喷流声瓣", turn.Gain("fan")==side.Gain("fan") &&
                   turn.Gain("ab_roar")==aft.Gain("ab_roar"),true);
            var warm = PlumeLight.At(true,true,AfterburnerKind.Dump,1900,1,1,1,1.5);
            var blue = PlumeLight.At(false,false,AfterburnerKind.SprayRing,1900,1,1,1,1);
            Expect("同温不同构型色差", blue.Cool > warm.Cool+.4,true);
            Expect("未膨胀完的壅塞喷流有激波，完全膨胀消失",warm.Cells>.9 && blue.Cells==0,true);
            Expect("无加力无火光，亚声速无激波",PlumeLight.At(true,false,AfterburnerKind.Ring,1200,1,0,1,2).Glow==0 &&
                   PlumeLight.At(true,false,AfterburnerKind.Ring,1900,1,1,.7,1.6).Cells==0,true);
            foreach (string key in new[]{"J85","J79","RD-33","GTF1100"})
            {
                var d = Presets.Build(key);
                var voice = new EngineAcoustics(d);
                Console.WriteLine("  {0} fan {1:F1} Hz, BPF {2:F1} Hz, tip {3:F2} M, row {4:F1} Hz",
                    key,voice.FanHz,voice.BladeHz,voice.TipMach,voice.RowHz);
                var c = OffDesign.DeriveDesignConstants(d);
                double ab = d.Afterburner.Enabled ? 1 : 0;
                var s = new RealtimeSampler(d,c).SampleExact(1,0,0,ab);
                var o = OffDesign.Solve(d,0,0,1,ab,c);
                Expect(key+" 出口状态传至特效", s.Valid && s.NozzleMachE>0 &&
                    Math.Abs(s.NozzleMachE-o.NozzleMachE)<1e-6 &&
                    Math.Abs(s.NozzlePeOverAmbient-o.NozzlePeOverAmbient)<1e-6,true);
                Console.WriteLine("  {0} exit M={1:F3}, Pe/Pa={2:F3}",key,s.NozzleMachE,s.NozzlePeOverAmbient);
            }
        }

        private static void RunSoundRegression()
        {
            CheckAcoustics();
            CheckDirectionalEffects();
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
