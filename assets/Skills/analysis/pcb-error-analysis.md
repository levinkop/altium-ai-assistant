# PCB errors, DRC and constraint coverage analysis

description: Diagnose PCB violations, unrouted nets, placement collisions, missing rules and schematic/PCB mismatches. Use for checking board errors or explaining DRC findings.
tools: pcb_run_drc, pcb_list_violations, pcb_list_unrouted, pcb_rule_coverage, pcb_rule_get, pcb_check_placement, pcb_component_overlaps, pcb_bom_alignment, pcb_list_primitives

## Workflow
1. Read the board outline, stack, design stage and intended manufacturing constraints.
   Capture rules, scopes, priorities/enabled state where exposed, and current violations.
   Use rules-setup to assess rule coverage; a DRC pass with disabled or irrelevant rules
   does not prove that the board meets its requirements.
2. Run DRC and inspect the resulting violations and total/truncated counts. Classify
   electrical shorts/clearance, unconnected copper, width/via, mask/silk, board edge,
   placement/courtyard and other enabled checks. Keep exact object/net/layer evidence.
3. Cross-check unrouted connections against real pads and copper, placement checks
   against footprint extents/keepouts, and alignment against the schematic and models.
   A duplicated designator, wrong footprint or pin map can survive a geometric DRC.
4. Inspect pours/planes and critical return paths with copper-and-return-paths.
   If repouring is necessary, record that analysis is stale and obtain scope for the
   copper update when the request is strictly read-only; do not silently change pours.
5. Examine rule scopes and competing priorities before proposing a dimension change.
   Do not weaken clearances or suppress violations merely to make the count smaller.
6. For high-speed/power nets, load the corresponding PCB skill and verify actual
   requirements. Length totals and clean DRC do not establish SI, EMC or thermal safety.

## Result
Give confirmed violations, probable causes and concrete corrections with readback/DRC
checks. Distinguish editor-reported violations from heuristic warnings and unavailable
checks. State the affected document, designator/pad/net, layer and location when known.
