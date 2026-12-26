# JetForge — install and first flight

> 中文说明见 [INSTALL.md](INSTALL.md)。

JetForge turns the engine from a bundle of hard-coded numbers into something you design: you set the
pressure ratio, the turbine entry temperature, the fan diameter, and it works out thrust, fuel
consumption and dry mass — then draws the shape and a cutaway. The intake is a separate part of equal
standing, with its own panel for capture area, throat ratio and compression surface.

## 1. Requirements

| Item | Value |
| --- | --- |
| KSP version | 1.12.0 – 1.12.99 (development and self-test run on 1.12.4) |
| Required | **ModuleManager**, **Waterfall**, **RocketSoundEnhancement**, **RocketSoundEnhancement-Config-Default** (RSE Default sound pack) |
| Optional | texture replacers such as ReStock, Real Solar System (the base sound layer steps aside) |
| Not verified | FAR, RO/RP-1 (both change aerodynamics and scale, so the numbers will differ) |

Waterfall and RSE are hard dependencies: the self-drawn plume was removed and is not coming back.
Drop both into `GameData` and you are done — `Waterfall.cfg` / `RSE.cfg` attach themselves through
`NEEDS[...]`. Missing them will not crash anything; you simply get no plume and only the mod's own
sound layers, and `KSP.log` will say `[JetForge] 缺少必需依赖：…` (missing required dependency).

## 2. Installing

1. Close the game.
2. **Merge** the `GameData` folder from the zip into the `GameData` folder of your KSP install.
   You should end up with `Kerbal Space Program/GameData/JetForge/Plugins/JetForge.dll`.
   If you see `GameData/JetForge/JetForge/...`, you have one folder too many — move it up.
3. Start the game and open the VAB. A wrong install will not crash, the parts just will not show up
   in the list.

## 3. First flight

**Placing an engine**

1. In the VAB or SPH, search the part list for `JetForge`.
2. Place the engine and add a JetForge or stock intake to the craft.
3. Right-click the engine and open **Engine designer**. In **Detailed** mode, configure individual components or start from a preset in **Library**. In **Simple** mode, set dimensions and cycle targets.
4. Review the design point and checks on the right. On narrow screens, select **Checks** on the left. Each mode keeps its own draft. Select **Apply** to update the part with the active draft.
5. In Detailed mode, use **Compressor map** to compare operating lines at different altitudes and Mach numbers. Open **Performance map** here or under **Performance** for net thrust, pressure ratio, map efficiency, surge margin and choke margin. **Test bench** uses the applied design for single points and throttle, altitude or Mach sweeps. Reopen each tool after editing to refresh its snapshot.

**Placing an intake**

The intake is a separate part that sits ahead of the engine. Right-click it → **intake designer**.

- Skeleton page: drag a station line to move it, drag across to change its radius, add or delete
  stations.
- Section page: nine presets (circle / ellipse / drum / rectangle / biconvex lens …) plus a free
  polygon, with X mirror, Y mirror or XY symmetry.
- The profile is turned into capture area, throat ratio, compression angle, stage count and duct bend,
  and those feed straight into performance.

## 4. Common questions

**The intake is not supplying air?**
Same vessel is enough — there is no distance limit. Check the "capture diameter" and "supply %"
readouts on the intake panel. A zero means the throat area came out as zero (give the capture diameter
or throat ratio a positive value).

**Changed a parameter and nothing happened?**
- Edit designs in the VAB or SPH. After saving a draft in the library, select **Apply** to update the part.
- To overwrite the other engines of the same part type on this craft, open **General** (**Parameters** in Simple mode) and select **Sync applied design**. Check the name before confirming. This replaces individually customized designs. The option appears when another engine of this type is present and the selected mode matches the applied design.

**Duplicated a part with ALT and the shape changed?**
Fixed. If you still see it, reload the craft once — that heals it — and please report the steps.

**Stuttering?**
Detailed mode uses live calculations by default. Simple mode builds its performance table automatically. If the game stutters in flight, check whether
you are carrying dozens of intakes (each updates its angle of attack and sideslip every physics frame).

**Where are the logs?**
`Kerbal Space Program/KSP.log`, search for `[JetForge]`. The self-test report is
`GameData/JetForge/selftest.log`.

## 5. Uninstalling

Delete the whole `GameData/JetForge` folder. Nodes left behind in save files will not crash the game;
they are ignored when the save loads.

## 6. How it computes (for the curious)

The design point is a real solve: intake → fan → splitter → LPC/HPC → combustor → turbines →
afterburner → nozzle, with mass flow, total pressure and total temperature passed station to station.
Compressors and turbines do work according to their own tip speeds and efficiencies, and the shafts
have to balance. Conventional twin-spool engines solve for independent steady speeds. The compressor map shows N1 and N2. The test bench reports shaft loads and relative residuals. Results beyond turbine or flow limits are estimates. Failed matches, single-spool, three-spool and nonstandard layouts use the baseline cycle. Synthetic map margins indicate trends only. Centrifugal stages use geometry-based work and diffuser losses. Older designs default to a 0.78 eye ratio, 22° backsweep, 16 blades, zero prewhirl and 85% diffuser recovery.

Model grades live in the development docs: which parts are conservation equations, which are empirical
correlations, which are game approximations — all marked. Grades are not inflated for looks: where the
model cannot say, it says so.
## Audio licensing

The bundled audio has separate CC BY-NC-SA 4.0 and CC BY-NC 4.0 licenses; the complete distribution is non-commercial. See [GameData/JetForge/Sounds/AUDIO_LICENSE.md](GameData/JetForge/Sounds/AUDIO_LICENSE.md) for file-by-file terms and credits. Original source code remains MIT.
