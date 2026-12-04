# Grill the design intent

description: Resolve missing design requirements with a short focused interview. Use when the task is vague ("make this board", "add USB", "fix my design") or the user asks to be grilled / stress-tested.

## When to use
The user gives a task that implies real design decisions but did not state constraints:
board outline, layer count, signal types, power budget, connectors, EMI/thermal needs,
DFM constraints, or priorities. Skipping this is how the agent builds the wrong thing.

## Steps
1. Read the current state first: `get_project_summary`, `design_health_report`,
   `get_board_info` (if a board exists). Know what already exists before asking.
2. Map the task as a **design tree**: every decision branches into decisions that hang
   off it (board size -> mounting holes -> connectors -> layer stackup -> signal classes).
3. Work the tree in **rounds**. The frontier = every decision whose prerequisites are
   settled. Ask the whole frontier in one round: number each question and give your
   recommended answer. Wait for answers before the next round.
   ```
   Q1 - Board outline: what size/shape? (e.g. 50x80mm, keepout for 4 M2.5 holes)
   -> Recommended: round board outline to the nearest 5mm, no keepout unless specified.
   ```
4. Facts are your job, never the user's. If a question needs a fact from the design
   (a part's footprint, a net class rule, a library name), look it up with tools
   (`get_open_library_info`, `pcb_list_rules`, `cmp_db_query`, `datasheet_fetch`) —
   never ask the user for something you can read yourself.
5. Ask only questions that block the next correct design decision. Reuse settled
   requirements, distinguish requirements from routine implementation choices, and
   continue independent authorized work. Do not delay a clear bounded task for a
   whole-board interview. Record unresolved constraints without claiming signoff.

## Rules
- One round = one full frontier. Do not advance while earlier questions are open.
- Prefer a recommended answer over an open question — give the user something to veto.
- Never invent a design constraint (voltage, clearance, layer count) — ask or read it.
- Stop grilling once the user says "go" — do not force more rounds than they want.
