# Diagnose a design issue

description: Disciplined diagnosis loop for hard design problems: DRC violations, unrouted nets, shorts/opens, weird BOM or ERC findings. Use when the user says "diagnose", "why is", "find the cause" or reports something broken.

requires: edit-verify-loop, reference-standards

## When to use
A specific defect is reported or suspected: a DRC violation that won't go away, a net
that will not route, a short that appears after an edit, an ERC error whose cause is
not obvious, a BOM mismatch. Skip phases only when explicitly justified.

## Phase 1 — Build a feedback loop (this is the skill)
You need a tight pass/fail signal that goes RED on this specific issue:
- DRC: `pcb_run_drc` + `pcb_list_violations` — narrow with maxViolations, filter by rule/net.
- Unrouted: `pcb_list_unrouted` / `pcb_unrouted_summary` before and after any change.
- ERC: `project_compile` — group violations by type, isolate the reported one.
- Length: `pcb_length_report(net)` — a numeric before/after.
- Placement: `pcb_component_overlaps`, `pcb_check_placement`.
A single command you can run and re-run, that turns red exactly when the issue is
present, is 90% of the fix. If you cannot build one, stop and ask the user for a
screenshot, the violation text, or permission to inspect (`pcb_capture_screenshot`,
`show_pcb_component`). Do NOT jump to a hypothesis without the loop.

## Phase 2 — Reproduce and minimize
Run the loop. Confirm it reproduces the user's exact symptom — not a nearby failure.
Minimize the scenario in a separate saved project copy with a verified backup, never by
deleting components, nets or rule scopes from the user's original design. Prefer filtered
read-only inspection. Re-run the loop after each change in the copy.

## Phase 3 — Hypothesize
Generate 3-5 ranked hypotheses before testing any. Each must be falsifiable:
"If <X> is the cause, then changing <Y> will make the violation disappear."
Show the ranked list to the user before changing the design — they often know which
hypothesis is already ruled out (a wrong layer stackup, a specific rule, a planned change).

## Phase 4 — Test one hypothesis at a time
Change exactly one thing per test and re-run the loop. Prefer cheap inspections over
edits: `pcb_net_topology(net)`, `pcb_list_primitives`, `pcb_measure_distance`,
`pcb_get_stackup`, `pcb_list_rules`. Never "fix everything and see what happens".

## Phase 5 — Fix and verify
Apply the smallest fix. Re-run the Phase 1 loop against the ORIGINAL un-minimized
scenario — it must go green. Then run the full checks: `pcb_run_drc`,
`pcb_unrouted_summary`, `project_compile`, `bom_validate` as relevant.

## Phase 6 — Clean up and explain
- Confirm the original issue no longer reproduces.
- Remove any debug/test primitives you added (`pcb_delete_primitives`).
- State in the answer what the correct hypothesis was and what would have prevented
  the issue (a missing rule, an unchecked import, a stackup assumption).

## Rules
- Facts only from tools and the loop — never assume the cause.
- No bulk edits while diagnosing; one variable at a time.
- If the issue cannot be made to reproduce, say so and ask for the exact repro steps
  rather than guessing.
