# Documentation-based Altium operation troubleshooting

description: Explain and resolve problems using Altium editors, panels, libraries, compilation, outputs or Workspace based on official documentation. Use when an Altium operation is missing, disabled or fails.
requires: altium-help
tools: get_project_summary, get_project_documents, docs_search, docs_get_page, web_search, web_fetch

## Workflow
1. Capture the operation, exact error text, Altium version, editor/document, reproduction
   steps and last successful state. Reuse supplied evidence rather than requesting it
   again. Distinguish an Altium usage failure from a circuit error or plugin tool error.
2. Inspect the active document/project and relevant prerequisites: focus, file format,
   read-only/locked state, project membership, resolved libraries and output configuration.
   For remote Workspace operations also check connection and documented access rights.
3. Retrieve the official procedure and troubleshooting/release information using
   altium-help. Verify the live article and version applicability before suggesting a
   moved command, changed feature or version-specific workaround.
4. Test the smallest reversible hypothesis within the authorized task. Explain any
   manual UI step precisely, then inspect the result before proposing another change.
   Do not reset settings, clear caches, reinstall or discard unsaved documents as a
   default diagnostic step. Preserve evidence and scope changes to the confirmed cause.
5. Route design ERC/DRC to project-error-triage, library-chain problems to library-audit,
   and SDK/tool issues to altium-sdk-help. If a tool only dispatches a UI command, verify
   its effect rather than interpreting dispatch success as successful editor execution.

## Result
State the diagnosed cause or remaining hypothesis, documented corrective steps,
expected verification result and official source links. If a fix depends on user UI
interaction, identify the exact pending action without claiming resolution.
