# JetForge

Parametric custom jet engines for KSP. **Draw the geometry, get the performance**: fan and
compressor sizes, combustor and turbine geometry decide thrust, fuel burn, bypass ratio, overall
pressure ratio and every spool speed. You do not type in performance and get a curve back.

Installing, first flight and common questions are in `INSTALL.md` at the package root
(`INSTALL.en.md` is the English version).

## 1.3.1 — Startup/shutdown audio and multi-spool fixes

- Expanded RSE mixing to 18 loop roles. Fan and core startup, shutdown and coast-down layers are independently mixed, retaining engine-type, RPM and observer-direction coupling.
- Fixed symmetric intakes contributing flow from only one side; updated in-game stock intake airflow calibration while preserving the engine inlet limit.
- Corrected idle fuel scheduling, self-sustaining operating points and compressor surge criteria to reduce anomalous in-game thrust and false triggers.
- Improved twin- and three-spool operating-point matching and rotor state solving; added operating-point and audio regression coverage.
- Audio retains RSE Default and JetSoundsUpdated recorded derivatives and existing original effects, with per-file licenses in `GameData/JetForge/Sounds/AUDIO_LICENSE.md`.

## 1.3.0 — Engine geometry, audio and power extraction

- Stage editing for compressors and turbines includes hub-to-tip ratio and annulus area, with constant outer, mean and inner diameters as alternatives to tapering. The casing, blade clearances and cutaway views are better aligned.
- Waterfall plumes have distinct core, translucent body and turbulent edge layers that follow the active nozzle. Updated startup, shutdown, fan and compressor audio uses 16 runtime loop roles and 3 event types, with engine-specific, RPM-, load- and view-dependent mixing.
- A designer page supports electrical generation and a mechanical-energy API; settings are saved with the design. Fixed a false lean-flameout condition affecting high-bypass turbofan presets.
- **Audio assets:** the distributable package retains the recorded-audio preview timbre, with adaptations of Rocket Sound Enhancement Default (CC BY-NC-SA 4.0) and JetSoundsUpdated / JetSounds (CC BY-NC 4.0), plus three original synthesized effects. Source code remains MIT; audio is separately licensed, and the complete package is for non-commercial use.

## 1.1.2 — Fuel control and surge protection

- When you advance the throttle from idle, the controller meters main fuel according to rotor response. Hydromechanical and later systems adjust variable vanes and open bleed valves ahead of acceleration. FADEC also trims fuel using live compressor margins.
- Idle thrust now follows flight conditions. Afterburner fuel is counted separately. Right-click the engine in flight to see main fuel flow, vane closure and bleed fraction.
- Newly loaded J79, J57 and J85 presets use hydromechanical control. The RD-33 uses analog control and the GTF1100 uses FADEC. Existing designs retain their settings. To enable protection, select a controller in the designer and apply the changes.

## Hard dependencies

Since phase five this mod **requires** both of these:

| Mod | What for | Without it |
| --- | --- | --- |
| **Waterfall** | Layered plume and heat haze. Nozzle pressure mismatch affects shock visibility. Burner type and operating point affect colour. | No plume. The self-drawn plume was removed in phase five and is not coming back. |
| **RocketSoundEnhancement** | Install RocketSoundEnhancementDefault with RSE. Inlet, exhaust and crackle levels depend on viewing angle. Blade tones follow fan RPM, reduction gear and blade count. Compressor rows follow their own shafts. Dry volume follows thrust load. Reheat uses actual afterburner fraction. | Local audio plays until RSE takes over. Installing RSE without the default sound pack leaves six dry layers without clips. |

Nothing to configure once both are in `GameData`: `Waterfall.cfg` / `RSE.cfg` attach themselves
when they detect them (`NEEDS[...]`).

Missing a dependency does not crash anything: parts still attach, compute and fly, and `KSP.log`
gets one line saying what is missing.

## Contents

```
GameData/JetForge/
  Parts/JetForgeEngine.cfg        engine part (carries one default two-spool turbofan)
  Parts/JetForgeIntake.cfg        standalone intake part (you draw the profile)
  Localization/{zh-cn,en-us}.cfg  part names and descriptions in two languages
  Waterfall.cfg / WaterfallTemplates.cfg   plume (9 FX: dry/afterburner × cold/mid/hot)
  RSE.cfg                         RSE sound group (group name = engineID = JetForge)
  Sounds/                         18 loops (RSE Default and JetSounds derivatives plus original effects; separate CC licenses)
  Sounds/Events/                  Pressure release on shutdown. The rotor loops continue to wind down.
  Textures/                       8 texture sets (cold/hot/inner/casing/lip/nozzle petals/intake in+out) + normals
  UserDesigns/                    your saved designs (appears once you run the game)
  Plugins/JetForge.dll            the plugin itself
```

## Using it

Right-click the engine in the VAB or SPH and open **Engine designer**. Detailed mode groups eleven pages under Design, Components and Analysis. Turbojets hide the Fan page. Simple mode has **Parameters** and **Performance**. Each mode keeps a separate draft. Select **Apply** to update the part’s shape and performance.

- **General** sets the engine type, technology era, design conditions and controls. **Exhaust** covers nozzles, thrust vectoring and afterburning.
- **Design wizard** generates a starting design from the mission, technology era and thrust target. In **Library**, load presets, save drafts, compare designs or restore previous versions. Select a saved name to see the available actions.
- In **Cutaway**, hover for dimensions or select a component to edit it. For movable nozzles, the solid line shows the idle position and the blue dashes show full opening. In flight, the petals move with power and reheat. Waterfall plumes and heat haze follow the lip.
- Under **Compressor**, choose **Centrifugal**. Exit diameter sets the rim size. Eye ratio sets the inlet diameter relative to the exit. The hub ratio applies at the eye. Backsweep is measured from radial. Positive prewhirl follows shaft rotation. Blade count and diffuser recovery are adjustable.
- Check first-stage rim speed, the speed constraint and group pressure ratio. If the eye limits flow, widen it or reduce the hub ratio. After increasing wheel diameter, recheck turbine capacity, exhaust temperature and shaft balance. Older designs use defaults for missing fields and recalculate centrifugal performance.
- In **Compressor map**, choose LPC or HPC and switch between pressure ratio and efficiency. Set altitude and Mach to plot 21 throttle settings from idle to full power in green. Purple shows the design conditions at the same afterburner setting. Move the throttle slider to read corrected speed, corrected flow and margins. Gaps indicate missing data.
- Open **Performance map** from the compressor page to start with surge margin at the selected throttle, compressor and afterburner setting. Switch between net thrust, pressure ratio, map efficiency, surge margin and choke margin without recomputing the grid. Negative margins shade toward red, positive toward green and zero is yellow. Grey indicates missing data. Hover for exact cell values.
- **Performance** shows design-point data. In Detailed mode, **Performance map** previews the draft and **Test bench** tests the applied design. Both read the design when opened.
- The right panel shows a live preview and design checks. On narrow screens, select **Checks** on the left.
- To overwrite matching engines, select **Sync applied design** under **General** or **Parameters**. Check the design name first. Confirming replaces custom settings on other engines of the same part type.
- The intake is a separate part with its own designer. The interface follows the game language and supports Chinese and English.

## Editing an intake in the hangar

Attach a standalone intake, open its designer from the part menu and choose **Edit in hangar (3D)** under Design. Click an inner contour or use the arrows to select a station. Orbit, pan and zoom as usual. Try an oblique view if rings overlap or a handle points towards the camera.

- **Size** changes width with green handles and height with blue ones. Stretching a circle makes an ellipse. Drag the centre to offset the section.
- **Move** uses gold along the duct, green across and blue vertically. Moving an end changes the length while keeping the part origin midway between the ends.
- **Tilt** adjusts pitch with blue handles and yaw with green ones. Drag along the duct up to ±45°. **Points** lets you convert a contour to a polygon and drag its vertices.
- **Duplicate** inserts an independent copy halfway to the next station, or towards the previous one at the exit. The limit is 24 sections. **Copy** also works across intakes. **Paste section** preserves the destination axial station. **Paste outline** also preserves offsets, tilt and wall thickness.
- Hold Shift for fine movement. Esc during a drag cancels that drag. Undo keeps 32 steps. **Apply and return** writes the design to the part and its symmetry counterparts. **Cancel** or Esc outside a drag discards the hangar edits.

## Known trade-offs

- Conventional twin-spool engines solve for independent steady speeds. The compressor map shows N1 and N2. The test bench reports shaft loads and relative residuals. Results beyond turbine or flow limits are estimates. Failed matches, single-spool and nonstandard layouts can use the baseline cycle; three-spool matching has been improved. Synthetic map margins indicate trends only. Centrifugal speed lines span 35% to 105% corrected speed. The twin-spool readout flags estimates outside the map or above the rim speed limit.
- Design point and rated point are not separated: lighting the afterburner recomputes the design
  point as an "afterburner rating" (+29% thrust, +91% SFC).
- The turbofan's best SFC sits at lower throttle than a real engine (real ones: 85–95%).
- Nacelle diameter is solved from "equivalent capture area", so it differs from real engine casings by
  roughly 25% (presets correct it with `NacelleDiameter`).
- Length estimate is within ±8–10% of real engines; dry mass runs heavy for composite fans (GTF kind).
- GTF1100 computes a bypass ratio of 6.8 against 12.5 on the real engine: this model cannot squeeze
  the core flow area that small.
- The gearbox models mass, 1/η loss and inertia only — **no compliance (torsional vibration)**.
- Three-spool matching uses gameplay-oriented approximations; results without real maps indicate trends only.
## Audio licenses

See [Sounds/AUDIO_LICENSE.md](Sounds/AUDIO_LICENSE.md) for file-by-file credits, source clips and full license texts. MIT does not cover the audio.
