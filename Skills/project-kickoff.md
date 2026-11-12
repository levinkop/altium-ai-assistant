# New project kickoff

description: Start a new board from a clean slate: project structure, sheet layout, default rules and net classes, board outline, stackup and memory. Use when the user says "new project", "start a board", "create a design for X".

topics: kickoff, new-project, template, stackup, netclass, start, setup

requires: grill-design, edit-verify-loop

## When to use
The user wants a new project/board created. Run the requirements interview first (grill-design) unless the requirements are already concrete.

## Steps
1. Confirm the requirements are settled (grill-design if not): board purpose, outline, layers, power, interfaces. Ask the user for the missing essentials - do not invent the outline or layer count.
2. Create the project: `create_project(projectName, directory)` (empty directory = Documents folder).
3. Create a schematic sheet per functional block (power, MCU, interfaces, analog) with `create_schematic_sheet(fullPath)`; name them clearly (Power.SchDoc, MCU.SchDoc, ...).
4. Create the PCB: `create_pcb_document(fullPath)`. Create and verify documents sequentially: after each call check `get_project_documents` for the exact path and kind. If creation or registration fails, stop and report the error; never assume an open or named document exists on disk or belongs to the project, and do not retry the same call repeatedly.
5. Read `get_board_info` and `pcb_get_outline_vertices` before setting the outline. For a rectangle, use the current `OriginX_mm`, `OriginY_mm` as its lower-left corner unless the user specifies another anchor: call `pcb_set_board_outline` with width and height only; its default anchors the lower-left corner at the current origin. For an explicit center, pass absolute `center_x_mm` and `center_y_mm`. For example, origin (94, 77) and 10 x 30 mm gives center (99, 92) and corners (94,77) through (104,107). These are absolute tool coordinates; do not reset or move the origin. Verify the actual corners with `pcb_get_outline_vertices` and dimensions with `pcb_get_board_shape` or `get_board_info`, allowing only coordinate-rounding tolerance. A success message alone does not verify the board. If readback differs, stop outline edits and report actual dimensions and failed verification; do not repeatedly retry or delete regions or other objects as an experiment.
6. Set up rules and net classes (rules-setup): base clearance/width, Power class, high-speed class as needed. Do it before placing parts so DRC is meaningful.
7. Place and connect requested schematic components using the schematic-placement workflow in `edit-verify-loop`. Use electrically justified nets; ask for the intended circuit if connections are ambiguous. Verify connectivity before transferring to PCB.
8. Save everything: `save_all_documents`, or explicitly focus each document with
   `open_document` before `save_document`. The latter saves only the focused document.
   Verify project membership and saved files; opening a document alone does not add it
   to the project. Use `pcb_get_layer_stack` to verify the requested layer count and
   stackup; setting a board outline does not configure layers.
9. Record the decisions in memory: `memory_write(scope="project", content=<decisions>)` - outline, layers, classes, rules, interfaces. Later sessions reload with `memory_read`.
10. Hand back a short summary: project path, sheets, outline, layer count, what the user should confirm next.

## Rules
- The board outline, layer count and power architecture are user decisions - ask, never assume (grill-design).
- Set the rules before layout so DRC protects you from the start.
- Always save the documents and persist decisions to memory - a new session must be able to continue.
