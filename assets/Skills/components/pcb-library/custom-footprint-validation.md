# Custom footprint and pad-stack validation

description: Validate generated or hand-built footprints against package drawings and fabrication/assembly constraints. Use for nonstandard pads, slots, exposed pads, paste windows or custom packages.
requires: footprint-from-datasheet, altium-help
tools: pcb_lib_list_footprints, get_open_library_info, pcb_get_component_pins, pcb_get_component_info, pcb_check_silkscreen, pcb_run_drc

## Workflow
1. Identify the exact package suffix, drawing revision, dimensions, tolerances and
   recommended land pattern. Distinguish package-body dimensions from solder land sizes
   and top-view numbering from bottom-view drawings. Record unit conversions explicitly.
2. Build expected pad data: names, centers/pitch, copper size/shape on each applicable
   layer, plated/unplated holes or slots, mask expansion and paste apertures.
   Include exposed/thermal pads, mechanical pads and intentionally repeated pad names.
3. Resolve the exact library path and footprint name, then match that name in
   `pcb_lib_list_footprints`. Confirm the editor displays the same named footprint
   before visual inspection; a new library's empty `PCBComponent_1` is not the target.
   Conflicting creation/list pad counts require inspection of the named target,
   not regeneration or analysis of the placeholder.
   Inspect the actual PcbLib in Altium. Check every pad stack, slot orientation, drill
   plating, local overrides and layer assignments using official version-specific UI
   instructions. Current helpers lack complete library pad-stack/primitive readback.
4. Compare copper geometry, annular rings, mask webs, paste coverage, courtyard,
   assembly outline, silkscreen clearance, reference text and component origin.
   Use assembler/fabricator limits rather than a universal guessed margin.
5. Place an instance on an authorized validation board. Read pad positions/names with
   `pcb_get_component_pins`, compare symbol pin mapping and test intended clearances.
   DRC on the instance supplements, but does not replace, library geometry inspection.
6. Check a 1:1 print or manufacturer drawing overlay for critical/mechanical parts.
   Save only after discrepancies are resolved; use library-change-propagation for updates.

## Completion
Report measured versus specified dimensions and unresolved checks. A generated footprint
or a list entry proves creation, not package correctness. Missing geometry access must
remain an explicit manual check rather than a claim that the footprint passed.
