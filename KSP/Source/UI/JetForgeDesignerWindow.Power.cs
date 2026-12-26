using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    public partial class JetForgeDesignerWindow
    {
        private string _drive;
        private float _mw, _kw, _share;
        private bool _powerEdited;

        private void ReadPowerDraft()
        {
            if (_target == null) return;
            _drive = _target.powerSource;
            _mw = _target.shaftMW;
            _kw = _target.shaftKW;
            _share = _target.generatorPercent;
            _powerEdited = false;
        }

        private void ApplyPowerDraft()
        {
            if (!HighLogic.LoadedSceneIsEditor || !_powerEdited) return;
            _target.powerSource = _drive;
            _target.shaftMW = _mw;
            _target.shaftKW = _kw;
            _target.generatorPercent = _share;
            _powerEdited = false;
        }

        private void DrawPowerPage()
        {
            if (!_powerEdited) ReadPowerDraft();
            Section(Loc.T("取功位置", "Power source"));
            GUILayout.BeginHorizontal();
            string drive = _drive;
            if (OptionButton(_drive == "HP", Loc.T("高压轴", "HP shaft"))) drive = "HP";
            if (OptionButton(_drive == "LP", Loc.T("低压轴", "LP shaft"))) drive = "LP";
            if (OptionButton(_drive == "Free", Loc.T("自由涡轮", "Free turbine"))) drive = "Free";
            GUILayout.EndHorizontal();
            Section(Loc.T("取功与分配", "Power and split"));
            float mw = Mathf.Round(2 * SliderTrack(Loc.T("取功粗调", "Coarse"), _mw, 0, 30, _mw.ToString("F1")+" MW")) / 2;
            float kw = Mathf.Round(SliderTrack(Loc.T("取功微调", "Fine"), _kw, 0, 500, _kw+" kW"));
            float share = Mathf.Round(SliderTrack(Loc.T("发电占比", "Generator"), _share, 0, 100, _share+"%"));
            if (drive != _drive || mw != _mw || kw != _kw || share != _share)
            {
                _drive = drive; _mw = mw; _kw = kw; _share = share;
                _powerEdited = true;
                _status = Loc.T("点击应用保存本台发动机的取功设置", "Apply to save power settings for this engine");
            }
            double total = _mw * 1000 + _kw, electric = total * _share / 100;
            Section(Loc.T("按请求功率估算", "At requested power"));
            GUILayout.Label(Loc.T("总取功  ", "Total  ") + total.ToString("F0") + " kW", _body);
            GUILayout.Label(Loc.T("发电  ", "Generation  ") + (electric * PowerTakeoff.GeneratorEfficiency / _target.KjPerEC).ToString("F4") + " EC/s", _body);
            GUILayout.Label(Loc.T("机械输出  ", "Mechanical  ") + (total - electric).ToString("F2") + " kW", _body);
            Note("1 EC = " + _target.KjPerEC + " kJ");
            Note(Loc.T("取功设为零即可关闭。实际发电受轴功率和电池余量限制。", "Set power to zero to disable. Shaft power and battery capacity limit delivery."));
            Note(Loc.T("点击应用保存到当前发动机。", "Apply to save to this engine."));
        }
    }
}
