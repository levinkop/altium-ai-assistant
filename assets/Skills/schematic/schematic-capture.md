# Schematic capture and circuit implementation

description: Create or extend a schematic circuit from agreed requirements, existing libraries and verified datasheet circuits. Use for placing and wiring functional blocks, not just drawing symbols.
requires: edit-verify-loop
tools: sch_get_sheet_info, sch_list_components, sch_get_component, sch_place_component, sch_add_wire, sch_list_wires, sch_set_parameter, sch_set_footprint, sch_annotate, project_compile

## Workflow
1. Establish the target project, explicit sheet path, circuit interfaces, supply rails,
   ratings and intended connections. Load design-spec or component-selection when the
   circuit still needs engineering decisions; load hierarchy-and-buses for child sheets.
2. Read the existing sheet and components. Resolve each symbol and its package variant;
   load symbol-from-datasheet for missing parts. Plan readable functional blocks on the
   sheet grid, with room for power circuitry and connector labels.
3. Place parts with explicit sheet coordinates. Read back pin numbers, electrical types,
   position and orientation using `sch_get_component`. Follow edit-verify-loop to
   establish absolute pin connection points and verify every wire vertex immediately.
4. Add labels, ports, junctions and power ports at verified connection points. A label
   name or a wire crossing alone does not establish an intended electrical connection.
5. Set values and source-backed parameters. Use `sch_set_footprint` for PCB models;
   a Footprint text parameter is insufficient. Verify the component's Models field.
6. Preserve existing designators unless reannotation is requested. If new annotation
   is needed, check uniqueness across sheets and downstream PCB/BOM impact first.
7. Compile, inspect violations and compare actual connectivity with the intended
   circuit. Use schematic-error-analysis for findings. Save the affected documents.

## Completion
Report implemented blocks, sheets, model links, verification and unresolved connections.
`sch_list_nets` lists names rather than compiled pin membership. If tools cannot prove
connectivity, state the specific manual netlist check required before PCB transfer.
