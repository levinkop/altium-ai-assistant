# Component 3D and mechanical clearance validation

description: Verify STEP/body alignment, board-side orientation, component height and mechanical collisions. Use for enclosure fit, connector alignment or a 3D model added to a footprint.
requires: component-models, altium-help
tools: pcb_lib_add3_d_model, pcb_lib_add3_d_body, pcb_get_component_info, pcb_check_placement, pcb_export_step

## Workflow
1. Identify the exact package, model source/revision, units and required enclosure or
   mating geometry. Establish board thickness, component standoff, connector mating
   direction and allowed height/clearance envelope.
2. Inspect the footprint origin and model coordinate system before adding or replacing
   a body. Use the actual library path and preserve the original model for comparison.
   A simplified extruded body represents an approximation, not the manufacturer's model.
3. In the documented Altium 3D/library UI, inspect rotation, translation, scale,
   standoff and pin-1 orientation. Check top and bottom placement with the appropriate
   mirroring; embedding a STEP file does not establish a correct transform.
4. Inspect collisions between component bodies, board, connectors, fasteners and enclosure.
   Confirm which collision rules/models are enabled and whether missing bodies exclude
   objects from analysis. A 2D overlap or placement check is not a 3D collision result.
5. When requested, export STEP and inspect the resulting assembly in an available
   mechanical viewer/tool. Confirm model count, board thickness, units and alignment;
   an export success message is not sufficient evidence of correct content.
6. After an authorized transform/model correction, repeat the same clearance checks
   and propagate the library update to existing board instances when required.

## Completion
Report inspected bodies, model transforms, minimum clearances and remaining missing
geometry. Current helpers lack transform readback and collision results; use actual
UI/viewer evidence and leave those checks unverified when that evidence is unavailable.
