# Edit-verify loop (red-green-refactor for PCB edits)

description: Verification-first discipline for every design change. Use whenever the agent modifies the design — schematic, PCB, rules, libraries or BOM. Baseline check, smallest change, re-verify.

## When to use
Any edit that touches the design: placing parts, adding nets, changing rules, moving
components, routing, editing libraries. The rule is simple: no change is "done" until
the verification that would catch a broken change passes again.

## Steps
1. **Establish the baseline** before touching anything. Run the checks that matter for
   the edit and record the result:
   - schematic edits: `project_compile` (ERC), `sch_pin_audit`;
   - PCB edits: `pcb_run_drc`, `pcb_list_unrouted`;
   - library edits: `sch_lib_get_symbol` / `sch_lib_list_symbols` /
     `pcb_lib_list_footprints` before/after;
   - BOM edits: `bom_validate`.
   A non-green baseline is allowed, but then the FIRST fix is the baseline, and you must
   say so explicitly. For risky edits, create a rollback point first: `checkpoint_create`
   (and `checkpoint_restore(name)` to revert a failed change).
2. **One smallest slice at a time.** One component, one net, one rule, one library
   symbol. Never batch several independent edits and verify at the end — if something
   breaks you cannot tell which edit did it.
3. **Make the change.**
4. **Re-verify with the same checks.** The change is done only when:
   - the checks that were green before are green again, and
   - any new finding is caused by the intended change (not a side effect).
5. If re-verification fails, revert or fix the smallest thing that returns to green —
   do not stack more edits on a red design.
6. Repeat for each slice. Report the before/after state of each check in the final
   summary.

## Rules
- Red before green: never proceed from a red state to the next edit without resolving it.
- Refactoring/cleanup is not part of the loop — it belongs to a review afterwards.
- Use `dry_run` where offered (`pcb_apply_eco(dry_run=true)`, `place_components(dry_run=true)`)
  to preview a change before committing it.
- If verification tooling cannot express the symptom, say so instead of skipping it.
