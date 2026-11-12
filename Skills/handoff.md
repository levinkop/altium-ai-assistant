# Handoff

description: Compact the current session into a handoff document so a fresh session or agent can continue the work. Use when the user asks to save progress, continue later, or hand the design to another session.

## When to use
The user says "save our progress", "continue this later", "write a handoff", or a session
is ending mid-work and the next session must pick up without re-deriving everything.

## Steps
1. Summarize the current state and the work done so far. Include: the design's purpose,
   what is complete, what is in progress, and what remains — with concrete next steps.
2. Record the exact state the next session can verify:
   - project: `get_project_summary`, `design_health_report`;
   - schematic: `project_compile` status, `sch_pin_audit`;
   - PCB: `pcb_run_drc`, `pcb_list_unrouted`, `pcb_component_overlaps`;
   - BOM: `bom_validate`.
   State these as "baseline at handoff", not as conclusions.
3. Add a **suggested skills** section: which skills the next session should invoke first
   (e.g. `skill_read("edit-verify-loop")` if edits remain, `skill_read("design-review")`
   if a review remains).
4. Do NOT duplicate content already captured elsewhere — the spec, memory, BOM exports.
   Reference them instead: `memory_read(scope="project")` holds the spec/notes, exports
   live at their reported paths.
5. Persist it with `memory_append(scope="project", text=<handoff document>)` so it
   survives the session. Report that it was saved and how to reload it.
6. Redact anything sensitive (credentials, personal data). The Altium design stays in
   the project files; the handoff only references it.

## Rules
- Facts from tools, not memory — re-read the state at handoff time.
- Keep the document short enough that a fresh session can read it in one pass.
