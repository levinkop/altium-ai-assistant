# Agent engine and workflow audit

Audit date: 2026-12-04. Scope: all 54 existing workflows, four new reference workflows,
agent prompt assembly, tool selection/execution, conversation compaction, provider
transports, deployment assets and SDK dispatch boundaries. Changes are uncommitted.

## Findings and changes

| Finding | Effect | Change |
|---|---|---|
| Context loader requested altium_context.md; package supplied AltiumContext.md | Packaged domain knowledge was absent unless an override happened to exist | Resolve packaged name; preserve legacy overrides; test packaged assets and loader |
| Every skill catalog lookup reread all markdown bodies | Repeated disk work for prompts/resources/skill bundles | Cache catalog by directory, file length and write timestamp; detect additions/deletions/changes |
| Skill tools metadata was ignored | Narrow tool catalogs could omit a workflow's dependencies | Parse metadata and expand active tools after a successful skill load |
| Oversized bundles were silently truncated by tool result limits | Incomplete workflow could appear successfully loaded | Reject bundles over 60000 characters before the 64000-character transport budget; validate every deployed bundle |
| File creation and object creation were conflated | Empty libraries could be described as completed parts | Preserve explicit container/population/readback steps and same-target recovery |
| Prompt forbade choosing new names and demanded repeated project inventory | Simple standalone library tasks stalled or interrogated the user | Allow scoped new names/default paths; reuse state; standalone library fast path |
| Source context claimed atomic batches and uniform undo | Partial edits could be hidden or retried unsafely | Explicit partial-execution limits; inspect state before retry/restore |
| Summary omitted call arguments when assistant text was present | Exact mutation targets were lost | Preserve both text and calls; summarize before destructive stub compaction |
| Historical summary used system role | Untrusted document/history content gained instruction priority | Carry summary as historical user evidence beneath base system rules |
| OpenAI stream malformed chunks were skipped | Lost argument fragments could reach execution | Reject malformed JSON, provider error frames, incomplete and output-limited responses |
| Anthropic stream completion was unchecked | Partial text/calls could appear successful | Require message_stop; reject max_tokens and error events |
| ResponseHeadersRead had no body inactivity timeout | A stalled provider could wait indefinitely after headers | 90-second line inactivity limit plus cancellation disposal |
| HTTP timeout was reported as user cancellation | Misleading stopped-by-user diagnostics | Distinguish provider timeout from the caller cancellation token |
| Anthropic batch tool results were separate user turns | Provider could reject parallel-call transcripts | Group all adjacent results in one user turn with original call IDs |
| Anthropic tool output budget was 4096 vs OpenAI 8192 | Larger pin tables truncated earlier | Align tool response budget at 8192; oversized requests still need bounded batches |
| Some skills demanded new approval for already requested work | Extra interactions without design progress | Reuse authorized scope; preserve actual tool gates and protect populated/vendor entries |
| Shared loop required full checks after tiny edits | High latency without useful additional evidence | Targeted readback per bounded change, full relevant checks at milestones |
| Generic engineering advice overstated applicability | Wrong USB impedance/termination, pull-ups or power assumptions | Correct USB3/PCIe distinction; add source/corner-based interface and power workflows |
| Strict response style suppressed detailed requested reports | Incomplete audit/extraction handoffs | Concise default with explicit allowance for requested reports/calculations |

## Packaged knowledge strategy

AltiumContext.md is a compact always-loaded execution reference rather than a second
copy of the tool catalog. Detailed knowledge remains in skill files shipped by the
existing recursive Skills packaging rule. No external service, embedding database or
first-run download is needed for these references. Official device data and current
standards still require actual source verification; this package is not a licensed
standards archive or a universally validated part library.

New references:

- engineering-design-basis: source precedence, evidence ledger, tolerance and margin checks.
- interface-design: voltage/timing compatibility, I2C bounds, USB/PHY/transceiver and ADC checks.
- power-tree-validation: startup, backfeeding, regulator stability, derating and thermal corners.
- test-and-bringup: real test access, programming/debug and staged measurement plan.

Skills are read on demand. Their dependency bundles are included once per call. The
system catalog omits repeated category paths/dependency lists; the full skill list and
bodies retain that information. Library-only requests use a smaller tool catalog;
mixed/general design tasks retain full coverage. Metadata expansion restores required
tools as additional workflows are loaded.

## Verification

- Release build and installer through AI.Assistant.sln, AnyCPU/.NET Framework 4.8.
- Host-free suite: 186 regression checks across 58 skills and 230 registered tools.
  Installer checks also passed 115 configuration byte-preservation cases.
  Contracts validate tool references/schema arguments, every packaged
  skill and transitive bundle, prompt copies, context lookup, SDK interface contracts,
  attachment/history serialization and runtime WPF XAML.
- Loopback HTTP provider fixtures cover completed/truncated/error/malformed OpenAI and
  Anthropic streams, fragmented tool arguments and batch result serialization.
- Complete provider call batches are checked for JSON objects, names and unique call IDs
  before any handler runs; one malformed call discards the response batch.
- Earlier live Altium library regression checks verified 48-pin symbol and 48-pad
  footprint persistence; those helper checks do not validate the updated autonomous loop.

No new autonomous real-provider electronics project was run for this audit. No measured
end-to-end speedup is claimed. Provider latency, model quality, PDF/model vision support
and main-thread SDK behavior still determine real execution. The 90-second body timeout
is a bound on inactivity, not a 90-second total generation limit. SDK calls already
executing on the Altium UI thread cannot be safely interrupted or rolled back by Stop.

One initial host-free run encountered a transient Windows directory-cleanup IOException;
the unchanged checks subsequently passed. This is separate from design tool execution.

## Remaining capability limits

The facade does not yet expose complete compiled schematic pin-to-net membership,
full library pad-stack readback, structured ECO execution/preview, general collision-aware
routing, automated CAM content inspection, multipart editing, 3D collision results or
SPICE/SI/PI/thermal simulation. Skills explicitly route these to evidence from Altium UI
or real external tools. A clean ERC/DRC or generated file cannot replace these checks.
Persistent per-deliverable state and broad task-based tool retrieval remain future work;
the current library completion reminder is a heuristic, not a formal proof of completion.
Conversation runs are serialized per session. Different sessions or external MCP clients
can still change Altium global focus; explicit document/library paths remain essential.

## Reviewed workflow inventory

Every existing workflow was inspected for tool availability, scope, source assumptions,
verification and missing automation boundaries. Unchanged entries already describe the
relevant limits; they were retained rather than duplicated. Dependencies below are
bundled automatically; other deeper workflows are loaded only when the task needs them.

| Workflow path/id | Required bundle |
|---|---|
| altium-help/altium-help | On demand |
| altium-help/altium-sdk-help | altium-help |
| altium-help/altium-troubleshooting | altium-help |
| analysis/compiled-connectivity-audit | schematic-error-analysis, altium-help |
| analysis/constraint-coverage-audit | altium-help |
| analysis/design-review | library-audit, dfm-check, schematic-error-analysis, pcb-error-analysis |
| analysis/dfm-check | On demand |
| analysis/diagnose-design-issue | edit-verify-loop, reference-standards |
| analysis/library-audit | On demand |
| analysis/pcb-error-analysis | On demand |
| analysis/project-error-triage | On demand |
| analysis/review-and-fix | edit-verify-loop |
| analysis/review-bom | On demand |
| analysis/schematic-error-analysis | On demand |
| components/database/component-database | edit-verify-loop |
| components/database/managed-component-release | altium-help, library-audit |
| components/model-links/component-3d-mechanical-validation | component-models, altium-help |
| components/model-links/component-models | library-audit, edit-verify-loop |
| components/model-links/library-change-propagation | library-audit, edit-verify-loop, altium-help |
| components/pcb-library/custom-footprint-validation | footprint-from-datasheet, altium-help |
| components/pcb-library/footprint-from-datasheet | On demand |
| components/schematic-library/multipart-symbol-development | altium-help, edit-verify-loop |
| components/schematic-library/symbol-from-datasheet | footprint-from-datasheet, pdf-visual-analysis, project-files |
| engineering/component-selection | On demand |
| engineering/electrical-calc | On demand |
| engineering/engineering-design-basis | On demand |
| engineering/interface-design | engineering-design-basis |
| engineering/pdf-visual-analysis | On demand |
| engineering/power-tree-validation | engineering-design-basis |
| engineering/reference-standards | On demand |
| engineering/research | On demand |
| engineering/simulation-and-electrical-signoff | altium-help |
| engineering/test-and-bringup | engineering-design-basis |
| engineering/wait-what | On demand |
| manufacturing/bom-enrich | review-bom |
| manufacturing/fab-release | On demand |
| manufacturing/fabrication-artifact-validation | altium-help |
| pcb/board-setup | edit-verify-loop |
| pcb/component-placement | edit-verify-loop |
| pcb/copper-and-return-paths | edit-verify-loop |
| pcb/high-speed-design | On demand |
| pcb/power-design | On demand |
| pcb/rigid-flex-and-hdi | board-setup, altium-help |
| pcb/route-board | edit-verify-loop |
| pcb/rules-setup | On demand |
| pcb/verified-advanced-routing | route-board, high-speed-design, constraint-coverage-audit |
| project/design-spec | On demand |
| project/grill-design | On demand |
| project/handoff | On demand |
| project/harness-multiboard-and-draftsman | altium-help |
| project/project-files | On demand |
| project/project-kickoff | grill-design, edit-verify-loop, project-files |
| project/variants | On demand |
| schematic/eco-preview-and-component-links | schematic-pcb-sync, altium-help |
| schematic/hierarchy-and-buses | project-files |
| schematic/schematic-capture | edit-verify-loop |
| schematic/schematic-pcb-sync | edit-verify-loop |
| shared/edit-verify-loop | On demand |
