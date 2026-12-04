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
   Use targeted object readback for library and parameter edits, local geometry checks
   for placement, and relevant ERC/DRC at circuit/routing milestones. Reuse unchanged
   baselines rather than rerun every check after every operation.
   Record existing findings separately; fix only those within the authorized task.
   For risky edits, save the affected files and create a rollback point first with
   `checkpoint_create`. Confirm the checkpoint includes every affected document/library:
   disk snapshots do not capture unsaved editor state. Restore requires reopening the
   restored documents without overwriting them with stale in-memory contents.
2. **Use a bounded, verifiable change.** One component/net/rule, or a small group of
   fully specified independent operations with individual readback. Avoid opaque batches — if something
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
- Do not introduce unexplained findings. Existing unrelated findings do not authorize
  additional repairs and must not block independent, verifiable work.
- Refactoring/cleanup is not part of the loop — it belongs to a review afterwards.
- Use `dry_run` where offered (`pcb_apply_eco(dry_run=true)`, `place_components(dry_run=true)`)
  to preview a change before committing it.
- If verification tooling cannot express the symptom, say so instead of skipping it.

## Schematic placement and connectivity
- Inspect the sheet and existing symbols first; choose clear, non-overlapping, on-grid
  positions within the sheet. Do not place every component at (0, 0). Place each part
  at its planned position and verify its actual location with `sch_get_component`.
- Determine the circuit and net assignments from the request, schematic or datasheet;
  do not invent connections. If essential connectivity is ambiguous, ask the user.
  Do not silently leave components unconnected and call the circuit complete.
- Read each placed component's pin geometry with `sch_get_component`. Pin coordinates
  may be local to the symbol rather than sheet coordinates: establish the coordinate
  frame and orientation from available tool data or visual inspection before wiring;
  do not blindly treat local pin offsets as absolute sheet positions. If the actual
  connection points cannot be established, report the limitation and stop wiring.
- Before every `sch_add_wire`, explicitly calculate and supply every vertex as an
  absolute sheet-coordinate pair in millimeters, including both endpoints. The first
  point is the verified electrical connection point of the source pin and the last is
  the verified connection point of the destination pin, wire or port; add orthogonal
  intermediate points as needed. Example: `points="[[50,50],[60,50],[60,70]]"`.
  Never substitute component centers, local pin offsets, missing coordinates or
  `(0,0)` for an unknown endpoint. A literal `(0,0)` is valid only when it is a
  verified intended connection point.
- Add one wire at a time and independently inspect its entire geometry immediately.
  `sch_list_wires` returns ordered `Vertices` plus start/end positions in millimeters.
  Use its optional `uniqueId` filter with the ID returned by `sch_add_wire` when a
  sheet is large. Truncated output cannot verify the missing vertices.
  Match every vertex against the requested path, allowing coordinate-rounding tolerance;
  reject any geometry error or incomplete vertex list. Visually inspect intersections
  when necessary; requesting a screenshot file alone is not visual verification.
  Confirm both endpoints and all intermediate vertices, including that no unintended
  segment reaches `(0,0)`.
  If the geometry cannot be inspected, report it as unverified and stop wiring.
  If a wire is wrong, stop, preserve evidence, and report the failed operation rather
  than adding more wires or repeatedly guessing coordinates. Do not transfer an
  unverified schematic to PCB.
- Draw wires and place labels or power ports exactly at verified electrical connection
  points on the schematic grid. Compile the project and inspect resulting nets and pin
  membership; pin audit alone does not prove connectivity. Correct opens and unintended
  shorts before reporting completion or transferring to PCB.
- `sch_list_nets` enumerates labels/ports/power names, not compiled pin-to-net membership.
  A clean ERC result depends on configured checks and does not by itself prove that the
  intended circuit is connected. When compiled membership cannot be read with available
  tools, report connectivity as unverified and request the specific Altium netlist check.
- Transfer using `pcb_update_from_schematic` and verify components, net membership and
  schematic/PCB alignment. If an ECO dialog needs user action or the transfer did not
  complete, report it; manually placing matching designators does not establish links or nets.

## Failed operations
- Treat a tool success message as provisional until readback confirms the intended
  result. After a failed edit, inspect the state and stop if it cannot be verified;
  do not delete unrelated primitives or guess command identifiers.
- For batch tools, pass `ops` in the exact format required by the tool schema. If a
  batch fails to parse, do not repeat it unchanged; use documented single operations
  where appropriate and verify each result.
