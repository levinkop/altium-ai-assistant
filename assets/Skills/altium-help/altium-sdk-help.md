# Altium SDK and automation documentation help

description: Explain Altium SDK object models, API usage and automation limits using official API documentation and the installed SDK. Use for PCB/SCH/EDP interfaces, scripts and plugin programming questions.
requires: altium-help
tools: docs_search, docs_get_page, web_search, web_fetch

## Workflow
1. Establish Altium version, language/runtime, API family and target editor. Distinguish
   DelphiScript examples, COM automation, .NET SDK interfaces and UI process commands;
   similar operation names do not make those APIs interchangeable.
2. Search official developer/object-model documentation from the Altium documentation
   portal. Read the relevant interface, factory, iterator, units and edit-lifecycle
   sections, using altium-help's live-source/version checks and source citations.
3. For this plugin map PCB operations to PCB/IPCB_*, schematic operations to SCH/ISch_*,
   project/document operations to EDP/DXP, and library operations to their PCB/SCH editor
   models. Confirm concrete type/member availability in the actual referenced assemblies
   or repository implementation when access exists; documentation alone is not proof
   that an older SDK exports the member.
4. Check coordinate conversions, ownership, iterator disposal, main-thread dispatch,
   undo/process notifications, document focus and save/readback requirements before
   giving mutation examples. Use existing wrappers when their behavior matches.
5. In this repository preserve AnyCPU/.NET Framework 4.8 and version-neutral references.
   Avoid unguarded Altium.Edp, Rt_Schematic, rt_basic and RT_Workspace dependencies.
   `sdk_invoke` is an escape hatch for confirmed members, not a way to guess signatures
   or an assurance of compatibility. Inspect its actual schema before proposing a call.

## Result
Provide the relevant interfaces, a minimal version-qualified example when justified,
official source URLs and verification method. Mark missing API/tool coverage explicitly;
do not equate a documented UI feature with an exposed automation API.
