# Harness, Multi-board and Draftsman workflows

description: Guide specialized Altium harness, system interconnect and Draftsman documentation work using installed-version official procedures. Use when the deliverable extends beyond a single SCH/PCB design.
requires: altium-help
tools: get_project_summary, get_project_documents, pcb_bom_alignment, outjob_list_outputs

## Choose the actual deliverable
Use only the relevant mode. Establish Altium version, available product features,
source project/revision and required outputs before giving document-creation steps.
Current facade tools do not expose dedicated Harness/Multi-board/Draftsman object models.
Follow official UI documentation or a confirmed available integration; do not substitute
ordinary schematic graphics for specialized document objects.

## Harness mode
1. Establish connectors, cavity/pin assignments, mating views, wire gauges/colors,
   shields, splices, labels, branch lengths and assembly requirements from source data.
2. Create/edit the supported harness documents using the installed-version workflow.
   Check connector orientation and pin-to-pin continuity, splice membership and shield
   termination; matching displayed labels alone do not prove physical connectivity.
3. Inspect the wiring/connection reports, harness BOM and assembly drawing. Compare
   quantities and lengths with the intended assembly and identify unverified assignments.

## Multi-board mode
1. Identify participating board projects, exact revisions and connector interfaces.
   Resolve mating pin maps, signal names, polarity, supply voltages and interface direction.
2. Update the supported system design/assembly using official synchronization procedures.
   Review change previews before accepting connector or board replacements.
3. Verify logical connectivity and mechanical mating/clearances independently. A correct
   single-board DRC does not prove inter-board compatibility or enclosure fit.

## Draftsman mode
1. Establish drawing templates, units, assembly variant, source board revision and
   required fabrication/assembly views, sections, drill tables, dimensions and notes.
2. Create/update views from the actual board using the documented UI; confirm that
   displayed data refreshed after board edits and the selected variant is correct.
3. Inspect rendered PDF/pages for scale, cropped views, dimension references, layer/drill
   legends, DNP/alternate representation and title-block revision. Output dispatch alone
   does not verify drawing content; use fabrication-artifact-validation where applicable.

## Completion
Report the actual document types, revisions, checks and output locations. Distinguish
completed UI/integration operations from instructions awaiting execution, and leave
unavailable connectivity/mechanical/document-content checks explicitly unverified.
