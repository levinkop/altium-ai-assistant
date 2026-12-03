# Workspace managed-component revision and release

description: Prepare, review and release managed components in Altium Workspace with model revisions, lifecycle and where-used checks. Use for Altium 365/Enterprise component lifecycle tasks rather than DbLib record editing.
requires: altium-help, library-audit
tools: sch_get_component, get_project_documents, bom_extract

## Workflow
1. Identify the connected Workspace, component/item identity, target folder and revision,
   lifecycle scheme and user's requested scope. Verify product/version, permissions
   and connection prerequisites using official Workspace documentation.
2. Inspect current component metadata, symbol/footprint/model revisions, lifecycle state
   and where-used information through the authorized Workspace UI/integration. Local
   names or DbLib MPN fields do not establish managed item/revision identity.
3. Prepare the intended revision delta: MPN, parameters, models, package mapping and
   sourcing/lifecycle data. Run relevant multipart, footprint and 3D validation skills
   before treating models as release candidates.
4. Review downstream compatibility and replacement/obsolescence policy. Preserve the
   current released revision; do not overwrite immutable revisions or silently update
   designs consuming an older revision.
5. If release is within the user's authorized scope, follow the documented validation,
   revision and lifecycle workflow. Do not invent Workspace API endpoints or reuse
   local database tools as a release mechanism. Respect actual server permission gates.
6. Read back the resulting item/revision and lifecycle state, then separately update
   authorized consuming designs with library-change-propagation and verify their links.

## Completion
Report Workspace identity, revision, model validation and actual release state.
Current plugin helpers lack managed-release and where-used APIs; guide the supported
UI stages and report pending actions when no authorized integration can perform them.
