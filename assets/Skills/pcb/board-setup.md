# PCB outline, mechanics and layer stack setup

description: Configure board geometry, mechanical constraints and a manufacturer-backed layer stack. Use before placement or when changing board dimensions or layers.
requires: edit-verify-loop
tools: pcb_get_outline_vertices, pcb_get_board_shape, pcb_set_board_outline, pcb_get_layer_stack, pcb_add_layer, pcb_set_layer_property, pcb_set_dielectric, pcb_set_internal_plane_net, pcb_add_layer_pair, pcb_add_keepout, pcb_add_region, pcb_add_dimension

## Workflow
1. Read the existing outline, absolute coordinates, origin, stack and occupied geometry.
   Establish requested dimensions, mounting/connector constraints, enclosure clearances,
   layer count and fabricator stack data. Do not equate copper count with total layers.
2. Follow project-kickoff's outline procedure: preserve the existing absolute origin,
   calculate requested vertices, set the outline, read back every vertex/dimension and
   redraw. Stop on geometry mismatch rather than retrying destructive shape operations.
3. Obtain copper thickness, dielectric thickness/material/Dk and via technology from
   the intended fabrication stack. Inventory signal layers versus internal planes.
   Add/configure only requested layers, then reread the entire stack and total thickness.
4. Use dielectric indices returned by `pcb_get_layer_stack`, not guessed indices.
   Assign plane nets only to internal planes and verify readback. Drill layer pairs
   describe spans; they do not prove that the fabricator supports that via structure.
5. Add verified cutouts, keepouts and dimensions where required. `pcb_add_region` with
   cutout enabled creates a cutout; mechanical drawings alone do not change board shape.
6. Load rules-setup before layout; high-speed-design for impedance requirements.
   Inspect components and routing affected by layer/outline changes, then run DRC.

## Limits
Read every property back: a helper can partially succeed when individual SDK setters
fail. Multiple stack regions, flex bends and rigid-flex structures require separate
version-specific tooling or the Altium UI; a simple layer stack does not implement them.
