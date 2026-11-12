# Assembly variants (DNP / alternates)

description: Create build variants, mark not-fitted and alternate components, and export a variant-aware BOM.
tools: project_add_variant, variant_add_component, project_list_variants, bom_extract_variant

## Steps

1. Inspect the existing variants: `project_list_variants` (name, current flag, variations).
2. Create a variant: `project_add_variant` with `name` and `description`.
3. Mark parts:
   - remove a part from the build: `variant_add_component` with `kind = "not_fitted"`;
   - substitute a part: `kind = "alternate"`, `alternatePart = "<MPN or value>"`;
   - put it back: `kind = "fitted"`.
   Use the schematic designator; the tool resolves the project UniqueId automatically.
4. Make it active with `project_set_variant` before generating assembly outputs
   (`pcb_export_outputs` pick-and-place/assembly, `outjob_add_output`).
5. Export the variant BOM with `bom_extract_variant` (`grouped = true` by default).
   Report Qty, DnpDesignators and Alternates per group.
6. Delete an obsolete variant with `project_delete_variant`.
7. Re-run `pcb_bom_alignment` after changing variants to catch parts that exist on the
   PCB but are excluded from the build.

## Verification limits
- `pcb_bom_alignment` compares designators/footprints; it does not prove that assembly
  outputs applied a variant. Inspect generated pick-and-place/BOM files explicitly.
- Alternate text is not proof that the replacement's symbol, pin map, footprint and
  parameters resolved. The grouped BOM reports alternates separately from fitted Qty;
  reconcile them against Altium's variant manager before purchasing or release.
