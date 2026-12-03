# Set up design rules for a project

description: Create a complete, consistent rule set for a board: clearance and width defaults, net-class rules, annular ring, solder mask. Use when starting a new board, after import, or when DRC flags missing/too-loose rules.

topics: rules, drc, clearance, width, annular, mask, net-class, setup

## When to use
New board, or after pcb_update_from_schematic, or when `pcb_list_rules` shows defaults only and DRC reports clearance/width surprises. A design without explicit rules is only as good as Altium's defaults.

## Steps
1. Read the current rules: `pcb_list_rules`. Note what exists (usually only the default "All" clearance/width).
2. Obtain the manufacturer's track/space, drill and annular-ring capabilities and the
   circuit's voltage/isolation requirements. IPC product Class 2/3 does not prescribe
   a universal clearance or track width. Ask for missing constraints; mark sample values below as examples.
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
5. Altium applies matching rules by explicit priority within each rule kind; a narrower
   scope does not automatically outrank a broad scope. Verify priorities in Altium's rule
   editor when the tool cannot read/set them. `pcb_rule_coverage` is a coverage heuristic,
   not proof of the effective rule on every object.
6. Validate: `pcb_run_drc` - expect only real violations, not rule-missing noise. Adjust gaps to what the fab accepts (reference-standards) with the user's agreement.

## Rules
- Never invent a clearance/width for the user's fab - use confirmed manufacturing and electrical requirements.
- Changing a rule is a design decision: state the before/after and get approval when MCPApprovalMode=ask or the change is significant.
- Re-run DRC after any rule change (edit-verify-loop).
