# Multipart symbol and display-mode development

description: Develop and verify multi-unit schematic symbols, shared power pins and alternate display modes from a datasheet. Use for multi-gate ICs, large split symbols or hidden-pin audits.
requires: altium-help, edit-verify-loop
tools: get_open_library_info, sch_lib_get_symbol, sch_lib_list_symbols, sch_get_component, project_compile, datasheet_fetch

## Workflow
1. Identify exact MPN/package, physical pin inventory and target SchLib. Establish which
   units represent gates/functions and whether power pins are separate, shared or hidden.
   Keep physical numbering distinct from symbol-unit labels and alternate pin functions.
2. Prepare a pin matrix: physical number, name, electrical type, unit, visibility,
   display mode and any intentional duplication. Compare all rows with the datasheet.
   Repeated logical appearances must not invent additional physical package pins.
3. Follow the installed version's official SchLib instructions to create parts and
   display modes. The current creation helpers do not expose complete multipart editing;
   do not flatten the device into unrelated components or guess unsupported SDK members.
4. Place pins on grid with readable functional grouping and correct electrical types.
   Show power pins explicitly unless hidden-pin behavior is a justified design choice.
   Check graphics, inversion/clock notation and pin-1/package orientation separately.
5. Inspect each unit and display mode in the library UI. Use `sch_lib_get_symbol` for
   available pin readback, but do not assume it enumerates every mode/part completely.
6. Place all units of one physical device in an authorized test design. Verify a shared
   component identity, annotation, power connections and complete symbol-to-pad mapping;
   compile and use compiled-connectivity-audit for critical connections.

## Completion
Record library path, units/modes, pin coverage and tests performed. List any unit/mode
that could not be inspected as unverified. Updating existing designs additionally
requires library-change-propagation; saving the library alone does not update instances.
