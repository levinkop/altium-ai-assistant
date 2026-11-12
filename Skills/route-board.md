# Semi-automatic board routing

description: Plan and execute routing with the route_* tools (Altium has no public autorouter API).

requires: edit-verify-loop

## When to use
The user asks to route the board or specific nets.

## Steps
1. Assess the state: `pcb_list_unrouted` (ratsnest), `pcb_list_rules`, `pcb_get_stackup`,
   `pcb_list_diff_pairs`. Read design rules for widths/clearances — respect them.
2. Plan the strategy: power/high-current nets first (wider tracks per rules), then clocks
   and high-speed (short, direct, length targets), then general signals. Prefer Top for
   short local routes, use inner layers for long crossings. State the plan (@@PLAN@@).
3. Fan out dense SMD parts first: `route_fanout(designator)` for BGAs/QFPs/connectors.
4. Route net by net: `pcb_net_topology(net)` to get pad coordinates, then
   `route_net(net, waypoints, width_mm)` with waypoints in mm. Use
   [x, y, "Layer"] waypoint form to drop a via and switch layers.
5. Diff pairs: `route_diff_pair(pair_name, waypoints, width_mm, gap_mm)`.
6. Length-critical nets: `pcb_length_report(net)` before/after; add accordion
   segments with extra waypoints when length must increase.
7. Clean up: `route_cleanup()` removes zero-length/duplicate tracks.
   `pcb_repour_polygons(net)` after copper changes.
8. Verify: `pcb_run_drc` + `pcb_list_unrouted` must both be clean. Report remaining issues.

## Rules
- Never route through keepouts or across the board outline; check `pcb_get_board_shape`.
- Do not change track widths below the rule minimum — check `pcb_list_rules` first.
- Batch many segments via `pcb_apply_eco`/`eco_apply` when the path is fully planned.
