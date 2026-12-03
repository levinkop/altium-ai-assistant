# Full design review (schematic + PCB)

description: End-to-end audit of the project: ERC, BOM, layout, DRC, manufacturability.

requires: library-audit, dfm-check, schematic-error-analysis, pcb-error-analysis

## When to use
The user asks for a design review, audit, or "check my board".

## Steps
1. Health check first: `design_health_report` — gives component counts, BOM issues,
   unrouted totals, compile violations and board size in one call.
2. Project overview: `get_project_summary`, `sch_list_sheets`, `get_board_info`.
3. Schematic audit: `project_compile` — group violations by type, explain each and propose fixes.
   `sch_pin_audit` for duplicate/unnamed pins. Cross-check power nets (`sch_list_nets`
   per sheet) and decoupling per IC.
4. BOM audit: `bom_validate` + `bom_extract(grouped=true)`.
5. Layout audit: `pcb_get_stackup` (symmetry, plane assignment),
   `pcb_list_rules` (coverage: clearance/width for every net class),
   `pcb_unrouted_summary`, `pcb_component_overlaps` (placement collisions),
   `pcb_bom_alignment` (schematic/PCB consistency),
   `pcb_run_drc`, `pcb_list_violations`.
6. Manufacturability: check board outline (`pcb_get_board_shape`), polygon pours
   (`pcb_list_primitives type=poly`), via sizes vs typical fab capabilities.
7. Deliver a prioritized report: Critical (opens, shorts, violations, overlaps) /
   Important (missing footprints, rule gaps, alignment mismatches) / Cosmetic. Include
   object names and coordinates for every finding; offer to fix them.

## Rules
- Facts only from tools — never assume. Cite designators/nets/coordinates.
- Do not modify anything during a review unless the user asks.
