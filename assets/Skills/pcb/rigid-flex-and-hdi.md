# Rigid-flex and HDI stack planning and verification

description: Plan and review multiple stack regions, flex bends and HDI via structures against fabricator constraints. Use only when the design requires rigid-flex, blind/buried vias, microvias or backdrilling.
requires: board-setup, altium-help
tools: pcb_get_layer_stack, pcb_get_stackup, pcb_add_layer_pair, pcb_list_primitives, pcb_list_rules, pcb_run_drc

## Workflow
1. Establish the manufacturing process with the fabricator: rigid/flex regions, layer
   materials/thicknesses, bend radius/cycles, coverlay/stiffeners and lamination sequence.
   For HDI obtain permitted microvia spans, stack/stagger restrictions and aspect ratios.
2. Inspect actual layer stacks and region assignments in the installed Altium version.
   Ordinary layer-stack helpers do not establish multiple stack regions or bend geometry;
   follow official Stack/Board Planning documentation for unsupported UI operations.
3. Define region boundaries, stack assignment, bend lines/directions and layer continuity.
   Check component/copper keepouts near bends, transitions and stiffeners according to
   the approved process. Validate unfolded geometry and folded mechanical fit separately.
4. Build a via-structure matrix: start/end layer, hole/pad size, plating/process,
   sequential lamination stage and allowed connectivity. A drill layer pair alone
   neither creates nor validates a manufacturable microvia technology.
5. Inspect backdrill requirements, residual stubs, pad removal and drill output mapping
   where applicable. Verify that rules and output configuration express the approved
   structure; do not infer support from a generic via insertion tool.
6. Run available DRC, review the actual layer/region/via data and validate manufacturing
   outputs with fabrication-artifact-validation and the fabricator's review process.

## Completion
Report approved stack/via assumptions, inspected regions and unresolved manufacturing
checks. Region editing, bend readback, advanced via validation and backdrill automation
require additional SDK wrappers or Altium UI evidence; do not claim full automation.
