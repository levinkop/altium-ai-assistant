# Constraint-driven PCB component placement

description: Place and orient PCB components using mechanics, pin-level connectivity and electrical constraints. Use for initial layout or targeted placement improvement before routing.
requires: edit-verify-loop
tools: pcb_get_board_shape, pcb_get_component_info, pcb_get_component_pins, pcb_net_connections, place_components, pcb_check_placement, pcb_check_orientation, pcb_component_overlaps

## Workflow
1. Inventory the board, footprint extents, keepouts, existing placements and routing.
   Identify fixed/locked components; preserve them unless moving them is authorized.
   Confirm connector locations, mounting constraints and assembly side restrictions.
2. Read actual pad positions and net connections. Distinguish package-center coordinates
   from pin offsets. Use connectivity estimates to compare alternatives, without treating
   a minimum spanning tree or shorter airline as an electrically optimal circuit.
3. Place mechanical anchors first, then critical functional blocks. Keep decoupling
   loops, regulator switching loops and interface protection close to their real pins.
   Account for courtyard, body height, connector mating space and assembly access.
4. Plan explicit absolute positions, rotations and sides. Preview batches with
   `place_components(dry_run=true)` using its schema, then apply small verifiable groups.
5. Reread positions and pad geometry. Run `pcb_check_placement`,
   `pcb_check_orientation` and `pcb_component_overlaps`; explain each suggested rotation
   before applying it. These estimates do not account for all locked/mechanical constraints.
6. Check board-edge clearance, courtyard and existing routed connections, then DRC.
   Save and report moved designators, verification and remaining placement constraints.

## Limits
Overlap tests and net-distance estimates do not prove 3D clearance, thermal behavior,
EMC or routability. Use the mechanical/3D view and external constraints for those checks.
