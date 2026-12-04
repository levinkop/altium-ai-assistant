# Review-and-fix loop (automated design fixes)

description: Run a design review, then propose and apply fixes one at a time with verification between each, stopping for approval on destructive changes. Use when the user asks to "review and fix" or after a review produced findings.

topics: review, fix, repair, findings, verification

requires: edit-verify-loop

## When to use
The user wants the design checked AND the issues fixed (not just reported). Combining review + edit-verify-loop into one disciplined pass.

## Steps
1. Baseline first: `design_health_report`, then `checkpoint_create` (a rollback point before any change).
2. Run the review (design-review skill) to get the prioritized findings list. Do NOT fix as you go - collect everything first.
3. Group findings by severity with concrete fixes. Apply repairs already authorized by
   the request; ask only about material ambiguity or unrelated destructive replacements.
   Cosmetic changes require a relevant requested scope.
4. Fix one finding at a time, smallest slice:
   - Apply the specific fix (sch_set_comment, sch_set_parameter, pcb_rule_create_*, pcb_add_*, pcb_delete_primitives, sch_apply_script/pcb_apply_eco for batches).
   - Destructive operations (deletes, repours, rule changes) go through the approval gate - wait for the user.
   - Re-verify with the check that caught the issue (edit-verify-loop): the specific check plus `pcb_run_drc`/`project_compile` as appropriate.
   - If verification fails, inspect partial state and fix the bounded change. Restore a
     checkpoint only after checking its file scope and unsaved editor state; whole-project
     restoration can discard unrelated work and is not an automatic retry strategy.
5. After the loop: run `design_health_report` again and report the before/after deltas (issue counts). Note what remains and why.
6. Leave the checkpoint as-is until the user confirms the fixes are good; offer `checkpoint_delete` to clean up or keep the last one as a rollback point.

## Rules
- One fix at a time, verify each before the next (edit-verify-loop).
- Never "fix everything then check" - you will not know which edit broke what.
- Destructive fixes need approval and a checkpoint; always have a rollback path.
- If a fix is not producible with the available tools, say so and suggest the manual step in Altium.
