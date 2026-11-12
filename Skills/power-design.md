# Power delivery and decoupling design

description: Power distribution on the board: rail planning, decoupling strategy, plane/copper sizing for current, voltage drop, stitching vias, thermal relief. Use when working on power nets, regulators, planes or when the user asks about current capacity of the power path.

topics: power, decoupling, plane, stitching, current, voltage-drop, regulator, thermal-relief, rail

## When to use
The user adds or reviews a power rail (regulator output, battery, connector), asks about decoupling, wants ground planes/stitching, or asks whether a trace/plane carries enough current.

## Workflow
1. Inventory the rails: `sch_list_nets` / `sch_list_components` - list power nets and the regulators; `pcb_get_net_info(net)` for existing nets.
2. For each rail determine: nominal voltage, max current, ripple requirement. Ask the user for current when it is not derivable - never guess a load current.
3. Size the copper (reference-standards: trace-current table / IPC-2221): choose track width or a plane for the worst-case current with >=2x margin. For >0.5 A prefer a plane or polygon pour on a layer.
4. Decoupling plan (component-selection): 100 nF per IC power pin + bulk caps; place near the pins; keep the loop small (cap-to-VDD and cap-to-GND via/pad close together).
5. Planes:
   - Assign a solid GND plane layer (check `pcb_get_stackup`); power rail can share a split plane if needed (flag the split: no trace may cross the split on the adjacent signal layer).
   - Add polygon pours for GND and power rails: `pcb_add_polygon(net, layer, points)`; repour after edits (`pcb_repour_polygons`).
   - Connect pads to the plane with thermal relief (in the pad's plane settings - set in the GUI or note it) so soldering is not starved.
6. Stitching: `pcb_add_stitching_vias(net="GND", ...)` places vias on a grid inside the pours to tie the plane layers and reduce ground return path. Use spacing ~1/20 of the wavelength of the highest frequency of interest (e.g. ~2-3 mm for digital boards, tighter for RF).
7. Verify:
   - `pcb_run_drc` (plane/clearance violations), `pcb_get_net_info(net)` for via/segment counts.
   - Voltage drop check for long, high-current paths: compute with electrical-calc (R = rho*L/A) and report mV dropped; widen or add parallel tracks if needed.

## Rules
- A load current is a fact to be asked or read - never assume it.
- Keep decoupling caps next to the pins they serve; a cap far away does not decouple.
- Ground return is as important as the supply: a split plane under a high-speed trace is a real problem.
- Verify the finished power path with DRC and a length/geometry report; offer to widen with approval.
