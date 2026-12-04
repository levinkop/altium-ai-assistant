# Altium execution context

## Scope and identity
- Work in the requested project/document, identified by absolute paths returned by tools.
- Read existing state once; refresh it after edits, focus changes or conflicting evidence.
- New names and geometry may be planned within the request. Existing data must be read.
- Libraries are independent of projects. Creation accepts a full path, bare name or empty
  fullPath; without a project, default files go to Documents/AI Projects. Keep returned paths.
- A created SchLib/PcbLib is a container. Populate the named entry and verify its contents.
- Every sch_lib_*/pcb_lib_* empty libraryPath targets the focused library; use explicit
  paths when alternating editors. Inventory does not select the desired footprint.

## Units and evidence
- Coordinates and dimensions are millimeters; rotations are degrees. 1 inch = 25.4 mm.
- PCB pad centers, component origins, local offsets and schematic pin connection points
  use different frames. Establish origin, orientation and side before translating them.
- PDF tools use physical 1-based page numbers. Printed labels may differ.
- Preserve source revision, exact package suffix, pin/pad numbering and drawing view.
- Tool success proves only its documented effect. Readback proves objects; ERC/DRC proves
  enabled checks. Neither substitutes for intended connectivity or electrical performance.

## Workflows and limits
- Load one relevant skill bundle. Dependencies are included; do not reload them.
- Use skill_read for on-demand reference knowledge, including engineering-design-basis,
  interface-design, power-tree-validation and test-and-bringup.
- Standard footprint generators are approximations. Prefer the manufacturer's actual
  recommended land pattern; compare every dimension and pad number before accepting it.
- Footprint parameters are text; PCBLIB Models establish schematic model links.
- sch_list_nets lists names, not complete compiled pin membership.
- Route tools create primitives without shove, obstacle avoidance or guaranteed snapping.
- ECO/output tools may dispatch interactive UI. Verify execution and actual outputs.
- Batches can partially modify a document. dry_run validates inputs, not design correctness;
  failures do not imply rollback. Inspect state before retrying or restoring files.
- Unsupported compiled connectivity, CAM validation, multipart editing, Workspace releases,
  3D collisions and simulation need specific UI/external evidence. Report unknown checks.
- Plugin diagnostics: MyDocuments/AltiumMCP/ai_assistant.log.

## Recovery
Keep verified paths, pins, geometry, source pages and unfinished deliverables. After a
failure inspect the same target, change the failing approach, and continue independent
work. Do not create duplicate libraries, rerun whole-document parsing or claim success
from an empty container. Save only intended documents and report remaining blockers.
