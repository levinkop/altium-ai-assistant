# High-speed design workflow

description: Signal-integrity-aware design for high-speed nets: stackup and impedance, controlled impedance routing, length matching, differential pairs, return paths. Use when the design has USB/DDR/PCIe/Ethernet/clock/other high-speed signals or the user asks about impedance/length matching.

topics: high-speed, impedance, si, signal-integrity, length, matching, differential, stackup, ddr, usb, pcie, clock, return-path

## Applicability
All numerical examples below are starting estimates, not normative requirements.
The exact device/reference design, operating corners and fabricator constraints govern.
Load engineering-design-basis for decisions; report assumptions and unresolved margins.
USB 3.x commonly targets 90 ohms differential; PCIe commonly 85 ohms. Do not
classify USB3 as 85 ohms. Termination and allowed skew are controller/interface specific.


## When to use
The board has high-speed interfaces (USB 2.0+, Ethernet, DDR, PCIe, HDMI, RF), or the user asks to route/verify critical nets, set up an impedance stackup, or match trace lengths.

## Workflow
1. Identify the critical signals: `sch_list_nets` + `sch_list_components`; classify by family (USB: D+/D-, 90-ohm differential; Ethernet: 100-ohm diff; DDR: 50-ohm single-ended, data groups; clock: 50-ohm; USB3: commonly 90-ohm diff; PCIe: commonly 85-ohm diff). Confirm the target impedance with the user or the controller datasheet.
2. Stackup (`pcb_get_stackup`): a controlled-impedance stackup needs a solid reference plane next to the signal layer. For 4 layers use SIG/GND/PWR/SIG (2 signal layers referenced to planes). Note: impedance depends on dielectric thickness - report the target and recommend the fab's impedance-controlled stackup (they fine-tune the dielectric).
3. Rules (rules-setup + `pcb_rule_create_clearance`/`pcb_rule_create_width`): set explicit width/clearance rules for the high-speed net classes.
4. Routing (`route-board`): route critical nets first, shortest and direct, over an unbroken reference plane. No vias unless needed; if vias are required keep the reference plane continuous around them.
5. Differential pairs: use `pcb_list_diff_pairs` to check pairs exist. Follow `route-board`:
   `route_diff_pair` supports a straight Top-layer section only; bends and pad escapes
   require independently verified routes. Never claim constant gap through arbitrary bends.
6. Length matching: `pcb_net_length_target(net, target_mm, tolerance_mm)` for the desired length (from the datasheet: e.g. DDR byte-lane matching, USB D+/D- equal length). Report each net's length and delta; add accordion (meander) via extra waypoints when a net is too short.
7. Return path check: the reference plane under each critical trace must be solid (no slot/split crossing). Check pours and note any split planes.
8. Verify: `pcb_run_drc` (clearance/shorts), `pcb_length_report`/`pcb_net_length_target` for matching, and state that final SI validation needs a simulation/solver (Altium Signal Integrity or a field solver) - the CAD checks are necessary but not sufficient.

## Common numbers (verify against the controller datasheet)
- USB 2.0: commonly 90 ohm differential. Skew limits and external series termination
  depend on the exact controller/reference design; no universal resistor or length delta.
- USB 3.x: commonly 90 ohm differential; PCIe: commonly 85 ohm differential.
- Ethernet 100BASE-TX / 1000BASE-T: 100 ohm differential.
- DDR3/DDR4: 50 ohm single-ended; data/address/command groups matched within ~+/-20-50 mil (per the controller's requirements).

## Rules
- Never state an impedance as "solved" without a controlled stackup and a solver/calculator; CAD routing only ensures geometry.
- Keep ground reference solid; a trace over a split plane is the classic high-speed bug.
- Match lengths in groups per the controller datasheet, not by guess.
