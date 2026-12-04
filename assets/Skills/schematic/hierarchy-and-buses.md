# Hierarchical schematic and buses

description: Build a multi-sheet schematic with sheet symbols, hierarchical ports, buses and ERC directives.
requires: project-files
tools: sch_add_hierarchical_sheet, sch_add_sheet_entry, sch_add_bus, sch_add_bus_entry, sch_add_port, project_compile

## Steps

1. Confirm the parent sheet and the project: `get_project_summary`, `sch_list_sheets`.
2. For each functional block create a child sheet and its symbol in one call:
   `sch_add_hierarchical_sheet` with `symbolName`, `fileName` (e.g. `Power.SchDoc`), `x_mm`, `y_mm`.
3. Add hierarchical ports to the symbol with `sch_add_sheet_entry`:
   `symbolName`, `entryName`, `ioType` (input|output|bidirectional), `side` (left|right|top|bottom),
   `distanceFromTop_mm` (keep 2.54 mm spacing).
4. On the child sheet place matching `sch_add_port` objects at the same names.
   Pass the explicit parent or child `sheet` path on every hierarchy/wiring call; creating
   a child and placing its sheet symbol changes focus. Sheet-symbol file references must
   resolve to the actual child path. The hierarchical helper uses a relative reference
   from the parent sheet directory when possible; inspect the sheet symbol and actual
   child path, especially across folders or drives.
5. Connect inside the child with `sch_add_wire` + `sch_add_net_label`, following the endpoint and geometry verification rules in `edit-verify-loop`. Stop if either endpoint cannot be verified.
6. Buses: draw the bus with `sch_add_bus`, branch with `sch_add_bus_entry`, then label it
   (e.g. `D[0..7]`) with `sch_add_net_label` placed on the bus.
7. Use `sch_add_no_erc` or `sch_add_compile_mask` only for explicitly justified exceptions.
   Never suppress ERC or exclude a functional block merely to obtain a clean compile.
8. Compile with `project_compile` and review `project_get_violations`; run `sch_pin_audit`
   to catch duplicate/unnamed pins.
9. After wiring changes call `sch_annotate` (prefix-by-prefix) so designators are unique
   across sheets, then `pcb_update_from_schematic`.
