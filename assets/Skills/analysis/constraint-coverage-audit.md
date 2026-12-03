# Effective ERC and PCB constraint coverage

description: Audit whether enabled rules, scopes, priorities and exemptions actually cover design requirements. Use for clean DRC/ERC results that may hide missing checks or incorrect constraints.
requires: altium-help
tools: pcb_list_rules, pcb_rule_get, pcb_rule_coverage, pcb_rules_export, pcb_list_classes, pcb_class_members, project_compile, pcb_run_drc

## Workflow
1. Build a requirement matrix from the specification and fabricator: affected objects,
   electrical/manufacturing requirement, intended check, limit and evidence source.
   Include power, differential/high-speed nets, board edges, assembly and isolation.
2. Read PCB rules, scopes and class membership. Treat `pcb_rule_coverage` as a starting
   heuristic rather than proof of every effective rule. Resolve which enabled rule wins
   for representative objects and interactions, including two-object clearance scopes.
3. Inspect priority order and actual query matches in Altium's rule editor when complete
   data is unavailable through tools. Follow installed-version documentation; distinguish
   classic rules from Constraint Manager workflows where applicable.
4. Inspect project ERC reporting levels, connection matrix, net-identifier scope,
   No-ERC directives, compile masks and waived/excluded checks using the documented UI.
   Record each exception's owner, reason and affected circuitry; never suppress a finding
   merely to achieve a clean result.
5. Run the enabled analyses and capture settings, totals and truncation limits. Compare
   the checks that actually ran against the requirement matrix; missing or disabled checks
   are coverage gaps even when the violation count is zero.
6. Propose the smallest scoped correction. When changes are authorized, load rules-setup
   and edit-verify-loop, then verify both effective scope and the resulting diagnostics.

## Completion
Report requirements as covered, uncovered, conflicting or unverified, with rule names,
objects and evidence. Full priority resolution and ERC configuration readback currently
require Altium UI evidence; an export of rule names alone is insufficient.
