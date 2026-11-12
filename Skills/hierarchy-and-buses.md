# Hierarchical schematic and buses

description: Build a multi-sheet schematic with sheet symbols, hierarchical ports, buses and ERC directives.
requires: sch_add_hierarchical_sheet, sch_add_sheet_entry, sch_add_bus, sch_add_bus_entry, sch_add_port, sch_compile

## Steps

1. Confirm the parent sheet and the project: `get_project_summary`, `sch_list_sheets`.
2. For each functional block create a child sheet and its symbol in one call:
   `sch_add_hierarchical_sheet` with `symbolName`, `fileName` (e.g. `Power.SchDoc`), `x_mm`, `y_mm`.
3. Add hierarchical ports to the symbol with `sch_add_sheet_entry`:
   `symbolName`, `entryName`, `ioType` (input|output|bidirectional), `side` (left|right|top|bottom),
   `distanceFromTop_mm` (keep 2.54 mm spacing).
4. On the child sheet place matching `sch_add_port` objects at the same names.
5. Connect inside the child with `sch_add_wire` + `sch_add_net_label`.
6. Buses: draw the bus with `sch_add_bus`, branch with `sch_add_bus_entry`, then label it
   (e.g. `D[0..7]`) with `sch_add_net_label` placed on the bus.
7. Add `sch_add_no_erc` on intentionally unconnected pins and `sch_add_compile_mask`
   around blocks that must not be compiled (test circuits, alternates).
8. Compile with `project_compile` and review `project_get_violations`; run `sch_pin_audit`
   to catch duplicate/unnamed pins.
9. After wiring changes call `sch_annotate` (prefix-by-prefix) so designators are unique
   across sheets, then `pcb_update_from_schematic`.
