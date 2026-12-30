# JetForge 1.3.1 — Audio credits and licenses / 音频署名与许可

JetForge's original source code, scripts and other original non-audio assets remain MIT, as described in the repository license. The WAV samples under this directory are separately licensed; MIT does not apply to these audio files. The distributable bundle is non-commercial because it includes non-commercial sound assets. No endorsement by the original creators is implied.

JetForge 原创源代码、脚本及其他原创非音频资产保留 MIT 协议。本目录的 WAV 音频采用单独协议，不能按 MIT 使用。含非商业音源的完整分发包须用于非商业目的。原作者不表示为本项目背书。

## Upstream sources / 上游来源

- **Rocket Sound Enhancement Default**, ensou04 / Rocket Sound Enhancement contributors, maintained by KSPModStewards, version 1.3.1 — [upstream project and license](https://github.com/KSPModStewards/RocketSoundEnhancementDefault), [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The sound pack has a different license from the RSE framework plugin. Eight adapted WAV files retain CC BY-NC-SA 4.0. Changes: mono conversion, resampling/cutting, loop crossfades, normalisation and mixing. Source directory: `Sounds/JetsTurbines`.
- **JetSounds**, original audio by JeanTheDragon; later maintained by Patrick_the_big and linuxgurugamer in JetSoundsUpdated (installed version 1.3.0.8). [Original author and license](https://forum.kerbalspaceprogram.com/topic/145737-113-jetsounds-jet-sound-replacement-mod-updated-82116/) · [JetSoundsUpdated source](https://github.com/linuxgurugamer/JetSoundsUpdated) · [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/). Nine adapted WAV files retain CC BY-NC 4.0. Changes: mono conversion, resampling, filtering, pitch adjustment, spectral/temporal processing, looping, mixing and gain/envelope shaping. The 28 supplied original OGGs matched the locally installed JetSoundsUpdated files byte for byte; only the nine processed WAVs are distributed, not the source OGGs.
- **JetForge original effect layers**, JetForge contributors. Three independently synthesized sound effects in this distribution are designated CC BY-NC-SA 4.0. Existing licenses previously granted for those original works are unaffected. Procedural generation scripts themselves remain MIT.

The original creators retain their respective copyrights and any applicable notices. The unmodified full upstream license texts accompany this notice: [CC BY-NC-SA 4.0](LICENSE.CC-BY-NC-SA-4.0.txt) and [CC BY-NC 4.0](LICENSE.CC-BY-NC-4.0.txt).

## File-by-file / 逐文件清单

| WAV filename | Source / 来源 | Original clip(s) / 原素材 | License / 协议 |
|---|---|---|---|
| `jf_air.wav` | RSE Default | Turbine_Air.wav | CC-BY-NC-SA-4.0 |
| `jf_air2.wav` | RSE Default | Turbine_Air-2.wav | CC-BY-NC-SA-4.0 |
| `jf_res250.wav` | RSE Default | Turbofan_Resonance-250hz.wav | CC-BY-NC-SA-4.0 |
| `jf_res50.wav` | RSE Default | Turbofan_Resonance-50hz.wav | CC-BY-NC-SA-4.0 |
| `jf_big180.wav` | RSE Default | Turbine_Big-180hz.wav | CC-BY-NC-SA-4.0 |
| `jf_whine.wav` | RSE Default | Turbine_Whine-2.1khz.wav | CC-BY-NC-SA-4.0 |
| `jf_ab_roar.wav` | RSE Default | Turbine_Bass-180hz.wav + Turbine_Big-180hz.wav | CC-BY-NC-SA-4.0 |
| `jf_ab_screech.wav` | RSE Default | Turbine_Small-1.8khz.wav + Turbine_Small-1.28khz.wav | CC-BY-NC-SA-4.0 |
| `jf_blade.wav` | JetSoundsUpdated | GE90_Running_High.ogg | CC-BY-NC-4.0 |
| `jf_fan.wav` | JetSoundsUpdated | CFM56_Running_High.ogg + GE90_Running_Low.ogg | CC-BY-NC-4.0 |
| `jf_row.wav` | JetSoundsUpdated | GE404_Running_Low.ogg + RR_Olympus_Running_Low.ogg | CC-BY-NC-4.0 |
| `jf_starter.wav` | JetSoundsUpdated | RR_Olympus_Startup.ogg + GE404_Startup.ogg | CC-BY-NC-4.0 |
| `jf_rundown.wav` | JetSoundsUpdated | GE404_Shutdown.ogg + CFM56_Shutdown.ogg | CC-BY-NC-4.0 |
| `jf_fanstart.wav` | JetSoundsUpdated | GE90_Startup.ogg + CFM56_Startup.ogg | CC-BY-NC-4.0 |
| `jf_fancoast.wav` | JetSoundsUpdated | GE90_Shutdown.ogg | CC-BY-NC-4.0 |
| `jf_valve.wav` | JetSoundsUpdated | GE404_Startup.ogg | CC-BY-NC-4.0 |
| `Events/jf_cutoff.wav` | JetSoundsUpdated | CFM56_Shutdown.ogg | CC-BY-NC-4.0 |
| `jf_buzz.wav` | JetForge contributors | Original procedural synthesis (gen_rotor_sounds.py) | CC-BY-NC-SA-4.0 |
| `jf_shear.wav` | JetForge contributors | Original procedural synthesis (gen_rotor_sounds.py) | CC-BY-NC-SA-4.0 |
| `jf_crackle.wav` | JetForge contributors | Original procedural synthesis (gen_sounds.py) | CC-BY-NC-SA-4.0 |

Reproducibility: `tools/gen_sounds.py` (RSE Default), `tools/gen_rotor_sounds.py` (synthetic), `tools/gen_recorded_rotors.py` (JetSoundsUpdated; run last). See the tool instructions. Sources were checked against locally installed licensed mod assets; upstream license declarations do not independently establish the rights of any third-party recordings used by their creators.
