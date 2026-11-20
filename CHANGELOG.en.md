# Changelog

This file records only what a player can notice. Item-by-item technical detail lives in
`docs/phase2-mod.md` (not shipped in the release package).

> 中文版见 [CHANGELOG.md](CHANGELOG.md)。

## 1.0.0 — first release

### Added

- **Geared turbofan (GTF)**: the fan page gains a **gear ratio** (1 = direct drive, adjustable 1–4) and a
  **gear efficiency**. The gearbox lets the low-pressure shaft and the fan turn at their own speeds, at
  the cost of gearbox mass (hundreds of kilograms), 1/η mechanical loss, a longer engine and more shaft
  inertia (slower to accelerate). New preset **GTF1100** (PW1100G-class geared turbofan): fan Ø2.06 m,
  gear ratio 3.0, about 103 kN.
- **Intake as its own part**: a separate part with its own editor window (section skeleton / single
  section profile / parameters). Draw any section you like (nine presets + free polygon + X/Y mirror + XY
  symmetry); the profile becomes the 3D shape directly.
- **Real shock model**: supersonic intake recovery is solved stage by stage through normal shock /
  θ-β-M oblique shock / cone shock. Past the maximum deflection angle for that Mach number the intake is
  reported as unstarted (shock detached) and recovery falls back to a normal shock.
- **Stock intake compatibility**: stock intakes on the same vessel can feed a JetForge engine; with two or
  more, flow is taken as the largest of their individual demands instead of being counted twice.
- **Variable centre cone**: pushes forward with Mach number at supersonic speed and narrows the throat
  (can be switched off).
- **Compressor map**: surge line, choke line, working line and surge margin, visible in the heat map.
- **Per-shaft torque balance**, **geometry interface checks** (mismatched inlet/outlet areas are
  reported), and a **three-tier fault ledger** (design warning / operating risk / actual event, with the
  same defect never punished twice).
- **Engine test bench** (designer readout page): sea-level static thrust, operating points across
  altitude / Mach / throttle, SFC curves.

### Fixed

- **Parts turned transparent after ALT-copy or symmetry**: the clone shared one mesh instance with the
  original, and a rebuild destroyed the other part's mesh. Meshes now retire late and only when nothing
  references them, and the stock model is hidden only after our own shape is confirmed present.
- **Two engines of the same type drifted apart**: the designer's "build mesh" bypassed the normal commit
  path. It now goes through `ApplyDesign` (propagating by design fingerprint), plus a "sync all same type"
  button for saves that have already diverged.
- **Flight thrust larger than the panel**: stock KSP remaps throttle with `Lerp(min,1,input)` and we
  inverted that mapping from the raw throttle, inventing up to 18% at low throttle. Both sides now use the
  same throttle definition; round-trip error 0.00%.
- **Stock intakes handing out too much flow**: capture area is now the smaller of "measured at the mouth"
  and "converted from the cfg area", without multiplying by scale² a second time.
- **Intake: vertical guides unclickable / dragged points jumping / side view upside down**: hit order now
  puts the guides first, visual and hit width share one constant; dragging is incremental and freezes the
  view; the side-view direction is corrected.
- **Intake sections twisting**: loops starting at different angles made the loft spiral; start points are
  now normalised as an invariant.
- **Stutter in flight**: removed per-frame waste on the flight path (whole-scene mesh sweep, intake
  fingerprint comparison, self-heal polling).
- **Intake angle of attack / sideslip always zero**: `PartModule.FixedUpdate` is never called by KSP (it
  has to be `OnFixedUpdate`).

### Known limitations

- Off-design fan speed follows "shaft speed / gear ratio", consistent with the design point (verified in
  section 107: change only the gear ratio and the fan tip speed is exactly 1/3 of direct drive both at the
  design point and at 70% speed). **Gearbox inertia is modelled** (thin ring, radius of gyration 0.3×fan
  radius, folded onto the low-pressure shaft; on GTF1100 110 kg → 4.2 kg·m², 0.5% of the LP shaft,
  verified in section 109: acceleration slows in proportion to J). **Not modelled: gearbox compliance
  (torsional vibration)** — today the gearbox only shows up as mass, 1/η mechanical loss, a longer engine
  and this one inertia term.
- Cone shock is approximated by an equal-deflection oblique shock plus 1.25× loss (no closed form);
  published charts show 20–30% higher loss at the same deflection.
- The stock intake `area × 64` conversion has only ever been matched against one sample (CircularIntake);
  other parts fall back to measuring the shape.
- Length estimate is within ±8–10% of real engines; dry mass runs heavy for composite fans (the GTF kind).
- GTF1100 computes a bypass ratio of 6.8 against 12.5 on the real engine: this model cannot squeeze the
  core flow area that small.

## Archive

- The 0.x phase (before 2026-11) was internal development with no public release; day-by-day changes are
  in the repository history and in `docs/phase2-mod.md` §1–§133.