# Power tree, startup and thermal validation

description: Verify power architecture, regulator stability, startup sequencing, protection and worst-case thermal margins. Use for supply design beyond nominal rail labels and generic decoupling.
topics: power-tree, sequencing, startup, regulator, thermal, inrush
requires: engineering-design-basis
tools: sch_get_component, sch_list_nets, datasheet_fetch, pdf_find_text, pcb_get_component_info

## Workflow
1. Build a rail table: input range/transients, output range, steady/peak load, ripple,
   enabled state, sequence, source and loads. Count real consumers and simultaneous modes.
2. Check regulator recommended operation, dropout at load/temperature, efficiency and
   quiescent current. For an LDO estimate P=(Vin-Vout)*Iout+Vin*Iq; calculate worst-case
   junction temperature with an appropriate thermal model and actual board conditions.
3. Verify input/output capacitor effective capacitance, ESR window and stability from
   the exact regulator datasheet. Check buck inductor ripple, saturation/peak current,
   diode/FET ratings, loop compensation and switching layout against the reference design.
4. Examine startup, soft-start, inrush, UVLO/OVP, power-good/reset timing, enable defaults,
   discharge, reverse current and backfeeding through signal pins or USB/programmers.
5. Check every power/ground pin including analog supplies, backup rails and exposed pads.
   Derive decoupling values and placement from the actual device; one universal 100 nF
   per pin is a heuristic, not evidence that the PDN meets transient requirements.
6. Size connectors, fuses, switches, copper and vias for current, voltage drop, temperature
   and faults. Do not treat IPC-2221 estimates or a fixed via-current number as a rating.
7. Check switching/decoupling return loops, sense/Kelvin connections, thermal copper and
   isolation boundaries. Load copper-and-return-paths and power-design only when needed.

## Verification
Report nominal and worst-case margins, startup/fault assumptions and evidence. Use actual
simulation/measurement for stability and transient claims; ERC/DRC alone is insufficient.
