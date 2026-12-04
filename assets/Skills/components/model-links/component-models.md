# Component model links, graphics and 3D verification

description: Finish a library component by checking symbol-to-pad mapping, PCB models, documentation graphics and 3D orientation. Use after creating symbols/footprints or importing STEP models.
requires: library-audit, edit-verify-loop
tools: sch_lib_get_symbol, pcb_lib_list_footprints, sch_set_footprint, sch_get_component, sch_lib_add_graphics, pcb_lib_add_graphics, pcb_lib_add_silk_courtyard, pcb_lib_add3_d_body, pcb_lib_add3_d_model

## Workflow
1. Establish the exact MPN/package and target SchLib/PcbLib. Use explicit library paths
   for multi-library work; an empty path acts on the focused library, which may change.
2. Build a datasheet-backed symbol-pin to footprint-pad comparison, including exposed
   pads, repeated power pins and numbering viewed from top/bottom. Require every logical
   pin to resolve; document intentional mechanical pads separately.
3. Verify symbol graphics, pin-1/polarity marks, silkscreen/pad clearance, assembly outline,
   courtyard and reference text. Inspect generated graphics rather than assuming an
   automatic margin matches the fabricator/assembler's requirements.
4. Link a resolving PCB model, not just a Footprint text parameter. For placed components,
   verify Models using `sch_get_component`. If a library model needs editing beyond the
   exposed helper, use documented library UI steps and verify after placement.
5. Add a verified STEP model or an explicit approximate extruded body. Check origin,
   units, rotation, standoff, pin-1 orientation and board-side mirroring in Altium's 3D
   view. The current model helper has no explicit transform parameters; do not claim
   that embedding a file has aligned it or performed a collision check.
6. Save libraries. Only if placement/transfer testing is requested, place a test instance
   in the authorized design and follow
   schematic-pcb-sync to validate the symbol/model/pad/net chain when transfer is needed.

## Limits
For full multipart behavior load multipart-symbol-development; for package geometry
load custom-footprint-validation; for transforms/collisions load
component-3d-mechanical-validation. Use library-change-propagation for existing instances
after a library revision, rather than assuming saved library edits update the design.

The tools do not expose complete multipart-symbol editing, arbitrary pin-map editing,
full footprint geometry readback or automated 3D collision analysis. Report those checks
as manual/unverified where required, rather than calling a library fully validated.
