# Controlled library updates into existing designs

description: Propagate symbol or footprint revisions into placed components while preserving identity, parameters, placement and routing. Use after editing libraries or replacing outdated component models.
requires: library-audit, edit-verify-loop, altium-help
tools: get_project_documents, sch_get_component, sch_lib_get_symbol, pcb_get_component_info, pcb_get_component_pins, pcb_bom_alignment, save_all_documents

## Workflow
1. Identify the source library/revision, affected projects and exact component instances.
   Establish which fields should update and which must be preserved, including MPN,
   values, designators, unique identities, model links and instance-specific parameters.
2. Save affected designs and libraries; verify the rollback point covers all files.
   A project checkpoint may not include an external/shared library or managed revision.
3. Compare old/new pin numbers, electrical types, model links, pad names and geometry.
   Flag incompatible pin maps or moved pads as electrical/routing changes, not cosmetic
   updates. Use the custom footprint/multipart skills where applicable.
4. Use Altium's documented library-to-schematic or footprint-update preview for the
   installed version. Inspect proposed changes and exclusions before applying them.
   Current helpers do not provide a complete structured update preview.
5. Apply the authorized scope, then verify preserved values and identities. On the board,
   inspect side, rotation, position, pad/net mapping and copper attachment after any
   pad movement. Do not reconnect displaced routes by visual assumption.
6. Compile, audit connectivity and run relevant DRC/alignment checks. Save the verified
   result and record revision provenance. Library file saves alone do not update instances.

## Completion
Report updated designators, preserved fields, intentional differences and failed updates.
Do not silently expand a local update to other users' projects or publish a managed
library release; those are separate scopes.
