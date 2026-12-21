using JetForge.Core;

namespace JetForge.Test
{
    internal static partial class Program
    {
        private static void RunMeterCases()
        {
            var d = Presets.Build("RD-33");
            d.TechName = "1990s";
            d.Control = ControlKind.Fadec;
            d.Afterburner.Enabled = true;
            var sampler = new RealtimeSampler(d, OffDesign.DeriveDesignConstants(d), 40);
            var table = FuelSchedule.Build(sampler, 0, 0, 0);
            Expect("主油表有效", table.Valid, true);
            var hot = new FlightCompression {
                High = new CompressorReading { Valid = true, Point = new MapPoint(.97, 1, 1, .9), Surge = -3, Choke = 20 }
            };
            d.Hpc.Vigv = d.Hpc.Bleed = true;
            d.Hpc.BleedFrac = 0;
            var ctl = new FuelController();
            var normal = new FuelController();
            var safe = new FlightCompression { High = hot.High };
            safe.High.Surge = 25;
            normal.Step(d, table, safe, 1, .8, 95, 1100, 0, 1, .02);
            ctl.Step(d, table, hot, 1, .8, 95, 1100, 0, 1, .02);
            Expect("相同杆位下裕度不足直接减油", ctl.Meter.LimitingSurge && ctl.Loop.Fuel < normal.Loop.Fuel, true);
            Expect("数字调节同时关静子、开放气", ctl.High.Closure > normal.High.Closure && ctl.High.Bleed > normal.High.Bleed, true);
            var wet = sampler.SampleExact(1, 0, 0, 1);
            double before = wet.FuelFlow;
            Expect("加力油独立", wet.AbFuelFlow > 0, true);
            var wetTable = FuelSchedule.Build(sampler, 0, 0, 1);
            Check("加力表仅反查主油", wetTable.MaxFuel, before - wet.AbFuelFlow, .01);
            var r = new FlightStepResult { Sample = wet, Mode = FlightMode.Running, ThrustN = wet.Thrust };
            ctl.Apply(ref r);
            Check("实际耗油包含一次加力油", r.FuelTps * 1000, ctl.Loop.Fuel + wet.AbFuelFlow, .001);
            Check("推力耗油率一致", r.Sfc * r.ThrustN / 3600, r.FuelTps * 1000, .001);
            Expect("放气损失推力且不改参考点", r.ThrustN < wet.Thrust && wet.FuelFlow == before, true);
            ctl.Reset();
            d.Control = ControlKind.Analog;
            ctl.Step(d, table, hot, 1, .8, 95, 1100, 0, 1, .02);
            var analogReference = new FuelController();
            analogReference.Step(d, table, safe, 1, .8, 95, 1100, 0, 1, .02);
            Expect("模拟控制按加速需求预开放气，不依赖裕度反馈",
                !ctl.Meter.LimitingSurge && ctl.High.Bleed > 0 &&
                ctl.High.Bleed == analogReference.High.Bleed && ctl.Loop.Fuel == analogReference.Loop.Fuel, true);
            d.Hpc.Vigv = d.Hpc.Bleed = false;
            d.Control = ControlKind.Fadec;
            ctl.Step(d, table, hot, 1, .8, 95, 1100, 0, 1, .02);
            Expect("没有执行机构不动作", ctl.High.Bleed == 0 && ctl.High.Closure == 0, true);
            d.Control = ControlKind.None;
            ctl.Step(d, table, hot, .6, .8, 105, 2200, 0, 1, .02);
            Check("无控按杆位直接计量", ctl.Loop.Fuel, table.MinFuel + .6 * (table.MaxFuel - table.MinFuel), .001);
            ctl.Reset();
            Expect("停车复位", !ctl.Ready && ctl.Bleed == 0 && !ctl.Meter.Primed, true);
        }
    }
}
