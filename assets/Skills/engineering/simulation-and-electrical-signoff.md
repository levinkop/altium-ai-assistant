# Simulation and electrical performance verification

description: Prepare and evaluate circuit, signal/power integrity or thermal simulations against explicit requirements. Use when CAD connectivity/DRC cannot establish electrical performance.
requires: altium-help
tools: sch_get_component, sch_list_nets, pcb_get_layer_stack, pcb_length_report, datasheet_fetch

## Workflow
1. Identify the question and measurable acceptance limits: operating point, transient,
   AC response, timing/skew, impedance, PDN target or temperature. Establish topology,
   loads, supply ranges, environmental assumptions and the required operating corners.
2. Select an available supported simulator/solver and verify its installed-version
   workflow in official documentation. Current plugin tools do not run a complete
   SPICE/SI/PI/thermal solver or expose its results; use an authorized integration or UI.
3. Obtain appropriate source models and check pin mapping, units, model compatibility,
   temperature/voltage ranges and provenance. Distinguish a PCB footprint/STEP model
   from a SPICE/IBIS/electromagnetic/thermal model.
4. Configure sources, reference nodes, initial/boundary conditions and analyses.
   Include parasitics, stack/frequency-dependent materials and loading when they affect
   the question. Record intentional simplifications before interpreting results.
5. Run the analysis using the available solver and inspect convergence/errors before
   judging plots. Compare measured outputs to acceptance limits and examine relevant
   corners/tolerances; a typical-condition plot does not prove worst-case compliance.
6. Relate failures to the actual design, propose bounded changes, and rerun the same
   analyses after authorized edits. Preserve model/input revisions and result evidence.

## Completion
Report assumptions, solver/models, corners, measured margin and limits of the result.
Without actual solver output, provide a simulation plan or an explicitly approximate
calculation; never present DRC, visual routing or a formula estimate as simulated signoff.
