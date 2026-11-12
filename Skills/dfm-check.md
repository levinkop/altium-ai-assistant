# DFM / DFM design-for-manufacturing check

description: Manufacturing checks before sending a board to fab: silkscreen over pads, annular ring, solder mask/paste, test points, fiducials, edge clearance, via-in-pad, board outline. Use when the user asks "DFM", "is this board manufacturable", "fab-ready".

topics: dfm, manufacturing, silkscreen, mask, annular, testpoint, fiducial, edge, fab, fab-ready

## When to use
The user wants to know if the board can be manufactured cheaply and reliably, or wants a pre-fab checklist. Use the read tools to gather facts; use pcb_check_silkscreen and pcb_measure_distance for the checks the tools support, and state plainly what the tools cannot verify.

## Checklist (report each item as PASS / CHECK / UNKNOWN)
1. **Board outline** - a closed board outline exists (pcb_get_board_shape, pcb_get_outline_vertices). No copper beyond the outline.
2. **Silkscreen vs pads** - run pcb_check_silkscreen. Overlay text/silk lines must not overlap pads (min gap ~0.1 mm). Refits: pcb_add_text / deleting overlay text (pcb_delete_primitives type=text layer=Top Overlay/Bottom Overlay).
3. **Annular ring** - minimum 0.13 mm (5 mil); high-density 0.076 mm. Inspect vias/pads (pcb_list_primitives type=via / type=pad): via pad must exceed drill by 2x ring. The tool reports geometry - compare with the rule.
4. **Solder mask** - mask expansion (pcb_list_rules; pcb_rule_create_mask if a rule is missing). Mask-defined pads (BGA, QFN) need a fab conversation - flag it.
5. **Solder paste** - paste apertures usually equal pad size; fine-pitch needs stencil design - flag for the fab.
6. **Test points** - inspect accessible net-connected copper pads and their testpoint
   attributes, probe size and access side. Text is a label, not an electrical test point.
7. **Fiducials** - at least 2-3 (1 mm bare copper pad) for SMT assembly. If missing, suggest adding them.
8. **Edge clearance** - keep copper/vias 0.3-0.5 mm from the edge; check parts near the outline (pcb_component_overlaps with a gap does not cover this - measure manually with pcb_measure_distance).
9. **Via-in-pad** - if vias are inside pads (pcb_list_primitives type=via and type=pad overlap), flag for plugging/capping; avoid for 0402.
10. **Copper pours** - pcb_repour_polygons must be up to date; check pour islands (pcb_list_primitives type=poly). Remove dead copper / orphans (poly removeDead).
11. **Rules coverage** - pcb_rule_coverage: every net class has clearance/width rules; default rules exist.
12. **DRC clean** - pcb_run_drc + pcb_list_violations; zero critical violations (shorts, unconnected).

## Common fix actions
- Text on pads: move it with pcb_add_text at a new location (delete the old one).
- Missing rules: pcb_rule_create_clearance / pcb_rule_create_width / pcb_rule_create_annular_ring / pcb_rule_create_mask.
- Copper too close to the edge: move copper inward or propose an approved larger outline.
  Shrinking the outline reduces clearance and can put copper outside the board.

## Rules
- Report UNKNOWN for anything the tools cannot prove; never claim "fab-ready" without the fab's own DFM.
- Do not modify the design during a DFM check unless the user asks; propose fixes and apply only with approval.
