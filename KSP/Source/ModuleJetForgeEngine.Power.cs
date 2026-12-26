using System;
using JetForge.Core;
using UnityEngine;

namespace JetForge.KSP
{
    public partial class ModuleJetForgeEngine
    {
        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public string powerSource = "HP";

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public float shaftMW;

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public float shaftKW;

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = false)]
        public float generatorPercent = 100;

        [KSPField(guiActive=true, guiName="#autoLOC_JF_pto_accepted", guiUnits=" EC/s", guiFormat="F4")]
        public float acceptedEC;
        [KSPField(guiActive=true, guiName="#autoLOC_JF_pto_mechanical", guiUnits=" kW", guiFormat="F2")]
        public float mechanicalKW;

        [KSPField(guiActive=true, guiName="#autoLOC_JF_pto_actual", guiUnits=" kW", guiFormat="F2")]
        public float extractedKW;
        private double _kjPerEC = PowerTakeoff.DefaultKJPerEC;
        internal double KjPerEC => _kjPerEC;
        private void LoadPowerSettings()
        {
            var nodes = GameDatabase.Instance.GetConfigNodes("JETFORGE_POWER");
            _kjPerEC = PowerTakeoff.ParseKJPerEC(nodes.Length == 0 ? null :
                nodes[nodes.Length - 1].GetValue("kJPerEC"));
        }

        private readonly ShaftBudget _power = new ShaftBudget();
        private float _powerTime = float.NegativeInfinity;
        private bool PowerLive => HighLogic.LoadedSceneIsFlight && vessel != null && !vessel.packed &&
            EngineIgnited && !flameout && isEnabled && enabled;

        public double MechanicalPowerKW => PowerLive ? mechanicalKW : 0;
        public double AvailableMechanicalEnergyKJ => PowerLive ? _power.RemainingKJ : 0;
        public double TakeMechanicalEnergyKJ(double requestedKJ)
        {
            return PowerLive ? _power.Draw(requestedKJ) : 0;
        }

        private void ResetPower()
        {
            acceptedEC = extractedKW = mechanicalKW = 0;
            _power.Reset(0);
        }

        private double SupplyPower(double thrust, double flow, double fuelTps, double dt, double n3)
        {
            if (!PowerLive || !(dt > 0) || !(shaftMW > 0 || shaftKW > 0)) return thrust;
            double rpm = powerSource == "LP" || UseSimple || Design == null || Design.ShaftCount < 2
                ? readN1 : Design.ShaftCount == 3 ? n3 : readN2;
            var p = PowerTakeoff.Solve(thrust, flow, vessel.srfSpeed, fuelTps * 1000,
                rpm / 100, powerSource == "Free", 1000.0 * shaftMW + shaftKW, generatorPercent, _kjPerEC);
            if (_powerTime != Time.fixedTime)
            {
                _powerTime = Time.fixedTime;
                extractedKW = (float)(p.MechanicalKW + p.ElectricRate * _kjPerEC / PowerTakeoff.GeneratorEfficiency);
                mechanicalKW = (float)p.MechanicalKW;
                _power.Reset(p.MechanicalKW * dt);
                if (p.ElectricRate > 0)
                    acceptedEC = (float)(-part.RequestResource("ElectricCharge", -p.ElectricRate * dt) / dt);
            }
            return p.ThrustN;
        }
    }
}
