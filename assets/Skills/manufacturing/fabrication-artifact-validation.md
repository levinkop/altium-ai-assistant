# Fabrication and assembly output artifact validation

description: Validate actual generated fabrication and assembly files before release, including layer/drill mapping, BOM variants and placement origins. Use after output generation or before sending files to a manufacturer.
requires: altium-help
tools: outjob_list_outputs, pcb_get_layer_stack, pcb_get_board_shape, pcb_list_unrouted, pcb_run_drc, bom_extract_variant, pcb_bom_alignment

## Workflow
1. Establish the intended board revision, project, assembly variant, unit system,
   output folder and manufacturer-required file set. Inspect output-job settings;
   use fab-release when generation is needed, without assuming dispatch completed.
2. Inspect actual files using available filesystem tools or Altium/output viewer UI.
   Check existence, nonzero size, generation timestamps and expected names. Distinguish
   newly generated artifacts from stale files left in a reused release directory.
3. Open Gerber/ODB++/IPC-2581 as appropriate in a suitable viewer. Compare copper/mask/
   paste/silkscreen layer mapping, outline/cutouts, polarity, units and registration with
   the board. Count layers and compare extents rather than accepting filenames alone.
4. Inspect NC drill/rout data: tool sizes, plated versus nonplated holes, slots,
   blind/buried spans and origin. Overlay drill and artwork and check representative
   holes/pads, including mounting holes and board-edge geometry.
5. Compare BOM, assembly drawings and pick-and-place data against the selected variant.
   Verify DNP/alternates, designator sets, fitted quantities, package names, units,
   placement origin, bottom-side convention and rotation using known polarized parts.
6. Verify mechanical/STEP output when requested, include stack/drill/assembly notes,
   and produce a release manifest with revision, variant and actual validated files.
   Hash/archive only through available tools and within the requested release scope.

## Completion
Report pass/fail/unverified per artifact and the evidence/viewer used. The plugin has
export dispatch but no complete CAM/file-content validator. If files cannot be opened
or inspected, list that pending check instead of calling the package production-ready.
