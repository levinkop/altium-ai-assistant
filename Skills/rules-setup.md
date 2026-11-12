# Set up design rules for a project

description: Create a complete, consistent rule set for a board: clearance and width defaults, net-class rules, annular ring, solder mask. Use when starting a new board, after import, or when DRC flags missing/too-loose rules.

topics: rules, drc, clearance, width, annular, mask, net-class, setup

## When to use
New board, or after pcb_update_from_schematic, or when `pcb_list_rules` shows defaults only and DRC reports clearance/width surprises. A design without explicit rules is only as good as Altium's defaults.

## Steps
1. Read the current rules: `pcb_list_rules`. Note what exists (usually only the default "All" clearance/width).
2. Decide the base manufacturing class with the user (IPC Class 2 = 0.2 mm standard, Class 3 = 0.25 mm; see reference-standards). Ask if it is not specified.
3. Net classes (`pcb_create_net_class`) - group nets by role:
   - Power (VCCx, VBAT, PGND...) - wider tracks, larger clearance.
   - High-speed (clock, D+/D-, DDR...) - controlled width/clearance.
   - Analog (sensitive) - keep clearance, avoid crossing.
   - Default - everything else.
4. Create rules with scopes that name the classes (net classes exist after step 3):
   - `pcb_rule_create_clearance("Clr_All", 0.2)` - base clearance (scope All).
   - `pcb_rule_create_clearance("Clr_Power", 0.3, "InNetClass('Power')", "All")` - bigger around power.
   - `pcb_rule_create_width("Width_All", 0.15, 0.2, 0.4)` - base width.
   - `pcb_rule_create_width("Width_Power", 0.3, 0.5, 1.0, "InNetClass('Power')")`.
   - `pcb_rule_create_annular_ring("Annular_Min", 0.13)` - minimum annular ring (where supported).
   - `pcb_rule_create_mask("Mask_Expansion", 0.05)` - solder mask expansion.
   (The annular/mask tools may be unavailable on some Altium versions - fall back to defaults and say so.)
5. Higher-priority rules override lower ones; Altium applies the most specific scope match. Confirm the classes are covered: `pcb_rule_coverage` should report every net class with explicit rules.
6. Validate: `pcb_run_drc` - expect only real violations, not rule-missing noise. Adjust gaps to what the fab accepts (reference-standards) with the user's agreement.

## Rules
- Never invent a clearance/width for the user's fab - ask or use the standard class tables.
- Changing a rule is a design decision: state the before/after and get approval when MCPApprovalMode=ask or the change is significant.
- Re-run DRC after any rule change (edit-verify-loop).
