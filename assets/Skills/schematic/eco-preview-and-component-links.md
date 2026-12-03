# ECO preview and schematic-to-PCB component links

description: Review engineering change orders and component identity links before and after a schematic/PCB update. Use for unmatched components, unexpected removals or a risky Update PCB operation.
requires: schematic-pcb-sync, altium-help
tools: get_project_documents, sch_get_component, pcb_get_component_info, pcb_bom_alignment, pcb_get_component_pins, pcb_get_net_info, pcb_update_from_schematic

## Workflow
1. Identify the source project, destination board and saved baseline. Capture current
   designators, footprints, net assignments, placement and routing for affected parts.
   Check pending schematic edits before interpreting an alignment mismatch.
2. Inspect Altium's component-links view using version-appropriate documentation.
   Compare schematic/PCB unique identities as well as designators. A renamed or
   reannotated component can remain linked; identical designators can remain unlinked.
3. Open and inspect the ECO preview. Group additions, removals, model replacements,
   net/pad reassignment and parameter/class updates. Preserve the existing board when
   the preview proposes unexplained removals or replacement of already linked parts.
4. Validate proposed changes in Altium. Execute only the requested scope after resolving
   identity/model problems. The current update helper dispatches a UI process; when
   it opens a dialog, record the pending action rather than claiming the ECO completed.
5. Inspect the ECO execution report and any failed/skipped operations. Re-read affected
   components, pad/net assignments, model links and placement; rerun BOM alignment.
   Check retained routing and component-side/rotation constraints after footprint changes.
6. Compile/check the affected circuit and board, save, then report actual changes and
   unresolved link issues. Do not recreate components to bypass identity failures.

## Automation boundary
Structured ECO preview/results and all link IDs are not exposed by current helpers.
Use the documented Altium UI for those stages and label completion unverified until
the execution evidence and post-update readback are available.
