# Copper pours, planes and return paths

description: Create or audit polygons, internal-plane assignments, return paths and stitching vias. Use for ground pours, isolated copper and plane connectivity questions.
requires: edit-verify-loop
tools: pcb_list_primitives, pcb_get_layer_stack, pcb_get_net_info, pcb_add_polygon, pcb_repour_polygons, pcb_add_stitching_vias, pcb_set_internal_plane_net, pcb_rule_get, pcb_run_drc

## Workflow
1. Read the layer stack, net names, outline/cutouts, existing polygons and rules.
   Distinguish positive-layer polygon pours from negative internal-plane layers.
   Establish the intended supply/return nets from the circuit rather than a name guess.
2. Inspect clearances, polygon/plane connection styles, thermal spokes, neck widths,
   island removal and pour priority. Use rules-setup and documented rule properties;
   if a property cannot be inspected/set, identify the exact Altium UI check required.
3. Plan the boundary on a valid layer inside the board. Verify no keepout/cutout or
   critical return path is unintentionally bridged or severed. Create the requested
   pour or plane assignment, then repour and read back available geometry/net data.
4. Plan stitching vias from actual connected copper and obstacles. A grid-based helper
   does not establish safe locations or continuous copper on every traversed layer.
   Inspect a small trial before extending it and verify via net, span and clearances.
5. Check critical signal reference continuity, isolated islands, thermal connections and
   power necks. Run DRC and unrouted checks after repour, not just before it.

## Completion
Report which connections are proven and which need poured-copper/plane inspection.
Primitive counts and a clean DRC alone do not prove current capacity, PDN impedance,
return-path quality or successful electrical contact to every intended pad.
