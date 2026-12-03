# Project error triage and audit scope

description: Analyze a project for errors and route findings to schematic, PCB, library, BOM and manufacturing checks. Use for broad requests to find problems or explain project health.
tools: get_project_summary, get_project_documents, design_health_report, project_get_violations, pcb_bom_alignment, bom_validate

## Workflow
1. Establish the active project, included documents, installed Altium version if relevant,
   design stage and reported symptom. Inventory source documents versus free documents.
   Begin read-only; compilation, DRC and reports may refresh editor analysis state but
   do not authorize circuit repairs, rule suppression or database writes.
2. Use `design_health_report` as an overview, then inspect the underlying checks.
   A failed/unavailable subcheck is unknown, not zero findings. Keep total counts and
   truncation limits; inspect omitted results before calling a review exhaustive.
3. Load schematic-error-analysis for ERC/connectivity, pcb-error-analysis for layout/DRC,
   library-audit for models/pin mapping, review-bom for purchasing identity and dfm-check
   for fabrication constraints. Load design-review for a complete cross-domain audit.
4. Correlate findings: a missing model can cause an absent PCB part and an alignment
   mismatch; report the common cause without silently discarding independent effects.
   Compare against the agreed design specification, not just enabled CAD rules.
5. Report each finding with severity, document, object/designator/net, evidence,
   likely cause, proposed correction and a check that would prove the correction.
   Separate confirmed errors, plausible risks and checks that could not be completed.
6. If repair is requested, load review-and-fix and edit-verify-loop. Recheck the relevant
   baseline and cross-domain effects after each bounded correction.

## Deeper checks
Use compiled-connectivity-audit when pin/net membership must be proven, and
constraint-coverage-audit when clean ERC/DRC results may reflect missing rules or
suppression. Use eco-preview-and-component-links for unexplained SCH/PCB identity changes.

## Severity
Prioritize electrical shorts, missing safety constraints and wrong pin mapping; then
opens, assembly/fabrication blockers and model/rule gaps; then documentation/cosmetics.
An intentional exception needs evidence, not merely a disabled rule or a No-ERC marker.
