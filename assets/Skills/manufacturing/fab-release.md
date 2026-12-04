# Fabrication and assembly release

description: Generate Gerber, NC drill, pick-and-place, PDF, netlist and STEP outputs and verify the board before release.
tools: pcb_run_drc, pcb_export_outputs, pcb_export_step, outjob_list_outputs, design_health_report

## Steps

1. Check saved source/board alignment. Transfer only required and authorized changes;
   inspect the ECO. Check unrouted connections and report opens. Never waive a connection
   just to enable release; do not silently change the design during output generation.
2. Run `pcb_run_drc` and `pcb_list_violations`; fix all errors. Run `design_health_report`
   for a combined view (outline, stackup, DRC, BOM alignment, unrouted).
3. Verify the stackup with `pcb_get_layer_stack` (copper weights, dielectric thickness).
4. Generate the production set in one call:
   `pcb_export_outputs` with `outputDir` and `outputs`:
   `"gerber,nc_drill,pick_and_place,pdf,bom"` (add `odb`, `ipc2581`, `testpoint` when required).
   The tool reuses/creates `AI_Outputs.OutJob` next to the project.
5. If an output needs custom settings, add it explicitly with `outjob_add_output`
   (`"Category|PredefinedName"` form), then `outjob_generate` and inspect the per-output status.
6. Export the mechanical model with `pcb_export_step` to the same output folder.
7. Verify files exist and are non-empty on disk; report the folder to the user and call out
   any output that failed (version differences in predefined output names).
8. Check the BOM with `bom_extract` / `bom_export` and, when a variant is active,
   `bom_extract_variant` so DNP parts are excluded from the assembly drawing.
   Verify DNP/alternate handling in the actual generated files; a variant BOM query
   does not configure or verify the assembly drawing or output job.
9. Load fabrication-artifact-validation and inspect the actual generated file contents,
   layer/drill mapping, origins and selected variant before reporting a release ready.
   If no file/viewer access exists, identify the pending inspection explicitly.
