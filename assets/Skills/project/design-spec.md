# Write a design spec

description: Synthesize the current conversation into a design requirements spec. Use when the user asks for a plan, spec, or documented design brief. No interview — synthesize what was already discussed.

## When to use
The user asks to formalize requirements ("write a spec", "document the design brief",
"make a plan for this board") after a grilling session or a requirements discussion.

## Steps
1. Refresh your picture of the design: `get_project_summary`, `design_health_report`,
   `get_board_info`. Use the board's own vocabulary (net names, signal classes,
   component functions) throughout.
2. Synthesize the spec from what was already said. Do NOT interview — do not ask new
   questions; the requirements were settled in the conversation.
3. Write the spec with this template:
   - **Problem statement** — the user's goal in their own terms.
   - **Solution** — the design approach, from the user's perspective.
   - **Requirements** — a long, numbered list in the form
     "1. The board must <feature> so that <benefit>." Cover size, layers, stackup,
     interfaces/connectors, power, signal classes, and any thermal/EMI/DFM constraints
     that were discussed.
   - **Design decisions** — decisions made: board outline, layer stackup, net classes
     and their rules, key components, routing priorities. Include specific values
     (sizes in mm, impedances, clearances), not file paths or code.
   - **Verification decisions** — how the design will be proven: expected DRC status,
     ERC status, `pcb_unrouted_summary` targets, `bom_validate` expectations.
   - **Out of scope** — explicitly excluded work (test jigs, panels, documentation).
   - **Further notes** — anything that does not fit the sections above.
4. Persist it: `memory_write(scope="project", content=<spec>)` so later sessions can
   reload it with `memory_read(scope="project")`. Report that it was saved.

## Rules
- Never add requirements the user did not state. If a requirement is missing, note it
  as open in "Further notes" — do not invent it.
- Reference values that were actually decided; mark anything uncertain as "(TBC)".
