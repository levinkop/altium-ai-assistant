# Wait — re-pitch

description: Stop and re-pitch when the request or the design state does not land. Use when the user's message is ambiguous, contradicts the design state, or when your previous answer clearly missed the point.

## When to use
The user's request cannot be acted on as written: it refers to a part, net, rule or
layout that does not match what the tools report; it assumes state that is not true;
or the last exchange did not connect. Guessing at intent is the failure mode this skill
prevents.

## Steps
1. Stop. Do not act on a guess.
2. Ground yourself in facts: re-read the relevant state with tools (`get_project_summary`,
   `get_board_info`, `sch_list_nets`, `pcb_list_rules`, `pcb_list_unrouted`, `bom_validate`)
   so you re-pitch from what actually exists, not from what you assumed.
3. Re-pitch the request back in plain language, using the design's own vocabulary:
   - state what you believe the user wants,
   - state what the design currently shows,
   - name the gap in one or two sentences.
4. Ask the targeted question(s) that resolve the gap — at most a few, with a recommended
   answer each. Wait for the answer before continuing.

## Rules
- No action, no tool calls that modify anything — read-only checks only.
- Use the design's terminology (net names, designators, rule names) rather than inventing
  synonyms.
