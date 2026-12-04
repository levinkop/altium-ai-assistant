# Agent skill classification and SDK coverage

Audit date: 2026-12-03. Scope: repository workflows and exposed helper contracts,
not an exhaustive audit of every Altium SDK member or a live Altium design test.

The plugin uses its own Markdown recipe format: title, description, optional topics,
requires and tools. These files are not Codex SKILL.md packages. Each file basename
is a globally unique, stable skill ID; moving it between categories does not change
skill_read(id), prerequisite IDs or altium://reference resource IDs.

## Classification

Folders follow the SDK object model where applicable and separate engineering,
analysis and application help from document mutation workflows. Library APIs live
under the SCH and PCB models; they are grouped together by component lifecycle.
Manufacturing, database and documentation operations are not a single SDK namespace.

| Folder | SDK / integration boundary | Skill IDs |
| --- | --- | --- |
| project | EDP/DXP project, document, parameter and assembly-variant lifecycle; specialized UI workflows | design-spec, grill-design, project-kickoff, project-files, handoff, variants, harness-multiboard-and-draftsman |
| schematic | SCH / ISch_* document objects and project compilation | schematic-capture, hierarchy-and-buses, schematic-pcb-sync, eco-preview-and-component-links |
| pcb | PCB / IPCB_* board, layers, primitives, rules, classes and placement | board-setup, component-placement, copper-and-return-paths, rules-setup, route-board, power-design, high-speed-design, rigid-flex-and-hdi, verified-advanced-routing |
| components/schematic-library | SCH / ISch_* library symbols | symbol-from-datasheet, multipart-symbol-development |
| components/pcb-library | PCB / IPCB_* library footprints | footprint-from-datasheet, custom-footprint-validation |
| components/model-links | Symbol-to-footprint implementation links, graphics and 3D models | component-models, component-3d-mechanical-validation, library-change-propagation |
| components/database | External OleDb catalogs and managed Workspace UI workflows | component-database, managed-component-release |
| analysis | SCH/PCB reads, EDP compile, ERC/DRC, BOM and model consistency | project-error-triage, schematic-error-analysis, pcb-error-analysis, design-review, diagnose-design-issue, review-and-fix, library-audit, review-bom, dfm-check, compiled-connectivity-audit, constraint-coverage-audit |
| manufacturing | Output jobs, fabrication exports, BOM and procurement data | fab-release, bom-enrich, fabrication-artifact-validation |
| engineering | Datasheets, PDF visual analysis, component selection, standards, calculations, research and solver workflows | component-selection, research, reference-standards, electrical-calc, wait-what, simulation-and-electrical-signoff, pdf-visual-analysis |
| altium-help | Official product/developer documentation and version-specific usage | altium-help, altium-troubleshooting, altium-sdk-help |
| shared | Cross-editor verification and checkpoints | edit-verify-loop |

Total: 54 skills in 9 top-level categories. The 13 previously missing recipes are
now included, with explicit tool/UI boundaries. Existing heuristic engineering
tables were not independently recertified by this classification audit; use primary
datasheets and actual fabricator requirements for design decisions.

PDF visual analysis has a dedicated recipe for page inventories, connection graphs,
tables, pinouts, dimensions and graphical evidence. Attachments transmit original PDF
page images to image-capable providers alongside supplemental text and supports page
and region rendering on demand. The original PDF is sent when rendering is unavailable.
This enables visual model
analysis; exact vector-object extraction and deterministic graph recovery still require
a dedicated PDF graphics engine and engineering verification.

## SDK implementation map

The namespace boundary comes from the actual referenced SDK assemblies, not just tool
name prefixes. Cross-domain workflows such as schematic-pcb-sync intentionally use
more than one SDK model. Database and web features must not be presented as native
SCH/PCB SDK capabilities.

| Area | Primary implementation in src/Altium | Verification boundary |
| --- | --- | --- |
| Project/document lifecycle | AltiumHelper.Project.cs, Documents.cs, Outputs.cs, Variants.cs | Membership, focused document, save state, active variant |
| Schematic capture and hierarchy | AltiumHelper.Sch.cs, SchEdit.cs, SchObjects.cs, SchAudit.cs | Object/pin/wire readback plus project compilation; compiled connectivity remains a gap |
| Library symbols | AltiumHelper.Lib.cs, LibEdit.cs (SchLib* methods) | Symbol and pin readback; multipart editing remains incomplete |
| Footprints and model links | AltiumHelper.Lib.cs, LibEdit.cs (PcbLib* methods), SchObjects.cs (SchSetFootprint) | Existing footprint/model resolution; complete footprint/3D readback remains a gap |
| Board geometry and stack | AltiumHelper.Design.cs, PcbRead.cs, PcbObjects.cs, PcbStack.cs | Outline vertices, stack properties and supported primitive readback |
| Placement and routing | AltiumHelper.Placement.cs, PcbEdit.cs, Route.cs | Pad positions, placement checks, copper readback, unrouted and DRC checks |
| Rules and classes | AltiumHelper.Rules.cs, PcbClasses.cs, Layers.cs, Check.cs | Rules, scopes, class membership and coverage; complete effective-constraint analysis remains a gap |
| Project error analysis | AltiumHelper.Compile.cs, Qa.cs, Check.cs, Rules.cs, Bom.cs | Current ERC/DRC/BOM diagnostics, truncation limits and unavailable checks |
| Fabrication and assembly | AltiumHelper.Outputs.cs, Bom.cs, Variants.cs | Output-job configuration and export dispatch; generated artifact validation remains a gap |
| Component database | AltiumHelper.CmpDb.cs | OleDb schema, scoped records and affected-row readback |
| Altium documentation help | AltiumHelper.Docs.cs, Web.cs, AltiumDocs.cs | Official source content, live/cache status and version applicability |

## Added workflows by engineering deliverable

All skills in this section are now discoverable through skill_list/skill_read.
They combine available tool checks with documented manual or external-integration
steps. Their presence does not mean every stage is automated by current SDK wrappers.

- **Schematics:** compiled-connectivity-audit, constraint-coverage-audit and
  eco-preview-and-component-links are the first priorities. They close the gap
  between a drawing that compiles and a circuit with proven pin/net assignments.
- **Boards:** verified-advanced-routing, fabrication-artifact-validation and
  component-3d-mechanical-validation are needed for routing and release signoff.
  rigid-flex-and-hdi applies when those manufacturing technologies are requested.
- **Components:** multipart-symbol-development, custom-footprint-validation,
  component-3d-mechanical-validation and library-change-propagation are needed for
  complete symbol/package development and controlled updates into existing designs.
- **Specialized development:** simulation-and-electrical-signoff,
  managed-component-release and harness-multiboard-and-draftsman require additional
  integrations beyond ordinary SCH/PCB editing.

Recommended SDK implementation order: compiled connectivity -> ECO/link readback ->
effective constraint audit -> library geometry/pin-map validation -> model/update
validation -> routing and fabrication artifact checks. Specialized integrations
follow the actual products and design technologies in use.

## Selection

- Create a design: design-spec -> project-kickoff -> schematic-capture ->
  schematic-pcb-sync -> board-setup -> rules-setup -> component-placement ->
  copper-and-return-paths / route-board -> design-review -> fab-release.
  Load only stages needed for the user's task; existing designs need not restart.
- Develop a component: symbol-from-datasheet / footprint-from-datasheet ->
  component-models -> library-audit. Use component-database for DbLib records.
- Find errors: project-error-triage -> schematic-error-analysis / pcb-error-analysis /
  library-audit / review-bom / dfm-check. Repair only when requested.
- Ask how Altium works: altium-help. For a failed operation use
  altium-troubleshooting; for API/programming use altium-sdk-help.

## Workflow gaps addressed

Previously standalone workflows were missing for schematic capture, SCH-to-PCB
transfer, mechanical/stack preparation, placement, copper/return paths, component
model/3D completion and DbLib maintenance. The added recipes use existing helpers
and explicitly mark verification that requires Altium UI or additional tooling.
Separate ERC/DRC triage and version-aware documentation help now have dedicated routes.

## Remaining automation gaps for full development

A recipe cannot provide an absent SDK wrapper or prove unexposed editor state.
The following skills exist, but the listed automation prerequisites remain outstanding.
Each recipe states when to use Altium UI evidence, an available external integration,
or an explicit unverified result. Priority reflects design risk, not implementation effort.

| Priority | Added skill with automation gaps | Existing support and concrete prerequisite |
| --- | --- | --- |
| P0 | compiled-connectivity-audit | sch_list_nets enumerates labels/ports/power names. Add compiled net -> sheet/component/pin membership, hierarchy/global-net resolution, complete netlist export/readback and comparison to intended connectivity. |
| P0 | eco-preview-and-component-links | pcb_update_from_schematic dispatches the Altium update process; pcb_bom_alignment compares BOM/PCB identity but does not prove complete links. Add structured ECO preview/result, unique-ID link inspection, footprint pad/net deltas and explicit completion state. |
| P0 | constraint-coverage-audit | PCB rule helpers and coverage checks exist. Add complete rule priority/enabled-state resolution, project ERC connection matrix, No-ERC/compile-mask inventory and checks actually executed, with full diagnostic pagination. |
| P1 | multipart-symbol-development | Existing symbol creation and pin-data helpers cover basic symbols. Add explicit part/display-mode editing and readback, hidden/shared pins, alternate pin mapping, parameters/model editing and cross-part pin verification. |
| P1 | custom-footprint-validation | Pad/generator/graphics writers exist, but no complete library geometry inspector. Add pad-stack, slot, mask/paste, courtyard, origin and primitive readback plus package-dimension validation for nonstandard packages. |
| P1 | component-3d-mechanical-validation | STEP/body insertion exists. Add model transforms and readback, board-side orientation, height/courtyard checks and actual 3D collision results; embedding is not mechanical validation. |
| P1 | library-change-propagation | Add structured library-to-schematic / footprint-to-board update preview, revision provenance and preservation checks for designators, parameters, links, placement and routing. |
| P1 | rigid-flex-and-hdi | Basic layer stack, drill pairs and via helpers exist. Add multiple stack regions, bend/rigid-flex geometry, validated via structures, backdrill and manufacturing constraints before claiming these technologies supported. |
| P1 | verified-advanced-routing | Route helpers create primitives; they do not supply shove/obstacle avoidance or general differential bends. Add rule-aware route planning/validation, pad endpoint proof, branch/arc/via path lengths and skew/impedance validation. |
| P1 | fabrication-artifact-validation | Output-job/export helpers exist. Add output existence/nonempty/content inspection, Gerber/drill/layer-map consistency, variant and pick-and-place origin/side checks; process dispatch is insufficient. |
| P2 | simulation-and-electrical-signoff | Add simulator/field-solver integration and model/result access for SPICE, SI, PDN, thermal and EMC analysis. DRC and geometric length sums are not electrical signoff. |
| P2 | managed-component-release | DbLib/OleDb is available, not an Altium 365 managed-component API. Add authenticated Workspace revisions, lifecycle/permissions, release and where-used integration. |
| P2 | harness-multiboard-and-draftsman | These application domains have no dedicated structured helper layer in the current facade. Add version-gated document/object APIs and round-trip inspection before automation recipes. |

## Documentation freshness and compatibility

Use the official portal https://www.altium.com/documentation/ to discover actual
article URLs. Product answers must cite articles read, target the installed version
and distinguish currently verified sources from cached material. docs_get_page can
reuse the cache; its DATE is retrieval time. Use web_fetch on the live official source
for current behavior. No dedicated per-article force-refresh tool exists today.
Do not delete the whole cache to answer one question.

SDK answers must distinguish UI features from exposed automation APIs. This plugin
targets AnyCPU/.NET Framework 4.8 and the version-neutral Altium.SDK.Interfaces and
Altium.Dxp.* assemblies. Verify added members against the oldest supported SDK;
current documentation alone cannot establish binary compatibility.

## Discovery, packaging and verification

AgentSkills scans nested Markdown files, reports category paths in the skill list and
prompt summary, and retains flat legacy skills. A categorized copy takes precedence
over a stale flat copy with the same ID left by an older deployment. Duplicate source
IDs are rejected by the contract checker. MSBuild copies the nested tree recursively;
the existing installer payload and local installer copy already recurse.

Build with dotnet build AI.Assistant.sln -p:Configuration=Release, then run
tools/Test-AgentContracts.ps1. The checks validate recursive deployment/discovery,
unique IDs, prerequisites, referenced registered tools and SDK-independent regressions.
They do not certify real editor ERC/DRC, library geometry or all-version runtime behavior.
