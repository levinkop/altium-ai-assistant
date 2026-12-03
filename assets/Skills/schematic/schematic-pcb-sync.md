# Schematic to PCB synchronization and ECO validation

description: Transfer schematic changes to PCB and verify component links, footprints and nets. Use for Update PCB, engineering change orders and schematic/board mismatch repairs.
requires: edit-verify-loop
tools: get_project_documents, project_compile, pcb_update_from_schematic, pcb_bom_alignment, sch_get_component, pcb_get_component_info, pcb_get_net_info

## Workflow
1. Identify the source project, all sheets and destination PcbDoc. Save a baseline and
   inspect existing PCB components and connections before requesting an ECO.
2. Compile the schematic. Resolve relevant ERC errors and unverified wiring first;
   load schematic-error-analysis when needed. Confirm every transferred component has
   a resolving PCB model, and compare symbol pin numbers with footprint pad names.
3. Inspect `pcb_bom_alignment` and the requested change. Flag renumbering, deletions,
   footprint replacements and lost placement/routing as concrete ECO risks.
4. Run `pcb_update_from_schematic`. It can open an Altium dialog; an opened dialog or
   command dispatch is not a completed transfer. If interaction is required, explain
   the exact validation/execution step and wait for its result before further PCB edits.
5. Re-read PCB components, footprints and net membership, then rerun alignment.
   Matching designators alone do not prove unique-ID links or correct connectivity.
   Compare representative critical pin/pad/net assignments against the source circuit.
6. Run PCB checks relevant to changed footprints/nets and save. Distinguish expected
   unrouted connections from unexpected disconnections introduced by the transfer.

## Limits
For a risky ECO, unmatched identities or unexpected deletions, load
eco-preview-and-component-links before executing the update.

The helpers do not expose a complete structured ECO preview or all component-link IDs.
Use the Altium ECO/component-links UI for checks unavailable through tools. Never
substitute manually placed matching designators for a verified schematic-to-PCB transfer.
